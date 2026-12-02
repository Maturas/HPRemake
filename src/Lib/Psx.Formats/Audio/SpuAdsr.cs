using System;

namespace Psx.Formats.Audio
{
    /// <summary>
    /// P1.3 (p1next): the PS1 SPU's per-voice ADSR envelope (hardware; the games set it through SpuSetVoiceAttr
    /// !0x612E8 from the sample record's two words, HP1 !0x48228: record +0xC adsr1, +0xE adsr2; speech/music streams use
    /// 0x1F1F / 0x1FC8, !0x4995C). The generator runs at 44.1 kHz, independent of the voice pitch:
    /// adsr1 = attack exponential (bit 15), attack shift (14-10), attack step (9-8, increase 7-step), decay shift (7-4,
    /// exponential decrease, step -8), sustain level (3-0: (n+1) * 0x800); adsr2 = sustain exponential (15), sustain
    /// decrease (14), sustain shift (12-8), sustain step (7-6), release exponential (5), release shift (4-0, step -8).
    /// Each phase adds step &lt;&lt; max(0, 11 - shift) every 1 &lt;&lt; max(0, shift - 11) ticks; an exponential increase above
    /// 0x6000 waits four times as long; an exponential decrease scales the step by level / 0x8000.
    /// Level 0..0x7FFF.
    /// </summary>
    public sealed class SpuAdsr
    {
        public enum Phase { Attack, Decay, Sustain, Release, Off }

        readonly ushort _a1, _a2;
        public Phase State { get; private set; } = Phase.Attack;
        public int Level { get; private set; }
        int _wait;

        public SpuAdsr(ushort adsr1, ushort adsr2) { _a1 = adsr1; _a2 = adsr2; }

        public int SustainLevel => ((_a1 & 0xF) + 1) * 0x800;

        /// <summary>Key off: the release phase from the current level.</summary>
        public void KeyOff() { if (State != Phase.Off) { State = Phase.Release; _wait = 0; } }

        /// <summary>Advances one 44.1 kHz tick and returns the level.</summary>
        public int Tick()
        {
            bool exp, dec; int shift, step;
            if (State == Phase.Decay && Level <= SustainLevel) { State = Phase.Sustain; _wait = 0; }   // sustain level 0x8000: no decay at all
            switch (State)
            {
                case Phase.Attack: exp = (_a1 & 0x8000) != 0; dec = false; shift = _a1 >> 10 & 0x1F; step = 7 - (_a1 >> 8 & 3); break;
                case Phase.Decay: exp = true; dec = true; shift = _a1 >> 4 & 0xF; step = -8; break;
                case Phase.Sustain:
                    exp = (_a2 & 0x8000) != 0; dec = (_a2 & 0x4000) != 0; shift = _a2 >> 8 & 0x1F;
                    step = dec ? -8 + (_a2 >> 6 & 3) : 7 - (_a2 >> 6 & 3); break;
                case Phase.Release: exp = (_a2 & 0x20) != 0; dec = true; shift = _a2 & 0x1F; step = -8; break;
                default: return 0;
            }
            if (_wait > 0) { _wait--; }
            else
            {
                int cycles = 1 << Math.Max(0, shift - 11);
                int s = step << Math.Max(0, 11 - shift);
                if (exp && !dec && Level > 0x6000) cycles *= 4;
                if (exp && dec) s = s * Level >> 15;
                Level = Math.Clamp(Level + s, 0, 0x7FFF);
                _wait = cycles - 1;
            }
            switch (State)
            {
                case Phase.Attack: if (Level >= 0x7FFF) { State = Phase.Decay; _wait = 0; } break;
                case Phase.Decay: if (Level <= SustainLevel) { State = Phase.Sustain; _wait = 0; } break;
                case Phase.Release: if (Level == 0) State = Phase.Off; break;
            }
            return Level;
        }
    }
}
