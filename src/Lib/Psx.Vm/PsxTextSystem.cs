using System;
using System.Collections.Generic;
using Psx.Formats;
using Psx.Formats.Wad;

namespace Psx.Vm
{
    /// <summary>One glyph draw of the 2D layer (!0x19780): glyph code at screen (x, y) of the 512x256 frame, colour (128 = 1.0).</summary>
    public struct PsxGlyphDraw { public int Code, X, Y; public byte R, G, B; }

    /// <summary>
    /// P1.2: level text, the two dialogue boxes and HUD text (HP1 EURO1.GAM). Ported:
    /// <list type="bullet">
    /// <item>the level text table (XSPL, !0x195C8): one string pointer per text id for the chosen language at !0x79184;</item>
    /// <item>the UI string table (&lt;LANGUAGE&gt;.BIN, !0x19418): 0xCC pointers at !0x7D350;</item>
    /// <item>the font metrics (FINU, !0x17754 'FINU' branch, !0x55898, !0x55B84): records at !0x789E4 (advance width
    /// = byte 0), glyph count at !0x789E0 + 4;</item>
    /// <item>the boxes !0x7C0E8 (dialogue, speech) and !0x7BA98 (secondary): layout !0x52804, per-frame update
    /// !0x52FA8 (stream start retry, stream end, page timer, paging, question prompt !0x533A8), close !0x52EF0 / !0x52EAC,
    /// stream state !0x526EC;</item>
    /// <item>text draws (!0x1A070, !0x19D98, !0x19A14 centred at '\', !0x19780 glyph), recorded per frame in
    /// <see cref="Draws"/> for the renderer.</item>
    /// </list>
    /// // Not the original: the draws go to a list (the renderer turns them into sprites from the decoded font), not into
    /// GPU packets; the glyph VRAM cache (!0x559E0) is not modelled.
    /// </summary>
    public sealed class PsxTextSystem
    {
        public const uint BoxMain = 0x8007C0E8, BoxAlt = 0x8007BA98;
        const uint TextTable = 0x80079184, UiTable = 0x8007D350, FontHdr = 0x800789E0, FontRecs = 0x800789E4;
        const uint Language = 0x8007D320, PadNow = 0x80078E10, PadPrev = 0x80078E14;
        /// <summary>Data region for text (above the strat heap; text pointers never go through the &lt;&lt;10 encoding).</summary>
        public const uint DataAddr = 0x80400000;

        readonly StratVm _vm;
        uint _top = DataAddr;
        public readonly List<PsxGlyphDraw> Draws = new List<PsxGlyphDraw>();
        /// <summary>Number of text ids of the level table.</summary>
        public int TextCount { get; private set; }

        public PsxTextSystem(StratVm vm) { _vm = vm; }

        uint Alloc(int bytes)
        {
            uint a = _top;
            _top += (uint)((bytes + 3) & ~3);
            if (_top >= 0x80800000) throw new InvalidOperationException("text data region full");
            _vm.Ram.Clear(a, bytes);
            return a;
        }

        uint PutString(byte[] d, int p)
        {
            int n = 0;
            while (p + n * 2 + 1 < d.Length && Bin.U16(d, p + n * 2) != 0) n++;
            uint a = Alloc(n * 2 + 2);
            _vm.Ram.Load(a, d, p, n * 2);
            return a;
        }

        /// <summary>Loads the level's XSPL (language <paramref name="lang"/>), FINU and the UI table, and resets both boxes (!0x52F70).</summary>
        public void Load(WadFile w, byte[] languageBin, int lang = 0)
        {
            var r = _vm.Ram;
            _top = DataAddr;
            r.W32(Language, lang);
            if (w.Has("XSPL"))
            {
                var c = w["XSPL"];
                var d = w.Data;
                int nlang = Bin.S32(d, c.Offset) + 1, nstr = Bin.S32(d, c.Offset + 4);
                int tbl = c.Offset + 12, bas = tbl + nlang * nstr * 4;
                uint t = Alloc(nstr * 4);
                for (int s = 0; s < nstr; s++)
                    r.W32(t + (uint)(s * 4), PutString(d, bas + (int)(Bin.U32(d, tbl + (s * nlang + Math.Min(lang, nlang - 1)) * 4) & ~1u)));
                r.W32(TextTable, t);
                TextCount = nstr;
            }
            if (w.Has("FINU"))
            {
                var c = w["FINU"];
                uint f = Alloc(c.Size);
                r.Load(f, w.Data, c.Offset, c.Size);
                r.W32(FontHdr, f);
                uint recs = f + 0x10;
                r.W32(FontRecs, recs);
                int count = r.U16(f + 4);
                for (int i = 0; i < count; i++)
                {
                    r.W8(recs + (uint)(i * 8 + 7), 0x41);
                    r.W8(recs + (uint)(i * 8 + 6), r.U8(f));
                }
                // icons (!0x55B84): glyph records of "]<>[$&^_{}##|\@" take the icon size
                uint bmp = recs + (uint)(count * 8), ib = bmp + (uint)r.S32(f + 0xC);
                if (ib + 0x108 <= f + (uint)c.Size)
                {
                    int n = r.S32(ib + 0x100);
                    for (int i = 0; i < n && i < Psx.Formats.Text.PsxFont.IconChars.Length; i++)
                    {
                        uint g = recs + (uint)(Psx.Formats.Text.PsxFont.IconChars[i] * 8), ir = ib + 0x108 + (uint)(i * 16);
                        r.W8(g, (byte)r.S16(ir + 8));
                        r.W8(g + 6, (byte)r.S16(ir + 10));
                        r.W8(g + 7, (byte)r.U16(ir + 6));
                    }
                }
            }
            if (languageBin != null)
            {
                uint t = Alloc(0xCC * 4);
                int o = _vm.Game.Game == Psx.Formats.Strat.PsxGame.HP2 ? 4 : 0;   // HP2's tables start with one u32 (file size - 4)
                for (int i = 0; i < 0xCC && o + 4 <= languageBin.Length; i++)
                {
                    int n = Bin.S32(languageBin, o); o += 4;
                    uint a = Alloc(n);
                    r.Load(a, languageBin, o, Math.Min(n, languageBin.Length - o));
                    r.W32(t + (uint)(i * 4), a);
                    o += n;
                }
                r.W32(UiTable, t);
            }
            Reset(BoxAlt); Reset(BoxMain);
        }

        /// <summary>Level text id -> glyph codes (null when the table is absent or the id out of range).</summary>
        public ushort[] Text(int id)
        {
            uint t = _vm.Ram.U32(TextTable);
            if (t == 0 || id < 0 || id >= TextCount) return null;
            return Codes(_vm.Ram.U32(t + (uint)(id * 4)));
        }

        public ushort[] Codes(uint p)
        {
            var o = new List<ushort>();
            if (p == 0) return o.ToArray();
            for (int i = 0; i < 400; i++) { ushort c = _vm.Ram.U16(p + (uint)(i * 2)); if (c == 0) break; o.Add(c); }
            return o.ToArray();
        }

        public uint TextPtr(int id)
        {
            uint t = _vm.Ram.U32(TextTable);
            return t == 0 || id < 0 || id >= TextCount ? 0 : _vm.Ram.U32(t + (uint)(id * 4));
        }

        public uint UiPtr(int index) { uint t = _vm.Ram.U32(UiTable); return t == 0 ? 0 : _vm.Ram.U32(t + (uint)(index * 4)); }

        // ------------------------------------------------------------------ font metrics
        int GlyphCount => _vm.Ram.U32(FontHdr) == 0 ? 0 : _vm.Ram.U16(_vm.Ram.U32(FontHdr) + 4);
        /// <summary>!0x196E4: advance width of a glyph.</summary>
        public int Width(int c) { uint f = _vm.Ram.U32(FontRecs); return f == 0 ? 8 : _vm.Ram.U8(f + (uint)((c & 0xFFFF) * 8)); }

        /// <summary>!0x19704: width of a string ('#' skips itself and 3 more codes).</summary>
        public int StringWidth(uint p)
        {
            int w = 0;
            for (int i = 0; i < 400; i++)
            {
                ushort c = _vm.Ram.U16(p);
                if (c == 0) break;
                if (c == 0x23) p += 6; else w += Width(c);
                p += 2;
            }
            return w;
        }

        // ------------------------------------------------------------------ drawing (into the per-frame list)
        /// <summary>!0x19780: one glyph; '@' sits 5 pixels higher, other glyphs 1 lower; returns the advance.</summary>
        public int Glyph(int c, int x, int y, uint rgb)
        {
            c &= 0xFFFF;
            if (c >= GlyphCount) return 0;
            if (c != 0x20)
            {
                y += c == 0x40 ? -5 : 1;
                uint f = _vm.Ram.U32(FontHdr);
                Draws.Add(new PsxGlyphDraw { Code = c, X = x, Y = y - _vm.Ram.U8(f + 1), R = (byte)rgb, G = (byte)(rgb >> 8), B = (byte)(rgb >> 16) });
            }
            return Width(c);
        }

        /// <summary>!0x1A070: a box line at (x, y), grey 0x808080, skipping "#hh" stream marks.</summary>
        public void Line(uint p, int x, int y)
        {
            uint rgb = 0x808080;
            for (int i = 0; i < 400; i++)
            {
                ushort c = _vm.Ram.U16(p);
                if (c == 0) break;
                if (c == 0x23) { p += 8; continue; }
                if (IsHp2)
                {
                    // P1.3, HP2 !0x1A574: a '$' inside the text is not drawn; it colours the word up to the next space 0x808000
                    if (c == 0x20) rgb = 0x808080;
                    if (c == 0x24) { rgb = 0x808000; p += 2; continue; }
                }
                x += Glyph(c, x, y, rgb);
                p += 2;
            }
        }

        /// <summary>!0x19D98: a string at (x, y) or right-aligned to x (alignRight), colour r,g,b.</summary>
        public void Draw(uint p, int y, int r, int g, int b, bool alignRight, int x)
        {
            if (alignRight) x -= StringWidth(p);
            for (int i = 0; i < 400; i++)
            {
                ushort c = _vm.Ram.U16(p);
                if (c == 0) break;
                x += Glyph(c, x, y, (uint)(r & 0xFF | (g & 0xFF) << 8 | (b & 0xFF) << 16));
                p += 2;
            }
        }

        /// <summary>!0x19A14 / !0x19E98 / !0x1A044: a string centred in a <paramref name="span"/>-pixel wide frame (or centred on its '\').</summary>
        public void Centred(uint p, int y, int r = 0x80, int g = 0x80, int b = 0x80, int span = 0x200)
        {
            var codes = Codes(p);
            int split = Array.LastIndexOf(codes, (ushort)0x5C);
            uint rgb = (uint)(r & 0xFF | (g & 0xFF) << 8 | (b & 0xFF) << 16);
            if (split < 0)
            {
                int w = 0; foreach (var c in codes) w += Width(c);
                int x = (span >> 1) - (w >> 1);
                foreach (var c in codes) x += Glyph(c, x, y, rgb);
                return;
            }
            // Not the original (detail): the second half after '\' is drawn on the next line (the native continues the
            // same routine; only the first half's layout was read)
            int w1 = 0; for (int i = 0; i < split; i++) w1 += Width(codes[i]);
            int x1 = (span >> 1) - (w1 >> 1);
            for (int i = 0; i < split; i++) x1 += Glyph(codes[i], x1, y, rgb);
            int w2 = 0; for (int i = split + 1; i < codes.Length; i++) w2 += Width(codes[i]);
            int x2 = (span >> 1) - (w2 >> 1);
            for (int i = split + 1; i < codes.Length; i++) x2 += Glyph(codes[i], x2, y + 15, rgb);
        }

        // ------------------------------------------------------------------ boxes
        /// <summary>!0x52F44.</summary>
        public void Reset(uint box)
        {
            var r = _vm.Ram;
            r.W16(box + 0x5A8, 0x1000);
            r.W8(box, 0); r.W8(box + 1, 0); r.W8(box + 2, 0);
            r.W16(box + 0x5C6, 0);
            r.W32(box + 0x5B0, 0); r.W32(box + 0x5B4, -1); r.W32(box + 0x5B8, 0);
        }

        /// <summary>P1.3: HP2's text codes differ (HP2 !0x45A74, !0x587D4): "$nnn" has three digits.</summary>
        public bool IsHp2 => _vm.Game.Game == Psx.Formats.Strat.PsxGame.HP2;
        /// <summary>Bytes taken by a leading "$" number code: "$nn" (HP1, 6) or "$nnn" (HP2, 8).</summary>
        public uint DollarSkip => IsHp2 ? 8u : 6u;
        /// <summary>The value of the "$" number code at <paramref name="p"/> (HP1 !0x52804 two digits, HP2 !0x587D4 three).</summary>
        public int DollarNumber(uint p)
        {
            var r = _vm.Ram;
            return IsHp2 ? (r.U16(p + 2) - 0x30) * 100 + (r.U16(p + 4) - 0x30) * 10 + r.U16(p + 6) - 0x30
                         : (r.U16(p + 2) - 0x30) * 10 + r.U16(p + 4) - 0x30;
        }

        static bool IsHex(int c) => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F');

        /// <summary>!0x52804: lay text id <paramref name="id"/> out into the box (lines of at most 0x1C4 pixels / 0x4F codes).</summary>
        public void Open(uint box, uint strat, int id)
        {
            var r = _vm.Ram;
            for (int i = 8; i >= 0; i--) r.W16(box + 4 + (uint)(i * 0xA0), 0);
            uint s = TextPtr(id);
            if (s == 0) return;
            int lines = 0;
            ushort ch = r.U16(s);
            if (ch == 0x23)
            {
                // "#hhh " -> stream number (hex), !0x52580
                int v = 0, n = 1;
                uint q = s + 2;
                while (true) { int c = r.U16(q); n++; if (!IsHex(c)) break; v = v << 4 | (c < 0x3A ? c - 0x30 : c - 0x37); q += 2; }
                s += (uint)(n * 2);
                StartStream(box, v);
                if (r.S32(box + 0x5B4) == -1) { r.W32(box + 0x5BC, v); r.W32(box + 0x5B8, IsHp2 ? 8 : 4); }   // HP2 !0x587D4 retries 8 times
                ch = r.U16(s);
            }
            if (ch == 0x24)
            {
                // "$nn" (HP1) / "$nnn" (HP2 !0x587D4: three digits, a 4-character code)
                if (box == BoxMain) r.W32(0x8007C6E4, DollarNumber(s) * 0x1000);
                s += DollarSkip;
                ch = r.U16(s);
            }
            if (ch == 0x2A && box == BoxAlt) { r.W8(BoxAlt, 0); return; }
            int brk = 0, prevBrk = 0, width = 0, i0 = 0, lineOff = 0, lastWidth = 0;
            while (true)
            {
                int hard = 0;
                int ci = r.U16(s + (uint)(i0 * 2));
                int b = i0;
                if (ci == 0x20) { prevBrk = brk; width += Width(0x20); }
                else if (ci != 0 && ci != 10) { width += Width(ci); b = brk; }
                brk = b;
                ci = r.U16(s + (uint)(i0 * 2));
                if (ci != 0 && ci != 10 && width < 0x1C5 && i0 < 0x4F) { i0++; continue; }
                if (brk == 0) { brk = i0; if (0x1C4 < width || 0x4E < i0) hard = 1; }
                if (r.U32(Language) == 1)
                    for (int k = 0; k < 5; k++)
                        if (r.U16(s + (uint)((brk + 1) * 2)) == r.U8(0x80078978 + (uint)k)) brk = prevBrk;
                for (int k = 0; k < brk && lines < 9; k++) r.W16(box + 4 + (uint)(lineOff + k * 2), (short)r.U16(s + (uint)(k * 2)));
                if (lines < 9) r.W16(box + 4 + (uint)(lineOff + brk * 2), 0);
                lineOff += 0xA0;
                lines++;
                lastWidth = width;
                if (r.U16(s + (uint)(i0 * 2)) == 0 || lines >= 9) break;
                s += (uint)(brk * 2 - (hard * 2 - 2));
                i0 = 0; brk = 0; width = 0; prevBrk = 0;
            }
            r.W8(box, 1);
            r.W8(box + 1, (byte)lines);
            r.W8(box + 2, 0);
            r.W16(box + 0x5A8, 0); r.W16(box + 0x5AA, 0);
            r.W32(box + 0x5CC, strat);
            r.W8(box + 0x5C9, 0x14);
            r.W16(box + 0x5AC, (short)(r.U16(PadNow) & 0xF008));
            r.W16(box + 0x5A4, (short)(lines == 1 ? (0x200 - lastWidth) >> 1 : 0x1E));
            byte vis = (byte)(r.U16(box + 0x5C4) == 0 ? 3 : 2);
            if (lines < vis) vis = (byte)lines;
            r.W8(box + 3, vis);
            int t = 0x1E;
            for (int k = 0; k < vis; k++) t += LineLen(box, k) * 3;
            r.W16(box + 0x5C6, (short)t);
            r.W16(box + 0x5A6, (short)(box == BoxMain || r.U32(0x800789AC) != 0 ? 0xCE : 0xE1));
        }

        int LineLen(uint box, int line)
        {
            uint p = box + 4 + (uint)(line * 0xA0);
            int n = 0;
            while (n < 0x50 && _vm.Ram.U16(p + (uint)(n * 2)) != 0) n++;
            return n;
        }

        /// <summary>!0x525EC: (re)start the box's speech stream <paramref name="id"/> on the stream group (kind 4 table).</summary>
        void StartStream(uint box, int id)
        {
            var r = _vm.Ram;
            var snd = _vm.Sound;
            if (r.S32(box + 0x5B4) != -1) { snd?.Stop((int)r.U32(box + 0x5B0), r.S32(box + 0x5B4)); r.W32(box + 0x5B4, -1); }
            int g = r.S32(box + 0x5B0);
            if (g == 0 && snd != null) { g = snd.AllocGroup(1, 1); r.W32(box + 0x5B0, g); }
            int v = snd?.Start(g, 4, id, 0x7F, 0x1000, 0, 0x7F, 0x7F) ?? -1;
            r.W32(box + 0x5B4, v);
        }

        /// <summary>!0x526EC: -1 stream pending, 0 no stream / finished (marks it done), 1 playing.</summary>
        public int StreamState(uint box)
        {
            var r = _vm.Ram;
            if (r.S32(box + 0x5B8) != 0) return -1;
            if (r.S32(box + 0x5B4) < 0) return 0;
            bool on = _vm.Sound != null && _vm.Sound.IsPlaying((int)r.U32(box + 0x5B0), r.S32(box + 0x5B4));
            if (!on) { r.W32(box + 0x5B4, -1); return 0; }
            return 1;
        }

        /// <summary>!0x5279C: stop the box's stream.</summary>
        public void StopStream(uint box)
        {
            var r = _vm.Ram;
            if (r.S32(box + 0x5B4) == -1) return;
            _vm.Sound?.Stop((int)r.U32(box + 0x5B0), r.S32(box + 0x5B4));
            r.W32(box + 0x5B4, -1); r.W32(box + 0x5B8, 0);
        }

        /// <summary>!0x52EF0 / !0x52EAC: close a box now.</summary>
        public void Close(uint box)
        {
            _vm.Ram.W8(box, 0);
            if (StreamState(box) != 0) StopStream(box);
        }

        /// <summary>Var 0x88 (!0x3C8F0): main box open -> its stream state, or 0x1000 without a stream; else the alt box; else 0.</summary>
        public int Var88()
        {
            var r = _vm.Ram;
            if (r.U8(BoxMain) != 0) return r.S32(BoxMain + 0x5B4) >= 0 ? StreamState(BoxMain) : 0x1000;
            if (r.U8(BoxAlt) != 0) return r.S32(BoxAlt + 0x5B4) >= 0 ? StreamState(BoxAlt) : 0x1000;
            return 0;
        }

        /// <summary>Per frame (!0x53568, from the mode-3 frame !0x27028): the skip check, then both boxes; clears last frame's draws first.</summary>
        public void Frame()
        {
            var r = _vm.Ram;
            // !0x27028: Square/Start released while the main box is open and skippable -> skip the page (0x2000)
            uint now = r.U32(PadNow), prev = r.U32(PadPrev);
            if (r.U8(BoxMain) != 0 && r.S32(BoxMain + 0x5C0) > 0 && (prev & 0x8008) != 0 && (now & 0x8008) == 0)
            {
                if (r.U32(BoxMain + 0x5AC) == 0) r.W16(BoxMain + 0x5AA, 0x2000); else r.W32(BoxMain + 0x5AC, 0);
            }
            Update(BoxAlt);
            Update(BoxMain);
        }

        /// <summary>!0x52FA8: one box per frame.</summary>
        void Update(uint box)
        {
            var r = _vm.Ram;
            if (r.U8(box) == 0) return;
            if (r.S16(box + 0x5A8) != 0) { r.W8(box, 0); return; }
            if (r.S32(box + 0x5B8) != 0)
            {
                r.W32(box + 0x5B8, r.S32(box + 0x5B8) - 1);
                StartStream(box, r.S32(box + 0x5BC));
                if (r.S32(box + 0x5B4) > -1) r.W32(box + 0x5B8, 0);
            }
            if (r.U32(0x800789B0) < 0x20 && box == BoxMain && r.U32(0x800789B0) != 0) { r.W16(0x8007C690, 0); r.W16(0x8007C692, 0); return; }
            int st = StreamState(box);
            if (0 < st) r.W16(box + 0x5C6, 0);   // a playing stream holds the page (its volume is refreshed to 0x7F in the original)
            if (r.S32(box + 0x5C0) < 0 && r.U32(0x8007C960) == r.U32(0x8007C6E4)) r.W32(box + 0x5C0, 0x1000);
            if (r.U8(box + 0x5C9) != 0) { r.W16(box + 0x5AA, 0); r.W8(box + 0x5C9, (byte)(r.U8(box + 0x5C9) - 1)); }
            int k;
            bool page = r.S16(box + 0x5AA) != 0 && r.S32(box + 0x5C0) >= 1;
            if (!page)
            {
                if (0 < r.S16(box + 0x5C6)) { k = r.U16(box + 0x5C4) == 0 ? 3 : 2; goto draw; }
                if (r.U16(box + 0x5C4) != 0) { k = 2; goto draw; }
                if (st != 0) { k = 3; goto draw; }
            }
            // next page (or close after the last)
            byte lines = r.U8(box + 1), first = r.U8(box + 2), vis = r.U8(box + 3);
            if (lines - first <= vis)
            {
                if (st != 0) StopStream(box);
                r.W16(box + 0x5A8, (short)(0 < r.S16(box + 0x5C6) ? r.S16(box + 0x5AA) : 0x1000));
                r.W16(box + 0x5C6, 0);
                return;
            }
            r.W16(box + 0x5AA, 0);
            first = (byte)(first + vis);
            r.W8(box + 2, first);
            if (r.S16(box + 0x5C6) < 1)
            {
                if (lines - first < vis) { vis = (byte)(lines - first); r.W8(box + 3, vis); }
                int t = 0x1E;
                // HP1 !0x52FA8 adds twice each line's pixel width (!0x19704); HP2 !0x59050 (its timer at +0x5CA) adds each
                // line's character count (!0x587A8, the codes up to the 0) (P1.3 p1hp2c)
                for (int i = 0; i < vis; i++) t += IsHp2 ? LineLen(box, first + i) : StringWidthLine(box, first + i) * 2;
                r.W16(box + 0x5C6, (short)t);
            }
            k = r.U16(box + 0x5C4) == 0 ? 3 : 2;
        draw:
            vis = r.U8(box + 3); first = r.U8(box + 2);
            int y = r.U16(box + 0x5A6) + (k - vis) * 0xF / 2;
            for (int i = 0; i < vis; i++, y += 0xF) Line(box + 4 + (uint)((first + i) * 0xA0), r.S16(box + 0x5A4), y);
            if (0 < r.S16(box + 0x5C6)) r.W16(box + 0x5C6, (short)(r.S16(box + 0x5C6) - r.S32(0x8007BA6C)));
            Question(box);
        }

        int StringWidthLine(uint box, int line) => StringWidth(box + 4 + (uint)(line * 0xA0));

        /// <summary>!0x533A8: the yes/no prompt of a question box (+0x5C4): Left / Right choose (+0x5C8), Square answers.</summary>
        void Question(uint box)
        {
            var r = _vm.Ram;
            if (r.U16(box + 0x5C4) == 0) return;
            byte sel = r.U8(box + 0x5C8);
            uint yes = UiPtr(0x324 / 4), no = UiPtr(0x1F8 / 4);
            if (yes != 0) Centred(yes, 0xEC, sel == 1 ? 0x80 : 0x60, sel == 1 ? 0x80 : 0x60, sel == 1 ? 0x80 : 0x60, 0xE0 * 2);
            if (no != 0) Centred(no, 0xEC, sel == 0 ? 0x80 : 0x60, sel == 0 ? 0x80 : 0x60, sel == 0 ? 0x80 : 0x60, 0x120 * 2);
            uint now = r.U32(PadNow);
            if ((now & 0x80) != 0 && sel == 0) r.W8(box + 0x5C8, 1);
            if ((now & 0x20) != 0 && sel != 0) r.W8(box + 0x5C8, 0);
            if ((now & 0x8000) != 0 && r.S16(box + 0x5A8) == 0)
            {
                if (r.U8(box + 0x5C8) == 0) { r.W16(box + 0x5A8, 0x1000); StopStream(box); }
                else r.W16(box + 0x5A8, 0x2000);
            }
        }
    }
}
