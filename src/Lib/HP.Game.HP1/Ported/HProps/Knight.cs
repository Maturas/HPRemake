using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.Knight (work/hp1/src/HProps/Knight.uc): the suits of armour of the entrance hall. Idle: look
    /// right/left in a loop (head squeaks when Harry is within 250); Flipendo (or a trigger) makes it wobble once.
    /// TakeSpellEffect returns false (the original's state function has no return value), so baseSpell spawns no hit
    /// effects on knights.
    /// </summary>
    public partial class Knight
    {
        /// <summary>HProps.Knight.Trigger: wobble unless already wobbling.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (!IsInState("stateWobble")) GotoState("stateWobble");
        }

        /// <summary>HProps.Knight auto state idle.</summary>
        public partial class Idle
        {
            /// <summary>HProps.Knight.idle.PlayHeadMoveSound: one of two squeaks when Harry is within 250 (Rand(2) only then).</summary>
            public override void PlayHeadMoveSound(Knight self)
            {
                if (self.PlayerHarry == null) return;
                if (Abs(VSize(self.Location - self.PlayerHarry.Location)) < 250f)
                {
                    switch (self.Rand(2))
                    {
                        case 0: self.PlaySound("HPSounds.Hub1_sfx.armor_head_move1"); break;
                        case 1: self.PlaySound("HPSounds.Hub1_sfx.armor_head_move2"); break;
                    }
                }
            }

            /// <summary>HProps.Knight.idle.TakeSpellEffect: baseProps' reaction, then wobble; returns false (no return statement).</summary>
            public override bool TakeSpellEffect(baseProps self, baseSpell Spell)
            {
                self.Global_TakeSpellEffect(Spell);
                self.GotoState("stateWobble");
                return false;
            }

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HProps.Knight.idle state code: look right, back, idle, look left, back, idle, repeat.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Knight)a;
                switch (pc)
                {
                    case 0: // Begin:
                    case 1: // loop:
                        self.PlayHeadMoveSound();
                        self.LoopAnim("IDLE2LOOKRIGHT", 1.0f, 0.0f);
                        self.FinishAnim(); return 10;
                    case 10: self.LoopAnim("LOOKRIGHT", 1.0f, 0.0f); self.Sleep(self.FRand() * 2f); return 11;
                    case 11: self.FinishAnim(); return 12;
                    case 12: self.PlayHeadMoveSound(); self.LoopAnim("LOOKRIGHT2IDLE", 1.0f, 0.0f); self.FinishAnim(); return 13;
                    case 13: self.LoopAnim("IDLE", 1.0f, 0.0f); self.Sleep(self.FRand() * 3f); return 14;
                    case 14: self.FinishAnim(); return 15;
                    case 15: self.PlayHeadMoveSound(); self.LoopAnim("IDLE2LOOKLEFT", 1.0f, 0.0f); self.FinishAnim(); return 16;
                    case 16: self.LoopAnim("LOOKLEFT", 1.0f, 0.0f); self.Sleep(self.FRand() * 2f); return 17;
                    case 17: self.FinishAnim(); return 18;
                    case 18: self.PlayHeadMoveSound(); self.LoopAnim("LOOKLEFT2IDLE", 1.0f, 0.0f); self.FinishAnim(); return 19;
                    case 19: self.LoopAnim("IDLE", 1.0f, 0.0f); self.Sleep(self.FRand() * 3f); return 20;
                    case 20: self.FinishAnim(); return 1;
                }
                return Stop;
            }
        }

        /// <summary>HProps.Knight state stateWobble.</summary>
        public partial class stateWobble
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HProps.Knight.stateWobble code: one of four clinks (Rand(4)), play 'wobble', back to idle.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Knight)a;
                switch (pc)
                {
                    case 0:
                        switch (self.Rand(4))
                        {
                            case 0: self.PlaySound("HPSounds.Hub1_sfx.Armour_Clinks_01"); break;
                            case 1: self.PlaySound("HPSounds.Hub1_sfx.Armour_Clinks_02"); break;
                            case 2: self.PlaySound("HPSounds.Hub1_sfx.Armour_Clinks_03"); break;
                            case 3: self.PlaySound("HPSounds.Hub1_sfx.Armour_Clinks_04"); break;
                        }
                        self.PlayAnim("wobble");
                        self.FinishAnim(); return 100;
                    case 100:
                        self.GotoState("idle");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
