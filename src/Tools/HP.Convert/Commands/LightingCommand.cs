using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Unreal.Formats.Levels;
using Unreal.Formats.Levels.Lighting;
using Unreal.Formats.Script;
using Unreal.Formats.Textures;

namespace HP.Convert.Commands
{
    /// <summary>
    /// UE1 lighting rebuilt per map (Unreal.Formats.Levels.Lighting): atlas pages as PNG, stats, the surface list
    /// for the reference launcher's lightmap dump (-lmsurfs), a geometry file for the reference renderer
    /// (tools\reflauncher\scripts\lightview.py), and — when work\ref\hp1\lightmaps\&lt;map&gt;_ref.bin exists — a
    /// texel-by-texel comparison with the lightmaps the original engine produced.
    /// </summary>
    public sealed class LightingCommand : ICommand
    {
        public string Name => "lighting";
        public string Description => "UE1 lightmaps per map: atlas PNGs, stats, comparison with reference dumps";
        public int Order => 60;

        public int Run(ConvertContext ctx)
        {
            var dir = ctx.Dir("lighting");
            var refDir = Path.Combine(ctx.Game.Root, "..", "work", "ref", ctx.Game.Game.ToString().ToLowerInvariant(), "lightmaps");
            refDir = Path.GetFullPath(refDir);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var reg = ClassRegistry.Load(ctx.Game);
            var defs = new ScriptActorDefaults(reg);
            ctx.Log($"class registry {sw.ElapsedMilliseconds} ms");

            var maps = ctx.Game.Packages.AllPackageFiles
                .Where(f => f.EndsWith(".unr", StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => ctx.Only == null || n.IndexOf(ctx.Only, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

            int failed = 0;
            using var csv = new StreamWriter(Path.Combine(dir, "lighting_stats.csv"));
            csv.WriteLine("map,load_ms,build_ms,surfaces,rects,texels,pages,page_size,lights,static_refs,animated_refs,dynamic_refs,skipped_refs,layer_groups,ref_rects,ref_exact_rects,ref_channels,ref_exact_pct,ref_le1_pct,ref_max_diff,ref_rects_with_random,ref_rects_with_scripted");
            double worstMs = 0; string worstMap = null;
            foreach (var name in maps)
            {
                try
                {
                    var t0 = System.Diagnostics.Stopwatch.StartNew();
                    var map = LevelMap.Load(ctx.Game.Packages, name);
                    var model = map.MainModel;
                    double loadMs = t0.Elapsed.TotalMilliseconds;
                    if (model == null) { ctx.Log($"{name}: no BSP"); continue; }

                    string refBin = Path.Combine(refDir, name + "_ref.bin");
                    RefDump dump = File.Exists(refBin) ? RefDump.Read(refBin) : null;
                    var opt = new LightingOptions { Time = dump?.Time ?? 0 };
                    var t1 = System.Diagnostics.Stopwatch.StartNew();
                    var L = LightMapBuilder.Build(map, defs, opt);
                    double buildMs = t1.Elapsed.TotalMilliseconds;
                    if (loadMs + buildMs > worstMs) { worstMs = loadMs + buildMs; worstMap = name; }

                    for (int p = 0; p < L.Pages.Count; p++)
                    {
                        PngWriter.WriteRgba(Path.Combine(dir, $"{name}_page{p}.png"), L.PageSize, L.PageSize, Preview(L.Pages[p]));
                        var lp = L.LayerPages[p];
                        if (lp != null)
                            for (int g = 0; g < lp.Length; g++)
                                if (lp[g] != null) PngWriter.WriteRgba(Path.Combine(dir, $"{name}_page{p}_layers{g}.png"), L.PageSize, L.PageSize, Opaque(lp[g]));
                    }
                    using (var w = new StreamWriter(Path.Combine(dir, name + "_surfs.txt")))
                        foreach (var s in L.Surfaces) w.WriteLine($"{s.Surf} {s.Zone}");
                    WriteGeometry(Path.Combine(dir, name + "_geom.bin"), map, L);

                    string cmp = ",,,,,,,";
                    if (dump != null)
                    {
                        var c = Compare(L, dump);
                        cmp = $"{c.Rects},{c.ExactRects},{c.Channels},{F(100.0 * c.Exact / Math.Max(1, c.Channels))},{F(100.0 * c.Le1 / Math.Max(1, c.Channels))},{c.MaxDiff},{c.RandomRects},{c.ScriptedRects}";
                        ctx.Log($"{name}: vs original {c.ExactRects}/{c.Rects} rects exact, {F(100.0 * c.Exact / Math.Max(1, c.Channels))}% channels exact, {F(100.0 * c.Le1 / Math.Max(1, c.Channels))}% within 1, max diff {c.MaxDiff} (not compared: {c.RandomRects} rects with per-frame random lights, {c.ScriptedRects} with script-controlled lights)");
                    }
                    var st = L.Stats;
                    csv.WriteLine($"{name},{F(loadMs)},{F(buildMs)},{st.SurfacesWithLightmap},{st.Rects},{st.Texels},{L.Pages.Count},{L.PageSize},{L.Lights.Count},{st.StaticRefs},{st.AnimatedRefs},{st.DynamicRefs},{st.SkippedRefs},{L.LayerGroups},{cmp}");
                    ctx.Log($"{name}: {st} | load {loadMs:0} ms + build {buildMs:0} ms, {L.Pages.Count} page(s), {L.Animated.Count} animated lights");
                    foreach (var wn in L.Warnings) ctx.Log($"  {name}: {wn}");
                }
                catch (Exception ex)
                {
                    ctx.Fail(name, ex);
                    failed++;
                }
            }
            ctx.Report($"lighting: {maps.Count - failed}/{maps.Count} maps, slowest load+build {worstMs:0} ms ({worstMap}) -> {dir}");
            return failed;
        }

        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>Preview of a base page: the stored value is already the modulation factor (2·L7), shown as is (opaque).</summary>
        static byte[] Preview(byte[] page) => Opaque(page);

        static byte[] Opaque(byte[] rgba)
        {
            var o = (byte[])rgba.Clone();
            for (int i = 3; i < o.Length; i += 4) o[i] = 255;
            return o;
        }

        /// <summary>
        /// Geometry for the reference renderer: per BSP polygon (BspGeometry, visible surfaces) the vertex positions,
        /// atlas page and UVs (page -1 = no lightmap) and the PolyFlags. Little-endian:
        /// "LGEO", int pageSize, int polyCount, then per polygon: int surf, int page, uint polyFlags, int n,
        /// n × (x, y, z, u, v) floats.
        /// </summary>
        static void WriteGeometry(string path, LevelMap map, LevelLighting L)
        {
            var polys = BspGeometry.Build(map.MainModel, null, includeHidden: false);
            using var bw = new BinaryWriter(File.Create(path));
            bw.Write(new[] { (byte)'L', (byte)'G', (byte)'E', (byte)'O' });
            bw.Write(L.PageSize);
            bw.Write(polys.Count);
            foreach (var p in polys)
            {
                var s = p.LightMap >= 0 ? L.Get(p.Surf, p.FrontZone) : null;
                bw.Write(p.Surf);
                bw.Write(s?.Page ?? -1);
                bw.Write(p.PolyFlags);
                bw.Write(p.Vertices.Length);
                foreach (var v in p.Vertices)
                {
                    var uv = s != null ? L.AtlasUV(s, v) : new Vec2(0, 0);
                    bw.Write(v.X); bw.Write(v.Y); bw.Write(v.Z); bw.Write(uv.X); bw.Write(uv.Y);
                }
            }
        }

        sealed class RefDump
        {
            public float Time;
            public List<(int surf, int zone, int uc, int vc, byte[] bgra)> Rects = new List<(int, int, int, int, byte[])>();

            public static RefDump Read(string path)
            {
                using var br = new BinaryReader(File.OpenRead(path));
                br.ReadBytes(4);
                int n = br.ReadInt32();
                var d = new RefDump { Time = br.ReadSingle() };
                for (int i = 0; i < n; i++)
                {
                    int s = br.ReadInt32(), z = br.ReadInt32(), uc = br.ReadInt32(), vc = br.ReadInt32();
                    d.Rects.Add((s, z, uc, vc, br.ReadBytes(uc * vc * 4)));
                }
                return d;
            }
        }

        sealed class CompareResult { public int Rects, ExactRects, MaxDiff, RandomRects, ScriptedRects; public long Channels, Exact, Le1; }

        static CompareResult Compare(LevelLighting L, RefDump d)
        {
            var c = new CompareResult();
            foreach (var (surf, zone, uc, vc, px) in d.Rects)
            {
                var r = L.Get(surf, zone);
                if (r == null || r.Width != uc || r.Height != vc) continue;
                // Not comparable texel by texel: per-frame random lights (Flicker/Strobe/Blink, waver effects) and
                // script-controlled lights (TriggerLight brightness depends on the game state at the dump frame).
                bool random = r.LayerLights.Any(i => L.Lights[i].Type == LightType.Flicker || L.Lights[i].Type == LightType.Strobe ||
                                                    L.Lights[i].Type == LightType.Blink || LightActor.IsWaver(L.Lights[i].Effect));
                bool scripted = r.LayerLights.Any(i => L.Animated[L.AnimatedIndexOfLight[i]].ScriptControlled);
                if (random) { c.RandomRects++; continue; }
                if (scripted) { c.ScriptedRects++; continue; }
                c.Rects++;
                bool exact = true;
                for (int t = 0; t < uc * vc; t++)
                    for (int ch = 0; ch < 3; ch++)
                    {
                        int diff = Math.Abs(px[t * 4 + 2 - ch] - r.Snapshot7[t * 3 + ch]);
                        c.Channels++;
                        if (diff == 0) c.Exact++; else exact = false;
                        if (diff <= 1) c.Le1++;
                        if (diff > c.MaxDiff) c.MaxDiff = diff;
                    }
                if (exact) c.ExactRects++;
            }
            return c;
        }
    }
}
