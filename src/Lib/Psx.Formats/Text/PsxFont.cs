using System.Collections.Generic;

namespace Psx.Formats.Text
{
    /// <summary>
    /// P1.2: the level font, WAD chunk 'FINU' (loader HP1 EURO1.GAM!0x17754 'FINU' branch, glyph cache !0x55898 /
    /// !0x559E0 / !0x557D4, icons !0x55B84). Layout: byte 0 = glyph cell height, byte 1 = baseline (the draw !0x19780
    /// puts a glyph at y - byte 1), u16 +4 = glyph count, s32 +0xC = offset of the icon block from the bitmap area;
    /// glyph records at +0x10 (8 bytes: [0] advance width, [4..5] u16 bitmap offset, [6] height, [7] 'A' once loaded);
    /// bitmaps follow the records (1 bit per pixel, most significant bit = leftmost pixel, rows of ceil(w/8) bytes;
    /// the cache expands each nibble through the executable's table !0x78A94 to 4-bit texels with CLUT !0x78AB4, i.e.
    /// set bit = colour 15 = white). Icon block: +0x100 u32 count, +0x108 16-byte records (+8 width, +0xA height),
    /// then per icon a 16-colour CLUT (32 bytes) and 4-bit pixels (w*h/2 bytes); icon i stands for the character
    /// at !0x6EA50 + i ("]&lt;&gt;[$&amp;^_{}##|\@").
    /// </summary>
    public sealed class PsxFont
    {
        public readonly int Height, Baseline, Count;
        public readonly byte[] Width;
        /// <summary>Per glyph code: RGBA32 pixels (w*h), or null (space / no bitmap).</summary>
        public readonly Dictionary<int, (int w, int h, byte[] rgba)> Glyphs = new Dictionary<int, (int, int, byte[])>();

        public const string IconChars = "]<>[$&^_{}##|\\@";

        public PsxFont(byte[] d, int off, int size)
        {
            Height = d[off]; Baseline = d[off + 1]; Count = Bin.U16(d, off + 4);
            Width = new byte[Count];
            int rec = off + 0x10, bmp = rec + Count * 8;
            for (int c = 0; c < Count; c++)
            {
                int r = rec + c * 8;
                int w = d[r];
                Width[c] = (byte)w;
                if (w == 0 || c == 0x20) continue;
                int src = bmp + Bin.U16(d, r + 4), stride = (w + 7) / 8;
                var px = new byte[w * Height * 4];
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int p = src + y * stride + x / 8;
                        if (p >= off + size) continue;
                        if ((d[p] >> (7 - (x & 7)) & 1) == 0) continue;
                        int o = (y * w + x) * 4;
                        px[o] = px[o + 1] = px[o + 2] = px[o + 3] = 255;
                    }
                Glyphs[c] = (w, Height, px);
            }
            // icons (button symbols etc.) replace the glyphs of IconChars
            int ib = bmp + Bin.S32(d, off + 0xC);
            if (ib <= 0 || ib + 0x108 > off + size) return;
            int n = Bin.S32(d, ib + 0x100);
            if (n <= 0 || n > IconChars.Length) return;
            int recs = ib + 0x108, data = recs + n * 16;
            for (int i = 0; i < n; i++)
            {
                int w = Bin.S16(d, recs + i * 16 + 8), h = Bin.S16(d, recs + i * 16 + 10);
                if (w <= 0 || h <= 0 || data + 0x20 + w * h / 2 > off + size) break;
                var px = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int b = d[data + 0x20 + (y * w + x) / 2];
                        int ci = (x & 1) == 0 ? b & 15 : b >> 4;
                        ushort col = Bin.U16(d, data + ci * 2);
                        if (col == 0) continue;
                        int o = (y * w + x) * 4;
                        px[o] = (byte)((col & 31) * 255 / 31); px[o + 1] = (byte)((col >> 5 & 31) * 255 / 31);
                        px[o + 2] = (byte)((col >> 10 & 31) * 255 / 31); px[o + 3] = 255;
                    }
                int code = IconChars[i];
                Glyphs[code] = (w, h, px);
                if (code < Count) Width[code] = (byte)w;
                data += 0x20 + w * h / 2;
            }
        }
    }
}
