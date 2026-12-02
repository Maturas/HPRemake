using System;

namespace Psx.Vm
{
    /// <summary>
    /// P1.2: sound, dialogue-box, HUD-text and projection ops (replacing the P1.1 stubs) and the rest of the HP1 level
    /// worklist (ops 0x200, 0x5D, 0x1A8, 0x2C, 0x2D, 0x66, 0x73, 0xAF, 0xC4, 0xCB, 0xE9, 0x110). Addresses are HP1
    /// EURO1.GAM.
    /// </summary>
    public static class P12Ops
    {
        static void Ext(StratVm vm, int op, ExtOp h)
        {
            if (op < Psx.Formats.Strat.Opcodes.ExtFirst) vm.Base[op] = (v, s, a) => h(v, s);   // base ops 0x2C / 0x2D (argument unused)
            else if (op - Psx.Formats.Strat.Opcodes.ExtFirst < vm.Ext.Length) vm.Ext[op - Psx.Formats.Strat.Opcodes.ExtFirst] = h;
        }

        /// <summary>Game mode word (__gp_1, !0x77600 region): sound starts are skipped in mode 6.</summary>
        static bool Mode6(StratVm v) => false;   // uncertain: the mode word is not modelled by the VM (always the in-level mode 3)

        /// <summary>!0x3879C + !0x4CD3C + the +0xB8 bit: the shared tail of the play ops. Returns the channel or -1.</summary>
        static int Play(StratVm v, uint s, int groupKind, int tableKind, int id, int vol, int pitch)
        {
            if (Mode6(v)) return -1;
            int ch = v.Sound.StratPlay(s, groupKind, tableKind, id, vol, pitch);
            if (ch >= 0) v.Ram.W32(s + 0xB8, v.Ram.U32(s + 0xB8) | 1u << ch);
            return ch;
        }

        static int SfxKind(int id) => ((uint)id & 0xFFFF0000) != 0 ? 3 : 1;

        public static void Register(StratVm vm)
        {
            // ---- sound (!0x3879C family): sample id, volume 20.12 (>> 12, 0..0x7F), pitch offset in 1/4096 octave
            Ext(vm, 0xD0, (v, s) => { int id = v.Pop(s); Play(v, s, 0, SfxKind(id), id, 0x7F, 0); });                     // !0x389EC
            Ext(vm, 0xD1, (v, s) => { int id = v.Pop(s); v.Push(s, Play(v, s, 0, SfxKind(id), id, 0x7F, 0)); });         // !0x38924 -> channel
            Ext(vm, 0xDD, (v, s) => { int vol = v.Pop(s), id = v.Pop(s); Play(v, s, 0, SfxKind(id), id, (int)((uint)vol >> 12), 0); }); // !0x38B6C
            Ext(vm, 0xDE, (v, s) => { int vol = v.Pop(s), id = v.Pop(s); v.Push(s, Play(v, s, 0, SfxKind(id), id, (int)((uint)vol >> 12), 0)); }); // !0x38A94 -> channel
            Ext(vm, 0xA7, (v, s) => { int p = v.Pop(s), vol = v.Pop(s), id = v.Pop(s); Play(v, s, 0, SfxKind(id), id, (int)((uint)vol >> 12), p); }); // !0x38D08
            Ext(vm, 0xA9, (v, s) => { int p = v.Pop(s), vol = v.Pop(s), id = v.Pop(s); v.Push(s, Play(v, s, 0, SfxKind(id), id, (int)((uint)vol >> 12), p)); }); // !0x38C24 -> channel
            Ext(vm, 0x99, (v, s) => { int id = v.Pop(s); v.Push(s, id == -1 ? -1 : Play(v, s, 2, 4, id, 0x7F, 0)); });  // !0x38ED8 stream (group 2) -> channel
            Ext(vm, 0x9D, (v, s) => { int id = v.Pop(s); v.Push(s, id == -1 ? -1 : Play(v, s, 1, 4, id, 0x7F, 0)); });  // !0x391C4 stream (group 1) -> channel
            Ext(vm, 0x9A, (v, s) => { int id = v.Pop(s); if (id != -1) Play(v, s, 1, 4, id, 0x7F, 0); });             // !0x39120 stream (group 1)
            Ext(vm, 0x121, (v, s) =>                                                                                     // !0x38DF4 channel of the strat's group playing sample id, else -1
            {
                int id = v.Pop(s), ch = -1;
                int g = v.Ram.S32(s + 0xBC);
                if (g != 0 && v.Ram.U32(s + 0xB8) != 0 && id != -1)
                {
                    int kind = ((uint)id & 0xFFFF0000) != 0 ? 3 : v.Ram.U8(s + 0xAF) != 0 ? 4 : 1;
                    ch = v.Sound.FindPlaying(g, kind, id);
                }
                v.Push(s, ch);
            });
            Ext(vm, 0x98, (v, s) => { int ch = v.Pop(s); int g = v.Ram.S32(s + 0xBC); if (g != 0 && ch >= 0) v.Sound.Stop(g, ch); });   // !0x3873C
            Ext(vm, 0xE1, (v, s) => { int vol = v.Pop(s), ch = v.Pop(s); int g = v.Ram.S32(s + 0xBC); if (g != 0 && ch >= 0) v.Sound.Set(g, ch, (int)((uint)vol >> 12), null); }); // !0x386B4
            Ext(vm, 0xE5, (v, s) => { int p = v.Pop(s), ch = v.Pop(s); int g = v.Ram.S32(s + 0xBC); if (g != 0 && ch >= 0) v.Sound.Set(g, ch, null, PsxSound.Exp2(p)); }); // !0x385DC
            Ext(vm, 0x11B, (v, s) => { v.Ram.W32(s + 0xB4, v.Pop(s)); v.Ram.W32(s + 0xB0, v.Pop(s)); });              // !0x38684 inner / outer range

            // ---- dialogue boxes (!0x52804 layout): +0x5C0 skippable/timer flag, +0x5C4 question (yes/no) box
            Ext(vm, 0xE8, (v, s) => { int id = (int)v.FetchInline(s); Box(v, s, PsxTextSystem.BoxAlt, id, 0, 0); });      // !0x52C58
            Ext(vm, 0xF2, (v, s) => { int id = (int)v.FetchInline(s); Box(v, s, PsxTextSystem.BoxMain, id, 0x1000, 0); }); // !0x52CA4
            Ext(vm, 0x107, (v, s) => { int id = (int)v.FetchInline(s); v.Ram.W8(PsxTextSystem.BoxMain + 0x5C8, QuestionDefault(v)); Box(v, s, PsxTextSystem.BoxMain, id, 0, 1); }); // !0x52DB4 question (HP2 !0x58DC8)
            Ext(vm, 0x1DF, (v, s) => { int n = v.Pop(s); if (n > 0) Box(v, s, PsxTextSystem.BoxAlt, (n >> 12) - 1, 0, 0); });      // !0x52CF4
            Ext(vm, 0x1E0, (v, s) => { int n = v.Pop(s); if (n > 0) Box(v, s, PsxTextSystem.BoxMain, (n >> 12) - 1, 0x1000, 0); }); // !0x52D54
            Ext(vm, 0x167, (v, s) => { int n = v.Pop(s); if (n > 0) { v.Ram.W8(PsxTextSystem.BoxMain + 0x5C8, QuestionDefault(v)); Box(v, s, PsxTextSystem.BoxMain, (n >> 12) - 1, 0, 1); } }); // !0x52E0C question (HP2 !0x58E4C)
            Ext(vm, 0x10C, (v, s) => v.Text.Close(PsxTextSystem.BoxAlt));                                               // !0x52EAC
            Ext(vm, 0x10D, (v, s) => v.Text.Close(PsxTextSystem.BoxMain));                                              // !0x52EF0

            // ---- level text numbers
            Ext(vm, 0x206, (v, s) =>                                                                                     // !0x39090 "#hhh" number of a text entry, else -1
            {
                int id = (int)v.FetchInline(s);
                var c = v.Text.Text(id);
                v.Push(s, c != null && c.Length > 0 && c[0] == 0x23 ? Hex(c, 1, out _) : -1);
            });
            Ext(vm, 0x1B2, (v, s) =>                                                                                     // !0x405EC "$nn" number (20.12) of text entry n-1
            {
                int n = v.Pop(s);
                var c = v.Text.Text((int)((uint)n >> 12) - 1);
                int x = 0;
                if (c != null)
                {
                    int i = 0;
                    if (c.Length > 0 && c[0] == 0x23) { Hex(c, 1, out int used); i = used; }
                    if (v.Text.IsHp2) { if (i + 3 < c.Length && c[i] == 0x24) x = ((c[i + 1] - 0x30) * 100 + (c[i + 2] - 0x30) * 10 + c[i + 3] - 0x30) * 0x1000; }   // HP2 !0x4593C: "$nnn"
                    else if (i + 2 < c.Length && c[i] == 0x24) x = ((c[i + 1] - 0x30) * 10 - 0x30 + c[i + 2]) * 0x1000;
                }
                v.Push(s, x);
            });

            // ---- HUD text at the text position (!0x78728 / !0x7872C, reset to 256,128 after each draw, !0x406C0)
            Ext(vm, 0x1B3, (v, s) => HudText(v, (int)v.FetchInline(s), true));                                         // !0x40750 centred
            Ext(vm, 0x1E1, (v, s) => HudText(v, (int)((uint)v.Pop(s) >> 12) - 1, true));                               // !0x407D0 centred
            Ext(vm, 0x1EE, (v, s) => HudText(v, (int)v.FetchInline(s), false));                                        // !0x40858
            // P1.3 (p1next): the HP2 worklist ops (survey: T1L1M003/4/5/9, T1L2M008/9, T1L6M003, T1L9M003-8)
            Ext(vm, 0x1EF, (v, s) => HudText(v, (int)v.FetchInline(s), false, true));                                  // !0x40928 (HP2 !0x45E1C) right-aligned at the text position // Not the original (HP2): the colour (!0x7D714..) and the per-glyph table !0x7E070 of HP2's draw !0x1A574 are not applied
            Ext(vm, 0x68, (v, s) => v.Ram.W32(s + 0x24, (v.Ram.S32(s + 0x24) - v.Pop(s)) & 0xFFFFFF));                // !0x3EF08 (HP2 !0x4426C) rot.x -= v
            Ext(vm, 0xFE, (v, s) => { });                                                                              // !0x374D8 (HP2 !0x3C7C4): empty in both games
            Ext(vm, 0x1F2, (v, s) =>                                                                                     // !0x414E4 / HP2 !0x46F54: set bit n of the blend state's word +0xC
            {
                int n = (int)((uint)v.Pop(s) >> 12) & 31;
                ObjOps.EnsureBlend(v, s);
                uint w = v.Ram.U32(s + 0x144) + 0xC;
                uint bit = 1u << n;
                if (v.Game.Game == Psx.Formats.Strat.PsxGame.HP2 && (v.Ram.U32(w) & bit) != 0) v.Ram.W8(s + 0x155, (byte)n);   // HP2: a repeated bit is remembered in +0x155
                v.Ram.W32(w, v.Ram.U32(w) | bit);
            });
            Ext(vm, 0x202, (v, s) =>                                                                                     // !0x40AE0 world point -> text position
            {
                int z = v.Pop(s), y = v.Pop(s), x = v.Pop(s);
                Project(v, x, y, z, out int sx, out int sy);
                v.Ram.W32(0x80078728, sx); v.Ram.W32(0x8007872C, sy);
            });

            // ---- projection
            Ext(vm, 0x1C0, (v, s) => v.SetProjection(v.Pop(s) >> 12));                                                  // !0x40D64 -> !0x13AB8

            // ---- rest of the HP1 level worklist
            Ext(vm, 0x200, (v, s) =>                                                                                     // !0x426E4 hand the strat's path (+0x14/+0x18) over to strat t
            {
                var r = v.Ram;
                uint t = (uint)v.Pop(s);
                if (r.U32(t + 0x14) == 0) r.W32(t + 0x14, r.U32(s + 0x14));
                else { r.W32(r.U32(s + 0x14) + 4, r.U32(t + 0x18)); r.W32(r.U32(t + 0x18), r.U32(s + 0x14)); }
                r.W32(t + 0x18, r.U32(s + 0x18));
                r.W32(s + 0x148, 0); r.W32(s + 0x14, 0); r.W32(s + 0x18, 0);
            });
            Ext(vm, 0x5D, (v, s) => MoveLocalY(v, s, v.Pop(s)));                                                        // !0x3C4B4 -> !0x3BFF0 (0, y, 0)
            Ext(vm, 0x1A8, (v, s) => { v.Pop(s); v.Pop(s); v.Pop(s); });                                               // !0x4F644 -> !0x4E0E8 effect at a point // Not the original: the effect/particle system (!0x788C0 block) is not drawn
            Ext(vm, 0x2C, (v, s) => { });                                                                              // !0x380D4 (empty)
            Ext(vm, 0x2D, (v, s) => { });                                                                              // !0x3AF64 (empty)
            Ext(vm, 0xCB, (v, s) => { });                                                                              // !0x3BF48 (empty)
            Ext(vm, 0x110, (v, s) => { });                                                                             // !0x3B0C0 (empty)
            Ext(vm, 0xAF, (v, s) => v.Pop(s));                                                                         // !0x3EFC8 drop one
            Ext(vm, 0x66, (v, s) => v.Ram.W32(s + 0x2C, v.Ram.S32(s + 0x2C) + v.Pop(s) & 0xFFFFFF));                   // !0x39A4C roll += n
            Ext(vm, 0x73, (v, s) => v.Ram.W32(s + 0x1C, v.Ram.U32(s + 0x18)));                                        // !0x3A5D0 path cursor = path end
            Ext(vm, 0xE9, (v, s) =>                                                                                     // !0x38504 copy the parent's rotation and position
            {
                uint p = v.Ram.U32(s + 0xD8);
                for (uint k = 0; k < 0x20; k += 4) v.Ram.W32(s + 0x24 + k, v.Ram.U32(p + 0x24 + k));
            });
            // ---- worklist from running every HP1 level (P12LevelRuns.Hp1AllLevelsRun)
            Ext(vm, 0x81, (v, s) =>                                                                                     // !0x3BAA0 draw mode: 1 -> 8, 2 -> 0x400, 3 -> 0x20, 4 none, else 4 (and !0x7BA68)
            {
                int n = v.Pop(s);
                uint a0 = v.Ram.U32(s + 0xA0) & 0xFFFFFBD3;
                v.Ram.W32(s + 0xA0, a0);
                switch (n)
                {
                    case 2: v.Ram.W32(s + 0xA0, a0 | 0x400); return;
                    case 1: v.Ram.W32(s + 0xA0, a0 | 8); return;
                    case 3: v.Ram.W32(s + 0xA0, a0 | 0x20); return;
                    case 4: return;
                }
                v.Ram.W32(0x8007BA68, 1);
                v.Ram.W32(s + 0xA0, a0 | 4);
            });
            Ext(vm, 0x8B, (v, s) => v.SetFlags(s, v.Flags(s) | 0x12));                                                  // !0x3BA2C halt + yield
            Ext(vm, 0x6D, (v, s) =>                                                                                     // !0x39C1C turn yaw toward point (x, y, z) by at most max
            {
                uint max = (uint)v.Pop(s);
                int z = v.Pop(s), y = v.Pop(s), x = v.Pop(s);
                int a = (ObjOps.Ratan2(v, x - v.Ram.S32(s + 0x34), z - v.Ram.S32(s + 0x3C)) & 0xFFF) << 12;
                TurnTo(v, s + 0x28, a - v.Ram.S32(s + 0x28), max);
            });
            Ext(vm, 0x6C, (v, s) =>                                                                                     // !0x39B14 (HP2 !0x3EEB4) pitch toward point (x, y, z) by at most max (P1.3 p1hp2)
            {
                uint max = (uint)v.Pop(s);
                int z = v.Pop(s), y = v.Pop(s), x = v.Pop(s);
                // !0x454CC (HP2 !0x4AFEC): the pitch half of !0x45548 (ObjOps.YawPitch)
                int dx = x - v.Ram.S32(s + 0x34), dy = y - v.Ram.S32(s + 0x38), dz = z - v.Ram.S32(s + 0x3C);
                int sx = (short)dx, sz = (short)dz;
                int h = ObjOps.Sqrt12((sx * sx >> 12) + (sz * sz >> 12));
                int p = (ObjOps.Ratan2(v, dy, h) & 0xFFF) << 12;
                TurnTo(v, s + 0x24, 0x1000000 - p - v.Ram.S32(s + 0x24), max);
            });
            Ext(vm, 0x7A, (v, s) =>                                                                                     // !0x39FFC pitch toward the path node by at most max
            {
                uint max = (uint)v.Pop(s);
                uint node = v.Ram.U32(s + 0x1C) + 0x10;
                ObjOps.YawPitch(v, node, s + 0x34, out _, out int p);
                TurnTo(v, s + 0x24, 0x1000000 - p - v.Ram.S32(s + 0x24), max);
            });
            Ext(vm, 0x12C, (v, s) => { int z = v.Pop(s), x = v.Pop(s); v.Push(s, Dist(v, s, x, 0, z, false)); });       // !0x3B1BC -> !0x453C4 2D distance to (x, z)
            Ext(vm, 0x10A, (v, s) => { int z = v.Pop(s), y = v.Pop(s), x = v.Pop(s); v.Push(s, Dist(v, s, x, y, z, true)); }); // !0x3B130 -> !0x452CC 3D distance
            Ext(vm, 0x159, (v, s) => { int z = v.Pop(s), y = v.Pop(s), x = v.Pop(s); v.Push(s, DistSq(v, s, x, y, z)); }); // !0x3B22C -> !0x4534C squared (>> 6 units)
            Ext(vm, 0x13D, (v, s) =>                                                                                    // !0x3F45C nearest type-2 light of the grid cell at (x, z)
            {
                var r = v.Ram;
                int z = v.Pop(s), y = v.Pop(s), x = v.Pop(s);
                var mp = v.Level?.Map;
                if (mp == null || mp.Grid < 0 || v.Level.LightCount == 0) { v.Push(s, 0); return; }
                uint cell = v.AddrOfWadOffset(mp.Grid) + (uint)(((x >> 12) + (z >> 12) * r.S32(r.U32(0x80078AE0) + 0x10)) * 2);
                uint la = v.LightAddr(r.U8(cell)), lb = v.LightAddr(r.U8(cell + 1));
                int Sq(uint l) { int dx = (short)(r.S32(l) - x >> 6), dy = (short)(r.S32(l + 4) - y >> 6), dz = (short)(r.S32(l + 8) - z >> 6); return dx * dx + dy * dy + dz * dz; }
                if (r.U8(la + 0x13) == 2 && (uint)Sq(la) < (uint)Sq(lb)) { v.Push(s, la); return; }
                v.Push(s, r.U8(lb + 0x13) == 2 ? lb : 0u);
            });
            Ext(vm, 0x181, (v, s) =>                                                                                    // !0x3FECC move the strat to the head of the main list
            {
                var r = v.Ram;
                uint next = r.U32(s + 0xC), prev = r.U32(s + 0x10);
                if (prev == 0) return;
                r.W32(prev + 0xC, next);
                if (next != 0) r.W32(next + 0x10, prev);
                uint head = r.U32(v.ListHead);
                r.W32(s + 0x10, 0); r.W32(s + 0xC, head); r.W32(v.ListHead, s); r.W32(head + 0x10, s);
                if (v.Cursor == s) v.Cursor = next;   // // uncertain: the native tick cursor is not adjusted here
            });
            Ext(vm, 0x1E4, (v, s) => v.Ram.W32(s + 0xCC, v.Pop(s)));                                                   // !0x3EE68 far (LOD) model
            Ext(vm, 0x1C7, (v, s) => { uint n = (uint)v.Pop(s); uint p = (uint)v.Pop(s); v.Ram.W32(p, v.Ram.S32(p) << (int)(n >> 12 & 31)); }); // !0x40F34 *p <<= n
            Ext(vm, 0x97, (v, s) => { v.Pop(s); v.Pop(s); });                                                          // !0x385C8 drop two
            Ext(vm, 0x65, (v, s) => v.Ram.W32(s + 0x2C, v.Ram.S32(s + 0x2C) - v.Pop(s) & 0xFFFFFF));                   // !0x39A20 roll -= n
            Ext(vm, 0x5E, (v, s) => MoveLocalY(v, s, -v.Pop(s)));                                                       // !0x3C51C -> !0x3BFF0 (0, -y, 0)
            Ext(vm, 0x16F, (v, s) =>                                                                                    // !0x3A928 clamp x/z into the box of the current path segment
            {
                var r = v.Ram;
                uint n = r.U32(s + 0x1C), nx = r.U32(n);
                if (nx == 0) nx = r.U32(s + 0x14);
                int x0 = r.S32(n + 0x10), z0 = r.S32(n + 0x18), x1 = r.S32(nx + 0x10), z1 = r.S32(nx + 0x18);
                if (x1 < x0) (x0, x1) = (x1, x0);
                if (z1 < z0) (z0, z1) = (z1, z0);
                r.W32(s + 0x34, System.Math.Clamp(r.S32(s + 0x34), x0, x1));
                r.W32(s + 0x3C, System.Math.Clamp(r.S32(s + 0x3C), z0, z1));
            });
            Ext(vm, 0x136, (v, s) =>                                                                                    // !0x39688 remove key from the extra table
            {
                var r = v.Ram;
                uint key = (uint)v.Pop(s) >> 12 & 0xFFFF;
                int n = r.U16(s + 0x116), i = 0;
                uint tb = r.U32(s + 0x118);
                while (i < n && r.U8(tb + (uint)(i * 4)) != key) i++;
                if (i == n) return;
                for (; i < n - 1; i++) r.W32(tb + (uint)(i * 4), r.U32(tb + (uint)(i * 4 + 4)));
                r.W16(s + 0x116, (short)(n - 1));
            });
            Ext(vm, 0x207, (v, s) =>                                                                                    // !0x3BC90 per-object ambient colour override (+0x158..+0x15B)
            {
                int b = v.Pop(s), g = v.Pop(s), rr = v.Pop(s); uint t = (uint)v.Pop(s);
                v.Ram.W8(t + 0x158, (byte)(rr >> 12)); v.Ram.W8(t + 0x159, (byte)(g >> 12)); v.Ram.W8(t + 0x15A, (byte)(b >> 12)); v.Ram.W8(t + 0x15B, 1);
            });
            Ext(vm, 0x208, (v, s) =>                                                                                    // !0x40A60 text entry n-1 empty (after marks) -> 1.0, else 0
            {
                int n = v.Pop(s);
                int x = 0x1000;
                if (n > 0)
                {
                    uint p = v.Text.TextPtr((n >> 12) - 1);
                    if (p != 0)
                    {
                        if (v.Ram.U16(p) == 0x23) { p += 2; while (true) { int ch = v.Ram.U16(p); p += 2; if (!(ch >= '0' && ch <= '9' || ch >= 'A' && ch <= 'F')) break; } }
                        if (v.Ram.U16(p) == 0x24) p += 6;
                        int c0 = v.Ram.U16(p);
                        if (c0 != 0 && c0 != 10) x = 0;
                    }
                }
                v.Push(s, x);
            });
            Ext(vm, 0xC3, (v, s) => { uint n = (uint)v.Pop(s) >> 12; if (v.Ram.U32(0x80078E0C) < n) v.Ram.W32(0x80078E0C, n); }); // !0x39740 raise !0x78E0C
            Ext(vm, 0x150, (v, s) =>                                                                                    // !0x379C8 -> !0x2A538 / !0x2A55C
            {
                if (v.FetchInline(s) == 0) v.Ram.W8(0x800789D0, 0);
                else { v.Ram.W8(0x800789D0, 1); v.Ram.W32(0x800781EC, 0); v.Ram.W32(0x800781E8, 0); v.Ram.W32(0x800781E4, 0); v.Ram.W32(0x800781F0, 0); }
            });
            Ext(vm, 0x1B5, (v, s) =>                                                                                    // !0x305B4 setpanel (HUD panel options)
            {
                var r = v.Ram;
                uint val = (uint)v.Pop(s) >> 12, k = (uint)v.Pop(s) >> 12;
                void Bit(ushort b) { ushort w = r.U16(0x8007830C); r.W16(0x8007830C, (short)(val == 0 ? w & ~b : w | b)); }
                switch (k)
                {
                    case 1: r.W16(0x80078374, (short)(val < 2 ? 0x40 : val)); break;
                    case 2: r.W16(0x80078376, (short)(val < 2 ? 0x40 : val)); break;
                    case 3: r.W16(0x80078378, (short)(val < 2 ? 0x40 : val)); break;
                    case 0xD: Bit(0x1000); break;
                    case 0xF: Bit(1); break; case 0x10: Bit(2); break; case 0x11: Bit(4); break; case 0x12: Bit(8); break;
                    case 0x13: Bit(0x10); break;
                    case 0x14: { ushort w = r.U16(0x8007830C); r.W16(0x8007830C, (short)(val == 0 ? w & 0xFFDE : w | 0x21)); break; }
                    case 0x15: Bit(0x40); break; case 0x16: Bit(0x80); break; case 0x17: Bit(0x100); break;
                    case 0x18: Bit(0x200); break; case 0x19: Bit(0x400); break; case 0x1D: Bit(0x800); break;
                    case 0x1A: r.W8(0x8007837A, 0x80); break;
                    case 0x1B: r.W8(0x8007837B, (byte)(val == 0 ? 0 : 1)); break;
                    case 0x1C: r.W8(0x8007837C, 0x80); break;
                }
            });
            // P1.3 (p1spell): op 0x203 (!0x421B4 -> !0x1437C, HP2 !0x47C48 -> !0x144F8) closes the story-book page (timer
            // !0x78EAC = 0x800, flags !0x78EB5..). It halted the strats that use it (HP1 3, HP2 5 uses). // Not the original:
            // the story pages (op 0x1F8, !0x78EA8..) are not modelled, so only the argument is taken; the page timer that
            // var 0xAB reads is left alone (writing 0x800 there without its countdown would hang strats waiting on it).
            Ext(vm, 0x203, (v, s) => v.Pop(s));
            Ext(vm, 0x1F8, (v, s) => v.Pop(s));                                                                        // !0x42178 -> !0x142C4 // Not the original (P1.2): the special screen mode (!0x78EA8, !0x155F8) is not modelled
            // effect/particle instances (!0x788B8 list, !0x4DBC8): // Not the original (P1.2): not drawn; stack effects kept
            Ext(vm, 0x1F0, (v, s) => HudText(v, (int)((uint)v.Pop(s) >> 12) - 1, false));                             // !0x408BC text entry n-1 at the text position
            Ext(vm, 0x1F1, (v, s) => HudText(v, (int)((uint)v.Pop(s) >> 12) - 1, false, true));                       // !0x4099C right-aligned at the text position
            Ext(vm, 0x6B, (v, s) =>                                                                                     // !0x3A258 turn yaw and pitch toward the player (objA) by at most max
            {
                uint max = (uint)v.Pop(s);
                ObjOps.YawPitch(v, v.ObjA + 0x34, s + 0x34, out int yaw, out int pitch);
                TurnTo(v, s + 0x28, yaw - v.Ram.S32(s + 0x28), max);
                TurnTo(v, s + 0x24, 0x1000000 - pitch - v.Ram.S32(s + 0x24), max);
            });
            Ext(vm, 0x13E, (v, s) =>                                                                                    // !0x3F5B4 light intensity (+0x1C of the light record)
            {
                int val = v.Pop(s); uint l = (uint)v.Pop(s);
                v.Ram.W32(l + 0x1C, val);   // Not the original (P1.2): the world vertex-colour relight around the light (!0x55F3C) is not drawn
            });
            Ext(vm, 0x151, (v, s) =>                                                                                    // !0x37A10 -> !0x2A56C screen tint (r, g, b, a)
            {
                int d = v.Pop(s), c = v.Pop(s), b = v.Pop(s), a = v.Pop(s);
                v.Ram.W32(0x800781F0, d >> 12); v.Ram.W32(0x800781E4, a >> 12); v.Ram.W32(0x800781E8, b >> 12); v.Ram.W32(0x800781EC, c >> 12);
            });
            Ext(vm, 0x1A9, (v, s) => { v.Pop(s); v.Pop(s); v.Pop(s); });                                               // !0x4F6D8 -> !0x4E248
            Ext(vm, 0x1A5, (v, s) => { v.Pop(s); v.Pop(s); v.Pop(s); v.Pop(s); });                                    // !0x4F4D0 -> !0x4E248
            Ext(vm, 0x1A6, (v, s) => { for (int i = 0; i < 7; i++) v.Pop(s); });                                       // !0x4F544 -> !0x4DBC8
            Ext(vm, 0x1AC, (v, s) => v.Ram.W32(0x80078900, v.Ram.U32(0x80078900) & ~(uint)v.Pop(s)));                  // !0x4F3DC -> !0x4EB54
            Ext(vm, 0x18F, (v, s) => v.Pop(s));                                                                        // !0x4ECDC -> !0x4E684 release an instance
            if (vm.Game.Game == Psx.Formats.Strat.PsxGame.HP2) RegisterHp2(vm);
            Ext(vm, 0xC4, (v, s) =>                                                                                     // !0x3960C set entry (key, value) in the strat's extra table (+0x118, count +0x116)
            {
                var r = v.Ram;
                int val = v.Pop(s);
                uint key = (uint)v.Pop(s) >> 12;
                uint tb = r.U32(s + 0x118);
                int n = r.U16(s + 0x116);
                for (int i = 0; i < n; i++, tb += 4)
                    if (r.U8(tb) == (byte)key) { r.W16(tb + 2, (short)val); return; }
                r.W8(tb, (byte)key); r.W16(tb + 2, (short)val);
                r.W16(s + 0x116, (short)(n + 1));
            });
        }

        /// <summary>
        /// HP2 EURO1.GAM: the 10 new ops (0x209-0x212) and the changed 0x1E4. Addresses are HP2's; state goes to the VM's
        /// HP1-address cells (<see cref="Hp2Layout"/>). // Not the original (P1.2): HUD text colour / offset state is
        /// stored but the HP2 text draw (!0x1A574 with colour) is drawn by the HP1 path; 0x20A's number formatting is not ported.
        /// </summary>
        static void RegisterHp2(StratVm vm)
        {
            Ext(vm, 0x1E4, (v, s) => v.Pop(s));                                                                        // HP2 !0x441D4 (drops the LOD model)
            Ext(vm, 0x209, (v, s) =>                                                                                    // !0x46024 "#hhh" number of text entry n-1, else -1
            {
                int n = v.Pop(s);
                var c = v.Text.Text((n >> 12) - 1);
                v.Push(s, c != null && c.Length > 0 && c[0] == 0x23 ? Hex(c, 1, out _) : -1);
            });
            Ext(vm, 0x20A, (v, s) => v.Pop(s));                                                                        // !0x45CCC draw a number at the text position // Not the original: not drawn
            Ext(vm, 0x20B, (v, s) => { int b = v.Pop(s), g = v.Pop(s), r = v.Pop(s); v.Ram.W8(0x80078F00, (byte)Math.Min(0xFFu, (uint)r >> 12)); v.Ram.W8(0x80078F01, (byte)Math.Min(0xFFu, (uint)g >> 12)); v.Ram.W8(0x80078F02, (byte)Math.Min(0xFFu, (uint)b >> 12)); }); // !0x46580 text colour (HP2 !0x7D714; kept at a free VM cell !0x78F00)
            Ext(vm, 0x20C, (v, s) => { v.Pop(s); v.Pop(s); v.Pop(s); v.Pop(s); });                                    // !0x4661C text shadow colour + alpha (state only)
            Ext(vm, 0x20D, (v, s) => v.Ram.W16(PsxTextSystem.BoxAlt + 0x5A8, 0x1000));                                 // !0x58FAC close the alt box
            Ext(vm, 0x20E, (v, s) => v.Ram.W16(PsxTextSystem.BoxMain + 0x5A8, 0x1000));                                // !0x58FC8 close the main box
            Ext(vm, 0x20F, (v, s) => { v.Pop(s); v.Pop(s); });                                                         // !0x466CC text offset (state only)
            Ext(vm, 0x210, vm.Ext[0x202 - Psx.Formats.Strat.Opcodes.ExtFirst]);                                         // !0x46318 world point -> text position (as 0x202)
            Ext(vm, 0x211, (v, s) => { uint p = v.Text.TextPtr((int)v.FetchInline(s)); v.Push(s, (p == 0 ? 0 : v.Text.StringWidth(p)) << 12); }); // !0x46764 width of text id
            Ext(vm, 0x212, (v, s) => { uint p = v.Text.TextPtr(((int)v.FetchInline(s) >> 12) - 1); v.Push(s, (p == 0 ? 0 : v.Text.StringWidth(p)) << 12); }); // !0x46708 (decompiled: inline >> 12 - 1)
        }

        /// <summary>The turn step of !0x39C1C / !0x39FFC: wrap d into ±0x800000, clamp |d| to max, add (24-bit wrap).</summary>
        static void TurnTo(StratVm v, uint field, int d, uint max)
        {
            if (0x7FF000 < d) d -= 0x1000000;
            if (d < -0x7FF000) d += 0x1000000;
            uint m = (uint)(d < 0 ? -d : d);
            if (max < m) m = max;
            v.Ram.W32(field, v.Ram.S32(field) + (d < 1 ? -(int)m : (int)m) & 0xFFFFFF);
        }

        static int DistSq(StratVm v, uint s, int x, int y, int z)
        {
            int dx = (short)(v.Ram.S32(s + 0x34) - x >> 6), dy = (short)(v.Ram.S32(s + 0x38) - y >> 6), dz = (short)(v.Ram.S32(s + 0x3C) - z >> 6);
            return dx * dx + dy * dy + dz * dz;
        }

        static int Dist(StratVm v, uint s, int x, int y, int z, bool threeD)
        {
            int dx = (short)(v.Ram.S32(s + 0x34) - x >> 6), dz = (short)(v.Ram.S32(s + 0x3C) - z >> 6);
            int dy = threeD ? (short)(v.Ram.S32(s + 0x38) - y >> 6) : 0;
            return ObjOps.Sqrt12(dx * dx + dy * dy + dz * dz);
        }

        static void Box(StratVm v, uint s, uint box, int id, int timer, int question)
        {
            v.Ram.W32(box + 0x5C0, timer);
            v.Ram.W32(box + 0x5C4, question);
            v.Text.Open(box, s, id);
        }

        static int Hex(ushort[] c, int i, out int used)
        {
            int x = 0, n = 1;
            for (; i < c.Length; i++)
            {
                int ch = c[i]; n++;
                if (!(ch >= '0' && ch <= '9' || ch >= 'A' && ch <= 'F')) break;
                x = x << 4 | (ch < 0x3A ? ch - 0x30 : ch - 0x37);
            }
            if (i >= c.Length) n++;
            used = n;
            return x;
        }

        /// <summary>!0x406D8 (skip "#hh " and "$nn") then !0x1A070 at the text position, centred by half the width; !0x406C0.</summary>
        /// <summary>
        /// The question box's preselected answer, box +0x5C8. HP1 !0x52DB4 / !0x52E0C: 0 (the first answer). HP2
        /// !0x58DC8 / !0x58E4C: 1 when global 240 (!0x7FBB0) is non-zero, which is then cleared: a script can preselect
        /// the second answer for one question (P1.3 p1spell).
        /// </summary>
        static byte QuestionDefault(StratVm v)
        {
            if (v.Game.Game != Psx.Formats.Strat.PsxGame.HP2) return 0;
            byte sel = (byte)(v.Global(240) != 0 ? 1 : 0);
            v.SetGlobal(240, 0);
            return sel;
        }

        static void HudText(StratVm v, int id, bool centred, bool right = false)
        {
            var r = v.Ram;
            uint p = v.Text.TextPtr(id);
            if (p != 0)
            {
                if (r.U16(p) == 0x23) { p += 2; while (true) { int ch = r.U16(p); p += 2; if (!(ch >= '0' && ch <= '9' || ch >= 'A' && ch <= 'F')) break; } }
                if (r.U16(p) == 0x24) p += v.Text.DollarSkip;   // HP2 !0x45A74: "$nnn"
                int x = r.S32(0x80078728), y = r.S32(0x8007872C);
                if (centred) x -= v.Text.StringWidth(p) / 2;
                if (right) x -= v.Text.StringWidth(p);
                v.Text.Line(p, x, y);
            }
            r.W32(0x80078728, 0x100); r.W32(0x8007872C, 0x80);
        }

        /// <summary>
        /// !0x40AE0: a world point through the camera (!0x13C90: Rz(0x800)·Rx(-pitch)·Ry(-yaw) about the eye !0x78994)
        /// and the GTE perspective (H at !0x78E8C, OFX 256, OFY 205) to the 512x256 frame: y_frame = sy * 0.625.
        /// </summary>
        public static void Project(StratVm v, int x, int y, int z, out int sx, out int sy)
        {
            var r = v.Ram;
            double dx = x - r.S32(0x80078994), dy = y - r.S32(0x80078998), dz = z - r.S32(0x8007899C);
            double yaw = r.S16(0x8007898E) * System.Math.PI * 2 / 4096, pitch = r.S16(0x8007898C) * System.Math.PI * 2 / 4096;
            // camera space: forward = (sin yaw cos pitch, -sin pitch, cos yaw cos pitch) as P1.1's PlaceCamera (PS1 axes)
            double cy = System.Math.Cos(yaw), syw = System.Math.Sin(yaw), cp = System.Math.Cos(pitch), sp = System.Math.Sin(pitch);
            double x1 = cy * dx - syw * dz, z1 = syw * dx + cy * dz;                // yaw
            double y2 = cp * dy + sp * z1, z2 = -sp * dy + cp * z1;                 // pitch
            double h = r.S32(StratVm.ProjH);
            if (z2 < 1) z2 = 1;
            // roll 0x800 flips x and y: screen x right = -x1 (right-handed world), screen y down = -y2
            int gx = (int)(256 + h * x1 / z2 * -1), gy = (int)(205 - h * y2 / z2);
            sx = gx; sy = (gy >> 1) + (gy >> 3);
        }

        static void MoveLocalY(StratVm v, uint s, int y)
        {
            v.UpdateMatrix(s);
            uint m = s + 0x64;
            int M(int i) => v.Ram.S16(m + (uint)(i * 2));
            v.Ram.W32(s + 0x34, v.Ram.S32(s + 0x34) + (M(1) * y >> 12));
            v.Ram.W32(s + 0x38, v.Ram.S32(s + 0x38) + (M(4) * y >> 12));
            v.Ram.W32(s + 0x3C, v.Ram.S32(s + 0x3C) + (M(7) * y >> 12));
        }
    }
}
