using System;
using Unreal.Formats.Textures;

namespace HPRemake.Content.Procedural
{
    /// <summary>
    /// UIceTexture: a GlassTexture (displacement map) panned over a SourceTexture; each output pixel takes the
    /// source pixel shifted horizontally by the glass value. Palette: the SourceTexture's (Fire.dll!0x9f20).
    /// Field offsets: GlassTexture 0xd8, SourceTexture 0xdc, PanningStyle 0xe0, TimeMethod 0xe1,
    /// HorizPanSpeed 0xe2, VertPanSpeed 0xe3, Frequency 0xe4, Amplitude 0xe5, MoveIce 0xe8 bit0, MasterCount 0xec,
    /// UDisplace 0xf0, VDisplace 0xf4, UPosition 0xf8, VPosition 0xfc, OldU/VDisplace 0x104/0x108,
    /// LocalSource 0x114, ForceRefresh 0x118.
    /// </summary>
    public sealed class IceEngine : ProceduralEngine
    {
        readonly byte[] _glass, _source;   // both Width x Height when animating, else null
        readonly int _panning, _timeMethod, _hSpeed, _vSpeed, _freq, _amp;
        readonly bool _moveIce;
        float _masterCount, _uDisp, _vDisp, _uPos, _vPos;
        int _oldU, _oldV;
        bool _forceRefresh = true;

        public override bool UsesSourcePalette => true;

        public IceEngine(ProceduralTexture p, int width, int height, byte[] src, int srcW, int srcH,
            byte[] glass, int glassW, int glassH) : base(p, width, height)
        {
            _panning = p.GetInt("PanningStyle");
            _timeMethod = p.GetInt("TimeMethod");
            _hSpeed = p.GetInt("HorizPanSpeed") & 0xff;
            _vSpeed = p.GetInt("VertPanSpeed") & 0xff;
            _freq = p.GetInt("Frequency") & 0xff;
            _amp = p.GetInt("Amplitude") & 0xff;
            _moveIce = p.GetInt("MoveIce") != 0;
            _masterCount = p.GetFloat("MasterCount");
            _uDisp = p.GetFloat("UDisplace");
            _vDisp = p.GetFloat("VDisplace");
            _uPos = p.GetFloat("UPosition");
            _vPos = p.GetFloat("VPosition");

            // Fire.dll!0x9f20 PostLoad: everything must match this texture's size; otherwise the glass is dropped and
            // the (nearest-upscaled) source is copied into the texture once (LocalSource) and never animated;
            // a source larger than the texture disables it entirely.
            bool srcOk = src != null && srcW > 0 && srcH > 0 && src.Length >= srcW * srcH;
            bool glassOk = glass != null && glassW == width && glassH == height && glass.Length >= width * height;
            if (!srcOk) return;
            if (srcW == width && srcH == height && glassOk)
            {
                _source = src; _glass = glass;
                return;
            }
            int su = Log2(width) - Log2(srcW), sv = Log2(height) - Log2(srcH);
            if (su < 0 || sv < 0) return;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    Indices[y * width + x] = src[(y >> sv) * srcW + (x >> su)];
        }

        static int Log2(int v) { int b = 0; while ((1 << b) < v) b++; return b; }

        /// <summary>Fire.dll!0xa4b0 UIceTexture::Tick: RealTimeScroll renders every frame with the real delta.</summary>
        public override void Tick(float deltaSeconds)
        {
            if (_timeMethod != 0) { if (deltaSeconds > 0f) RenderIce(deltaSeconds); }
            else base.Tick(deltaSeconds);
        }

        /// <summary>Fire.dll!0xa340 ConstantTimeTick: RenderIce(1/120).</summary>
        protected override void ConstantTimeTick() => RenderIce(0.008333334f);

        /// <summary>Fire.dll!0xa600 RenderIce: move, and re-blit when the rounded position changed.</summary>
        void RenderIce(float dt)
        {
            if (_glass == null || _source == null) return;
            MoveIcePosition(dt);
            int u = RoundEven(_uPos), v = RoundEven(_vPos);
            if (u == _oldU && v == _oldV && !_forceRefresh) return;
            _oldU = u; _oldV = v;
            if (_moveIce) BlitTexIce(u, v); else BlitIceTex(u, v);
            _forceRefresh = false;
        }

        static int RoundEven(float f) => (int)Math.Round(f, MidpointRounding.ToEven); // x87 fistp

        /// <summary>Fire.dll!0x5b40 MoveIcePosition (float32 arithmetic as in the original).</summary>
        void MoveIcePosition(float dt)
        {
            float mc = dt * 120f + _masterCount;
            _masterCount = mc;
            float du = (sbyte)(_hSpeed - 0x80) * dt;
            _uDisp = _uDisp - (du + du);
            float dv = (sbyte)(_vSpeed - 0x80) * dt;
            _vDisp = dv + dv + _vDisp;
            float amp = _amp + 1, fr = _freq + 1;
            switch (_panning)
            {
                case 0: // SLIDE_Linear
                    _uPos = _uDisp; _vPos = _vDisp;
                    break;
                case 1: // SLIDE_Circular
                    _uPos = RoundEven(amp * (float)Math.Sin(fr * mc * 0.0012f)) + _uDisp;
                    _vPos = RoundEven(amp * (float)Math.Cos(fr * _masterCount * 0.0012f)) + _vDisp;
                    break;
                case 2: // SLIDE_Gestation
                    _uPos = RoundEven(amp * (float)Math.Sin(fr * mc * 0.0012f)) + _uDisp;
                    _vPos = RoundEven(amp * (float)Math.Cos(fr * _masterCount * 0.0011f)) + _vDisp;
                    break;
                case 3: // SLIDE_WavyX
                    _vPos = _vDisp;
                    _uPos = RoundEven(amp * 0.5f * (float)Math.Sin(fr * mc * 0.0012f)) + _uDisp;
                    break;
                case 4: // SLIDE_WavyY
                    _uPos = _uDisp;
                    _vPos = RoundEven(amp * 0.5f * (float)Math.Cos(fr * mc * 0.0012f)) + _vDisp;
                    break;
            }
        }

        /// <summary>
        /// MoveIce=True, Fire.dll!0x5e90 BlitTexIce (+ asm row helpers Fire.dll!0x5ff0 / 0x6070):
        /// out(x,y) = Source(y, (Glass((y+V)&amp;vm, (x+U)&amp;um) + x) &amp; um) — the glass pans, the source stays.
        /// </summary>
        void BlitTexIce(int u, int v)
        {
            int w = Width; u &= UMask; v &= VMask;
            for (int y = 0; y < Height; y++)
            {
                int o = y * w, g = ((y + v) & VMask) * w;
                for (int x = 0; x < w; x++)
                    Indices[o + x] = _source[o + ((_glass[g + ((x + u) & UMask)] + x) & UMask)];
            }
        }

        /// <summary>
        /// MoveIce=False, Fire.dll!0x6210 BlitIceTex: out(x,y) = Source((y+V)&amp;vm, (Glass(y,x) + x + U) &amp; um) — the
        /// source pans under a fixed glass. **Uncertain** (operand roles read from a stack-mangled decompile; no
        /// HP1 texture uses MoveIce=False).
        /// </summary>
        void BlitIceTex(int u, int v)
        {
            int w = Width; u &= UMask; v &= VMask;
            for (int y = 0; y < Height; y++)
            {
                int o = y * w, s = ((y + v) & VMask) * w;
                for (int x = 0; x < w; x++)
                    Indices[o + x] = _source[s + ((_glass[o + x] + x + u) & UMask)];
            }
        }
    }
}
