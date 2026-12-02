namespace Unreal.Formats.Audio
{
    /// <summary>
    /// EA-XA ADPCM as used by HP2 (KnowWonder v79 Sound format "XA"), ported from tools/hp2/sounds.py.
    /// Algorithm from the game's decoder Core.dll!0x1017AB80 (HP2), coefficient table Core.dll!0x101D44D8
    /// (docs/analysis/HP2.md "Sounds"):
    /// 15-byte frames of 28 mono samples. Byte 0: coefficient index = b &gt;&gt; 4, shift = (b &amp; 15) + 8.
    /// Bytes 1..14: two nibbles each, high nibble first.
    /// s = ((nibble &lt;&lt; 28) as int32 &gt;&gt; shift) + c1*hist1 + c2*hist2; s &gt;&gt;= 8 (arithmetic); clamp to int16.
    /// History carries across frames and starts at 0.
    /// </summary>
    public static class EaXaDecoder
    {
        // Core.dll!0x101D44D8 (HP2): int16 pairs.
        static readonly int[] C1 = { 0, 240, 460, 392 };
        static readonly int[] C2 = { 0, 0, -208, -220 };

        public const int FrameBytes = 15;
        public const int SamplesPerFrame = 28;

        /// <summary>Decodes mono EA-XA; <paramref name="sampleCount"/> trims the last frame (HP2 stores it).</summary>
        public static short[] Decode(byte[] data, int offset, int length, int sampleCount)
        {
            int frames = length / FrameBytes;
            int total = frames * SamplesPerFrame;
            if (sampleCount >= 0 && sampleCount < total) total = sampleCount;
            var outp = new short[total];
            long h1 = 0, h2 = 0;
            int o = 0;
            for (int f = 0; f < frames && o < total; f++)
            {
                int p = offset + f * FrameBytes;
                int hdr = data[p];
                int idx = hdr >> 4;
                if (idx > 3) idx = 3; // never occurs in HP2 data (tools/hp2/sounds.py checked); the table has 4 entries
                long c1 = C1[idx], c2 = C2[idx];
                int shift = (hdr & 15) + 8;
                for (int k = 0; k < SamplesPerFrame && o < total; k++)
                {
                    int b = data[p + 1 + (k >> 1)];
                    int nib = (k & 1) == 0 ? b >> 4 : b & 15;
                    long pre = (nib << 28) >> shift; // int32 arithmetic shift (sign from the nibble's top bit)
                    long s = (pre + c1 * h1 + c2 * h2) >> 8;
                    if (s > 32767) s = 32767;
                    else if (s < -32768) s = -32768;
                    h2 = h1;
                    h1 = s;
                    outp[o++] = (short)s;
                }
            }
            return outp;
        }
    }
}
