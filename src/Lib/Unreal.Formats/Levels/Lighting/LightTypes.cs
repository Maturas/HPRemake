using System;

namespace Unreal.Formats.Levels.Lighting
{
    /// <summary>
    /// Per-frame inputs of the LightType functions that are not a function of time alone: LT_Flicker reads a
    /// per-frame random table (Render.dll 0x668ec, 256 appFrand values refilled each frame by Render.dll!0x1ce10,
    /// indexed by the low byte of the light actor's address), LT_Strobe a global toggle flipped whenever
    /// LevelInfo.TimeSeconds changes (Render.dll!0x64a0) — i.e. every frame.
    /// </summary>
    public struct LightFrameRandom
    {
        /// <summary>LT_Flicker sample in [0,1): the light is off below 0.5, otherwise brightness × sample.</summary>
        public float Flicker;
        /// <summary>LT_Strobe state: true = the off frame.</summary>
        public bool StrobeOff;

        /// <summary>Deterministic stand-in: a hash of (frame, light) for Flicker, frame parity for Strobe.</summary>
        public static LightFrameRandom For(int frame, int lightKey)
        {
            uint h = (uint)(frame * 0x9E3779B1) ^ (uint)(lightKey * 0x85EBCA77);
            h ^= h >> 15; h *= 0x2C1B3C6D; h ^= h >> 12;
            return new LightFrameRandom { Flicker = (h & 0xffffff) / 16777216f, StrobeOff = (frame & 1) != 0 };
        }

        /// <summary>The time-average of Flicker (E[r | r ≥ 0.5]·P(r ≥ 0.5) = 0.375) as a constant sample.</summary>
        public static LightFrameRandom Average => new LightFrameRandom { Flicker = 0.75f, StrobeOff = false };
    }

    /// <summary>
    /// LightType brightness functions of URender::GlobalLighting (Render.dll!0x6800 → jump table at 0x38288).
    /// <c>t</c> is LevelInfo.TimeSeconds (game seconds).
    /// </summary>
    public static class LightTypes
    {
        /// <summary>True for types whose brightness changes over time (re-merged each frame when on a static light).</summary>
        public static bool IsTimeVarying(LightType t) =>
            t == LightType.Pulse || t == LightType.Blink || t == LightType.Flicker || t == LightType.Strobe ||
            t == LightType.SubtlePulse || t == LightType.TexturePaletteOnce || t == LightType.TexturePaletteLoop;

        /// <summary>
        /// Brightness in [0,1] = clamp(LightBrightness/255 · type function, 0, 1). Realtime viewports only: the
        /// editor (SHOW_RealTime off) treats every light as LT_Steady (GlobalLighting: param_1 == 0 → type 1).
        /// TexturePaletteOnce/Loop need the light's Skin palette and are evaluated as steady here (unused by HP1 maps).
        /// </summary>
        public static float Brightness(LightActor l, double t, LightFrameRandom rnd = default)
        {
            float b = l.Brightness * 0.003921569f; // ComputeFromActor: (float)LightBrightness * (1/255), Render.dll!0x6910
            b *= Factor(l.Type, l.Period, l.Phase, t, rnd);
            if (!(b >= 0f)) b = 0f; else if (b >= 1f) b = 1f;
            return b;
        }

        /// <summary>The multiplier a LightType applies to the brightness at time <paramref name="t"/>.</summary>
        public static float Factor(LightType type, byte period, byte phase, double t, LightFrameRandom rnd = default)
        {
            switch (type)
            {
                case LightType.None: return 0f; // Render.dll!0x6360: brightness = 0
                case LightType.Pulse:
                {
                    // Render.dll!0x6380: x = (float)(T·35·65536/max(Period,1) + Phase·256); fistp;
                    // brightness *= 0.6 + 0.39·SinTab[(x >> 2) & 0x3fff]
                    int p = period < 1 ? 1 : period;
                    float x = (float)(t * 2293760.0 / p + phase * 256);
                    int xi = LightTables.Fistp(x);
                    return 0.6f + 0.39f * LightTables.SinIndex((xi >> 2) & 0x3fff);
                }
                case LightType.Blink:
                {
                    // Render.dll!0x6400: x = fistp((float)(T·35·65536/(Period+1) + Phase·256)); off when x is odd.
                    // (bit 0 of a counter advancing ~2.3M/(Period+1) per second: effectively random per frame)
                    float x = (float)(t * 2293760.0 / (period + 1) + phase * 256);
                    return (LightTables.Fistp(x) & 1) != 0 ? 0f : 1f;
                }
                case LightType.Flicker:
                    // Render.dll!0x6460: r = FrameRandom[actor & 0xff]; r < 0.5 → 0, else brightness *= r.
                    return rnd.Flicker < 0.5f ? 0f : rnd.Flicker;
                case LightType.Strobe:
                    // Render.dll!0x64a0: global flag toggled whenever TimeSeconds changes; flag set → 0.
                    return rnd.StrobeOff ? 0f : 1f;
                case LightType.SubtlePulse:
                {
                    // Render.dll!0x6500: x = ftol(T·35·65536/max(Period,1) + Phase·256) (truncation, no float store);
                    // brightness *= 0.9 + 0.09·SinTab[(x >> 2) & 0x3fff]
                    int p = period < 1 ? 1 : period;
                    double xd = t * 2293760.0 / p + phase * 256;
                    int xi = xd >= int.MaxValue ? int.MinValue : (int)Math.Truncate(xd);
                    return 0.9f + 0.09f * LightTables.SinIndex((xi >> 2) & 0x3fff);
                }
                default: return 1f; // Steady, BackdropLight (Render.dll!0x6370/0x64f0 return unchanged)
            }
        }

        /// <summary>
        /// Light colour c (R, G, B) applied by the palette (ComputeFromActor, Render.dll!0x6910):
        /// FGetHSV(Hue, Saturation, 255) · brightness · LevelInfo.Brightness.
        /// </summary>
        public static void Color(LightActor l, float brightness, float levelBrightness, out float r, out float g, out float b)
        {
            LightTables.HSV(l.Hue, l.Saturation, 255, out r, out g, out b);
            float s = levelBrightness * brightness;
            r *= s; g *= s; b *= s;
        }

        /// <summary>
        /// 7-bit lightmap contribution of illumination byte <paramref name="i"/> for colour channel <paramref name="c"/>:
        /// min(127, (i · round(c·65536 - 0.5)) &gt;&gt; 16) (palette built in ComputeFromActor, Render.dll!0x7076).
        /// </summary>
        public static int Palette(int i, float c)
        {
            int step = LightTables.Fistp((double)(c * 65536.0f) - 0.5);
            if (step < 0) step = 0;
            int v = (int)(((long)i * step) >> 16);
            return v > 127 ? 127 : v;
        }
    }
}
