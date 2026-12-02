using System.Collections.Generic;
using F = Psx.Vm.StratField;

namespace Psx.Vm
{
    /// <summary>P1.1: more opcode handlers (movement helpers, path nodes, iteration, events, lighting block).</summary>
    public static class MiscOps2
    {
        static void Ext(StratVm vm, int op, ExtOp h)
        {
            if (op - Psx.Formats.Strat.Opcodes.ExtFirst < vm.Ext.Length) vm.Ext[op - Psx.Formats.Strat.Opcodes.ExtFirst] = h;
        }

        public static void Register(StratVm vm)
        {
            Batch6(vm);
            Ext(vm, 0x115, (v, s) => MoveSide(v, s, v.Pop(s)));                                       // !0x3C2D0 strafe
            Ext(vm, 0x116, (v, s) => MoveSide(v, s, -v.Pop(s)));                                      // !0x3C380 // uncertain: not read (0x115's twin, negated)
            Ext(vm, 0x17A, (v, s) => v.Ram.W16(v.Ram.U32(s + 0x1C) + 8, (short)((v.Pop(s) >> 12) & 0xFFF)));  // !0x39A9C // uncertain: not read, pattern of 0x17B
            Ext(vm, 0x17B, (v, s) => v.Ram.W16(v.Ram.U32(s + 0x1C) + 10, (short)((v.Pop(s) >> 12) & 0xFFF))); // !0x39AC4 path node yaw = v
            Ext(vm, 0x17C, (v, s) => v.Ram.W16(v.Ram.U32(s + 0x1C) + 12, (short)((v.Pop(s) >> 12) & 0xFFF))); // !0x39AEC // uncertain: not read, pattern of 0x17B
            Ext(vm, 0x1CA, (v, s) => { int hi = v.Pop(s), x = v.Pop(s), lo = v.Pop(s); v.Push(s, lo <= x && x <= hi ? 0x1000 : 0); }); // !0x41014 in_range
            Ext(vm, 0x1AB, (v, s) =>                                                                  // !0x40260 copy objB's rotation+position
            {
                uint b = v.Ram.U32(ObjOps.GObjB);
                for (uint i = 0; i < 8; i++) v.Ram.W32(s + 0x24 + i * 4, v.Ram.U32(b + 0x24 + i * 4));
            });
            Ext(vm, 0xFF, (v, s) => v.Ram.W16(s + F.AnimSpeed, (short)v.Pop(s)));                    // !0x37858 anim speed
            Ext(vm, 0x189, (v, s) => { v.Ram.W32(s + F.Child, v.Ram.U32(v.ListHead)); FindNext(v, s, false); }); // !0x40168 first strat matching a mask -> +0xDC
            Ext(vm, 0x7B, (v, s) =>                                                                   // !0x3A0C0 turn toward the current path node by at most v
            {
                uint max = (uint)v.Pop(s);
                int d = ObjOps.Angle(v, v.Ram.U32(s + 0x1C) + 0x10, s + 0x34) - v.Ram.S32(s + 0x28);
                TurnBy(v, s, d, max);
            });
            Ext(vm, 0x1D4, (v, s) =>                                                                  // !0x41460 blend mask: bits n..31
            {
                uint n = (uint)v.Pop(s) >> 12;
                ObjOps.EnsureBlend(v, s);
                uint bl = v.Ram.U32(s + 0x144), m = 0;
                for (; n < 0x20; n++) m |= 1u << (int)n;
                v.Ram.W32(bl + 0xC, m);
            });
            Ext(vm, 0xBC, (v, s) => { int b = v.Pop(s), a = v.Pop(s); v.Push(s, b < a ? 0 : 1); }); // !0x3ED20 le (a <= b)
            Ext(vm, 0x1E5, (v, s) => { int id = v.Pop(s); uint t = (uint)v.Pop(s); BumpEvent(v, t, id, false); }); // !0x41A24 send_event
            Ext(vm, 0x1E6, (v, s) =>                                                                  // !0x41AC8 broadcast_event to strats matching the mask
            {
                int id = v.Pop(s); uint mask = (uint)v.Pop(s);
                foreach (var t in new List<uint>(v.LiveStrats()))
                    if ((v.Ram.U32(t + 0xA4) & mask) != 0 || mask == 0) BumpEvent(v, t, id, true);
            });
            // lighting environment block !0x788C0 (continued)
            Ext(vm, 0x192, (v, s) =>                                                                  // !0x4EF3C -> !0x4E77C fade light direction toward (a, b, c)
            {
                short c = (short)v.Pop(s), b = (short)v.Pop(s), a = (short)v.Pop(s);
                short[] cur = { v.Ram.S16(0x800788D4), v.Ram.S16(0x800788D6), v.Ram.S16(0x800788D8) }, tgt = { a, b, c }, d = new short[3];
                for (int i = 0; i < 3; i++)
                {
                    if (cur[i] <= tgt[i]) d[i] = (short)(tgt[i] - cur[i]); else { d[i] = (short)(cur[i] - tgt[i]); cur[i] = tgt[i]; }
                    v.Ram.W16(0x800788D4 + (uint)(i * 2), cur[i]);
                }
                v.Ram.W16(0x800788DA, d[0]); v.Ram.W16(0x800788DC, d[1]); v.Ram.W16(0x800788DE, d[2]);
                bool any = d[0] != 0 || d[1] != 0 || d[2] != 0;
                v.Ram.W32(0x80078900, any ? v.Ram.U32(0x80078900) | 0x40000000 : v.Ram.U32(0x80078900) & 0xBFFFFFFF);
            });
            Ext(vm, 0x195, (v, s) =>                                                                  // !0x4F04C -> !0x4E8F0 fade ambient colour
            {
                byte c = (byte)(v.Pop(s) >> 12), b = (byte)(v.Pop(s) >> 12), a = (byte)(v.Pop(s) >> 12);
                byte[] cur = { v.Ram.U8(0x800788E3), v.Ram.U8(0x800788E4), v.Ram.U8(0x800788E5) }, tgt = { a, b, c }, d = new byte[3];
                for (int i = 0; i < 3; i++)
                {
                    if (cur[i] <= tgt[i]) d[i] = (byte)(tgt[i] - cur[i]); else { d[i] = (byte)(cur[i] - tgt[i]); cur[i] = tgt[i]; }
                    v.Ram.W8(0x800788E3 + (uint)i, cur[i]);
                }
                v.Ram.W8(0x800788E6, d[0]); v.Ram.W8(0x800788E7, d[1]); v.Ram.W8(0x800788E8, d[2]);
                bool any = d[0] != 0 || d[1] != 0 || d[2] != 0;
                v.Ram.W32(0x80078900, any ? v.Ram.U32(0x80078900) | 0x20000000 : v.Ram.U32(0x80078900) & 0xDFFFFFFF);
            });
            Ext(vm, 0x197, (v, s) => { v.Ram.W16(0x800788EE, (short)v.Pop(s)); v.Ram.W16(0x800788F0, 0); });   // !0x4F10C -> !0x4EA18
            Ext(vm, 0x1A0, (v, s) => { v.Ram.W8(0x800788EC, (byte)(v.Pop(s) >> 12)); v.Ram.W8(0x800788ED, 0); }); // !0x4F30C -> !0x4EAF8
            Ext(vm, 0x18D, (v, s) =>                                                                  // !0x4EBAC -> !0x4E63C load a lighting preset (0x44 bytes from p + 0x10)
            {
                uint p = (uint)v.Pop(s);
                for (uint i = 0; i < 0x44; i += 4) v.Ram.W32(0x800788C0 + i, v.Ram.U32(p + 0x10 + i));
            });
        }

        static void Batch6(StratVm vm)
        {
            Ext(vm, 0x137, (v, s) => { uint w = v.FetchInline(s), a0 = v.Ram.U32(s + 0xA0); v.Ram.W32(s + 0xA0, w != 0 ? a0 | 0x400000 : a0 & 0xFFBFFFFF); }); // !0x3B00C
            Ext(vm, 0x13A, (v, s) => { uint w = v.FetchInline(s), a0 = v.Ram.U32(s + 0xA0); v.Ram.W32(s + 0xA0, w != 0 ? a0 | 0x800000 : a0 & 0xFF7FFFFF); }); // !0x3B050 // uncertain: not read, pattern of 0x137 (bit assumed)
            Ext(vm, 0x188, (v, s) => v.Ram.W16(0x800788FE, (short)v.Pop(s)));                        // !0x4F384
            Ext(vm, 0x1A2, (v, s) => v.Ram.W32(0x80078900, v.Ram.U32(0x80078900) | (uint)v.Pop(s))); // !0x4F3A8 -> !0x4EB3C
            Ext(vm, 0x117, (v, s) => v.Poke(s, 1, ~v.Peek(s)));                                       // !0x3B88C bitwise not
            Ext(vm, 0x198, (v, s) =>                                                                  // !0x4F140 -> !0x4EA28
            {
                ushort p = (ushort)v.Pop(s), cur = v.Ram.U16(0x800788EE);
                if (p < cur) { v.Ram.W16(0x800788F0, (short)(cur - p)); v.Ram.W16(0x800788EE, (short)p); }
                else v.Ram.W16(0x800788F0, (short)(p - cur));
            });
            Ext(vm, 0x18A, (v, s) =>                                                                  // !0x40194 next strat matching a mask
            {
                uint c = v.Ram.U32(s + F.Child);
                if (c == 0) { v.Push(s, 0); return; }   // as the native: the mask stays on the stack
                v.Ram.W32(s + F.Child, v.Ram.U32(c + 0xC));
                FindNext(v, s, false);
            });
            Ext(vm, 0x19C, (v, s) => { v.Ram.W16(0x800788F6, (short)((v.Pop(s) >> 12) & 0xFFF)); v.Ram.W16(0x800788F8, 0); }); // !0x4F21C -> !0x4EA68
            Ext(vm, 0x1AD, (v, s) => { uint p = v.HeapAlloc((int)((uint)v.Pop(s) >> 12)); v.Push(s, (int)(p << 10)); }); // !0x402B4 alloc words -> ptr << 10
            Ext(vm, 0x1AE, (v, s) => v.HeapFree((uint)v.Pop(s) >> 10));                                 // !0x40304 -> !0x4275C free (P1.3 round 7)
            Ext(vm, 0x1AF, (v, s) => v.Poke(s, 1, v.Ram.S32((uint)v.Peek(s) >> 10)));                // !0x40338 load_indirect
            Ext(vm, 0x1B0, (v, s) => { int x = v.Pop(s); uint p = (uint)v.Pop(s); v.Ram.W32(p >> 10, x); }); // !0x40368 store_indirect
            Ext(vm, 0x157, (v, s) => { int t = v.Pop(s), b = v.Pop(s), a = v.Pop(s); v.Push(s, b + (int)((long)(a - b) * t >> 12)); }); // !0x3F938 lerp b + (a - b) * t
            Ext(vm, 0x15D, (v, s) => { uint max = (uint)v.Pop(s); int target = v.Pop(s); TurnBy(v, s, target - v.Ram.S32(s + 0x28), max); }); // !0x3A470 turn toward yaw
            Ext(vm, 0x154, (v, s) => v.Push(s, s));                                                   // !0x3FCF4 push self
            Ext(vm, 0xDF, (v, s) => v.Ram.W32(s + 0x148, v.Ram.U32(s + 0x1C)));                       // !0x39A78
            Ext(vm, 0xE0, (v, s) => v.Ram.W32(s + 0x1C, v.Ram.U32(s + 0x148)));                       // !0x39A84 // uncertain: not read, inverse of 0xDF
            Ext(vm, 0x1FC, (v, s) => { v.Pop(s); v.Pop(s); });                                        // !0x42270 texture-record animation // Not the original (P1.1): UV/CLUT swaps on model faces not ported
            Ext(vm, 0x9D, (v, s) => { v.Pop(s); v.Push(s, -1); });                                    // !0x391C4 looping sound -> channel // Not the original: no SPU, "no channel"
            Ext(vm, 0x205, (v, s) =>                                                                  // !0x3A9E4 clamp the position into the nearest path segment box within radius
            {
                int rr = v.Pop(s); rr = rr * rr >> 12;
                uint best = 0, start = v.Ram.U32(s + 0x1C);
                int px = v.Ram.S32(s + 0x34), pz = v.Ram.S32(s + 0x3C), bx = px, bz = pz, g = 0;
                do
                {
                    uint n = v.Ram.U32(s + 0x1C), nx = v.Ram.U32(n);
                    if (nx == 0) nx = v.Ram.U32(s + 0x14);
                    int x0 = v.Ram.S32(n + 0x10), z0 = v.Ram.S32(n + 0x18), x1 = v.Ram.S32(nx + 0x10), z1 = v.Ram.S32(nx + 0x18);
                    if (x1 < x0) (x0, x1) = (x1, x0);
                    if (z1 < z0) (z0, z1) = (z1, z0);
                    if (x0 <= px && px <= x1 && z0 <= pz && pz <= z1) { v.Push(s, 0x1000); return; }
                    int cx = px < x0 ? x0 : px > x1 ? x1 : px, cz = pz < z0 ? z0 : pz > z1 ? z1 : pz;
                    int dx = px - cx >> 6, dz = pz - cz >> 6, d2 = dx * dx + dz * dz;
                    if (d2 < rr) { best = n; rr = d2; bx = cx; bz = cz; }
                    v.Ram.W32(s + 0x1C, nx);
                } while (v.Ram.U32(s + 0x1C) != start && g++ < 10000);
                if (best == 0) { v.Push(s, 0); return; }
                v.Ram.W32(s + 0x1C, best); v.Ram.W32(s + 0x34, bx); v.Ram.W32(s + 0x3C, bz);
                v.Push(s, 0x1000);
            });
        }

        /// <summary>!0x3C2D0: x += v*cos(yaw), z += v*cos(yaw + 0x800) (the strafe pair of move_forward).</summary>
        static void MoveSide(StratVm v, uint s, int d)
        {
            int yaw = v.Ram.S32(s + 0x28) >> 12;
            v.Ram.W32(s + 0x34, v.Ram.S32(s + 0x34) + (int)((long)d * v.Sin(yaw + 0x400) >> 12));
            v.Ram.W32(s + 0x3C, v.Ram.S32(s + 0x3C) + (int)((long)d * v.Sin(yaw + 0x800) >> 12));
        }

        /// <summary>Turn yaw by the wrapped difference d (24-bit angle space), clamped to |max| (!0x3A0C0 pattern).</summary>
        public static void TurnBy(StratVm v, uint s, int d, uint max)
        {
            if (0x7FF000 < d) d -= 0x1000000;
            if (d < -0x7FF000) d += 0x1000000;
            uint m = (uint)(d < 0 ? -d : d);
            if (max < m) m = max;
            int step = d < 1 ? -(int)m : (int)m;
            v.Ram.W32(s + 0x28, (v.Ram.S32(s + 0x28) + step) & 0xFFFFFF);
        }

        /// <summary>!0x4009C: advance +0xDC to the next strat whose mask matches the popped mask; push 1.0 / 0.</summary>
        public static void FindNext(StratVm v, uint s, bool live)
        {
            uint mask = (uint)v.Pop(s);
            int g = 0;
            while (g++ < 100000)
            {
                uint t = v.Ram.U32(s + F.Child);
                if (t == 0) { v.Push(s, 0); return; }
                bool ok = ((v.Ram.U32(t + 0xA4) & mask) != 0 || mask == 0) && t != s
                    && (!live || ((v.Ram.U32(t + 0xA0) & 0x18000) != 0x18000 && (v.Ram.U32(t + 0xA0) & 0x880) != 0x880))
                    && (v.Flags(t) & 4) == 0;
                if (ok) { v.Push(s, 0x1000); return; }
                v.Ram.W32(s + F.Child, v.Ram.U32(t + 0xC));
            }
            v.Push(s, 0);
        }

        /// <summary>!0x41A24 / !0x41AC8: bump the counter of every type-8 trigger with this event id.</summary>
        static void BumpEvent(StratVm v, uint t, int id, bool broadcast)
        {
            if (t == 0 || (v.Flags(t) & 0x100) == 0) return;
            int n = v.Ram.U8(t + 0xAE);
            uint tbl = v.Ram.U32(t + 0xA8);
            for (int i = 0; i < n; i++)
            {
                uint p = tbl + (uint)(i * 16);
                if (v.Ram.U32(p) == 8 && v.Ram.S32(p + 4) == id && (!broadcast || v.Ram.U32(p + 12) == 0 || (v.Ram.U32(t + 0xA0) & 0x18000) != 0x18000))
                    v.Ram.W32(p + 12, v.Ram.S32(p + 12) + 1);
            }
        }
    }
}
