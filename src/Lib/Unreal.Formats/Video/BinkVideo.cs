using System;
using Unreal.Formats.Audio;

namespace Unreal.Formats.Video
{
    /// <summary>
    /// H3.7 T4: own Bink 1 video decoder (revision 'i', the HP3 movies; owner decision 2026-11-14: no third-party Bink
    /// code). Clean room: written from the public description of the Bink 1 video bitstream (bundles of block types,
    /// colours, patterns, motion, DCs and runs, read row by row; ten block types; a 16-entry Huffman tree set; the
    /// coefficient-list DCT and residue coding), with the game's own <c>binkw32.dll</c> as the reference: its tables are
    /// used as stored there (<see cref="BinkVideoTables"/>: Huffman trees !0x3004ac48/!0x3004ad50, scan !0x3004ae60,
    /// patterns !0x3004aea8, quantisers !0x3004b2c0 (intra) / !0x3004d300 (inter), natural order) and its IDCT
    /// (!0x3001f3e0: the dequantisation (c·q)&gt;&gt;11 inside the column pass, A1..A4 = 2896, 2217, 3784, −5352, the row
    /// pass (x + 0x7f)&gt;&gt;8 stored as a byte) was checked instruction by instruction.
    /// Scope: luma (and grey) planes; chroma planes are decoded the same way at half size; alpha is not handled
    /// (no HP3 movie has it). **uncertain (labelled):** points the DLL decompile does not settle (the 16×16 "scaled"
    /// block skip on odd rows, run/pattern semantics) follow the public description; the bit-exact checks are the
    /// plane sizes (every plane ends exactly on its 32-bit aligned size) and the pictures themselves.
    /// </summary>
    public sealed class BinkVideoDecoder
    {
        public readonly BinkFile File;
        public readonly int Width, Height;
        public readonly bool Gray;
        readonly int _planes;
        byte[][] _cur, _last;
        readonly int[] _pw = new int[3], _ph = new int[3];
        public int FrameIndex { get; private set; } = -1;
        /// <summary>Bits left over / missing at the end of the last decoded frame's planes (0 when every plane ended exactly
        /// on its declared size; tests).</summary>
        public int LastPlaneSlack { get; private set; }

        public const int FlagGray = 0x20000, FlagAlpha = 0x100000;

        public BinkVideoDecoder(BinkFile file)
        {
            File = file ?? throw new ArgumentNullException(nameof(file));
            if (file.Revision < 'f' || file.Revision > 'i') throw new NotSupportedException($"Bink revision '{file.Revision}'");
            if ((file.VideoFlags & FlagAlpha) != 0) throw new NotSupportedException("Bink alpha plane");
            Width = file.Width; Height = file.Height;
            Gray = (file.VideoFlags & FlagGray) != 0;
            _planes = Gray ? 1 : 3;
            for (int p = 0; p < 3; p++)
            {
                int bw = p == 0 ? (Width + 7) >> 3 : (Width + 15) >> 4, bh = p == 0 ? (Height + 7) >> 3 : (Height + 15) >> 4;
                _pw[p] = bw * 8; _ph[p] = bh * 8;
            }
            _cur = new byte[3][]; _last = new byte[3][];
            for (int p = 0; p < 3; p++) { _cur[p] = new byte[_pw[p] * _ph[p]]; _last[p] = new byte[_pw[p] * _ph[p]]; }
            // Grey movies: neutral chroma.
            for (int p = 1; p < 3; p++) { Array.Fill(_cur[p], (byte)128); Array.Fill(_last[p], (byte)128); }
        }

        /// <summary>The luma plane (stride <see cref="Stride"/>, padded to 8) of the last decoded frame.</summary>
        public byte[] Luma => _cur[0];
        public int Stride => _pw[0];
        public byte[] Plane(int p) => _cur[p];
        public int PlaneStride(int p) => _pw[p];

        /// <summary>Decodes frame <paramref name="index"/> (frames depend on the previous one: decode in order, or restart
        /// from 0 to go back).</summary>
        public void DecodeFrame(int index)
        {
            if (index < 0 || index >= File.Frames) throw new ArgumentOutOfRangeException(nameof(index));
            if (index != FrameIndex + 1)
            {
                if (index <= FrameIndex) { FrameIndex = -1; for (int p = 0; p < 3; p++) { Array.Clear(_cur[p], 0, _cur[p].Length); Array.Clear(_last[p], 0, _last[p].Length); } }
                while (FrameIndex + 1 < index) DecodeFrame(FrameIndex + 1);
            }
            var t = _last; _last = _cur; _cur = t;
            int start = File.Offset + File.FrameOffsets[index], end = File.Offset + File.FrameOffsets[index + 1];
            int p0 = start;
            // Audio packets first (u32 size + data per track).
            for (int a = 0; a < File.Tracks.Length; a++)
            {
                int sz = BitConverter.ToInt32(File.Data, p0);
                p0 += 4 + sz;
            }
            var br = new BinkBits(File.Data, p0, end);
            LastPlaneSlack = 0;
            if (File.Revision >= 'i') br.Skip(32);
            for (int plane = 0; plane < 3; plane++)
            {
                // Revision ≥ 'h' stores the second chroma plane first (swapped U/V).
                int pi = plane == 0 || File.Revision < 'h' ? plane : plane ^ 3;
                if (plane < _planes) DecodePlane(br, pi, plane != 0);
                if (br.Position >= br.Limit) break;
            }
            LastPlaneSlack = br.Limit - br.Position;
            FrameIndex = index;
        }

        /// <summary>Copies the frame as RGBA (BT.601 limited range for colour; grey: the luma).</summary>
        public void ToRgba(byte[] rgba, bool flipVertical = false)
        {
            int n = Width * Height;
            if (rgba.Length < n * 4) throw new ArgumentException("buffer too small");
            for (int y = 0; y < Height; y++)
            {
                int oy = flipVertical ? Height - 1 - y : y;
                for (int x = 0; x < Width; x++)
                {
                    int o = (oy * Width + x) * 4;
                    int Y = _cur[0][y * _pw[0] + x];
                    if (Gray) { rgba[o] = rgba[o + 1] = rgba[o + 2] = (byte)Y; }
                    else
                    {
                        int U = _cur[1][(y >> 1) * _pw[1] + (x >> 1)] - 128, V = _cur[2][(y >> 1) * _pw[2] + (x >> 1)] - 128;
                        float yy = 1.164f * (Y - 16);
                        rgba[o] = Clamp(yy + 1.596f * V);
                        rgba[o + 1] = Clamp(yy - 0.392f * U - 0.813f * V);
                        rgba[o + 2] = Clamp(yy + 2.017f * U);
                    }
                    rgba[o + 3] = 255;
                }
            }
        }

        static byte Clamp(float v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5f));

        // ------------------------------------------------------------------------------------------------ bundles

        const int SrcBlockTypes = 0, SrcSubBlockTypes = 1, SrcColors = 2, SrcPattern = 3, SrcXOff = 4, SrcYOff = 5,
                  SrcIntraDc = 6, SrcInterDc = 7, SrcRun = 8, NbSrc = 9;
        const int SkipBlock = 0, ScaledBlock = 1, MotionBlock = 2, RunBlock = 3, ResidueBlock = 4, IntraBlock = 5,
                  FillBlock = 6, InterBlock = 7, PatternBlock = 8, RawBlock = 9;

        struct Tree { public int Vlc; public byte[] Syms; }

        sealed class Bundle
        {
            public int Len;
            public Tree Tree;
            public int[] Data = new int[0];
            public int Dec, Ptr;
            public bool Ended;
        }

        readonly Bundle[] _b = MakeBundles();
        readonly Tree[] _colHigh = new Tree[16];
        int _colLast;

        static Bundle[] MakeBundles()
        {
            var b = new Bundle[NbSrc];
            for (int i = 0; i < NbSrc; i++) b[i] = new Bundle { Tree = new Tree { Syms = new byte[16] } };
            return b;
        }

        static int Log2(int v) { int r = 0; while ((v >>= 1) != 0) r++; return r; }

        void InitLengths(int width, int bw, int blocks)
        {
            width = (width + 7) & ~7;
            _b[SrcBlockTypes].Len = Log2((width >> 3) + 511) + 1;
            _b[SrcSubBlockTypes].Len = Log2((width >> 4) + 511) + 1;
            _b[SrcColors].Len = Log2(bw * 64 + 511) + 1;
            _b[SrcIntraDc].Len = _b[SrcInterDc].Len = _b[SrcXOff].Len = _b[SrcYOff].Len = Log2((width >> 3) + 511) + 1;
            _b[SrcPattern].Len = Log2((bw << 3) + 511) + 1;
            _b[SrcRun].Len = Log2(bw * 48 + 511) + 1;
            int cap = blocks * 64 + 64;
            foreach (var x in _b) if (x.Data.Length < cap) x.Data = new int[cap];
        }

        static void ReadTree(BinkBits br, ref Tree t)
        {
            t.Syms ??= new byte[16];
            t.Vlc = (int)br.Read(4);
            if (t.Vlc == 0) { for (int i = 0; i < 16; i++) t.Syms[i] = (byte)i; return; }
            if (br.Read(1) != 0)
            {
                int len = (int)br.Read(3);
                var used = new bool[16];
                for (int i = 0; i <= len; i++) { t.Syms[i] = (byte)br.Read(4); used[t.Syms[i]] = true; }
                for (int i = 0; i < 16 && len < 15; i++) if (!used[i]) t.Syms[++len] = (byte)i;
            }
            else
            {
                int len = (int)br.Read(2);
                var a = new byte[16]; var o = new byte[16];
                for (int i = 0; i < 16; i++) a[i] = (byte)i;
                for (int i = 0; i <= len; i++)
                {
                    int size = 1 << i;
                    for (int s = 0; s < 16; s += size << 1) Merge(br, o, s, a, s, size);
                    var tmp = a; a = o; o = tmp;
                }
                Array.Copy(a, t.Syms, 16);
            }
        }

        static void Merge(BinkBits br, byte[] dst, int d, byte[] src, int s, int size)
        {
            int s1 = s, s2 = s + size, n1 = size, n2 = size;
            do
            {
                if (br.Read(1) == 0) { dst[d++] = src[s1++]; n1--; }
                else { dst[d++] = src[s2++]; n2--; }
            } while (n1 > 0 && n2 > 0);
            while (n1-- > 0) dst[d++] = src[s1++];
            while (n2-- > 0) dst[d++] = src[s2++];
        }

        static int Huff(BinkBits br, in Tree t) => t.Syms[BinkVideoTables.ReadVlc(br, t.Vlc)];

        void ReadBundle(BinkBits br, int n)
        {
            if (n == SrcColors)
            {
                for (int i = 0; i < 16; i++) ReadTree(br, ref _colHigh[i]);
                _colLast = 0;
            }
            if (n != SrcIntraDc && n != SrcInterDc) ReadTree(br, ref _b[n].Tree);
            _b[n].Dec = _b[n].Ptr = 0;
            _b[n].Ended = false;
        }

        /// <summary>CHECK_READ_VAL: a new run of values is read only when the bundle's values are used up; a zero count
        /// ends the bundle for the plane. Returns the count (0: nothing to read).</summary>
        static int CheckRead(BinkBits br, Bundle b)
        {
            if (b.Ended || b.Dec > b.Ptr) return 0;
            int t = (int)br.Read(b.Len);
            if (t == 0) { b.Ended = true; return 0; }
            if (b.Dec + t > b.Data.Length) throw new FormatException("Bink bundle overflow");
            return t;
        }

        static readonly int[] RleLens = { 4, 8, 12, 32 };

        void ReadBlockTypes(BinkBits br, Bundle b)
        {
            int t = CheckRead(br, b);
            if (t == 0) return;
            int end = b.Dec + t;
            if (br.Read(1) != 0)
            {
                int v = (int)br.Read(4);
                while (b.Dec < end) b.Data[b.Dec++] = v;
            }
            else
            {
                int last = 0;
                while (b.Dec < end)
                {
                    int v = Huff(br, b.Tree);
                    if (v < 12) { last = v; b.Data[b.Dec++] = v; }
                    else
                    {
                        int run = RleLens[v - 12];
                        if (end - b.Dec < run) throw new FormatException("Bink block-type run past the end");
                        for (int i = 0; i < run; i++) b.Data[b.Dec++] = last;
                    }
                }
            }
        }

        void ReadColors(BinkBits br, Bundle b)
        {
            int t = CheckRead(br, b);
            if (t == 0) return;
            int end = b.Dec + t;
            if (br.Read(1) != 0)
            {
                _colLast = Huff(br, _colHigh[_colLast]);
                int v = (_colLast << 4) | Huff(br, b.Tree);
                if (File.Revision < 'i') v = OldColor(v);
                while (b.Dec < end) b.Data[b.Dec++] = v;
            }
            else
                while (b.Dec < end)
                {
                    _colLast = Huff(br, _colHigh[_colLast]);
                    int v = (_colLast << 4) | Huff(br, b.Tree);
                    if (File.Revision < 'i') v = OldColor(v);
                    b.Data[b.Dec++] = v;
                }
        }

        static int OldColor(int v)
        {
            int sign = (sbyte)(byte)v >> 7;
            v = ((v & 0x7F) ^ sign) - sign;
            return (v + 0x80) & 0xFF;
        }

        void ReadPatterns(BinkBits br, Bundle b)
        {
            int t = CheckRead(br, b);
            if (t == 0) return;
            int end = b.Dec + t;
            while (b.Dec < end)
            {
                int v = Huff(br, b.Tree);
                v |= Huff(br, b.Tree) << 4;
                b.Data[b.Dec++] = v;
            }
        }

        void ReadMotion(BinkBits br, Bundle b)
        {
            int t = CheckRead(br, b);
            if (t == 0) return;
            int end = b.Dec + t;
            if (br.Read(1) != 0)
            {
                int v = (int)br.Read(4);
                if (v != 0 && br.Read(1) != 0) v = -v;
                while (b.Dec < end) b.Data[b.Dec++] = v;
            }
            else
                while (b.Dec < end)
                {
                    int v = Huff(br, b.Tree);
                    if (v != 0 && br.Read(1) != 0) v = -v;
                    b.Data[b.Dec++] = v;
                }
        }

        void ReadRuns(BinkBits br, Bundle b)
        {
            int t = CheckRead(br, b);
            if (t == 0) return;
            int end = b.Dec + t;
            if (br.Read(1) != 0)
            {
                int v = (int)br.Read(4);
                while (b.Dec < end) b.Data[b.Dec++] = v;
            }
            else
                while (b.Dec < end) b.Data[b.Dec++] = Huff(br, b.Tree);
        }

        const int DcStartBits = 11;

        void ReadDcs(BinkBits br, Bundle b, bool hasSign)
        {
            int len = CheckRead(br, b);
            if (len == 0) return;
            int v = (int)br.Read(DcStartBits - (hasSign ? 1 : 0));
            if (v != 0 && hasSign && br.Read(1) != 0) v = -v;
            b.Data[b.Dec++] = v;
            len--;
            for (int i = 0; i < len; i += 8)
            {
                int len2 = Math.Min(len - i, 8);
                int bsize = (int)br.Read(4);
                if (bsize != 0)
                    for (int j = 0; j < len2; j++)
                    {
                        int v2 = (int)br.Read(bsize);
                        if (v2 != 0 && br.Read(1) != 0) v2 = -v2;
                        v += v2;
                        if (v < -32768 || v > 32767) throw new FormatException("Bink DC out of range");
                        b.Data[b.Dec++] = v;
                    }
                else
                    for (int j = 0; j < len2; j++) b.Data[b.Dec++] = v;
            }
        }

        int Get(int n)
        {
            var b = _b[n];
            if (b.Ptr >= b.Dec) throw new FormatException($"Bink bundle {n} exhausted");
            return b.Data[b.Ptr++];
        }

        // ------------------------------------------------------------------------------------------------ plane

        readonly short[] _coef = new short[64];
        readonly byte[] _ublock = new byte[64];

        void DecodePlane(BinkBits br, int pi, bool chroma)
        {
            int bw = chroma ? (Width + 15) >> 4 : (Width + 7) >> 3;
            int bh = chroma ? (Height + 15) >> 4 : (Height + 7) >> 3;
            int width = Width >> (chroma ? 1 : 0);
            int stride = _pw[pi];
            InitLengths(Math.Max(width, 8), bw, bw * bh);
            for (int i = 0; i < NbSrc; i++) ReadBundle(br, i);
            var dstP = _cur[pi];
            var refP = FrameIndex < 0 ? _cur[pi] : _last[pi];
            int planeSize = stride * _ph[pi];
            for (int by = 0; by < bh; by++)
            {
                ReadBlockTypes(br, _b[SrcBlockTypes]);
                ReadBlockTypes(br, _b[SrcSubBlockTypes]);
                ReadColors(br, _b[SrcColors]);
                ReadPatterns(br, _b[SrcPattern]);
                ReadMotion(br, _b[SrcXOff]);
                ReadMotion(br, _b[SrcYOff]);
                ReadDcs(br, _b[SrcIntraDc], false);
                ReadDcs(br, _b[SrcInterDc], true);
                ReadRuns(br, _b[SrcRun]);
                for (int bx = 0; bx < bw; bx++)
                {
                    int dst = by * 8 * stride + bx * 8;
                    int blk = Get(SrcBlockTypes);
                    // A 16×16 (scaled) block covers the next cell and the row below: its entries there are skipped.
                    if ((by & 1) != 0 && blk == ScaledBlock) { bx++; continue; }
                    switch (blk)
                    {
                        case SkipBlock:
                            if (!ReferenceEquals(refP, dstP)) Copy8(refP, dst, dstP, dst, stride);
                            break;
                        case ScaledBlock:
                            DecodeScaled(br, dstP, dst, stride);
                            bx++;
                            break;
                        case MotionBlock:
                        {
                            int src = MotionRef(dst, stride, planeSize);
                            Copy8(refP, src, dstP, dst, stride);
                            break;
                        }
                        case RunBlock:
                            DecodeRun(br, dstP, dst, stride);
                            break;
                        case ResidueBlock:
                        {
                            int src = MotionRef(dst, stride, planeSize);
                            Copy8(refP, src, dstP, dst, stride);
                            Array.Clear(_coef, 0, 64);
                            int v = (int)br.Read(7);
                            ReadResidue(br, _coef, v);
                            for (int y = 0; y < 8; y++)
                                for (int x = 0; x < 8; x++)
                                {
                                    int o = dst + y * stride + x;
                                    dstP[o] = Clip(dstP[o] + _coef[y * 8 + x]);
                                }
                            break;
                        }
                        case IntraBlock:
                            Array.Clear(_coef, 0, 64);
                            _coef[0] = (short)Get(SrcIntraDc);
                            int qi = ReadDctCoeffs(br, _coef);
                            BinkVideoTables.IdctPut(_coef, BinkVideoTables.IntraQuant, qi, dstP, dst, stride);
                            break;
                        case FillBlock:
                        {
                            byte v = (byte)Get(SrcColors);
                            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) dstP[dst + y * stride + x] = v;
                            break;
                        }
                        case InterBlock:
                        {
                            int src = MotionRef(dst, stride, planeSize);
                            Copy8(refP, src, dstP, dst, stride);
                            Array.Clear(_coef, 0, 64);
                            _coef[0] = (short)Get(SrcInterDc);
                            int q = ReadDctCoeffs(br, _coef);
                            BinkVideoTables.IdctAdd(_coef, BinkVideoTables.InterQuant, q, dstP, dst, stride);
                            break;
                        }
                        case PatternBlock:
                            DecodePattern(dstP, dst, stride);
                            break;
                        case RawBlock:
                            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) dstP[dst + y * stride + x] = (byte)Get(SrcColors);
                            break;
                        default:
                            throw new FormatException($"Bink block type {blk}");
                    }
                }
            }
            br.AlignTo32();
        }

        static byte Clip(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);

        int MotionRef(int dst, int stride, int planeSize)
        {
            int xo = Get(SrcXOff), yo = Get(SrcYOff);
            int src = dst + xo + yo * stride;
            if (src < 0 || src + 7 * stride + 8 > planeSize) throw new FormatException("Bink motion vector out of the frame");
            return src;
        }

        static void Copy8(byte[] s, int so, byte[] d, int dofs, int stride)
        {
            for (int y = 0; y < 8; y++) Buffer.BlockCopy(s, so + y * stride, d, dofs + y * stride, 8);
        }

        void DecodeScaled(BinkBits br, byte[] dstP, int dst, int stride)
        {
            int sub = Get(SrcSubBlockTypes);
            var ub = _ublock;
            switch (sub)
            {
                case RunBlock:
                {
                    int pat = (int)br.Read(4) * 64, i = 0, si = 0;
                    do
                    {
                        int run = Get(SrcRun) + 1;
                        i += run;
                        if (i > 64) throw new FormatException("Bink run past the block");
                        if (br.Read(1) != 0) { byte v = (byte)Get(SrcColors); for (int j = 0; j < run; j++) ub[BinkVideoTables.Patterns[pat + si++]] = v; }
                        else for (int j = 0; j < run; j++) ub[BinkVideoTables.Patterns[pat + si++]] = (byte)Get(SrcColors);
                    } while (i < 63);
                    if (i == 63) ub[BinkVideoTables.Patterns[pat + si++]] = (byte)Get(SrcColors);
                    break;
                }
                case IntraBlock:
                {
                    Array.Clear(_coef, 0, 64);
                    _coef[0] = (short)Get(SrcIntraDc);
                    int qi = ReadDctCoeffs(br, _coef);
                    BinkVideoTables.IdctPut(_coef, BinkVideoTables.IntraQuant, qi, ub, 0, 8);
                    break;
                }
                case FillBlock:
                {
                    byte v = (byte)Get(SrcColors);
                    for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) dstP[dst + y * stride + x] = v;
                    return;
                }
                case PatternBlock:
                    DecodePattern(ub, 0, 8);
                    break;
                case RawBlock:
                    for (int k = 0; k < 64; k++) ub[k] = (byte)Get(SrcColors);
                    break;
                default:
                    throw new FormatException($"Bink scaled sub-block type {sub}");
            }
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    byte v = ub[y * 8 + x];
                    int o = dst + 2 * y * stride + 2 * x;
                    dstP[o] = dstP[o + 1] = dstP[o + stride] = dstP[o + stride + 1] = v;
                }
        }

        void DecodeRun(BinkBits br, byte[] dstP, int dst, int stride)
        {
            int pat = (int)br.Read(4) * 64, i = 0, si = 0;
            do
            {
                int run = Get(SrcRun) + 1;
                i += run;
                if (i > 64) throw new FormatException("Bink run past the block");
                if (br.Read(1) != 0)
                {
                    byte v = (byte)Get(SrcColors);
                    for (int j = 0; j < run; j++) { int c = BinkVideoTables.Patterns[pat + si++]; dstP[dst + (c >> 3) * stride + (c & 7)] = v; }
                }
                else
                    for (int j = 0; j < run; j++) { int c = BinkVideoTables.Patterns[pat + si++]; dstP[dst + (c >> 3) * stride + (c & 7)] = (byte)Get(SrcColors); }
            } while (i < 63);
            if (i == 63) { int c = BinkVideoTables.Patterns[pat + si]; dstP[dst + (c >> 3) * stride + (c & 7)] = (byte)Get(SrcColors); }
        }

        void DecodePattern(byte[] dstP, int dst, int stride)
        {
            byte c0 = (byte)Get(SrcColors), c1 = (byte)Get(SrcColors);
            for (int y = 0; y < 8; y++)
            {
                int v = Get(SrcPattern);
                for (int x = 0; x < 8; x++, v >>= 1) dstP[dst + y * stride + x] = (v & 1) != 0 ? c1 : c0;
            }
        }

        readonly int[] _coefList = new int[128], _modeList = new int[128], _coefIdx = new int[64];

        /// <summary>The coefficient-list DCT coding; returns the quantiser index (4 bits after the coefficients).</summary>
        int ReadDctCoeffs(BinkBits br, short[] block)
        {
            var cl = _coefList; var ml = _modeList;
            int listStart = 64, listEnd = 64;
            cl[listEnd] = 4; ml[listEnd++] = 0;
            cl[listEnd] = 24; ml[listEnd++] = 0;
            cl[listEnd] = 44; ml[listEnd++] = 0;
            cl[listEnd] = 1; ml[listEnd++] = 3;
            cl[listEnd] = 2; ml[listEnd++] = 3;
            cl[listEnd] = 3; ml[listEnd++] = 3;
            var scan = BinkVideoTables.Scan;
            for (int bits = (int)br.Read(4) - 1; bits >= 0; bits--)
            {
                int pos = listStart;
                while (pos < listEnd)
                {
                    if ((ml[pos] | cl[pos]) == 0 || br.Read(1) == 0) { pos++; continue; }
                    int cc = cl[pos], mode = ml[pos];
                    if (mode == 0 || mode == 2)
                    {
                        if (mode == 0) { cl[pos] = cc + 4; ml[pos] = 1; }
                        else { cl[pos] = 0; ml[pos++] = 0; }
                        for (int i = 0; i < 4; i++, cc++)
                        {
                            if (br.Read(1) != 0) { cl[--listStart] = cc; ml[listStart] = 3; }
                            else block[scan[cc]] = (short)ReadCoef(br, bits);
                        }
                    }
                    else if (mode == 1)
                    {
                        ml[pos] = 2;
                        for (int i = 0; i < 3; i++) { cc += 4; cl[listEnd] = cc; ml[listEnd++] = 2; }
                    }
                    else
                    {
                        block[scan[cc]] = (short)ReadCoef(br, bits);
                        cl[pos] = 0; ml[pos++] = 0;
                    }
                }
            }
            return (int)br.Read(4);
        }

        static int ReadCoef(BinkBits br, int bits)
        {
            if (bits == 0) return 1 - ((int)br.Read(1) << 1);
            int t = (int)br.Read(bits) | 1 << bits;
            return br.Read(1) != 0 ? -t : t;
        }

        readonly int[] _nz = new int[64];

        void ReadResidue(BinkBits br, short[] block, int masksCount)
        {
            var cl = _coefList; var ml = _modeList;
            int listStart = 64, listEnd = 64, nzc = 0;
            cl[listEnd] = 4; ml[listEnd++] = 0;
            cl[listEnd] = 24; ml[listEnd++] = 0;
            cl[listEnd] = 44; ml[listEnd++] = 0;
            cl[listEnd] = 0; ml[listEnd++] = 2;
            var scan = BinkVideoTables.Scan;
            for (int mask = 1 << (int)br.Read(3); mask != 0; mask >>= 1)
            {
                for (int i = 0; i < nzc; i++)
                {
                    if (br.Read(1) == 0) continue;
                    if (block[_nz[i]] < 0) block[_nz[i]] -= (short)mask; else block[_nz[i]] += (short)mask;
                    if (--masksCount < 0) return;
                }
                int pos = listStart;
                while (pos < listEnd)
                {
                    if ((cl[pos] | ml[pos]) == 0 || br.Read(1) == 0) { pos++; continue; }
                    int cc = cl[pos], mode = ml[pos];
                    if (mode == 0 || mode == 2)
                    {
                        if (mode == 0) { cl[pos] = cc + 4; ml[pos] = 1; }
                        else { cl[pos] = 0; ml[pos++] = 0; }
                        for (int i = 0; i < 4; i++, cc++)
                        {
                            if (br.Read(1) != 0) { cl[--listStart] = cc; ml[listStart] = 3; }
                            else
                            {
                                _nz[nzc++] = scan[cc];
                                block[scan[cc]] = (short)(br.Read(1) != 0 ? -mask : mask);
                                if (--masksCount < 0) return;
                            }
                        }
                    }
                    else if (mode == 1)
                    {
                        ml[pos] = 2;
                        for (int i = 0; i < 3; i++) { cc += 4; cl[listEnd] = cc; ml[listEnd++] = 2; }
                    }
                    else
                    {
                        _nz[nzc++] = scan[cc];
                        block[scan[cc]] = (short)(br.Read(1) != 0 ? -mask : mask);
                        cl[pos] = 0; ml[pos++] = 0;
                        if (--masksCount < 0) return;
                    }
                }
            }
        }
    }

    /// <summary>Little-endian bit reader (bits taken from the least significant end of 32-bit words, as Bink stores them).</summary>
    public sealed class BinkBits
    {
        readonly byte[] _d;
        readonly int _start;
        /// <summary>Position and limit in bits from the start.</summary>
        public int Position { get; private set; }
        public readonly int Limit;
        public BinkBits(byte[] d, int start, int end) { _d = d; _start = start; Limit = (end - start) * 8; }

        public uint Read(int n)
        {
            if (n == 0) return 0;
            if (Position + n > Limit) throw new FormatException("Bink bitstream overrun");
            uint v = 0;
            for (int i = 0; i < n; i++)
            {
                int p = Position + i;
                v |= (uint)((_d[_start + (p >> 3)] >> (p & 7)) & 1) << i;
            }
            Position += n;
            return v;
        }

        /// <summary>The next <paramref name="n"/> bits without consuming them (0 past the end).</summary>
        public uint Peek(int n)
        {
            uint v = 0;
            for (int i = 0; i < n; i++)
            {
                int p = Position + i;
                if (p >= Limit) break;
                v |= (uint)((_d[_start + (p >> 3)] >> (p & 7)) & 1) << i;
            }
            return v;
        }

        public void Skip(int n) { Position += n; }
        public void AlignTo32() { if ((Position & 31) != 0) Position += 32 - (Position & 31); }
    }
}
