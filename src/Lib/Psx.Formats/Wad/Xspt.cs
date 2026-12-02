using System;
using System.Text;

namespace Psx.Formats.Wad
{
    /// <summary>One 12-byte texture record: four UVs, CLUT and tpage exactly as the GPU primitive takes them.</summary>
    public struct TextureRecord
    {
        public byte U0, V0, U1, V1, U2, V2, U3, V3;
        public ushort Clut, Tpage;
        public int TpageX => (Tpage & 15) * 64;          // VRAM x of the texture page, in 16-bit words
        public int TpageY => ((Tpage >> 4) & 1) * 256;
        /// <summary>Semi-transparency mode (tpage bits 5-6): 0 = 0.5B+0.5F, 1 = B+F, 2 = B-F, 3 = B+0.25F.</summary>
        public int Abr => (Tpage >> 5) & 3;
        /// <summary>0 = 4-bit CLUT, 1 = 8-bit CLUT, 2/3 = 15-bit direct.</summary>
        public int DepthMode => (Tpage >> 7) & 3;
        public int Bpp => DepthMode == 0 ? 4 : DepthMode == 1 ? 8 : 15;
        public int ClutX => (Clut & 63) * 16;
        public int ClutY => (Clut >> 6) & 511;
        public int MinU => Math.Min(Math.Min(U0, U1), Math.Min(U2, U3));
        public int MaxU => Math.Max(Math.Max(U0, U1), Math.Max(U2, U3));
        public int MinV => Math.Min(Math.Min(V0, V1), Math.Min(V2, V3));
        public int MaxV => Math.Max(Math.Max(V0, V1), Math.Max(V2, V3));
        public int Width => MaxU - MinU + 1;
        public int Height => MaxV - MinV + 1;
    }

    /// <summary>
    /// 'XSPT' texture chunk. Port of tools/ps1/wad.py `Xspt` (decoder mirrors EURO1.GAM!0x1764C).
    /// Layout: u32 flags; [name (32 or 64 bytes), u32 level id, 0x800 table] when flags &amp; 0x14; u32 ntex, npages;
    /// ntex x 12-byte records; u32 nwords, animCount; nwords x u32 (texture animation); [5 x 0xC00 palette block]
    /// when flags &amp; 8; then npages x 256x256 16-bit VRAM words, RLE-compressed when flags &amp; 2.
    /// Pages are uploaded to VRAM at (512,0), (512,256), (768,0), (768,256) (HP1 EURO1.GAM@0x7797C).
    /// </summary>
    public sealed class Xspt
    {
        public static readonly (int x, int y)[] PageRects = { (512, 0), (512, 256), (768, 0), (768, 256) };

        public readonly uint Flags;
        public readonly string Name = "";
        public readonly int? LevelId;
        public readonly int TextureCount, PageCount;
        public readonly TextureRecord[] Records;
        public readonly int AnimWords, AnimCount, AnimOffset;
        public readonly int PaletteOffset = -1;
        public readonly int End;
        /// <summary>Full 1024x512 PS1 VRAM image (16-bit words, row-major) after the page upload.</summary>
        public readonly ushort[] Vram = new ushort[1024 * 512];

        public Xspt(byte[] d, int off)
        {
            int p = off;
            Flags = BitConverter.ToUInt32(d, p); p += 4;
            if ((Flags & 0x14) != 0)
            {
                int nlen = (Flags & 4) != 0 ? 32 : 64;
                Name = Bin.Latin1(d, p, nlen);
                p += nlen;
                LevelId = BitConverter.ToInt32(d, p); p += 4;
                p += 0x800;
            }
            TextureCount = BitConverter.ToInt32(d, p); PageCount = BitConverter.ToInt32(d, p + 4); p += 8;
            Records = new TextureRecord[TextureCount];
            for (int i = 0; i < TextureCount; i++, p += 12)
                Records[i] = new TextureRecord
                {
                    U0 = d[p], V0 = d[p + 1], Clut = BitConverter.ToUInt16(d, p + 2), U1 = d[p + 4], V1 = d[p + 5],
                    Tpage = BitConverter.ToUInt16(d, p + 6), U2 = d[p + 8], V2 = d[p + 9], U3 = d[p + 10], V3 = d[p + 11],
                };
            AnimWords = BitConverter.ToInt32(d, p); AnimCount = BitConverter.ToInt32(d, p + 4); p += 8;
            AnimOffset = p; p += AnimWords * 4;
            if ((Flags & 8) != 0) { PaletteOffset = p; p += 5 * 0xC00; }
            var words = new ushort[PageCount * 0x10000];
            if ((Flags & 2) != 0) p = Rle16(d, p, words);
            else { Buffer.BlockCopy(d, p, words, 0, words.Length * 2); p += words.Length * 2; }
            End = p;
            for (int i = 0; i < PageCount && i < 4; i++)
            {
                var (x, y) = PageRects[i];
                for (int row = 0; row < 256; row++)
                    Array.Copy(words, i * 0x10000 + row * 256, Vram, (y + row) * 1024 + x, 256);
            }
        }

        /// <summary>EURO1.GAM!0x1764C: s16 n; n &lt; 0 -> repeat the next word -n times; n &gt;= 0 -> n literal words.</summary>
        public static int Rle16(byte[] d, int off, ushort[] o)
        {
            int k = 0, nwords = o.Length;
            while (k < nwords - 1)
            {
                short n = BitConverter.ToInt16(d, off); off += 2;
                if (n < 0)
                {
                    ushort v = BitConverter.ToUInt16(d, off); off += 2;
                    for (int i = 0; i < -n && k < nwords; i++) o[k++] = v;
                }
                else
                {
                    for (int i = 0; i < n && k < nwords; i++, off += 2) o[k++] = BitConverter.ToUInt16(d, off);
                }
            }
            return off;
        }

        public ushort VramAt(int x, int y) => Vram[(y & 511) * 1024 + (x & 1023)];

        /// <summary>Raw 15-bit texel (A1B5G5R5, before CLUT lookup is resolved) at texture-page coordinates (u, v).</summary>
        public ushort Texel(in TextureRecord r, int u, int v)
        {
            int ty = r.TpageY + v, tx = r.TpageX;
            switch (r.DepthMode)
            {
                case 0:
                {
                    int idx = (VramAt(tx + u / 4, ty) >> ((u % 4) * 4)) & 15;
                    return VramAt(r.ClutX + idx, r.ClutY);
                }
                case 1:
                {
                    int idx = (VramAt(tx + u / 2, ty) >> ((u % 2) * 8)) & 255;
                    return r.ClutX + 256 <= 1024 ? VramAt(r.ClutX + idx, r.ClutY) : (ushort)0;
                }
                default:
                    return VramAt(tx + u, ty);
            }
        }

        /// <summary>
        /// RGBA32 cut-out of record <paramref name="i"/> (bounding box of its four UVs), top row first.
        /// Same as wad.py `texture`: colour 0x0000 is transparent, every other texel opaque.
        /// </summary>
        public byte[] DecodeRgba(int i, out int w, out int h)
        {
            var r = Records[i];
            w = r.Width; h = r.Height;
            // A record whose texels would run past VRAM column 1023 is rejected (the tools' numpy indexing fails
            // there too and writes a 1x1 placeholder). Whether the game ever draws such a record is uncertain.
            int lastWord = r.TpageX + (r.DepthMode == 0 ? r.MaxU / 4 : r.DepthMode == 1 ? r.MaxU / 2 : r.MaxU);
            if (lastWord >= 1024) throw new IndexOutOfRangeException("texture record " + i + " runs past VRAM");
            var o = new byte[w * h * 4];
            int u0 = r.MinU, v0 = r.MinV;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    Color15.ToRgba(Texel(r, u0 + x, v0 + y), o, (y * w + x) * 4);
            return o;
        }
    }

    public static class Color15
    {
        /// <summary>A1B5G5R5 -> RGBA32 with the tools' rule (0 = transparent, x*255/31 expansion).</summary>
        public static void ToRgba(ushort c, byte[] o, int at)
        {
            o[at] = (byte)((c & 31) * 255 / 31);
            o[at + 1] = (byte)(((c >> 5) & 31) * 255 / 31);
            o[at + 2] = (byte)(((c >> 10) & 31) * 255 / 31);
            o[at + 3] = (byte)(c == 0 ? 0 : 255);
        }

        /// <summary>Semi-transparency flag (bit 15, STP).</summary>
        public static bool Stp(ushort c) => (c & 0x8000) != 0;
    }
}
