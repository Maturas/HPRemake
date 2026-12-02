using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels.Lighting
{
    public sealed class LightingOptions
    {
        /// <summary>Atlas page size in texels (square, grown to fit the largest rect); 0 = auto: the smallest power
        /// of two in 256..2048 that holds the map in one page (2048-texel pages otherwise).</summary>
        public int PageSize = 0;
        /// <summary>Border texels around each rect, replicating the edge texels (bilinear sampling).</summary>
        public int Padding = 1;
        /// <summary>LevelInfo.TimeSeconds used for <see cref="SurfaceLightmap.Snapshot7"/> and wave effects.</summary>
        public double Time = 0;
        /// <summary>Evaluate surfaces in parallel (output is identical either way).</summary>
        public bool Parallel = true;
        /// <summary>Keep the per-surface 7-bit values (base and snapshot) for tests/inspection.</summary>
        public bool KeepTexels = true;
    }

    /// <summary>One atlas rect: a surface lightmap seen from one zone (the ambient is per zone).</summary>
    public sealed class SurfaceLightmap
    {
        public int Surf, Zone;
        /// <summary>A mover brush's surface (L60, FB1119): its own UModel (lightmap index, shadow bits) and the mover's
        /// name; null for the level's BSP. The facet and the lights of such a rect are in the brush's own space.</summary>
        public Model Model;
        public string Mover;
        public SurfaceFacet Facet;
        /// <summary>Atlas page and the position of texel (0,0) in it (padding excluded).</summary>
        public int Page, X, Y;
        public int Width => Facet.UClamp;
        public int Height => Facet.VClamp;
        /// <summary>Indices into <see cref="LevelLighting.Lights"/> of the lights on this lightmap (Model.Lights order).</summary>
        public int[] Lights;
        /// <summary>Lights merged into the base (Opt Static), and animated/dynamic ones in layer order.</summary>
        public int[] StaticLights, LayerLights;
        /// <summary>Base 7-bit lightmap (R, G, B per texel, UClamp·VClamp·3): ambient + static lights (cached part).</summary>
        public byte[] Base7;
        /// <summary>Full 7-bit lightmap at <see cref="LightingOptions.Time"/> (Flicker/Strobe/waver at their average).</summary>
        public byte[] Snapshot7;
        /// <summary>Per layer light: illumination bytes (UClamp·VClamp), SlowWave/Interference without the time term.</summary>
        public byte[][] LayerIllum;
    }

    /// <summary>A light whose contribution is re-merged every frame (Opt Animated or Dynamic), with its time function.</summary>
    public sealed class AnimatedLight
    {
        public int LightIndex;
        public LightActor Light;
        public LightOpt Opt;
        /// <summary>bDarkLight: the palette value is subtracted (clamped at 0) instead of added.</summary>
        public bool Subtractive => Light.bDarkLight;
        /// <summary>Per-texel per-frame random waver (I' = floor(I·(a + b·r))): Torch a=.95 b=.05, Fire .8/.2, Watery .6/.4 (smoothed random).</summary>
        public bool Waver => LightActor.IsWaver(Light.Effect);
        /// <summary>SlowWave/Interference: the layer lacks the time-dependent spatial factor (see SpatialEffects.WaveFactor).</summary>
        public bool SpatialWave => Light.Effect == LightEffect.SlowWave || Light.Effect == LightEffect.Interference;

        /// <summary>
        /// Light whose brightness is changed by game script (TriggerLight and other Light subclasses: e.g.
        /// TriggerLight.Tick sets LightBrightness = Alpha·InitialBrightness). Scale the colour with <see cref="ScriptScale"/>.
        /// </summary>
        public bool ScriptControlled => !string.Equals(Light.ClassName, "Light", StringComparison.OrdinalIgnoreCase);
        /// <summary>Gameplay multiplier of LightBrightness (TriggerLight Alpha); 1 = the brightness stored in the map.</summary>
        public float ScriptScale = 1f;

        /// <summary>Palette colour c(t) (R,G,B): contribution = min(127, floor(I·c)) in 7-bit units.</summary>
        public void ColorAt(double time, float levelBrightness, LightFrameRandom rnd, out float r, out float g, out float b)
        {
            float br = LightTypes.Brightness(Light, time, rnd) * ScriptScale;
            if (br > 1f) br = 1f;
            LightTypes.Color(Light, br, levelBrightness, out r, out g, out b);
        }
    }

    /// <summary>
    /// UE1 (HP1) static lighting of a level, rebuilt from the light actors and the stored shadow masks, laid out in
    /// atlas pages for a renderer. See docs/specs/ue1-lighting.md ("API for the Unity side").
    /// </summary>
    public sealed class LevelLighting
    {
        public LevelMap Map { get; internal set; }
        public Model Model { get; internal set; }
        public LightingOptions Options { get; internal set; }
        public List<LightActor> Lights { get; } = new List<LightActor>();
        /// <summary>Per BSP zone index (0..NumZones-1): the zone's lighting (LevelInfo for zone 0 / no zone actor).</summary>
        public ZoneLight[] Zones { get; internal set; }
        /// <summary>LevelInfo.Brightness (multiplies every light colour, not the ambient).</summary>
        public float LevelBrightness { get; internal set; } = 1f;
        public int PageSize { get; internal set; }
        /// <summary>Base atlas pages: RGBA8, value = 2·L7 (so byte/255 is the modulation factor, 0..254/255), A = 255.</summary>
        public List<byte[]> Pages { get; } = new List<byte[]>();
        /// <summary>Layer pages [page][group]: RGBA8 where channel k of group g holds the illumination of a rect's layer 4g+k (null if unused).</summary>
        public List<byte[][]> LayerPages { get; } = new List<byte[][]>();
        public int LayerGroups { get; internal set; }
        public List<SurfaceLightmap> Surfaces { get; } = new List<SurfaceLightmap>();
        /// <summary>L60: per mover (name), one rect per brush surface (null: no lightmap), in the brush's own space.</summary>
        public Dictionary<string, SurfaceLightmap[]> MoverRects { get; } = new Dictionary<string, SurfaceLightmap[]>();
        public List<AnimatedLight> Animated { get; } = new List<AnimatedLight>();
        /// <summary>LightIndex → index into <see cref="Animated"/> (-1 for static lights).</summary>
        public int[] AnimatedIndexOfLight { get; internal set; }
        readonly Dictionary<long, SurfaceLightmap> _bySurfZone = new Dictionary<long, SurfaceLightmap>();
        readonly Dictionary<int, SurfaceLightmap> _bySurf = new Dictionary<int, SurfaceLightmap>();
        public List<string> Warnings { get; } = new List<string>();
        public LightingStats Stats { get; } = new LightingStats();

        /// <summary>The rect of surface <paramref name="surf"/> seen from zone <paramref name="zone"/> (falls back to the surface's first rect).</summary>
        public SurfaceLightmap Get(int surf, int zone)
        {
            if (_bySurfZone.TryGetValue(((long)surf << 8) | (uint)(zone & 0xff), out var s)) return s;
            return _bySurf.TryGetValue(surf, out s) ? s : null;
        }

        /// <summary>
        /// Normalised atlas UV of a world point on a surface: texel (u, v)'s centre is shown exactly at the point the
        /// light manager evaluated for it (texel coordinate u, v), i.e. no half-texel shift. M4.1 finding (ue1-lighting.md
        /// §3/§9): with the shift the Lev_Tut1 staircase (2-texel-thin lightmaps) was 1.3–1.6× too dark; without it the
        /// -whitetex captures agree to mean |diff| 0.65 (v2), 1.53 (v3), 4.0 (Lev2_HogFront v1) of 255, from 26.2 / 28.7 /
        /// 11.4 — so the original device pans the lightmap by half a texel before sampling (D3D texel centres at +0.5).
        /// </summary>
        public Vec2 AtlasUV(SurfaceLightmap s, Vec3 p)
        {
            var tc = s.Facet.TexelCoord(p);
            return new Vec2((s.X + tc.X + 0.5f) / PageSize, (s.Y + tc.Y + 0.5f) / PageSize);
        }

        /// <summary>Atlas UVs for a BSP polygon (BspGeometry) or null when the surface has no lightmap.</summary>
        public Vec2[] AtlasUVs(BspPolygon poly)
        {
            if (poly.LightMap < 0) return null;
            var s = Get(poly.Surf, poly.FrontZone);
            if (s == null) return null;
            var uv = new Vec2[poly.Vertices.Length];
            for (int i = 0; i < uv.Length; i++) uv[i] = AtlasUV(s, poly.Vertices[i]);
            return uv;
        }

        internal void Index(SurfaceLightmap s)
        {
            _bySurfZone[((long)s.Surf << 8) | (uint)(s.Zone & 0xff)] = s;
            if (!_bySurf.ContainsKey(s.Surf)) _bySurf[s.Surf] = s;
        }
    }

    public sealed class LightingStats
    {
        public int SurfacesWithLightmap, Rects, Texels, LightRefs, MissingLights;
        public int StaticRefs, AnimatedRefs, DynamicRefs, SkippedRefs, UnsupportedEffectRefs;
        public int MaxLayersPerRect;
        public double Milliseconds;
        public override string ToString() =>
            $"{SurfacesWithLightmap} lit surfaces, {Rects} rects, {Texels} texels, light refs {LightRefs} (static {StaticRefs}, animated {AnimatedRefs}, dynamic {DynamicRefs}, skipped {SkippedRefs}, missing {MissingLights}, unsupported effect {UnsupportedEffectRefs}), max layers/rect {MaxLayersPerRect}, {Milliseconds:0} ms";
    }

    /// <summary>
    /// A mover brush to light like BSP (owner feedback L60, FB1119: secret wall/floor pieces drawn lighter or darker than
    /// the walls around them). UE1 movers are BSP: each brush surface has its own stored FLightMapIndex — the lights that
    /// reach it and their 1-bit shadow masks (MoverLighting) — and the light manager lights it with the same surface rule
    /// as the level's BSP. Here those lightmaps are rebuilt with <see cref="LightMapBuilder"/>'s own code, the lights moved
    /// into the brush's frame through the brush's placement (<see cref="BrushTransform"/> at the map's stored pose).
    /// </summary>
    public sealed class MoverLightInput
    {
        public string Name;
        public Model Brush;
        public BrushTransform Transform;
        /// <summary>The zone the mover stands in (its ambient).</summary>
        public int Zone;
        /// <summary>FB1119 L63: per stored lightmap of <see cref="Brush"/>, the facet of the polygon it belongs to
        /// (Content.BrushModel.Result.LightMapFacets). Set: <see cref="LevelLighting.MoverRects"/> holds one rect per
        /// lightmap (indexed like Brush.LightMaps); null: the former one-rect-per-surface rule.</summary>
        public PolyFacet[] LightMapFacets;
    }

    /// <summary>The facet vectors of a brush polygon (raw brush space): its lightmap's frame (FB1119 L63).</summary>
    public struct PolyFacet
    {
        public Vec3 Base, TextureU, TextureV, Normal;
        public bool Valid;
    }

    /// <summary>Builds <see cref="LevelLighting"/> for the main BSP of a map (FLightManager::SetupForSurf, Render.dll!0x77e0).</summary>
    public static class LightMapBuilder
    {
        public static LevelLighting Build(LevelMap map, IActorDefaults defaults, LightingOptions options = null) => Build(map, defaults, options, null);

        /// <summary>As <see cref="Build(LevelMap, IActorDefaults, LightingOptions)"/>, plus the surfaces of <paramref name="movers"/>
        /// (<see cref="LevelLighting.MoverRects"/>; L60).</summary>
        public static LevelLighting Build(LevelMap map, IActorDefaults defaults, LightingOptions options, IReadOnlyList<MoverLightInput> movers)
        {
            options ??= new LightingOptions();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new LevelLighting { Map = map, Model = map.MainModel, Options = options, PageSize = options.PageSize };
            var m = res.Model;

            // Actors by export reference.
            var byRef = new Dictionary<int, PlacedActor>();
            foreach (var a in map.Actors) byRef[a.Export.Ref] = a;

            if (map.LevelInfo != null) res.LevelBrightness = new ActorProps(map.LevelInfo, defaults).Float("Brightness", 1f);

            // Zones (AZoneInfo ambient; zone without actor = LevelInfo, UModel::PointRegion Engine.dll!0x12bf50).
            int nz = Math.Max(1, m.Zones.Length);
            res.Zones = new ZoneLight[nz];
            for (int z = 0; z < nz; z++)
            {
                PlacedActor za = null;
                if (z < m.Zones.Length && m.Zones[z].ZoneActor > 0) byRef.TryGetValue(m.Zones[z].ZoneActor, out za);
                za ??= map.LevelInfo;
                res.Zones[z] = za != null ? ZoneLight.From(za, defaults, z) : new ZoneLight { ZoneIndex = z };
            }

            // Lights referenced by the lightmaps.
            var lightIndex = new Dictionary<int, int>();
            int LightIdx(int objRef)
            {
                if (lightIndex.TryGetValue(objRef, out int i)) return i;
                i = -1;
                if (byRef.TryGetValue(objRef, out var a))
                {
                    i = res.Lights.Count;
                    res.Lights.Add(LightActor.From(a, defaults));
                }
                lightIndex[objRef] = i;
                return i;
            }

            // Surfaces and the zones they are seen from (node iZone[1] = front side).
            var zonesOfSurf = new Dictionary<int, List<int>>();
            foreach (var node in m.Nodes)
            {
                if (node.NumVertices < 3 || node.iSurf < 0 || node.iSurf >= m.Surfs.Length) continue;
                if (m.Surfs[node.iSurf].iLightMap < 0) continue;
                if (!zonesOfSurf.TryGetValue(node.iSurf, out var l)) zonesOfSurf[node.iSurf] = l = new List<int>();
                int z = node.iZone1 < nz ? node.iZone1 : 0;
                if (!l.Contains(z)) l.Add(z);
            }

            var rects = new List<SurfaceLightmap>();
            for (int s = 0; s < m.Surfs.Length; s++)
            {
                int lmi = m.Surfs[s].iLightMap;
                if (lmi < 0 || lmi >= m.LightMaps.Length) continue;
                res.Stats.SurfacesWithLightmap++;
                var facet = SurfaceFacet.From(m, s);
                var refs = m.LightActorsOf(m.LightMaps[lmi]);
                var idx = new int[refs.Length];
                for (int k = 0; k < refs.Length; k++)
                {
                    idx[k] = LightIdx(refs[k]);
                    res.Stats.LightRefs++;
                    if (idx[k] < 0) res.Stats.MissingLights++;
                }
                if (!zonesOfSurf.TryGetValue(s, out var zl)) zl = new List<int> { 0 };
                zl.Sort();
                foreach (int z in zl)
                    rects.Add(new SurfaceLightmap { Surf = s, Zone = z, Facet = facet, Lights = idx });
            }

            // L60 (FB1119): mover brushes, lit like BSP from their own stored lightmaps (MoverLightInput). **Not the original
            // (labelled):** the lightmap is built once, at the brush's stored pose; UE1 relights a moving brush every frame.
            if (movers != null)
                foreach (var mv in movers)
                {
                    var b = mv?.Brush;
                    if (b == null || b.IsUE2 || b.Surfs == null || b.LightMaps == null || b.LightMaps.Length == 0) continue;
                    var clones = new Dictionary<int, int>();
                    int CloneIdx(int objRef)
                    {
                        if (clones.TryGetValue(objRef, out int ci)) return ci;
                        ci = -1;
                        int wi = LightIdx(objRef);
                        if (wi >= 0)
                        {
                            var w = res.Lights[wi];
                            ci = res.Lights.Count;
                            res.Lights.Add(w.CloneAt(mv.Transform.ToLocal(w.Location), mv.Transform.RotateInverse(w.Direction)));
                        }
                        clones[objRef] = ci;
                        return ci;
                    }
                    // FB1119 L63: one rect per stored lightmap, in the frame of the polygon it belongs to.
                    if (mv.LightMapFacets != null && mv.LightMapFacets.Length == b.LightMaps.Length)
                    {
                        var perLm = new SurfaceLightmap[b.LightMaps.Length];
                        for (int i = 0; i < b.LightMaps.Length; i++)
                        {
                            var pf = mv.LightMapFacets[i];
                            var lmx = b.LightMaps[i];
                            if (!pf.Valid || lmx.UClamp <= 0 || lmx.VClamp <= 0) continue;
                            var facet = SurfaceFacet.FromVectors(b, i, pf.Base, pf.TextureU, pf.TextureV, pf.Normal);
                            var refs = b.LightActorsOf(lmx);
                            var idx = new int[refs.Length];
                            for (int k = 0; k < refs.Length; k++)
                            {
                                idx[k] = CloneIdx(refs[k]);
                                res.Stats.LightRefs++;
                                if (idx[k] < 0) res.Stats.MissingLights++;
                            }
                            int z = mv.Zone >= 0 && mv.Zone < nz ? mv.Zone : 0;
                            var r = new SurfaceLightmap { Surf = i, Zone = z, Facet = facet, Lights = idx, Model = b, Mover = mv.Name };
                            perLm[i] = r;
                            rects.Add(r);
                        }
                        if (mv.Name != null) res.MoverRects[mv.Name] = perLm;
                        continue;
                    }
                    if (b.LightMaps.Length != b.Surfs.Length) continue;
                    var list = new SurfaceLightmap[b.Surfs.Length];
                    for (int s = 0; s < b.Surfs.Length; s++)
                    {
                        var sf = b.Surfs[s];
                        int lmi = sf.iLightMap >= 0 && sf.iLightMap < b.LightMaps.Length ? sf.iLightMap : s;
                        var lmx = b.LightMaps[lmi];
                        if (lmx.UClamp <= 0 || lmx.VClamp <= 0 || sf.vNormal < 0 || sf.vTextureU < 0 || sf.vTextureV < 0 || sf.pBase < 0) continue;
                        var facet = SurfaceFacet.From(b, s, lmi);
                        var refs = b.LightActorsOf(lmx);
                        var idx = new int[refs.Length];
                        for (int k = 0; k < refs.Length; k++)
                        {
                            idx[k] = CloneIdx(refs[k]);
                            res.Stats.LightRefs++;
                            if (idx[k] < 0) res.Stats.MissingLights++;
                        }
                        int z = mv.Zone >= 0 && mv.Zone < nz ? mv.Zone : 0;
                        var r = new SurfaceLightmap { Surf = s, Zone = z, Facet = facet, Lights = idx, Model = b, Mover = mv.Name };
                        list[s] = r;
                        rects.Add(r);
                    }
                    if (mv.Name != null) res.MoverRects[mv.Name] = list;
                }

            // Light classification.
            res.AnimatedIndexOfLight = new int[res.Lights.Count];
            for (int i = 0; i < res.Lights.Count; i++)
            {
                res.AnimatedIndexOfLight[i] = -1;
                var o = res.Lights[i].Opt;
                if (o == LightOpt.Animated || o == LightOpt.Dynamic)
                {
                    res.AnimatedIndexOfLight[i] = res.Animated.Count;
                    res.Animated.Add(new AnimatedLight { LightIndex = i, Light = res.Lights[i], Opt = o });
                }
            }

            // Texels.
            void Do(int r) => Compute(res, rects[r], options);
            if (options.Parallel) System.Threading.Tasks.Parallel.For(0, rects.Count, Do);
            else for (int r = 0; r < rects.Count; r++) Do(r);

            foreach (var r in rects)
            {
                res.Stats.Rects++;
                res.Stats.Texels += r.Width * r.Height;
                foreach (int li in r.Lights)
                {
                    if (li < 0) continue;
                    var l = res.Lights[li];
                    switch (l.Opt)
                    {
                        case LightOpt.Static: res.Stats.StaticRefs++; break;
                        case LightOpt.Animated: res.Stats.AnimatedRefs++; break;
                        case LightOpt.Dynamic: res.Stats.DynamicRefs++; break;
                        default: res.Stats.SkippedRefs++; break;
                    }
                    if (l.Opt != LightOpt.Skipped && SpatialEffects.KindOf(l.Effect) == SpatialEffects.Kind.Unsupported) res.Stats.UnsupportedEffectRefs++;
                }
                res.Stats.MaxLayersPerRect = Math.Max(res.Stats.MaxLayersPerRect, r.LayerLights.Length);
            }
            if (res.Stats.UnsupportedEffectRefs > 0)
                res.Warnings.Add($"{res.Stats.UnsupportedEffectRefs} light refs use a spatial effect not ported (evaluated as LE_None)");

            Pack(res, rects, options);
            if (!options.KeepTexels)
                foreach (var r in rects) { r.Base7 = null; r.Snapshot7 = null; r.LayerIllum = null; }
            res.Stats.Milliseconds = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        /// <summary>
        /// One surface lightmap: ambient, then the Opt-Static lights in list order (base, cached by the original),
        /// then the per-frame lights (snapshot), each merged with the 7-bit saturating add (or subtract for
        /// bDarkLight) of FLightManager's merge (Render.dll!0x3420).
        /// </summary>
        static void Compute(LevelLighting res, SurfaceLightmap r, LightingOptions opt)
        {
            var m = r.Model ?? res.Model;
            var f = r.Facet;
            int n = f.UClamp * f.VClamp;
            var lm = new byte[n * 3];
            res.Zones[r.Zone].LightmapAmbient(out int ar, out int ag, out int ab);
            for (int i = 0; i < n; i++) { lm[i * 3] = (byte)ar; lm[i * 3 + 1] = (byte)ag; lm[i * 3 + 2] = (byte)ab; }

            var lmIndex = m.LightMaps[f.LightMapIndex];
            int maskBytes = lmIndex.MaskBytes;
            var stat = new List<int>();
            var layers = new List<int>();
            var layerIllum = new List<byte[]>();
            var illum = new byte[n];
            for (int k = 0; k < r.Lights.Length; k++)
            {
                int li = r.Lights[k];
                if (li < 0) continue;
                var l = res.Lights[li];
                var o = l.Opt;
                if (o == LightOpt.Skipped) continue;
                var setup = LightSurfaceSetup.For(l, f);
                // Shadow mask k of this lightmap (SetupForSurf: ShadowBits = LightBits + DataOffset + k·MaskBytes);
                // movable lights (Opt Dynamic) are applied without it.
                byte[] shadow = o == LightOpt.Dynamic
                    ? ShadowFilter.Filter(null, 0, f.RowBytes, f.VClamp)
                    : ShadowFilter.Filter(m.LightBits, lmIndex.DataOffset + k * maskBytes, f.RowBytes, f.VClamp);
                if (o == LightOpt.Static)
                {
                    Array.Clear(illum, 0, n);
                    SpatialEffects.Evaluate(l, setup, f, shadow, illum, opt.Time);
                    float br = LightTypes.Brightness(l, opt.Time);
                    LightTypes.Color(l, br, res.LevelBrightness, out var cr, out var cg, out var cb);
                    Merge(lm, illum, f, setup, cr, cg, cb, l.bDarkLight);
                    stat.Add(li);
                }
                else
                {
                    var layer = new byte[n];
                    SpatialEffects.Evaluate(l, setup, f, shadow, layer, opt.Time, timeFactor: false);
                    layers.Add(li);
                    layerIllum.Add(layer);
                }
            }
            r.StaticLights = stat.ToArray();
            r.LayerLights = layers.ToArray();
            r.LayerIllum = layerIllum.ToArray();
            r.Base7 = lm;

            // Snapshot at opt.Time (time-average for the per-frame random parts).
            var snap = (byte[])lm.Clone();
            for (int k = 0; k < layers.Count; k++)
            {
                var l = res.Lights[layers[k]];
                var setup = LightSurfaceSetup.For(l, f);
                byte[] il = layerIllum[k];
                if (l.Effect == LightEffect.SlowWave || l.Effect == LightEffect.Interference)
                {
                    il = new byte[n];
                    byte[] shadow = l.Opt == LightOpt.Dynamic
                        ? ShadowFilter.Filter(null, 0, f.RowBytes, f.VClamp)
                        : ShadowFilter.Filter(m.LightBits, lmIndex.DataOffset + Array.IndexOf(r.Lights, layers[k]) * maskBytes, f.RowBytes, f.VClamp);
                    SpatialEffects.Evaluate(l, setup, f, shadow, il, opt.Time);
                }
                float br = LightTypes.Brightness(l, opt.Time, LightFrameRandom.Average);
                LightTypes.Color(l, br, res.LevelBrightness, out var cr, out var cg, out var cb);
                Merge(snap, il, f, setup, cr, cg, cb, l.bDarkLight);
            }
            r.Snapshot7 = snap;
        }

        /// <summary>Saturating 7-bit merge of one light's palette into the lightmap over its rectangle (Render.dll!0x3420).</summary>
        public static void Merge(byte[] lm, byte[] illum, SurfaceFacet f, in LightSurfaceSetup s, float cr, float cg, float cb, bool dark)
        {
            if (s.MaxU - s.MinU < 1) return;
            int sr = LightTables.Fistp((double)(cr * 65536.0f) - 0.5), sg = LightTables.Fistp((double)(cg * 65536.0f) - 0.5),
                sb = LightTables.Fistp((double)(cb * 65536.0f) - 0.5);
            if (sr < 0) sr = 0; if (sg < 0) sg = 0; if (sb < 0) sb = 0;
            for (int v = s.MinV; v < s.MaxV; v++)
                for (int u = s.MinU; u < s.MaxU; u++)
                {
                    int t = v * f.UClamp + u, i = illum[t];
                    int pr = Math.Min(127, (int)(((long)i * sr) >> 16)), pg = Math.Min(127, (int)(((long)i * sg) >> 16)),
                        pb = Math.Min(127, (int)(((long)i * sb) >> 16));
                    int o = t * 3;
                    if (!dark)
                    {
                        lm[o] = (byte)Math.Min(127, lm[o] + pr);
                        lm[o + 1] = (byte)Math.Min(127, lm[o + 1] + pg);
                        lm[o + 2] = (byte)Math.Min(127, lm[o + 2] + pb);
                    }
                    else
                    {
                        // bDarkLight: one 32-bit subtraction of the packed BGRA dwords, then bytes with bit 7 set
                        // (negative) are cleared (Render.dll!0x3420: v = L - P; m = v & 0x80808080;
                        // v &= ~(2m - (m >> 7))). A byte that goes negative borrows 1 from the next byte up
                        // (B → G → R), so the subtraction is not per-channel.
                        uint L = (uint)(lm[o + 2] | (lm[o + 1] << 8) | (lm[o] << 16));
                        uint Pp = (uint)(pb | (pg << 8) | (pr << 16));
                        uint d = unchecked(L - Pp);
                        uint mk = d & 0x80808080u;
                        if (mk != 0) d &= ~unchecked(mk * 2 - (mk >> 7));
                        lm[o + 2] = (byte)(d & 0xff);
                        lm[o + 1] = (byte)((d >> 8) & 0xff);
                        lm[o] = (byte)((d >> 16) & 0xff);
                    }
                }
        }

        /// <summary>Shelf packing of the rects (tallest first) into square pages, with replicated borders.</summary>
        static void Pack(LevelLighting res, List<SurfaceLightmap> rects, LightingOptions opt)
        {
            int P = opt.Padding;
            var order = new List<SurfaceLightmap>(rects);
            order.Sort((a, b) =>
            {
                int c = b.Height.CompareTo(a.Height);
                if (c == 0) c = b.Width.CompareTo(a.Width);
                if (c == 0) c = a.Surf.CompareTo(b.Surf);
                if (c == 0) c = a.Zone.CompareTo(b.Zone);
                return c;
            });
            int minS = 1;
            foreach (var r in rects)
                while (r.Width + 2 * P > minS || r.Height + 2 * P > minS) minS *= 2;
            int S, pages;
            if (opt.PageSize > 0)
            {
                S = Math.Max(opt.PageSize, minS);
                pages = Shelf(order, S, P);
            }
            else
            {
                // Auto: the smallest power of two from 256 to 2048 that holds the whole map in one page.
                S = Math.Max(256, minS);
                while ((pages = Shelf(order, S, P)) > 1 && S < 2048) S *= 2;
            }
            res.PageSize = S;
            for (int i = 0; i < pages; i++)
            {
                res.Pages.Add(new byte[S * S * 4]);
                res.LayerPages.Add(null);
            }
            int maxLayers = 0;
            foreach (var r in rects) maxLayers = Math.Max(maxLayers, r.LayerLights.Length);
            res.LayerGroups = (maxLayers + 3) / 4;

            foreach (var r in rects)
            {
                var page8 = res.Pages[r.Page];
                Blit(page8, S, r, P, (u, v, c) => c < 3 ? (byte)(r.Base7[(v * r.Width + u) * 3 + c] * 2) : (byte)255, 4);
                if (r.LayerLights.Length > 0)
                {
                    var lp = res.LayerPages[r.Page] ??= new byte[res.LayerGroups][];
                    for (int k = 0; k < r.LayerLights.Length; k++)
                    {
                        int g = k >> 2, ch = k & 3;
                        lp[g] ??= new byte[S * S * 4];
                        var il = r.LayerIllum[k];
                        BlitChannel(lp[g], S, r, P, ch, (u, v) => il[v * r.Width + u]);
                    }
                }
                if (r.Model == null) res.Index(r);   // mover rects are found through MoverRects (their surfaces are the brush's)
                res.Surfaces.Add(r);
            }
        }

        static int Shelf(List<SurfaceLightmap> order, int S, int P)
        {
            int pages = 0, x = 0, y = 0, shelf = 0;
            foreach (var r in order)
            {
                int w = r.Width + 2 * P, h = r.Height + 2 * P;
                if (pages == 0 || x + w > S) { x = 0; y += shelf; shelf = 0; }
                if (pages == 0 || y + h > S) { pages++; x = 0; y = 0; shelf = 0; }
                r.Page = pages - 1; r.X = x + P; r.Y = y + P;
                x += w;
                if (h > shelf) shelf = h;
            }
            return pages;
        }

        static void Blit(byte[] page, int S, SurfaceLightmap r, int P, Func<int, int, int, byte> texel, int channels)
        {
            for (int y = -P; y < r.Height + P; y++)
            {
                int v = Math.Min(Math.Max(y, 0), r.Height - 1);
                for (int x = -P; x < r.Width + P; x++)
                {
                    int u = Math.Min(Math.Max(x, 0), r.Width - 1);
                    int o = ((r.Y + y) * S + (r.X + x)) * 4;
                    for (int c = 0; c < channels; c++) page[o + c] = texel(u, v, c);
                }
            }
        }

        static void BlitChannel(byte[] page, int S, SurfaceLightmap r, int P, int ch, Func<int, int, byte> texel)
        {
            for (int y = -P; y < r.Height + P; y++)
            {
                int v = Math.Min(Math.Max(y, 0), r.Height - 1);
                for (int x = -P; x < r.Width + P; x++)
                {
                    int u = Math.Min(Math.Max(x, 0), r.Width - 1);
                    page[((r.Y + y) * S + (r.X + x)) * 4 + ch] = texel(u, v);
                }
            }
        }
    }
}
