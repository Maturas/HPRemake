using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Unreal.Formats.Core;
using Unreal.Formats.Meshes;
using Unreal.Formats.Meshes.Gltf;

namespace HP.Convert.Commands
{
    /// <summary>
    /// Every SkeletalMesh / LodMesh → meshes\&lt;Package&gt;\&lt;Name&gt;.glb (skeletal meshes with their linked animation),
    /// meshes.csv (per mesh), animations.csv (per animation), sequences.csv (per sequence with notifies).
    /// Golden HP1 (docs/analysis/HP1.md §3.1): 381 SkeletalMesh + 381 Animation + 4 LodMesh, 0 leftover bytes,
    /// bind-pose error ≤ 0.02, 72 notifies.
    /// </summary>
    public sealed class MeshesCommand : ICommand
    {
        public string Name => "meshes";
        public string Description => "SkeletalMesh/Animation/LodMesh -> .glb (skin + all sequences) + meshes.csv";
        public int Order => 40;

        const float BindTolerance = 0.02f;

        sealed class Row
        {
            public string Package, Name, Class, Animation = "", Link = "", Error;
            public int Bones, Points, Wedges, Faces, Materials, MaxInf, Sequences, Leftover, AnimLeftover, Unmatched, GlbBytes, Animations, Channels;
            public float BindError = float.NaN;
            public string Textures = "";
        }

        public int Run(ConvertContext ctx)
        {
            string outDir = ctx.Dir("meshes");
            var set = ctx.Game.Packages;
            var texRoot = Path.Combine(ctx.OutDir, "textures");
            var texIndex = LoadTextureManifest(ctx.OutDir);
            int embedded = 0;
            var opt = new GltfExportOptions
            {
                TextureProvider = path =>
                {
                    var png = texIndex.TryGetValue(path ?? "", out var f) && File.Exists(f) ? File.ReadAllBytes(f) : FindPng(texRoot, path);
                    if (png != null) System.Threading.Interlocked.Increment(ref embedded);
                    return png;
                },
            };

            // Discover mesh/animation exports in every package (maps contain none in HP1, but scan them honestly).
            var work = new List<(string Pkg, ExportEntry E)>();
            int animCount = 0, animFail = 0, animLeftover = 0, animPoolMismatch = 0;
            var animRows = new List<string>();
            var seqRows = new List<string>();
            var notifyCounts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase); // FName compare is case-insensitive ('Cast' x2 + 'cast' x1)
            int totalSeqs = 0, totalNotifies = 0;
            var classCounts = new SortedDictionary<string, int>();
            foreach (var name in set.PackageNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                Package p;
                try { p = set.Get(name); }
                catch (Exception ex) { ctx.Fail(name, ex); continue; }
                bool any = false;
                foreach (var e in MeshAssets.MeshAndAnimationExports(p))
                {
                    if (e.SerialSize <= 0) continue;
                    if (ctx.Only != null && p.Name.IndexOf(ctx.Only, StringComparison.OrdinalIgnoreCase) < 0 &&
                        e.Name.IndexOf(ctx.Only, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    any = true;
                    classCounts[e.ClassName] = classCounts.TryGetValue(e.ClassName, out int c) ? c + 1 : 1;
                    if (e.ClassName == "Animation")
                    {
                        animCount++;
                        try
                        {
                            var a = Animation.Read(p, e);
                            if (a.LeftoverBytes != 0) animLeftover++;
                            if (!a.PoolsExactlyUsed) animPoolMismatch++;
                            int notifies = a.AnimSeqs.Sum(s => s.Notifys.Count);
                            animRows.Add(Csv(p.Name, a.Name, a.RefBones.Length, a.AnimSeqs.Count, a.Moves.Length, a.QuatPoolCount, a.PosPoolCount,
                                a.TimePoolCount, a.PoolsExactlyUsed ? 1 : 0, a.LeftoverBytes, notifies));
                            for (int si = 0; si < a.AnimSeqs.Count; si++)
                            {
                                var s = a.AnimSeqs[si];
                                var mv = si < a.Moves.Length ? a.Moves[si] : null;
                                totalSeqs++;
                                foreach (var nf in s.Notifys)
                                {
                                    totalNotifies++;
                                    notifyCounts[nf.Function] = notifyCounts.TryGetValue(nf.Function, out int k) ? k + 1 : 1;
                                }
                                seqRows.Add(Csv(p.Name, a.Name, s.Name, s.Group, s.NumFrames, F(s.Rate), mv != null ? F(mv.TrackTime) : "",
                                    mv?.AnimTracks.Length ?? 0, mv?.AnimTracks.Sum(t => t.NumKeys) ?? 0,
                                    string.Join(";", s.Notifys.Select(n => F(n.Time) + ":" + n.Function))));
                            }
                        }
                        catch (Exception ex)
                        {
                            animFail++;
                            ctx.Fail($"{p.Name}.{e.Name}", ex);
                        }
                    }
                    else work.Add((p.Name, e));
                }
                if (!any && !set.FileOf(name).EndsWith(".u", StringComparison.OrdinalIgnoreCase)) set.Unload(name);
            }

            var rows = new ConcurrentBag<Row>();
            Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, item =>
            {
                var p = set.Get(item.Pkg);
                var e = item.E;
                var row = new Row { Package = p.Name, Name = e.Name, Class = e.ClassName };
                rows.Add(row);
                try
                {
                    var mesh = MeshReader.Read(p, e);
                    row.Leftover = mesh.LeftoverBytes;
                    row.Textures = string.Join(" ", mesh.Textures.Select(t => t ?? "None"));
                    var stats = new GltfExportStats();
                    byte[] glb;
                    if (mesh is SkeletalMesh sk)
                    {
                        row.Bones = sk.RefSkeleton.Length;
                        row.Points = sk.Points.Length;
                        row.Wedges = sk.Wedges.Length;
                        row.Faces = sk.Faces.Length;
                        row.Materials = sk.Materials.Length;
                        row.BindError = SkeletalPose.BindPoseError(sk);
                        var anim = MeshAssets.FindAnimation(set, p, sk, out var how, out var apath);
                        if (anim != null)
                        {
                            row.Animation = apath;
                            row.Link = how.ToString();
                            row.Sequences = anim.AnimSeqs.Count;
                            row.AnimLeftover = anim.LeftoverBytes;
                            row.Unmatched = new PoseEvaluator(sk, anim).UnmatchedBones.Count;
                        }
                        glb = GltfExporter.ExportSkeletal(sk, anim, opt, stats);
                    }
                    else if (mesh is LodMesh lod)
                    {
                        row.Points = lod.FrameVerts;
                        row.Wedges = lod.Wedges.Length;
                        row.Faces = lod.Faces.Length;
                        row.Materials = lod.Materials.Length;
                        row.Sequences = lod.AnimSeqs.Count;
                        glb = GltfExporter.ExportLodMesh(lod, opt, stats);
                    }
                    else throw new NotSupportedException("plain UMesh export (none in HP1)");
                    row.MaxInf = stats.MaxInfluences;
                    row.Animations = stats.Animations;
                    row.Channels = stats.Channels;
                    row.GlbBytes = glb.Length;
                    string dir = Path.Combine(outDir, p.Name);
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(Path.Combine(dir, e.Name + ".glb"), glb);
                    if (mesh.LeftoverBytes != 0) row.Error = $"{mesh.LeftoverBytes} leftover bytes";
                    else if (!float.IsNaN(row.BindError) && row.BindError > BindTolerance) row.Error = $"bind error {row.BindError:F4}";
                }
                catch (Exception ex)
                {
                    row.Error = ex.GetType().Name + ": " + ex.Message;
                    ctx.Fail($"{p.Name}.{e.Name}", ex);
                }
            });

            var ordered = rows.OrderBy(r => r.Package, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            using (var w = new StreamWriter(Path.Combine(outDir, "meshes.csv")))
            {
                w.WriteLine("package,name,class,bones,points,wedges,faces,materials,max_influences,animation,link,sequences,unmatched_bones,glb_animations,glb_channels,max_bind_error,leftover,anim_leftover,glb_bytes,textures,error");
                foreach (var r in ordered)
                    w.WriteLine(Csv(r.Package, r.Name, r.Class, r.Bones, r.Points, r.Wedges, r.Faces, r.Materials, r.MaxInf, r.Animation, r.Link,
                        r.Sequences, r.Unmatched, r.Animations, r.Channels, float.IsNaN(r.BindError) ? "" : r.BindError.ToString("F5", CultureInfo.InvariantCulture),
                        r.Leftover, r.AnimLeftover, r.GlbBytes, r.Textures, r.Error ?? ""));
            }
            File.WriteAllLines(Path.Combine(outDir, "animations.csv"),
                new[] { "package,name,ref_bones,sequences,moves,quat_pool,pos_pool,time_pool,pools_exact,leftover,notifies" }.Concat(animRows.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)));
            File.WriteAllLines(Path.Combine(outDir, "sequences.csv"),
                new[] { "package,animation,sequence,group,frames,rate,track_time_s,tracks,keys,notifies(time_fraction:function)" }.Concat(seqRows));

            int meshFail = ordered.Count(r => r.Error != null);
            var sks = ordered.Where(r => r.Class == "SkeletalMesh" && !float.IsNaN(r.BindError)).ToList();
            ctx.Log("exports: " + string.Join(", ", classCounts.Select(kv => $"{kv.Value} {kv.Key}")));
            ctx.Log($"meshes: {ordered.Count - meshFail}/{ordered.Count} decoded+exported, leftover!=0: {ordered.Count(r => r.Leftover != 0)}, glb written: {ordered.Count(r => r.GlbBytes > 0)}");
            if (sks.Count > 0)
            {
                var worst = sks.OrderByDescending(r => r.BindError).First();
                ctx.Log($"bind pose: max error {worst.BindError:F4} ({worst.Package}.{worst.Name}), > {BindTolerance}: {sks.Count(r => r.BindError > BindTolerance)}");
                ctx.Log($"animation link: {sks.Count(r => r.Link == "DefaultAnimation")} DefaultAnimation, {sks.Count(r => r.Link == "NameGuess")} name guess, {sks.Count(r => r.Link == "")} none; meshes with unmatched bones: {sks.Count(r => r.Unmatched > 0)}");
                ctx.Log($"max influences per vertex: {sks.Max(r => r.MaxInf)} distinct bones (raw BoneWeights entries reach 14: repeated bones are summed; all kept in JOINTS_n/WEIGHTS_n)");
            }
            ctx.Log($"animations: {animCount - animFail}/{animCount} decoded, leftover!=0: {animLeftover}, pool mismatch: {animPoolMismatch}, {totalSeqs} sequences");
            ctx.Log($"notifies: {totalNotifies} (" + string.Join(", ", notifyCounts.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")) + ")");
            ctx.Log($"textures embedded: {embedded} material textures (from textures_manifest.csv; run 'textures' first to embed skins)");
            var harry = ordered.FirstOrDefault(r => r.Name.Equals("skharryMesh", StringComparison.OrdinalIgnoreCase));
            if (harry != null)
                ctx.Log($"Harry: {harry.Package}.{harry.Name} bones {harry.Bones}, points {harry.Points}, faces {harry.Faces}, sequences {harry.Sequences}, bind error {harry.BindError:F4}, glb {harry.GlbBytes} bytes");
            return meshFail + animFail + animLeftover + animPoolMismatch;
        }

        /// <summary>
        /// textures_manifest.csv written by the textures command: package file, object path, ..., png (relative), result.
        /// Key = "&lt;Package&gt;.&lt;Path&gt;" as our texture references are spelled.
        /// </summary>
        static Dictionary<string, string> LoadTextureManifest(string outDir)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string f = Path.Combine(outDir, "textures_manifest.csv");
            if (!File.Exists(f)) return map;
            string[] header = null;
            foreach (var line in File.ReadLines(f))
            {
                var cols = line.Split(',');
                if (header == null) { header = cols; continue; }
                int iPkg = Array.IndexOf(header, "package"), iPath = Array.IndexOf(header, "path"), iPng = Array.IndexOf(header, "png");
                if (iPkg < 0 || iPath < 0 || iPng < 0 || cols.Length <= Math.Max(iPkg, Math.Max(iPath, iPng))) continue;
                if (cols[iPng].Length == 0) continue;
                string key = Package.PackageNameFromFile(cols[iPkg]) + "." + cols[iPath];
                if (!map.ContainsKey(key)) map[key] = Path.Combine(outDir, cols[iPng].Replace('\\', Path.DirectorySeparatorChar));
            }
            return map;
        }

        /// <summary>Best-effort lookup of a PNG written by the textures area (layout not fixed yet): textures\&lt;Pkg&gt;\[Group\]Name.png.</summary>
        static byte[] FindPng(string texRoot, string path)
        {
            if (path == null || !Directory.Exists(texRoot)) return null;
            var parts = path.Split('.');
            if (parts.Length < 2) return null;
            var candidates = new List<string>
            {
                Path.Combine(texRoot, parts[0], string.Join(Path.DirectorySeparatorChar.ToString(), parts.Skip(1)) + ".png"),
                Path.Combine(texRoot, parts[0], parts[parts.Length - 1] + ".png"),
                Path.Combine(texRoot, parts[0], string.Join(".", parts.Skip(1)) + ".png"),
            };
            foreach (var c in candidates)
                if (File.Exists(c)) return File.ReadAllBytes(c);
            return null;
        }

        static string F(float f) => f.ToString("0.#####", CultureInfo.InvariantCulture);

        static string Csv(params object[] cols) => string.Join(",", cols.Select(c =>
        {
            string s = c switch { null => "", float f => F(f), _ => System.Convert.ToString(c, CultureInfo.InvariantCulture) };
            return s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }));
    }
}
