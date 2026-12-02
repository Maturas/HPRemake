using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Harry's side of Wingardium Leviosa (M4.1; the prop's side is baseProps.Levitate.cs): forceHarrywing holds him in
    /// state wingspell while a prop levitates — he turns to face it, waves and re-casts at his (gone) reticle's victim
    /// every 0.3 s; the cast/jump buttons, the skip key or leaving the state make the prop stop.
    /// </summary>
    public partial class baseHarry
    {
        /// <summary>HPBase.baseHarry.forceHarrywing: focus the prop, PHYS_Rotating, state wingspell.</summary>
        public virtual void forceHarrywing(Actor Other)
        {
            focusActor = Other;
            SetPhysics(EPhysics.PHYS_Rotating);
            GotoState("wingspell");
        }

        /// <summary>HPBase.baseHarry state wingspell.</summary>
        public partial class wingspell
        {
            static void StopProp(baseHarry self)
            {
                if (self.focusActor is baseProps p && !p.bDeleteMe) p.bStopLevitating = true; // accessed none: no-op
            }

            /// <summary>HPBase.baseHarry.wingspell.Tick: nothing.</summary>
            public override void Tick(Actor self, float DeltaTime) { }

            /// <summary>HPBase.baseHarry.wingspell.AltFire (exec): stop the levitation.</summary>
            public override void AltFire(baseHarry self, float F) => StopProp(self);

            /// <summary>HPBase.baseHarry.wingspell.Fire (exec): stop the levitation.</summary>
            public override void Fire(baseHarry self, float F) => StopProp(self);

            /// <summary>HPBase.baseHarry.wingspell.EndState: stop the levitation.</summary>
            public override void EndState(Actor self) => StopProp((baseHarry)self);

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.baseHarry.wingspell code: Tick on, loop 'breath', PHYS_Rotating, 0.1 s; loop: turn to the prop
            /// (level with Harry), view = rotation; the skip key stops the prop; 'wave'; CastSpell at the reticle's victim
            /// (the reticle was destroyed, but its victim field is still read: the prop, now SPELL_WingSustain →
            /// SPELLPostLEV); 0.3 s; repeat.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (baseHarry)a;
                switch (pc)
                {
                    case 0: // begin:
                        self.Enable("Tick");
                        self.LoopAnim("breath");
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        self.Sleep(0.1f);
                        return 1;
                    case 1: // loop:
                        self.lookhere = LocationOf(self.focusActor);
                        self.lookhere.Z = self.Location.Z;
                        self.TurnTo(self.lookhere);
                        return 100;
                    case 100:
                        self.ViewRotation = self.Rotation;
                        if (self.bSkipKeyPressed) StopProp(self);
                        self.PlayAnim("wave");
                        {
                            // The reticle was destroyed by Cast, but a destroyed actor's variables stay readable in
                            // UnrealScript until the level's cleanup: rectarget.victim is still the prop (the original
                            // casts SPELLPostLEV at it every loop, w1@342..).
                            var victim = self.rectarget?.Victim;
                            (self.Weapon as baseWand)?.CastSpell(victim);
                        }
                        self.Sleep(0.3f);
                        return 1;
                }
                return Stop;
            }
        }
    }
}
