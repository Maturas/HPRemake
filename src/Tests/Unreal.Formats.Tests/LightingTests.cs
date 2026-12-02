using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Levels.Lighting;
using Unreal.Formats.Script;

namespace Unreal.Formats.Tests;

/// <summary>
/// UE1 (HP1) lighting rebuilt from the light actors and LightBits (docs/specs/ue1-lighting.md). Data tests use
/// Lev_Tut1 (indoor, 3616 lightmaps) and Lev2_HogFront (outdoor, dark lights, NonIncidence, LD_Plane/LD_Ambient).
/// </summary>
public class LightingTests
{
    static readonly object Gate = new();
    static ScriptActorDefaults _defs;
    static readonly Dictionary<string, (LevelMap map, LevelLighting lit)> Cache = new();

    static ScriptActorDefaults Defaults(GameData game)
    {
        lock (Gate) return _defs ??= new ScriptActorDefaults(ClassRegistry.Load(game));
    }

    static (LevelMap map, LevelLighting lit) Build(GameData game, string name, double time = 2.0)
    {
        lock (Gate)
        {
            string key = name + "@" + time;
            if (Cache.TryGetValue(key, out var v)) return v;
            var map = LevelMap.Load(game.Packages, name);
            var lit = LightMapBuilder.Build(map, Defaults(game), new LightingOptions { Time = time });
            return Cache[key] = (map, lit);
        }
    }

    [SkippableFact]
    public void EverySurfaceWithALightmapGetsAnAtlasRect()
    {
        var game = TestData.RequireHP1();
        foreach (var name in new[] { "Lev_Tut1", "Lev2_HogFront" })
        {
            var (map, L) = Build(game, name);
            var m = map.MainModel;
            int lit = 0;
            for (int s = 0; s < m.Surfs.Length; s++)
            {
                if (m.Surfs[s].iLightMap < 0) continue;
                lit++;
                var r = L.Get(s, 0);
                Assert.NotNull(r);
                Assert.Equal(s, r.Surf);
            }
            Assert.Equal(lit, L.Stats.SurfacesWithLightmap);
            // Every visible BSP polygon of a lit surface finds the rect of its own (surface, front zone).
            foreach (var p in BspGeometry.Build(m, null))
                if (p.LightMap >= 0)
                {
                    var r = L.Get(p.Surf, p.FrontZone);
                    Assert.Equal(p.Surf, r.Surf);
                    Assert.Equal(p.FrontZone, r.Zone);
                }
            // Rects (with padding) lie inside their page and do not overlap.
            int P = L.Options.Padding;
            var used = new Dictionary<int, bool[]>();
            foreach (var r in L.Surfaces)
            {
                Assert.InRange(r.X - P, 0, L.PageSize - 1);
                Assert.InRange(r.Y + r.Height + P, 1, L.PageSize);
                Assert.InRange(r.X + r.Width + P, 1, L.PageSize);
                if (!used.TryGetValue(r.Page, out var occ)) used[r.Page] = occ = new bool[L.PageSize * L.PageSize];
                for (int y = r.Y - P; y < r.Y + r.Height + P; y++)
                    for (int x = r.X - P; x < r.X + r.Width + P; x++)
                    {
                        Assert.False(occ[y * L.PageSize + x], $"{name}: overlap at page {r.Page} ({x},{y})");
                        occ[y * L.PageSize + x] = true;
                    }
            }
        }
    }

    [SkippableFact]
    public void TexelCountsMatchTheStoredLightmapSizes()
    {
        var game = TestData.RequireHP1();
        var (map, L) = Build(game, "Lev_Tut1");
        var m = map.MainModel;
        long maskBytes = 0;
        foreach (var r in L.Surfaces)
        {
            var e = m.LightMaps[m.Surfs[r.Surf].iLightMap];
            Assert.Equal(e.UClamp, r.Width);
            Assert.Equal(e.VClamp, r.Height);
            Assert.Equal(e.UClamp * e.VClamp * 3, r.Base7.Length);
            Assert.All(r.LayerIllum, il => Assert.Equal(e.UClamp * e.VClamp, il.Length));
            // The atlas holds 2·L7 at the rect position.
            var page = L.Pages[r.Page];
            int t = (r.Height / 2) * r.Width + r.Width / 2;
            int o = ((r.Y + r.Height / 2) * L.PageSize + r.X + r.Width / 2) * 4;
            Assert.Equal(r.Base7[t * 3] * 2, page[o]);
            Assert.Equal(r.Base7[t * 3 + 2] * 2, page[o + 2]);
        }
        foreach (var lm in LightMapData.All(m)) maskBytes += lm.Masks.Length * (long)lm.Entry.MaskBytes;
        Assert.Equal(m.LightBits.Length, maskBytes);
        Assert.Equal(3616, L.Stats.SurfacesWithLightmap);
        Assert.Equal(115457, L.Stats.Texels);
    }

    [SkippableFact]
    public void MaskedTexelsGetNoLightFromThatLight()
    {
        var game = TestData.RequireHP1();
        var (map, L) = Build(game, "Lev2_HogFront");
        var m = map.MainModel;
        int checkedZero = 0, checkedLit = 0;
        foreach (var r in L.Surfaces.Where((_, i) => i % 7 == 0))
        {
            var lm = LightMapData.Get(m, m.Surfs[r.Surf].iLightMap);
            for (int k = 0; k < lm.Masks.Length; k++)
            {
                int li = r.Lights[k];
                if (li < 0 || L.Lights[li].Opt != LightOpt.Static) continue;
                var light = L.Lights[li];
                var f = r.Facet;
                var setup = LightSurfaceSetup.For(light, f);
                var shadow = ShadowFilter.Filter(m.LightBits, lm.Masks[k].Offset, f.RowBytes, f.VClamp);
                var illum = new byte[f.UClamp * f.VClamp];
                SpatialEffects.Evaluate(light, setup, f, shadow, illum, 2.0);
                for (int v = 0; v < f.VClamp; v++)
                    for (int u = 0; u < f.UClamp; u++)
                    {
                        bool anyLit = false;
                        for (int dv = -1; dv <= 1; dv++)
                            for (int du = -1; du <= 1; du++)
                            {
                                int uu = Math.Clamp(u + du, 0, f.RowBytes * 8 - 1), vv = Math.Clamp(v + dv, 0, f.VClamp - 1);
                                if ((m.LightBits[lm.Masks[k].Offset + vv * f.RowBytes + (uu >> 3)] & (1 << (uu & 7))) != 0) anyLit = true;
                            }
                        if (!anyLit) { Assert.Equal(0, illum[v * f.UClamp + u]); checkedZero++; }
                        else if (illum[v * f.UClamp + u] > 0) checkedLit++;
                    }
            }
        }
        Assert.True(checkedZero > 1000, $"only {checkedZero} masked texels checked");
        Assert.True(checkedLit > 1000);
    }

    [Fact]
    public void ShadowFilterMatchesTheKernel()
    {
        // 16x3 mask, a single lit bit at (5,1): the 3x3 kernel 24/40/24, 40/64/40, 24/40/24 (sum 320) per row,
        // each row floor(255·S/320).
        var bits = new byte[2 * 3];
        bits[1 * 2 + 0] = 1 << 5;
        var f = ShadowFilter.Filter(bits, 0, 2, 3);
        Assert.Equal(255 * 64 / 320, f[1 * 16 + 5]);
        Assert.Equal(255 * 40 / 320, f[1 * 16 + 4]);
        Assert.Equal(255 * 40 / 320, f[0 * 16 + 5]);
        Assert.Equal(255 * 24 / 320, f[2 * 16 + 6]);
        Assert.Equal(0, f[1 * 16 + 7]);
        // Fully lit: 70 + 114 + 70 = 254; a single row loses the third row (written past the buffer): 184.
        var all = Enumerable.Repeat((byte)0xff, 6).ToArray();
        Assert.All(ShadowFilter.Filter(all, 0, 2, 3), b => Assert.Equal(254, b));
        Assert.All(ShadowFilter.Filter(all, 0, 2, 1), b => Assert.Equal(184, b));
        // No mask (dynamic light) = 127.
        Assert.All(ShadowFilter.Filter(null, 0, 1, 2), b => Assert.Equal(127, b));
        // Edge replication: bit 0 lit only → texel 0 sees itself as its left neighbour.
        var edge = new byte[] { 1, 0 };
        Assert.Equal(255 * (40 + 64) / 320 + 255 * (24 + 40) / 320, ShadowFilter.Filter(edge, 0, 2, 1)[0]);
    }

    [Fact]
    public void ColourAndAmbientMatchFGetHSV()
    {
        // FGetHSV(H, S, V) (Engine.dll!0x120a80) computed independently in double precision.
        static (double r, double g, double b) Hsv(int h, int s, int v)
        {
            double x = v * 1.4 / 255, br = Math.Clamp(0.7 / (Math.Sqrt(x) + 0.01) * x, 0, 1);
            double hr, hg, hb;
            if (h < 86) { hr = (85 - h) / 85.0; hg = h / 85.0; hb = 0; }
            else if (h < 171) { hr = 0; hg = (170 - h) / 85.0; hb = (h - 85) / 85.0; }
            else { hr = (h - 170) / 85.0; hg = 0; hb = (255 - h) / 84.0; }
            double sf = s / 255.0;
            return (((1 - hr) * sf + hr) * br, ((1 - hg) * sf + hg) * br, ((1 - hb) * sf + hb) * br);
        }
        foreach (var (h, s, v) in new[] { (170, 100, 20), (32, 200, 50), (0, 255, 255), (28, 200, 255), (255, 0, 128) })
        {
            LightTables.HSV((byte)h, (byte)s, (byte)v, out var r, out var g, out var b);
            var e = Hsv(h, s, v);
            Assert.Equal(e.r, r, 5); Assert.Equal(e.g, g, 5); Assert.Equal(e.b, b, 5);
        }
        // Lev_Tut1 LevelInfo ambient (B20 H170 S100): 7-bit = floor(64·HSV) = (2, 2, 5).
        var z = new ZoneLight { AmbientBrightness = 20, AmbientHue = 170, AmbientSaturation = 100 };
        z.LightmapAmbient(out int ar, out int ag, out int ab);
        var a = Hsv(170, 100, 20);
        Assert.Equal((int)Math.Floor(a.r * 64), ar);
        Assert.Equal((int)Math.Floor(a.g * 64), ag);
        Assert.Equal((int)Math.Floor(a.b * 64), ab);
        // Palette: min(127, (I·floor(c·65536)) >> 16).
        Assert.Equal(127, LightTypes.Palette(254, 0.82f));
        Assert.Equal((100 * (int)Math.Floor(0.3 * 65536)) >> 16, LightTypes.Palette(100, 0.3f));
    }

    [SkippableFact]
    public void HandComputedTexelsMatch()
    {
        // Independent double-precision evaluation of the spec (docs/specs/ue1-lighting.md §4-§6) for every texel
        // of surfaces lit by exactly one static LE_None point light: L7 = min(127, amb + floor(I·c)),
        // I = round(shadow · f(d)·|n·(L-O)|/d) with d = |P-L|/R; allowed ±1 (fixed-point distance in the original).
        var game = TestData.RequireHP1();
        var (map, L) = Build(game, "Lev_Tut1");
        var m = map.MainModel;
        int texels = 0, off = 0;
        foreach (var r in L.Surfaces)
        {
            var on = r.Lights.Where(i => i >= 0 && L.Lights[i].Opt != LightOpt.Skipped).ToArray();
            if (on.Length != 1) continue;
            var l = L.Lights[on[0]];
            if (l.Effect != LightEffect.None || l.Source != LightSourceKind.Point || l.RadiusInner != 0 || l.bDarkLight) continue;
            int k = Array.IndexOf(r.Lights, on[0]);
            var f = r.Facet;
            var lm = m.LightMaps[f.LightMapIndex];
            var shadow = ShadowFilter.Filter(m.LightBits, lm.DataOffset + k * lm.MaskBytes, f.RowBytes, f.VClamp);
            double R = l.WorldRadius;
            double pd = Math.Abs(Vec3.Dot(l.Location - f.Base, f.Normal));
            LightTables.HSV(l.Hue, l.Saturation, 255, out var cr, out var cg, out var cb);
            double br = l.Brightness / 255.0 * L.LevelBrightness;
            L.Zones[r.Zone].LightmapAmbient(out int ar, out int ag, out int ab);
            for (int v = 0; v < f.VClamp; v++)
                for (int u = 0; u < f.UClamp; u++)
                {
                    var p = f.TexelPosition(u, v);
                    double dist = (p - l.Location).Length, d = dist / R;
                    double I = 0;
                    if (d < 1 && shadow[v * f.RowBytes * 8 + u] != 0)
                    {
                        double fall = 2 * d * d * d - 3 * d * d + 1;
                        I = Math.Round(shadow[v * f.RowBytes * 8 + u] * fall * pd / dist);
                    }
                    int er = Math.Min(127, ar + (int)Math.Floor(I * cr * br + 1e-9));
                    int eb = Math.Min(127, ab + (int)Math.Floor(I * cb * br + 1e-9));
                    int t = v * f.UClamp + u;
                    texels++;
                    if (Math.Abs(er - r.Base7[t * 3]) > 1 || Math.Abs(eb - r.Base7[t * 3 + 2]) > 1) off++;
                }
        }
        Assert.True(texels > 200, $"{texels} texels");
        Assert.True(off <= texels / 50, $"{off}/{texels} texels differ by more than 1 from the hand computation");
    }

    [SkippableFact]
    public void TexelsMatchTheOriginalEngine()
    {
        // Values read from the original Render.dll's lightmaps (reflauncher -lmdump, TimeSeconds 2.0):
        // (surface, zone, u, v) → (R, G, B) 7-bit.
        var game = TestData.RequireHP1();
        var (_, L) = Build(game, "Lev_Tut1", 2.0);
        var golden = new (int s, int z, int u, int v, int r, int g, int b)[]
        {
            (7, 8, 0, 4, 5, 5, 7), (407, 2, 3, 1, 19, 21, 39), (802, 0, 0, 4, 27, 27, 36), (1193, 3, 0, 4, 10, 10, 17),
            (1573, 3, 0, 4, 14, 12, 15), (1959, 2, 0, 1, 82, 61, 42), (2336, 11, 0, 1, 11, 10, 17), (2719, 7, 1, 1, 12, 11, 34),
            (3129, 1, 0, 1, 14, 14, 29), (3541, 11, 1, 1, 24, 21, 23),
        };
        foreach (var gld in golden)
        {
            var r = L.Get(gld.s, gld.z);
            int t = gld.v * r.Width + gld.u;
            Assert.Equal((gld.r, gld.g, gld.b), (r.Snapshot7[t * 3], r.Snapshot7[t * 3 + 1], r.Snapshot7[t * 3 + 2]));
        }
        // Whole-map comparison when the reference dump is present (work\ref\hp1\lightmaps, gitignored).
        string dump = TestData.Work(Path.Combine("ref", "hp1", "lightmaps", "Lev_Tut1_ref.bin"));
        if (!File.Exists(dump)) return;
        using var br = new BinaryReader(File.OpenRead(dump));
        br.ReadBytes(4);
        int n = br.ReadInt32();
        float time = br.ReadSingle();
        Assert.Equal(2.0f, time);
        long channels = 0, exact = 0;
        for (int i = 0; i < n; i++)
        {
            int s = br.ReadInt32(), z = br.ReadInt32(), uc = br.ReadInt32(), vc = br.ReadInt32();
            var px = br.ReadBytes(uc * vc * 4);
            var r = L.Get(s, z);
            for (int t = 0; t < uc * vc; t++)
                for (int c = 0; c < 3; c++)
                {
                    channels++;
                    int d = Math.Abs(px[t * 4 + 2 - c] - r.Snapshot7[t * 3 + c]);
                    Assert.True(d <= 1, $"surf {s} texel {t}: diff {d}");
                    if (d == 0) exact++;
                }
        }
        Assert.True(exact >= channels * 0.9999, $"{exact}/{channels} exact");
    }

    [Fact]
    public void LightTypeTimeFunctionsMatchTheDecompiledFormulas()
    {
        static double Sin(int i) => Math.Sin((i & 0x3fff) * 2 * Math.PI / 16384);
        foreach (double t in new[] { 0.0, 0.25, 1.7, 13.37, 120.5 })
        {
            // LT_Pulse (Render.dll!0x6380): x = fistp((float)(T·2293760/P + Phase·256)), 0.6 + 0.39·sin((x>>2)&0x3fff)
            int P = 32, ph = 64;
            int x = (int)Math.Round((double)(float)(t * 2293760.0 / P + ph * 256), MidpointRounding.ToEven);
            Assert.Equal(0.6 + 0.39 * Sin(x >> 2), LightTypes.Factor(LightType.Pulse, (byte)P, (byte)ph, t), 5);
            // LT_SubtlePulse (Render.dll!0x6500): truncation, 0.9 + 0.09·sin
            int xs = (int)Math.Truncate(t * 2293760.0 / 128 + 11 * 256);
            Assert.Equal(0.9 + 0.09 * Sin(xs >> 2), LightTypes.Factor(LightType.SubtlePulse, 128, 11, t), 5);
            // LT_Blink (Render.dll!0x6400): off when fistp((float)(T·2293760/(P+1) + Phase·256)) is odd
            int xb = (int)Math.Round((double)(float)(t * 2293760.0 / 17 + 5 * 256), MidpointRounding.ToEven);
            Assert.Equal((xb & 1) != 0 ? 0f : 1f, LightTypes.Factor(LightType.Blink, 16, 5, t));
            Assert.Equal(0f, LightTypes.Factor(LightType.None, 16, 0, t));
            Assert.Equal(1f, LightTypes.Factor(LightType.Steady, 16, 0, t));
            Assert.Equal(1f, LightTypes.Factor(LightType.BackdropLight, 16, 0, t));
        }
        // LT_Pulse at T = 0, phase 0: sin(0) → 0.6; a quarter period later sin(π/2) → 0.99.
        Assert.Equal(0.6f, LightTypes.Factor(LightType.Pulse, 35, 0, 0.0), 5);
        Assert.Equal(0.99f, LightTypes.Factor(LightType.Pulse, 35, 0, 0.25), 3);
        // LT_Flicker: off below 0.5, else brightness·r; LT_Strobe: off on alternate frames.
        Assert.Equal(0f, LightTypes.Factor(LightType.Flicker, 0, 0, 1, new LightFrameRandom { Flicker = 0.3f }));
        Assert.Equal(0.8f, LightTypes.Factor(LightType.Flicker, 0, 0, 1, new LightFrameRandom { Flicker = 0.8f }));
        Assert.Equal(0f, LightTypes.Factor(LightType.Strobe, 0, 0, 1, new LightFrameRandom { StrobeOff = true }));
        // Brightness clamps to [0,1].
        var l = new LightActor { Type = LightType.Pulse, Brightness = 255, Period = 35 };
        Assert.Equal(0.6f, LightTypes.Brightness(l, 0), 4);
    }

    [SkippableFact]
    public void AnimatedLightsGetLayersAndTimeFunctions()
    {
        var game = TestData.RequireHP1();
        // Find a map with time-varying lights (SubtlePulse / Flicker / waver / SlowWave are used by HP1 maps).
        foreach (var name in new[] { "Lev2_Inc_A", "Lev3_Dungeon", "Lev2_fire1", "Lev3_Troll" })
        {
            var (_, L) = Build(game, name, 0.0);
            if (L.Animated.Count == 0) continue;
            foreach (var a in L.Animated)
                Assert.True(a.Opt == LightOpt.Animated || a.Opt == LightOpt.Dynamic);
            var withLayers = L.Surfaces.Where(s => s.LayerLights.Length > 0).ToList();
            Assert.NotEmpty(withLayers);
            Assert.True(L.LayerGroups >= 1);
            foreach (var s in withLayers)
            {
                var lp = L.LayerPages[s.Page];
                Assert.NotNull(lp);
                for (int k = 0; k < s.LayerLights.Length; k++)
                {
                    Assert.True(L.AnimatedIndexOfLight[s.LayerLights[k]] >= 0);
                    int t = (s.Height / 2) * s.Width + s.Width / 2;
                    int o = ((s.Y + s.Height / 2) * L.PageSize + s.X + s.Width / 2) * 4 + (k & 3);
                    Assert.Equal(s.LayerIllum[k][t], lp[k >> 2][o]);
                }
            }
            return;
        }
        Skip.If(true, "no animated lights found in the sample maps");
    }

    [SkippableFact]
    public void BuildIsFastEnough()
    {
        var game = TestData.RequireHP1();
        Defaults(game);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var map = LevelMap.Load(game.Packages, "Lev2_Inc_A");
        var L = LightMapBuilder.Build(map, Defaults(game));
        Assert.True(sw.ElapsedMilliseconds < 2000, $"{sw.ElapsedMilliseconds} ms");
        Assert.True(L.Pages.Count >= 1);
    }

    [SkippableFact]
    public void MeshLightingSelectsAndShades()
    {
        var game = TestData.RequireHP1();
        var (map, L) = Build(game, "Lev_Tut1");
        var ml = new MeshLighting(L, Defaults(game));
        var start = new Vec3(-619.7073f, -832.0704f, -299.76575f); // PlayerStart0
        var a = ml.Setup(start);
        Assert.True(a.Leaf >= 0);
        Assert.InRange(a.Zone, 0, L.Zones.Length - 1);
        Assert.True(a.Lights.Count(l => l.Light.bStatic) <= 3);
        for (int i = 1; i < a.Lights.Count; i++) Assert.True(a.Lights[i - 1].Key >= a.Lights[i].Key);
        if (a.Lights.Count > 0) Assert.All(a.Lights, l => Assert.True(l.Key >= a.Lights[0].Key / 8));
        // Ambient = 2·ScaleGlow·FGetHSV(zone ambient).
        var z = L.Zones[a.Zone];
        LightTables.HSV(z.AmbientHue, z.AmbientSaturation, z.AmbientBrightness, out var hr, out _, out _);
        Assert.Equal(2 * hr, a.AmbientR, 5);
        MeshLighting.Shade(a, start, new Vec3(0, 0, 1), new Vec3(100, 0, 0), out var r, out var g, out var b);
        Assert.InRange(r, 0f, 1f); Assert.InRange(g, 0f, 1f); Assert.InRange(b, 0f, 1f);
        Assert.True(r >= a.AmbientR - 1e-5 || r == 1f);
        // Unlit: ambient only, no lights.
        var u = ml.Setup(start, unlit: true);
        Assert.Empty(u.Lights);
    }

    static IEnumerable<Vec3> SphereNormals(int n)
    {
        for (int i = 0; i < n; i++)
        {
            float z = 1f - (2f * i + 1f) / n, r = MathF.Sqrt(1f - z * z), t = i * 2.3999632f;
            yield return new Vec3(r * MathF.Cos(t), r * MathF.Sin(t), z);
        }
    }

    [SkippableFact]
    public void MeshOpacityScalesOnlyOnTheSpanBasedDevice()
    {
        // URender::DrawLodMesh multiplies the vertex light by Actor.Opacity only when RenDev.SpanBased (SoftDrv);
        // D3DDrv (the emulated renderer) leaves it. Opacity-1 actors (Harry, Hermione, students) are unchanged either way.
        var game = TestData.RequireHP1();
        foreach (var name in new[] { "Lev_Tut1", "Lev_Tut3" })
        {
            var (map, L) = Build(game, name);
            var ml = new MeshLighting(L, Defaults(game));
            int checkedActors = 0;
            foreach (var act in map.Actors)
            {
                var cls = act.ClassName.ToLowerInvariant();
                if (!(cls.Contains("harry") || cls.Contains("hermione") || cls.Contains("ron") || cls.StartsWith("gen_"))) continue;
                var p = new ActorProps(act, Defaults(game));
                var loc = p.Vector("Location");
                float opacity = p.Float("Opacity", 1f);
                Assert.Equal(1f, opacity);
                var before = ml.Setup(loc, p.Float("ScaleGlow", 1f), p.Byte("AmbientGlow"), p.Bool("bUnlit"), p.Bool("bSpecialLit"), time: 2.0);
                var d3d = ml.Setup(loc, p.Float("ScaleGlow", 1f), p.Byte("AmbientGlow"), p.Bool("bUnlit"), p.Bool("bSpecialLit"), time: 2.0, opacity: opacity, spanBased: false);
                var soft = ml.Setup(loc, p.Float("ScaleGlow", 1f), p.Byte("AmbientGlow"), p.Bool("bUnlit"), p.Bool("bSpecialLit"), time: 2.0, opacity: opacity, spanBased: true);
                foreach (var n in SphereNormals(64))
                {
                    var v = loc + n * 30f;
                    MeshLighting.Shade(before, v, n, v - (loc + new Vec3(300, 0, 50)), out var r0, out var g0, out var b0);
                    MeshLighting.Shade(d3d, v, n, v - (loc + new Vec3(300, 0, 50)), out var r1, out var g1, out var b1);
                    MeshLighting.Shade(soft, v, n, v - (loc + new Vec3(300, 0, 50)), out var r2, out var g2, out var b2);
                    Assert.Equal((r0, g0, b0), (r1, g1, b1));
                    Assert.Equal((r0, g0, b0), (r2, g2, b2));
                }
                checkedActors++;
            }
            Assert.True(checkedActors > 0, name);
        }

        // Lev5_fluffy: the placed fluffy0 has Opacity 255 (ScaleGlow 1.2, AmbientGlow 40, SpecularGlow 1.5).
        var (fmap, F) = Build(game, "Lev5_fluffy");
        var fl = new MeshLighting(F, Defaults(game));
        var fluffy = fmap.Actors.First(a => a.Name == "fluffy0");
        var fp = new ActorProps(fluffy, Defaults(game));
        Assert.Equal(255f, fp.Float("Opacity", 1f));
        var floc = fp.Vector("Location");
        var dd = fl.Setup(floc, fp.Float("ScaleGlow", 1f), fp.Byte("AmbientGlow"), false, false, fp.Float("SpecularGlow", 1f), 170, 2.0,
            opacity: 255f, spanBased: false);
        var ss = fl.Setup(floc, fp.Float("ScaleGlow", 1f), fp.Byte("AmbientGlow"), false, false, fp.Float("SpecularGlow", 1f), 170, 2.0,
            opacity: 255f, spanBased: true);
        Assert.Equal(3, dd.Lights.Count); // Light106, Light167, Light90: 3 static lights (SetupForActor cap)
        var eye = new Vec3(1208.4f, 2140.2f, 26.5f); // PotCam0 at f_meet frame 8205
        float dr = 0, dg = 0, db = 0; int k = 0;
        foreach (var n in SphereNormals(256))
        {
            var v = floc + n * 120f;
            MeshLighting.Shade(dd, v, n, v - eye, out var r1, out var g1, out var b1);
            MeshLighting.Shade(ss, v, n, v - eye, out var r2, out var g2, out var b2);
            dr += r1; dg += g1; db += b1; k++;
            Assert.Equal((1f, 1f, 1f), (r2, g2, b2)); // software: every channel saturates (ambient > 1/255 everywhere)
        }
        Assert.True(dg / k < dr / k); // D3D: the zone's magenta ambient dominates (G lowest)
    }
}
