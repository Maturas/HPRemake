using System;
using Unreal.Formats.Core;

namespace Unreal.Formats.Textures
{
    /// <summary>
    /// Pixel decoders for texture mip data. All outputs are RGBA32 (R,G,B,A per pixel, rows top to bottom),
    /// width * height * 4 bytes.
    /// </summary>
    public static class TextureDecoder
    {
        /// <summary>
        /// P8 → RGBA through a palette (R,G,B,A entries).
        /// Alpha rule (UE1 masked rendering, docs/analysis/HP1.md §3 / assets_summary.txt): alpha = 255 for every
        /// index, except index 0 = alpha 0 when <paramref name="masked"/> (bMasked). Palette alpha bytes are ignored
        /// unless <paramref name="usePaletteAlpha"/> (UE2 bAlphaTexture, tools/hp3/textures.py); HP1 palette alpha
        /// is editor junk (3092/3452 palettes all 255, the rest 0 or small values) — **uncertain** whether any HP1
        /// render path reads it, none observed.
        /// </summary>
        public static byte[] DecodeP8(byte[] src, int offset, int width, int height, byte[] paletteRgba,
            bool masked, bool usePaletteAlpha = false)
        {
            int n = checked(width * height);
            if (offset < 0 || offset + n > src.Length) throw new UFormatException($"P8 data too short for {width}x{height}");
            var table = new byte[256 * 4];
            Buffer.BlockCopy(paletteRgba, 0, table, 0, Math.Min(paletteRgba.Length, table.Length));
            if (!usePaletteAlpha)
                for (int i = 3; i < table.Length; i += 4) table[i] = 255;
            if (masked) table[3] = 0;
            var dst = new byte[n * 4];
            for (int i = 0, o = 0; i < n; i++, o += 4)
            {
                int p = src[offset + i] * 4;
                dst[o] = table[p];
                dst[o + 1] = table[p + 1];
                dst[o + 2] = table[p + 2];
                dst[o + 3] = table[p + 3];
            }
            return dst;
        }

        /// <summary>Decodes any supported format (palette needed only for P8).</summary>
        public static byte[] Decode(TextureFormat format, byte[] src, int offset, int length, int width, int height,
            byte[] paletteRgba = null, bool masked = false, bool usePaletteAlpha = false)
        {
            switch (format)
            {
                case TextureFormat.P8:
                    if (paletteRgba == null) throw new UFormatException("P8 texture without palette");
                    return DecodeP8(src, offset, width, height, paletteRgba, masked, usePaletteAlpha);
                case TextureFormat.DXT1: return DecodeDxt(src, offset, length, width, height, 1);
                case TextureFormat.DXT3: return DecodeDxt(src, offset, length, width, height, 3);
                case TextureFormat.DXT5: return DecodeDxt(src, offset, length, width, height, 5);
                case TextureFormat.RGBA8: return DecodeBgra(src, offset, width, height, 4);
                case TextureFormat.RGB8: return DecodeBgra(src, offset, width, height, 3);
                case TextureFormat.L8: return DecodeL8(src, offset, width, height);
                case TextureFormat.G16: return DecodeG16(src, offset, width, height);
                default: throw new UFormatException($"unsupported texture format {format}");
            }
        }

        /// <summary>
        /// 32-bit (B,G,R,A) or 24-bit (B,G,R) pixels → RGBA. Byte order per tools/hp1/tex2png.py ("BGRA in memory")
        /// and tools/hp3/textures.py (RGBA8 = [2,1,0,3]); not present in HP1 data.
        /// </summary>
        public static byte[] DecodeBgra(byte[] src, int offset, int width, int height, int bytesPerPixel)
        {
            int n = checked(width * height);
            if (offset + n * bytesPerPixel > src.Length) throw new UFormatException("RGB data too short");
            var dst = new byte[n * 4];
            for (int i = 0, s = offset, o = 0; i < n; i++, s += bytesPerPixel, o += 4)
            {
                dst[o] = src[s + 2];
                dst[o + 1] = src[s + 1];
                dst[o + 2] = src[s];
                dst[o + 3] = bytesPerPixel == 4 ? src[s + 3] : (byte)255;
            }
            return dst;
        }

        public static byte[] DecodeL8(byte[] src, int offset, int width, int height)
        {
            int n = checked(width * height);
            if (offset + n > src.Length) throw new UFormatException("L8 data too short");
            var dst = new byte[n * 4];
            for (int i = 0, o = 0; i < n; i++, o += 4)
            {
                byte l = src[offset + i];
                dst[o] = dst[o + 1] = dst[o + 2] = l;
                dst[o + 3] = 255;
            }
            return dst;
        }

        /// <summary>16-bit little-endian grey (UE2 heightmaps) → RGBA, high byte (tools/hp3/textures.py).</summary>
        public static byte[] DecodeG16(byte[] src, int offset, int width, int height)
        {
            int n = checked(width * height);
            if (offset + n * 2 > src.Length) throw new UFormatException("G16 data too short");
            var dst = new byte[n * 4];
            for (int i = 0, o = 0; i < n; i++, o += 4)
            {
                byte l = src[offset + i * 2 + 1];
                dst[o] = dst[o + 1] = dst[o + 2] = l;
                dst[o + 3] = 255;
            }
            return dst;
        }

        /// <summary>
        /// S3TC/DXT1, DXT3, DXT5 → RGBA. 565 endpoints are expanded by bit replication ((c&lt;&lt;3)|(c&gt;&gt;2)),
        /// which equals round(c*255/31) — the D3D UNORM conversion — and matches tools/hp3/textures.py. Interpolated
        /// colours use integer (2a+b)/3, (a+b)/2 on the expanded values. Note: tools/hp1/assetlib.py decode_dxt1
        /// expands with floor(c*255/31) instead, so its .dxt1.png differ from ours by at most 1-2 per channel
        /// (reported in TextureTests).
        /// </summary>
        public static byte[] DecodeDxt(byte[] src, int offset, int length, int width, int height, int dxtVersion)
        {
            int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
            int blockSize = dxtVersion == 1 ? 8 : 16;
            if ((long)bw * bh * blockSize > length || offset + (long)bw * bh * blockSize > src.Length)
                throw new UFormatException($"DXT{dxtVersion} data too short for {width}x{height}");
            var dst = new byte[width * height * 4];
            var pal = new byte[16];
            var alpha = new byte[16];
            int p = offset;
            for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                bool hasAlpha = dxtVersion != 1;
                if (dxtVersion == 3)
                {
                    for (int i = 0; i < 16; i++)
                    {
                        int a4 = (src[p + i / 2] >> (4 * (i & 1))) & 15;
                        alpha[i] = (byte)(a4 * 17);
                    }
                    p += 8;
                }
                else if (dxtVersion == 5)
                {
                    int a0 = src[p], a1 = src[p + 1];
                    ulong bits = 0;
                    for (int i = 0; i < 6; i++) bits |= (ulong)src[p + 2 + i] << (8 * i);
                    var ap = new int[8];
                    ap[0] = a0;
                    ap[1] = a1;
                    if (a0 > a1)
                        for (int i = 1; i < 7; i++) ap[i + 1] = ((7 - i) * a0 + i * a1) / 7;
                    else
                    {
                        for (int i = 1; i < 5; i++) ap[i + 1] = ((5 - i) * a0 + i * a1) / 5;
                        ap[6] = 0;
                        ap[7] = 255;
                    }
                    for (int i = 0; i < 16; i++) alpha[i] = (byte)ap[(int)((bits >> (3 * i)) & 7)];
                    p += 8;
                }

                int c0 = src[p] | (src[p + 1] << 8);
                int c1 = src[p + 2] | (src[p + 3] << 8);
                uint idx = (uint)(src[p + 4] | (src[p + 5] << 8) | (src[p + 6] << 16) | (src[p + 7] << 24));
                p += 8;
                Expand565(c0, pal, 0);
                Expand565(c1, pal, 4);
                pal[3] = pal[7] = 255;
                if (c0 > c1 || dxtVersion != 1)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        pal[8 + k] = (byte)((2 * pal[k] + pal[4 + k]) / 3);
                        pal[12 + k] = (byte)((pal[k] + 2 * pal[4 + k]) / 3);
                    }
                    pal[11] = pal[15] = 255;
                }
                else
                {
                    for (int k = 0; k < 3; k++)
                    {
                        pal[8 + k] = (byte)((pal[k] + pal[4 + k]) / 2);
                        pal[12 + k] = 0;
                    }
                    pal[11] = 255;
                    pal[15] = 0; // DXT1 3-colour mode: index 3 = transparent black
                }

                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py;
                    if (y >= height) break;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px;
                        if (x >= width) continue;
                        int i = py * 4 + px;
                        int sel = (int)((idx >> (2 * i)) & 3) * 4;
                        int o = (y * width + x) * 4;
                        dst[o] = pal[sel];
                        dst[o + 1] = pal[sel + 1];
                        dst[o + 2] = pal[sel + 2];
                        dst[o + 3] = hasAlpha ? alpha[i] : pal[sel + 3];
                    }
                }
            }
            return dst;
        }

        static void Expand565(int c, byte[] dst, int o)
        {
            int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
            dst[o] = (byte)((r << 3) | (r >> 2));
            dst[o + 1] = (byte)((g << 2) | (g >> 4));
            dst[o + 2] = (byte)((b << 3) | (b >> 2));
        }
    }
}
