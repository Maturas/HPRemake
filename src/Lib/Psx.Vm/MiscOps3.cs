using F = Psx.Vm.StratField;

namespace Psx.Vm
{
    /// <summary>P1.1: opcode handlers, third group (range tests, approach, lighting-block setters, misc flags).</summary>
    public static class MiscOps3
    {
        static void Ext(StratVm vm, int op, ExtOp h)
        {
            if (op - Psx.Formats.Strat.Opcodes.ExtFirst < vm.Ext.Length) vm.Ext[op - Psx.Formats.Strat.Opcodes.ExtFirst] = h;
        }

        /// <summary>Pops n cells (for setters whose only effect is the object-lighting block, not modelled).</summary>
        static ExtOp PopN(int n) => (v, s) => { for (int i = 0; i < n; i++) v.Pop(s); };

        /// <summary>!0x3BFF0: pos += R(rot) * (x, y, z) with the rotation matrix of !0x13E0C (see <see cref="StratVm.UpdateMatrix"/>).</summary>
        static void MoveLocal(StratVm v, uint s, int x, int y, int z)
        {
            v.UpdateMatrix(s);
            uint m = s + 0x64;
            int M(int i) => v.Ram.S16(m + (uint)(i * 2));
            v.Ram.W32(s + 0x34, v.Ram.S32(s + 0x34) + (M(0) * x + M(1) * y + M(2) * z >> 12));
            v.Ram.W32(s + 0x38, v.Ram.S32(s + 0x38) + (M(3) * x + M(4) * y + M(5) * z >> 12));
            v.Ram.W32(s + 0x3C, v.Ram.S32(s + 0x3C) + (M(6) * x + M(7) * y + M(8) * z >> 12));
        }

        public static void Register(StratVm vm)
        {
            Ext(vm, 0x15F, (v, s) =>                                                                  // !0x3FB80 point (x, z) inside box [xlo..xhi] x [zlo..zhi]
            {
                int zhi = v.Pop(s), xhi = v.Pop(s), zlo = v.Pop(s), xlo = v.Pop(s), z = v.Pop(s), x = v.Pop(s);
                v.Push(s, xlo <= x && x <= xhi && zlo <= z && !(zhi < z) ? 1 : 0);
            });
            Ext(vm, 0x15B, (v, s) =>                                                                  // !0x3FA7C approach: a toward b by step c
            {
                int c = v.Pop(s), b = v.Pop(s), a = v.Pop(s);
                if (a < b) { a += c; if (a >= b) a = b; }
                else if (a > b) { a -= c; if (a <= b) a = b; }
                v.Push(s, a);
            });
            Ext(vm, 0x7E, (v, s) => v.SetFlags(s, v.Flags(s) & 0xFFFFFFF7));                          // !0x3B094 stop anim
            Ext(vm, 0x7F, (v, s) => v.SetFlags(s, v.Flags(s) | 8));                                   // !0x3B0A8 resume anim // uncertain: not read (0x7E's pair)
            Ext(vm, 0x118, (v, s) => v.Ram.W32(0x800789AC, v.Ram.U32(0x800789AC) + 1));               // !0x37AC0 pause counter ++ (var 0xAE)
            Ext(vm, 0x119, (v, s) => { uint c = v.Ram.U32(0x800789AC); if (c != 0) v.Ram.W32(0x800789AC, c - 1); }); // !0x37AE0 // uncertain: not read (0x118's pair)
            Ext(vm, 0x1C1, (v, s) => { uint t = (uint)v.Pop(s); v.Ram.W32(t + 0xA0, v.Ram.U32(t + 0xA0) & 0xFFFEFF7F); }); // !0x40DA0 show target
            // object-lighting block setters (!0x4EA5C, !0x4E868, !0x4EA78, !0x4EB08) and the per-strat light compute
            // (!0x4F600) // Not the original (P1.1): object vertex lighting from the block is not modelled; stack effect kept
            Ext(vm, 0x199, PopN(1));
            Ext(vm, 0x193, PopN(3));
            Ext(vm, 0x19D, PopN(1));
            Ext(vm, 0x1A1, PopN(1));
            Ext(vm, 0x1A7, PopN(0));
            Ext(vm, 0x199, PopN(1));
            Ext(vm, 0x19E, PopN(1));                                                                  // !0x4F294 -> !0x4EAAC lighting block
            Ext(vm, 0x1BD, (v, s) =>                                                                  // !0x4ED5C light direction (3 s16) into the block
            {
                short c = (short)v.Pop(s), b = (short)v.Pop(s), a = (short)v.Pop(s);
                v.Ram.W16(0x800788CC, c); v.Ram.W16(0x800788CA, b); v.Ram.W16(0x800788C8, a);
                v.Ram.W16(0x800788CE, 0); v.Ram.W16(0x800788D0, 0); v.Ram.W16(0x800788D2, 0);
                v.Ram.W32(0x80078900, v.Ram.U32(0x80078900) & 0x7FFFFFFF);
            });
            // !0x4EBE0 / !0x4EC90: snapshot the lighting block into a light instance; push its pointer
            // // Not the original (P1.1): the native shares identical instances through a list (!0x788AC); one per call here
            ExtOp snap = (v, s) =>
            {
                uint p = v.HeapAlloc(0x58 / 4);
                for (uint i = 0; i < 0x44; i += 4) v.Ram.W32(p + 0x10 + i, v.Ram.U32(0x800788C0 + i));
                v.Ram.W16(p + 0xC, 1);
                v.Push(s, p);
            };
            Ext(vm, 0x18E, snap);
            Ext(vm, 0x1F3, snap);
            Ext(vm, 0xDD, (v, s) => { v.Pop(s); v.Pop(s); });                                         // !0x38B6C play sound (volume) // Not the original: no SPU
            Ext(vm, 0x1BF, (v, s) =>                                                                  // !0x3F994 a' = b + whole turns of (a - b) * c ... (angle snap)
            {
                int c = v.Pop(s), b = v.Pop(s), a = v.Pop(s);
                int d = (a - b) & 0xFFFFFF; if (0x7FF000 < d) d -= 0x1000000;
                v.Push(s, b + (d >> 12) * c);
            });
            Ext(vm, 0x1F4, (v, s) =>                                                                  // !0x41C90 broadcast_event to running strats matching the mask
            {
                int id = v.Pop(s); uint mask = (uint)v.Pop(s);
                foreach (var t in new System.Collections.Generic.List<uint>(v.LiveStrats()))
                {
                    uint a0 = v.Ram.U32(t + 0xA0);
                    if (((v.Ram.U32(t + 0xA4) & mask) == 0 && mask != 0) || (v.Flags(t) & 0x100) == 0 || (a0 & 0x18000) == 0x18000 || (a0 & 0x880) == 0x880) continue;
                    int n = v.Ram.U8(t + 0xAE);
                    for (int i = 0; i < n; i++)
                    {
                        uint p = v.Ram.U32(t + 0xA8) + (uint)(i * 16);
                        if (v.Ram.U32(p) == 8 && v.Ram.S32(p + 4) == id) v.Ram.W32(p + 12, v.Ram.S32(p + 12) + 1);
                    }
                }
            });
            Ext(vm, 0x1E7, (v, s) =>                                                                  // !0x3FF14 move self to the end of the main list
            {
                if (v.Ram.U32(s + 0xC) == 0) return;
                uint last = s;
                while (v.Ram.U32(last + 0xC) != 0) last = v.Ram.U32(last + 0xC);
                v.Unlink(s);
                v.Ram.W32(last + 0xC, s); v.Ram.W32(s + 0x10, last); v.Ram.W32(s + 0xC, 0);
            });
            Ext(vm, 0x1BE, (v, s) =>                                                                  // !0x4EDD0 fade light direction 2 toward (a, b, c)
            {
                short c = (short)v.Pop(s), b = (short)v.Pop(s), a = (short)v.Pop(s);
                short[] tgt = { a, b, c }, d = new short[3];
                for (int i = 0; i < 3; i++)
                {
                    uint p = 0x800788C8 + (uint)(i * 2);
                    short cur = v.Ram.S16(p);
                    if (cur <= tgt[i]) d[i] = (short)(tgt[i] - cur); else { d[i] = (short)(cur - tgt[i]); v.Ram.W16(p, tgt[i]); }
                }
                v.Ram.W16(0x800788CE, d[0]); v.Ram.W16(0x800788D0, d[1]); v.Ram.W16(0x800788D2, d[2]);
                bool any = d[0] != 0 || d[1] != 0 || d[2] != 0;
                v.Ram.W32(0x80078900, any ? v.Ram.U32(0x80078900) | 0x80000000 : v.Ram.U32(0x80078900) & 0x7FFFFFFF);
            });
            Ext(vm, 0x7C, (v, s) =>                                                                   // !0x39EAC turn yaw and pitch toward the current path node by at most v
            {
                uint max = (uint)v.Pop(s);
                ObjOps.YawPitch(v, v.Ram.U32(s + 0x1C) + 0x10, s + 0x34, out int yaw, out int pitch);
                MiscOps2.TurnBy(v, s, yaw - v.Ram.S32(s + 0x28), max);
                int d = 0x1000000 - pitch - v.Ram.S32(s + 0x24);
                if (0x7FF000 < d) d -= 0x1000000;
                if (d < -0x7FF000) d += 0x1000000;
                uint m = (uint)(d < 0 ? -d : d);
                if (max < m) m = max;
                v.Ram.W32(s + 0x24, (v.Ram.S32(s + 0x24) + (d < 1 ? -(int)m : (int)m)) & 0xFFFFFF);
            });
            Ext(vm, 0x19F, PopN(1));                                                                  // !0x4F2D0 -> !0x4EABC lighting block
            Ext(vm, 0x138, (v, s) => { int z = v.Pop(s), x = v.Pop(s); v.Push(s, (ObjOps.Ratan2(v, x, z) & 0xFFF) << 12); }); // !0x3B0C8 atan2
            Ext(vm, 0x18C, (v, s) => v.Ram.W32(0x80078900, v.Ram.U32(0x80078900) & 0xFFFFFFF8));     // !0x4EB8C -> !0x4E624
            Ext(vm, 0x14D, (v, s) => { int b = v.Pop(s), a = v.Pop(s); int d = (a - b) & 0xFFFFFF; if (0x7FF000 < d) d -= 0x1000000; v.Push(s, d); }); // !0x3F8DC wrapped angle difference
            Ext(vm, 0x99, (v, s) => { v.Pop(s); v.Push(s, -1); });                                    // !0x38ED8 sound -> channel // Not the original: no SPU
            Ext(vm, 0x1B6, (v, s) => MoveOps.Walls(v, s));                                            // !0x399C4 wall collision
            Ext(vm, 0x1C9, (v, s) =>                                                                  // !0x40398 index (1-based, 20.12) of x in the list p (p &lt;&lt; 10: count, items)
            {
                int x = v.Pop(s); uint p = (uint)v.Pop(s) >> 10;
                uint count = v.Ram.U32(p);
                for (uint i = 0x1000; i <= count && count > 0xFFF; i += 0x1000) { p += 4; if (v.Ram.S32(p) == x) { v.Push(s, (int)i); return; } }
                v.Push(s, 0);
            });
            Ext(vm, 0x1A3, PopN(1));                                                                  // !0x4F410 -> !0x4E430 light the strat from a preset // Not the original: object lighting not modelled
            Ext(vm, 0x5F, (v, s) => MoveLocal(v, s, 0, 0, v.Pop(s)));                                 // !0x3C074 pos += R * (0, 0, v)
            Ext(vm, 0x60, (v, s) => MoveLocal(v, s, 0, v.Pop(s), 0));                                 // !0x3C0B4 // uncertain: not read; y-axis twin of 0x5F
            Ext(vm, 0x61, (v, s) => MoveLocal(v, s, v.Pop(s), 0, 0));                                 // !0x3C24C // uncertain: not read; x-axis twin of 0x5F
            Ext(vm, 0x1E2, (v, s) =>                                                                  // !0x40418 copy n words (BIOS memcpy through !0x5FD48)
            {
                int n = v.Pop(s) >> 12; uint src = (uint)v.Pop(s) >> 10, dst = (uint)v.Pop(s) >> 10;
                for (int i = 0; i < n * 4; i++) v.Ram.W8(dst + (uint)i, v.Ram.U8(src + (uint)i));
            });
            Ext(vm, 0x1E9, (v, s) => { v.Ram.W32(s + F.Child, v.Ram.U32(v.ListHead)); MiscOps2.FindNext(v, s, true); }); // !0x401E4 first running strat matching a mask
            Ext(vm, 0x1EA, (v, s) =>                                                                  // !0x40210 next running strat matching a mask // uncertain: not read (pair of 0x1E9, as 0x18A)
            {
                uint c = v.Ram.U32(s + F.Child);
                if (c == 0) { v.Push(s, 0); return; }
                v.Ram.W32(s + F.Child, v.Ram.U32(c + 0xC));
                MiscOps2.FindNext(v, s, true);
            });
            Ext(vm, 0xDE, (v, s) => { v.Pop(s); v.Pop(s); v.Push(s, -1); });                          // !0x38A94 sound -> channel // Not the original: no SPU
            Ext(vm, 0xF5, (v, s) =>                                                                   // !0x381C0 copy objA's rotation+position
            {
                uint a = v.ObjA;
                for (uint i = 0; i < 8; i++) v.Ram.W32(s + 0x24 + i * 4, v.Ram.U32(a + 0x24 + i * 4));
            });
            Ext(vm, 0xC5, (v, s) =>                                                                   // !0x394B4 world position of anim segment n -> +0x124..+0x12C
            {
                int seg = (int)((uint)v.Pop(s) >> 12);
                AnimSampler.SegmentOffset(v, s, seg, out int x, out int y, out int z);
                v.UpdateMatrix(s);
                uint m = s + 0x64;
                int M(int i) => v.Ram.S16(m + (uint)(i * 2));
                v.Ram.W32(s + 0x124, (M(0) * x + M(1) * y + M(2) * z >> 12) + v.Ram.S32(s + 0x78));
                v.Ram.W32(s + 0x128, (M(3) * x + M(4) * y + M(5) * z >> 12) + v.Ram.S32(s + 0x7C));
                v.Ram.W32(s + 0x12C, (M(6) * x + M(7) * y + M(8) * z >> 12) + v.Ram.S32(s + 0x80));
            });
            Ext(vm, 0x135, (v, s) => v.Ram.W32(0x80078AE4, v.Ram.U32(0x80078AE4) + 0x100));          // !0x4255C
            Ext(vm, 0x1A4, PopN(4));                                                                  // !0x4F444 -> !0x4E0E8 point-light the strat // Not the original: object lighting not modelled
            Ext(vm, 0xE3, (v, s) => v.Ram.W32(0x8007C874, v.Pop(s)));                                 // !0x3ADB4
            Ext(vm, 0x88, (v, s) => v.SetFlags(s, v.Flags(s) | 0x40));                                // !0x394A0 triggers off
            Ext(vm, 0x89, (v, s) => v.SetFlags(s, v.Flags(s) & ~0x40u));                              // !0x39480 triggers on // uncertain: not read (0x88's pair)
        }
    }
}
