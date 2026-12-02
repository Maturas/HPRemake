using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1.Tut1
{
    /// <summary>
    /// Hand port of Tut1.flipbarrel (work/hp1/src/Tut1/flipbarrel.uc), Quirrell's practice barrel in Lev_Tut1b: a
    /// baseChar that waits for Flipendo, then rolls along its station path (baseChar patrol, GroundSpeed 200, anim
    /// 'Roll') to the next baseStation, lands there and waits again (or waits forever / vanishes by the station's
    /// behaviour). Golden: tut1b_barrel (docs/specs/hp1-tut1-traces.md §4.5).
    /// </summary>
    public partial class flipbarrel
    {
        /// <summary>Tut1.flipbarrel.TakeDamage: ignored (empty).</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>state Tut1.flipbarrel.atStation (replaces baseChar's): turn to the station, stop, land sound, pause, next AI entry.</summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (flipbarrel)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        self.DesiredRotation = self.destP.Rotation;
                        self.LoopAnim("stop");
                        self.PlaySound("HPSounds.Hub1_sfx.chest_landing", SoundSlot.Misc);
                        self.Sleep(self.destP.aiData[self.stationNumber].PauseTime);
                        return 1;
                    case 1:
                        {
                            var d = self.destP.aiData[self.stationNumber];
                            self.stationDestination = d.stationDestination;
                            self.pathType = d.pathType;
                            self.firstPath = d.firstPath;
                            self.stationNumber = d.nextStationGroup;
                            var b = self.destP.aiData[self.stationNumber].Behavior;
                            // Each GotoState/destroy ends this code (UnrealScript leaves the frame's old code).
                            if (b == baseStation.EBehavior.BH_Idle1) { self.GotoState("waitforspell"); return Stop; }
                            if (b == baseStation.EBehavior.BH_Die) { self.Destroy(); return Stop; }
                            if (b == baseStation.EBehavior.BH_Idle2)
                            {
                                self.bProjTarget = false;
                                self.GotoState("justwaitforever");
                            }
                            else self.GotoState("patrol");
                            return Stop;
                        }
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.flipbarrel.justwaitforever: sleep 5 s forever.</summary>
        public partial class justwaitforever
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.Sleep(5f);
                return 0;
            }
        }

        /// <summary>auto state Tut1.flipbarrel.waitforspell: stand (walking physics) until Flipendo.</summary>
        public partial class waitforspell
        {
            /// <summary>
            /// Tut1.flipbarrel.waitforspell.TakeSpellEffect: Flipendo (exact class) starts the roll sound and the patrol.
            /// No return statement: false (the spell spawns no hit effects).
            /// </summary>
            public override bool TakeSpellEffect(baseChar self, baseSpell Spell)
            {
                if (Spell != null && Spell.GetType() == typeof(spellFlip))
                {
                    self.PlaySound("HPSounds.Hub1_sfx.barrel_roll_loop", SoundSlot.Misc);
                    self.GotoState("patrol");
                }
                return false;
            }

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.SetPhysics(EPhysics.PHYS_Walking); goto case 1;
                    case 1: a.Sleep(1f); return 1;
                }
                return Stop;
            }
        }
    }
}
