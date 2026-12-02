using System;
using System.Collections.Generic;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H3.3 step 4 — HP3 spellcasting (docs/milestones/H3.3.md "Result (part 4)"): the cursor (kwGame.SelectCursor,
// HGame.HCursor, HGame.SpellCursor), the caster (HGame.HPCharacter/HPHeroPawn casting, HPHeroController.canCast), the wand
// (HGame.WeaponWand + the hero wands) and the spell projectile (HGame.baseSpell) hitting spell triggers
// (HGame.SpellTrigger: AlohomoraTrigger, RictusempraTrigger …). Hand ports of work/hp3/src/{kwGame,HGame}/*.uc.
// Presentation-only parts are not ported (labelled where they sit): gesture sprites/projector/particles (SpellGesture,
// DynamicProjector, SpellCursorEmitter, Wand/Fly/Hit emitters), the lumos light actor, sounds (Bink audio, H3D3).

namespace HP.Game.HP3.kwGame
{
    /// <summary>Hand port of kwGame.SelectCursor (work/hp3/src/kwGame/SelectCursor.uc): the line-of-sight cursor.</summary>
    public partial class SelectCursor
    {
        KWHeroController Hero => Player as KWHeroController;

        /// <summary>kwGame.SelectCursor.Setup: placed fCursorDistanceFromScreen in front of the camera; on/activated by default.</summary>
        public virtual void Setup()
        {
            var TargetOffset = new Vector(fCursorDistanceFromScreen, 0f, 0f);
            // (a camera not made yet: "Accessed None" in the script, the location stays)
            if (Hero != null && (Hero.Camera != null || !Hero.bUseBaseCam)) SetLocation(Hero.vCameraStart() + Rot(TargetOffset, Hero.rCameraRot()));
            TurnCursorOn(bOnByDefault);
            Activate(bActivatedByDefault);
            SetCollision(bIsActivated(), false, false);
        }

        public virtual void Global_Fire(float f)
        {
            if (Player != null && Hero != null && Hero.AllowFire()) GotoState("StateFiring");
        }

        public virtual void Global_AltFire(float f)
        {
            if (Player != null && Hero != null && Hero.AllowAltFire()) GotoState("StateAltFiring");
        }

        public virtual void Global_ReleasedFire() { }
        public virtual void Global_ReleasedAltFire() { }

        /// <summary>Reads fire from the controller that owns this cursor.</summary>
        public virtual bool PressingFire()
        {
            Player = Owner as PlayerController ?? Player ?? Hp3Game.GetHeroController(XLevel);
            return Player != null && Player.bFire != 0 && Player.Pawn != null;
        }

        public virtual bool PressingAltFire()
        {
            Player = Owner as PlayerController ?? Player ?? Hp3Game.GetHeroController(XLevel);
            return Player != null && Player.bAltFire != 0 && Player.Pawn != null;
        }

        public override void Global_Tick(float DeltaTime) { }
        public override void Global_PreBeginPlay() { Player = Owner as PlayerController; }
        public override void Global_PostBeginPlay() { Setup(); }

        public virtual void SetLOSDistance(float fNewDistance)
        {
            if (fNewDistance <= 0f) fNewDistance = 1500f;
            fLOS_Distance = fNewDistance;
        }

        /// <summary>kwGame.SelectCursor.CanCameraSeeYouInFOV: within LOS distance (+5 %) and within ±rOutsideFOV yaw of the camera.</summary>
        public virtual bool CanCameraSeeYouInFOV(int rOutsideFOV, Vector pos)
        {
            var Dir = pos - Hero.vCameraStart();
            if (Dir.Size() > (fLOS_Distance + AddDistFromPawn()) * 1.05f) return false;
            var r = Hero.rCameraRot();
            var OutsideFOV = new Rotator(0, r.Yaw - rOutsideFOV, 0);
            if (Vector.Dot(OutsideFOV.Vector(), Dir) > 0f)
            {
                OutsideFOV = new Rotator(0, r.Yaw + rOutsideFOV, 0);
                if (Vector.Dot(OutsideFOV.Vector(), Dir) > 0f) return true;
            }
            return false;
        }

        public virtual bool IsFacingTarget(Actor aTarget)
        {
            GetAxes(aTarget.Rotation, out var X, out _, out _);
            return Vector.Dot(Hero.rCameraRot().Vector(), X) < 0f;
        }

        public virtual bool bIgnoreActor(Actor HitActor, Vector Loc)
        {
            if (Player == null || Player.Pawn == null) return true;
            return HitActor == Player || HitActor == Hero.Camera || HitActor == Hero.Camera?.CamTarget || (HitActor == Player.Pawn && !bTargetSelf);
        }

        public virtual bool Global_IsValidTarget(Actor Other) => !bMustClickToTarget;

        /// <summary>kwGame.SelectCursor.AddDistFromPawn: with the BaseCam, the camera→pawn distance along the view.</summary>
        public virtual float AddDistFromPawn()
        {
            var vCameraDir = Hero.rCameraRot().Vector().SafeNormal();
            if (Hero.bUseBaseCam) return Vector.Dot(vCameraDir, Player.Pawn.Location - Hero.vCameraStart());
            return 0f;
        }

        /// <summary>
        /// kwGame.SelectCursor.UpdateCursorPosition: a 1-UU extent trace from the camera along its view (fLOS_Distance plus
        /// the camera→pawn distance); the first actor not ignored is the possible target and the cursor moves to the hit.
        /// </summary>
        public virtual void UpdateCursorPosition(bool bJustStopAtClosestPawnOrWall = false)
        {
            Player = Owner as PlayerController ?? Player;
            if (Hero == null || Player.Pawn == null || (Hero.bUseBaseCam && Hero.Camera == null)) return;
            aPossibleTarget = null;
            vLOS_Start = Hero.vCameraStart();
            var vCameraDir = Hero.rCameraRot().Vector().SafeNormal();
            vLOS_End = vLOS_Start + vCameraDir * (fLOS_Distance + AddDistFromPawn());
            // H3.9 T10, not the original (modern controls): the line starts at the shoulder pivot along the view (the
            // over-the-shoulder camera sits on it, so the crosshair is the aim); the original's length from the pawn.
            if (Hero.ModernActive)
            {
                vLOS_Start = Hero.ModernPivot();
                vLOS_End = vLOS_Start + Hero.ModernAimDir() * fLOS_Distance;
            }
            vLastValidHitPos = vLOS_End;
            vLOS_Dir = (vLOS_End - vLOS_Start).SafeNormal();
            foreach (var h in TraceActors(vLOS_End, vLOS_Start, new Vector(1f, 1f, 1f)))
            {
                if (h.Actor == null || bIgnoreActor(h.Actor, h.Location)) continue;
                aPossibleTarget = h.Actor;
                vHitLocation = h.Location;
                vHitNormal = h.Normal;
                vLastValidHitPos = h.Location;
                break;
            }
            vLOS_End = vLastValidHitPos;
            SetLocation(vLOS_End);
        }

        public virtual void TurnCursorOn(bool bTurnOn) { bCursorOn = bTurnOn; }
        public virtual void Activate(bool bActivate) { bActivated = bActivate; }
        public virtual bool bIsActivated() => bActivated;

        public partial class StateFiring
        {
            public override void ReleasedFire(SelectCursor self) => self.GotoState("StateIdle");
            public override bool IsValidTarget(SelectCursor self, Actor Other)
                => Other.bMustClickToTarget && !self.bReadyToTargetClickOnly ? false : self.Global_IsValidTarget(Other);
        }

        public partial class StateAltFiring
        {
            public override void ReleasedAltFire(SelectCursor self) => self.GotoState("StateIdle");
        }
    }

    public partial class KWHeroController
    {
        /// <summary>kwGame.KWHeroController.makeCursor: spawns DefaultSelectCursorType owned by the controller.</summary>
        public virtual void makeCursor()
        {
            if (Cursor == null && DefaultSelectCursorType != null) Cursor = Spawn(DefaultSelectCursorType, this) as SelectCursor;
            if (Cursor != null) Cursor.Player = this;
        }

        /// <summary>kwGame.KWHeroController.AllowFire / AllowAltFire: the pawn's.</summary>
        public virtual bool AllowFire() => KWPawn != null && KWPawn.AllowFire();
        public virtual bool AllowAltFire() => KWPawn != null && KWPawn.AllowAltFire();
    }

    public partial class KWPawn
    {
        public virtual bool Global_AllowFire() => true;
        public virtual bool Global_AllowAltFire() => true;
        public virtual void Global_PressedFire() { }
        public virtual void ReleasedFire() { }
        public virtual void ReleasedAltFire() { }

        /// <summary>
        /// UE2 Actor.AddNotify(MeshAnim, Sequence, Frame, Notify) on the pawn's mesh: the notify is added to the
        /// sequence's notify list (time = Frame / NumFrames, the UE1 notify convention HP.Sim plays), once.
        /// **Not the original (approximation):** HP.Sim's single animation channel fires it when the sequence plays on the
        /// main channel (UE2: on whichever channel plays it).
        /// </summary>
        public void AddNotifyUe2(Name Sequence, float Frame, Name Notify)
            => XLevel?.Ue2AddNotify(Mesh, Sequence, Frame, Notify, anyTime: true);   // logged for snapshots (H3.11)
    }
}

namespace HP.Game.HP3.HGame
{
    /// <summary>Hand port of HGame.HCursor (work/hp3/src/HGame/HCursor.uc).</summary>
    public partial class HCursor
    {
        public override void Global_Fire(float f) { GotoState("StateFiring"); }
        public override void Global_AltFire(float f) { GotoState("StateAltFiring"); }
    }

    /// <summary>
    /// Hand port of HGame.SpellCursor (work/hp3/src/HGame/SpellCursor.uc): hold fire to aim (StateFiring: the cursor
    /// collides and follows the line of sight), touching an actor the hero has the spell for (vulnerableToClass) locks
    /// on (StateLockedOn, the pawn chooses that spell), releasing fire casts it (HPCharacter.castSpell), StatePostCast.
    /// **Not ported (presentation):** gesture sprites (SpellGesture) and their placement (CalcGestureLocation only
    /// computes), the gesture projector, cursor particles, locked-on sounds.
    /// </summary>
    public partial class SpellCursor
    {
        HPHeroController HeroC => Player as HPHeroController;
        HPCharacter Caster => Player?.Pawn as HPCharacter;

        public override void Global_PostBeginPlay()
        {
            Setup();
            // H3.7 T5 (the spell symbol): SpellGestures[0] = CreateGesture(). Not ported (presentation, labelled): the
            // DynamicProjector ProjGesture that also projects the icon onto the surfaces around the target.
            SetGestureCount(1);
        }

        /// <summary>HGame.SpellCursor.CreateGesture: Spawn(class'SpellGesture') (no owner).
        /// FB1126 T19: UE2's execSpawn passes the optional SpawnOwner as given (None here); HP.Sim's Spawn defaults the
        /// owner to the spawner, and SpellGesture is PHYS_Trailer, so the gestures trailed the cursor's location every tick
        /// and the cursor's MoveSmooth toward each gesture's place (in front of the target, on the turning circle when
        /// companions cast) was undone: three gestures drawn as one, on the cursor. The gesture is left without an owner,
        /// as the original (physTrailer does nothing without one).</summary>
        public virtual SpellGesture CreateGesture()
        {
            var g = Spawn(typeof(SpellGesture)) as SpellGesture;
            if (g != null && g.Owner == this) g.SetOwner(null);
            return g;
        }

        /// <summary>HGame.SpellCursor.bIgnoreActor: the pawn itself, actors that are neither spell targets nor world
        /// geometry (LevelInfo, target movers count), and anything behind the pawn.</summary>
        public override bool bIgnoreActor(Actor HitActor, Vector HitLoc)
        {
            if (Player?.Pawn == null) return true;
            GetAxes(Player.Pawn.Rotation, out var X, out _, out _);
            if ((HitActor == Player.Pawn && !bTargetSelf)
                || (!HitActor.bProjTarget && !HitActor.bWorldGeometry && !(HitActor is LevelInfo) && !(HitActor is Mover m && m.bProjTargetMover))
                || Vector.Dot(X, HitLoc - Player.Pawn.Location) <= 0f)
                return true;
            return false;
        }

        public override void Global_AltFire(float f) { }

        public override void Activate(bool bActivate)
        {
            bActivated = bActivate;
            // CursorParticles (SpellCursorEmitter): presentation, not ported.
            if (!bActivate) TurnOffSpellGestureFX();
            SetCollision(bActivate, false, false);
            if (!bActivate) SetSpellChargeFactor(0f);
        }

        public virtual bool Global_canCast() => HeroC != null && HeroC.canCast();
        public virtual bool CanCastAim() => HeroC != null && HeroC.CanCastAim();

        public virtual void SetSpellChargeFactor(float factor)
        {
            chargeFactor = factor;
            RotationRate = new Rotator((int)((factor + 1f) * 5000f), 0, 0);
        }

        public override void Global_Touch(Actor Other)
        {
            if (IsValidTarget(Other)) lockOn(Other);
        }

        /// <summary>HGame.SpellCursor.IsValidTarget: within the target's reaction distance of the player hero, a spell
        /// target (vulnerableToClass, bProjTarget, colliding) whose spell the caster has; an inactive Trigger is not.</summary>
        public override bool Global_IsValidTarget(Actor Other)
        {
            var targetVulnerableClass = Other.vulnerableToClass;
            // Each local player casts using their own position, including when another hero leads the story.
            var hero = Caster as HPHeroPawn ?? XLevel.Level.PlayerHeroActor;
            if (Other is HPPawn hp && hero != null && hp.fMaxDistanceForReaction > 0f && hp.fMaxDistanceForReaction < (Other.Location - hero.Location).Size()) return false;
            if (Other is SpellTrigger st && hero != null && st.fMaxDistanceForReaction > 0f && st.fMaxDistanceForReaction < (Other.Location - hero.Location).Size()) return false;
            if (targetVulnerableClass != null && Other.bProjTarget && Other.bCollideActors && Caster != null && Caster.HasSpell(targetVulnerableClass))
            {
                if (Other is Trigger t && !t.bInitiallyActive) return false;
                return true;
            }
            return false;
        }

        public virtual Actor LookForTarget() => aPossibleTarget;

        /// <summary>HGame.SpellCursor.SetGestureCount: extra gestures are hidden and killed, missing ones created.</summary>
        public virtual void SetGestureCount(int Count)
        {
            if (SpellGestures.Count > Count)
            {
                for (int i = Count; i < SpellGestures.Count; i++) { SpellGestures[i]?.playLockedOn(false); SpellGestures[i]?.Kill(); }
                SpellGestures.RemoveRange(Count, SpellGestures.Count - Count);
            }
            else
                for (int i = SpellGestures.Count; i < Count; i++) SpellGestures.Add(CreateGesture());
        }
        public virtual void Global_AddGesture() { SetGestureCount(SpellGestures.Count + 1); }
        public virtual void RemoveGesture() { SetGestureCount(Math.Max(SpellGestures.Count - 1, 1)); }

        /// <summary>HGame.SpellCursor.unLock: the target and caster are told, the spell choice is cleared.</summary>
        public virtual void unLock()
        {
            if (aCurrentTarget == null) return;
            aCurrentTarget = null;
            Caster?.ChooseSpell(null, true);
            TurnOffSpellGestureFX();
            StopLockedOnSoundLoop();
            Caster?.playLockedOn(false, null);
            (Player?.Pawn as KWPawn)?.OnEvent("CursorLockOff");
        }

        /// <summary>HGame.SpellCursor.lockOn: the caster chooses the target's spell (else back to StateFiring); the
        /// target's EventToSendOnSpellTarget fires; StateLockedOn.</summary>
        public virtual void lockOn(Actor TargetActor)
        {
            if (Caster == null || !Caster.ChooseSpell(TargetActor.vulnerableToClass))
            {
                unLock();
                GotoState("StateFiring");
                return;
            }
            aCurrentTarget = TargetActor;
            for (int i = 0; i < SpellGestures.Count; i++)
            {
                vDesiredGestLoc = CalcGestureLocation(TargetActor, 0f, i, SpellGestures.Count);
                SpellGestures[i]?.SetRotation((-vLOS_Dir).Rotation());
            }
            if (SpellGestures.Count == 0) vDesiredGestLoc = CalcGestureLocation(TargetActor, 0f, 0, 1);
            Caster.playLockedOn(true, aCurrentTarget);
            var camTarget = (Player as KWHeroController)?.Camera?.CamTarget;
            TurnOnSpellGestureFX(aCurrentTarget.vulnerableToClass, camTarget != null ? camTarget.Location : TargetActor.Location, fFinalGestureDistance * aCurrentTarget.SizeModifier);
            (Player.Pawn as KWPawn)?.OnEvent("CursorLockOn");
            Name ev = Name.None;
            if (TargetActor is HPPawn hp) ev = hp.EventToSendOnSpellTarget;
            else if (TargetActor is SpellTrigger st) ev = st.EventToSendOnSpellTarget;
            if (!ev.IsNone) foreach (var A in AllActors<Actor>(ev)) A.Trigger(this, TargetActor as Pawn);
            GotoState("StateLockedOn");
        }

        public virtual void ChangeSpell(Type NewClass)
        {
            if (Caster == null || !Caster.ChooseSpell(NewClass))
            {
                unLock();
                GotoState("StateFiring");
                return;
            }
            foreach (var g in SpellGestures) g?.ChangeGesture(NewClass);
        }

        /// <summary>HGame.SpellCursor.CalcGestureLocation: the gesture point in front of the target (several: on a turning circle),
        /// toward the camera (fFinalGestureDistance from the target's size). The gesture itself is not drawn.</summary>
        public virtual Vector CalcGestureLocation(Actor TargetActor, float dtime, int gestureIndex, int totalGestures)
        {
            if (TargetActor == null || Player == null) return Vector.Zero;
            float fTargetDepth = TargetActor.CollisionRadius * 2.2f * TargetActor.SizeModifier;
            float fTargetWidth = fTargetDepth;
            fFinalGestureDistance = (fTargetDepth < fTargetWidth ? fTargetDepth : fTargetWidth) * 0.5f + 2f + TargetActor.GestureDistance;
            vGestureOffset = new Vector(fFinalGestureDistance, 0f, 0f);
            // FB1126 T19: several gestures (companions casting with the leader) circle the target: the cursor turns by
            // its RotationRate and each gesture sits 30 UU out at its share of the circle.
            if (totalGestures > 1)
            {
                var rr = RotationRate;
                SetRotation(new Rotator(Rotation.Pitch + (int)(rr.Pitch * dtime), Rotation.Yaw + (int)(rr.Yaw * dtime), Rotation.Roll + (int)(rr.Roll * dtime)));
                var rel = Rotation;
                rel.Yaw += 16384;
                rel.Pitch += (int)(gestureIndex * (65536f / totalGestures));
                vGestureOffset += rel.Vector() * 30f;
            }
            else SetRotation(new Rotator(0, 0, 0));
            var basis = LookForTarget() == TargetActor ? Location : TargetActor.Location;
            var hero = Player as KWHeroController;
            return basis + Rot(TargetActor.CentreOffset, TargetActor.Rotation) - (hero != null ? Rot(vGestureOffset, hero.rCameraRot()) : vGestureOffset);
        }

        public virtual void OnFinishedCast() { GotoState("StateIdle"); }
        public virtual void StartLockedOnSoundLoop() { }
        public virtual void StopLockedOnSoundLoop() { AmbientSound = ObjRef.None; }
        /// <summary>HGame.SpellCursor.TurnOnSpellGestureFX: hidden gestures start at <paramref name="vLocation"/> (the camera
        /// target) facing the camera; every gesture shows the spell's icon (ChangeGesture). The projector: not ported.</summary>
        public virtual void TurnOnSpellGestureFX(Type spellClass, Vector vLocation, float fFXSize)
        {
            if (fFXSize < 50f) fFXSize = 50f;
            else if (fFXSize > 100f) fFXSize = 100f;
            var hero = Player as KWHeroController;
            foreach (var g in SpellGestures)
            {
                if (g == null) continue;
                if (g.bHidden)
                {
                    g.SetLocation(vLocation);
                    if (hero != null) g.SetRotation(hero.rCameraRot());
                }
                g.ChangeGesture(spellClass);
                g.SetSizeModifier(fFXSize);
                g.playLockedOn(true);
                g.SetSpellChargeFactor(chargeFactor);
            }
        }

        /// <summary>HGame.SpellCursor.TurnOffSpellGestureFX: every gesture hidden, back to one.</summary>
        public virtual void TurnOffSpellGestureFX()
        {
            foreach (var g in SpellGestures) g?.playLockedOn(false);
            SetGestureCount(1);
            CoopGestures = 0;   // FB1126 T19 co-op rule (not the original): back to the cursor's own gesture
        }
        public virtual void SetSparklesLockedOn() { }

        public partial class StateIdle
        {
            public override void BeginState(Actor a)
            {
                var self = (SpellCursor)a;
                self.unLock();
                self.Activate(false);
                if (self.Player?.Pawn is HPCharacter c) c.StopCasting();
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpellCursor)a;
                if (self.PressingFire()) self.Fire();
            }

            public override void Fire(SelectCursor a, float f)
            {
                var self = (SpellCursor)a;
                if (self.CanCastAim()) self.GotoState("StateFiring");
            }
        }

        public partial class StateFiring
        {
            public override void BeginState(Actor a)
            {
                var self = (SpellCursor)a;
                self.Caster?.StartCasting();
                self.Activate(true);
                self.unLock();
                self.bReadyToTargetClickOnly = true;
                self.SetTimer(self.fClickTimeThreshold, false);
            }

            /// <summary>The state code "bReadyToTargetClickOnly = true; Sleep(fClickTimeThreshold); … = false" as a timer.</summary>
            public override void Timer(Actor a) { ((SpellCursor)a).bReadyToTargetClickOnly = false; }

            /// <summary>
            /// ReleasedFire, inherited from kwGame.SelectCursor.StateFiring (an UnrealScript state of the same name in a
            /// subclass extends the parent class's state): back to StateIdle, whose BeginState stops the pawn's casting.
            /// H3.9 T8 (owner feedback FB1119 T8, "after casting the wand VFX gets stuck"): the scaffold's
            /// SpellCursor.StateFiring does not derive from SelectCursor.StateFiring, so a release with nothing locked on
            /// fell to the empty global ReleasedFire — the hero stayed in StateCasting (wand readied) and the wand's charge
            /// effect (WandEmitter) stayed on until the next lock.
            /// </summary>
            public override void ReleasedFire(SelectCursor self) => self.GotoState("StateIdle");


            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpellCursor)a;
                if (!self.PressingFire()) { self.ReleasedFire(); if (!self.IsInState("StateFiring")) return; }
                foreach (var A in self.Touching) if (A != null) { self.Touch(A); if (!self.IsInState("StateFiring")) return; }
            }

            public override void Touch(Actor a, Actor Other)
            {
                var self = (SpellCursor)a;
                if (self.IsValidTarget(Other)) self.lockOn(Other);
            }

            public override bool IsValidTarget(SelectCursor a, Actor Other)
                => Other.bMustClickToTarget && !a.bReadyToTargetClickOnly ? false : a.Global_IsValidTarget(Other);
        }

        /// <summary>SpellCursor.StateAltFiring: ReleasedAltFire inherited from kwGame.SelectCursor.StateAltFiring (H3.9 T8,
        /// as StateFiring above).</summary>
        public partial class StateAltFiring
        {
            public override void ReleasedAltFire(SelectCursor self) => self.GotoState("StateIdle");
        }

        public partial class StateLockedOn
        {
            public override bool canCast(SpellCursor self) => self.HeroC != null && self.HeroC.canCast();

            public override void Touch(Actor a, Actor Other)
            {
                var self = (SpellCursor)a;
                if (Other != self.aCurrentTarget && self.IsValidTarget(Other)) self.lockOn(Other);
            }

            public override void AddGesture(SpellCursor self)
            {
                self.SetGestureCount(self.SpellGestures.Count + 1);
                if (self.aCurrentTarget == null) return;
                for (int i = 0; i < self.SpellGestures.Count; i++)
                {
                    self.vDesiredGestLoc = self.CalcGestureLocation(self.aCurrentTarget, 0f, i, self.SpellGestures.Count);
                    self.SpellGestures[i]?.SetRotation((-self.vLOS_Dir).Rotation());
                }
                var camTarget = (self.Player as KWHeroController)?.Camera?.CamTarget;
                self.TurnOnSpellGestureFX(self.aCurrentTarget.vulnerableToClass, camTarget != null ? camTarget.Location : self.aCurrentTarget.Location,
                                          self.fFinalGestureDistance * self.aCurrentTarget.SizeModifier);
            }

            public override bool IsValidTarget(SelectCursor a, Actor Other)
                => Other.bMustClickToTarget && !a.bReadyToTargetClickOnly ? false : a.Global_IsValidTarget(Other);

            public override void ReleasedFire(SelectCursor a)
            {
                var self = (SpellCursor)a;
                if (self.canCast() && self.aCurrentTarget != null) self.Caster.castSpell(self.aCurrentTarget, self.vTargetOffset, self.aCurrentTarget.vulnerableToClass);
                else self.unLock();
                self.GotoState("StatePostCast");
            }

            public override void BeginState(Actor a) { ((SpellCursor)a).StartLockedOnSoundLoop(); }
            public override void EndState(Actor a) { ((SpellCursor)a).StopLockedOnSoundLoop(); }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpellCursor)a;
                if (!self.PressingFire()) { self.ReleasedFire(); return; }
                if (self.aCurrentTarget == null || self.aCurrentTarget.bDeleteMe || !self.CanCameraSeeYouInFOV(10923, self.aCurrentTarget.Location) || !self.IsValidTarget(self.aCurrentTarget))
                {
                    self.unLock();
                    self.GotoState("StateFiring");
                    return;
                }
                if (self.LastLockedOnClass != self.aCurrentTarget.vulnerableToClass) self.ChangeSpell(self.aCurrentTarget.vulnerableToClass);
                if (self.aCurrentTarget == null) return;
                self.LastLockedOnClass = self.aCurrentTarget.vulnerableToClass;
                if (self.SpellGestures.Count == 0) self.vDesiredGestLoc = self.CalcGestureLocation(self.aCurrentTarget, DeltaTime, 0, 1);
                for (int i = 0; i < self.SpellGestures.Count; i++)
                {
                    var g = self.SpellGestures[i];
                    self.vDesiredGestLoc = self.CalcGestureLocation(self.aCurrentTarget, DeltaTime, i, self.SpellGestures.Count);
                    if (g == null) continue;
                    if (self.canCast()) g.SetReadyToCast(true, self.aCurrentTarget.CollisionRadius);
                    else g.SetReadyToCast(false);
                    g.SetRotation((-self.vLOS_Dir).Rotation());
                    g.MoveSmooth((self.vDesiredGestLoc - g.Location) * (self.fGestureSpeedFactor * DeltaTime));
                }
                self.CoopGestureTick();
            }
        }

        /// <summary>FB1126 T19 co-op rule (not the original; H3D1, docs/specs/coop-rules.md §10): the extra gestures this
        /// cursor carries for other players locked on the same CompanionSpellTrigger.</summary>
        public int CoopGestures;

        /// <summary>
        /// FB1126 T19 co-op rule (not the original). In the original only AI companions join a triple cast, each adding a
        /// gesture to the leader's cursor (HPCompanionController.stateCOCSTCast AddGesture). With several players, a
        /// player-controlled hero is not an HPCompanionController, so every player's own cursor drew its own single
        /// gesture at the same place in front of the target (one sign). Now, at a CompanionSpellTrigger, the leading
        /// player's cursor carries one more gesture per other player locked on the same trigger (the original's circle,
        /// one gesture per caster), and those players' own gestures are hidden while the leader is locked on it.
        /// Single player: nothing changes.
        /// </summary>
        public virtual void CoopGestureTick()
        {
            if (!(aCurrentTarget is CompanionSpellTrigger target) || !(Player is PlayerController me)) return;
            int players = 0, others = 0;
            SpellCursor leadCursor = Hp3Game.GetHeroController(XLevel)?.Cursor as SpellCursor;
            foreach (var pc in AllActors<HPHeroController>())
            {
                if (pc.bDeleteMe || pc.Pawn == null || pc.PlayerIndex < 0) continue;
                players++;
                if (pc != me && pc.Cursor is SpellCursor c && c.aCurrentTarget == target && c.IsInState("StateLockedOn")) others++;
            }
            if (players < 2) return;
            if (leadCursor == this)
            {
                while (CoopGestures < others) { CoopGestures++; AddGesture(); }
                while (CoopGestures > others) { CoopGestures--; RemoveGesture(); }
            }
            else if (leadCursor != null && leadCursor.aCurrentTarget == target && leadCursor.IsInState("StateLockedOn"))
                foreach (var g in SpellGestures) g?.SetReadyToCast(false);
        }

        public partial class StatePostCast
        {
            public override void BeginState(Actor a)
            {
                var self = (SpellCursor)a;
                self.Activate(false);
                self.SetTimer(self.fMinTimeBetweenCasts, false);
            }

            public override void EndState(Actor a) { ((SpellCursor)a).unLock(); }
            public override void Timer(Actor a) { }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpellCursor)a;
                if (self.PressingFire()) self.Fire();
                else self.ReleasedFire();
            }

            public override void Fire(SelectCursor a, float f)
            {
                var self = (SpellCursor)a;
                if (self.CanCastAim()) self.GotoState("StateFiring");
            }

            public override void ReleasedFire(SelectCursor a)
            {
                var self = (SpellCursor)a;
                if (self.CanCastAim()) self.GotoState("StateIdle");
            }
        }
    }

    public partial class HPHeroController
    {
        /// <summary>HGame.HPHeroController.canCast / CanCastAim: the HPCharacter pawn's (aiming also needs no stasis).</summary>
        public virtual bool canCast() => Pawn is HPCharacter c && c.canCast();
        public virtual bool CanCastAim() => Pawn is HPCharacter c && !bStasis && c.CanCastAim();
    }
}
