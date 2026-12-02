using System;
using System.Collections.Generic;

namespace Unreal.Formats.Audio
{
    /// <summary>One audio track of a Bink file (header: u16 rate, u16 flags; then a u32 track id).</summary>
    public sealed class BinkAudioTrack
    {
        public int SampleRate;
        public int Flags;
        public int TrackId;
        /// <summary>Header field before the rate/flags table: the largest decoded audio bytes of one frame (binkw32 BinkOpenTrack !0x30015ab0 sizes the BinkGetTrackData buffer from it).</summary>
        public uint MaxPacket;
        public bool Stereo => (Flags & BinkFile.AudioStereo) != 0;
        public bool Bits16 => (Flags & BinkFile.Audio16Bits) != 0;
        /// <summary>DCT variant (flag 0x1000); otherwise the RDFT variant.</summary>
        public bool Dct => (Flags & BinkFile.AudioDct) != 0;
        public int Channels => Stereo ? 2 : 1;
    }

    /// <summary>
    /// Bink container ('BIK' + revision letter; HP3's sounds are 'BIKi'), engine-free reader. Layout (little endian):
    /// 0 'BIK'+rev, 4 file size - 8, 8 frame count, 12 largest frame size, 16 (frame count again, unused), 20 width,
    /// 24 height, 28 fps numerator, 32 fps denominator, 36 video flags, 40 audio track count n; then n u32 (per-track
    /// size field), n × (u16 sample rate, u16 flags), n × u32 track id; then (frames + 1) u32 frame offsets (bit 0 =
    /// key frame). A frame holds, per audio track, u32 packet size and the packet (which starts with the u32 decoded
    /// byte count of the packet's audio), then the video data.
    /// <para>Verified on all 3,722 Bink sounds of HP3 (soundeffects.uax / alldialog.uax: BIKi, 4×4 dummy video,
    /// one DCT audio track) — see docs/milestones/H3.6.md.</para>
    /// </summary>
    public sealed class BinkFile
    {
        public const int AudioDct = 0x1000;
        public const int AudioStereo = 0x2000;
        public const int Audio16Bits = 0x4000;

        public byte[] Data { get; private set; }
        public int Offset { get; private set; }
        public int Length { get; private set; }
        public char Revision { get; private set; }
        public int Frames { get; private set; }
        public int LargestFrame { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int FpsNum { get; private set; }
        public int FpsDen { get; private set; }
        public int VideoFlags { get; private set; }
        public BinkAudioTrack[] Tracks { get; private set; }
        /// <summary>Frame start offsets relative to <see cref="Offset"/> (key-frame bit cleared), Frames + 1 entries.</summary>
        public int[] FrameOffsets { get; private set; }

        /// <summary>Frames · FpsDen / FpsNum (the BINKSUMMARY-based duration Engine.dll FSoundData::GetPeriod uses).</summary>
        public double Seconds => FpsNum > 0 ? (double)Frames * FpsDen / FpsNum : 0;

        public static bool IsBink(byte[] d, int off, int len) =>
            len >= 44 && d[off] == 'B' && d[off + 1] == 'I' && d[off + 2] == 'K';

        public static BinkFile Parse(byte[] d, int off, int len)
        {
            if (!IsBink(d, off, len)) throw new FormatException("not a Bink file");
            var b = new BinkFile { Data = d, Offset = off, Length = len, Revision = (char)d[off + 3] };
            uint U(int p) => (uint)(d[off + p] | d[off + p + 1] << 8 | d[off + p + 2] << 16 | d[off + p + 3] << 24);
            b.Frames = (int)U(8);
            b.LargestFrame = (int)U(12);
            b.Width = (int)U(20);
            b.Height = (int)U(24);
            b.FpsNum = (int)U(28);
            b.FpsDen = (int)U(32);
            b.VideoFlags = (int)U(36);
            int n = (int)U(40);
            if (n < 0 || n > 256 || b.Frames < 0) throw new FormatException("bad Bink header");
            int p = 44;
            var tracks = new BinkAudioTrack[n];
            for (int i = 0; i < n; i++) tracks[i] = new BinkAudioTrack { MaxPacket = U(p + 4 * i) };
            p += 4 * n;
            for (int i = 0; i < n; i++)
            {
                uint v = U(p + 4 * i);
                tracks[i].SampleRate = (int)(v & 0xFFFF);
                tracks[i].Flags = (int)(v >> 16);
            }
            p += 4 * n;
            for (int i = 0; i < n; i++) tracks[i].TrackId = (int)U(p + 4 * i);
            p += 4 * n;
            b.Tracks = tracks;
            if (p + 4L * (b.Frames + 1) > len) throw new FormatException("Bink frame index past the end");
            var fo = new int[b.Frames + 1];
            for (int i = 0; i <= b.Frames; i++) fo[i] = (int)(U(p + 4 * i) & ~1u);
            // The last entry is the file end; clamp a short final entry to the payload size.
            b.FrameOffsets = fo;
            return b;
        }

        /// <summary>
        /// The audio packet of <paramref name="frame"/> for <paramref name="track"/>: offset into <see cref="Data"/>
        /// and size (0 when the frame carries no audio for the track).
        /// </summary>
        public void AudioPacket(int frame, int track, out int offset, out int size)
        {
            int p = Offset + FrameOffsets[frame];
            int end = Offset + Math.Min(Length, FrameOffsets[frame + 1]);
            offset = 0; size = 0;
            for (int t = 0; t < Tracks.Length; t++)
            {
                if (p + 4 > end) throw new FormatException($"Bink frame {frame}: audio packet header past the frame");
                int sz = Data[p] | Data[p + 1] << 8 | Data[p + 2] << 16 | Data[p + 3] << 24;
                p += 4;
                if (sz < 0 || p + sz > end) throw new FormatException($"Bink frame {frame}: audio packet past the frame");
                if (t == track) { offset = p; size = sz; return; }
                p += sz;
            }
        }
    }

    /// <summary>
    /// Bink audio decoder: own C# implementation (owner decision 2026-11-14, docs/PLAN.md §7), written from the public
    /// description of the codec and checked against the game's own binkw32.dll (HP3\system, Ghidra decompile
    /// work\hp3\decomp\binkw32; addresses below are binkw32.dll virtual addresses). docs/milestones/H3.6.md.
    /// <para>Setup, !0x3001afd0 (called by BinkOpenTrack !0x30015ab0 with rate, channels, DCT flag): frame length
    /// N = 512 / 1024 / 2048 for rate &lt; 22050 / &lt; 44100 / else (non-DCT: rate and N × channels, one interleaved
    /// channel); overlap = N / 16 sample frames; band table T = {0, 100, 200, … 15500} Hz (!0x30059050); the band count
    /// nb is the first index with (rate + 1) / 2 ≤ T[nb] (max 25); band edges e[i] = max(1, T[i] · (N/2) / ((rate+1)/2))
    /// for i &lt; nb, e[nb] = N/2 (in coefficient pairs); output scale root = 2 / √N (float).</para>
    /// <para>Block, !0x3001ad00 / !0x3001aa10 (LSB-first 32-bit words): [DCT: 2 bits skipped]; per channel: two floats
    /// (5-bit exponent x, 23-bit mantissa m, sign bit: ±m · 2^(x-23), table !0x300590b8, x ≥ 24 gives 0) as
    /// coefficients 0 and 1; nb 8-bit quantiser values v, q = 10^(v · 0.0664f) (pow, !0x3001aead); then from
    /// coefficient 2 runs of 8 (flag bit 0) or 8 · rle[4 bits] (flag bit 1, table {2,3,4,5,6,8,9,10,11,12,13,14,15,16,
    /// 32,64} !0x30059040) coefficients, clipped to N, each with a 4-bit width w: w = 0 zeroes the run, otherwise each
    /// coefficient is w bits (+ a sign bit when non-zero) times the current q; q switches to quantiser k when the
    /// coefficient index reaches 2 · e[k]. Transform (DCT, !0x300013d0, Ooura ddct isgn = 1):
    /// y[n] = Σ_k c[k] cos(π k (n + ½) / N); the RDFT variant is not used by HP3 and not implemented.
    /// Samples: round-to-even(y · root) clamped to 16 bits, interleaved (!0x3001a860 / !0x3001a930).
    /// The next block starts at the next 32-bit word.</para>
    /// <para>Cross-fade, !0x3001b2b0: except for the first block of a track, the first overlap · channels interleaved
    /// samples become (prev[i] · (C − i) + cur[i] · i) / C (32-bit, unsigned division as the original, C = overlap ·
    /// channels), prev = the last C samples of the previous block; a block outputs (N − overlap) · channels samples.</para>
    /// <para>Packets, BinkGetTrackData !0x30015c20: blocks are decoded until the packet's declared byte count is
    /// reached; the last block is cut to it. USound::Decompress (Engine.dll HP3 !0x103ea9b0) concatenates the frames.</para>
    /// <para>Not bit-exact by design: the transform runs in double precision where binkw32 uses a single-precision
    /// Ooura DCT, so a sample can differ by a rounding step.</para>
    /// </summary>
    public sealed class BinkAudioDecoder
    {
        // binkw32.dll !0x30059050: band edges in Hz, T[0] = 0.
        static readonly int[] BandHz =
        {
            0, 100, 200, 300, 400, 510, 630, 770, 920, 1080, 1270, 1480, 1720, 2000, 2320, 2700, 3150,
            3700, 4400, 5300, 6400, 7700, 9500, 12000, 15500,
        };
        // binkw32.dll !0x30059040.
        static readonly byte[] RleLengths = { 2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 14, 15, 16, 32, 64 };
        // binkw32.dll !0x3004ff00 (float 0.0664) with base 10.0 (!0x3004fec0).
        const float QuantStep = 0.0664f;

        public int SampleRate { get; }
        /// <summary>Output channels.</summary>
        public int Channels { get; }
        public bool Dct { get; }
        public int FrameLength { get; }
        public int OverlapLength { get; }
        /// <summary>Sample frames (per channel) each block outputs.</summary>
        public int BlockFrames { get; }
        public int BandCount => _numBands;

        readonly int _numBands;
        readonly int[] _edges;          // e[i] in coefficient pairs, nb + 1 entries
        readonly float[] _quantTable = new float[256];
        readonly float _root;
        readonly double[][] _coeffs;
        readonly float[] _quant = new float[26];
        readonly short[] _block;        // N · channels interleaved
        readonly short[] _previous;     // overlap · channels interleaved
        bool _first = true;
        readonly Dct3 _dct;

        public BinkAudioDecoder(int sampleRate, int channels, bool dct)
        {
            if (channels < 1 || channels > 2) throw new NotSupportedException($"Bink audio with {channels} channels");
            if (!dct) throw new NotSupportedException("Bink audio RDFT variant (not used by HP3)");
            SampleRate = sampleRate;
            Channels = channels;
            Dct = dct;
            int n = sampleRate < 44100 ? (sampleRate < 22050 ? 512 : 1024) : 2048;
            int bits = 0;
            while ((1 << bits) < n) bits++;
            FrameLength = n;
            OverlapLength = n / 16;
            BlockFrames = n - OverlapLength;
            uint half = (uint)(sampleRate + 1) >> 1;
            int nb = 0;
            while (nb < 25 && half > (uint)BandHz[nb]) nb++;
            // binkw32 stops at index 25 (the table's next word is 0) when no edge is reached.
            _numBands = nb;
            _edges = new int[nb + 1];
            for (int i = 0; i < nb; i++)
            {
                int e = (int)((uint)BandHz[i] * (uint)(n / 2) / half);
                _edges[i] = e == 0 ? 1 : e;
            }
            _edges[nb] = n / 2;
            _root = (float)(2.0 / Math.Sqrt((float)n));
            for (int v = 0; v < 256; v++)
                _quantTable[v] = (float)Math.Pow(10.0, v * (double)QuantStep);
            _coeffs = new double[channels][];
            for (int c = 0; c < channels; c++) _coeffs[c] = new double[n];
            _block = new short[n * channels];
            _previous = new short[OverlapLength * channels];
            _dct = new Dct3(bits);
        }

        public void Reset() => _first = true;

        /// <summary>
        /// Diagnostics: Σ (tail of the previous block − head of this block)² and Σ (tail² + head²) over all cross-fades.
        /// Both halves code the same stretch of signal, so with a correct transform the ratio is far below 1
        /// (independent signals would give about 1). Used by the tests as a decoder self-check.
        /// </summary>
        public double OverlapDiffEnergy { get; private set; }
        public double OverlapEnergy { get; private set; }
        /// <summary>Samples beyond the 16-bit range before clamping.</summary>
        public long Clipped { get; private set; }
        /// <summary>Blocks decoded.</summary>
        public long Blocks { get; private set; }
        /// <summary>Packets whose blocks ran past the packet's bytes (should stay 0).</summary>
        public int Overruns { get; private set; }
        /// <summary>Σ over packets of the bytes the blocks left unread at the packet end.</summary>
        public long UnreadBytes { get; private set; }

        /// <summary>
        /// Decodes one packet (the bytes after the container's u32 packet size: u32 declared byte count, then the
        /// blocks) and appends exactly the declared number of bytes of interleaved 16-bit samples to
        /// <paramref name="output"/>. Returns the declared byte count.
        /// </summary>
        public int DecodePacket(byte[] data, int offset, int size, List<short> output)
        {
            if (size < 4) return 0;
            int declared = data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24;
            var br = new BitReader(data, offset + 4, size - 4);
            long remaining = declared / 2;   // samples
            int blockSamples = BlockFrames * Channels;
            while (remaining > 0)
            {
                DecodeBlock(ref br);
                br.AlignTo32();
                if (br.Left < 0) Overruns++;
                int take = (int)Math.Min(remaining, blockSamples);
                for (int i = 0; i < take; i++) output.Add(_block[i]);
                remaining -= take;
            }
            if (br.Left > 0) UnreadBytes += br.Left / 8;
            return declared;
        }

        void DecodeBlock(ref BitReader br)
        {
            int n = FrameLength;
            if (Dct) br.Skip(2);
            for (int ch = 0; ch < Channels; ch++)
            {
                var c = _coeffs[ch];
                c[0] = ReadFloat(ref br);
                c[1] = ReadFloat(ref br);
                for (int i = 0; i < _numBands; i++)
                    _quant[i] = _quantTable[br.Read(8)];
                // !0x3001aa10: q starts at 0 and skips edges below coefficient 2 (none: e[i] >= 1).
                int k = 0;
                float q = 0f;
                while (_edges[k] * 2 < 2) q = _quant[k++];
                int pos = 2;
                while (pos < n)
                {
                    int j = br.Read(1) != 0 ? pos + RleLengths[br.Read(4)] * 8 : pos + 8;
                    if (j > n) j = n;
                    int width = (int)br.Read(4);
                    if (width == 0)
                    {
                        Array.Clear(c, pos, j - pos);
                        pos = j;
                        while (k <= _numBands && _edges[k] * 2 < pos) q = _quant[k++];
                    }
                    else
                    {
                        while (pos < j)
                        {
                            if (k <= _numBands && pos == _edges[k] * 2) q = _quant[k++];
                            int v = (int)br.Read(width);
                            if (v == 0) c[pos] = 0;
                            else
                            {
                                if (br.Read(1) != 0) v = -v;
                                c[pos] = (float)v * q;
                            }
                            pos++;
                        }
                    }
                }
                _dct.Transform(c);
            }

            int chs = Channels;
            for (int i = 0; i < n; i++)
                for (int ch = 0; ch < chs; ch++)
                    _block[i * chs + ch] = ToShort(_coeffs[ch][i] * _root);

            int count = OverlapLength * chs;
            if (!_first)
            {
                for (int i = 0; i < count; i++)
                {
                    int p = _previous[i], cur = _block[i];
                    double d = p - cur;
                    OverlapDiffEnergy += d * d;
                    OverlapEnergy += (double)p * p + (double)cur * cur;
                    int num = p * (count - i) + cur * i;
                    _block[i] = (short)((uint)num / (uint)count);
                }
            }
            _first = false;
            Array.Copy(_block, n * chs - count, _previous, 0, count);
            Blocks++;
        }

        short ToShort(double v)
        {
            if (double.IsNaN(v)) throw new FormatException("Bink audio: NaN sample");
            double r = Math.Round(v, MidpointRounding.ToEven);
            if (r > 32767) { Clipped++; return 32767; }
            if (r < -32768) { Clipped++; return -32768; }
            return (short)r;
        }

        static float ReadFloat(ref BitReader br)
        {
            uint w = br.Read(29);
            int x = (int)(w & 31);
            uint m = (w >> 5) & 0x7FFFFF;
            float f = x < 24 ? (float)m * (float)Math.Pow(2, x - 23) : 0f;
            return (w & 0x10000000) != 0 ? -f : f;
        }

        /// <summary>Decodes audio track <paramref name="track"/> of a whole Bink file (USound::Decompress order).</summary>
        public static PcmAudio Decode(byte[] data, int offset, int length, int track = 0)
        {
            var bink = BinkFile.Parse(data, offset, length);
            return Decode(bink, track, out _);
        }

        public static PcmAudio Decode(BinkFile bink, int track, out BinkAudioDecoder decoder)
        {
            if (track < 0 || track >= bink.Tracks.Length) throw new ArgumentOutOfRangeException(nameof(track));
            var t = bink.Tracks[track];
            var dec = new BinkAudioDecoder(t.SampleRate, t.Channels, t.Dct);
            decoder = dec;
            var outList = new List<short>(Math.Max(1024, (int)Math.Min(int.MaxValue / 4, (long)(bink.Seconds * t.SampleRate * t.Channels) + 4096)));
            for (int f = 0; f < bink.Frames; f++)
            {
                bink.AudioPacket(f, track, out int po, out int ps);
                if (ps == 0) continue;
                dec.DecodePacket(bink.Data, po, ps, outList);
            }
            int ch = t.Channels;
            int n = outList.Count - outList.Count % ch;
            var samples = new short[n];
            outList.CopyTo(0, samples, 0, n);
            return new PcmAudio(t.SampleRate, ch, samples);
        }

        /// <summary>LSB-first bit reader over a byte range (binkw32 reads little-endian 32-bit words).</summary>
        struct BitReader
        {
            readonly byte[] _d;
            readonly int _start;
            readonly long _bits;
            long _pos;

            public BitReader(byte[] d, int offset, int size)
            {
                _d = d; _start = offset; _bits = (long)size * 8; _pos = 0;
            }

            /// <summary>Bits left before the end (negative after an overrun).</summary>
            public long Left => _bits - _pos;

            public void Skip(int n) => _pos += n;

            public void AlignTo32() => _pos += (-_pos) & 31;

            /// <summary>Reads n ≤ 29 bits; bits past the end read as 0.</summary>
            public uint Read(int n)
            {
                if (n == 0) return 0;
                long p = _pos;
                _pos += n;
                long byteIdx = p >> 3;
                int shift = (int)(p & 7);
                ulong v = 0;
                long availBytes = (_bits >> 3) - byteIdx;
                for (int i = 0; i < 5 && i < availBytes; i++)
                    v |= (ulong)_d[_start + byteIdx + i] << (8 * i);
                return (uint)((v >> shift) & ((1UL << n) - 1));
            }
        }

        /// <summary>
        /// y[n] = Σ_{k=0}^{N-1} x[k] cos(π k (n + ½) / N) (Ooura ddct isgn = 1, no scale), via one N-point complex FFT:
        /// z[m] = Σ_k x[k] e^{iπk/(2N)} e^{2πikm/N}; y[2m] = Re z[m], y[2m+1] = Re z[N-1-m] (m &lt; N/2).
        /// </summary>
        public sealed class Dct3
        {
            readonly int _n;
            readonly double[] _twRe, _twIm;   // e^{iπk/(2N)}
            readonly double[] _cosT, _sinT;   // e^{2πi j / N}, j < N/2
            readonly int[] _rev;
            readonly double[] _re, _im;

            public Dct3(int bits)
            {
                _n = 1 << bits;
                _twRe = new double[_n]; _twIm = new double[_n];
                for (int k = 0; k < _n; k++)
                {
                    double a = Math.PI * k / (2.0 * _n);
                    _twRe[k] = Math.Cos(a); _twIm[k] = Math.Sin(a);
                }
                _cosT = new double[_n / 2]; _sinT = new double[_n / 2];
                for (int j = 0; j < _n / 2; j++)
                {
                    double a = 2 * Math.PI * j / _n;
                    _cosT[j] = Math.Cos(a); _sinT[j] = Math.Sin(a);
                }
                _rev = new int[_n];
                for (int i = 0; i < _n; i++)
                {
                    int r = 0;
                    for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
                    _rev[i] = r;
                }
                _re = new double[_n]; _im = new double[_n];
            }

            public void Transform(double[] x)
            {
                int n = _n;
                for (int k = 0; k < n; k++)
                {
                    int r = _rev[k];
                    _re[r] = x[k] * _twRe[k];
                    _im[r] = x[k] * _twIm[k];
                }
                for (int size = 2; size <= n; size <<= 1)
                {
                    int halfSize = size >> 1, step = n / size;
                    for (int s = 0; s < n; s += size)
                        for (int j = 0, t = 0; j < halfSize; j++, t += step)
                        {
                            int a = s + j, b = a + halfSize;
                            double wr = _cosT[t], wi = _sinT[t];
                            double br = _re[b] * wr - _im[b] * wi;
                            double bi = _re[b] * wi + _im[b] * wr;
                            _re[b] = _re[a] - br; _im[b] = _im[a] - bi;
                            _re[a] += br; _im[a] += bi;
                        }
                }
                for (int m = 0; m < n / 2; m++)
                {
                    x[2 * m] = _re[m];
                    x[2 * m + 1] = _re[n - 1 - m];
                }
            }

            /// <summary>Reference O(N²) form for tests.</summary>
            public static void Naive(double[] x)
            {
                int n = x.Length;
                var y = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double s = 0;
                    for (int k = 0; k < n; k++) s += x[k] * Math.Cos(Math.PI * k * (i + 0.5) / n);
                    y[i] = s;
                }
                Array.Copy(y, x, n);
            }
        }
    }
}
