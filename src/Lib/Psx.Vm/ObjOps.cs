using System;
using F = Psx.Vm.StratField;

namespace Psx.Vm
{
    /// <summary>
    /// P1.1: strat variables (the address table !0x3C560 and the computed read !0x3C8F0), the object-reference
    /// variants of push/addr/pop (self, parent, objA..objE, refDC, refE0), object-reference setters, list
    /// reordering, spawn, triggers, switch and the debug declarations. HP1 handler addresses; the native globals are
    /// HP1 addresses (objA = !0x78A1C ...). // uncertain for HP2: its globals sit elsewhere and are not mapped yet.
    /// </summary>
    public static class ObjOps
    {
        // native object reference slots
        public const uint GObjA = 0x80078A1C, GObjD = 0x80078A24, GObjB = 0x80078A28, GObjE = 0x80078A2C, GObjC = 0x80078A30;

        public static void Register(StratVm vm)
        {
            var b = vm.Base;
            b[0x07] = (v, s, a) => ReadVar(v, s, s, a);                                         // !0x3DC60 push_var
            b[0x0B] = (v, s, a) => v.Push(s, VarAddr(v, s, s, a));                              // !0x3DC84 addr_var
            b[0x40] = (v, s, a) => PopTo(v, s, s, a);                                           // !0x3EC38 pop_var
            b[0x18] = (v, s, a) => v.Push(s, v.Ram.S32(v.Ram.U32(v.Ram.U32(s + F.Parent) + 8) + (uint)(a * 4))); // !0x3E960 push_parent_local
            b[0x19] = (v, s, a) => v.Push(s, v.Ram.U32(v.Ram.U32(s + F.Parent) + 8) + (uint)(a * 4));         // !0x3E98C addr_parent_local
            b[0x3E] = (v, s, a) => { int x = v.Pop(s); v.Ram.W32(v.Ram.U32(v.Ram.U32(s + F.Parent) + 8) + (uint)(a * 4), x); }; // !0x3EBCC pop_parent_local
            RefVarOps(vm, 0x1A, 0x1B, 0x3F, (v, s) => v.Ram.U32(s + F.Parent));               // parent  !0x3DCC4 / !0x3E91C / !0x3EBF8
            RefVarOps(vm, 0x1C, 0x1D, 0x37, (v, s) => v.Ram.U32(GObjA));                     // objA    !0x3E0AC / !0x3E0D8 / !0x3E068
            RefVarOps(vm, 0x1E, 0x1F, 0x38, (v, s) => v.Ram.U32(GObjB));                     // objB    !0x3DDE4 / !0x3DE10 / !0x3DDA0
            RefVarOps(vm, 0x20, 0x21, 0x39, (v, s) => v.Ram.U32(GObjC));                     // objC    !0x3DF44 / !0x3DF70 / !0x3DF00
            RefVarOps(vm, 0x22, 0x23, 0x3C, (v, s) => v.Ram.U32(s + F.RefE0));               // refE0   !0x3E15C / !0x3E184 / !0x3E11C
            RefVarOps(vm, 0x24, 0x25, 0x3A, (v, s) => v.Ram.U32(s + F.Child));               // refDC   !0x3DE94 / !0x3DEBC / !0x3DE54
            RefVarOps(vm, 0x26, 0x27, 0x3D, (v, s) => v.Ram.U32(GObjD));                     // objD    !0x3DD30 / !0x3DD5C / !0x3DCEC
            RefVarOps(vm, 0x28, 0x29, 0x3B, (v, s) => v.Ram.U32(GObjE));                     // objE    !0x3DFF8 / !0x3E024 / !0x3DFB4

            // debug declarations (print lists): n items, push_word (0x45) and string (0xE2) items carry one extra word
            b[0x02] = (v, s, a) => SkipDecl(v, s);                                              // !0x3EAE4
            b[0x03] = (v, s, a) => SkipDecl(v, s);                                              // !0x3EA3C (also advances the debug text y)
            b[0x0C] = (v, s, a) => TriggerSet(v, s);                                            // !0x3B8B4
            b[0x0D] = (v, s, a) => v.Ram.W32(v.Ram.U32(s + F.Triggers) + (uint)(a * 16), 0);    // !0x37C94 trigger_clear
            b[0x0E] = (v, s, a) => { uint t = v.Ram.U32(s + F.Triggers) + (uint)(a * 16); v.Ram.W32(t, v.Ram.U32(t) | 0x80000000); }; // !0x37CCC hold
            b[0x0F] = (v, s, a) => { uint t = v.Ram.U32(s + F.Triggers) + (uint)(a * 16); v.Ram.W32(t, v.Ram.U32(t) & 0x7FFFFFFF); }; // !0x37CA8 release
            b[0x17] = Switch;                                                                    // !0x3BE5C
            b[0x30] = (v, s, a) =>                                                               // !0x3B6D8 wait for objA, then a0 bit 0x4000
            {
                if (v.Ram.U32(GObjA) == 0) { Retry(v, s); return; }
                uint f = v.Ram.U32(s + F.FlagsA0);
                v.Ram.W32(s + F.FlagsA0, a != 0 ? f | 0x4000 : f & 0xFFFFBFFF);
            };

            Ext(vm, 0xB4, (v, s) => { v.Ram.W32(GObjA, s); v.SetFlags(s, v.Flags(s) | 0x800); }); // !0x3BF60 I am the player
            Ext(vm, 0xC6, (v, s) => v.Ram.W32(GObjB, s));                                        // !0x3BF08 I am the camera
            Ext(vm, 0xC7, (v, s) => v.Ram.W32(GObjC, s));                                        // !0x3BEF0
            Ext(vm, 0xE7, (v, s) => v.Ram.W32(GObjD, s));                                        // !0x3BF50
            Ext(vm, 0x109, (v, s) => v.Ram.W32(GObjE, s));                                       // !0x3BF24
            Ext(vm, 0xEB, (v, s) => RunAfter(v, s, v.Ram.U32(GObjD)));                           // !0x3E558
            Ext(vm, 0xEC, (v, s) => RunAfter(v, s, v.Ram.U32(GObjA)));                           // !0x3E5A8
            Ext(vm, 0xED, (v, s) => RunBefore(v, s, v.Ram.U32(GObjA)));                          // !0x3E5D0
            Ext(vm, 0xEE, (v, s) => RunBefore(v, s, v.Ram.U32(GObjD)));                          // !0x3E580
            Ext(vm, 0x126, (v, s) => { });                                                       // !0x37BE0 // uncertain: not read, treated as no-op
            Ext(vm, 0x127, (v, s) =>                                                             // !0x37BF8 restore the saved player
            {
                uint p = v.Ram.U32(0x80078A20);
                if (p != 0) { v.Ram.W32(GObjA, p); v.Ram.W32(GObjC, p); v.Ram.W32(0x80078A20, 0); }
            });

            // spawn family: 5 inline words {nargs, nlocals, ntriggers, w3, extra}, entry popped
            Ext(vm, 0xD9, (v, s) => SpawnOp(v, s, 1));                                           // !0x3E314 spawn child (runs next)
            // P1.3 round 7: the variants differ only in the link mode they store in the spawn descriptor (+0x14) before
            // !0x346B0: 0x93 (!0x3E2AC) 0 = list head, 0xD9 (!0x3E314) 1 = right after the spawner, 0x1E8 (!0x3E380) 2 =
            // list tail, 0x204 (!0x3E3EC) 4 = the light pool. Before, all four used mode 1: the player's zap (0x1E8) then
            // ran its hit handler (which clears its var 0x1A) before the hit block read it, so no ZapPushable block moved.
            Ext(vm, 0x93, (v, s) => SpawnOp(v, s, 0, setRefE0: true));                           // !0x3E2AC // uncertain: the +0xE0 store is not in the decompiled variant
            Ext(vm, 0x1E8, (v, s) => SpawnOp(v, s, 2));                                          // !0x3E380
            Ext(vm, 0x204, (v, s) => SpawnOp(v, s, 4));                                          // !0x3E3EC
        }

        static void Ext(StratVm vm, int op, ExtOp h)
        {
            if (op - Psx.Formats.Strat.Opcodes.ExtFirst < vm.Ext.Length) vm.Ext[op - Psx.Formats.Strat.Opcodes.ExtFirst] = h;
        }

        static void RefVarOps(StratVm vm, int push, int addr, int pop, Func<StratVm, uint, uint> target)
        {
            vm.Base[push] = (v, s, a) => ReadVar(v, s, target(v, s), a);
            vm.Base[addr] = (v, s, a) => v.Push(s, VarAddr(v, s, target(v, s), a));
            vm.Base[pop] = (v, s, a) => PopTo(v, s, target(v, s), a);
        }

        static void PopTo(StratVm v, uint s, uint target, int n)
        {
            int x = v.Pop(s);
            uint p = VarAddr(v, s, target, n);
            if (p != 0) v.Ram.W32(p, x);
        }

        /// <summary>Re-run this op next tick: pc -= 4 and yield (the "wait until the object exists" idiom).</summary>
        public static void Retry(StratVm v, uint s)
        {
            v.Ram.W32(s + F.Pc, v.Ram.U32(s + F.Pc) - 4);
            v.SetFlags(s, v.Flags(s) | F.FYield);
        }

        /// <summary>!0x3E4CC: moves strat s in the main list to just before <paramref name="o"/> (so it runs first).</summary>
        static void RunBefore(StratVm v, uint s, uint o)
        {
            if (o == 0) { Retry(v, s); return; }
            v.Unlink(s);
            uint op = v.Ram.U32(o + 0x10);
            if (op != 0) v.Ram.W32(op + 0xC, s); else v.Ram.W32(v.ListHead, s);
            v.Ram.W32(s + 0xC, o); v.Ram.W32(s + 0x10, op);
            v.Ram.W32(o + 0x10, s);
        }

        /// <summary>!0x3E458: moves strat s to just after <paramref name="o"/>.</summary>
        static void RunAfter(StratVm v, uint s, uint o)
        {
            if (o == 0) { Retry(v, s); return; }
            v.Unlink(s);
            uint on = v.Ram.U32(o + 0xC);
            v.Ram.W32(s + 0xC, on);
            if (on != 0) v.Ram.W32(on + 0x10, s);
            v.Ram.W32(s + 0x10, o);
            v.Ram.W32(o + 0xC, s);
        }

        static void SkipDecl(StratVm v, uint s)
        {
            uint n = v.FetchInline(s);
            for (uint i = 0; i < n; i++)
            {
                uint w = v.FetchInline(s) & 0xFFFF;
                if (w == 0x45 || w == 0xE2) v.FetchInline(s);
            }
        }

        static void TriggerSet(StratVm v, uint s)
        {
            uint pc = v.Ram.U32(s + F.Pc);
            int n = v.Ram.S32(pc);
            int idx = v.Ram.S32(pc + 4);
            uint npc = pc + 8;
            v.Ram.W32(s + F.Pc, npc);
            uint data = pc + 4 + (uint)(n * 4);
            uint t = v.Ram.U32(s + F.Triggers) + (uint)(idx * 16);
            uint type = v.Ram.U32(data);
            v.Ram.W32(t, type);
            v.Ram.W32(t + 4, v.Ram.U32(data + 4));
            v.Ram.W32(t + 8, npc + (uint)(v.Ram.S32(data + 8) * 4) - 4);
            v.Ram.W32(t + 12, v.Ram.U32(t + 4));
            if (type == 0x40) v.Ram.W32(t + 4, (v.Ram.U32(t + 4) - 1) >> 12);
            if (type == 0x10) v.Ram.W32(t + 4, (int)(v.NextRand() % 0x5A) + 2);
            if (type == 8) { v.Ram.W32(t + 12, 0); v.SetFlags(s, v.Flags(s) | 0x100); }
        }

        static void Switch(StratVm v, uint s, int a)
        {
            uint tbl = v.Ram.U32(s + F.Pc) + (uint)(a * 4);
            int val = v.Pop(s);
            int count = v.Ram.S32(tbl + 4);
            uint p = tbl + 8;
            for (; count != 0; count--)
            {
                uint w = v.Ram.U32(p), q = p + 4;
                int cv;
                if ((w & 0xFFFF) == 0x44) cv = (int)w >> 16;
                else { cv = v.Ram.S32(q); q = p + 8; }
                p = q + 4;
                if (val == cv)
                {
                    v.Ram.W32(s + F.Pc, v.Ram.U32(s + F.Pc) + (uint)(v.Ram.S32(q) * 4));
                    return;
                }
            }
        }

        /// <summary>
        /// !0x3E314 (op 0xD9) and relatives: pops the entry pc, reads 5 inline words (!0x3E230), spawns a strat at the
        /// spawner's rotation+position (+0x24..+0x40) with the spawner as parent, inserted right after the spawner.
        /// </summary>
        static void SpawnOp(StratVm v, uint s, short mode, bool setRefE0 = false)
        {
            uint entry = (uint)v.Pop(s);
            var d = new StratVm.SpawnDesc
            {
                Spawner = s, NArgs = (int)v.FetchInline(s), NLocals = (int)v.FetchInline(s), NTriggers = (int)v.FetchInline(s),
                W3 = (int)v.FetchInline(s), ExtraWords = (int)v.FetchInline(s), Mode = mode, B16 = 0x7F, B17 = 0, Link = true,
            };
            var pr = new int[8];
            for (int i = 0; i < 8; i++) pr[i] = v.Ram.S32(s + 0x24 + (uint)(i * 4));
            uint c = v.SpawnStrat(d, entry, pr);
            if (setRefE0) v.Ram.W32(s + F.RefE0, c);
        }

        // ------------------------------------------------------------------ variables
        /// <summary>!0x3C560: address of strat variable n of <paramref name="t"/> (0 when the var has no address).</summary>
        public static uint VarAddr(StratVm v, uint s, uint t, int n)
        {
            var r = v.Ram;
            switch (n)
            {
                case 1: return t + 0x34; case 2: return t + 0x38; case 3: return t + 0x3C;
                case 4: return t + 0x24; case 5: return t + 0x28; case 6: return t + 0x2C;
                case 7: return t + 0x54; case 8: return t + 0x58; case 9: return t + 0x5C;
                case 10: return t + 0x44; case 11: return t + 0x48; case 12: return t + 0x4C;
                case 0x12: return t + 0x134; case 0x1A: return t + 0xA4; case 0x1B: return t + 0x160; case 0x1C: return t + 0x15C;
                case 0x22: return r.U32(t + 0x1C) + 0x20; case 0x23: return r.U32(t + 0x1C) + 0x1C;
                case 0x24: return r.U32(t + 0x1C) + 0x10; case 0x25: return r.U32(t + 0x1C) + 0x14; case 0x26: return r.U32(t + 0x1C) + 0x18;
                case 0x2F: return r.U32(t + 0xE4); case 0x34: return r.U32(t + 0xE4) + 0x10; case 0x3D: return r.U32(t + 0xE4) + 0x28;
                case 0x3E: return 0x8007D2F0; case 0x55: return 0x8007B580; case 0x6F: return 0x80082980; case 0x70: return 0x80082430;
                case 0x71: return 0x800827FC; case 0x72: return 0x800827F8; case 0x73: return LevelReloc.BackdropRed; case 0x74: return LevelReloc.BackdropGreen;
                case 0x75: return LevelReloc.BackdropBlue; case 0x76: return LevelReloc.BackdropYaw; case 0x77: return t + 0x1C;
                case 0x7A: return 0x8007B52C; case 0x7B: return 0x8007B530; case 0x7C: return 0x8007B534; case 0x7D: return 0x8007D3F8;
                case 0x81: return t + 0xDC; case 0x82: return t + 0xD8; case 0x83: return GObjE;
                case 0x85: return t + 0x164; case 0x86: return t + 0x168; case 0x87: return 0x8007BA88; case 0x89: return 0x8007C6E4;
                case 0x92: EnsureBlend(v, t); return r.U32(t + 0x144) + 0x1C;
                case 0x9C: return 0x80082804; case 0x9D: return 0x800789B8; case 0xA0: return 0x8007B554; case 0xA1: return 0x8007BA74;
                case 0xA2: return 0x8007C844; case 0xA3: return 0x80082808; case 0xA4: return 0x8008280C; case 0xA5: return 0x80082810;
                case 0xA6: return 0x80082814; case 0xA7: return 0x8007B584;
                case 0xA8: return 0x80082808 + ((r.U32(0x8007B584) - 0x1000) >> 12) * 4;
                case 0xA9: return 0x800789C0; case 0xAA: return 0x8007C6A8;
                case 0xAF: return r.U8(0x80082422) == 9 ? 0x80082960 + (uint)r.U16(0x80082424) * 4 : 0;
            }
            CountVar(v, n);
            return 0;
        }

        /// <summary>!0x344AC: allocates the anim-blend state (+0x144) on first use.</summary>
        public static void EnsureBlend(StratVm v, uint t)
        {
            if (v.Ram.U32(t + 0x144) != 0) return;
            uint p = v.HeapAlloc(8);
            v.Ram.W32(t + 0x144, p);
            v.Ram.W16(p + 8, 0x1000); v.Ram.W32(p + 0xC, 0); v.Ram.W32(p + 0x10, 0); v.Ram.W16(p + 0x18, 0x1000); v.Ram.W32(p + 0x1C, 0);
        }

        static void CountVar(StratVm v, int n) => v.MissingVars[n] = v.MissingVars.TryGetValue(n, out long c) ? c + 1 : 1;

        /// <summary>
        /// !0x3C8F0: pushes strat variable n of <paramref name="t"/> onto s's stack. Bit tests push the raw masked bit
        /// (non-zero = true), as the native does. Unknown vars push nothing natively; here they push 0 and are counted.
        /// </summary>
        public static void ReadVar(StratVm v, uint s, uint t, int n)
        {
            var r = v.Ram;
            uint e4 = t != 0 ? r.U32(t + 0xE4) : 0, r1c = t != 0 ? r.U32(t + 0x1C) : 0;
            int x;
            switch (n)
            {
                case 0: x = 1; break;
                case 1: x = r.S32(t + 0x34); break; case 2: x = r.S32(t + 0x38); break; case 3: x = r.S32(t + 0x3C); break;
                case 4: x = r.S32(t + 0x24) & 0xFFFFFF; break; case 5: x = r.S32(t + 0x28) & 0xFFFFFF; break; case 6: x = r.S32(t + 0x2C) & 0xFFFFFF; break;
                case 7: x = r.S32(t + 0x54); break; case 8: x = r.S32(t + 0x58); break; case 9: x = r.S32(t + 0x5C); break;
                case 10: x = r.S32(t + 0x44) & 0xFFFFFF; break; case 11: x = r.S32(t + 0x48) & 0xFFFFFF; break; case 12: x = r.S32(t + 0x4C) & 0xFFFFFF; break;
                case 0xD: x = (int)(r.U32(t + 0x9C) & 8); break;
                case 0xE: x = (int)(r.U32(t + 0xA0) & 2); break;
                case 0xF: x = (int)(r.U32(t + 0x9C) & 0x400000); break;
                case 0x10: x = (int)(r.U32(t + 0x9C) & 0x800000); break;
                case 0x12: x = r.S32(t + 0x134); break;
                case 0x13: case 0x15: x = r.S16(t + 0xD2); break;
                case 0x14: x = r.S16(t + 0xD0); break;   // !0x3C8F0 case 0x14 // uncertain: body not printed by the decompiler; scale x assumed
                case 0x16: x = r.S16(t + 0xD4); break;
                case 0x17: x = (r.U32(t + 0xA0) & 0x18000) == 0x18000 ? 1 : (r.U32(s + 0xA0) & 0x880) == 0x880 ? 1 : 0; break;
                case 0x19: x = (r.U32(t + 0xA0) & 0x8800) == 0 ? 1 : 0; break;
                case 0x1A: x = r.S32(t + 0xA4); break; case 0x1B: x = r.S32(t + 0x160); break; case 0x1C: x = r.S32(t + 0x15C); break;
                case 0x1D: x = r.S32(t + 0x13C) * 0x1000 + r.U16(t + 0x142); break;
                case 0x1E: x = r.S32(t + 0x138); break;
                case 0x1F: x = r.U32(t + 0x138) == 0 ? 0 : r.S32(r.U32(t + 0x138) + 8) << 12; break;
                case 0x20: x = r1c == 0 || r.U32(r1c + 4) == 0 ? 1 : 0; break;
                case 0x21: x = r1c == 0 || r.U32(r1c) == 0 ? 1 : 0; break;
                case 0x22: x = r.S32(r1c + 0x20); break; case 0x23: x = r.S32(r1c + 0x1C); break; case 0x24: x = r.S32(r1c + 0x10); break;
                case 0x25: x = r.S32(r1c + 0x14); break; case 0x26: x = r.S32(r1c + 0x18); break;
                case 0x27: x = r.S16(r1c + 8) << 12; break; case 0x28: x = r.S16(r1c + 10) << 12; break; case 0x29: x = r.S16(r1c + 12) << 12; break;
                case 0x2A: x = Angle(v, r.U32(s + 0x1C) + 0x10, t + 0x34); break;
                case 0x2B: x = Dist3(v, t + 0x34, r.U32(s + 0x1C) + 0x10); break;
                case 0x2C: x = Dist2(v, t + 0x34, r.U32(s + 0x1C) + 0x10); break;
                case 0x2D: x = DistSq3(v, t + 0x34, r.U32(s + 0x1C) + 0x10); break;
                case 0x2E: x = DistSq2(v, t + 0x34, r.U32(s + 0x1C) + 0x10); break;
                case 0x2F: x = r.S32(e4); break;
                case 0x30: x = (r.U8(e4 + 4) & 0xF) << 12; break;
                case 0x31: x = r.S32(e4 + 0x20); break;
                case 0x32: x = (r.U8(e4 + 5) & 0xF) << 12; break;
                case 0x33: x = r.S16(e4 + 0x24) << 12; break;
                case 0x34: x = r.S32(e4 + 0x10); break;
                case 0x35: x = r.S16(t + 0x122); break;
                case 0x36: x = r.U8(t + 0x154) << 12; break;
                case 0x37: x = 0; break;
                case 0x38: x = r.S32(e4 + 0x14); break;
                case 0x39: x = (r.U8(e4 + 0x1C) & 0xF) << 12; break;
                case 0x3A: x = r.S32(e4 + 0x18); break;
                case 0x3B: x = (r.U8(e4 + 0x1D) & 0xF) << 12; break;
                case 0x3C: x = (r.U8(e4 + 0x1E) & 0xF) << 12; break;
                case 0x3D: x = r.S32(e4 + 0x28); break;
                case 0x3E: x = r.S32(0x8007D2F4); break;
                case 0x3F: x = r.S32(0x80078E10); break; case 0x40: x = r.S32(0x80078E04); break; case 0x41: x = r.S32(0x80078E08); break;
                case 0x42: x = Stick(r.S32(0x80078DF4)); break;          // pad analog axis (see PsxPad)
                case 0x43: x = Stick(r.S32(0x80078DF0)); break;
                case 0x44: { int m = r.S32(0x80078DB0); x = m < 0x2D ? 0 : m > 0x7D ? 0x1000 : (m - 0x20) * 0x28; } break;
                case 0x45: x = r.S16(0x80078DD8) << 12; break;
                case 0x46: x = ((r.S16(0x80078D8C) + r.S16(0x80078DD8)) & 0xFFF) << 12; break;
                case 0x47: x = r.S32(0x80078DE4) << 12; break;
                case 0x48: x = r.S32(0x80078E28); break; case 0x49: x = r.S32(0x80078DE0); break;
                case 0x4A: x = Angle(v, t + 0x34, s + 0x34); break;
                case 0x4B: x = Dist3(v, t + 0x34, s + 0x34); break;
                case 0x4C: x = Dist2(v, t + 0x34, s + 0x34); break;
                case 0x4D: x = DistSq3(v, t + 0x34, s + 0x34); break;
                case 0x4E: x = DistSq2(v, t + 0x34, s + 0x34); break;
                case 0x4F: x = r.S32(0x8007C7EC) << 12; break;
                case 0x50: x = r.U16(r.U32(0x80078AE0) + 8) << 12; break;   // map header +8: strat pool size
                case 0x51: x = r.S32(t + 0x124); break; case 0x52: x = r.S32(t + 0x128); break; case 0x53: x = r.S32(t + 0x12C); break;
                case 0x54: x = r.S32(GObjA); break;
                case 0x55: x = r.S32(0x8007B580); break;
                case 0x56: x = r.U16(r.U32(0x80078AE0) + 10) << 12; break;
                case 0x57: x = r.U8(0x80082421) << 12; break; case 0x58: x = r.U8(0x80082422) << 12; break;
                case 0x59: x = r.U16(0x80082424) << 12; break; case 0x5A: x = r.U8(0x80082423) << 12; break;
                case 0x5B: x = r.U8(0x80082426) << 12; break; case 0x5C: x = r.U8(0x80082427) << 12; break;
                case 0x5D: x = r.U8(0x80082428) << 12; break; case 0x5E: x = r.U8(0x80082429) << 12; break;
                case 0x5F: case 0x60: case 0x61: case 0x62:
                    x = v.Host is IPsxCollision c0 ? c0.GroundQuery(v, t, n) : GroundSlopeOn ? GroundSlopeCached(v, t, n) : 0; break;   // !0x45BC8 ground probe
                case 0x63: x = r.S32(0x80077620) << 12; break;
                case 0x64: x = r.U32(s + 0x14) != 0 ? 0x1000 : 0; break;
                case 0x65: x = r.U32(StratVm.TransitionDone) == 0 ? 0x1000 : 0; break;   // !0x28734 == 0: a screen transition (!0x2A2C8) is running (P1.3 p1next: was a constant 0x1000, which kept every door shut)
                case 0x66: x = r.U16(0x8007C040); break; case 0x67: x = r.U16(0x8007C690); break;
                case 0x68: x = r.U16(0x8007C040) != 0 && r.U16(0x8007C690) != 0 ? 1 : 0; break;
                case 0x69: x = (int)(r.U32(t + 0xA0) & 0x1000000); break;
                case 0x6A: x = (int)(r.U32(t + 0xA0) & 0x2000000); break;
                case 0x6B: x = r.S16(t + 0x130); break;
                case 0x6C: x = r.S16(t + 0x132) << 12; break;
                case 0x6D: x = Pitch(v, t + 0x34, r.U32(s + 0x1C) + 0x10); break;
                // P1.3 round 9: !0x3C8F0 case 0x6E, the zone id byte of the strat's cell (!0x7B5FC, x >> 12 + width * (z >> 12)).
                // HP1 T1L4M002's MirrorCutscene waits until the player's equals its own; as a constant 0 the mirror scene
                // ended the level 469 ticks after any entry. Levels without portals (no grid) give 0.
                case 0x6E: x = (v.Visibility != null ? v.Visibility.ZoneIdAt(r.S32(t + 0x34), r.S32(t + 0x3C)) : 0) << 12; break;
                case 0x6F: x = r.S32(0x80082980); break; case 0x70: x = r.U16(0x80082430); break;
                case 0x71: x = r.S32(0x800827FC); break; case 0x72: x = r.S32(0x800827F8); break;
                case 0x73: x = r.S32(LevelReloc.BackdropRed); break; case 0x74: x = r.S32(LevelReloc.BackdropGreen); break;
                case 0x75: x = r.S32(LevelReloc.BackdropBlue); break; case 0x76: x = r.S32(LevelReloc.BackdropYaw); break;
                case 0x77: x = r.S32(t + 0x1C); break;
                case 0x78: x = r.S32(0x8007CCD0); break; case 0x79: x = r.S32(0x8007CCD0) << 12; break;
                case 0x7A: x = r.S32(0x8007B52C); break; case 0x7B: x = r.S32(0x8007B530); break; case 0x7C: x = r.S32(0x8007B534); break;
                case 0x7D: x = r.S32(0x8007D3F8); break;
                case 0x7E: x = GameOps.FlagByteCopy(v) << 12; break;
                case 0x7F: x = GameOps.FlagBitCopy(v) << 12; break;
                case 0x80: x = 0; break;
                case 0x81: x = r.S32(t + 0xDC); break; case 0x82: x = r.S32(t + 0xD8); break; case 0x83: x = r.S32(GObjE); break;
                case 0x84: x = r.S32(t + 0xE0); break; case 0x85: x = r.S32(t + 0x164); break; case 0x86: x = r.S32(t + 0x168); break;
                case 0x87: x = r.S32(0x8007BA88); break;
                case 0x88: x = v.Text.Var88(); break;   // dialogue box / speech stream state (P1.2: PsxTextSystem.Var88)
                case 0x89: x = r.S32(0x8007C6E4); break;
                case 0x8A: x = (int)(r.U32(t + 0x9C) & 0x4000); break;
                case 0x8B: EnsureBlend(v, t); x = r.S32(r.U32(t + 0x144) + 4) * 0x1000 + r.U16(r.U32(t + 0x144) + 10); break;
                case 0x8C: EnsureBlend(v, t); x = r.S32(r.U32(t + 0x144)); break;
                case 0x8D: EnsureBlend(v, t); { uint a = r.U32(r.U32(t + 0x144)); x = a == 0 ? 0 : r.S32(a + 8) << 12; } break;
                case 0x8E: x = (int)(r.U32(t + 0x9C) & 0x10000); break;
                case 0x8F: EnsureBlend(v, t); x = r.S32(r.U32(t + 0x144) + 0x14) * 0x1000 + r.U16(r.U32(t + 0x144) + 0x1A); break;
                case 0x90: EnsureBlend(v, t); x = r.S32(r.U32(t + 0x144) + 0x10); break;
                case 0x91: EnsureBlend(v, t); { uint a = r.U32(r.U32(t + 0x144) + 0x10); x = a == 0 ? 0 : r.S32(a + 8) << 12; } break;
                case 0x92: EnsureBlend(v, t); x = r.S32(r.U32(t + 0x144) + 0x1C); break;
                case 0x93: x = SignedAngle(r.U32(t + 0x24)); break;
                case 0x94: x = SignedAngle(r.U32(t + 0x28)); break;
                case 0x95: x = SignedAngle(r.U32(t + 0x2C)); break;
                case 0x96: x = v.Sin(r.S32(t + 0x28) >> 12) * v.Sin((-r.S32(t + 0x24) >> 12) + 0x400) >> 12; break;
                case 0x97: x = v.Sin(-r.S32(t + 0x24) >> 12); break;
                case 0x98: x = v.Sin((r.S32(t + 0x28) >> 12) + 0x400) * v.Sin((-r.S32(t + 0x24) >> 12) + 0x400) >> 12; break;
                case 0x99: { x = 0; uint p = r.U32(s + 0x14); int g = 0; while (p != 0 && g++ < 10000) { x += 0x1000; p = r.U32(p); } } break;
                case 0x9A: x = r.S32(GObjA); break; case 0x9B: x = r.S32(GObjB); break;
                case 0x9C: x = r.S32(0x80082804); break; case 0x9D: x = r.S32(0x800789B8); break;
                case 0x9E: x = Pitch(v, t + 0x34, s + 0x34); break;
                case 0x9F: x = (int)(r.U32(0x8007A4AC) + r.U16(e4 + 8) * 0x16Cu); break;   // !0x3D9F4: the strat of the map record's link index (P1.3 round 6)
                case 0xA0: x = r.S32(0x8007B554); break; case 0xA1: x = r.S32(0x8007BA74); break; case 0xA2: x = r.S32(0x8007C844); break;
                case 0xA3: x = r.S32(0x80082808); break; case 0xA4: x = r.S32(0x8008280C); break; case 0xA5: x = r.S32(0x80082810); break;
                case 0xA6: x = r.S32(0x80082814); break; case 0xA7: x = r.S32(0x8007B584); break;
                case 0xA8: x = r.S32(0x80082808 + ((r.U32(0x8007B584) - 0x1000) >> 12) * 4); break;
                case 0xA9: x = r.S32(0x800789C0); break; case 0xAA: x = r.S32(0x8007C6A8); break;
                case 0xAB: x = r.S16(0x80078EAC); break;
                case 0xAC: x = r.S8(0x80082473) << 12; break;
                case 0xAD: { x = 0; uint p = r.U32(s + 0x14), end = r.U32(s + 0x1C); int g = 0; while (p != end && p != 0 && g++ < 10000) { x += 0x1000; p = r.U32(p); } } break;
                case 0xAE: x = r.U32(0x800789AC) != 0 || r.U8(0x8007C0E8) != 0 ? 1 : 0; break;
                case 0xAF: x = r.U8(0x80082422) == 9 ? r.S32(0x80082964 + (uint)(r.U16(0x80082424) - 1) * 4) : 0; break;
                case 0xB0: x = r.U8(0x80082990); break; case 0xB1: x = r.U8(0x80082991); break;
                // P1.3 (p1next): HP2-only vars of !0x41C28 (HP2)
                case 0xB3: x = (r.S32(0x80078728) - 0x100) * 0x200; break;   // HP2 !0x7E068: text position x, centred
                case 0xB4: x = (r.S32(0x8007872C) - 0x80) * 0x200; break;    // HP2 !0x7E06C: text position y, centred
                case 0xB5: x = (int)(v.NextRand() & 0x1000); break;          // HP2 !0x62B6C rand() & 0x1000: a coin flip // uncertain: the VM's rand stream (BIOS LCG) stands in for HP2's own LCG !0x8B908
                case 0xB2: x = r.S32(0x8007F714); CountVar(v, n); break;   // HP2 !0x7F714 // Not the original: the writer (!0x2C7C8 / !0x2E050 / switch !0x2E7B4) is not ported; reads 0
                default: CountVar(v, n); x = 0; break;
            }
            v.Push(s, x);
        }

        static int SignedAngle(uint a) => (int)((a & 0xFFFFFF) - (a & 0x800000) * 2);

        static int Stick(int raw)
        {
            if (raw < 1)
            {
                if (raw < -0xB00) return raw < -0x1FA4 ? -0x1000 : (raw + 0x800 >> 1) + (raw + 0x800 >> 3);
                return 0;
            }
            if (raw < 0xB01) return 0;
            return raw > 0x1FA4 ? 0x1000 : (raw - 0x800 >> 1) + (raw - 0x800 >> 3);
        }

        /// <summary>
        /// P1.3 (p1hp2c) !0x45BC8 (HP2 the same shape), read through vars 0x5F..0x62 (!0x3C8F0): the slope of the floor
        /// the strat stands on, from the floor face move_collide recorded in the collision record (+0xE4: +6 bit 1 world
        /// face = chunk +0xC / face +0xE, bit 2 object face = strat index +8 / face +0xA). The face's normal bytes (+2/+3/+4,
        /// each b * 32 + b / 4) turned by the chunk's yaw (chunk record +2) relative to the strat's yaw give 0x5F (slope
        /// along the heading, !0x7B53C), 0x60 (across, !0x7C790), 0x61 (the downhill direction, !0x7BA78 &lt;&lt; 12) and 0x62
        /// (the steepness: acos of the normal's y through the sine table, !0x45ED8, &lt;&lt; 12). No floor face: all 0.
        /// Before this the vars read 0 always (the HP2 flying car's pitch follows 0x61/0x62).
        /// </summary>
        /// <summary>
        /// P1.3 (p1hp2d): switched on. Checked again against HP2 !0x4B6E8 and the var reader !0x41C28 (cases 0x5F..0x62, the
        /// same values; plus the per-tick cache, <see cref="GroundSlopeCached"/>). The Floo player's downhill push (T1L2M006
        /// block EF278 +0xB60) is bytecode; the slide bot now counter-steers the drift and holds the chute. False only to
        /// compare with runs from before (psxvm SLOPEON=0).
        /// </summary>
        public static bool GroundSlopeOn = true;

        public static int GroundSlope(StratVm v, uint t, int n)
        {
            var r = v.Ram;
            int nx = 0, ny = 0, nz = 0, ang = 0;
            bool any = false;
            uint e4 = r.U32(t + 0xE4);
            if ((r.U32(t + 0xA0) & 2) != 0 && e4 != 0 && (r.U16(e4 + 6) & 3) != 0)
            {
                uint hdr = r.U32(0x80078AE0);
                static int N(byte b) { int w = (sbyte)b << 24; return (w >> 0x13) + (w >> 0x1A); }
                if ((r.U16(e4 + 6) & 1) == 0)
                {
                    uint st = r.U32(0x8007A4AC) + (uint)r.U16(e4 + 8) * StratVm.StructStride;
                    uint model = (r.U32(st + 0xA0) & 0x20) == 0 ? 0 : r.U32(st + 0xC8);
                    if (model != 0)
                    {
                        uint face = (uint)r.U16(e4 + 10) * 0x20 + r.U32(model + 100);
                        nx = N(r.U8(face + 2)); ny = N(r.U8(face + 3)); nz = N(r.U8(face + 4));
                        ang = (r.S16((uint)r.U16(e4 + 8) * 0x18 + r.U32(hdr + 0x3C) + 2) + 0x800) & 0xFFF;
                    }
                    any = true;
                }
                else
                {
                    int chunk = r.S16(e4 + 0xC);
                    uint model = (uint)(r.S32(r.U32(hdr + 0x4C) + (uint)(chunk * 4)) * 0x68) + r.U32(0x80078AE8);
                    uint face = (uint)r.U16(e4 + 0xE) * 0x20 + r.U32(model + 100);
                    nx = N(r.U8(face + 2)); ny = N(r.U8(face + 3)); nz = N(r.U8(face + 4));
                    ang = (short)r.U16((uint)(chunk * 0x18) + r.U32(hdr + 0x3C) + 2);
                    any = true;
                }
            }
            if (!any) { v.SlopeCache = new int[4]; return 0; }
            int d = (short)ang - (r.S32(t + 0x28) >> 12);
            int sn = v.Sin(d), cs = v.Sin(d + 0x400);
            v.SlopeCache = new[]
            {
                -(nz * sn + nx * cs) >> 12,                       // 0x5F !0x7B53C (!0x5FC78 rsin, !0x5FBD8 rcos)
                nz * cs - nx * sn >> 12,                          // 0x60 !0x7C790
                ((Ratan2(v, nx, nz) + (short)ang) & 0xFFF) << 12, // 0x61 !0x7BA78 << 12
                Acos(v, ny) << 12,                                // 0x62
            };
            return v.SlopeCache[n - 0x5F];
        }

        /// <summary>
        /// P1.3 (p1hp2d): the var reader (HP1 !0x3C8F0 / HP2 !0x41C28 cases 0x5F..0x62) runs the slope function only when
        /// the strat differs from the one it last ran for (HP2 !0x7DB28); the strat loop (HP2 !0x3AC28) clears that cell
        /// once per tick. So all reads of one strat in one tick see the slope of its first read (a move in between does not
        /// refresh it). <see cref="StratVm.SlopeStrat"/> is that cell (cleared in TickAll).
        /// </summary>
        public static int GroundSlopeCached(StratVm v, uint t, int n)
        {
            if (v.SlopeStrat != t || v.SlopeCache == null) { v.SlopeStrat = t; return GroundSlope(v, t, n); }
            return v.SlopeCache[n - 0x5F];
        }

        /// <summary>!0x45ED8: the angle whose cosine is c (4096 = 1), by a walk of the sine table.</summary>
        static int Acos(StratVm v, int c)
        {
            if (c >= 0xFFF) return 0;
            if (c >= 0)
            {
                for (int k = 0; k <= 0x3FF; k++)
                    if (v.Sin(k) > c) return (0x1400 - k) & 0xFFF;
                return 0;
            }
            for (int k = 0x800; k < 0xC00; k++)
                if (v.Sin(k) < c) return (0x1400 - k) & 0xFFF;
            return 0;
        }

        /// <summary>!0x5D734 ratan2(y, x): 4096-step angle from the atan table at !0x6FE14.</summary>
        public static int Ratan2(StratVm v, int y, int x)
        {
            bool nx = x < 0, ny = y < 0;
            if (nx) x = -x;
            if (ny) y = -y;
            if (x == 0 && y == 0) return 0;
            int r;
            if (y < x)
            {
                int q = (y & 0x7FE00000) == 0 ? (y << 10) / x : y / (x >> 10);
                r = v.Ram.S16(0x8006FE14 + (uint)(q * 2));
            }
            else
            {
                int q = (x & 0x7FE00000) == 0 ? (x << 10) / y : x / (y >> 10);
                r = 0x400 - v.Ram.S16(0x8006FE14 + (uint)(q * 2));
            }
            if (nx) r = 0x800 - r;
            if (ny) r = -r;
            return r;
        }

        /// <summary>!0x4547C: heading from b to a (ratan2(dx, dz) &amp; 0xFFF, 20.12).</summary>
        public static int Angle(StratVm v, uint a, uint b)
            => (Ratan2(v, v.Ram.S32(a) - v.Ram.S32(b), v.Ram.S32(a + 8) - v.Ram.S32(b + 8)) & 0xFFF) << 12;

        /// <summary>!0x4534C: GTE SQR of the 16-bit-truncated (d &gt;&gt; 6) components, summed (3D).</summary>
        public static int DistSq3(StratVm v, uint a, uint b)
        {
            int dx = (short)(v.Ram.S32(a) - v.Ram.S32(b) >> 6), dy = (short)(v.Ram.S32(a + 4) - v.Ram.S32(b + 4) >> 6), dz = (short)(v.Ram.S32(a + 8) - v.Ram.S32(b + 8) >> 6);
            return dx * dx + dy * dy + dz * dz;
        }
        public static int DistSq2(StratVm v, uint a, uint b)
        {
            int dx = (short)(v.Ram.S32(a) - v.Ram.S32(b) >> 6), dz = (short)(v.Ram.S32(a + 8) - v.Ram.S32(b + 8) >> 6);
            return dx * dx + dz * dz;
        }
        /// <summary>!0x452CC / !0x453C4: SquareRoot12 (!0x5DA54) of the above = sqrt(x) * 64, i.e. the distance in world units. // uncertain: float sqrt instead of the table method (rounding may differ by 1).</summary>
        public static int Dist3(StratVm v, uint a, uint b) => Sqrt12(DistSq3(v, a, b));
        public static int Dist2(StratVm v, uint a, uint b) => Sqrt12(DistSq2(v, a, b));
        public static int Sqrt12(int x) => x <= 0 ? 0 : (int)(System.Math.Sqrt((uint)x) * 64);
        public static int Isqrt(int x) => x <= 0 ? 0 : (int)Math.Sqrt((uint)x);

        /// <summary>!0x454CC: pitch angle from b to a: ratan2(dy, horizontal distance).</summary>
        static int Pitch(StratVm v, uint a, uint b)
        {
            YawPitch(v, a, b, out _, out int p);
            return p;
        }

        /// <summary>
        /// !0x45548: heading and pitch from b to a. The horizontal length comes from the GTE SQR with sf = 1 (!0x5FAB8:
        /// inputs truncated to s16, squares &gt;&gt; 12) and SquareRoot0, i.e. |d|/64, as the native computes it.
        /// </summary>
        public static void YawPitch(StratVm v, uint a, uint b, out int yaw, out int pitch)
        {
            int dx = v.Ram.S32(a) - v.Ram.S32(b), dy = v.Ram.S32(a + 4) - v.Ram.S32(b + 4), dz = v.Ram.S32(a + 8) - v.Ram.S32(b + 8);
            int sx = (short)dx, sz = (short)dz;
            int h = Sqrt12((sx * sx >> 12) + (sz * sz >> 12));
            yaw = (Ratan2(v, dx, dz) & 0xFFF) << 12;
            pitch = (Ratan2(v, dy, h) & 0xFFF) << 12;
        }
    }

    /// <summary>Optional collision/ground services (the native mover !0x42CC8 and ground probe !0x45BC8).</summary>
    public interface IPsxCollision
    {
        int GroundQuery(StratVm vm, uint s, int var);
    }
}
