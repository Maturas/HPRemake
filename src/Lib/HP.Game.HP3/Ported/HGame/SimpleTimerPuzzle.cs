using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

// H3.22 (hp3content14): HGame.SimpleTimerPuzzle (work/hp3/src/HGame/SimpleTimerPuzzle.uc) — a timed run's clock: a trigger
// starts it (Active: the start sound, Timer after TargetTimeout, the HUD timer on player 1's hero), another trigger stops
// it (Inactive); out of time it plays its sound and sends GameLostEvent. bMakeAllSTPsInLevelGoInactiveWhenTriggered: a
// reset (triggering it stops every running clock). HP3_FA2Hermione's dragon gates (timer2–timer8, resettimer).
namespace HP.Game.HP3.HGame
{
    public partial class SimpleTimerPuzzle
    {
        /// <summary>Level.PlayerHeroActor's HUD (PlayerController(Level.PlayerHeroActor.Controller).myHUD as KWHud);
        /// null when the hero has no player controller (the original would read None).</summary>
        KWHud HeroHud() => Level?.PlayerHeroActor?.Controller is PlayerController pc ? Hp3Game.HudOf(pc) : null;

        public partial class Inactive
        {
            public override void BeginState(Actor self) { }

            /// <summary>Inactive.Trigger: a reset clock stops every Active one; else this one starts.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var s = (SimpleTimerPuzzle)self;
                if (s.bMakeAllSTPsInLevelGoInactiveWhenTriggered)
                {
                    foreach (var A in s.AllActors<SimpleTimerPuzzle>())
                        if (A.IsInState("Active")) A.Trigger(null, null);
                }
                else s.GotoState("Active");
            }
        }

        public partial class Active
        {
            /// <summary>Active.BeginState: the start sound (no 3D: not carried by HP.Sim's PlaySound, as elsewhere), the
            /// timer for TargetTimeout, the HUD timer.</summary>
            public override void BeginState(Actor self)
            {
                var s = (SimpleTimerPuzzle)self;
                if (!s.SFX_StartTimerSound.IsNone) s.PlaySound(s.SFX_StartTimerSound, SoundSlot.None);
                s.SetTimer(s.TargetTimeout, false);
                s.HeroHud()?.SetHudTimer(s, s.TargetTimeout, false);
            }

            public override void EndState(Actor self) => ((SimpleTimerPuzzle)self).HeroHud()?.ClearHudTimer();

            /// <summary>Active.Timer: (the hero in a cut scene and a grace time: wait that long again) the out-of-time
            /// sound, GameLostEvent, Inactive.</summary>
            public override void Timer(Actor self)
            {
                var s = (SimpleTimerPuzzle)self;
                if (s.fKeepWaitingThisMuchTimeIfPlayerIsInCutscene > 0f && s.Level?.PlayerHeroActor?.Controller is KWCutController)
                {
                    s.SetTimer(s.fKeepWaitingThisMuchTimeIfPlayerIsInCutscene, false);
                    return;
                }
                if (!s.SFX_OutOfTime.IsNone) s.PlaySound(s.SFX_OutOfTime, SoundSlot.None);
                s.TriggerEvent(s.GameLostEvent, s, null);
                s.GotoState("Inactive");
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("Inactive");
        }
    }
}
