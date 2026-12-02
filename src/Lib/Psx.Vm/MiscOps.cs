using System;
using F = Psx.Vm.StratField;

namespace Psx.Vm
{
    /// <summary>Optional sound service (the native !0x3879C). Returns the channel or -1.</summary>
    public interface IPsxSound
    {
        int Play(StratVm vm, uint s, uint id, int volume, int pitch);
    }

    /// <summary>
    /// P1.1: further opcode handlers, each citing its HP1 EURO1.GAM handler. Grouped by what they touch: stack/memory
    /// arithmetic, transform/scale, animation, paths, HUD/sound state.
    /// </summary>
    public static class MiscOps
    {
        static void Ext(StratVm vm, int op, ExtOp h)
        {
            if (op - Psx.Formats.Strat.Opcodes.ExtFirst < vm.Ext.Length) vm.Ext[op - Psx.Formats.Strat.Opcodes.ExtFirst] = h;
        }

        static uint Pop2(StratVm v, uint s, out int top) { top = v.Pop(s); return (uint)v.Pop(s); }

        public static void Register(StratVm vm)
        {
            // ---- batch 4
            Ext(vm, 0xFB, (v, s) => v.Ram.W32(s + 0x38, v.Ram.S32(s + 0x38) + v.Pop(s)));            // !0x3C48C pos.y += v
            Ext(vm, 0xFC, (v, s) => v.Ram.W32(s + 0x38, v.Ram.S32(s + 0x38) - v.Pop(s)));            // !0x3C4F4 pos.y -= v // uncertain: body not read (0xFB's twin)
            // P1.3 (p1hp2c): 0x63 and 0x67 read (HP1 !0x3EE84 / !0x3EEDC, HP2 !0x441E8 / !0x44240): 0x63 is rot.y -= v and
            // 0x67 rot.x += v (they were guessed as rot.x += and rot.z +=; the HP2 flying car turned its pitch a quarter turn).
            // P1.3 round 10 (p1lvls4): both games use the read semantics (the HP2-only exception is gone). HP1's Charms route
            // failed with it because T1L1M004's AppearedPlatforms spin in yaw by op 0x63 and turn Harry while he rides them;
            // the test route was adjusted, the op is unchanged.
            Ext(vm, 0x63, (v, s) => v.Ram.W32(s + 0x28, (v.Ram.S32(s + 0x28) - v.Pop(s)) & 0xFFFFFF)); // HP1 !0x3EE84 / HP2 !0x441E8 rot.y -= v (24-bit wrap)
            Ext(vm, 0x64, (v, s) => v.Ram.W32(s + 0x28, (v.Ram.S32(s + 0x28) + v.Pop(s)) & 0xFFFFFF)); // !0x3EEB0 rot.y += v (24-bit wrap)
            Ext(vm, 0x67, (v, s) => v.Ram.W32(s + 0x24, (v.Ram.S32(s + 0x24) + v.Pop(s)) & 0xFFFFFF)); // !0x3EEDC rot.x += v
            Ext(vm, 0x14C, (v, s) => { v.Pop(s); short x = (short)v.Pop(s); v.Pop(s); v.Ram.W16(v.Ram.U32(s + F.Sub) + 0x26, x); }); // !0x3BB84
            Ext(vm, 0xF6, (v, s) =>                                                                   // !0x384A4 snap to the current path node (rotation + position)
            {
                uint n = v.Ram.U32(s + 0x1C);
                v.Ram.W32(s + 0x24, v.Ram.S16(n + 8) << 12); v.Ram.W32(s + 0x28, v.Ram.S16(n + 10) << 12); v.Ram.W32(s + 0x2C, v.Ram.S16(n + 12) << 12);
                for (uint i = 0; i < 4; i++) v.Ram.W32(s + 0x34 + i * 4, v.Ram.U32(n + 0x10 + i * 4));
            });
            // lighting environment block !0x788C0 (object shading: direction / colours)
            Ext(vm, 0x191, (v, s) =>                                                                  // !0x4EEE4 -> !0x4E748
            {
                short c = (short)v.Pop(s), b = (short)v.Pop(s), a = (short)v.Pop(s);
                v.Ram.W16(0x800788D4, a); v.Ram.W16(0x800788D6, b); v.Ram.W16(0x800788D8, c);
                v.Ram.W16(0x800788DA, 0); v.Ram.W16(0x800788DC, 0); v.Ram.W16(0x800788DE, 0);
                v.Ram.W32(0x80078900, v.Ram.U32(0x80078900) & 0xBFFFFFFF);
            });
            Ext(vm, 0x194, (v, s) =>                                                                  // !0x4EFEC -> !0x4E8BC
            {
                uint c = (uint)v.Pop(s), b = (uint)v.Pop(s), a = (uint)v.Pop(s);
                v.Ram.W8(0x800788E3, (byte)(a >> 12)); v.Ram.W8(0x800788E4, (byte)(b >> 12)); v.Ram.W8(0x800788E5, (byte)(c >> 12));
                v.Ram.W8(0x800788E6, 0); v.Ram.W8(0x800788E7, 0); v.Ram.W8(0x800788E8, 0);
                v.Ram.W32(0x80078900, v.Ram.U32(0x80078900) & 0xDFFFFFFF);
            });
            Ext(vm, 0x196, (v, s) =>                                                                  // !0x4F0AC -> !0x4E9C8
            {
                uint c = (uint)v.Pop(s), b = (uint)v.Pop(s), a = (uint)v.Pop(s);
                v.Ram.W8(0x800788E9, (byte)(a >> 12)); v.Ram.W8(0x800788EA, (byte)(b >> 12)); v.Ram.W8(0x800788EB, (byte)(c >> 12));
                bool any = (v.Ram.U32(0x800788E8) & 0xFFFFFF00) != 0;
                v.Ram.W32(0x80078900, any ? v.Ram.U32(0x80078900) | 0x4000000 : v.Ram.U32(0x80078900) & 0xFBFFFFFF);
            });
            Ext(vm, 0x121, (v, s) => { v.Pop(s); v.Push(s, -1); });                                   // !0x38DF4 sound on a voice channel // Not the original: no SPU, "no channel"
            // ---- batch 3
            Ext(vm, 0x52, (v, s) =>                                                                   // !0x3B738 step the anim to frame n (wrapping)
            {
                int target = (int)((uint)v.Pop(s) >> 12);
                uint a = v.Ram.U32(s + F.Anim);
                if (a == 0) return;
                int last = v.Ram.S32(a + 8) - 1;
                if (last < target) target = last;
                int g = 0;
                while (v.Ram.S32(s + F.AnimFrame) != target && g++ < 100000)
                {
                    int f = v.Ram.S32(s + F.AnimFrame) + 1;
                    if (f == v.Ram.S32(a + 8)) f = 0;
                    v.Ram.W32(s + F.AnimFrame, f);
                    if (v.Ram.U32(a + 0x10) != 0) VertexAnim(v, v.Ram.U32(s + F.Model), a, f);
                }
            });
            Ext(vm, 0x190, (v, s) =>                                                                  // !0x4ED28 -> !0x4E708 8-slot event queue at !0x788C0
            {
                short e = (short)v.Pop(s);
                uint n = v.Ram.U32(0x80078900) & 7;
                v.Ram.W16(0x800788C0 + n * 2, e);
                if (n < 7) v.Ram.W32(0x80078900, v.Ram.U32(0x80078900) + 1);
            });
            Ext(vm, 0x5A, (v, s) => v.Ram.W16(s + 0x150, (short)v.Pop(s)));                           // !0x39850
            Ext(vm, 0x59, (v, s) => v.Ram.W16(s + 0x150, (short)v.Pop(s)));                           // !0x39834 // uncertain: body not read (0x5A's twin)
            Ext(vm, 0xD3, (v, s) => { v.Ram.W16(s + 0x120, (short)v.Pop(s)); v.Ram.W16(s + 0x11E, (short)v.Pop(s)); v.Ram.W16(s + 0x11C, (short)v.Pop(s)); }); // !0x38554
            Ext(vm, 0xDB, (v, s) => MoveForward(v, s, v.Pop(s)));                                     // !0x3C1A4 move_forward
            Ext(vm, 0xDC, (v, s) => MoveForward(v, s, -v.Pop(s)));                                    // !0x3C0F8 move_backward
            Ext(vm, 0x75, (v, s) =>                                                                   // !0x3AD88 previous path node (wraps to the last)
            {
                uint p = v.Ram.U32(v.Ram.U32(s + 0x1C) + 4);
                v.Ram.W32(s + 0x1C, p != 0 ? p : v.Ram.U32(s + 0x18));
            });
            Ext(vm, 0x1F5, (v, s) =>                                                                  // !0x3A81C -> !0x3A6A4 find the path segment whose x/z box holds (x, z)
            {
                int z = v.Pop(s), x = v.Pop(s);
                uint start = v.Ram.U32(s + 0x1C);
                int g = 0;
                do
                {
                    uint n = v.Ram.U32(s + 0x1C), nx = v.Ram.U32(n);
                    if (nx == 0) nx = v.Ram.U32(s + 0x14);
                    int x0 = v.Ram.S32(n + 0x10), z0 = v.Ram.S32(n + 0x18), x1 = v.Ram.S32(nx + 0x10), z1 = v.Ram.S32(nx + 0x18);
                    if (x1 < x0) (x0, x1) = (x1, x0);
                    if (z1 < z0) (z0, z1) = (z1, z0);
                    if (x0 <= x && x <= x1 && z0 <= z && z <= z1) { v.Push(s, 0x1000); return; }
                    v.Ram.W32(s + 0x1C, nx);
                } while (v.Ram.U32(s + 0x1C) != start && g++ < 10000);
                v.Push(s, 0);
            });
            Ext(vm, 0x1C5, (v, s) => { uint p = Pop2(v, s, out int x); v.Ram.W32(p, (int)((long)v.Ram.S32(p) * x >> 12)); }); // !0x40E7C mul_into
            // sound: no audio in the VM (the owner's rule for test runs, and the SPU is not modelled); a host may play it
            Ext(vm, 0xD1, (v, s) => { uint id = (uint)v.Pop(s); v.Push(s, v.Host is IPsxSound h ? h.Play(v, s, id, 0x7F, 0) : -1); }); // !0x38924 play sound -> channel
            Ext(vm, 0xA7, (v, s) => { int p = v.Pop(s); int vol = v.Pop(s); uint id = (uint)v.Pop(s); if (v.Host is IPsxSound h) h.Play(v, s, id, vol >> 12, p); }); // !0x38D08 play_sfx_3d
            // ---- memory arithmetic through pointers: *p op= v (v on top, p below)
            Ext(vm, 0x1C3, (v, s) => { uint p = Pop2(v, s, out int x); v.Ram.W32(p, v.Ram.S32(p) + x); });   // !0x40E0C add_into
            Ext(vm, 0x1C4, (v, s) => { uint p = Pop2(v, s, out int x); v.Ram.W32(p, v.Ram.S32(p) - x); });   // !0x40E44 sub_into
            Ext(vm, 0x1DB, (v, s) => { uint p = Pop2(v, s, out int x); v.Ram.W32(p, v.Ram.U32(p) | (uint)x); }); // !0x40FA4 or_into
            Ext(vm, 0x1DC, (v, s) => { uint p = Pop2(v, s, out int x); v.Ram.W32(p, v.Ram.U32(p) & (uint)x); }); // !0x40FDC and_into // uncertain: body not read, symmetric to or_into
            Ext(vm, 0x1F6, (v, s) => { int d = v.Pop(s); int a = v.Pop(s); v.Push(s, d == 0 ? 0 : a % d); }); // !0x41F20 mod // Not the original: /0 traps on the PS1
            Ext(vm, 0xAB, (v, s) => v.Poke(s, 1, (int)((uint)v.Peek(s) & 0xFFFFF000)));                // !0x55E5C floor to whole 20.12
            Ext(vm, 0x16C, (v, s) =>                                                                  // !0x3B52C rand_signed: (r1 - r2) % n
            {
                int n = v.Pop(s);
                if (n == 0) { v.Push(s, 0); return; }
                int x = n < 0x10000 ? (int)v.NextRand() - (int)v.NextRand()
                    : (int)(v.NextRand() + v.NextRand() * 0x10000) - (int)(v.NextRand() + v.NextRand() * 0x10000);
                v.Push(s, x % n);
            });
            // ---- flags
            Ext(vm, 0xA4, (v, s) => v.SetFlags(s, v.Flags(s) | v.FetchInline(s)));                    // !0x3BA40 flags |= inline
            Ext(vm, 0xA6, (v, s) => v.SetFlags(s, v.Flags(s) & 0xFFFB5FFFu));                         // !0x3BA60 (HP2 !0x40DA0) flags &= ~0x4A000 (P1.3 round 9: T1L8M001 FloatingTable)
            Ext(vm, 0xA5, (v, s) => v.SetFlags(s, v.Flags(s) & ~v.FetchInline(s)));                   // !0x3BA78 flags &= ~inline // uncertain: body not read, pair of 0xA4
            // ---- transform
            Ext(vm, 0x71, (v, s) => v.SaveTransform(s));                                              // !0x3B624 save pos/rot
            Ext(vm, 0x70, (v, s) =>                                                                   // !0x3B658 restore pos/rot // uncertain: body not read; inverse of !0x3B624
            {
                for (uint i = 0; i < 3; i++)
                {
                    v.Ram.W32(s + 0x34 + i * 4, v.Ram.U32(s + 0x90 + i * 4));
                    v.Ram.W32(s + 0x24 + i * 4, v.Ram.U32(s + 0x84 + i * 4));
                }
            });
            Ext(vm, 0x55, (v, s) => { short x = (short)v.Pop(s); v.Ram.W16(s + 0xD4, x); v.Ram.W16(s + 0xD2, x); v.Ram.W16(s + 0xD0, x); }); // !0x3BDE0 uniform scale
            Ext(vm, 0x82, (v, s) =>                                                                   // !0x398D8 +0x122 = v, a0 bit 4 (dirty)
            {
                short x = (short)v.Pop(s);
                uint a0 = v.Ram.U32(s + 0xA0);
                v.Ram.W32(s + 0xA0, (a0 & 0xFFFFFFDF) | 4);
                v.Ram.W16(s + 0x122, x);
            });
            Ext(vm, 0x11B, (v, s) => { int b = v.Pop(s); int a = v.Pop(s); v.Ram.W32(s + 0xB4, b); v.Ram.W32(s + 0xB0, a); }); // !0x38684
            // ---- animation
            Ext(vm, 0x7D, SetAnim);                                                                    // !0x3BF78 set_anim
            // ---- paths (+0x1C current node, +0x14 first node)
            Ext(vm, 0x74, (v, s) =>                                                                   // !0x3A5DC next path node (wraps to the first)
            {
                uint n = v.Ram.U32(v.Ram.U32(s + 0x1C));
                v.Ram.W32(s + 0x1C, n != 0 ? n : v.Ram.U32(s + 0x14));
            });
            Ext(vm, 0x1BB, (v, s) =>                                                                  // !0x3A85C player inside the x/z box of the path segment
            {
                uint n = v.Ram.U32(s + 0x1C), nx = v.Ram.U32(n);
                if (nx == 0) nx = v.Ram.U32(s + 0x14);
                int x0 = v.Ram.S32(n + 0x10), z1 = v.Ram.S32(n + 0x18), x1 = v.Ram.S32(nx + 0x10), z0 = v.Ram.S32(nx + 0x18);
                if (x1 < x0) (x0, x1) = (x1, x0);
                if (z1 < z0) (z0, z1) = (z1, z0);
                uint pl = v.ObjA;
                int px = v.Ram.S32(pl + 0x34), pz = v.Ram.S32(pl + 0x3C);
                v.Push(s, x0 <= px && px <= x1 && z0 <= pz && !(z1 < pz) ? 1 : 0);
            });
            // ---- objB / camera list order
            Ext(vm, 0x170, (v, s) => RunBefore(v, s, v.Ram.U32(ObjOps.GObjB)));                       // !0x3FF88
            Ext(vm, 0x171, (v, s) => RunBefore(v, s, v.Ram.U32(ObjOps.GObjB)));                       // !0x3FFB0 // uncertain: body not read (0x170's twin)
            // ---- game state
            Ext(vm, 0x86, (v, s) =>                                                                   // !0x42030 checkpoint: copy the save block !0x82420.. to !0x829A0
            {
                for (uint a = 0x80082420; a < 0x800829A0; a += 4) v.Ram.W32(a + 0x580, v.Ram.U32(a));
                v.Ram.W32(0x80082F00, 0x4000);
            });
            Ext(vm, 0x87, (v, s) =>                                                                   // !0x42080 (HP2 !0x47B1C) back to the checkpoint: restart the level
            {
                // P1.3 (p1hp2b): the checkpoint block !0x829A0.. is copied back and the request is the restart (HP1 5,
                // HP2 3; the VM keeps HP1's 5): the mode handler fades out (!0x2A2C8(1)) and re-enters the level mode,
                // which (HP1 !0x264F4 / HP2 !0x27E88) resets the level in memory instead of reading the WAD again.
                // PsxLevelFlow.Pending reports it as a load of the same level.
                PsxLevelFlow.RestoreCheckpoint(v);
                v.Ram.W32(MiscOps4.ModeRequest, 5);
                if (v.Ram.U32(0x800789CC) == 0) v.StartTransition(1);
            });
            Ext(vm, 0x18B, (v, s) =>                                                                  // !0x4EB6C -> !0x4E5DC reset the sound/HUD state block !0x788C0
            {
                v.Ram.Clear(0x800788C0, 0x44);
                v.Ram.W8(0x800788E3, 0x80); v.Ram.W8(0x800788E4, 0x80); v.Ram.W8(0x800788E5, 0x80);
                v.Ram.W16(0x800788EE, 0x1000); v.Ram.W16(0x800788EC, 0xF);
            });
            Ext(vm, 0x1FA, (v, s) =>                                                                  // !0x309BC setpanelgfx: HUD panel graphic pointers
            {
                int p = v.Pop(s) - v.Ram.S32(0x80079198);
                int k = v.Pop(s) >> 12;
                uint[] slots = { 0, 0x80079460, 0x80079464, 0x80079468, 0x8007946C, 0x80078300, 0x80078304, 0x80078308 };
                if (k >= 1 && k <= 7) v.Ram.W32(slots[k], p);
            });
            Ext(vm, 0x206, (v, s) =>                                                                  // !0x39090 hex number from a level text entry "#..."
            {
                v.FetchInline(s);
                v.Push(s, -1);   // Not the original (P1.1): the XSPL text table (!0x79184) is not loaded into the VM; "no number"
            });
        }

        /// <summary>!0x3C1A4: pos.x += v*sin(yaw), pos.z += v*cos(yaw) (64-bit product &gt;&gt; 12; v in world units per tick).</summary>
        static void MoveForward(StratVm v, uint s, int d)
        {
            int yaw = v.Ram.S32(s + 0x28) >> 12;
            v.Ram.W32(s + 0x34, v.Ram.S32(s + 0x34) + (int)((long)d * v.Sin(yaw) >> 12));
            v.Ram.W32(s + 0x3C, v.Ram.S32(s + 0x3C) + (int)((long)d * v.Sin(yaw + 0x400) >> 12));
        }

        static void RunBefore(StratVm v, uint s, uint o)
        {
            if (o == 0) { ObjOps.Retry(v, s); return; }
            v.Unlink(s);
            uint op = v.Ram.U32(o + 0x10);
            if (op != 0) v.Ram.W32(op + 0xC, s); else v.Ram.W32(v.ListHead, s);
            v.Ram.W32(s + 0xC, o); v.Ram.W32(s + 0x10, op);
            v.Ram.W32(o + 0x10, s);
        }

        /// <summary>!0x3BF78: anim pointer -> +0x138, speed 1.0, frame 0, playing (flag 8); vertex-animated anims set frame 0's vertices.</summary>
        static void SetAnim(StratVm v, uint s)
        {
            uint a = (uint)v.Pop(s);
            // P1.3 (p1spell): HP2 !0x412A8 stores the pointer before its null test, so set_anim(0) clears the anim there
            if (v.Game.Game == Psx.Formats.Strat.PsxGame.HP2) v.Ram.W32(s + F.Anim, a);
            if (a == 0) return;
            v.Ram.W32(s + F.Anim, a);
            v.Ram.W16(s + F.AnimSpeed, 0x1000);
            v.Ram.W32(s + F.AnimFrame, 0);
            v.Ram.W16(s + F.AnimFrac, 0);
            v.SetFlags(s, v.Flags(s) | 8);
            if (v.Ram.U32(a + 0x10) != 0) VertexAnim(v, v.Ram.U32(s + F.Model), a, 0);
        }

        /// <summary>
        /// !0x22B28: vertex animation on the model's s16 vertices (model +0x4C). Frame 0 copies w4 vertices; later frames
        /// add packed 4-bit x/y/z deltas scaled by the top nibble.
        /// </summary>
        public static void VertexAnim(StratVm v, uint model, uint anim, int frame)
        {
            if (model == 0) return;
            var r = v.Ram;
            uint n = r.U32(anim + 0x10);
            uint verts = r.U32(model + 0x4C);
            uint src = r.U32(r.U32(anim + 0x14) + (uint)(frame * 4));
            if (verts == 0 || src == 0) return;
            for (uint i = 0; i < n; i++)
            {
                uint d = verts + i * 8;
                if (frame == 0)
                {
                    uint q = src + i * 8;
                    r.W16(d, r.S16(q)); r.W16(d + 2, r.S16(q + 2)); r.W16(d + 4, r.S16(q + 4));
                }
                else
                {
                    uint w = r.U16(src + i * 2);
                    int sh = (int)(w >> 12);
                    r.W16(d, (short)(r.S16(d) + ((int)(w << 28) >> 28 << sh)));
                    r.W16(d + 2, (short)(r.S16(d + 2) + ((int)(w << 24) >> 28 << sh)));
                    r.W16(d + 4, (short)(r.S16(d + 4) + ((int)(w << 20) >> 28 << sh)));
                }
            }
        }
    }
}
