using System;
using System.Collections.Generic;
using Psx.Formats.Strat;

namespace Psx.Vm
{
    /// <summary>
    /// Not the original (P1.3 p1spell, a test/automation tool like <see cref="PsxAutopilot"/>): plays HP2's spell/lesson
    /// button game, the strat "LessonGameLearner" (HP2 T1L7M003 block F0F6E, entry +0x1E54). While its input window is
    /// open (local 45 = 0, local 49 = 0x1000, local 14 = 0x1000) it takes var 0x41 (just pressed) &amp; 0xF000 as the
    /// answer: Circle = 1, Triangle = 2, Square = 3, Cross = 4 (local 41). The expected answer is local 52 (the
    /// script's own debug cheat, var 0x80 set with L1+R1 held, copies local 52 into local 41). The bot taps the button of
    /// local 52 once per open window and taps Cross otherwise (to page the dialogue).
    /// </summary>
    /// <remarks>
    /// P1.3 round 6 (p1more): HP1's lesson game, the strat "PotionLearner" (HP1 T1L1M004 block 129B02, Flitwick's
    /// Wingardium Leviosa), is answered too (<see cref="Hp1"/>). Its shape, read from the block: a block-static word at
    /// block +0x438 holds the phase (9 = Flitwick shows the sequence, 0xC = the player's turn, compared with 0xC000 at
    /// +0x1024); the main strat stores the pressed face button as 1..4 (Circle, Triangle, Square, Cross; switch at +0x1050)
    /// in the static word +0x42C; a child strat (its loop +0x16BC..+0x38A4) moves each symbol along with local 8 (0..local
    /// 7 = 20) and, while local 8 &lt; local 15 (5), compares the pressed index with its local 26 (+0x1DB4) — the
    /// expected button. The bot taps local 26's button once each time a symbol enters that window, and Cross otherwise.
    /// </remarks>
    public sealed class PsxLessonBot
    {
        readonly int _block = -1, _words;
        int _frame, _lastAnswerFrame = -100;
        bool _armed = true;
        public int Answers;
        public Action<string> Log;
        /// <summary>HP1's "PotionLearner" (see remarks) rather than HP2's "LessonGameLearner".</summary>
        public bool Hp1 => _hp1;
        readonly bool _hp1;

        public PsxLessonBot(StratVm vm, string blockName = null)
        {
            blockName ??= vm.Game.Game == PsxGame.HP1 ? "PotionLearner" : "LessonGameLearner";
            _hp1 = blockName == "PotionLearner";
            foreach (var (o, w) in vm.Level.Strats)
            {
                var s = StratDisassembler.BlockStrings(vm.Level.D, o, w);
                if (s.Contains(blockName)) { _block = o; _words = w; }
            }
        }

        /// <summary>HP1: the lesson game's phase word (block +0x438), 0 before the lesson starts.</summary>
        public int Hp1Phase(StratVm vm) => _block < 0 || !_hp1 ? 0 : vm.Ram.S32(vm.AddrOfWadOffset(_block + 0x438));

        void NextHp1(StratVm vm, ref uint pad)
        {
            if (Hp1Phase(vm) == 0xC000)
            {
                foreach (var s in vm.LiveStrats())
                {
                    int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                    if (pc < _block + 0x16BC || pc > _block + 0x38A4) continue;
                    uint loc = vm.Ram.U32(s + StratField.Locals);
                    int l8 = vm.Ram.S32(loc + 8 * 4), l15 = vm.Ram.S32(loc + 15 * 4), want = vm.Ram.S32(loc + 26 * 4) >> 12;
                    if (l8 >= l15) _armed = true;
                    else if (_armed && want >= 1 && want <= 4)
                    {
                        pad = want switch { 1 => PadBit.Circle, 2 => PadBit.Triangle, 3 => PadBit.Square, _ => PadBit.Cross };
                        _armed = false;
                        Answers++;
                        Log?.Invoke($"t{vm.Tick} answer {want}");
                    }
                    return;
                }
                return;
            }
            if (_frame % 12 < 2) pad = PadBit.Cross;
        }

        public bool Found => _block >= 0;

        uint Learner(StratVm vm)
        {
            foreach (var s in vm.LiveStrats())
            {
                int pc = vm.WadOffsetOfAddr(vm.Ram.U32(s));
                if (pc < _block || pc >= _block + _words * 4) continue;
                uint loc = vm.Ram.U32(s + StratField.Locals);
                if (loc != 0 && vm.Ram.S32(loc + 49 * 4) == 0x1000 && vm.Ram.S32(loc + 14 * 4) == 0x1000) return s;
            }
            return 0;
        }

        public void Next(StratVm vm, out uint pad, out int lx, out int ly)
        {
            pad = 0; lx = 0x80; ly = 0x80;
            _frame++;
            if (_hp1) { NextHp1(vm, ref pad); return; }
            uint s = _block < 0 ? 0 : Learner(vm);
            if (s != 0)
            {
                uint loc = vm.Ram.U32(s + StratField.Locals);
                int want = vm.Ram.S32(loc + 52 * 4) >> 12;
                if (vm.Ram.S32(loc + 45 * 4) == 0 && want >= 1 && want <= 4 && _frame - _lastAnswerFrame >= 2)
                {
                    pad = want switch { 1 => PadBit.Circle, 2 => PadBit.Triangle, 3 => PadBit.Square, _ => PadBit.Cross };
                    _lastAnswerFrame = _frame;
                    Answers++;
                    Log?.Invoke($"t{vm.Tick} answer {want}");
                }
                return;
            }
            if (_frame % 12 < 2) pad = PadBit.Cross;
        }
    }
}
