using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content13 test tool (not game code): a top-down picture of a level's floors for planning input routes — each cell
/// is the floor a pawn's collision box lands on when traced down from <c>top</c> (colour by height, black where nothing
/// is hit), with chosen actors marked; written as a PNG (own minimal encoder, no dependency).
/// </summary>
internal static class Hp3MapImage
{
    internal static void Write(string path, Pawn p, float x0, float y0, float x1, float y1, float step, float top, float zLo, float zHi,
        IEnumerable<(Vector at, (byte r, byte g, byte b) colour)> marks = null, int scale = 1)
    {
        var w = p.XLevel;
        int W = (int)((x1 - x0) / step) + 1, H = (int)((y1 - y0) / step) + 1;
        var px = new byte[W * H * 3];
        var ext = new Vector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        for (int j = 0; j < H; j++)
            for (int i = 0; i < W; i++)
            {
                float x = x0 + i * step, y = y0 + j * step;
                w.SingleLineCheck(out var hit, p, new Vector(x, y, zLo - 200f), new Vector(x, y, top), HP.Sim.Collision.TraceFlags.AllBlocking, ext);
                int o = (j * W + i) * 3;
                if (hit.Time >= 1f || hit.Time <= 0f) continue;
                float t = Math.Clamp((hit.Location.Z - zLo) / (zHi - zLo), 0f, 1f);
                var (r, g, b) = Ramp(t);
                if (hit.Actor is Mover) { r = (byte)(r / 2 + 127); g /= 2; b = (byte)(b / 2 + 127); }
                px[o] = r; px[o + 1] = g; px[o + 2] = b;
            }
        if (marks != null)
            foreach (var (at, c) in marks)
            {
                int ci = (int)((at.X - x0) / step), cj = (int)((at.Y - y0) / step);
                for (int dj = -2; dj <= 2; dj++)
                    for (int di = -2; di <= 2; di++)
                    {
                        int i = ci + di, j = cj + dj;
                        if (i < 0 || j < 0 || i >= W || j >= H) continue;
                        int o = (j * W + i) * 3;
                        px[o] = c.r; px[o + 1] = c.g; px[o + 2] = c.b;
                    }
            }
        // grid lines every 256 UU (brighter every 1024) where nothing was drawn
        for (int j = 0; j < H; j++)
            for (int i = 0; i < W; i++)
            {
                float x = x0 + i * step, y = y0 + j * step;
                bool gx = Math.Floor(x / 256f) != Math.Floor((x - step) / 256f), gy = Math.Floor(y / 256f) != Math.Floor((y - step) / 256f);
                if (!gx && !gy) continue;
                bool big = (gx && Math.Floor(x / 1024f) != Math.Floor((x - step) / 1024f)) || (gy && Math.Floor(y / 1024f) != Math.Floor((y - step) / 1024f));
                int o = (j * W + i) * 3;
                byte v = (byte)(big ? 160 : 90);
                if (px[o] == 0 && px[o + 1] == 0 && px[o + 2] == 0) { px[o] = v; px[o + 1] = v; px[o + 2] = v; }
                else { px[o] = (byte)(px[o] * 3 / 4); px[o + 1] = (byte)(px[o + 1] * 3 / 4); px[o + 2] = (byte)(px[o + 2] * 3 / 4); }
            }
        if (scale > 1)
        {
            var big2 = new byte[W * scale * H * scale * 3];
            for (int j = 0; j < H * scale; j++)
                for (int i = 0; i < W * scale; i++)
                {
                    int s0 = ((j / scale) * W + i / scale) * 3, d = (j * W * scale + i) * 3;
                    big2[d] = px[s0]; big2[d + 1] = px[s0 + 1]; big2[d + 2] = px[s0 + 2];
                }
            px = big2; W *= scale; H *= scale;
        }
        File.WriteAllBytes(path, Png(W, H, px));
    }

    static (byte, byte, byte) Ramp(float t)
    {
        // blue → cyan → green → yellow → red
        float r = Math.Clamp(t < 0.5f ? 0f : (t - 0.5f) * 4f, 0f, 1f);
        float g = Math.Clamp(t < 0.25f ? t * 4f : t > 0.75f ? (1f - t) * 4f : 1f, 0f, 1f);
        float b = Math.Clamp(t < 0.25f ? 1f : (0.5f - t) * 4f, 0f, 1f);
        return ((byte)(40 + 215 * r), (byte)(40 + 215 * g), (byte)(40 + 215 * b));
    }

    static byte[] Png(int w, int h, byte[] rgb)
    {
        var raw = new MemoryStream();
        for (int y = 0; y < h; y++) { raw.WriteByte(0); raw.Write(rgb, y * w * 3, w * 3); }
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) { raw.Position = 0; raw.CopyTo(zs); }
        var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        Be(ihdr, 0, (uint)w); Be(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(ms, "IHDR", ihdr);
        Chunk(ms, "IDAT", z.ToArray());
        Chunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    static void Be(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; Be(len, 0, (uint)data.Length); s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        Array.Copy(data, 0, td, 4, data.Length);
        s.Write(td);
        var crc = new byte[4]; Be(crc, 0, Crc(td)); s.Write(crc);
    }

    static uint[] _crc;
    static uint Crc(byte[] d)
    {
        if (_crc == null)
        {
            _crc = new uint[256];
            for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; _crc[n] = c; }
        }
        uint x = 0xFFFFFFFFu;
        foreach (var b in d) x = _crc[(x ^ b) & 0xFF] ^ (x >> 8);
        return x ^ 0xFFFFFFFFu;
    }
}
