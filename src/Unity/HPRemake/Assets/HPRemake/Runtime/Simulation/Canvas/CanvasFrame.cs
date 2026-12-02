using System;
using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>A bitmap UFont as the canvas needs it: glyph rectangles per page and the page textures.</summary>
    public sealed class CanvasFont
    {
        public string Path;
        public int CharactersPerPage = 256;
        public Page[] Pages = Array.Empty<Page>();
        /// <summary>RenderNative fonts (Asian/Thai/system, drawn by the render device): not supported; drawn as nothing.</summary>
        public bool RenderNative;

        public sealed class Page
        {
            public string Texture;
            public Glyph[] Chars = Array.Empty<Glyph>();
        }

        public struct Glyph { public int StartU, StartV, USize, VSize; }

        /// <summary>
        /// Glyph lookup of UCanvas::WrappedPrint / DrawString (Engine.dll!0x87c10 / !0x88430): page = c / CharactersPerPage,
        /// index = c % CharactersPerPage; a missing or zero-width glyph of a lower-case letter falls back to the
        /// upper-case one; otherwise the character has no glyph (no advance, nothing drawn).
        /// </summary>
        public bool TryGlyph(int c, out int page, out Glyph g)
        {
            if (Lookup(c, out page, out g) && g.USize != 0) return true;
            if (c > 0x60 && c < 0x7B && Lookup(c - 0x20, out page, out g)) return true;
            return false;
        }

        /// <summary>The glyph cell of exactly <paramref name="c"/> (no case fallback).</summary>
        public bool TryGlyphExact(int c, out Glyph g) => Lookup(c, out _, out g);

        bool Lookup(int c, out int page, out Glyph g)
        {
            g = default;
            page = CharactersPerPage > 0 ? c / CharactersPerPage : 0;
            if (CharactersPerPage <= 0 || page >= Pages.Length || Pages[page] == null) return false;
            int i = c - page * CharactersPerPage;
            if (i >= Pages[page].Chars.Length) return false;
            g = Pages[page].Chars[i];
            return true;
        }
    }

    /// <summary>Content the canvas needs (fonts, texture sizes). Implemented in Unity over the content source.</summary>
    public interface ICanvasContent
    {
        /// <summary>Font by object path ("HPBase.MedInkFont"); null when missing.</summary>
        CanvasFont Font(string path);
        /// <summary>Texture size and its own PF_Masked flag (UTexture.PolyFlags &amp; 2).</summary>
        bool TextureInfo(string path, out int uSize, out int vSize, out bool masked);
    }

    /// <summary>One textured rectangle in canvas pixels (top-left origin), UVs in texels of the base texture.</summary>
    public struct CanvasItem
    {
        public string Texture;
        public float X, Y, W, H, U, V, UL, VL;
        public byte R, G, B, A;
        /// <summary>UE1 PolyFlags of the draw (PF_Masked 2, PF_Translucent 4, PF_Modulated 0x40, PF_NoSmooth 0x800, PF_Invisible 1).</summary>
        public uint PolyFlags;
    }

    /// <summary>What one PostRender drew, in draw order, on a SizeX × SizeY canvas.</summary>
    public sealed class CanvasFrame
    {
        public int SizeX, SizeY;
        public readonly List<CanvasItem> Items = new List<CanvasItem>();
        public void Clear() => Items.Clear();
    }

    /// <summary>
    /// The render-device half of the UE1 canvas, engine-free: turns the canvas port's primitives (HP.Game.HP1
    /// Engine.Canvas → ICanvasBackend.DrawTile / DrawText) into <see cref="CanvasItem"/>s. Text: UCanvas DrawString
    /// (Engine.dll!0x88430) glyph by glyph — a missing glyph of a–z falls back to upper case, a character without a
    /// glyph draws nothing and does not advance, the advance is USize + SpaceX (**uncertain** operand, stock UE1).
    /// PolyFlags: text = PF_Masked | PF_NoSmooth | style (WrappedPrint !0x87c10: Style 0 → PF_Invisible,
    /// 3 → PF_Translucent, 4 → PF_Modulated, | 0x1000802); tiles = style (Masked → PF_Masked, Translucent →
    /// PF_Translucent, Modulated → PF_Modulated; **uncertain**, stock UE1) | bNoSmooth → PF_NoSmooth | the texture's own
    /// PF_Masked (UCanvas::DrawTile !0x875f0 ORs Texture.PolyFlags &amp; 2).
    /// </summary>
    public static class CanvasRecorder
    {
        public const uint PF_Invisible = 1, PF_Masked = 2, PF_Translucent = 4, PF_Modulated = 0x40, PF_NoSmooth = 0x800, PF_RenderHint = 0x1000000;
        public const byte STY_None = 0, STY_Normal = 1, STY_Masked = 2, STY_Translucent = 3, STY_Modulated = 4;

        public static uint TextFlags(byte style) =>
            (style == STY_None ? PF_Invisible : style == STY_Translucent ? PF_Translucent : style == STY_Modulated ? PF_Modulated : 0u)
            | PF_RenderHint | PF_NoSmooth | PF_Masked;

        public static uint TileFlags(byte style, bool noSmooth, bool textureMasked)
        {
            uint f = style == STY_Masked ? PF_Masked : style == STY_Translucent ? PF_Translucent : style == STY_Modulated ? PF_Modulated : 0u;
            if (style == STY_None) f |= PF_Invisible;
            if (noSmooth) f |= PF_NoSmooth;
            if (textureMasked) f |= PF_Masked;
            return f;
        }

        public static void Tile(CanvasFrame frame, string tex, float x, float y, float xl, float yl, float u, float v, float ul, float vl,
                                byte r, byte g, byte b, uint flags)
        {
            if ((flags & PF_Invisible) != 0 || tex == null) return;
            frame.Items.Add(new CanvasItem { Texture = tex, X = x, Y = y, W = xl, H = yl, U = u, V = v, UL = ul, VL = vl, R = r, G = g, B = b, A = 255, PolyFlags = flags });
        }

        /// <summary>Draws one laid-out line glyph by glyph; returns the advance.</summary>
        public static int Text(CanvasFrame frame, CanvasFont font, string text, float x, float y, float spaceX, byte r, byte g, byte b, uint flags)
        {
            if (font == null || string.IsNullOrEmpty(text)) return 0;
            int adv = 0;
            foreach (char c in text)
            {
                if (!font.TryGlyph(c, out int page, out var gl)) continue;
                Tile(frame, font.Pages[page].Texture, x + adv, y, gl.USize, gl.VSize, gl.StartU, gl.StartV, gl.USize, gl.VSize, r, g, b, flags);
                adv += (int)(gl.USize + spaceX);
            }
            return adv;
        }

        /// <summary>Glyph cell size as the canvas port asks for it (GetGlyphSize): exact lookup, no case fallback (the
        /// port retries upper case itself).</summary>
        public static bool GlyphSize(CanvasFont font, char c, out int w, out int h)
        {
            w = h = 0;
            if (font == null) return false;
            if (!font.TryGlyphExact(c, out var g) || g.USize == 0) return false;
            w = g.USize; h = g.VSize;
            return true;
        }
    }
}
