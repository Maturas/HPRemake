using System;

namespace Unreal.Formats.Levels.Lighting
{
    /// <summary>
    /// Lookup tables and numeric primitives of HP1's FLightManager (Render.dll, UnLight.cpp), rebuilt exactly as
    /// FLightManager::Init builds them (Render.dll!0x2390, reached through the GLightManager vtable slot 0 at
    /// Render.dll!0x386d4). See docs/specs/ue1-lighting.md §2.
    /// </summary>
    public static class LightTables
    {
        /// <summary>Radial falloff f(d) = 2d³ - 3d² + 1 with d = sqrt((i+1)/4096) (Render.dll!0x2390, table at 0x432a0).</summary>
        public static readonly float[] Falloff = new float[4096];
        /// <summary>f(d)/d (table at Render.dll 0x5b604): point lights multiply it by |L-O|·N/R to get f·cos.</summary>
        public static readonly float[] FalloffOverD = new float[4096];
        /// <summary>
        /// Shadow-mask filter: value of one kernel row for a 3-bit neighbourhood (bit0 = left texel, bit1 = centre,
        /// bit2 = right): floor(255·S/320), S = 24/40/24 (outer rows) or 40/64/40 (centre row) weighted bit sum.
        /// FLightManager::Init builds it from the 8x8 kernel {0,24,40,24 / 0,40,64,40 / 0,24,40,24} (sum 320) into
        /// the packed table at Render.dll 0x4b2f4 (assert "Result>=0 && Result<=255" UnLight.cpp line 0x1c1).
        /// </summary>
        public static readonly byte[] FilterOuter = new byte[8], FilterCenter = new byte[8];

        // Fast square root of Render.dll (table at 0x4c9c4, 2048 entries): sqrt of x with the mantissa truncated to
        // 10 bits; bit tricks reproduced in FastSqrt.
        static readonly uint[] SqrtTable = new uint[2048];

        /// <summary>GMath.TrigFLOAT: sin(2πi/16384) (stock FGlobalMath; Engine GMath+0x8c).</summary>
        public static readonly float[] Sin = new float[16384];

        static LightTables()
        {
            for (int i = 0; i < 4096; i++)
            {
                // fVar6 = appSqrt((float)(i+1) * 1/4096); f = 2d^3 - 3d^2 + 1 (x87 extended), stored as floats.
                double d = Math.Sqrt((float)(i + 1) * 0.00024414063f);
                double f = 2 * d * d * d - 3 * d * d + 1;
                Falloff[i] = (float)f;
                FalloffOverD[i] = (float)(f / d);
            }
            int[] outer = { 24, 40, 24 }, center = { 40, 64, 40 };
            for (int p = 0; p < 8; p++)
            {
                int so = 0, sc = 0;
                for (int k = 0; k < 3; k++)
                    if ((p & (1 << k)) != 0) { so += outer[k]; sc += center[k]; }
                FilterOuter[p] = (byte)(so * 255 / 320);
                FilterCenter[p] = (byte)(sc * 255 / 320);
            }
            double sqrt2 = Math.Sqrt(2.0);
            for (uint i = 0; i < 1024; i++)
            {
                // local_18 = float bits (i*0x2000 + 0x3f800000) = 1.m; sqrt; bits - 0x20000000 (x 2^-64).
                float y = BitConverter.Int32BitsToSingle((int)(i * 0x2000 + 0x3f800000));
                float s = (float)Math.Sqrt(y);
                float sScaled = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(s) - 0x20000000);
                SqrtTable[i] = (uint)BitConverter.SingleToInt32Bits((float)(sScaled * sqrt2));
                SqrtTable[i + 1024] = (uint)BitConverter.SingleToInt32Bits(sScaled + sScaled);
            }
            for (int i = 0; i < 16384; i++) Sin[i] = (float)Math.Sin(i * 2.0 * Math.PI / 16384.0);
        }

        /// <summary>
        /// Render.dll's table square root: bits = T[(x &gt;&gt; 13) &amp; 0x7ff] + ((x &amp; 0x7f000000) &gt;&gt; 1)
        /// (e.g. Render.dll!0x6910 light extent, !0x2b00 mesh lighting). Valid for x &gt;= 0.
        /// </summary>
        public static float FastSqrt(float x)
        {
            uint b = (uint)BitConverter.SingleToInt32Bits(x);
            uint r = SqrtTable[(b >> 13) & 0x7ff] + ((b & 0x7f000000) >> 1);
            return BitConverter.Int32BitsToSingle((int)r);
        }

        /// <summary>x87 FISTP with the default round-to-nearest-even mode (the engine's appRound / ROUND).</summary>
        public static int Fistp(double x)
        {
            double r = Math.Round(x, MidpointRounding.ToEven);
            if (double.IsNaN(r) || r > int.MaxValue || r < int.MinValue) return int.MinValue; // x87 "integer indefinite"
            return (int)r;
        }

        /// <summary>
        /// FGetHSV(H, S, V) (Engine.dll!0x120a80): brightness = clamp(0.7/(sqrt(1.4V/255)+0.01)·1.4V/255, 0, 1);
        /// hue ramps R→G→B→R over 0..255 (85 steps, the last 84); saturation 255 = white, 0 = full colour:
        /// c = ((1-h)·S/255 + h)·brightness. Returns R, G, B.
        /// </summary>
        public static void HSV(byte h, byte s, byte v, out float r, out float g, out float b)
        {
            float vx = v * 0.005490196f;
            double bright = 0.699999988079071 / (Math.Sqrt(vx) + 0.009999999776482582) * vx;
            if (bright < 0) bright = 0; else if (bright >= 1) bright = 1;
            float hr, hg, hb;
            if (h < 0x56) { hb = 0; hr = (0x55 - h) * 0.011764706f; hg = h * 0.011764706f; }
            else if (h < 0xab) { hr = 0; hg = (0xaa - h) * 0.011764706f; hb = (h - 0x55) * 0.011764706f; }
            else { hg = 0; hr = (h - 0xaa) * 0.011764706f; hb = (0xff - h) * 0.011904762f; }
            float sf = s * 0.003921569f;
            r = (float)(((1.0 - hr) * sf + hr) * bright);
            g = (float)(((1.0 - hg) * sf + hg) * bright);
            b = (float)(((1.0 - hb) * sf + hb) * bright);
        }

        /// <summary>Sine of a 16-bit UE1 angle unit index already reduced to 0..16383 (GMath.SinTab).</summary>
        public static float SinIndex(int i) => Sin[i & 0x3fff];
    }
}
