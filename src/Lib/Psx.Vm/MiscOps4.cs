using F = Psx.Vm.StratField;

namespace Psx.Vm
{
    /// <summary>P1.1: opcode handlers, fourth group (the rest of the HP1 castle hub worklist).</summary>
    public static class MiscOps4
    {
        /// <summary>Game-mode request word (!0x78ADC) set by the level-change / game-over ops: 10 / 7 / 0xB level change (op 0x201), 2 game over (0xBE), 6 / 0 transitions.</summary>
        public const uint ModeRequest = 0x80078ADC;

        static void Ext(StratVm vm, int op, ExtOp h)
        {
            if (op - Psx.Formats.Strat.Opcodes.ExtFirst < vm.Ext.Length) vm.Ext[op - Psx.Formats.Strat.Opcodes.ExtFirst] = h;
        }

        static ExtOp PopN(int n) => (v, s) => { for (int i = 0; i < n; i++) v.Pop(s); };

        /// <summary>The turn-toward step of !0x3A0C0 and friends: rotation word += clamp(wrapped(target - cur), max).</summary>
        static void Turn(StratVm v, uint s, uint field, int d, uint max)
        {
            if (0x7FF000 < d) d -= 0x1000000;
            if (d < -0x7FF000) d += 0x1000000;
            uint m = (uint)(d < 0 ? -d : d);
            if (max < m) m = max;
            v.Ram.W32(s + field, (v.Ram.S32(s + field) + (d < 1 ? -(int)m : (int)m)) & 0xFFFFFF);
        }

        static int Angle(StratVm v, int ax, int az, int bx, int bz) => (ObjOps.Ratan2(v, ax - bx, az - bz) & 0xFFF) << 12;

        /// <summary>!0x3BFF0: pos += R(rot) * (x, y, z).</summary>
        static void MoveLocal(StratVm v, uint s, int x, int y, int z)
        {
            v.UpdateMatrix(s);
            uint m = s + 0x64;
            int M(int i) => v.Ram.S16(m + (uint)(i * 2));
            v.Ram.W32(s + 0x34, v.Ram.S32(s + 0x34) + (M(0) * x + M(1) * y + M(2) * z >> 12));
            v.Ram.W32(s + 0x38, v.Ram.S32(s + 0x38) + (M(3) * x + M(4) * y + M(5) * z >> 12));
            v.Ram.W32(s + 0x3C, v.Ram.S32(s + 0x3C) + (M(6) * x + M(7) * y + M(8) * z >> 12));
        }

        /// <summary>
        /// !0x3A6A4 (HP2 !0x3FA44): walk the path from +0x1C looking for the node pair whose x/z box holds (x, z); push
        /// 1.0 / 0. The nodes are boxes in pairs (0-1, 2-3, ..): after a miss the cursor moves on two nodes (to the
        /// pair's second node's next), not one (P1.3 p1hp2c: stepping one made the gaps between the boxes count too, e.g.
        /// HP2 T1L2M009's DisableSpells, whose pairs are the four pressure pads, disabled spells almost everywhere).
        /// </summary>
        static void FindSegment(StratVm v, uint s, int x, int z)
        {
            var r = v.Ram;
            uint start = r.U32(s + 0x1C);
            int g = 0;
            do
            {
                uint n = r.U32(s + 0x1C), nx = r.U32(n);
                if (nx == 0) nx = r.U32(s + 0x14);
                int x0 = r.S32(n + 0x10), z0 = r.S32(n + 0x18), x1 = r.S32(nx + 0x10), z1 = r.S32(nx + 0x18);
                if (x1 < x0) (x0, x1) = (x1, x0);
                if (z1 < z0) (z0, z1) = (z1, z0);
                if (x0 <= x && x <= x1 && z0 <= z && z <= z1) { v.Push(s, 0x1000); return; }
                uint n2 = r.U32(nx);
                v.Ram.W32(s + 0x1C, n2 != 0 ? n2 : r.U32(s + 0x14));
            } while (r.U32(s + 0x1C) != start && g++ < 10000);
            v.Push(s, 0);
        }

        /// <summary>
        /// !0x3F134 / !0x3F2B8: the map's switchable chunk records (T14, 24 bytes: cell x, y, cell z, state A, state B,
        /// pointer into the chunk-model table) for the strat's grid cell: write state B (0x10E) or A (0x10F) into the
        /// chunk-model slot, i.e. swap that chunk's world model (doors, gates). // Not the original (P1.1): the
        /// vertex-colour table swap done with flag 0x10000000 is not ported; the record pointer is resolved from the
        /// on-disc offset (+ chunk-model table) instead of the loader-relocated word.
        /// </summary>
        static void SwapChunk(StratVm v, uint s, bool stateB)
        {
            var mp = v.Level?.Map;
            if (mp == null || mp.T14 < 0) return;
            var r = v.Ram;
            int cx = r.S32(s + 0x34) >> 12, cz = r.S32(s + 0x3C) >> 12;
            uint cm = v.AddrOfWadOffset(mp.ChunkModel);
            for (int i = 0; i < mp.N6b; i++)
            {
                uint rec = v.AddrOfWadOffset(mp.T14 + i * 24);
                if (r.S32(rec) != cx || r.S32(rec + 8) != cz) continue;
                uint p = r.U32(rec + 20);
                if (p < 0x80000000u) p += cm;   // not relocated in the VM copy
                if (p == 0) continue;
                r.W32(p, r.U32(rec + (uint)(stateB ? 16 : 12)));
            }
        }

        public static void Register(StratVm vm)
        {
            // ---- sound / streams (no SPU in the VM: the owner's rule for test runs, and the SPU is not modelled)
            Ext(vm, 0xD0, PopN(1));                                                                  // !0x389EC play sound // Not the original: no SPU
            Ext(vm, 0x9A, PopN(1));                                                                  // !0x39120 looping sound // Not the original: no SPU
            Ext(vm, 0x98, PopN(1));                                                                  // !0x3873C stop channel // Not the original: no SPU
            Ext(vm, 0xE5, PopN(2));                                                                  // !0x385DC channel pitch // Not the original: no SPU
            Ext(vm, 0xE1, PopN(2));                                                                  // !0x386B4 channel volume // Not the original: no SPU
            Ext(vm, 0x1E0, PopN(1));                                                                 // !0x52D54 start a speech stream // Not the original (P1.1): streams not played; var 0x88 reports idle
            Ext(vm, 0x107, (v, s) => v.FetchInline(s));                                              // !0x52DB4 start a stream (inline id) // Not the original (P1.1): streams not played
            Ext(vm, 0x164, (v, s) => { });                                                           // !0x4F86C release the strat's light instances // Not the original: object lighting not modelled
            // ---- HUD text (drawn by the native 2D layer; not modelled in the VM)
            Ext(vm, 0x202, (v, s) => { v.Pop(s); v.Pop(s); v.Pop(s); v.Ram.W32(0x80078728, 0); v.Ram.W32(0x8007872C, 0); }); // !0x40AE0 project a world point -> text position // Not the original: projection not modelled
            Ext(vm, 0x1B3, (v, s) => v.FetchInline(s));                                              // !0x40750 draw text id (inline) centred // Not the original (P1.1): HUD text not drawn
            Ext(vm, 0x1E1, PopN(1));                                                                 // !0x407D0 draw text id centred // Not the original: HUD text not drawn
            Ext(vm, 0x1EE, (v, s) => v.FetchInline(s));                                              // !0x40858 draw text id (inline) // Not the original: HUD text not drawn
            Ext(vm, 0x1B4, (v, s) => { int y = v.Pop(s), x = v.Pop(s); v.Ram.W32(0x8007872C, (y >> 12) + 0x80); v.Ram.W32(0x80078728, (x >> 12) + 0x100); }); // !0x40A18 text position
            Ext(vm, 0x1B2, (v, s) => { v.Pop(s); v.Push(s, 0); });                                   // !0x405EC "$nn" number from a level text entry // Not the original (P1.1): XSPL table not loaded; 0
            Ext(vm, 0x152, PopN(3));                                                                 // !0x420D4 -> !0x1E0E0 screen-effect slot (4 slots !0x7C6F4) // Not the original: effect not drawn
            Ext(vm, 0x1AA, PopN(6));                                                                 // !0x4F77C light the strat from a point light // Not the original: object lighting not modelled
            Ext(vm, 0x19A, (v, s) => { v.Ram.W8(0x800788F5, 0); v.Ram.W8(0x800788F4, (byte)(v.Pop(s) >> 12)); }); // !0x4F1A8 lighting block byte
            // ---- game flow
            Ext(vm, 0x201, (v, s) =>                                                                 // !0x376BC change level to map number n (TLM digits)
            {
                var r = v.Ram;
                uint n = (uint)v.Pop(s) >> 12;
                r.W8(0x80082429, r.U8(0x80082423)); r.W8(0x80082423, 0);
                r.W8(0x80082428, (byte)r.U16(0x80082424));   // previous M (low byte, as the native stores it)
                ushort prevTL = (ushort)(r.U8(0x80082421) | r.U8(0x80082422) << 8);
                uint t = n / 100 & 0xFF, l = (n - t * 100) / 10 & 0xFF, m = n - t * 100 - l * 10;
                r.W8(0x80082422, (byte)l);
                r.W16(0x80082424, (short)m); r.W16(0x80082426, (short)prevTL);   // previous T, L (vars 0x5B / 0x5C)
                if (t != 0) r.W8(0x80082421, (byte)t);
                if (v.Game.Game == Psx.Formats.Strat.PsxGame.HP2)
                {
                    // P1.3 (p1spell): HP2 !0x3C9A8. The triple update is the same; the request is always HP2's level
                    // load (mode 5 = the VM's 7: no "back" for n == 0, no T1 L9 case). Going to L1 M7 (the Storyteller
                    // room) runs transition 0xF without the !0x7DB5C test. n == 1 asks for game over (HP2 mode 6 = HP1
                    // mode 8) or, after the last chapter (previous T1 L3 with M 5..9 or 0, HP2 !0x24DE8), the front end.
                    // // Not the original: !0x7F77C/!0x7F778/!0x7E550/!0x7F3C4/!0x80400 (story page state), !0x7DB58 and
                    // // the L1 M9 redirect (!0x844D2..D4 with !0x1755C) are not modelled; game over and the front end
                    // // are not VM modes, so they post 2 / 0 (the level keeps running) instead of a level change.
                    if (l == 1 && m == 7 && n != 1) { r.W32(ModeRequest, 7); v.StartTransition(0xF); return; }
                    // P1.3 (p1hp2b) correction: n == 1 is HP2 request 6 (mode 1, the front end) or, after the last
                    // chapter, 8 (mode 9); neither is game over (that is op 0xBE's request 1 -> mode 6). Neither is a VM
                    // mode, so 0 is posted and the level keeps running (labelled).
                    // U1: the launcher replaces the front end: n == 1 posts PsxLevelFlow.FrontEnd for the host (labelled).
                    uint req = n == 1 ? PsxLevelFlow.FrontEnd : 7u;
                    r.W32(ModeRequest, req);
                    if (req == 7 && r.U32(0x800789CC) == 0) v.StartTransition(1);
                    return;
                }
                r.W32(ModeRequest, prevTL != 0x901 ? (n == 0 ? 0xBu : 7u) : 10u);
                if (r.U32(0x800789CC) == 0) v.StartTransition(1);   // !0x2A2C8(1)
                // Not the original (P1.1): the progress update !0x339F8 and the screen transition !0x2A2C8 are not run
            });
            // P1.3 round 9: !0x375FC (HP2 !0x3C8E8, the same with HP2's addresses and its level-load mode 5 = the VM's 7)
            // change level to T, L, M given separately (HP1 T1L1M003 hands over to the hub with it after the broom lesson,
            // T1L8M001's box-room "success" back to T1L3M002): the current triple becomes the previous one, then M, L, T
            // are popped, kind 0, request 7 and the fade-out !0x2A2C8(1) when no transition callback runs. Unlike op 0x201
            // the progress update !0x339F8 is not called.
            Ext(vm, 0x172, (v, s) =>
            {
                var r = v.Ram;
                r.W8(0x80082426, r.U8(0x80082421)); r.W8(0x80082427, r.U8(0x80082422));
                r.W8(0x80082428, r.U8(0x80082424)); r.W8(0x80082429, r.U8(0x80082423));
                r.W16(0x80082424, (short)((uint)v.Pop(s) >> 12));
                r.W8(0x80082422, (byte)((uint)v.Pop(s) >> 12));
                r.W8(0x80082423, 0);
                r.W32(ModeRequest, 7);
                r.W8(0x80082421, (byte)((uint)v.Pop(s) >> 12));
                if (r.U32(0x800789CC) == 0) v.StartTransition(1);
            });
            // !0x37910 (HP2 !0x3CD10) screen transition kind n; !0x37874 (HP2 !0x3CC74) the transition back. HP2 numbers
            // its kinds differently (StratVm.StartTransition): n 3/4/5 are the iris / arch / bolt wipes in both games.
            // P1.3 round 6: the transition is drawn (PsxWipe).
            Ext(vm, 0xF9, (v, s) =>
            {
                int n = (int)((uint)v.Pop(s) >> 12);
                bool hp2 = v.Game.Game == Psx.Formats.Strat.PsxGame.HP2;
                v.StartTransition(n switch { 1 => 1, 2 => 5, 3 => hp2 ? 0xA : 0xB, 4 => hp2 ? 0xB : 0xD, 5 => hp2 ? 0xD : 0xF, 6 => 7, _ => 3 });
                if (v.Ram.U32(ModeRequest) != 7) v.Ram.W32(ModeRequest, 6);
            });
            Ext(vm, 0xFA, (v, s) =>
            {
                int n = (int)((uint)v.Pop(s) >> 12);
                bool hp2 = v.Game.Game == Psx.Formats.Strat.PsxGame.HP2;
                v.StartTransition(n == 3 ? (hp2 ? 9 : 10) : n == 1 ? 2 : n < 4 ? 4 : n == 4 ? (hp2 ? 0xC : 0xE) : n == 5 ? (hp2 ? 0xE : 0x10) : 4);
                v.Ram.W32(ModeRequest, 0);
            });
            Ext(vm, 0xBE, (v, s) =>                                                                  // !0x3ADE0 (HP2 !0x40180) lose a life / heart
            {
                // HP1 (in-level mode 3): skipped with the cheat bit !0x77620 & 1; HP2 (mode 2) has no such test (the HP1
                // range is cleared for HP2, so the same code serves). At 0 the request is game over: HP1 2 -> mode 8,
                // HP2 1 -> mode 6 (the VM keeps HP1's numbers). P1.3 (p1hp2b): the mode handler's fade (HP1 !0x24790
                // !0x2A2C8(1), HP2 !0x26568 !0x2B534(1)) is started here, as op 0x201 does; PsxLevelFlow.Pending then
                // runs the game-over mode's restore and continues.
                if ((v.Ram.U32(0x80077620) & 1) != 0) return;
                uint l = v.Ram.U32(0x80082980);
                if (l != 0) { v.Ram.W32(0x80082980, l - 0x1000); return; }
                v.Ram.W32(ModeRequest, 2);
                if (v.Ram.U32(0x800789CC) == 0) v.StartTransition(1);
            });
            Ext(vm, 0xCC, (v, s) => { if (v.Ram.S32(0x80082980) < 0x8000) v.Ram.W32(0x80082980, v.Ram.S32(0x80082980) + 0x1000); }); // !0x3AE9C gain a life (max 8)
            Ext(vm, 0x1EC, (v, s) => v.Ram.W32(0x80077610, 2));                                      // !0x41F88 end of game / credits // Not the original (P1.1): only the mode word is set; the front-end calls are not run
            Ext(vm, 0xC2, (v, s) => { int b = v.Pop(s), a = v.Pop(s); v.Ram.W32(0x80078DFC, b >> 12); v.Ram.W32(0x80078DF8, a >> 12); }); // !0x3977C pad vibration (port, value)
            // ---- arithmetic
            Ext(vm, 0xE6, (v, s) => { int lim = v.Pop(s), x = v.Pop(s); int ax = x < 0 ? -x : x; if (ax < lim) lim = ax; v.Push(s, x < 0 ? -lim : lim); }); // !0x3803C clamp |x| to lim, keep sign
            Ext(vm, 0x158, (v, s) => { int hi = v.Pop(s), lo = v.Pop(s), x = v.Pop(s); v.Push(s, lo <= x ? x : hi <= lo ? hi : lo); }); // !0x3FA18 (as decompiled: x if x >= lo, else min(lo, hi))
            Ext(vm, 0x15C, (v, s) =>                                                                 // !0x3FAF8 squared 2D distance (20.12)
            {
                int z2 = v.Pop(s), x2 = v.Pop(s), z1 = v.Pop(s), x1 = v.Pop(s);
                long dx = x2 - x1, dz = z2 - z1;
                v.Push(s, (int)(dx * dx >> 12) + (int)(dz * dz >> 12));
            });
            Ext(vm, 0x177, (v, s) => v.Push(s, ObjOps.Sqrt12(v.Pop(s))));                            // !0x3AE3C sqrt (SquareRoot12)
            Ext(vm, 0x1C8, (v, s) => { uint n = (uint)v.Pop(s); uint p = (uint)v.Pop(s); v.Ram.W32(p, v.Ram.S32(p) >> (int)(n >> 12 & 31)); }); // !0x40F6C *p >>= n
            Ext(vm, 0x1FB, (v, s) =>                                                                 // !0x3B458 random index != current in [0, n)
            {
                uint n = (uint)v.Pop(s) >> 12, cur = (uint)v.Pop(s) >> 12;
                if (n > 2)
                {
                    uint x = cur + 1 + v.NextRand() % (n - 1);
                    if (n <= x) x -= n;
                    v.Push(s, (int)(x << 12));
                }
                else v.Push(s, n > 1 ? (int)((1 - cur) * 0x1000) : (int)(cur << 12));
            });
            // ---- scale / colour override
            Ext(vm, 0x56, (v, s) => v.Ram.W16(s + 0xD0, (short)v.Pop(s)));                          // !0x3BE08 scale x
            Ext(vm, 0x57, (v, s) => v.Ram.W16(s + 0xD2, (short)v.Pop(s)));                          // !0x3BE24 scale y
            Ext(vm, 0x58, (v, s) => v.Ram.W16(s + 0xD4, (short)v.Pop(s)));                          // !0x3BE40 scale z
            Ext(vm, 0x11D, (v, s) =>                                                                 // !0x3BC30 colour override (r, g, b) on
            {
                byte b = (byte)((uint)v.Pop(s) >> 12), g = (byte)((uint)v.Pop(s) >> 12), r = (byte)((uint)v.Pop(s) >> 12);
                v.Ram.W8(s + 0x15A, b); v.Ram.W8(s + 0x159, g); v.Ram.W8(s + 0x158, r); v.Ram.W8(s + 0x15B, 1);
            });
            Ext(vm, 0x11E, (v, s) => v.Ram.W8(s + 0x15B, 0));                                         // !0x3BC88 colour override off
            Ext(vm, 0x1C2, (v, s) => { uint w = v.FetchInline(s), a0 = v.Ram.U32(s + 0xA0); v.Ram.W32(s + 0xA0, w != 0 ? a0 | 0x10 : a0 & 0xFFFFFFEF); }); // !0x40DCC
            Ext(vm, 0x1F7, (v, s) => { uint t = (uint)v.Pop(s); v.Ram.W32(t + 0xE0, s); v.SetFlags(t, v.Flags(t) | 0x4000000); }); // !0x42148 hit target (fires its type-4 trigger)
            Ext(vm, 0x1F9, (v, s) =>                                                                 // !0x41E6C target has a type-8 trigger for event id
            {
                int id = v.Pop(s); uint t = (uint)v.Pop(s);
                if ((v.Flags(t) & 0x100) != 0)
                    for (int i = 0; i < v.Ram.U8(t + 0xAE); i++)
                    {
                        uint p = v.Ram.U32(t + 0xA8) + (uint)(i * 16);
                        if (v.Ram.U32(p) == 8 && v.Ram.S32(p + 4) == id) { v.Push(s, 0x1000); return; }
                    }
                v.Push(s, 0);
            });
            // ---- turning / moving
            Ext(vm, 0x6A, (v, s) =>                                                                  // !0x3A3AC turn toward the player by at most v
            {
                uint max = (uint)v.Pop(s); uint pl = v.ObjA;
                Turn(v, s, 0x28, Angle(v, v.Ram.S32(pl + 0x34), v.Ram.S32(pl + 0x3C), v.Ram.S32(s + 0x34), v.Ram.S32(s + 0x3C)) - v.Ram.S32(s + 0x28), max);
            });
            Ext(vm, 0x153, (v, s) =>                                                                 // !0x3FD0C turn toward strat t by at most v
            {
                uint max = (uint)v.Pop(s); uint t = (uint)v.Pop(s);
                Turn(v, s, 0x28, Angle(v, v.Ram.S32(t + 0x34), v.Ram.S32(t + 0x3C), v.Ram.S32(s + 0x34), v.Ram.S32(s + 0x3C)) - v.Ram.S32(s + 0x28), max);
            });
            Ext(vm, 0x6E, (v, s) =>                                                                  // !0x39D20 turn yaw and pitch toward point (x, y, z) by at most v
            {
                uint max = (uint)v.Pop(s); int z = v.Pop(s), y = v.Pop(s), x = v.Pop(s);
                int dx = x - v.Ram.S32(s + 0x34), dy = y - v.Ram.S32(s + 0x38), dz = z - v.Ram.S32(s + 0x3C);
                int sx = (short)dx, sz = (short)dz;
                int h = ObjOps.Sqrt12((sx * sx >> 12) + (sz * sz >> 12));
                int yaw = (ObjOps.Ratan2(v, dx, dz) & 0xFFF) << 12, pitch = (ObjOps.Ratan2(v, dy, h) & 0xFFF) << 12;
                Turn(v, s, 0x28, yaw - v.Ram.S32(s + 0x28), max);
                Turn(v, s, 0x24, 0x1000000 - pitch - v.Ram.S32(s + 0x24), max);
            });
            Ext(vm, 0x62, (v, s) => MoveLocal(v, s, -v.Pop(s), 0, 0));                               // !0x3C28C pos += R * (-v, 0, 0)
            Ext(vm, 0x15A, (v, s) =>                                                                 // !0x3B2B8 2D squared distance to (x, z) (!0x45424)
            {
                int z = v.Pop(s), x = v.Pop(s);
                int dx = (short)(v.Ram.S32(s + 0x34) - x >> 6), dz = (short)(v.Ram.S32(s + 0x3C) - z >> 6);
                v.Push(s, dx * dx + dz * dz);
            });
            Ext(vm, 0x1BC, (v, s) => { v.Ram.W32(s + 0x34, v.Ram.U32(s + 0x124)); v.Ram.W32(s + 0x38, v.Ram.U32(s + 0x128)); v.Ram.W32(s + 0x3C, v.Ram.U32(s + 0x12C)); }); // !0x40D48 pos = segment point
            // ---- paths
            Ext(vm, 0x160, (v, s) =>                                                                 // !0x3A608 step the path cursor n nodes (+/-)
            {
                int n = v.Pop(s) >> 12;
                for (; n > 0; n--) { uint p = v.Ram.U32(v.Ram.U32(s + 0x1C)); v.Ram.W32(s + 0x1C, p != 0 ? p : v.Ram.U32(s + 0x14)); }
                for (; n < 0; n++) { uint p = v.Ram.U32(v.Ram.U32(s + 0x1C) + 4); v.Ram.W32(s + 0x1C, p != 0 ? p : v.Ram.U32(s + 0x18)); }
            });
            Ext(vm, 0x161, (v, s) =>                                                                 // !0x3A774 (x, z) inside the current segment's box
            {
                uint n = v.Ram.U32(s + 0x1C), nx = v.Ram.U32(n);
                if (nx == 0) nx = v.Ram.U32(s + 0x14);
                int x0 = v.Ram.S32(n + 0x10), z0 = v.Ram.S32(n + 0x18), x1 = v.Ram.S32(nx + 0x10), z1 = v.Ram.S32(nx + 0x18);
                if (x1 < x0) (x0, x1) = (x1, x0);
                if (z1 < z0) (z0, z1) = (z1, z0);
                int z = v.Pop(s), x = v.Pop(s);
                v.Push(s, x0 <= x && x <= x1 && z0 <= z && !(z1 < z) ? 1 : 0);
            });
            Ext(vm, 0x78, (v, s) =>                                                                  // !0x3ABA8 path cursor = nearest node (!0x4534C)
            {
                uint best = 0xFFFFFFFF; int g = 0;
                for (uint p = v.Ram.U32(s + 0x14); p != 0 && g++ < 10000; p = v.Ram.U32(p))
                {
                    uint d = (uint)ObjOps.DistSq3(v, p + 0x10, s + 0x34);
                    if (d < best) { v.Ram.W32(s + 0x1C, p); best = d; }
                }
            });
            Ext(vm, 0x1E3, (v, s) => { uint pl = v.ObjA; FindSegment(v, s, v.Ram.S32(pl + 0x34), v.Ram.S32(pl + 0x3C)); }); // !0x3A8F8 path segment holding the player
            // ---- world chunk swaps
            Ext(vm, 0x10E, (v, s) => SwapChunk(v, s, true));                                         // !0x3F134
            Ext(vm, 0x10F, (v, s) => SwapChunk(v, s, false));                                        // !0x3F2B8
            // ---- animation blend states (+0x144: [0] secondary anim, [1] frame, +8 speed, +0xA frac, +0xC mask, +0x10 previous anim, +0x14 frame, +0x18 speed, +0x1A frac, +0x1C blend)
            Ext(vm, 0x1ED, (v, s) =>                                                                 // !0x4183C cross-fade to anim a (current kept as the blend source)
            {
                uint a = (uint)v.Pop(s); if (a == 0) return;
                ObjOps.EnsureBlend(v, s); uint b = v.Ram.U32(s + 0x144);
                v.Ram.W32(b + 0x10, v.Ram.U32(s + 0x138)); v.Ram.W32(b + 0x14, v.Ram.U32(s + 0x13C));
                v.Ram.W16(b + 0x18, v.Ram.S16(s + 0x140)); v.Ram.W16(b + 0x1A, v.Ram.S16(s + 0x142)); v.Ram.W32(b + 0x1C, 0x1000);
                v.Ram.W32(s + 0x138, a); v.Ram.W32(s + 0x13C, 0); v.Ram.W16(s + 0x142, 0); v.Ram.W16(s + 0x140, 0x1000);
                v.SetFlags(s, v.Flags(s) | 0x30008);
                if (v.Ram.U32(a + 0x10) != 0) MiscOps.VertexAnim(v, v.Ram.U32(s + F.Model), a, 0);
            });
            Ext(vm, 0x1CE, (v, s) =>                                                                 // !0x4117C secondary (masked) anim
            {
                uint a = (uint)v.Pop(s); if (a == 0) return;
                ObjOps.EnsureBlend(v, s); uint b = v.Ram.U32(s + 0x144);
                v.Ram.W32(b, a); v.Ram.W32(b + 4, 0); v.Ram.W16(b + 10, 0); v.Ram.W16(b + 8, 0x1000);
                v.SetFlags(s, v.Flags(s) | 0x4000);
                if (v.Ram.U32(a + 0x10) != 0) MiscOps.VertexAnim(v, v.Ram.U32(s + F.Model), a, 0);
            });
            Ext(vm, 0x1D0, (v, s) => v.SetFlags(s, v.Flags(s) & 0xFFFFBFFF));                       // !0x41334 secondary anim off
            Ext(vm, 0x1D1, (v, s) => { ObjOps.EnsureBlend(v, s); v.Ram.W32(v.Ram.U32(s + 0x144), 0); v.SetFlags(s, v.Flags(s) & 0xFFFFBFFF); }); // !0x41348
            Ext(vm, 0x1D2, (v, s) => { ObjOps.EnsureBlend(v, s); v.Ram.W16(v.Ram.U32(s + 0x144) + 8, (short)v.Pop(s)); }); // !0x41388 secondary anim speed
            Ext(vm, 0x1D5, (v, s) =>                                                                 // !0x41540 blend-source anim
            {
                uint a = (uint)v.Pop(s); if (a == 0) return;
                ObjOps.EnsureBlend(v, s); uint b = v.Ram.U32(s + 0x144);
                v.Ram.W32(b + 0x10, a); v.Ram.W32(b + 0x14, 0); v.Ram.W16(b + 0x1A, 0); v.Ram.W16(b + 0x18, 0x1000);
                v.SetFlags(s, v.Flags(s) | 0x10000);
                if (v.Ram.U32(a + 0x10) != 0) MiscOps.VertexAnim(v, v.Ram.U32(s + F.Model), a, 0);
            });
            Ext(vm, 0x1D6, (v, s) =>                                                                 // !0x415F0 step the blend-source anim to frame n
            {
                uint n = (uint)v.Pop(s) >> 12;
                ObjOps.EnsureBlend(v, s); uint b = v.Ram.U32(s + 0x144), a = v.Ram.U32(b + 0x10);
                if (a == 0) return;
                uint last = v.Ram.U32(a + 8) - 1; if ((int)last < (int)n) n = last;
                int g = 0;
                while (v.Ram.U32(b + 0x14) != n && g++ < 100000)
                {
                    uint f = v.Ram.U32(b + 0x14) + 1;
                    if (f == v.Ram.U32(a + 8)) f = 0;
                    v.Ram.W32(b + 0x14, f);
                    if (v.Ram.U32(a + 0x10) != 0) MiscOps.VertexAnim(v, v.Ram.U32(s + F.Model), a, (int)f);
                }
            });
            Ext(vm, 0x1D8, (v, s) => { ObjOps.EnsureBlend(v, s); v.Ram.W32(v.Ram.U32(s + 0x144) + 0x10, 0); v.SetFlags(s, v.Flags(s) & 0xFFFEFFFF); }); // !0x41714
            Ext(vm, 0x166, (v, s) =>                                                                 // !0x3FDD8 set anim frame n (paused speed 0, playing flag)
            {
                uint n = (uint)v.Pop(s) >> 12; uint a = v.Ram.U32(s + 0x138);
                if (a == 0) return;
                if (v.Ram.U32(a + 8) <= n) n = 0;
                v.Ram.W32(s + 0x13C, n); v.Ram.W16(s + 0x140, 0); v.SetFlags(s, v.Flags(s) | 8);
            });
        }
    }
}
