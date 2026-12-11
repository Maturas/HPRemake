using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

// FB1126 T23 (hp3next, "Spongify is not implemented, cannot be cast"): HGame.SpongifyPad (work/hp3/src/HGame/
// SpongifyPad.uc), SpongifySpell.OnSpellHitHPawn, SpongifySheet's idle loop, SpongifyTarget, and the hero's bounce
// (HPCharacter.Tick / Landed / RemindSpongify, HPCharacter.uc 483-520).
// A pad waits (bEnableOnEvent: for its event; else disabled and hidden, vulnerable to Spongify); the spell enables it
// (the rug sheet rises fRaiseAmount at fRaiseSpeed, turning fRotationSpeed per tick), it stays enabled fTimeEnabled
// (unused with bRemind: the hero reminds), then goes down and disables. A hero landing on an enabled pad jumps and is
// launched: toward the pad's event target in fTimeToHitTarget (ComputeTrajectoryByTime) or along PadDir at PadSpeed,
// air control scaled, no landing damage next time.
// H3.CHK: PlayFX of the activate/bounce/deactivate anim groups and sound groups is ported. **Not ported (labelled):**
// the persistent state (SavePersistentData), the camera lock (SpongifyCamLockDelegate with
// bForceViewToTarget).
namespace HP.Game.HP3.HGame
{
    public partial class SpongifyPad
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            // SetCollision() with no arguments: UE2 takes the current flags for omitted ones (no change).
            if (!Event.IsNone)
                foreach (var a in AllActors<Actor>()) if (Event == a.Tag) { Target = a; break; }
            if (Target != null)
            {
                var Vel = RetractumTarget.TrajectoryByTime(this, Location, Target.Location, fTimeToHitTarget);
                PadSpeed = Vel.Size();
                PadDir = Vel.SafeNormal();
            }
            var Rot = PadDir.Rotation();
            Rot.Pitch = 0; Rot.Roll = 0;
            DesiredRotation = Rot;
            SetRotation(Rot);
            if (!SavedState.IsNone) GotoState(SavedState);
        }

        public virtual void SavePersistentData() { }      // HP3 saves: not ported
        public virtual void RestorePersistentData() { }

        public virtual Vector ProjectFuturePosition(float AtTime) => Location + PadDir * PadSpeed * AtTime + (PhysicsVolume != null ? PhysicsVolume.Gravity : new Vector(0f, 0f, -800f)) * AtTime;

        public override void Global_Destroyed()
        {
            TurnOffSpecialFX();
            base.Global_Destroyed();
        }

        public virtual bool Global_IsEnabled() => false;

        public virtual void TurnOnSpecialFX()
        {
            if (fxSheet == null)
            {
                fxSheet = Spawn(typeof(SpongifySheet), this, default, Location) as SpongifySheet;
                if (fxSheet != null)
                {
                    fxSheet.SSRotation = Rotation;
                    fxSheet.SSRotation.Yaw = (fxSheet.SSRotation.Yaw + (int)fRotationSpeed) & 65535;
                    fxSheet.SetRotation(fxSheet.SSRotation);
                }
            }
            if (fxSparkles == null && fxSparklesClass != null) fxSparkles = Spawn(fxSparklesClass, this, default, Location) as HP.Game.HP3.Engine.Emitter;
        }

        public virtual void TurnOffSpecialFX()
        {
            if (fxSparkles != null) { fxSparkles.Kill(); fxSparkles = null; }
            if (fxSheet != null) { fxSheet.Destroy(); fxSheet = null; }
        }

        public virtual void UpdateSpecialFX(float fTimeDelta, bool Update)
        {
            if (fxSheet == null) return;   // Accessed None in the original
            if (Update)
            {
                fxSheet.SSRotation.Yaw = (fxSheet.SSRotation.Yaw + (int)fRotationSpeed) & 65535;
                fxSheet.SetRotation(fxSheet.SSRotation);
                if (fxSparkles != null) { fxSparkles.SetRotation(fxSheet.Rotation); fxSparkles.SetLocation(fxSheet.Location); }
            }
            if (bBouncing)
            {
                float def = Hp3Game.Defaults<Actor>(fxSheet.GetType()).DrawScale;
                if (fxSheet.DrawScale > def) fxSheet.DrawScale = fxSheet.DrawScale - 4f * fTimeDelta;
                else { fxSheet.DrawScale = def; bBouncing = false; }
            }
        }

        /// <summary>SpongifyPad.OnBounce: the launch velocity (to the target in fTimeToHitTarget, else PadDir·PadSpeed),
        /// air control scaled, no landing damage next time; the sheet bounces; the bounce sound.</summary>
        public virtual void OnBounce(Actor Other)
        {
            Other.Velocity = Target != null ? RetractumTarget.TrajectoryByTime(this, Location, Target.Location, fTimeToHitTarget) : PadDir * PadSpeed;
            if (Other is Pawn p) p.AirControl *= fAirControlModifier;
            if (Other is HPHeroPawn hh) hh.bAllowTakeDamageOnNextLanding = false;
            if (fxSheet != null) fxSheet.DrawScale = Hp3Game.Defaults<Actor>(fxSheet.GetType()).DrawScale * 2f;
            bBouncing = true;
            bUsed = true;
            ActorFx.PlayFX(this, BounceAnim, BounceSounds, 61);   // H3.CHK: PlayFX as the script (played BounceSounds[0] only before; FxRandom draws)
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("stateGoingToEnabled");

        public partial class stateWaitForEvent
        {
            public override void BeginState(Actor a)
            {
                var s = (SpongifyPad)a;
                if (!s.bEnableOnEvent) s.GotoState("stateDisabled");
                else s.vulnerableToClass = null;
            }

            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var s = (SpongifyPad)a;
                s.vulnerableToClass = typeof(SpongifySpell);
                s.GotoState("stateDisabled");
            }
        }

        public partial class stateDisabled
        {
            public override void BeginState(Actor a)
            {
                var s = (SpongifyPad)a;
                s.vulnerableToClass = typeof(SpongifySpell);
                s.bHidden = true;
                s.DesiredRotation = Hp3Game.Defaults<Actor>(s.GetType()).Rotation;
                s.SetRotation(s.DesiredRotation);
                s.TurnOffSpecialFX();
                ActorFx.PlayFX(s, s.DeActivateAnim, s.DeActivateSounds, 62);   // H3.CHK (FxRandom draws)
            }

            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy)
            {
                if (!(spell is SpongifySpell)) return false;
                self.GotoState("stateGoingToEnabled");
                self.Global_OnHandleSpell(spell, vHitLocation, castedBy);
                return true;
            }
        }

        public partial class stateGoingToEnabled
        {
            public override void BeginState(Actor a)
            {
                var s = (SpongifyPad)a;
                s.vulnerableToClass = null;
                s.TurnOnSpecialFX();
                ActorFx.PlayFX(s, s.ActivateAnim, s.ActivateSounds, 63);   // H3.CHK (FxRandom draws)
                s.fxSheet?.SetLocation(s.Location);
            }

            public override bool IsEnabled(SpongifyPad self) => true;

            public override void Tick(Actor a, float fTimeDelta)
            {
                var s = (SpongifyPad)a;
                var sh = s.fxSheet;
                if (sh != null)
                {
                    float top = s.Location.Z + s.fRaiseAmount;
                    if (sh.Location.Z < top) sh.SetLocation(sh.Location + new Vector(0f, 0f, s.fRaiseSpeed * fTimeDelta));
                    else sh.SetLocation(s.Location + new Vector(0f, 0f, s.fRaiseAmount));
                }
                s.UpdateSpecialFX(fTimeDelta, true);
                if (s.fxSheet == null || (s.fxSheet.Rotation.Yaw == s.Rotation.Yaw && s.fxSheet.Location.Z == s.Location.Z + s.fRaiseAmount))
                    s.GotoState("stateEnabled");
            }
        }

        public partial class stateEnabled
        {
            public override void BeginState(Actor a)
            {
                var s = (SpongifyPad)a;
                s.fTimeLeft = 0f;
                s.bUsed = false;
            }

            public override bool IsEnabled(SpongifyPad self) => true;

            public override void Tick(Actor a, float fTimeDelta)
            {
                var s = (SpongifyPad)a;
                s.fTimeLeft += fTimeDelta;
                s.UpdateSpecialFX(fTimeDelta, false);
                if (s.fTimeLeft > s.fTimeEnabled)
                {
                    s.GotoState("stateGoingToDisabled");
                    if (!s.bUsed && s.bRemind) (s.Level.PlayerHeroActor as HPCharacter)?.RemindSpongify();
                }
            }
        }

        public partial class stateGoingToDisabled
        {
            public override bool IsEnabled(SpongifyPad self) => true;

            public override void Tick(Actor a, float fTimeDelta)
            {
                var s = (SpongifyPad)a;
                s.UpdateSpecialFX(fTimeDelta, true);
                var sh = s.fxSheet;
                if (sh != null)
                {
                    if (sh.Location.Z > s.Location.Z) sh.SetLocation(sh.Location - new Vector(0f, 0f, s.fRaiseSpeed * fTimeDelta));
                    else sh.SetLocation(s.Location);
                }
                if (s.fxSheet == null || (s.fxSheet.Rotation == s.Rotation && s.fxSheet.Location.Z == s.Location.Z))
                    s.GotoState("stateDisabled");
            }
        }
    }

    public partial class SpongifySpell
    {
        /// <summary>SpongifySpell.OnSpellHitHPawn: only a SpongifyPad, which handles the spell.</summary>
        public override bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation)
        {
            if (aHit is SpongifyPad pad) { pad.HandleSpell(this, vHitLocation); return true; }
            return false;
        }
    }

    public partial class SpongifySheet
    {
        public partial class StateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                ((SpongifySheet)a).LoopAnim("Idle");
                return Stop;
            }
        }
    }

    public partial class SpongifyTarget
    {
        public override void Global_PreBeginPlay() => SetCollision(false, false, false);
    }

    public partial class HPCharacter
    {
        /// <summary>HPCharacter.RemindSpongify: the reminder line (Lupin's "Spongify" hint) when bRemindSpongify.</summary>
        public virtual void RemindSpongify()
        {
            if (bRemindSpongify) DeliverLocalizedDialog(SpongifyRemindDialog, true);
        }

        /// <summary>The Tick part of HPCharacter: a pad touched on landing launches the hero (DoJump, OnBounce, an
        /// emote without subtitle).</summary>
        internal void TickSpongify()
        {
            if (HitSpongifyPad == null) return;
            if (HitSpongifyPad.IsEnabled() && Health > 0 && !IsControllingCreature())
            {
                DoJump(true);
                HitSpongifyPad.OnBounce(this);
                if (SpongifyFlyEmotes.Count > 0) DeliverLocalizedDialog(SpongifyFlyEmotes[Rand(SpongifyFlyEmotes.Count)], true, 0f, null, null, false, 0f, true);
            }
            HitSpongifyPad = null;
        }

        /// <summary>The Landed part of HPCharacter: an enabled pad among the touched actors is remembered.</summary>
        internal void LandedSpongify()
        {
            foreach (var t in Touching)
                if (t is SpongifyPad sp && sp.IsEnabled()) HitSpongifyPad = sp;
        }
    }
}
