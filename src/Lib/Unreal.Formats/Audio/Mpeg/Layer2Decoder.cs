using System;

namespace Unreal.Formats.Audio.Mpeg
{
    /// <summary>
    /// Clean-room MPEG-1 / MPEG-2 LSF audio Layer II decoder, written from the decoding process of
    /// ISO/IEC 11172-3 (2.4.3.3 Layer II, Annex A Figure A.2 synthesis) and ISO/IEC 13818-3 (2.4.3.3, LSF tables).
    /// Mono, stereo, dual channel and joint stereo (intensity bands from mode_extension). CRC words are skipped,
    /// ancillary data is ignored, de-emphasis is not applied (HP data: emphasis 0).
    /// <para>
    /// Arithmetic is IEEE double throughout with a fixed operation order and table literals only, so the output
    /// is identical on every runtime. Output: one sample per channel per input sample, no delay compensation
    /// (exactly <c>frames * 1152</c> samples per channel, the same convention as ffmpeg).
    /// 16-bit conversion: round(x * 32768) half-to-even, clipped to [-32768, 32767].
    /// </para>
    /// </summary>
    public sealed class Layer2Decoder
    {
        // Matrixing: V[i] = sum_k N[i][k] S[k], N[i][k] = cos((16+i)(2k+1)pi/64), i = 0..63 (Annex A, Fig. A.2).
        // With A[m] = sum_k cos(m(2k+1)pi/64) S[k] (m = 0..31, A[32] = 0):
        //   i = 0..16  -> V = A[16+i];  i = 17..47 -> V = -A[48-i];  i = 48..63 -> V = -A[i-48].
        static readonly double[] Mat = BuildMatrix();          // [m*32 + k]
        static readonly double[] Window = BuildWindow();       // D[i]
        static readonly int[] UIndex = BuildUIndex();          // U[n] = V[UIndex[n]] (offset from the newest V)

        static double[] BuildMatrix()
        {
            var t = new double[32 * 32];
            for (int m = 0; m < 32; m++)
                for (int k = 0; k < 32; k++)
                    t[m * 32 + k] = Layer2Tables.Cos64(m * (2 * k + 1));
            return t;
        }

        static double[] BuildWindow()
        {
            var w = new double[512];
            for (int i = 0; i < 512; i++) w[i] = Layer2Tables.WindowInt[i] / 65536.0;
            return w;
        }

        static int[] BuildUIndex()
        {
            // U[i*64 + j] = V[i*128 + j], U[i*64 + 32 + j] = V[i*128 + 96 + j]   (i = 0..7, j = 0..31)
            var t = new int[512];
            for (int n = 0; n < 512; n++)
            {
                int b = n >> 6, r = n & 63;
                t[n] = b * 128 + r + (r >= 32 ? 64 : 0);
            }
            return t;
        }

        // Synthesis state per channel: the 1024-entry V FIFO as a ring buffer; vPos = index of V[0]. Every entry is
        // stored twice (at p and p + 1024) so the windowing loop reads V[vPos + n] without wrapping.
        readonly double[][] _v = { new double[2048], new double[2048] };
        readonly int[] _vPos = new int[2];

        // Per-frame work arrays.
        readonly int[,] _alloc = new int[2, 32];
        readonly int[,] _scfsi = new int[2, 32];
        readonly int[,,] _scf = new int[2, 32, 3];
        readonly double[] _sb = new double[2 * 36 * 32]; // [(ch * 36 + slot) * 32 + subband]
        readonly double[] _a = new double[33];

        public void Reset()
        {
            Array.Clear(_v[0], 0, 2048);
            Array.Clear(_v[1], 0, 2048);
            _vPos[0] = _vPos[1] = 0;
        }

        /// <summary>
        /// Decodes one Layer II frame starting at <paramref name="pos"/>; writes <c>1152 * outChannels</c>
        /// interleaved doubles (full scale = 1.0) at <paramref name="outPos"/>. A mono frame decoded into a stereo
        /// output is duplicated; a stereo frame into mono output is not supported.
        /// </summary>
        public void DecodeFrame(byte[] data, int pos, in MpegAudioHeader h, double[] output, int outPos, int outChannels)
        {
            if (h.Layer != 2) throw new NotSupportedException("only Layer II is supported");
            int nch = h.Channels;
            if (outChannels < nch) throw new ArgumentException("output has fewer channels than the stream");
            var table = Layer2Tables.Select(h.LowSamplingFrequency, h.SampleRate, h.Kbps, nch);
            int sblimit = table.SbLimit;
            // ISO 11172-3 2.4.2.3 mode_extension: intensity stereo from subband 4/8/12/16 upward.
            int bound = h.Mode == MpegChannelMode.JointStereo ? Math.Min(sblimit, (h.ModeExtension + 1) * 4) : sblimit;

            var br = new BitReader(data, pos + 4, pos + h.FrameLength);
            if (h.HasCrc) br.Skip(16);

            // Bit allocation (2.4.1.6 / 2.4.2.6).
            for (int sb = 0; sb < sblimit; sb++)
            {
                int nb = table.NBal[sb];
                if (sb < bound)
                    for (int ch = 0; ch < nch; ch++) _alloc[ch, sb] = br.Read(nb);
                else
                    _alloc[0, sb] = _alloc[1, sb] = br.Read(nb);
            }
            // Scalefactor selection information.
            for (int sb = 0; sb < sblimit; sb++)
                for (int ch = 0; ch < nch; ch++)
                    if (_alloc[ch, sb] != 0) _scfsi[ch, sb] = br.Read(2);
            // Scalefactors; scfsi 0: three, 1: (0=1, 2), 2: one for all, 3: (0, 1=2).
            for (int sb = 0; sb < sblimit; sb++)
                for (int ch = 0; ch < nch; ch++)
                {
                    if (_alloc[ch, sb] == 0) continue;
                    switch (_scfsi[ch, sb])
                    {
                        case 0:
                            _scf[ch, sb, 0] = br.Read(6); _scf[ch, sb, 1] = br.Read(6); _scf[ch, sb, 2] = br.Read(6);
                            break;
                        case 1:
                            _scf[ch, sb, 0] = _scf[ch, sb, 1] = br.Read(6); _scf[ch, sb, 2] = br.Read(6);
                            break;
                        case 2:
                            _scf[ch, sb, 0] = _scf[ch, sb, 1] = _scf[ch, sb, 2] = br.Read(6);
                            break;
                        default:
                            _scf[ch, sb, 0] = br.Read(6); _scf[ch, sb, 1] = _scf[ch, sb, 2] = br.Read(6);
                            break;
                    }
                }

            // Samples: 12 granules of 3 samples per subband; granule gr uses scalefactor part gr / 4.
            Array.Clear(_sb, 0, _sb.Length);
            Span<int> code = stackalloc int[3];
            for (int gr = 0; gr < 12; gr++)
            {
                int part = gr >> 2;
                for (int sb = 0; sb < sblimit; sb++)
                {
                    int chans = sb < bound ? nch : 1;
                    for (int ch = 0; ch < chans; ch++)
                    {
                        int a = _alloc[ch, sb];
                        if (a == 0) continue;
                        var q = table.Classes[sb][a];
                        if (q.Levels == 0) continue; // unused allocation code
                        if (q.Grouped)
                        {
                            // 2.4.3.3.4: ungroup c = s0 + n*s1 + n*n*s2.
                            int c = br.Read(q.Bits);
                            code[0] = c % q.Levels; c /= q.Levels;
                            code[1] = c % q.Levels; c /= q.Levels;
                            code[2] = c;
                        }
                        else
                        {
                            code[0] = br.Read(q.Bits); code[1] = br.Read(q.Bits); code[2] = br.Read(q.Bits);
                        }
                        for (int s = 0; s < 3; s++)
                        {
                            // 2.4.3.3.5 requantisation: s'' = C * (s''' + D), with s''' the code read as a two's
                            // complement fraction after inverting its MSB. For every class of Table B.4 this equals
                            // (2c + 1 - n) / n exactly (C = 2^b / n, D = 2^-(b-1) / 2 in units of the fraction).
                            double v = (2.0 * code[s] + 1.0 - q.Levels) / q.Levels;
                            int slot = gr * 3 + s;
                            if (sb < bound)
                                _sb[(ch * 36 + slot) * 32 + sb] = v * Layer2Tables.ScaleFactors[_scf[ch, sb, part]];
                            else
                                for (int c2 = 0; c2 < nch; c2++)
                                    _sb[(c2 * 36 + slot) * 32 + sb] = v * Layer2Tables.ScaleFactors[_scf[c2, sb, part]];
                        }
                    }
                }
            }

            for (int ch = 0; ch < nch; ch++)
                for (int slot = 0; slot < 36; slot++)
                    Synthesize(ch, slot, sblimit, output, outPos + slot * 32 * outChannels + ch, outChannels);
            if (nch == 1 && outChannels > 1)
                for (int i = 0; i < 1152; i++)
                    for (int c = 1; c < outChannels; c++)
                        output[outPos + i * outChannels + c] = output[outPos + i * outChannels];
        }

        /// <summary>
        /// ISO 11172-3 Annex A, Figure A.2: shift V by 64, matrix, build U, window, sum 16 terms per output.
        /// Subbands at or above sblimit carry no samples and are skipped in the matrixing.
        /// </summary>
        void Synthesize(int ch, int slot, int sblimit, double[] output, int outPos, int stride)
        {
            var v = _v[ch];
            int vp = (_vPos[ch] - 64) & 1023;
            _vPos[ch] = vp;

            var a = _a;
            var sbs = _sb;
            int s0 = (ch * 36 + slot) * 32;
            for (int m = 0; m < 32; m++)
            {
                double sum = 0;
                int row = m * 32;
                for (int k = 0; k < sblimit; k++) sum += Mat[row + k] * sbs[s0 + k];
                a[m] = sum;
            }
            for (int i = 0; i <= 16; i++) { double x = a[16 + i]; v[vp + i] = x; v[vp + i + 1024 & 2047] = x; }
            for (int i = 17; i <= 47; i++) { double x = -a[48 - i]; v[vp + i & 1023] = x; v[(vp + i & 1023) + 1024] = x; }
            for (int i = 48; i <= 63; i++) { double x = -a[i - 48]; v[vp + i & 1023] = x; v[(vp + i & 1023) + 1024] = x; }

            var w = Window;
            var ui = UIndex;
            for (int j = 0; j < 32; j++)
            {
                double sum = 0;
                for (int n = j; n < 512; n += 32) sum += v[vp + ui[n]] * w[n];
                output[outPos + j * stride] = sum;
            }
        }

        /// <summary>16-bit conversion used by every decoder of this library: round half to even, clip.</summary>
        public static short ToPcm16(double x)
        {
            double s = Math.Round(x * 32768.0, MidpointRounding.ToEven);
            if (s > 32767) return 32767;
            if (s < -32768) return -32768;
            return (short)s;
        }

        /// <summary>
        /// Decodes a raw Layer II elementary stream (whole frames from <paramref name="offset"/>; anything after the
        /// last whole frame, e.g. HP1's trailing 0x00, is ignored). Throws on a non-Layer-II stream.
        /// </summary>
        public static PcmAudio Decode(byte[] data, int offset, int length)
        {
            var info = MpegStreamInfo.Scan(data, offset, length)
                       ?? throw new FormatException("no MPEG audio frame at the start of the stream");
            if (info.First.Layer != 2) throw new NotSupportedException($"MPEG Layer {info.First.Layer} is not supported");
            int channels = info.Channels;
            var buf = new double[1152 * channels];
            var pcm = new short[info.Frames * 1152 * channels];
            var dec = new Layer2Decoder();
            int p = offset, o = 0;
            for (int f = 0; f < info.Frames; f++)
            {
                MpegAudioHeader.TryParse(data, p, offset + length, out var h);
                dec.DecodeFrame(data, p, h, buf, 0, channels);
                for (int i = 0; i < buf.Length; i++) pcm[o++] = ToPcm16(buf[i]);
                p += h.FrameLength;
            }
            return new PcmAudio(info.First.SampleRate, channels, pcm);
        }

        /// <summary>MSB-first bit reader bounded by the frame; reads past the end return zero bits.</summary>
        struct BitReader
        {
            readonly byte[] _d;
            readonly int _end;  // byte index
            int _bit;           // absolute bit index

            public BitReader(byte[] d, int start, int end)
            {
                _d = d;
                _end = Math.Min(end, d.Length);
                _bit = start * 8;
            }

            public void Skip(int n) => _bit += n;

            public int Read(int n)
            {
                int v = 0;
                for (int i = 0; i < n; i++)
                {
                    int byteIndex = _bit >> 3;
                    int b = byteIndex < _end ? (_d[byteIndex] >> (7 - (_bit & 7))) & 1 : 0;
                    v = (v << 1) | b;
                    _bit++;
                }
                return v;
            }
        }
    }
}
