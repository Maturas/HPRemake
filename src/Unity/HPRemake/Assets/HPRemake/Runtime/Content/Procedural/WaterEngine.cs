using System;
using Unreal.Formats.Textures;

namespace HPRemake.Content.Procedural
{
    /// <summary>
    /// UWaterTexture (abstract in Fire.dll): a staggered height field of (USize/2) x VSize bytes ("SourceFields",
    /// all 0x80 at load, Fire.dll!0x8af0) advanced by a leapfrog wave equation, half the rows per step,
    /// plus up to 256 scripted "drops" stamped into it before each step.
    /// Field offsets: DropType 0xd8, WaveAmp 0xd9, FX_* 0xda-0xe1, NumDrops 0xe4, Drops 0xe8 (8 bytes each),
    /// SourceFields 0x8e8, RenderTable 0x8ec (1028), WaterTable 0xcf0 (1536), WaterParity 0x12f0, OldWaveAmp 0x12f4.
    /// </summary>
    public abstract class WaterEngine : ProceduralEngine
    {
        struct Drop { public byte Type, Depth, X, Y, A, B, C, D; }

        readonly Drop[] _drops = new Drop[256];
        readonly int _numDrops;
        /// <summary>SourceFields: row r of HalfW bytes at r*HalfW (rows alternate between the two leapfrog phases).</summary>
        protected readonly byte[] Field;
        protected readonly int HalfW;
        /// <summary>RenderTable: maps a height slope (index 512 + slope) to the output byte; set by the subclass.</summary>
        protected readonly byte[] RenderTable = new byte[1028];
        readonly byte[] _waterTable = new byte[1536];
        byte _parity;
        readonly int[] _g, _h;

        protected WaterEngine(ProceduralTexture p, int width, int height) : base(p, width, height)
        {
            HalfW = width / 2;
            Field = new byte[HalfW * height];
            for (int i = 0; i < Field.Length; i++) Field[i] = 0x80;
            _numDrops = Math.Max(0, Math.Min(256, p.GetInt("NumDrops")));
            if (p.Drops != null)
                foreach (var kv in p.Drops)
                    if (kv.Key >= 0 && kv.Key < 256)
                    {
                        var d = kv.Value;
                        _drops[kv.Key] = new Drop { Type = d.Type, Depth = d.Depth, X = d.X, Y = d.Y, A = d.ByteA, B = d.ByteB, C = d.ByteC, D = d.ByteD };
                    }
            // Fire.dll!0x88a0 UWaterTexture ctor: WaterTable[i] = clamp(i/2 - 256 + (i < 768 ? 1 : 0), 0, 255),
            // i.e. new height = (sum of 4 neighbours)/2 - old height (+1 below the midline), with index 512 + x.
            for (int i = 0; i < 0x600; i++)
                _waterTable[i] = (byte)Clamp255((i - 0x200 < 0x100 ? 1 : 0) - 0x100 + i / 2);
            _g = new int[HalfW];
            _h = new int[HalfW];
        }

        /// <summary>Fire.dll!0x6440 UWaterTexture::WaterRedrawDrops: stamp the first NumDrops drops into the field.</summary>
        protected void WaterRedrawDrops()
        {
            var f = Field;
            int fmask = f.Length - 1;
            int hm = (UMask >> 1) & 0xff, vm = (VMask >> 1) & 0xff;
            int odd = Width / 2;           // second pointer: same spot one field row further (odd phase)
            var sin = FireTables.Sin;
            for (int i = 0; i < _numDrops; i++)
            {
                ref Drop d = ref _drops[i];
                int x = d.X, y = d.Y;
                int at = (y << UBits) + x;   // field row 2*y, column x
                switch (d.Type)
                {
                    case 0: // DROP_FixedDepth (value = ByteD)
                        Set(at, d.D, d.D);
                        break;
                    case 1: // DROP_PhaseSpot
                        d.Depth += d.D; Set(at, sin[d.Depth], sin[d.Depth]);
                        break;
                    case 2: // DROP_ShallowSpot
                    {
                        d.Depth += d.D; byte v = (byte)((sin[d.Depth] >> 1) + 0x40); Set(at, v, v);
                        break;
                    }
                    case 3: // DROP_HalfAmpl
                    {
                        d.Depth += d.D; byte v = sin[d.Depth]; if (v < 0x80) v = 0x80; Set(at, v, v);
                        break;
                    }
                    case 4: // DROP_RandomMover: stamps at the old spot, then moves by (r&3)-(r'&3)
                    {
                        uint r1 = FireRandom.Next(), r2 = FireRandom.Next();
                        d.X = (byte)(((r2 & 3) - (r1 & 3) + x) & hm);
                        r1 = FireRandom.Next(); r2 = FireRandom.Next();
                        d.Y = (byte)(((r2 & 3) - (r1 & 3) + y) & vm);
                        Set(at, 0xb9, 0x47);
                        break;
                    }
                    case 5: // DROP_FixedRandomSpot
                        f[at & fmask] = (byte)FireRandom.Next();
                        f[(at + odd) & fmask] = (byte)FireRandom.Next();
                        break;
                    case 6: // DROP_WhirlyThing: 16-bit angle (B:A) += (D:C), radius sin/16
                    case 7: // DROP_BigWhirly: radius sin/8
                    case 0x40: case 0x41: // internal reverse-turning variants
                    {
                        int ang = d.A | (d.B << 8), spd = d.C | (d.D << 8);
                        ang = (d.Type < 0x40 ? ang + spd : ang - spd) & 0xffff;
                        d.A = (byte)ang; d.B = (byte)(ang >> 8);
                        int sh = d.Type == 6 || d.Type == 0x40 ? 4 : 3;
                        int px = ((sin[d.B] >> sh) + x) & hm;
                        int py = ((sin[(d.B + 0x40) & 0xff] >> sh) + y) & vm;
                        Set(px + (py << UBits), d.Depth, d.Depth);
                        break;
                    }
                    case 8: // DROP_HorizontalLine (D/2+1 cells)
                        for (int k = 0; k <= d.D >> 1; k++) Set(((x + k) & hm) + (y << UBits), d.Depth, d.Depth);
                        break;
                    case 9: // DROP_VerticalLine
                        for (int k = 0; k <= d.D >> 1; k++) Set(x + (((y + k) & vm) << UBits), d.Depth, d.Depth);
                        break;
                    case 10: // DROP_DiagonalLine1 '/'
                        for (int k = 0; k <= d.D >> 1; k++) Set(((x - k) & hm) + (((y + k) & vm) << UBits), d.Depth, d.Depth);
                        break;
                    case 11: // DROP_DiagonalLine2 '\'
                        for (int k = 0; k <= d.D >> 1; k++) Set(((x + k) & hm) + (((y + k) & vm) << UBits), d.Depth, d.Depth);
                        break;
                    case 12: case 13: case 14: case 15: // DROP_*Osc: phase Depth += C, value sin(phase)
                    {
                        d.Depth += d.C;
                        byte v = sin[d.Depth];
                        for (int k = 0; k <= d.D >> 1; k++)
                        {
                            int cx = x, cy = y;
                            if (d.Type == 12) cx = (x + k) & hm;
                            else if (d.Type == 13) cy = (y + k) & vm;
                            else if (d.Type == 14) { cx = (x - k) & hm; cy = (y + k) & vm; }
                            else { cx = (x + k) & hm; cy = (y + k) & vm; }
                            Set(cx + (cy << UBits), v, v);
                        }
                        break;
                    }
                    case 16: // DROP_RainDrops: 1 in 16 steps, a drop within radius D of (X,Y)
                        if ((FireRandom.Next() & 0xf) == 0)
                        {
                            uint ry = FireRandom.Next() & 0xff, rx = FireRandom.Next() & 0xff;
                            int at2 = ((((int)(ry * d.D) >> 8) + y & vm) << UBits) + (((int)(rx * d.D) >> 8) + x & hm);
                            Set(at2, d.Depth, (byte)~d.Depth);
                        }
                        break;
                    case 17: // DROP_AreaClamp: (D/2) x (D/2) block
                        for (int ky = 0; ky < d.D >> 1; ky++)
                            for (int kx = 0; kx < d.D >> 1; kx++)
                                Set(((x + kx) & hm) + (((y + ky) & vm) << UBits), d.Depth, d.Depth);
                        break;
                    case 18: // DROP_LeakyTap: counter A += D, drips on wrap
                        d.A += d.D;
                        if (d.A <= d.D) Set(at, d.Depth, (byte)~d.Depth);
                        break;
                    case 19: // DROP_DrippyTap: as LeakyTap, counter re-randomised on each drip
                        d.A += d.D;
                        if (d.A <= d.D) { d.A = (byte)FireRandom.Next(); Set(at, d.Depth, (byte)~d.Depth); }
                        break;
                }
            }
        }

        void Set(int at, byte even, byte odd)
        {
            int m = Field.Length - 1;
            Field[at & m] = even;
            Field[(at + Width / 2) & m] = odd;
        }

        /// <summary>
        /// Fire.dll!0x59f0 UWaterTexture::CalculateWater: ++WaterParity, then Fire.dll!0xee60 runs the even-row
        /// pass Fire.dll!0x16550 (parity even) or the odd-row pass Fire.dll!0x16dc0 (parity odd). Each pass, for
        /// every field cell (r,c) of that row parity, with up = r-1, dn = r+1 (wrapping) and s = r&amp;1 (odd rows sit
        /// half a cell to the right):
        ///   f[r][c] = WaterTable[512 + f[up][c-1+s] + f[up][c+s] + f[dn][c-1+s] + f[dn][c+s] - 2 f[r][c]]
        ///   g(c) = f[dn][c+s] - f[dn][c+s-2];  h(c) = (g(c) + f[up][c+s] - f[up][c+s-2]) &gt;&gt; 1
        ///   pixel(r,   2c-1+s) = R[512 + g(c) + g(c-1)],  pixel(r,   2c+s) = R[512 + 2 g(c)]
        ///   pixel(r-1, 2c-1+s) = R[512 + h(c) + h(c-1)],  pixel(r-1, 2c+s) = R[512 + 2 h(c)]
        /// so every output pixel is rewritten each step from the slopes of the other phase's rows.
        /// (Self-modifying asm; verified byte-exact against an emulation of the original routines.)
        /// </summary>
        protected void CalculateWater()
        {
            _parity++;
            int s = _parity & 1;
            var f = Field; var pix = Indices; var R = RenderTable; var T = _waterTable;
            int hw = HalfW, hmask = hw - 1, w = Width, h = Height;
            for (int r = s; r < h; r += 2)
            {
                int up = ((r - 1) & VMask) * hw, dn = ((r + 1) & VMask) * hw, row = r * hw;
                for (int c = 0; c < hw; c++)
                {
                    int g = f[dn + ((c + s) & hmask)] - f[dn + ((c + s - 2) & hmask)];
                    _g[c] = g;
                    _h[c] = (g + f[up + ((c + s) & hmask)] - f[up + ((c + s - 2) & hmask)]) >> 1;
                }
                int prow = r * w, prowUp = ((r - 1) & VMask) * w;
                for (int c = 0; c < hw; c++)
                {
                    int g = _g[c], gp = _g[(c - 1) & hmask], hh = _h[c], hp = _h[(c - 1) & hmask];
                    int x0 = (2 * c - 1 + s) & UMask, x1 = (2 * c + s) & UMask;
                    pix[prow + x0] = R[512 + g + gp];
                    pix[prow + x1] = R[512 + 2 * g];
                    pix[prowUp + x0] = R[512 + hh + hp];
                    pix[prowUp + x1] = R[512 + 2 * hh];
                    int sum = f[up + ((c - 1 + s) & hmask)] + f[up + ((c + s) & hmask)]
                            + f[dn + ((c - 1 + s) & hmask)] + f[dn + ((c + s) & hmask)];
                    f[row + c] = T[512 + sum - 2 * f[row + c]];
                }
            }
        }
    }

    /// <summary>
    /// UWetTexture: the water slopes become horizontal offsets into SourceTexture (refraction).
    /// Fire.dll!0x9be0 ConstantTimeTick = WaterRedrawDrops, CalculateWater, ApplyWetTexture (needs a SourceTexture).
    /// Palette: the SourceTexture's (Fire.dll!0x9900).
    /// </summary>
    public sealed class WetEngine : WaterEngine
    {
        readonly byte[] _source;   // same size as this texture (LocalSourceBitmap when scaled), null = inactive

        public override bool UsesSourcePalette => true;

        public WetEngine(ProceduralTexture p, int width, int height, byte[] src, int srcW, int srcH)
            : base(p, width, height)
        {
            SetRefractionTable(p.GetInt("WaveAmp") & 0xff);
            // Fire.dll!0x9900 PostLoad: a smaller source is upscaled (nearest, by the UBits/VBits difference) into a
            // local copy; a larger one disables the texture (SourceTexture = None).
            if (src != null && srcW > 0 && srcH > 0 && src.Length >= srcW * srcH)
            {
                int su = Log2(width) - Log2(srcW), sv = Log2(height) - Log2(srcH);
                if (su >= 0 && sv >= 0)
                {
                    _source = new byte[width * height];
                    for (int y = 0; y < height; y++)
                        for (int x = 0; x < width; x++)
                            _source[y * width + x] = src[(y >> sv) * srcW + (x >> su)];
                    Array.Copy(_source, Indices, Indices.Length);
                }
            }
        }

        static int Log2(int v) { int b = 0; while ((1 << b) < v) b++; return b; }

        /// <summary>Fire.dll!0x9d10 SetRefractionTable: R[i] = clamp((int)((i-511) * WaveAmp/512), -128, 127).</summary>
        void SetRefractionTable(int waveAmp)
        {
            double k = waveAmp * 0.001953125;
            for (int i = 0; i < 0x400; i++)
            {
                int v = (int)((i - 0x1ff) * k);
                if (v < -0x80) v = -0x80; else if (v > 0x7e) v = 0x7f;
                RenderTable[i] = (byte)v;
            }
        }

        protected override void ConstantTimeTick()
        {
            if (_source == null || Width < 8 || Height < 8) return;
            WaterRedrawDrops();
            CalculateWater();
            ApplyWetTexture();
        }

        /// <summary>Fire.dll!0x5a40 ApplyWetTexture: pixel(x,y) = source(y, ((sbyte)offset + x) &amp; (USize-1)).</summary>
        void ApplyWetTexture()
        {
            var pix = Indices; int w = Width;
            for (int y = 0; y < Height; y++)
            {
                int o = y * w;
                for (int x = 0; x < w; x++)
                    pix[o + x] = _source[o + (((sbyte)pix[o + x] + x) & UMask)];
            }
        }
    }

    /// <summary>
    /// UWaveTexture: the water slopes are shaded through a light table (Fire.dll!0x9510 SetWaveLight);
    /// Fire.dll!0x9470 ConstantTimeTick = WaterRedrawDrops, CalculateWater. Own palette.
    /// Extra fields: BumpMapLight 0x12f8, BumpMapAngle 0x12f9, PhongRange 0x12fa, PhongSize 0x12fb.
    /// </summary>
    public sealed class WaveEngine : WaterEngine
    {
        public WaveEngine(ProceduralTexture p, int width, int height) : base(p, width, height)
        {
            SetWaveLight(p.GetInt("WaveAmp") & 0xff, p.GetInt("BumpMapLight") & 0xff, p.GetInt("BumpMapAngle") & 0xff,
                p.GetInt("PhongRange") & 0xff, p.GetInt("PhongSize") & 0xff);
        }

        /// <summary>
        /// Fire.dll!0x9510: for slope index i, t = v*1.57075/(|v|+1) + pi/2 with v = (512-i)*WaveAmp/255/196
        /// (a squashed surface angle); diffuse = (256 - PhongRange/2) * cos(t - light); a phong term
        /// 2*PhongRange*(s-|d|)/s is added when d = 2t - light - angle lies within s = PhongSize/512.
        /// x87 evaluation approximated in double (t is re-read as float for the phong term, as in the original).
        /// </summary>
        void SetWaveLight(int waveAmp, int light, int angle, int phongRange, int phongSize)
        {
            float l = (float)(light * (double)0.0123199718f);
            float a = (float)(angle * (double)0.0123199718f);
            double amp = waveAmp * (double)0.003921568859368563f;
            for (int i = 0; i < 0x400; i++)
            {
                double v = (512.0 - i) * amp * (double)0.005102040711790323f;
                double t = (v * (double)1.5707499980926514f) / (Math.Abs(v) + 1.0) + (double)1.5707963705062866f;
                float t32 = (float)t;
                int res = (int)((0x100 - (phongRange >> 1)) * Math.Cos(t - l));
                double d = ((double)t32 + t32) - l - a;
                double s = phongSize * 0.001953125;
                if (d * d < s * s) res += (int)((s - Math.Abs(d)) * (2 * phongRange) / s);
                RenderTable[i] = (byte)(res < 0 ? 0 : res > 0xfe ? 0xff : res);
            }
        }

        protected override void ConstantTimeTick()
        {
            if (Width < 8 || Height < 8) return;
            WaterRedrawDrops();
            CalculateWater();
        }
    }
}
