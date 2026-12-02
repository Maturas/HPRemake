using System;

namespace Psx.Vm
{
    /// <summary>
    /// P1.2: level change. Op 0x201 (!0x376BC) writes the next level into !0x82421.. (T, L, kind, M) and a mode request
    /// (!0x78ADC: 7 / 10 change level, 0xB "back"); the game's mode loop (!0x10000 -> mode table !0x6AFD4) then loads that
    /// WAD through !0x17754 with the name pattern by kind (L / B / S / I). The progress block the game keeps across levels
    /// (level triples, previous level, byte flags !0x82479, flag bits !0x82695, lives !0x82980; the memory-card save
    /// area, HP1_PS1.md §3.7) is carried into the next level's VM.
    /// </summary>
    public static class PsxLevelFlow
    {
        public const uint CarryAddr = 0x80082400;
        public const int CarrySize = 0x600;

        /// <summary>VM request values (HP1's numbers, kept for HP2 as well): 2 game over (op 0xBE at no lives), 5 the
        /// restart of the current level from the checkpoint block (op 0x87, or Continue after game over).</summary>
        public const uint GameOver = 2, Restart = 5;

        /// <summary>
        /// U1 (not the original's value): HP2's front-end request (op 0x201 n == 1: HP2 request 6, mode 1, or after the last
        /// chapter request 8, mode 9) is posted as this marker so the host can leave the level for the launcher; the
        /// native front end is not a VM mode. Hosts that do not handle it clear it (the level keeps running, as before).
        /// </summary>
        public const uint FrontEnd = 0x100;

        /// <summary>The checkpoint copy op 0x86 saves (!0x82420..!0x829A0 -&gt; !0x829A0..!0x82F20; HP2 !0x844C4 -&gt; !0x84B44).</summary>
        public const uint CheckpointFrom = 0x80082420, CheckpointCopy = 0x800829A0, CheckpointEnd = 0x80082F20;

        /// <summary>True when the pending request (see <see cref="Pending"/>) restarts the current level.</summary>
        public static bool IsRestart(StratVm vm) { uint q = vm.Ram.U32(MiscOps4.ModeRequest); return q == Restart || q == GameOver; }

        /// <summary>Copies the checkpoint block back over the live progress block (op 0x87, the game-over mode).</summary>
        public static void RestoreCheckpoint(StratVm vm)
        {
            for (uint a = CheckpointCopy; a < CheckpointEnd; a += 4) vm.Ram.W32(CheckpointFrom + (a - CheckpointCopy), vm.Ram.U32(a));
        }

        /// <summary>The WAD a pending level-change request asks for, or null.</summary>
        public static string Pending(StratVm vm, out int t, out int l, out int m)
        {
            var r = vm.Ram;
            t = l = m = 0;
            uint req = r.U32(MiscOps4.ModeRequest);
            if (req != 7 && req != 10 && req != 0xB && req != GameOver && req != Restart) return null;
            // P1.3 (p1next): the change waits for the fade-out op 0x201 starts (!0x2A2C8(1)) to reach black (!0x781D0 = 1)
            // // uncertain: the mode loop's wait was not read; the fade is otherwise cut off by the load
            if (r.U32(StratVm.TransitionDone) == 0) return null;
            if (req == GameOver)
            {
                // P1.3 (p1hp2b): the game-over mode's entry (HP1 mode 8 !0x269C4, HP2 mode 6 !0x282B4, the same shape):
                // the checkpoint block is copied back and the lives / hearts raised to at least 6; GAMEOVER.IMG then
                // offers Continue (the default) or Quit, and Continue enters the level mode again (HP1 3, HP2 2), which
                // loads the level of the restored triple. // Not the original (labelled): the Continue / Quit screen is
                // not shown; the VM takes Continue at once.
                RestoreCheckpoint(vm);
                if (r.S32(0x80082980) < 0x6000) r.W32(0x80082980, 0x6000);
                r.W32(MiscOps4.ModeRequest, req = Restart);
            }
            t = r.U8(0x80082421); l = r.U8(0x80082422); m = r.U16(0x80082424);
            int kind = r.U8(0x80082423);
            // // uncertain: request 0xB (op 0x201 with map 0) is taken as "back to the previous level" (fields !0x82426..)
            if (req == 0xB) { t = r.U8(0x80082426); l = r.U8(0x80082427); m = r.U8(0x80082428); kind = r.U8(0x80082429); }
            if (t == 0) t = 1;
            return $"T{t}{"LBSI"[Math.Clamp(kind, 0, 3)]}{l}M{m:000}.WAD";
        }

        /// <summary>
        /// P1.3 (p1next): the new-game progress state (!0x3407C with a fresh game: lives and their maximum 0x8000, the
        /// level triples !0x25F70 = the Storyteller room 1,1,7 as current, previous and saved level, flags !0x8242E/F = 1,
        /// !0x7784A = 1). A level started from our level list gets this instead of an all-zero block, as if a new game had
        /// just reached it. // Not the original: HP2 uses the HP1 routine's values (its own new-game routine not read).
        /// </summary>
        public static void NewGame(StratVm vm) => NewGame(vm, 0, 0, 0);

        /// <summary>
        /// HP1's spell lessons and the bit flag each sets (op 0x176 in the lesson strat "Level jump", found by
        /// <c>psxvm flagsets HP1 100 103</c>): T1L1M004 (Flitwick) 100, T1L2M001 103, T1L3M001 102, T1L8M001 101.
        /// LevelSetup turns a clear flag into a disabled-spell bit of global 61 (100 -> 0x1000, 101 -> 0x2000,
        /// 102 -> 0x800, 103 -> 0x4000) that the player's spell targeting checks.
        /// </summary>
        public static readonly (int l, int m, int flag)[] Hp1Lessons = { (1, 4, 100), (2, 1, 103), (3, 1, 102), (8, 1, 101) };

        /// <summary>
        /// P1.3 (p1spell): <see cref="NewGame(StratVm)"/> for a level started from our level list, plus the spell-learned
        /// flags a save that reached level (t, l, m) would have: the flag of every HP1 lesson level that comes before it.
        /// // Not the original (labelled): the story order is taken as the (chapter L, map M) order of the level names,
        /// // which was not checked against the whole story chain; HP2 gets no flags (its lessons not surveyed).
        /// </summary>
        public static void NewGame(StratVm vm, int t, int l, int m)
        {
            NewGameBlock(vm);
            if (vm.Game.Game != Psx.Formats.Strat.PsxGame.HP1 || t != 1) return;
            foreach (var (ll, mm, flag) in Hp1Lessons)
                if (l > ll || (l == ll && m > mm)) GameOps.SetBitFlag(vm, flag, 1);
            // P1.3 round 8 (labelled): T1L3M001 opens the Defence Against the Dark Arts door (6144,26624: door lock type
            // 2 with flag 93) and rings its LessonBell2 only with bit flag 93 set; no script and no native code in reach
            // sets it (`psxvm wordall HP1 5D000`, decomp), so a level-list start takes the story state "time for Quirrell's
            // lesson" and sets it (it also locks the T1L3M004 door and silences Hermione's "keep Snape waiting" talk).
            if (l == 3 && m == 1) GameOps.SetBitFlag(vm, 93, 1);
        }

        static void NewGameBlock(StratVm vm)
        {
            var r = vm.Ram;
            r.W32(0x80082984, 0x8000); r.W32(0x80082980, 0x8000);
            r.W8(0x80082421, 1); r.W8(0x80082422, 1); r.W16(0x80082424, 7); r.W8(0x80082423, 0);
            r.W8(0x80082426, 1); r.W8(0x80082427, 1); r.W8(0x80082428, 7); r.W8(0x80082429, 0);
            r.W8(0x8008242A, 1); r.W8(0x8008242B, 1); r.W8(0x8008242C, 7); r.W8(0x8008242D, 0);
            r.W8(0x8008242E, 1); r.W8(0x8008242F, 1);
            r.W16(0x8007784A, 1);
        }

        public static byte[] Carry(StratVm vm)
        {
            var c = new byte[CarrySize];
            Array.Copy(vm.Ram.Bytes, PsxRam.Index(CarryAddr), c, 0, CarrySize);
            return c;
        }

        /// <summary>Restores the carried block (before <see cref="GameOps.EnterLevel"/>), clearing the request.</summary>
        public static void Restore(StratVm vm, byte[] carry)
        {
            if (carry == null) return;
            vm.Ram.Load(CarryAddr, carry, 0, carry.Length);
            vm.Ram.W32(MiscOps4.ModeRequest, 0);
        }
    }
}
