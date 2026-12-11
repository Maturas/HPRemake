using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// hp3content11 (H3.20): the Shrieking Shack's charmed skeletons — HGame.CharmedSkeleton (work/hp3/src/HGame/
// CharmedSkeleton.uc: a pile of bones until triggered (stateStartInPile), rises (stateAppearOutOfFloor), walks at the
// hero (StateActive: KWAIController.DoMoveTo) and throws femurs (stateStartAttack: CharmedSkeletonSpell at the 'throw'
// notify); Rictusempra on its own takes an arm (stateLoseArm) then shatters it (stateShatter: it rises again unless the
// shatter is fatal); the heroes' combined cast (its embedded CompanionSpellTrigger) — or any shatter when the hero leads
// no companion — is fatal: EventToSendWhenDefeated and stateDead) and HGame.CharmedSkeletonSpell (the thrown femur:
// damage on touching a hero, gone on landing).
//
// Not the original (labelled):
//  * Animation channels: HP.Sim plays the main channel only (see Creatures.cs): the action-channel animations (Resurect,
//    throw, LoseArm, Defeated, Idle) play on the main channel and FinishAnim(ActionAnimationChannel) waits for them there;
//    AnimBlendParams/AnimBlendToAlpha are not modelled.
//  * Creatures.PostBeginPlay/Tick are the scoped CreaturesPostBeginPlay/CreaturesTick bodies (Creatures.cs); the skeleton's
//    RandomlyChangeAtts is empty (as the script), so nothing is re-rolled.
//  * GetBoneCoords('joint62'): HP.Sim's UE2 bone coordinates (Ue2GetBoneCoords); the pawn's location when the bone is
//    not found.
//  * Sounds play through PlaySound (presentation); their random picks are drawn as the script (Rand, RandRange), including
//    the original's duplicated 'case 0' labels (only the first sound of those switches can play).
namespace HP.Game.HP3.HGame
{
    public partial class CharmedSkeleton
    {
        /// <summary>CharmedSkeleton.PostBeginPlay: Super (Creatures'); the action channel's blend (not modelled); a 0.2 s
        /// repeating timer; the original location.</summary>
        public override void Global_PostBeginPlay()
        {
            CreaturesPostBeginPlay();
            SetTimer(0.2f, true);
            vOriginalLoc = Location;
        }

        /// <summary>Creatures.Tick (scoped, Creatures.cs).</summary>
        public override void Global_Tick(float DeltaTime) => CreaturesTick(DeltaTime);

        /// <summary>CharmedSkeleton.RandomlyChangeAtts: empty (the skeleton keeps its size and speed).</summary>
        public override void RandomlyChangeAtts(float randSeed) { }

        /// <summary>CharmedSkeleton.AddAnimNotifys: Super; ThrowProjectile at frame 38 of throw/ThrowSansArm; the bone
        /// sounds of Defeated.</summary>
        public override void AddAnimNotifys()
        {
            base.AddAnimNotifys();
            Hp3Game.AddNotifyUe2(this, "throw", 38f, "ThrowProjectile");
            Hp3Game.AddNotifyUe2(this, "ThrowSansArm", 38f, "ThrowProjectile");
            foreach (var f in new[] { 10.4f, 13.4f, 20.3f, 23.5f, 50.8f, 69.0f, 75.2f, 109.18f, 117.0f })
                Hp3Game.AddNotifyUe2(this, "Defeated", f, "LoudBone");
            foreach (var f in new[] { 30f, 37f, 42f, 47f, 137f, 161f })
                Hp3Game.AddNotifyUe2(this, "Defeated", f, "QuietBone");
        }

        public virtual void LoudBone() => PlayBoneLandSound(1000f);
        public virtual void QuietBone() => PlayBoneLandSound(0.5f);

        static readonly string[] BoneLandSounds = { "Character.HAR_foot_wood1", "Character.HAR_foot_wood2", "Character.HAR_foot_wood3", "Character.HAR_foot_metal3", "Character.HAR_foot_stone1", "Character.HAR_foot_stone2", "Character.HAR_foot_stone3" };

        /// <summary>CharmedSkeleton.PlayBoneLandSound: one of seven footstep sounds (pitch 0.6–1) and explosion06 at
        /// FClampScale(vol, 0.5, 1000, 0.2, 0.3) (pitch 0.8–1.2).</summary>
        public virtual void PlayBoneLandSound(float vol)
        {
            int i = Rand(7);
            PlaySound(new ObjRef("SoundEffects." + BoneLandSounds[i]), SoundSlot.None, vol, false, null, RandRange(0.6f, 1f));
            float t = Math.Clamp((vol - 0.5f) / (1000f - 0.5f), 0f, 1f);
            PlaySound(new ObjRef("SoundEffects.common.explosion06"), SoundSlot.None, 0.2f + t * (0.3f - 0.2f), false, null, RandRange(0.8f, 1.2f));
        }

        /// <summary>CharmedSkeleton.ChangeAnimation: GroundSpeed = GroundRunSpeed.</summary>
        public override void Global_ChangeAnimation() => GroundSpeed = GroundRunSpeed;

        /// <summary>CharmedSkeleton.PlayMoving: empty.</summary>
        public virtual void PlayMoving() { }

        /// <summary>CharmedSkeleton.Trigger: a log line only (stateStartInPile rises).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) { }

        /// <summary>CharmedSkeleton.OnHandleSpell_Rictusempra: false (the active states hand it to HandleRictusempra).</summary>
        public override bool Global_OnHandleSpell_Rictusempra(baseSpell spell, Vector vHitLocation) => false;

        /// <summary>CharmedSkeleton.HandleRictusempra: with the embedded companion target (the combined cast reaches the
        /// pawn through it) or an arm already lost: a fatal shatter; else it loses an arm.</summary>
        public virtual bool HandleRictusempra()
        {
            if (bEmbedCompanionCastTarget || IsInState("stateLoseArm") || bMissingArm)
            {
                bFatalShatter = true;
                GotoState("stateShatter");
            }
            else GotoState("stateLoseArm");
            return true;
        }

        /// <summary>CharmedSkeleton.OnEvent: Super.</summary>
        public override void Global_OnEvent(Name N) => base.Global_OnEvent(N);

        /// <summary>CharmedSkeleton.HandleOnEvent: a single (not combined) hit on the companion target: shatter (not
        /// fatal) when the arm is gone, else lose it.</summary>
        public virtual void HandleOnEvent(Name N)
        {
            if (N != "SpellTriggerTookSingleHit") return;
            if (IsInState("stateLoseArm") || bMissingArm)
            {
                bFatalShatter = false;
                GotoState("stateShatter");
            }
            else GotoState("stateLoseArm");
        }

        public override void Global_Timer() { }

        /// <summary>CharmedSkeleton.HandleTimer: the hero within fDetectDistance and TimeBetweenAttacks since the last
        /// attack: stateStartAttack.</summary>
        public virtual void HandleTimer()
        {
            var hero = Level.PlayerHeroActor;
            if (hero != null && VSize(hero.Location - Location) < fDetectDistance && Level.TimeSeconds - LastAttackTime > TimeBetweenAttacks)
                GotoState("stateStartAttack");
        }

        /// <summary>CharmedSkeleton.ThrowProjectile (the 'throw' notify): a femur from above the joint62 bone on a
        /// 30–40° arc (gravity −600) at the hero (±30, +10–30).</summary>
        public virtual void ThrowProjectile()
        {
            var hero = Level.PlayerHeroActor;
            if (hero == null) return;
            const float AlternateGrav = -600f;
            Vector origin; Rotator rot;
            if (Ue2GetBoneCoords("joint62", out var C)) { origin = C.Origin; rot = C.XAxis.Rotation(); }
            else { origin = Location; rot = Rotation; }   // not found: the pawn (labelled in the file note)
            origin.Z += 70f * DrawScale;
            float dx = RandRange(-30f, 30f), dy = RandRange(-30f, 30f), dz = RandRange(10f, 30f);
            var vDest = hero.Location + new Vector(dx, dy, dz);
            var V = Hp3Game.ComputeTrajectoryByAngle(origin, vDest, RandRange(30f, 40f), AlternateGrav);
            var A = FancySpawn(typeof(CharmedSkeletonSpell), null, default, origin, rot) as HPPawn;
            if (A == null) return;
            A.RotationRate.Pitch = (int)(A.RotationRate.Pitch * RandRange(0.8f, 1.2f));
            A.Velocity = V;
            A.ConstantAcceleration.Z = AlternateGrav - (PhysicsVolume?.Gravity.Z ?? -950f);
        }

        void SetCompanionTarget(bool on)
        {
            if (aCompanionSpellTrigger == null) return;
            aCompanionSpellTrigger.bProjTarget = on;
            aCompanionSpellTrigger.SetCollision(on, false, false);
        }

        void SetMovementAnims(Name n) { for (int i = 0; i < 4; i++) MovementAnims[i] = n; }

        static readonly string[] _begin = { "Begin" };

        public partial class stateStartInPile
        {
            /// <summary>stateStartInPile.BeginState: not a target, hidden unless bShowPileOfBones, the companion target and
            /// the pawn without collision, the pile animation.</summary>
            public override void BeginState(Actor a)
            {
                var self = (CharmedSkeleton)a;
                self.bProjTarget = false;
                if (!self.bShowPileOfBones) self.bHidden = true;
                self.SetCompanionTarget(false);
                self.SetCollision(false, false, false);
                self.LoopAnim("PileOfBones");
            }

            public override void EndState(Actor a) => ((CharmedSkeleton)a).bHidden = false;

            public override void PostLoadGame(KWPawn self, bool bLoadFromSaveGame)
            {
                self.Global_PostLoadGame(bLoadFromSaveGame);
                if (bLoadFromSaveGame) self.LoopAnim("PileOfBones");
            }

            /// <summary>stateStartInPile.Trigger: rise.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("stateAppearOutOfFloor");
        }

        public partial class stateAppearOutOfFloor
        {
            public override string[] Labels => _begin;

            /// <summary>Begin: shown; 0.1–0.7 s; the dust at its feet; collision and the companion target on; the rising
            /// sounds; Resurect (rate ResurectAnimRate × 0.7–1.2) to its end; a spell target; the attack clock (±0.5 s);
            /// idle; StateActive.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CharmedSkeleton)a;
                switch (pc)
                {
                    case 0:
                        self.bHidden = false;
                        self.Sleep(self.RandRange(0.1f, 0.7f));
                        return 1;
                    case 1:
                        if (self.EffectToSpawnOnCreate != null) self.Spawn(self.EffectToSpawnOnCreate, null, default, self.Location - new Vector(0f, 0f, self.CollisionHeight));
                        self.SetCollision(true, true, true);
                        self.SetCompanionTarget(true);
                        self.PlaySound(new ObjRef("SoundEffects.ambience.woods_creature03"), SoundSlot.None, 10000f, false, null, self.RandRange(0.8f, 1.2f));
                        // The original's two switches have three 'case 0' labels each: only ambience_spookycreature08 can play.
                        if (self.Rand(3) == 0) self.PlaySound(new ObjRef("SoundEffects.Creatures.ambience_spookycreature08"), SoundSlot.None, 10000f, false, null, self.RandRange(0.5f, 0.6f));
                        if (self.Rand(3) == 0) self.PlaySound(new ObjRef("SoundEffects.Creatures.ambience_spookycreature08"), SoundSlot.None, 10f, false, null, self.RandRange(0.5f, 0.6f));
                        self.PlayAnim("Resurect", self.ResurectAnimRate * self.RandRange(0.7f, 1.2f), 0f);
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.bProjTarget = true;
                        self.LastAttackTime = self.Level.TimeSeconds + self.RandRange(-0.5f, 0.5f);
                        self.LoopAnim("Idle", self.RandRange(0.8f, 1.2f), 0f);
                        self.GotoState("StateActive");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class StateActive
        {
            public override void BeginState(Actor a) { }   // AnimBlendToAlpha(ActionAnimationChannel, 0, 0.2): not modelled

            /// <summary>StateActive.EndState: stop; the controller's move ends (MoveTimer −1); idle (without the arm).</summary>
            public override void EndState(Actor a)
            {
                var self = (CharmedSkeleton)a;
                self.Acceleration = Vector.Zero;
                if (self.Controller != null) self.Controller.MoveTimer = -1f;
                self.PlayAnim(self.bMissingArm ? "IdleSansArm" : "Idle", self.fDefaultAnimRate);
            }

            public override bool OnHandleSpell_Rictusempra(HPPawn self, baseSpell spell, Vector vHitLocation) => ((CharmedSkeleton)self).HandleRictusempra();

            public override void OnEvent(KWPawn self, Name EventName)
            {
                var s = (CharmedSkeleton)self;
                s.Global_OnEvent(EventName);
                s.HandleOnEvent(EventName);
            }

            public override Vector FindNextMoveToLoc(CharmedSkeleton self) => self.Level.PlayerHeroActor?.Location ?? self.Location;

            public override void Timer(Actor self) => ((CharmedSkeleton)self).HandleTimer();

            public override string[] Labels => _begin;

            /// <summary>Begin: walk at the hero (KWAIController.DoMoveTo) until the move is done (polled every 0.1 s);
            /// wait 1.2–3.3 s; again.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CharmedSkeleton)a;
                switch (pc)
                {
                    case 0:
                        self.vNextMoveLoc = self.FindNextMoveToLoc();
                        self.KWAIController?.DoMoveTo(null, self.vNextMoveLoc);
                        goto case 1;
                    case 1:
                        if (self.KWAIController != null && !self.KWAIController.MoveToDone()) { self.Sleep(0.1f); return 1; }
                        self.Sleep(self.RandRange(1.2f, 3.3f));
                        return 0;
                }
                return Stop;
            }
        }

        public partial class stateStartAttack
        {
            public override void EndState(Actor a)
            {
                var self = (CharmedSkeleton)a;
                self.LastAttackTime = self.Level.TimeSeconds + self.RandRange(-0.5f, 0.5f);
            }

            public override bool OnHandleSpell_Rictusempra(HPPawn self, baseSpell spell, Vector vHitLocation) => ((CharmedSkeleton)self).HandleRictusempra();

            public override void OnEvent(KWPawn self, Name EventName)
            {
                var s = (CharmedSkeleton)self;
                s.Global_OnEvent(EventName);
                s.HandleOnEvent(EventName);
            }

            public override string[] Labels => _begin;

            /// <summary>Begin: stop; turn to the hero (KWAIController.DoTurnTo, polled every 0.1 s); throw (or throw
            /// without the arm) to its end; StateActive.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CharmedSkeleton)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Target = self.Level.PlayerHeroActor;
                        self.KWAIController?.DoTurnTo(self.Target);
                        goto case 1;
                    case 1:
                        if (self.KWAIController != null && !self.KWAIController.TurnToDone()) { self.Sleep(0.1f); return 1; }
                        self.PlayAnim(self.bMissingArm ? "ThrowSansArm" : "throw", self.fDefaultAnimRate);
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.GotoState("StateActive");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateLoseArm
        {
            public override bool OnHandleSpell_Rictusempra(HPPawn self, baseSpell spell, Vector vHitLocation) => ((CharmedSkeleton)self).HandleRictusempra();

            public override void OnEvent(KWPawn self, Name EventName)
            {
                var s = (CharmedSkeleton)self;
                s.Global_OnEvent(EventName);
                s.HandleOnEvent(EventName);
            }

            public override string[] Labels => _begin;

            /// <summary>Begin: the sounds; LoseArm to its end; idle without the arm; walks without it; StateActive.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CharmedSkeleton)a;
                switch (pc)
                {
                    case 0:
                        self.PlaySound(new ObjRef("SoundEffects.ambience.dementor_dooropen"), SoundSlot.None, 0.5f, false, null, self.RandRange(0.8f, 1.2f));
                        self.PlaySound(new ObjRef("SoundEffects.common.explosion06"), SoundSlot.None, 10f, false, null, self.RandRange(0.8f, 1.2f));
                        self.PlayAnim("LoseArm");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.LoopAnim("IdleSansArm", self.RandRange(0.8f, 1.2f), 0.2f);
                        self.bMissingArm = true;
                        self.SetMovementAnims("WalkSansArm");
                        self.GotoState("StateActive");
                        return Stop;
                }
                return Stop;
            }
        }

        static readonly string[] ShatterSounds = { "ambience_spookycreature10", "ambience_spookycreature14", "ambience_spookycreature16" };

        public partial class stateShatter
        {
            public override string[] Labels => _begin;

            /// <summary>Begin: a fatal shatter destroys the companion target; no collision; the sounds; Defeated;
            /// DelayBeforeSendDefeatedEvent; a hero leading no companion makes it fatal; fatal: EventToSendWhenDefeated;
            /// the animation's end; fatal: stateDead; else idle, TimeBeforeResurectMin–Max, the arm back, rise again.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CharmedSkeleton)a;
                switch (pc)
                {
                    case 0:
                        if (self.bFatalShatter && self.aCompanionSpellTrigger != null)
                        {
                            self.aCompanionSpellTrigger.Destroy();
                            self.aCompanionSpellTrigger = null;
                        }
                        self.SetCollision(false, false, false);
                        self.SetCompanionTarget(false);
                        self.Controller?.TurnToRot(self.Rotation);
                        self.PlaySound(new ObjRef("SoundEffects.ambience.dementor_flyingdoor"), SoundSlot.None, 0.4f, false, null, self.RandRange(0.8f, 1.2f));
                        self.PlaySound(new ObjRef("SoundEffects.common.explosion05"), SoundSlot.None, 1000f, false, null, self.RandRange(0.9f, 1.1f));
                        for (int k = 0; k < 2; k++)
                        {
                            int i = self.Rand(3);   // cases 3 and 4 of the original cannot be reached
                            self.PlaySound(new ObjRef("SoundEffects.Creatures." + ShatterSounds[i]), SoundSlot.None, 10000f, false, null, self.RandRange(0.5f, 0.6f));
                        }
                        self.PlayAnim("Defeated");
                        self.Sleep(self.DelayBeforeSendDefeatedEvent);
                        return 1;
                    case 1:
                        if (!((self.Level.PlayerHeroActor as KWPawn)?.IsLeadChar() ?? false)) self.bFatalShatter = true;
                        if (self.bFatalShatter) self.TriggerEvent(self.EventToSendWhenDefeated, self, self);
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (self.bFatalShatter) { self.GotoState("stateDead"); return Stop; }
                        self.LoopAnim("Idle", self.RandRange(0.8f, 1.2f), 0f);
                        self.Sleep(self.RandRange(self.TimeBeforeResurectMin, self.TimeBeforeResurectMax));
                        return 3;
                    case 3:
                        self.bMissingArm = false;
                        self.SetMovementAnims("Walk");
                        self.GotoState("stateAppearOutOfFloor");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateDead
        {
            public override void PostLoadGame(KWPawn self, bool bLoadFromSaveGame)
            {
                self.Global_PostLoadGame(bLoadFromSaveGame);
                if (bLoadFromSaveGame) self.Destroy();
            }

            /// <summary>stateDead.BeginState: a 3 s fade to transparent that destroys the skeleton (FadeActorDelegate).</summary>
            public override void BeginState(Actor a)
            {
                var self = (CharmedSkeleton)a;
                var fad = self.Spawn(typeof(FadeActorDelegate)) as FadeActorDelegate;
                fad?.Init(self, 0, 128, 128, 128, 3f, default, true);
            }
        }
    }

    public partial class CharmedSkeletonSpell
    {
        /// <summary>CharmedSkeletonSpell.Touch: Super; a hero takes Damage (momentum Velocity × Mass); the dust; gone.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (Other is HPHeroPawn) Hit(Other);
        }

        /// <summary>CharmedSkeletonSpell.Bump: as Touch (no Super).</summary>
        public override void Global_Bump(Actor Other)
        {
            if (Other is HPHeroPawn) Hit(Other);
        }

        void Hit(Actor Other)
        {
            if (bDeleteMe) return;
            Other.TakeDamage((int)Damage, Instigator, Location, Velocity * Mass, Name.None);
            Finished();
            Destroy();
        }

        /// <summary>CharmedSkeletonSpell.Landed: the dust; gone.</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            Finished();
            Destroy();
        }

        /// <summary>CharmedSkeletonSpell.Tick: Super; it rolls at RotationRate.Pitch.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (bDeleteMe) return;
            var R = Rotation;
            R.Roll = (int)(R.Roll + RotationRate.Pitch * DeltaTime);
            SetRotation(R);
        }

        /// <summary>CharmedSkeletonSpell.Finished: a Dustsmall here; bDestroyed.</summary>
        public virtual void Finished()
        {
            Spawn(typeof(Dustsmall));
            bDestroyed = true;
        }
    }
}
