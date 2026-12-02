using System;
using System.Collections.Generic;

namespace Psx.Vm
{
    /// <summary>P1.3 round 6: what a screen transition draws (<see cref="StratVm.FadeShape"/>).</summary>
    public enum PsxWipeShape
    {
        /// <summary>The full-screen grey rectangle (!0x284F4), opaque black from 0x100.</summary>
        Fade,
        /// <summary>A closing / opening ellipse with a soft edge (HP1 !0x288B0, !0x28C9C, !0x29088; HP2 !0x29AC0, !0x29EAC, !0x2A298).</summary>
        Iris,
        /// <summary>A shrinking / growing arch (an 11-point outline, HP1 table !0x781FC; HP1 !0x29AE0, HP2 !0x2ACF0).</summary>
        Arch,
        /// <summary>A shrinking / growing lightning bolt (8 x 4 points, HP1 table !0x78228; HP1 !0x2945C, HP2 !0x2A66C).</summary>
        Bolt,
        /// <summary>Nothing is drawn (HP2 kind 0xF, !0x29A68: the timing only).</summary>
        None,
    }

    /// <summary>One vertex of a wipe quad: 2D-layer frame position (512 x 256, as the GPU primitive) and the grey it
    /// subtracts from the picture (0..255; semi-transparency mode 2, "B - F").</summary>
    public struct PsxWipeVertex
    {
        public short X, Y;
        public byte Grey;
        public PsxWipeVertex(int x, int y, int grey) { X = (short)x; Y = (short)y; Grey = (byte)grey; }
    }

    /// <summary>
    /// P1.3 round 6 (p1more): the transition wipes' GPU primitives, computed as the native callbacks build them. Each quad
    /// is four vertices in the PS1 order (triangles v0 v1 v2 and v1 v3 v2), all drawn with semi-transparency mode 2
    /// (tpage 0x40: screen minus the vertex grey, so 255 = black, 0 = unchanged).
    /// <list type="bullet">
    /// <item>Iris (HP1 !0x288B0): 32 segments of a ring of points P0 at radius (0x100 - v) / 2 (x 1.5 times wider), centre
    /// (0x100, 0x78); a flat quad (code 0x2A, grey 255) from P0 out to a fixed outer ring P1 (radius 384 x 256), and a
    /// Gouraud quad (0x3A) from P0 (255) in to P2 at radius (0xC0 - v) / 2 (0; the centre point once v &gt;= 0xC0).</item>
    /// <item>Arch (HP1 !0x29AE0): for each of the n (!0x7945C = 11) table points i, with a = i - 1 and b = i + 1 (clamped at
    /// the ends), a quad (255) from 2s·P to the unscaled P (clamped to x -0x100..0x280, y -0x100..0x1FF) and a Gouraud quad
    /// from s·P (0) to 2s·P (255); s = clamp(0x100 - v, 0, 0x100) / 1024; x + 0x100, y = -y·5/8 + 0x80.</item>
    /// <item>Bolt (HP1 !0x2945C): for each of the 8 table entries (p0, p1 inner, p2, p3 outer) a Gouraud quad from s·p0/p1
    /// (0) to s·p2/p3 (255), and a quad (255) from s·p2/p3 to the unscaled p2/p3 (clamped).</item>
    /// </list>
    /// // Not the original: the primitives go to a list for the renderer (Unity mesh) instead of the ordering table.
    /// </summary>
    public static class PsxWipe
    {
        const uint ArchTable = 0x800781FC, BoltTable = 0x80078228;
        const int ArchPoints = 0xB;   // !0x7945C (HP2 !0x7E03C), set by the transition start

        /// <summary>The quads of the running transition (empty for the plain fade and None).</summary>
        public static void Build(StratVm vm, List<PsxWipeVertex> quads)
        {
            quads.Clear();
            int v = vm.FadeValue;
            if (v == -1) return;
            switch (vm.FadeShape)
            {
                case PsxWipeShape.Iris: Iris(vm, v, quads); break;
                case PsxWipeShape.Arch: Arch(vm, v, quads); break;
                case PsxWipeShape.Bolt: Bolt(vm, v, quads); break;
            }
        }

        static void Iris(StratVm vm, int v, List<PsxWipeVertex> q)
        {
            var p = new (int x0, int y0, int x1, int y1, int x2, int y2)[0x21];
            for (int i = 0; i < 0x21; i++)
            {
                int s = vm.Sin((i & 0x1F) * 0x80), c = vm.Sin(0x400 + i * 0x80);
                short a = (short)((0x100 - v) * s >> 13);
                int x0 = a + (a >> 1) + 0x100, y0 = (short)((0x100 - v) * c >> 13) + 0x78;
                int x1 = (s >> 4) + (s >> 5) + 0x100, y1 = (c >> 4) + 0x78;
                int x2, y2;
                if (v < 0xC0) { short b = (short)((0xC0 - v) * s >> 13); x2 = b + (b >> 1) + 0x100; y2 = (short)((0xC0 - v) * c >> 13) + 0x78; }
                else { x2 = 0x100; y2 = 0x78; }
                p[i] = (x0, y0, x1, y1, x2, y2);
            }
            for (int i = 0; i < 0x20; i++)
            {
                var a = p[i]; var b = p[i + 1];
                q.Add(new PsxWipeVertex(a.x0, a.y0, 255)); q.Add(new PsxWipeVertex(b.x0, b.y0, 255));
                q.Add(new PsxWipeVertex(a.x1, a.y1, 255)); q.Add(new PsxWipeVertex(b.x1, b.y1, 255));
                q.Add(new PsxWipeVertex(a.x0, a.y0, 255)); q.Add(new PsxWipeVertex(b.x0, b.y0, 255));
                q.Add(new PsxWipeVertex(a.x2, a.y2, 0)); q.Add(new PsxWipeVertex(b.x2, b.y2, 0));
            }
        }

        static int Scale(StratVm vm, int v) { int s = (short)(0x100 - (v & 0xFFFF)); return s < 0 ? 0 : s > 0x100 ? 0x100 : s; }
        static int Y(int y) => (short)((short)y >> 1) + (short)((short)y >> 3) + 0x80;
        static int ClampX(int x) => Math.Min(0x280, Math.Max(-0x100, x));
        static int ClampY(int y) => Math.Min(0x1FF, Math.Max(-0x100, y));

        static void Arch(StratVm vm, int v, List<PsxWipeVertex> q)
        {
            var r = vm.Ram;
            int s = Scale(vm, v), n = ArchPoints;
            int Px(int i) => r.S16(ArchTable + (uint)(i * 4));
            int Py(int i) => r.S16(ArchTable + (uint)(i * 4 + 2));
            for (int i = 0; i < n; i++)
            {
                int a = 0, b;
                if (i == 0) b = 1;
                else { a = i - 1; if (i == n - 1) { a = n - 2; b = i; } else b = i + 1; }
                // quad 1 (all 255): 2s·P[a], 2s·P[b], P[a], P[b]
                int ax2 = (short)((short)(s * Px(a) >> 10) << 1) + 0x100, ay2 = Y((short)((short)(-(s * Py(a)) >> 10) << 1));
                int bx2 = (short)((short)(s * Px(b) >> 10) << 1) + 0x100, by2 = Y((short)((short)(-(s * Py(b)) >> 10) << 1));
                q.Add(new PsxWipeVertex(ax2, ay2, 255)); q.Add(new PsxWipeVertex(bx2, by2, 255));
                q.Add(new PsxWipeVertex(ClampX(Px(a) + 0x100), ClampY(Y(-Py(a))), 255));
                q.Add(new PsxWipeVertex(ClampX(Px(b) + 0x100), ClampY(Y(-Py(b))), 255));
                // quad 2: s·P[a], s·P[b] (0), 2s·P[a], 2s·P[b] (255)
                q.Add(new PsxWipeVertex((short)(s * Px(a) >> 10) + 0x100, Y((short)(-(s * Py(a)) >> 10)), 0));
                q.Add(new PsxWipeVertex((short)(s * Px(b) >> 10) + 0x100, Y((short)(-(s * Py(b)) >> 10)), 0));
                q.Add(new PsxWipeVertex(ax2, ay2, 255)); q.Add(new PsxWipeVertex(bx2, by2, 255));
            }
        }

        static void Bolt(StratVm vm, int v, List<PsxWipeVertex> q)
        {
            var r = vm.Ram;
            int s = Scale(vm, v);
            int Px(int i) => r.S16(BoltTable + (uint)(i * 4));
            int Py(int i) => r.S16(BoltTable + (uint)(i * 4 + 2));
            for (int e = 0; e < 8; e++)
            {
                int k = e * 4;
                int SX(int i) => (short)(s * Px(i) >> 10) + 0x100;
                int SY(int i) => Y((short)(-(s * Py(i)) >> 10));
                // Gouraud quad: s·p0, s·p1 (0), s·p2, s·p3 (255; clamped)
                q.Add(new PsxWipeVertex(SX(k), SY(k), 0)); q.Add(new PsxWipeVertex(SX(k + 1), SY(k + 1), 0));
                q.Add(new PsxWipeVertex(ClampX(SX(k + 2)), ClampY(SY(k + 2)), 255)); q.Add(new PsxWipeVertex(ClampX(SX(k + 3)), ClampY(SY(k + 3)), 255));
                // flat 255: s·p2, s·p3, p2, p3 (the unscaled ones clamped)
                q.Add(new PsxWipeVertex(SX(k + 2), SY(k + 2), 255)); q.Add(new PsxWipeVertex(SX(k + 3), SY(k + 3), 255));
                q.Add(new PsxWipeVertex(ClampX(Px(k + 2) + 0x100), ClampY(Y(-Py(k + 2))), 255));
                q.Add(new PsxWipeVertex(ClampX(Px(k + 3) + 0x100), ClampY(Y(-Py(k + 3))), 255));
            }
        }
    }
}
