using System;
using System.Collections.Generic;

namespace Unreal.Formats.Levels.Lighting
{
    /// <summary>A UE2 light as FDynamicLight sees it after Update (H3.3).</summary>
    public struct Ue2Light
    {
        public Vec3 Location;
        /// <summary>Rotation.Vector() (spot/sun lights).</summary>
        public Vec3 Direction;
        public byte LightType, Effect, Brightness, Hue, Saturation, Cone;
        /// <summary>WorldLightRadius = 25·(LightRadius + 1).</summary>
        public float Radius;
        /// <summary>Colour (R,G,B): FGetHSV(Hue, Saturation, 255) · LightBrightness/255 (see <see cref="Ue2Lighting.ColorOf"/>).</summary>
        public float R, G, B;
    }

    /// <summary>
    /// UE2 static lighting for HP3 levels (H3.3, docs/milestones/H3.3.md). HP3 stores no BSP lightmap texels: the engine
    /// rebuilds them at load from each lightmap's per-light 1-bit visibility masks (H3.1 finding). This rebuilds them with
    /// the HP3 light equations:
    /// • FDynamicLight::SampleIntensity (HP3 Engine.dll !0x104aa5a0) per effect — default point light (thunk 0x104aa4d0):
    ///   2·cosθ·(2A³ − 3A² + 1), A = dist/Radius; LE_Cylinder 2·max(0, 1 − (dx²+dy²)/R²); LE_NonIncidence
    ///   2·sqrt(1.02 − dist/R) (front side only); LE_QuadraticNonIncidence R²/(8·dist²); LE_Spotlight/LE_StaticSpot the
    ///   point term × ((cos/dist)·k − c·k)², c = 1 − LightCone/256, k = 1/(1 − c); LE_Sunlight −2·(N·Dir) when facing.
    /// • Colour (FDynamicLight::Update !0x104adce0): FGetHSV(Hue, Saturation) × brightness, steady lights only (the light
    ///   type's time function is taken at its mean: pulse/flicker/strobe as steady) — **Not the original (approximation)**.
    /// • Texel centre (x+½, y+½) of a lightmap → world = Origin + XAxis·(x+½) + YAxis·(y+½) (WorldToLightMap's inverse on
    ///   the surface: checked on HP3_Adv1Express, H3.3); visibility bit of light k = Bits[(y−MinY)·⌈w/8⌉ + (x−MinX)/8] bit
    ///   (x−MinX)&amp;7 inside the light's rectangle (Ints[3..6] = MinX, MinY, MaxX, MaxY), 0 outside.
    /// • Zone ambient FGetHSV(AmbientHue, AmbientSaturation, AmbientBrightness) is added — **uncertain** (UE2 may apply the
    ///   zone ambient at draw time instead).
    /// Output: RGB per texel as irradiance/2 in 0..255 (texel 128 = 1.0), so the shader multiplies by 2 (overbright up to 2×,
    /// the UE2 modulate-2× convention — **uncertain**).
    /// </summary>
    public static class Ue2Lighting
    {
        public const byte LE_StaticSpot = 8, LE_Spotlight = 12, LE_NonIncidence = 13, LE_Cylinder = 17, LE_Sunlight = 19, LE_QuadraticNonIncidence = 20;

        /// <summary>FGetHSV(Hue, Saturation, 255)·Brightness/255 (UE1/UE2 FDynamicLight colour; LevelInfo.Brightness 1).</summary>
        public static void ColorOf(ref Ue2Light l)
        {
            LightTables.HSV(l.Hue, l.Saturation, 255, out var r, out var g, out var b);
            float k = l.Brightness / 255f;
            l.R = r * k; l.G = g * k; l.B = b * k;
        }

        /// <summary>FDynamicLight::SampleIntensity (HP3 Engine.dll !0x104aa5a0) at <paramref name="p"/> with normal <paramref name="n"/>.</summary>
        public static float SampleIntensity(in Ue2Light l, Vec3 p, Vec3 n)
        {
            switch (l.Effect)
            {
                case LE_Sunlight:
                {
                    float d = Vec3.Dot(n, l.Direction);
                    return d < 0f ? -2f * d : 0f;
                }
                case LE_Cylinder:
                {
                    var v = l.Location - p;
                    if (v.Length >= l.Radius) return 0f;
                    float f = 1f - (v.X * v.X + v.Y * v.Y) / (l.Radius * l.Radius);
                    return f <= 0f ? 0f : 2f * f;
                }
                case LE_NonIncidence:
                {
                    var v = l.Location - p;
                    float dist = v.Length;
                    if (Vec3.Dot(v, n) > 0f && dist < l.Radius) return 2f * (float)Math.Sqrt(Math.Max(0.0, 1.02 - dist / l.Radius));
                    return 0f;
                }
                case LE_QuadraticNonIncidence:
                {
                    var v = l.Location - p;
                    float d2 = Vec3.Dot(v, v), r2 = l.Radius * l.Radius;
                    if (Vec3.Dot(v, n) > 0f && d2 < r2) return r2 / (d2 * 8f);
                    return 0f;
                }
                case LE_Spotlight:
                case LE_StaticSpot:
                {
                    var v = l.Location - p;
                    float dist = v.Length;
                    float baseI = Point(dist, l.Radius, v, n);
                    if (baseI <= 0f) return 0f;
                    float c = 1f - l.Cone * 0.00390625f;
                    float k = 1f / (1f - c);
                    float cosA = -Vec3.Dot(v, l.Direction);
                    if (cosA > 0f && c * c * dist * dist < cosA * cosA)
                    {
                        float s = cosA / dist * k - k * c;
                        return s * s * baseI;
                    }
                    return 0f;
                }
                default:
                {
                    var v = l.Location - p;
                    return Point(v.Length, l.Radius, v, n);
                }
            }
        }

        /// <summary>thunk 0x104aa4d0: 2·(L·N/dist)·(2A³ − 3A² + 1) for dist &lt; Radius and L·N &gt; 0 (L unnormalised).</summary>
        static float Point(float dist, float radius, Vec3 l, Vec3 n)
        {
            float dot = Vec3.Dot(l, n);
            if (!(dot > 0f) || !(dist < radius) || dist <= 0f) return 0f;
            float a = dist / radius;
            float fall = 2f * a * a * a - 3f * a * a + 1f;
            return 2f * (dot / dist) * fall;
        }

        /// <summary>Visibility bit of a lightmap texel for one light (0 outside the light's rectangle).</summary>
        public static bool Visible(in LightVisibility v, int x, int y)
        {
            if (v.Bits == null || v.Ints == null || v.Ints.Length < 7) return false;
            int minX = v.Ints[3], minY = v.Ints[4], maxX = v.Ints[5], maxY = v.Ints[6];
            if (x < minX || x > maxX || y < minY || y > maxY) return false;
            int w = Math.Max(v.Ints[0], maxX - minX + 1);
            int stride = (w + 7) >> 3;
            int bx = x - minX, by = y - minY;
            int i = by * stride + (bx >> 3);
            return i >= 0 && i < v.Bits.Length && (v.Bits[i] >> (bx & 7) & 1) != 0;
        }

        /// <summary>Size of each lightmap page (max texel extent of its lightmaps, rounded up to a power of two, at least 16).</summary>
        public static int[] PageSizes(Model m)
        {
            int pages = m.LightMapTextures.Length;
            foreach (var lm in m.Ue2LightMaps) pages = Math.Max(pages, lm.iTexture + 1);
            var size = new int[pages];
            foreach (var lm in m.Ue2LightMaps)
            {
                if (lm.iTexture < 0) continue;
                size[lm.iTexture] = Math.Max(size[lm.iTexture], Math.Max(lm.OffsetX + lm.SizeX, lm.OffsetY + lm.SizeY));
            }
            for (int i = 0; i < size.Length; i++)
            {
                int s = 16;
                while (s < size[i]) s <<= 1;
                size[i] = s;
            }
            return size;
        }

        /// <summary>
        /// Rebuilds the RGBA (alpha 255) texels of every lightmap page. <paramref name="lightOf"/> maps a light object
        /// reference to its parameters (null = not a light / not found: ignored); <paramref name="ambientOfZone"/> gives a
        /// zone's ambient colour (R,G,B in 0..1, irradiance). Pages are <see cref="PageSizes"/> squared, row 0 = V 0.
        /// </summary>
        public static byte[][] BuildPages(Model m, Func<int, Ue2Light?> lightOf, Func<int, (float R, float G, float B)> ambientOfZone, out int[] sizes)
        {
            sizes = PageSizes(m);
            var pages = new byte[sizes.Length][];
            for (int p = 0; p < pages.Length; p++)
            {
                pages[p] = new byte[sizes[p] * sizes[p] * 4];
                for (int i = 3; i < pages[p].Length; i += 4) pages[p][i] = 255;
            }
            var lights = new Dictionary<int, Ue2Light?>();
            // The zone in front of each surface (first node of the surface: iZone1 = front zone, UE1/UE2 FBspNode).
            var surfZone = new int[m.Surfs.Length];
            for (int i = 0; i < surfZone.Length; i++) surfZone[i] = -1;
            foreach (var nd in m.Nodes)
                if (nd.iSurf >= 0 && nd.iSurf < surfZone.Length && surfZone[nd.iSurf] < 0) surfZone[nd.iSurf] = nd.iZone1;
            foreach (var lm in m.Ue2LightMaps)
            {
                if (lm.iTexture < 0 || lm.iTexture >= pages.Length) continue;
                var page = pages[lm.iTexture];
                int ps = sizes[lm.iTexture];
                var n = lm.iSurf >= 0 && lm.iSurf < m.Surfs.Length ? m.Surfs[lm.iSurf].Plane.Normal : new Vec3(0, 0, 1);
                int zone = lm.iSurf >= 0 && lm.iSurf < surfZone.Length ? surfZone[lm.iSurf] : -1;
                (float R, float G, float B) amb = ambientOfZone != null ? ambientOfZone(zone) : (0f, 0f, 0f);
                var vis = lm.Visibility ?? Array.Empty<LightVisibility>();
                var ls = new Ue2Light?[vis.Length];
                for (int k = 0; k < vis.Length; k++)
                {
                    if (!lights.TryGetValue(vis[k].Light, out var l)) lights[vis[k].Light] = l = lightOf(vis[k].Light);
                    ls[k] = l;
                }
                for (int y = 0; y < lm.SizeY; y++)
                    for (int x = 0; x < lm.SizeX; x++)
                    {
                        int px = lm.OffsetX + x, py = lm.OffsetY + y;
                        if (px >= ps || py >= ps) continue;
                        var wp = lm.Origin + lm.XAxis * (x + 0.5f) + lm.YAxis * (y + 0.5f);
                        float r = amb.R, g = amb.G, b = amb.B;
                        for (int k = 0; k < vis.Length; k++)
                        {
                            if (ls[k] == null || !Visible(vis[k], x, y)) continue;
                            var l = ls[k].Value;
                            float i = SampleIntensity(l, wp, n);
                            if (i <= 0f) continue;
                            r += l.R * i; g += l.G * i; b += l.B * i;
                        }
                        int o = (py * ps + px) * 4;
                        page[o] = ToByte(r); page[o + 1] = ToByte(g); page[o + 2] = ToByte(b);
                    }
            }
            return pages;
        }

        static byte ToByte(float irradiance)
        {
            float v = irradiance * 127.5f;
            return v <= 0f ? (byte)0 : v >= 255f ? (byte)255 : (byte)(v + 0.5f);
        }
    }
}
