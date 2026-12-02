using System;
using HP.Sim;

namespace HP.Game.HP1.Engine
{
    /// <summary>Drawing state passed with every primitive (the UCanvas fields the render device reads).</summary>
    public struct CanvasDrawState
    {
        /// <summary>Canvas.DrawColor (the HUD scripts set R/G/B; 255 = full intensity, multiplied with the texture).</summary>
        public Core.Object.Color DrawColor;
        /// <summary>Canvas.Style (ERenderStyle: 1 normal, 2 masked, 3 translucent, 4 modulated, 0 = draw nothing).</summary>
        public byte Style;
        /// <summary>Canvas.bNoSmooth: point sampling.</summary>
        public bool bNoSmooth;
        /// <summary>Canvas.Z (1 = no screen flash).</summary>
        public float Z;
    }

    /// <summary>
    /// The render back end of the UE1 Canvas (docs/specs/hp1-magic.md §5): what the unity agent implements. All
    /// coordinates are in canvas pixels of the HUD's logical canvas (<see cref="Canvas.SizeX"/> × <see cref="Canvas.SizeY"/>,
    /// the original 640×480 layout; for widescreen the recommended canvas is 480 high and 480·aspect wide, so the HUD
    /// script's own SizeX-relative anchoring places right-hand items at the right edge). Layout (positions, wrapping,
    /// clipping, CurX/CurY bookkeeping) is done by <see cref="Canvas"/> exactly as Engine.dll does it; the back end only
    /// measures and draws.
    /// </summary>
    public interface ICanvasBackend
    {
        /// <summary>Texture'X'.USize / VSize (texture content). False if unknown (the call is then skipped).</summary>
        bool GetTextureSize(ObjRef texture, out int uSize, out int vSize);

        /// <summary>
        /// Glyph cell of character <paramref name="c"/> in a font (UFont page/character table: USize, VSize). False when
        /// the font has no glyph for it (Canvas then retries an a–z letter as upper case, as WrappedPrint does).
        /// </summary>
        bool GetGlyphSize(ObjRef font, char c, out int width, out int height);

        /// <summary>UCanvas::DrawTile after clipping to the frame: draw texture rect (u, v, ul, vl) at (x, y) size (xl, yl).</summary>
        void DrawTile(ObjRef texture, float x, float y, float xl, float yl, float u, float v, float ul, float vl, in CanvasDrawState state);

        /// <summary>Draws one already laid-out text line at (x, y) glyph by glyph (glyph advance = width + Canvas.SpaceX).</summary>
        void DrawText(ObjRef font, string text, float x, float y, float spaceX, in CanvasDrawState state);

        /// <summary>Core.Object.Localize(Section, Key, Package) for the current language (.int/.xxx files).</summary>
        string Localize(string section, string key, string package);

        /// <summary>Core.Object.GetLanguage() (e.g. "INT").</summary>
        string Language { get; }

        /// <summary>A sound the HUD plays while drawing (baseHud.DrawCountdown timer ticks): presentation-only.</summary>
        void PlayHudSound(ObjRef sound, float volume);
    }

    /// <summary>
    /// Hand port of Engine.Canvas (work/hp1/src/Engine/Canvas.uc) and its natives in Engine.dll (UCanvas::execDrawTile
    /// !0x89530 + UCanvas::DrawTile !0x875f0, execDrawText !0x89290 + WrappedPrint !0x87c10, execTextSize !0x8a580,
    /// execStrLen !0x88f90), drawing through an <see cref="ICanvasBackend"/>. A Canvas lives on the presentation side only:
    /// the HUD's PostRender writes to it every rendered frame; it is never part of the simulation.
    /// </summary>
    public partial class Canvas
    {
        /// <summary>Render back end (Unity). Not part of the original object.</summary>
        [HP.Sim.NonSnapshot] public ICanvasBackend Backend;

        /// <summary>Creates a canvas of the given logical size (UCanvas::Update sets SizeX/SizeY/ClipX/ClipY from the frame).</summary>
        public Canvas(ICanvasBackend backend, int sizeX, int sizeY) : this()
        {
            Backend = backend;
            SetFrameSize(sizeX, sizeY);
        }

        /// <summary>UCanvas::Update (Engine.dll!0x88ea0): frame size → SizeX/SizeY, ClipX/ClipY; then the script Reset.</summary>
        public void SetFrameSize(int sizeX, int sizeY)
        {
            SizeX = sizeX; SizeY = sizeY;
            ClipX = sizeX; ClipY = sizeY;
            Reset();
        }

        CanvasDrawState State => new CanvasDrawState { DrawColor = DrawColor, Style = Style, bNoSmooth = bNoSmooth, Z = Z };

        // ------------------------------------------------------------------------------------------
        // Script functions (Canvas.uc)

        /// <summary>Engine.Canvas.Reset (event). The defaults are Canvas.default (Z 1, Style 1, DrawColor 127/127/127).</summary>
        public virtual void Reset()
        {
            var d = Defaults;
            Font = d.Font;
            SpaceX = d.SpaceX; SpaceY = d.SpaceY;
            OrgX = d.OrgX; OrgY = d.OrgY;
            CurX = d.CurX; CurY = d.CurY;
            Style = d.Style;
            DrawColor = d.DrawColor;
            CurYL = d.CurYL;
            bCenter = false;
            bNoSmooth = false;
            Z = 1.0f;
        }

        static Canvas _defaults;
        static Canvas Defaults => _defaults ??= new Canvas();

        /// <summary>Engine.Canvas.SetPos.</summary>
        public virtual void SetPos(float X, float Y) { CurX = X; CurY = Y; }

        /// <summary>Engine.Canvas.SetOrigin.</summary>
        public virtual void SetOrigin(float X, float Y) { OrgX = X; OrgY = Y; }

        /// <summary>Engine.Canvas.SetClip.</summary>
        public virtual void SetClip(float X, float Y) { ClipX = X; ClipY = Y; }

        /// <summary>Engine.Canvas.DrawPattern.</summary>
        public virtual void DrawPattern(ObjRef Tex, float XL, float YL, float Scale)
            => DrawTile(Tex, XL, YL, (CurX - OrgX) * Scale, (CurY - OrgY) * Scale, XL * Scale, YL * Scale);

        /// <summary>Engine.Canvas.DrawIcon: the whole texture at Scale (texture size from the back end).</summary>
        public virtual void DrawIcon(ObjRef Tex, float Scale)
        {
            if (Tex.IsNone) return;
            if (!TexSize(Tex, out int u, out int v)) return;
            DrawTile(Tex, u * Scale, v * Scale, 0f, 0f, u, v);
        }

        /// <summary>Engine.Canvas.DrawRect.</summary>
        public virtual void DrawRect(ObjRef Tex, float RectX, float RectY)
        {
            if (!TexSize(Tex, out int u, out int v)) return;
            DrawTile(Tex, RectX, RectY, 0f, 0f, u, v);
        }

        /// <summary>Texture'X'.USize/VSize as script reads them (0 when unknown).</summary>
        public int USize(ObjRef tex) => TexSize(tex, out int u, out _) ? u : 0;
        public int VSize(ObjRef tex) => TexSize(tex, out _, out int v) ? v : 0;

        bool TexSize(ObjRef tex, out int u, out int v)
        {
            u = v = 0;
            return !tex.IsNone && Backend != null && Backend.GetTextureSize(tex, out u, out v);
        }

        // ------------------------------------------------------------------------------------------
        // Natives

        /// <summary>
        /// UCanvas::execDrawTile (Engine.dll!0x89530): with a texture and Style != 0, draw at (OrgX+CurX, OrgY+CurY);
        /// then CurX = SpaceX + CurX + XL and CurYL = max(CurYL, YL) (also with Style 0, which only measures).
        /// </summary>
        public virtual void DrawTile(ObjRef Tex, float XL, float YL, float U, float V, float UL, float VL)
        {
            if (Tex.IsNone) return; // "DrawTile: Missing Texture" (logged)
            if (Style != 0) FrameDrawTile(Tex, CurX + OrgX, CurY + OrgY, XL, YL, U, V, UL, VL);
            CurX = SpaceX + CurX + XL;
            if (CurYL < YL) CurYL = YL;
        }

        /// <summary>
        /// UCanvas::DrawTile (Engine.dll!0x875f0): rejects empty or off-frame tiles and clips the rectangle to the frame
        /// (0..SizeX, 0..SizeY), adjusting U/V/UL/VL proportionally, then hands it to the render device.
        /// </summary>
        public void FrameDrawTile(ObjRef Tex, float X, float Y, float XL, float YL, float U, float V, float UL, float VL)
        {
            float fx = SizeX, fy = SizeY;
            if (!(0f < XL && 0f < YL)) return;
            float x2 = X + XL, y2 = Y + YL;
            if (!(0f < x2 && 0f < y2 && X < fx && Y < fy)) return;
            if (X < 0f)
            {
                float d = X * UL / XL;
                X = 0f; U -= d; UL = d + UL; XL = x2;
            }
            if (Y < 0f)
            {
                float d = Y * VL / YL;
                Y = 0f; V -= d; VL = d + VL; YL = y2;
            }
            float rx = fx - X;
            if (rx < XL) { UL = (rx - XL) * UL / XL + UL; XL = rx; }
            float ry = fy - Y;
            if (ry < YL) { VL = (ry - YL) * VL / YL + VL; YL = ry; }
            Backend?.DrawTile(Tex, X, Y, XL, YL, U, V, UL, VL, State);
        }

        /// <summary>
        /// UCanvas::execDrawTileClipped (Engine.dll!0x89df0): DrawTile clipped to ClipX/ClipY relative to the origin.
        /// **uncertain**: the clip arithmetic follows the stock UE1 implementation; no HP1 HUD path calls it.
        /// </summary>
        public virtual void DrawTileClipped(ObjRef Tex, float XL, float YL, float U, float V, float UL, float VL)
        {
            if (Tex.IsNone) return;
            if (CurX < 0f) { float d = CurX * UL / XL; U -= d; UL += d; XL += CurX; CurX = 0f; }
            if (CurY < 0f) { float d = CurY * VL / YL; V -= d; VL += d; YL += CurY; CurY = 0f; }
            if (XL > ClipX - CurX) { UL += (ClipX - CurX - XL) * UL / XL; XL = ClipX - CurX; }
            if (YL > ClipY - CurY) { VL += (ClipY - CurY - YL) * VL / YL; YL = ClipY - CurY; }
            DrawTile(Tex, XL, YL, U, V, UL, VL);
        }

        /// <summary>
        /// UCanvas::execDrawText (Engine.dll!0x89290): without a font nothing happens; with Style != 0 the text is laid
        /// out and drawn by WrappedPrint (which also advances CurY per line); then CurX += XL, CurYL = max(CurYL, YL), and
        /// with CR: CurX = 0, CurYL = 0, CurY += the new CurYL.
        /// </summary>
        public virtual void DrawText(string Text, bool CR = default)
        {
            if (Font.IsNone) return; // "DrawText: No font" (logged)
            int XL = 0, YL = 0;
            if (Style != 0) WrappedPrint(Style, out XL, out YL, Font, bCenter, Text ?? "");
            CurX = XL + CurX;
            float yl = CurYL;
            if (yl < YL) yl = YL;
            CurYL = yl;
            if (CR)
            {
                CurX = 0f;
                CurYL = 0f;
                CurY = yl + CurY;
            }
        }

        /// <summary>
        /// UCanvas::execTextSize (Engine.dll!0x8a580): measures without drawing: saves ClipX/CurX/CurY (as integers: ftol),
        /// sets CurX = CurY = 0 and ClipX = 32767, runs WrappedPrint with Style 0, then restores the truncated values.
        /// </summary>
        public virtual void TextSize(string String, ref float XL, ref float YL)
        {
            if (Font.IsNone) return; // "TextSize: No font"
            int clip = (int)ClipX, cx = (int)CurX, cy = (int)CurY;
            CurX = 0f; CurY = 0f; ClipX = 32767f;
            WrappedPrint(0, out int xl, out int yl, Font, false, String ?? "");
            CurY = cy; CurX = cx; ClipX = clip;
            XL = xl; YL = yl;
        }

        /// <summary>
        /// UCanvas::execStrLen (Engine.dll!0x88f90): like TextSize but wrapping at the current ClipX.
        /// **uncertain**: save/restore details assumed identical to TextSize.
        /// </summary>
        public virtual void StrLen(string String, ref float XL, ref float YL)
        {
            if (Font.IsNone) return;
            int cx = (int)CurX, cy = (int)CurY;
            CurX = 0f; CurY = 0f;
            WrappedPrint(0, out int xl, out int yl, Font, false, String ?? "");
            CurY = cy; CurX = cx;
            XL = xl; YL = yl;
        }

        /// <summary>
        /// UCanvas::execDrawTextClipped (Engine.dll!0x8a230): one line at the current position, cut at ClipX, no
        /// wrapping. **uncertain**: hot-key underlining is not drawn; not used by the HP1 HUD.
        /// </summary>
        public virtual void DrawTextClipped(string Text, bool bCheckHotKey = default)
        {
            if (Font.IsNone || Text == null) return;
            int w = 0, h = 0, n = 0;
            for (; n < Text.Length; n++)
            {
                Glyph(Font, Text[n], out int gw, out int gh);
                int adv = (int)(gw + SpaceX);
                if (CurX + w + adv > ClipX) break;
                w += adv;
                if (h < gh) h = gh;
            }
            if (Style != 0 && n > 0) Backend?.DrawText(Font, Text.Substring(0, n), OrgX + CurX, OrgY + CurY, SpaceX, State);
            CurX += w;
            if (CurYL < h) CurYL = h;
        }

        /// <summary>
        /// UCanvas::WrappedPrint (Engine.dll!0x87c10): wraps <paramref name="Text"/> at ClipX and draws each line (when
        /// Style != 0, and the line is inside the frame vertically) at OrgX+CurX (centred: OrgX + CurX − width/2),
        /// OrgY+CurY. Break candidates: until the first word end of a line every character position is a candidate (so
        /// an over-long first word is cut, not dropped), after it only word ends (before a space, line feed or the end).
        /// Not centred, a line's width starts at CurX. Per line: CurY += line height, YL += it, XL = max width, then
        /// CurX = 0 (not centred) or its value at the call (centred); only spaces are skipped after a line, so a line
        /// feed ends the text. KW changes kept: Big/Large fonts become MedFont when the language is not INT; a missing
        /// a–z glyph is retried as upper case. Not ported: RenderNative TrueType fonts (Asian languages) and the font
        /// remap table. **uncertain**: the glyph advance (width + SpaceX), line height (height + SpaceY) and the centred
        /// x are read from the stock UE1 layout; the ftol operands are not visible in the decompile.
        /// </summary>
        const char LF = (char)10;

        public void WrappedPrint(byte style, out int XL, out int YL, ObjRef font, bool center, string text)
        {
            XL = 0; YL = 0;
            if (ClipX < 0f || ClipY < 0f || string.IsNullOrEmpty(text)) return;
            if ((font == LargeFont || font == BigFont) && Backend != null &&
                !string.Equals(Backend.Language, "INT", StringComparison.OrdinalIgnoreCase))
                font = MedFont;
            float startX = CurX;
            int pos = 0;
            while (true)
            {
                int lineW = center ? 0 : (int)CurX;
                int lineH = 0;
                int breakAt = 0, breakW = 0, breakH = 0;
                bool wordEndSeen = false;
                int i = pos;
                while (i < text.Length && text[i] != LF)
                {
                    Glyph(font, text[i], out int gw, out int gh);
                    lineW += (int)(gw + SpaceX);
                    int h = (int)(gh + SpaceY);
                    if (lineH < h) lineH = h;
                    if (lineW > ClipX) break;
                    i++;
                    bool wordEnd = i >= text.Length || text[i] == ' ' || text[i] == LF;
                    if (wordEnd || !wordEndSeen)
                    {
                        breakAt = i - pos; breakW = lineW; breakH = lineH;
                        if (wordEnd) wordEndSeen = true;
                    }
                }
                if (breakAt == 0) return;
                string line = text.Substring(pos, breakAt);
                if (style != 0)
                {
                    float y = OrgY + CurY;
                    if (y < SizeY && 0f < breakH + y)
                    {
                        // Centred: the line's middle is at CurX (Engine.dll!0x1038805f: ftol(CurX − width/2), the
                        // halving an integer division), then OrgX is added; HP1's only bCenter user is the parchment
                        // loading screen (HPMenu.HPConsole.DrawLevelInfo).
                        float x = center ? (int)(CurX - breakW / 2) + OrgX : (int)(OrgX + CurX);
                        Backend?.DrawText(font, line, x, y, SpaceX, State);
                    }
                }
                CurX = center ? startX : 0f;
                CurY = breakH + CurY;
                YL += breakH;
                if (XL < breakW) XL = breakW;
                pos += breakAt;
                while (pos < text.Length && text[pos] == ' ') pos++;
                if (pos >= text.Length) return;
            }
        }

        void Glyph(ObjRef font, char c, out int w, out int h)
        {
            w = h = 0;
            if (Backend == null) return;
            if (Backend.GetGlyphSize(font, c, out w, out h)) return;
            if (c > 0x60 && c < 0x7b && Backend.GetGlyphSize(font, (char)(c - 0x20), out w, out h)) return;
            w = h = 0;
        }
    }
}
