using System;
using System.IO;
using System.IO.Compression;

namespace Unreal.Formats.Textures
{
    /// <summary>
    /// Dependency-free PNG encoder (RGBA8 truecolour+alpha, and 8-bit indexed with PLTE/tRNS).
    /// zlib stream = 2-byte header (0x78 0x9C) + raw DEFLATE (System.IO.Compression.DeflateStream) + Adler-32;
    /// chunks carry CRC-32. Row filters are chosen per row by the minimum-sum-of-absolute-differences heuristic
    /// (PNG spec §12.8). Output is deterministic for a given runtime.
    /// </summary>
    public static class PngWriter
    {
        static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

        public static void WriteRgba(string path, int width, int height, byte[] rgba) =>
            File.WriteAllBytes(path, EncodeRgba(width, height, rgba));

        /// <summary>RGBA8 (colour type 6). <paramref name="rgba"/> is width*height*4 bytes, rows top to bottom.</summary>
        public static byte[] EncodeRgba(int width, int height, byte[] rgba)
        {
            if (rgba == null || rgba.Length < (long)width * height * 4) throw new ArgumentException("rgba too short");
            return Encode(width, height, 6, rgba, 4, null, null);
        }

        /// <summary>
        /// 8-bit indexed (colour type 3). <paramref name="paletteRgba"/> holds up to 256 R,G,B,A entries; a tRNS chunk
        /// is written (trimmed after the last non-opaque entry) when <paramref name="writeAlpha"/> and any alpha &lt; 255.
        /// </summary>
        public static byte[] EncodeIndexed(int width, int height, byte[] indices, byte[] paletteRgba, bool writeAlpha)
        {
            if (indices == null || indices.Length < (long)width * height) throw new ArgumentException("indices too short");
            int n = Math.Min(256, paletteRgba.Length / 4);
            if (n == 0) throw new ArgumentException("empty palette");
            var plte = new byte[n * 3];
            int lastAlpha = -1;
            for (int i = 0; i < n; i++)
            {
                plte[i * 3] = paletteRgba[i * 4];
                plte[i * 3 + 1] = paletteRgba[i * 4 + 1];
                plte[i * 3 + 2] = paletteRgba[i * 4 + 2];
                if (paletteRgba[i * 4 + 3] != 255) lastAlpha = i;
            }
            byte[] trns = null;
            if (writeAlpha && lastAlpha >= 0)
            {
                trns = new byte[lastAlpha + 1];
                for (int i = 0; i <= lastAlpha; i++) trns[i] = paletteRgba[i * 4 + 3];
            }
            return Encode(width, height, 3, indices, 1, plte, trns);
        }

        public static void WriteIndexed(string path, int width, int height, byte[] indices, byte[] paletteRgba, bool writeAlpha) =>
            File.WriteAllBytes(path, EncodeIndexed(width, height, indices, paletteRgba, writeAlpha));

        static byte[] Encode(int width, int height, byte colorType, byte[] pixels, int bpp, byte[] plte, byte[] trns)
        {
            if (width <= 0 || height <= 0) throw new ArgumentException($"bad PNG size {width}x{height}");
            var ms = new MemoryStream();
            ms.Write(Signature, 0, Signature.Length);
            var ihdr = new byte[13];
            BE(ihdr, 0, (uint)width);
            BE(ihdr, 4, (uint)height);
            ihdr[8] = 8; // bit depth
            ihdr[9] = colorType;
            ihdr[10] = 0; // deflate
            ihdr[11] = 0; // adaptive filtering
            ihdr[12] = 0; // no interlace
            Chunk(ms, "IHDR", ihdr);
            if (plte != null) Chunk(ms, "PLTE", plte);
            if (trns != null) Chunk(ms, "tRNS", trns);
            Chunk(ms, "IDAT", Zlib(Filter(width, height, pixels, bpp)));
            Chunk(ms, "IEND", Array.Empty<byte>());
            return ms.ToArray();
        }

        /// <summary>Filtered scanlines (filter byte + row). Indexed images use filter 0 (PNG spec recommendation).</summary>
        static byte[] Filter(int width, int height, byte[] px, int bpp)
        {
            int stride = width * bpp;
            var outBuf = new byte[(stride + 1) * height];
            var cand = new byte[stride];
            var best = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                int row = y * stride, prev = row - stride;
                int o = y * (stride + 1);
                if (bpp == 1)
                {
                    outBuf[o] = 0;
                    Buffer.BlockCopy(px, row, outBuf, o + 1, stride);
                    continue;
                }
                long bestSum = long.MaxValue;
                byte bestType = 0;
                for (byte ft = 0; ft <= 4; ft++)
                {
                    long sum = 0;
                    for (int x = 0; x < stride; x++)
                    {
                        int a = x >= bpp ? px[row + x - bpp] : 0;
                        int b = y > 0 ? px[prev + x] : 0;
                        int c = x >= bpp && y > 0 ? px[prev + x - bpp] : 0;
                        int v = px[row + x];
                        int f;
                        switch (ft)
                        {
                            case 0: f = v; break;
                            case 1: f = v - a; break;
                            case 2: f = v - b; break;
                            case 3: f = v - ((a + b) >> 1); break;
                            default: f = v - Paeth(a, b, c); break;
                        }
                        byte fb = (byte)f;
                        cand[x] = fb;
                        sum += fb < 128 ? fb : 256 - fb;
                    }
                    if (sum < bestSum)
                    {
                        bestSum = sum;
                        bestType = ft;
                        Buffer.BlockCopy(cand, 0, best, 0, stride);
                    }
                }
                outBuf[o] = bestType;
                Buffer.BlockCopy(best, 0, outBuf, o + 1, stride);
            }
            return outBuf;
        }

        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            if (pa <= pb && pa <= pc) return a;
            return pb <= pc ? b : c;
        }

        /// <summary>zlib wrapper (RFC 1950) around a raw DEFLATE stream.</summary>
        public static byte[] Zlib(byte[] data)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0x78);
            ms.WriteByte(0x9C);
            using (var d = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                d.Write(data, 0, data.Length);
            uint adler = Adler32(data);
            var tail = new byte[4];
            BE(tail, 0, adler);
            ms.Write(tail, 0, 4);
            return ms.ToArray();
        }

        public static uint Adler32(byte[] data)
        {
            const uint Mod = 65521;
            uint a = 1, b = 0;
            int i = 0;
            while (i < data.Length)
            {
                int n = Math.Min(5552, data.Length - i); // largest block without uint overflow
                for (int k = 0; k < n; k++)
                {
                    a += data[i++];
                    b += a;
                }
                a %= Mod;
                b %= Mod;
            }
            return (b << 16) | a;
        }

        static readonly uint[] CrcTable = MakeCrcTable();

        static uint[] MakeCrcTable()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        public static uint Crc32(byte[] data, int offset, int count, uint crc = 0)
        {
            uint c = crc ^ 0xFFFFFFFFu;
            for (int i = offset; i < offset + count; i++) c = CrcTable[(c ^ data[i]) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }

        static void Chunk(Stream s, string type, byte[] data)
        {
            var hdr = new byte[8];
            BE(hdr, 0, (uint)data.Length);
            for (int i = 0; i < 4; i++) hdr[4 + i] = (byte)type[i];
            s.Write(hdr, 0, 8);
            s.Write(data, 0, data.Length);
            uint crc = Crc32(hdr, 4, 4);
            crc = Crc32(data, 0, data.Length, crc);
            var c = new byte[4];
            BE(c, 0, crc);
            s.Write(c, 0, 4);
        }

        static void BE(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24);
            b[o + 1] = (byte)(v >> 16);
            b[o + 2] = (byte)(v >> 8);
            b[o + 3] = (byte)v;
        }
    }
}
