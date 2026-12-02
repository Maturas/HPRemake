using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HPRemake.Content;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace HPRemake.Tour
{
    /// <summary>
    /// Automated sweep (M1.md §4): loads every asset through the same factories the browser uses — texture decode +
    /// upload, procedural parameter views, sound/music decode + AudioClip, mesh upload + rig + every sequence sampled
    /// (start, middle, end), fonts — and logs every error. Output: work\tour\m1\sweep.txt (+ sweep_errors.txt).
    /// </summary>
    public static class AssetSweep
    {
        public sealed class Result
        {
            public readonly Dictionary<AssetKind, int> Ok = new Dictionary<AssetKind, int>();
            public readonly Dictionary<AssetKind, int> Failed = new Dictionary<AssetKind, int>();
            public int Procedural, Sequences, SequenceSamples, Notifies, MaxInfluences;
            public readonly List<string> Errors = new List<string>();
            /// <summary>Data facts that are not load errors (the engine copes with them the same way).</summary>
            public readonly List<string> Notes = new List<string>();
            public double Seconds;
            public int TotalFailed => Failed.Values.Sum();
        }

        public static Result Run(string outDir = null, Action<string> log = null, IEnumerable<AssetKind> kinds = null)
        {
            log ??= s => Debug.Log("[Sweep] " + s);
            var src = GameContentSource.Shared ?? throw new InvalidOperationException("HP1 data not found");
            outDir ??= TourRunner.DefaultOutDir("m1");
            Directory.CreateDirectory(outDir);
            var res = new Result();
            var sw = Stopwatch.StartNew();
            var want = new HashSet<AssetKind>(kinds ?? new[] { AssetKind.Texture, AssetKind.Font, AssetKind.Sound, AssetKind.Music, AssetKind.Mesh });
            void Ok(AssetKind k) => res.Ok[k] = res.Ok.TryGetValue(k, out int n) ? n + 1 : 1;
            void Fail(AssetEntry e, Exception ex)
            {
                res.Failed[e.Kind] = res.Failed.TryGetValue(e.Kind, out int n) ? n + 1 : 1;
                res.Errors.Add($"{e.Kind} {e.Key} ({e.File}): {ex.GetType().Name}: {ex.Message}");
            }

            // ---- textures: decode in parallel, upload on this thread -----------------------------------------
            if (want.Contains(AssetKind.Texture))
            {
                var all = src.CatalogOf(AssetKind.Texture).ToList();
                log($"textures: {all.Count}");
                foreach (var chunk in Chunks(all, 256))
                {
                    var tasks = chunk.Select(e => (e, t: src.Textures.DecodeAsync(e))).ToList();
                    foreach (var (e, t) in tasks)
                    {
                        try
                        {
                            var a = src.Textures.Get(e);
                            if (a?.Texture == null) throw new Exception("no texture");
                            if (a.Data.Procedural != null)
                            {
                                res.Procedural++;
                                if (a.Data.Procedural.Parameters == null) throw new Exception("procedural without parameter view");
                            }
                            if (a.Data.Indices != null && a.IndexTexture == null) throw new Exception("index view failed");
                            Ok(AssetKind.Texture);
                        }
                        catch (Exception ex) { Fail(e, Unwrap(ex)); }
                    }
                    src.Textures.Clear();
                }
            }

            if (want.Contains(AssetKind.Font))
                foreach (var e in src.CatalogOf(AssetKind.Font))
                {
                    try
                    {
                        var f = src.Fonts.Get(e);
                        if (!f.Font.IsTrueType)
                        {
                            for (int i = 0; i < f.PageTextures.Length; i++)
                                if (f.PageTextures[i] == null) throw new Exception($"page {i} texture missing");
                            var sample = FontFactory.RenderText(f, "Harry Potter 123");
                            if (sample != null) UnityObjects.Destroy(sample);
                        }
                        Ok(AssetKind.Font);
                    }
                    catch (Exception ex) { Fail(e, Unwrap(ex)); }
                }
            src.Fonts.Clear();
            src.Textures.Clear();

            // ---- sounds and music ---------------------------------------------------------------------------
            foreach (var kind in new[] { AssetKind.Sound, AssetKind.Music })
            {
                if (!want.Contains(kind)) continue;
                var all = src.CatalogOf(kind).ToList();
                log($"{kind}: {all.Count}");
                foreach (var chunk in Chunks(all, 128))
                {
                    var tasks = chunk.Select(e => (e, t: src.Audio.DecodeAsync(e))).ToList();
                    foreach (var (e, t) in tasks)
                    {
                        try
                        {
                            var a = src.Audio.Get(e);
                            if (a?.Clip == null) throw new Exception("no clip");
                            if (a.Data.Pcm.Frames == 0 && a.Data.StoredDuration > 0) throw new Exception("empty decode");
                            Ok(kind);
                        }
                        catch (Exception ex) { Fail(e, Unwrap(ex)); }
                    }
                    src.Audio.Clear();
                }
            }

            // ---- meshes: upload, rig, every sequence at start/middle/end ------------------------------------
            if (want.Contains(AssetKind.Mesh))
            {
                var all = src.CatalogOf(AssetKind.Mesh).ToList();
                log($"meshes: {all.Count}");
                Parallel.ForEach(all, e => { try { src.Meshes.DecodeAsync(e.Package + "." + e.Path).Wait(); } catch { } });
                foreach (var e in all)
                {
                    GameObject root = null;
                    try
                    {
                        var asset = src.Meshes.Get(e.Package + "." + e.Path) ?? throw new Exception("not found");
                        root = new GameObject("sweep");
                        var mats = LevelBuilder.BuildMeshMaterials(src, asset, null, null, 0);
                        var anim = MeshFactory.Instantiate(asset, mats, root.transform, 1f);
                        // Data facts (M0 meshes.csv shows them too): animations with 0 sequences, and DefaultAnimation links
                        // whose bones share no name with the mesh — USkeletalMesh::ApplyAnim (Engine.dll!0x11b710) then
                        // leaves every bone at its RefSkeleton pose ("missing bone animation link"). Not load errors.
                        if (asset.Data.IsSkeletal && asset.Data.Animation != null && asset.Data.Evaluator == null)
                            res.Notes.Add($"{e.Key}: animation {asset.Data.AnimationPath} has no sequences (reference pose)");
                        if (asset.Data.Evaluator != null && asset.Data.Evaluator.UnmatchedBones.Count == asset.Data.Skeletal.RefSkeleton.Length)
                            res.Notes.Add($"{e.Key}: no bone of {asset.Data.AnimationPath} matches the mesh (reference pose)");
                        for (int s = 0; s < asset.SequenceCount; s++)
                        {
                            res.Sequences++;
                            res.Notifies += asset.Sequence(s).Notifys.Count;
                            anim.Sequence = s;
                            float len = anim.Length;
                            foreach (float t in new[] { 0f, len * 0.5f, len })
                            {
                                anim.Time = t;
                                anim.Apply();
                                res.SequenceSamples++;
                                if (anim.Bones != null)
                                    foreach (var b in anim.Bones)
                                        if (float.IsNaN(b.localPosition.x) || float.IsNaN(b.localRotation.w)) throw new Exception($"NaN pose in {asset.Sequence(s).Name} at {t}");
                            }
                        }
                        Ok(AssetKind.Mesh);
                    }
                    catch (Exception ex) { Fail(e, Unwrap(ex)); }
                    finally { if (root != null) UnityEngine.Object.DestroyImmediate(root); }
                }
                src.ClearUnityObjects();
            }

            res.Seconds = sw.Elapsed.TotalSeconds;
            var sb = new StringBuilder();
            sb.AppendLine($"M1 asset sweep, {DateTime.Now:yyyy-MM-dd HH:mm}, {res.Seconds:0.0} s");
            foreach (AssetKind k in Enum.GetValues(typeof(AssetKind)))
            {
                if (k == AssetKind.Map) continue;
                res.Ok.TryGetValue(k, out int ok);
                res.Failed.TryGetValue(k, out int bad);
                if (ok + bad > 0) sb.AppendLine($"{k}: {ok} ok, {bad} failed");
            }
            sb.AppendLine($"procedural textures: {res.Procedural}; mesh sequences: {res.Sequences} ({res.SequenceSamples} poses sampled), notifies: {res.Notifies}");
            sb.AppendLine($"notes (data facts, not errors): {res.Notes.Count}");
            foreach (var n in res.Notes) sb.AppendLine("  " + n);
            sb.AppendLine($"errors: {res.Errors.Count}");
            foreach (var er in res.Errors) sb.AppendLine("  " + er);
            File.WriteAllText(Path.Combine(outDir, "sweep.txt"), sb.ToString());
            log(sb.ToString());
            return res;
        }

        static Exception Unwrap(Exception ex) => ex is AggregateException a && a.InnerException != null ? a.InnerException : ex;

        static IEnumerable<List<T>> Chunks<T>(List<T> l, int n)
        {
            for (int i = 0; i < l.Count; i += n) yield return l.GetRange(i, Math.Min(n, l.Count - i));
        }
    }
}
