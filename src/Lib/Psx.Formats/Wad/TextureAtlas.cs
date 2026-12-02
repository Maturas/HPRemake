using System;
using System.Collections.Generic;

namespace Psx.Formats.Wad
{
    /// <summary>
    /// Every texture record of a WAD packed into one RGBA32 atlas (shelf packing, width 2048, 1 px gap), the same
    /// packing as tools/ps1/wad_export.py `build_atlas`. Rows are stored top row first.
    /// Used by the modern render mode; the faithful mode samples <see cref="Xspt.Vram"/> directly (CLUT lookups in the shader).
    /// </summary>
    public sealed class TextureAtlas
    {
        public const int AtlasWidth = 2048;
        public readonly int Width = AtlasWidth, Height;
        public readonly byte[] Rgba;
        public readonly (int x, int y, int w, int h)[] Rects;

        public TextureAtlas(Xspt t)
        {
            int n = t.TextureCount;
            var tiles = new byte[n][];
            var size = new (int w, int h)[n];
            for (int i = 0; i < n; i++)
            {
                try { tiles[i] = t.DecodeRgba(i, out size[i].w, out size[i].h); }
                catch (IndexOutOfRangeException) { tiles[i] = new byte[4]; size[i] = (1, 1); }
            }
            var order = new List<int>();
            for (int i = 0; i < n; i++) order.Add(i);
            // Python sorted() is stable: equal heights keep index order
            order.Sort((a, b) => size[b].h != size[a].h ? size[b].h.CompareTo(size[a].h) : a.CompareTo(b));
            Rects = new (int, int, int, int)[n];
            int x = 0, y = 0, rowh = 0;
            foreach (int i in order)
            {
                var (w, h) = size[i];
                if (x + w + 1 > AtlasWidth) { x = 0; y += rowh + 1; rowh = 0; }
                Rects[i] = (x, y, w, h);
                x += w + 1;
                rowh = Math.Max(rowh, h);
            }
            Height = y + rowh + 1;
            Rgba = new byte[Width * Height * 4];
            for (int i = 0; i < n; i++)
            {
                var (rx, ry, w, h) = Rects[i];
                for (int row = 0; row < h; row++)
                    Buffer.BlockCopy(tiles[i], row * w * 4, Rgba, ((ry + row) * Width + rx) * 4, w * 4);
            }
        }

        /// <summary>Normalised atlas UV (origin top-left, v down) of texel (u, v) of texture record <paramref name="tex"/>.</summary>
        public (float u, float v) Uv(in TextureRecord r, int tex, int u, int v)
        {
            var (x, y, _, _) = Rects[tex];
            return ((x + (u - r.MinU) + 0.5f) / Width, (y + (v - r.MinV) + 0.5f) / Height);
        }
    }
}
