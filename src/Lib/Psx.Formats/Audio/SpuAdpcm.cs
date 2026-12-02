using System;
using System.Collections.Generic;

namespace Psx.Formats.Audio
{
    /// <summary>
    /// Sony SPU ADPCM (VAG body) -> 16-bit PCM. Port of tools/ps1/psadpcm.py. 16-byte blocks: byte 0 = shift | filter &lt;&lt; 4,
    /// byte 1 = flags (1 = end, 2 = loop region, 4 = loop start), 14 bytes = 28 four-bit samples (low nibble first).
    /// </summary>
    public static class SpuAdpcm
    {
        static readonly int[] F0 = { 0, 60, 115, 98, 122 };
        static readonly int[] F1 = { 0, 0, -52, -55, -60 };

        /// <summary>Decodes every block of the range (the P1.0 behaviour: the whole stored size, end flags ignored).</summary>
        public static short[] Decode(byte[] d, int off, int size, out bool loops)
        {
            var o = DecodeBlocks(d, off, size / 16, out loops);
            return o;
        }

        /// <summary>
        /// P1.3: what an SPU voice plays from this sample (the hardware's block walk): blocks up to and including the
        /// first block with the end flag (1); <paramref name="loopStart"/> = the first sample of the last block flagged
        /// "loop start" (4) at or before the end, where the SPU sets its repeat address; <paramref name="loops"/> = the
        /// end block also has "repeat" (2), i.e. the voice jumps back to the repeat address instead of releasing.
        /// Without a loop start flag the repeat address stays the sample start (0).
        /// </summary>
        public static short[] DecodeVoice(byte[] d, int off, int size, out bool loops, out int loopStart)
        {
            int n = size / 16, used = n;
            loops = false; loopStart = 0;
            for (int b = 0; b < n && off + b * 16 + 1 < d.Length; b++)
            {
                byte f = d[off + b * 16 + 1];
                if ((f & 4) != 0) loopStart = b * 28;
                if ((f & 1) != 0) { used = b + 1; loops = (f & 2) != 0; break; }
            }
            return DecodeBlocks(d, off, used, out _);
        }

        /// <summary>
        /// FB1119 P5: a stereo stream (stream record kind bit 0: !0x4B56C sets the request's voice count +0x3E =
        /// (kind &amp; 1) + 1) holds its two channels interleaved in 0x400-byte chunks (each 0x800 CD sector = left 0x400,
        /// right 0x400; the driver's copy !0x49B78 takes chunk n of channel c from +c * 0x400). Each channel is walked
        /// like a voice (<see cref="DecodeVoice"/>); returns interleaved L/R frames, <paramref name="loopStart"/> in frames.
        /// </summary>
        public static short[] DecodeStereo(byte[] d, int off, int size, out bool loops, out int loopStart, int chunk = 0x400)
        {
            var ch = new[] { new List<byte>(size / 2 + chunk), new List<byte>(size / 2 + chunk) };
            for (int c = 0; c * chunk < size; c++)
            {
                int n = Math.Min(chunk, Math.Min(size - c * chunk, d.Length - (off + c * chunk)));
                if (n <= 0) break;
                ch[c & 1].AddRange(new ArraySegment<byte>(d, off + c * chunk, n));
            }
            var lb = ch[0].ToArray(); var rb = ch[1].ToArray();
            var l = DecodeVoice(lb, 0, lb.Length, out loops, out loopStart);
            var r = DecodeVoice(rb, 0, rb.Length, out _, out _);
            int frames = Math.Max(l.Length, r.Length);
            var o = new short[frames * 2];
            for (int i = 0; i < frames; i++) { o[2 * i] = i < l.Length ? l[i] : (short)0; o[2 * i + 1] = i < r.Length ? r[i] : (short)0; }
            return o;
        }

        static short[] DecodeBlocks(byte[] d, int off, int n, out bool loops)
        {
            n = Math.Max(0, Math.Min(n, (d.Length - off) / 16));
            var o = new short[n * 28];
            int s1 = 0, s2 = 0, k = 0;
            loops = false;
            for (int b = 0; b < n; b++)
            {
                int p = off + b * 16;
                int shift = d[p] & 15, filt = Math.Min(d[p] >> 4, 4);
                // The SPU treats the reserved shift values 13..15 like 9 (psx-spx "SPU ADPCM"); P1.0 decoded them as silence.
                if (shift > 12) shift = 9;
                if ((d[p + 1] & 2) != 0) loops = true;
                int f0 = F0[filt], f1 = F1[filt];
                for (int i = 2; i < 16; i++)
                {
                    for (int h = 0; h < 2; h++)
                    {
                        int nib = h == 0 ? d[p + i] & 15 : d[p + i] >> 4;
                        int s = (short)(nib << 12);
                        int pred = (s1 * f0 + s2 * f1 + 32) >> 6;
                        s = (s >> shift) + pred;
                        if (s > 32767) s = 32767; else if (s < -32768) s = -32768;
                        o[k++] = (short)s;
                        s2 = s1; s1 = s;
                    }
                }
            }
            return o;
        }
    }
}
