using System;
using System.Collections.Generic;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// H3.5 (hp3dev6): HGame.ImpCombatManager (work/hp3/src/HGame/ImpCombatManager.uc) — the imp rooms' fights: the imps found
// at the fight's start get the manager's cracker/throw tweaks and are woken; they attack NumImpsToAttackPerWave at a time,
// the next wave when the current one is beaten; the boss-defeated event when none is left.
namespace HP.Game.HP3.HGame
{
    public partial class HPCharacter
    {
        public partial class statePickupItem
        {
            public override void BeginState(Actor actor) => base.BeginState(actor);
            public override void Tick(Actor actor, float delta)
            {
                base.Tick(actor, delta);
                var pawn = (HPCharacter)actor;
                if (pawn.Controller != null && pawn.IsInState("statePickupItem")) pawn.Controller.DesiredRotation = pawn.Rotation;
            }
            public override bool CanCastAim(HPCharacter self) => false;
            public override bool canCast(HPCharacter self) => false;
        }

        public partial class StateCarryItem
        {
            public override bool CanCastAim(HPCharacter self) => false;
            public override bool canCast(HPCharacter self) => false;
        }

        public partial class stateThrowItem
        {
            public override bool CanCastAim(HPCharacter self) => false;
            public override bool canCast(HPCharacter self) => false;
        }
    }

    public partial class HPHeroPawn
    {
        internal void StartCrackerAnimation(Name sequence, float rate, float startFrame, float blendTime)
        {
            AddAnimNotifys();
            if (XLevel?.Anims == null || !XLevel.Anims.TryGetSequence(Mesh, sequence, out var info) || info.NumFrames <= 0)
            {
                CastChSeq1 = Name.None;
                return;
            }
            CastPlayAnim(CastChannelNumber(1), sequence, rate, false);
            CastChFrame1 = startFrame / info.NumFrames;
            CastAnimBlendToAlpha(CastChannelNumber(1), 1f, blendTime);
        }

        public virtual void HPHeroObjectPickup()
        {
            if (!IsInState("statePickupItem") || aHolding != null || ActorToCarry is not WizardCracker cracker
                || cracker.bDeleteMe || cracker.IsHeldByPlayer() || !cracker.bOnGround) return;
            if (!AttachToBone(cracker, PickupBoneName)) return;
            aHolding = cracker;
            cracker.hp = this;
            cracker.SetOwner(this);
            cracker.SetPhysics(EPhysics.PHYS_None);
            cracker.SetCollision(false, false, false);
            cracker.RelativeLocation = cracker.HoldingLocOffset;
            cracker.RelativeRotation = cracker.HoldingRotOffset;
            cracker.OnEvent("PickedUp");
        }

        public override void CastChannelAnimEnd(int channel)
        {
            if (channel == CastChannelNumber(1))
            {
                if (IsInState("statePickupItem")) { FinishCrackerPickup(); return; }
                if (IsInState("stateThrowItem")) { FinishCrackerThrow(); return; }
            }
            base.CastChannelAnimEnd(channel);
        }

        internal void FinishCrackerPickup()
        {
            HPHeroObjectPickup();
            GotoState(aHolding != null ? "StateCarryItem" : "StateIdle");
        }

        internal void FinishCrackerThrow()
        {
            PlayerThrowCarryingActor();
            GotoState("StateIdle");
        }
    }

    public partial class Imp
    {
        public override void Global_PostBeginPlay()
        {
            CreateKWAIController();
            AddAnimNotifys();
            // Imp.PostBeginPlay (H3.12): the animation table — rate 1, tween 0.3, one-shot; 'run' loops with tween 0.1.
            Name[] seqs = { "Idle", "PickNoseAndFlick", "ScratchButt", "TAUNT", "point", "ThrowFirecracker", "Dodge", "run",
                            "ChargeForward", "DazedWalk", "DazedWalkRecover", "Knockdown", "getup" };
            for (int i = 0; i < IMPANIM_MAX; i++)
                ImpAnim[i] = new ImpAnimStruct { rate = 1f, tweenTime = i == (int)eImpAnim.IMPANIM_Run ? 0.1f : 0.3f, Loop = i == (int)eImpAnim.IMPANIM_Run, sequence = seqs[i] };
            SetMovementPhysics();
            LoopAnim("Idle");
        }

        /// <summary>Imp.PlayImpAnim (H3.12): the table's animation, looped or once (base channel: the action channel is not
        /// modelled).</summary>
        public virtual int PlayImpAnim(eImpAnim ID)
        {
            int i = (int)ID;
            if (i < IMPANIM_MAX)
            {
                CurAnim = i;
                var a = ImpAnim[i];
                if (a.Loop) LoopAnim(a.sequence, a.rate, a.tweenTime);
                else PlayAnim(a.sequence, a.rate, a.tweenTime);
            }
            return ActionAnimationChannel;
        }

        /// <summary>Imp.IsSafeDir: nothing in the way from here to <paramref name="DestLoc"/>.</summary>
        public virtual bool IsSafeDir(Vector DestLoc) => Trace(out _, out _, DestLoc, Location, false) == null;

        /// <summary>Imp.PlayStartupSound: PlayTauntSound.</summary>
        public virtual void PlayStartupSound() => PlayTauntSound();
        /// <summary>Imp.PlayTauntSound: PlayFX(, TauntSounds). H3.CHK: through PlayFX itself (its transient defaults and the
        /// 0.8–1.2 pitch draw), as the script; it played the group's own values only before.</summary>
        public virtual void PlayTauntSound()
        {
            // The pick from the gameplay random stream as before H3.CHK; PlayFX's transient defaults and pitch range now,
            // the pitch from FxRandom (labelled).
            if (TauntSounds.Count == 0) return;
            var g = TauntSounds[Rand(TauntSounds.Count)];
            var fx = new FxRandom(this, 41);
            ActorFx.PlayFXSounds(this, new System.Collections.Generic.List<HP.Game.HP3.Core.Object.SoundGroup> { g }, ref fx);
        }
        /// <summary>Imp.PlayOuchSound: PlayFX(, OuchSounds) (H3.CHK: was unported; FxRandom draws).</summary>
        public virtual void PlayOuchSound() => ActorFx.PlayFX(this, default, OuchSounds, 42);
        /// <summary>Imp.PlayDieSound: PlayFX(, DieSounds), PlayFX(, DieSoundsExtra), PlayOuchSound (H3.CHK: was unported, so
        /// an imp died silently).</summary>
        public virtual void PlayDieSound()
        {
            ActorFx.PlayFX(this, default, DieSounds, 43);
            ActorFx.PlayFX(this, default, DieSoundsExtra, 44);
            PlayOuchSound();
        }

        public override void Global_Tick(float delta) => KWPawnTick(delta);

        public override void Global_Trigger(Actor other, Pawn instigator) => Controller?.Trigger(other, instigator);

        public override void Global_OnEvent(Name eventName)
        {
            if (eventName == "ThrowCracker" && wc == null) GotoState("ThrowCracker");
            else if (eventName == "ExplodeLastThrownCracker") WCThrown?.OnEvent("HarmlessExplode");
            else base.Global_OnEvent(eventName);
        }

        public override void AddAnimNotifys()
        {
            base.AddAnimNotifys();
            Hp3Game.AddNotifyUe2(this, "ThrowFirecracker", 10.66f, "AnimNotify_ThrowFirecracker");
            Hp3Game.AddNotifyUe2(this, "ThrowFirecracker", 14f, "AnimNotify_ArmFirecracker");
        }

        public virtual void AnimNotify_ThrowFirecracker()
        {
            if (Controller is ImpController controller) controller.ThrowIt();
            else ThrowIt();
        }

        public virtual void AnimNotify_ArmFirecracker()
        {
            if (Controller is ImpController controller) controller.ArmIt();
            else ArmIt();
        }

        public virtual void ArmIt() => WCThrown?.OnEvent("arm");

        public override void Global_TakeDamage(int damage, Pawn instigator, Vector hit, Vector momentum, Name damageType)
        {
            if (damage > 0 && instigator is WizardCracker { bThrownByImp: false } && Controller is ImpController controller && controller.IsActive())
                controller.CrackerHitImp();
        }

        // SpawnThingy gives waves a DestroyedEvent to notify their defeat counter.
        public override bool Ue2SendsDestroyedEvent => true;

        public override void Global_Destroyed()
        {
            if (bIsDead) return;
            bIsDead = true;
            wc?.Destroy();
            wc = null;
            if (bCreatureActivated) ccm?.EnemyKilled(null);
            if (Controller is ImpController controller) controller.Destroy();
            base.Global_Destroyed();
            PlayDieSound();   // H3.CHK: Imp.Destroyed plays it after Super.Destroyed, before the explosion
            Spawn<ImpExplode>(SpawnLocation: Location - new Vector(0f, 0f, CollisionHeight * 0.9f));
            if (!AllActors<Imp>(Tag).Any(imp => imp != this && !imp.bDeleteMe))
                foreach (var cracker in AllActors<WizardCracker>(Tag).ToArray()) cracker.OnEvent("HarmlessExplode");
        }

        public virtual void ThrowIt()
        {
            if (wc == null) return;
            var cracker = wc;
            var target = Controller is ImpController || TagOfActorToThrowNextCrackerAt.IsNone
                ? null : AllActors<Actor>(TagOfActorToThrowNextCrackerAt).FirstOrDefault();
            Vector velocity;
            if (target != null)
            {
                velocity = Hp3Game.ComputeTrajectoryByAngle(cracker.Location, target.Location, 22.5f, cracker.PhysicsVolume?.Gravity.Z ?? -800f);
                TagOfActorToThrowNextCrackerAt = Name.None;
                cracker.fFuseDelay = 30f;
            }
            else
            {
                var hero = (Controller as ImpController)?.Enemy ?? Level.PlayerHeroActor;
                var towardHero = (hero?.Location ?? Location + Rotation.Vector() * iCrackerRange) - Location;
                var endpoint = cracker.Location + towardHero.SafeNormal() * Math.Min(towardHero.Size(), iCrackerRange);
                endpoint += new Vector(RandRange(-fCrackerInaccuracy, fCrackerInaccuracy), RandRange(-fCrackerInaccuracy, fCrackerInaccuracy), 0);
                velocity = RetractumTarget.TrajectoryByTime(cracker, cracker.Location, endpoint, 0.9f);
            }
            wc = null;
            WCThrown = cracker;
            DetachFromBone(cracker);
            cracker.Velocity = velocity;
            cracker.SetPhysics(EPhysics.PHYS_Falling);
            cracker.OnEvent("thrown");
        }

        public partial class ThrowCracker
        {
            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            public override int Code(Actor actor, int pc)
            {
                var self = (Imp)actor;
                if (pc == 0)
                {
                    self.Acceleration = Vector.Zero;
                    self.wc = self.Spawn<WizardCracker>(self, self.Tag, self.Location + self.Rotation.Vector() * (self.CollisionRadius * 1.5f));
                    if (self.wc != null)
                    {
                        self.wc.ccm = self.ccm;
                        self.wc.SetCrackerParams(self.fCrackerDamage, self.fCrackerFuseDelay, self.fCrackerDamageRadius);
                        self.AttachToBone(self.wc, self.Controller is ImpController ? "rhand" : "rFingerMidBot");
                        self.AddAnimNotifys();
                        self.PlayAnim("ThrowFirecracker", 1f, 0.3f);
                        self.FinishAnim();
                        return 1;
                    }
                }
                if (self.wc != null) { self.ThrowIt(); self.ArmIt(); }
                self.GotoState("StateIdle");
                return Stop;
            }
        }
    }

    public partial class CreatureController
    {
        public override void Global_Possess(Pawn pawn)
        {
            base.Global_Possess(pawn);
            Creature = pawn as Creatures;
        }
    }

    // H3.12: ImpController ported from the original (work/hp3/src/HGame/ImpController.uc): HarassPlayer (the throw timer,
    // throw or evade near, else run to a throwing position), RunToPosition (a spot fThrowMin..fThrowMax in front of the
    // hero, taunt or evade on arrival), TauntPlayer, EvadePlayer (the safest of 36 directions), RoamAround (bPatrol: random
    // spots 128–312 from home), ThrowCracker, and the spectators' WatchFight_Taunt (taunts, moves round the manager to stay
    // fDistFromManager out, steps out of a thrown cracker's line) and WatchFight_MoveToNewLoc. Labelled deviations:
    // * the cracker is spawned, held and thrown by the imp's own ThrowCracker state (Imp.ThrowCracker, the cut-scene path:
    //   same spawn point, parameters, 'rhand' bone under an ImpController, animation and throw/arm notifies) — the
    //   controller's copy of that code waits for it;
    // * the action animation channel is not modelled (PlayImpAnim plays on the base channel) and FinishAnim(channel) is a
    //   poll on the imp's animation;
    // * SeePlayer returns at once in the original (no sight events in the simulation either);
    // * the hero's EnemyWentActive bookkeeping (stub) is not called; bCreatureActivated (the manager's kill count) as before.
    public partial class ImpController
    {
        public override void Global_Possess(Pawn pawn)
        {
            base.Global_Possess(pawn);
            Imp = pawn as Imp;
        }

        /// <summary>ImpController.Tick: Super; the enemy is always the player's hero.</summary>
        public override void Global_Tick(float dt)
        {
            if (Level.PlayerHeroActor != null) Enemy = Level.PlayerHeroActor;
        }

        /// <summary>ImpController.Trigger: home here; a manager's trigger → WatchFight_Taunt (a spectator at its distance
        /// from the manager); else RoamAround (bPatrol) or HarassPlayer with the start-up sound.</summary>
        public override void Global_Trigger(Actor other, Pawn instigator)
        {
            if (Imp == null) return;
            vHome = Imp.Location;
            Enemy = instigator as HPHeroPawn ?? Level.PlayerHeroActor;
            if (other is ImpCombatManager manager)
            {
                Imp.ccm = manager;
                fDistFromManager = (manager.Location - Imp.Location).Size2D();
                GotoState("WatchFight_Taunt");
            }
            else if (Imp.bPatrol) { Imp.bCreatureActivated = true; GotoState("RoamAround"); }
            else { Imp.bCreatureActivated = true; Imp.PlayStartupSound(); GotoState("HarassPlayer"); }
        }

        /// <summary>ImpController.HandleWatchFightTrigger: the manager sends this imp in — HarassPlayer, start-up sound.</summary>
        public virtual void HandleWatchFightTrigger(Actor other, Pawn instigator)
        {
            vHome = Imp.Location;
            Enemy = instigator as HPHeroPawn ?? Level.PlayerHeroActor;
            Imp.bPatrol = true;
            Imp.bCreatureActivated = true;
            fWatchTauntAutoMoveTime = 0f;
            GotoState("HarassPlayer");
            Imp.PlayStartupSound();
        }

        public virtual bool Global_IsActive() => Imp?.bCreatureActivated == true && !IsInState("CrackerHitMe");
        /// <summary>ImpController.AvoidWizardCracker (hp3content9): empty outside WatchFight_Taunt in the original.</summary>
        public virtual void Global_AvoidWizardCracker(Actor wc) { }
        public virtual void ArmIt() => Imp?.ArmIt();
        public virtual void ThrowIt() => Imp?.ThrowIt();
        public virtual bool BumpFunction(Actor Other) => true;

        public virtual void CrackerHitImp()
        {
            if (!IsActive()) return;
            Imp.Acceleration = Vector.Zero;
            Imp.Velocity = Vector.Zero;
            Imp.PlayImpAnim(Imp.eImpAnim.IMPANIM_Knockdown);
            GotoState("CrackerHitMe");
            SetTimer(0.01f, false);
        }

        /// <summary>ImpController.PlayTaunt: 20 % each nose pick, scratch, point, nothing, taunt (with its sound).</summary>
        public virtual void PlayTaunt()
        {
            int tmp = (int)RandRange(0f, 100f);
            bool bPlayTaunt = true;
            if (tmp < 20) Imp.PlayImpAnim(Imp.eImpAnim.IMPANIM_PickNoseAndFlick);
            else if (tmp < 40) Imp.PlayImpAnim(Imp.eImpAnim.IMPANIM_ScratchButt);
            else if (tmp < 60) Imp.PlayImpAnim(Imp.eImpAnim.IMPANIM_Point);
            else if (tmp < 80) bPlayTaunt = false;
            else Imp.PlayImpAnim(Imp.eImpAnim.IMPANIM_Taunt);
            if (bPlayTaunt) Imp.PlayTauntSound();
        }

        /// <summary>FinishAnim(ActionAnimationChannel) of the controller's code: the imp's one-shot animation ended.</summary>
        internal bool ImpAnimDone()
        {
            var p = Imp;
            if (p == null || p.bDeleteMe) return true;
            return p.bAnimFinished || p.bAnimLoop || (p.AnimRate == 0f && p.TweenRate == 0f);
        }

        float DistToEnemy => Enemy == null ? float.MaxValue : (Pawn.Location - Enemy.Location).Size();
        bool Touching2D => Enemy != null && (Enemy.Location - Imp.Location).Size2D() < Imp.CollisionRadius + Enemy.CollisionRadius + 10f;

        /// <summary>The movement setup the moving states share (physics animation back, walking physics).</summary>
        void MoveSetup()
        {
            Pawn.bPhysicsAnimUpdate = Hp3Game.Defaults<Pawn>(Pawn.GetType()).bPhysicsAnimUpdate;
            Pawn.SetMovementPhysics();
        }

        static Vector Fwd(Rotator r) => r.Vector();   // vect(1,0,0) >> R

        public partial class StateIdle
        {
            public override bool IsActive(ImpController self) => false;
        }

        public partial class HarassPlayer
        {
            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>HarassPlayer: start the repeating throw timer once (fThrowRate·0.5..fThrowRate); near → throw or
            /// evade (even odds), else run to a throwing position.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (ImpController)actor;
                var imp = self.Imp;
                if (imp == null || imp.bDeleteMe || self.Enemy == null) return Stop;
                if (!self.bTimerStarted)
                {
                    self.SetTimer(self.RandRange(imp.fThrowRate, imp.fThrowRate * 0.5f), true);
                    self.bTimerStarted = true;
                }
                if (self.DistToEnemy < imp.fEvadeRange) self.GotoState(self.FRand() < 0.5f ? "ThrowCracker" : "EvadePlayer");
                else self.GotoState("RunToPosition");
                return Stop;
            }
        }

        public partial class RunToPosition
        {
            public override void BeginState(Actor actor) => ((ImpController)actor).bDoPlayerRangeCheck = false;
            public override void Timer(Actor actor) => ((ImpController)actor).GotoState("ThrowCracker");
            public override bool NotifyBump(KWAIController self, Actor Other) => ((ImpController)self).BumpFunction(Other);

            public override void Tick(Actor actor, float dt)
            {
                var self = (ImpController)actor;
                self.Global_Tick(dt);
                if (self.bDoPlayerRangeCheck && self.Imp != null && self.DistToEnemy < self.Imp.fEvadeRange) self.GotoState("ThrowCracker");
            }

            /// <summary>RunToPosition.FindDestination: from home, a spot fThrowMin..fThrowMax straight in front of the hero;
            /// else within ±30° of his facing, else anywhere round him (64+ away); else 30 toward him.</summary>
            public override bool FindDestination(ImpController self)
            {
                var imp = self.Imp; var E = self.Enemy;
                if (imp.Location == self.vHome)
                    for (int i = 0; i < 100; i++)
                    {
                        self.vDest = E.Location + Fwd(E.Rotation) * self.RandRange(imp.fThrowMin, imp.fThrowMax);
                        if (imp.IsSafeDir(self.vDest)) return true;
                    }
                for (int i = 0; i < 100; i++)
                {
                    var R = E.Rotation; R.Yaw += (int)self.RandRange(-5461f, 5461f);
                    self.vDest = E.Location + Fwd(R) * self.RandRange(imp.fThrowMin, imp.fThrowMax);
                    if (imp.IsSafeDir(self.vDest) && (self.vDest - self.Pawn.Location).Size2D() > 64f) return true;
                }
                for (int i = 0; i < 100; i++)
                {
                    var R = E.Rotation; R.Yaw += (int)self.RandRange(0f, 65536f);
                    self.vDest = E.Location + Fwd(R) * self.RandRange(imp.fThrowMin, imp.fThrowMax);
                    if (imp.IsSafeDir(self.vDest) && (self.vDest - self.Pawn.Location).Size2D() > 64f) return true;
                }
                var d = E.Location - imp.Location; d.Z = 0f;
                self.vDest = imp.Location + d.SafeNormal() * 30f;
                return true;
            }

            static readonly string[] labels = { "Begin", "Wait" };
            public override string[] Labels => labels;

            public override int Code(Actor actor, int pc)
            {
                var self = (ImpController)actor;
                var imp = self.Imp;
                if (imp == null || imp.bDeleteMe || self.Enemy == null) return Stop;
                switch (pc)
                {
                    case 0:
                        self.FindDestination();
                        self.MoveSetup();
                        self.TurnToPoint(self.vDest);
                        self.FinishRotation();
                        return 1;
                    case 1:
                        self.bDoPlayerRangeCheck = true;
                        self.MoveTo(self.vDest);
                        return 2;
                    case 2:
                        self.Pawn.Acceleration = Vector.Zero;
                        self.TurnToPoint(self.Enemy.Location);
                        self.FinishRotation();
                        return 3;
                    default:
                        if (self.Touching2D) { self.GotoState("ThrowCracker"); return Stop; }
                        self.GotoState(self.DistToEnemy < imp.fEvadeRange ? "EvadePlayer" : "TauntPlayer");
                        return Stop;
                }
            }
        }

        public partial class TauntPlayer
        {
            public override void Timer(Actor actor) => ((ImpController)actor).GotoState("ThrowCracker");
            public override bool NotifyBump(KWAIController self, Actor Other) => ((ImpController)self).BumpFunction(Other);

            static readonly string[] labels = { "Begin", "Exit" };
            public override string[] Labels => labels;

            public override int Code(Actor actor, int pc)
            {
                var self = (ImpController)actor;
                var imp = self.Imp;
                if (imp == null || imp.bDeleteMe || self.Enemy == null) return Stop;
                switch (pc)
                {
                    case 0:
                        self.TurnToActor(self.Enemy);
                        self.PlayTaunt();
                        return 2;
                    case 2:   // FinishAnim(ActionAnimationChannel)
                        if (!self.ImpAnimDone()) { self.Sleep(0.05f); return 2; }
                        goto case 1;
                    case 1:   // Exit:
                    default:
                        self.GotoState(self.DistToEnemy < imp.fEvadeRange ? "EvadePlayer" : "RunToPosition");
                        return Stop;
                }
            }
        }

        public partial class EvadePlayer
        {
            public override bool NotifyBump(KWAIController self, Actor Other) => ((ImpController)self).BumpFunction(Other);

            /// <summary>EvadePlayer.FindDestination: of 36 directions from the hero's facing (1820 UU of yaw apart), the one
            /// safe farthest out (128-UU rings to 3·fThrowMax); fThrowMax·1.5 that way if safe, else 40–60 straight away
            /// from the hero.</summary>
            public override bool FindDestination(ImpController self)
            {
                var imp = self.Imp; var P = self.Pawn;
                var dd = new int[36]; var dr = new Rotator[36];
                var rEnemy = self.Enemy.Rotation;
                for (float D = 128f; D <= imp.fThrowMax * 3f; D += 128f)
                {
                    var R = rEnemy;
                    for (int i = 0; i < 36; i++)
                    {
                        if (imp.IsSafeDir(P.Location + Fwd(R) * D)) { dr[i] = R; dd[i] = (int)D; }
                        R.Yaw += 1820;   // 1820.4445 into an int
                    }
                }
                float d1 = 0f; int ii = 0;
                for (int i = 0; i < 36; i++) if (dd[i] > d1) { d1 = dd[i]; ii = i; }
                self.vDest = P.Location + Fwd(dr[ii]) * (imp.fThrowMax * 1.5f);
                if (imp.IsSafeDir(self.vDest)) return true;
                var away = P.Location - self.Enemy.Location; away.Z = 0f;
                self.vDest = P.Location + away.SafeNormal() * self.RandRange(40f, 60f);
                return true;
            }

            static readonly string[] labels = { "Begin", "Wait" };
            public override string[] Labels => labels;

            public override int Code(Actor actor, int pc)
            {
                var self = (ImpController)actor;
                var imp = self.Imp;
                if (imp == null || imp.bDeleteMe || self.Enemy == null) return Stop;
                switch (pc)
                {
                    case 0:
                        self.FindDestination();
                        self.MoveSetup();
                        self.Pawn.Acceleration = Vector.Zero;
                        self.TurnToPoint(self.vDest);
                        self.FinishRotation();
                        return 1;
                    case 1:
                        self.MoveTo(self.vDest);
                        return 2;
                    default:
                        self.Pawn.Acceleration = Vector.Zero;
                        self.GotoState(self.DistToEnemy < imp.fEvadeRange && self.FRand() < 0.5f ? "ThrowCracker" : "HarassPlayer");
                        return Stop;
                }
            }
        }

        public partial class RoamAround
        {
            /// <summary>RoamAround.FindDestination: a safe spot 128–312 from home in a random direction (30 if none).</summary>
            public override bool FindDestination(ImpController self)
            {
                var imp = self.Imp;
                Rotator R = self.Rotation;
                for (int i = 0; i < 1000; i++)
                {
                    R = self.Rotation; R.Yaw += (int)self.RandRange(0f, 65536f);
                    self.vDest = self.vHome + Fwd(R) * self.RandRange(128f, 312f);
                    if (imp.IsSafeDir(self.vDest)) return true;
                }
                self.vDest = self.vHome + Fwd(R) * 30f;
                return true;
            }

            public override void Tick(Actor actor, float dt)
            {
                var self = (ImpController)actor;
                self.Global_Tick(dt);
                if (self.Imp != null && self.DistToEnemy < self.Imp.fEvadeRange) self.GotoState("ThrowCracker");
            }

            static readonly string[] labels = { "Begin", "Wait" };
            public override string[] Labels => labels;

            public override int Code(Actor actor, int pc)
            {
                var self = (ImpController)actor;
                var imp = self.Imp;
                if (imp == null || imp.bDeleteMe || self.Enemy == null) return Stop;
                switch (pc)
                {
                    case 0:
                        self.FindDestination();
                        self.MoveSetup();
                        self.TurnToPoint(self.vDest);
                        self.FinishRotation();
                        return 1;
                    case 1:
                        self.MoveTo(self.vDest);
                        return 2;
                    default:
                        if (self.Touching2D) { self.GotoState("ThrowCracker"); return Stop; }
                        self.Pawn.Acceleration = Vector.Zero;
                        return 0;   // goto 'Begin'
                }
            }
        }

        /// <summary>ThrowCracker's code, shared with WatchFight_ThrowCracker: stop, face the hero, the imp throws a cracker
        /// (Imp.ThrowCracker — see the class note), then GoToNextState.</summary>
        static int ThrowCrackerCode(ImpController self, int pc)
        {
            const int Stop = ActorState.Stop;
            var imp = self.Imp;
            if (imp == null || imp.bDeleteMe || self.Enemy == null) return Stop;
            switch (pc)
            {
                case 0:
                    if (imp.wc != null) goto case 3;
                    self.Pawn.Acceleration = Vector.Zero;
                    self.TurnToActor(self.Enemy);
                    self.FinishRotation();
                    return 1;
                case 1:
                    imp.OnEvent("ThrowCracker");
                    self.Sleep(0.05f);
                    return 2;
                case 2:   // FinishAnim: the imp's ThrowCracker state back to idle
                    if (imp.IsInState("ThrowCracker")) { self.Sleep(0.05f); return 2; }
                    goto case 3;
                case 3:
                default:
                    self.GoToNextState();
                    return Stop;
            }
        }

        public partial class ThrowCracker
        {
            /// <summary>ThrowCracker.GoToNextState: evade when near, else run to a throwing position.</summary>
            public override void GoToNextState(ImpController self) =>
                self.GotoState(self.DistToEnemy < self.Imp.fEvadeRange ? "EvadePlayer" : "RunToPosition");

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;
            public override int Code(Actor actor, int pc) => ThrowCrackerCode((ImpController)actor, pc);
        }

        public partial class WatchFight_ThrowCracker
        {
            public override void GoToNextState(ImpController self) => self.GotoState("WatchFight_Taunt");
            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;
            public override int Code(Actor actor, int pc) => ThrowCrackerCode((ImpController)actor, pc);
        }

        public partial class WatchFight
        {
            public override void Trigger(Actor actor, Actor other, Pawn instigator) =>
                ((ImpController)actor).HandleWatchFightTrigger(other, instigator);
        }

        public partial class WatchFight_Taunt
        {
            public override void Trigger(Actor actor, Actor other, Pawn instigator) =>
                ((ImpController)actor).HandleWatchFightTrigger(other, instigator);

            /// <summary>WatchFight_Taunt.BeginState: the look-round timer 0.25–0.35 s, the auto move in 2–5 s.</summary>
            public override void BeginState(Actor actor)
            {
                var self = (ImpController)actor;
                self.SetTimer(self.RandRange(0.25f, 0.35f), false);
                self.fWatchTauntAutoMoveTime = self.RandRange(2f, 5f);
            }

            public override void EndState(Actor actor) => ((ImpController)actor).SetTimer(0f, false);

            public override void Tick(Actor actor, float dt)
            {
                var self = (ImpController)actor;
                self.Global_Tick(dt);
                if ((self.fWatchTauntAutoMoveTime -= dt) <= 0f) self.DoMoveToNewWatchFightLoc();
            }

            /// <summary>WatchFight_Taunt.Timer: face the hero; move off when he is within half the manager distance.</summary>
            public override void Timer(Actor actor)
            {
                var self = (ImpController)actor;
                if (self.Enemy == null || self.Imp == null) return;
                self.TurnToActor(self.Enemy);
                if ((self.Imp.Location - self.Enemy.Location).Size() < self.fDistFromManager / 2f) self.DoMoveToNewWatchFightLoc();
            }

            /// <summary>WatchFight_Taunt.DoMoveToNewWatchFightLoc: to the point fDistFromManager from the manager on the
            /// circle through this imp, perpendicular to the hero's side (NavigateTo, running, WatchFight_MoveToNewLoc).</summary>
            public override void DoMoveToNewWatchFightLoc(ImpController self)
            {
                var imp = self.Imp; var m = imp?.ccm;
                if (imp == null || m == null || self.Enemy == null) return;
                var V = Vector.Cross(imp.Location - m.Location, self.Enemy.Location - m.Location);
                V = Vector.Cross(imp.Location - m.Location, V);
                V.Z = 0f;
                V = m.Location + V.SafeNormal() * self.fDistFromManager;
                self.NavigateTo(V, null, false, true, 0f, "WatchFight_MoveToNewLoc", null, "WatchFight_Taunt");
            }

            /// <summary>WatchFight_Taunt.AvoidWizardCracker: step aside out of a thrown cracker's line (damage radius + 20).</summary>
            public override void AvoidWizardCracker(ImpController self, Actor wc)
            {
                var imp = self.Imp;
                if (imp == null || wc == null) return;
                var v2 = wc.Velocity; v2.Z = 0f;
                var vn = Vector.Cross(v2.SafeNormal(), new Vector(0f, 0f, 1f));
                var vD = imp.Location - wc.Location; vD.Z = 0f;
                float f = Vector.Dot(vn, vD);
                if (Math.Abs(f) < imp.fCrackerDamageRadius + 10f)
                {
                    if (f < 0f) vn = -vn;
                    self.NavigateTo(imp.Location + vn * (imp.fCrackerDamageRadius + 20f), null, false, true, 0f, "WatchFight_MoveToNewLoc", null, "WatchFight_Taunt");
                }
            }

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>WatchFight_Taunt: a taunt; touching the hero → WatchFight_ThrowCracker; 2–5 s; again.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (ImpController)actor;
                var imp = self.Imp;
                if (imp == null || imp.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:
                        if (self.Enemy == null) { self.Sleep(0.5f); return 0; }
                        self.PlayTaunt();
                        return 1;
                    case 1:
                        if (!self.ImpAnimDone()) { self.Sleep(0.05f); return 1; }
                        if (self.Touching2D) { self.GotoState("WatchFight_ThrowCracker"); return Stop; }
                        self.Sleep(self.RandRange(2f, 5f));
                        return 0;
                }
                return Stop;
            }
        }

        /// <summary>WatchFight_MoveToNewLoc extends KWAIController.StateMoving (its goal/move functions and code, as
        /// StateRouting does), with its own BeginState/EndState/Timer/Trigger.</summary>
        public partial class WatchFight_MoveToNewLoc
        {
            public override void SetGoalTarget(KWAIController self, Actor inGoalTarget) => self.Mv_SetGoalTarget(inGoalTarget);
            public override void SetGoalPoint(KWAIController self, Vector inGoalPoint) => self.Mv_SetGoalPoint(inGoalPoint);
            public override bool ReachedDestination(KWAIController self, Vector point) => self.Mv_ReachedDestination(point);
            public override void DecideGoalTarget(KWAIController self) { }
            public override void DecideMoveTarget(KWAIController self) => self.Mv_DecideMoveTarget(self.StateMoving_MoveStraightToGoalIfReachable());
            public override void MoveTargetReached(KWAIController self) => self.Mv_MoveTargetReached();
            public override void GoalReached(KWAIController self) => self.Mv_GoalReached();
            public override void RestartSearchToGoal(KWAIController self, bool bOnlySearch) => self.Mv_RestartSearchToGoal(bOnlySearch);
            public override void RestartSearchToGoalDelay(KWAIController self) => self.Mv_RestartSearchToGoalDelay();
            public override void StartMoving(KWAIController self) => self.Mv_StartMoving();
            public override void StopMoving(KWAIController self) => self.Mv_StopMoving();
            public override void MoveToFailed(KWAIController self) => self.Mv_MoveToFailed();
            public override void NotifyOnEvent(KWAIController self, Name EventName) => self.Mv_NotifyOnEvent(EventName);
            static readonly string[] movingLabels = { "Begin", "Move", "stopAction" };
            public override string[] Labels => movingLabels;
            public override int Code(Actor a, int pc) => MovingCode((KWAIController)a, pc);

            public override void BeginState(Actor actor) => ((ImpController)actor).SetTimer(3f, false);

            public override void EndState(Actor actor)
            {
                var self = (ImpController)actor;
                if (self.Imp != null) self.Imp.Acceleration = Vector.Zero;
                self.SetTimer(0f, false);
            }

            public override void Timer(Actor actor) => ((ImpController)actor).GotoState("WatchFight_Taunt");

            public override void Trigger(Actor actor, Actor other, Pawn instigator) =>
                ((ImpController)actor).HandleWatchFightTrigger(other, instigator);
        }

        public partial class CrackerHitMe
        {
            public override void Timer(Actor actor) => ((ImpController)actor).Imp?.Destroy();
        }
    }

    public partial class WizardCracker
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            MultiSkins[0] = Rand(4) switch
            {
                0 => "HP3_Gameplay.WizardCrackers.wzrdckgr_128",
                1 => "HP3_Gameplay.WizardCrackers.wzrdckpl_128",
                2 => "HP3_Gameplay.WizardCrackers.wzrdckyl_128",
                _ => "HP3_Gameplay.WizardCrackers.wzrdcrkr_128",
            };
        }

        public virtual void SetCrackerParams(float damage, float delay, float radius)
        {
            fDamage = damage;
            fFuseDelay = delay;
            fDamageRadius = radius;
        }

        public override void Global_BaseChange() { }

        public override void Global_OnEvent(Name eventName)
        {
            if (bDestroying) return;
            if (eventName == "thrown")
            {
                bReleased = true;
                bOnGround = false;
                fThrowTime = Level.TimeSeconds;
                PlayCrackerSound(ThrowSounds);
                ccm?.WizardCrackerThrown(this);
                KillAttachedEffect();
                AttachedEffect = Spawn<ImpFireCracker>(this);
                AttachedEffect?.SetPhysics(EPhysics.PHYS_Trailer);
            }
            else if (eventName == "HarmlessExplode") BlowUp(false);
            else if (eventName == "arm") SetCollision(true, false, false);
            else if (eventName == "PickedUp")
            {
                bThrownByImp = false;
                bReleased = false;
                SetTimer(0f, false);
                AmbientSound = ObjRef.None;
                KillAttachedEffect();
            }
            else base.Global_OnEvent(eventName);
        }

        public override void Global_Timer()
        {
            if (bThrownByImp && bOnGround && !IsHeldByPlayer()) BlowUp(true);
        }

        public override void Global_Landed(Vector normal)
        {
            base.Global_Landed(normal);
            if (bDestroying || !bReleased) return;
            if (!bThrownByImp) { BlowUp(true); return; }
            bOnGround = true;
            SetPhysics(EPhysics.PHYS_None);
            KillAttachedEffect();
            AttachedEffect = Spawn<ImpCrackerSparkle>(this);
            AttachedEffect?.SetBase(this);
            PlayCrackerSound(LandSounds);
            PlayCrackerSound(SwellUpSounds);
            PlayAnim("swell", 1.3f, 0);
            if (!IsAnimating()) StartFuse();
        }

        public override void Global_AnimEnd()
        {
            base.Global_AnimEnd();
            if (AnimSequence == "swell" && bThrownByImp && bOnGround) StartFuse();
        }

        void StartFuse()
        {
            LoopAnim("Shake");
            SetTimer(Math.Max(0.01f, fFuseDelay), false);
            AmbientSound = LoopingShakeSound;
        }

        public override void Global_HitWall(Vector normal, Actor wall)
        {
            base.Global_HitWall(normal, wall);
            if (bReleased && !bThrownByImp) BlowUp(true);
        }

        public override void Global_TakeDamage(int damage, Pawn instigator, Vector hit, Vector momentum, Name damageType)
        {
            if (!IsHeldByPlayer()) BlowUp(true);
        }

        public override void Global_Touch(Actor other)
        {
            base.Global_Touch(other);
            if (bDestroying || !bReleased || other == Owner) return;
            if (bThrownByImp)
            {
                if (other is not HPCharacter hero || !hero.IsPlayerPawn()) return;
                if (bOnGround)
                {
                    if (hero.aHolding == null) hero.PickupActor(this);
                    return;
                }
            }
            else if (Physics != EPhysics.PHYS_Falling || other is HPCharacter || !other.bBlockActors) return;
            BlowUp(true);
        }

        public virtual void BlowUp(bool causeDamage)
        {
            if (bDestroying || bDeleteMe) return;
            bDestroying = true;
            AmbientSound = ObjRef.None;
            Spawn<ImpCrackerExplode>();
            PlayCrackerSound(ExplodeSounds);
            if (causeDamage)
            {
                foreach (var target in AllActors<KWPawn>().ToArray())
                    if (!target.bDeleteMe && target != this && (target.Location - Location).Size() <= fDamageRadius
                        && (target is HPCharacter || target is WizardCracker || !bThrownByImp && target is Imp))
                        target.TakeDamage((int)fDamage, this, Location, Vector.Zero, "DamageType");
            }
            if (hp?.aHolding == this) hp.DropCarryingActor();
            Destroy();
        }

        public override void Global_Destroyed()
        {
            if (hp?.aHolding == this) hp.DropCarryingActor();
            KillAttachedEffect();
            base.Global_Destroyed();
        }

        public virtual void KillAttachedEffect()
        {
            AttachedEffect?.Kill();
            AttachedEffect = null;
        }

        public virtual bool IsHeldByPlayer() => Owner is HPHeroPawn;

        void PlayCrackerSound(List<Core.Object.SoundGroup> sounds)
        {
            if (sounds.Count == 0) return;
            var sound = sounds[Rand(sounds.Count)];
            PlaySound(sound.Sound, (byte)sound.slot, sound.Volume > 0 ? sound.Volume : null,
                Radius: sound.Radius > 0 ? sound.Radius : null, Pitch: sound.Pitch > 0 ? sound.Pitch : null);
        }
    }

    public partial class ImpCombatManager
    {
        /// <summary>HGame.ImpCombatManager.Trigger: inactive → StartFight with the hero.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (IsInState("StateInactive")) StartFight(Level.PlayerHeroActor as HP.Game.HP3.kwGame.KWPawn, null);
        }

        /// <summary>HGame.ImpCombatManager.StartFight: Super; no imps → defeated at once; else the first wave.</summary>
        public override void StartFight(HP.Game.HP3.kwGame.KWPawn inLeadChar, HP.Game.HP3.kwGame.KWPawn aBossFocus)
        {
            ImpArray.Clear();
            DefaultEnemyClassType ??= typeof(Imp);
            base.StartFight(inLeadChar, aBossFocus);
            if (ImpArray.Count == 0) { BossDefeated(); return; }
            TriggerNextImpWave();
        }

        /// <summary>HGame.ImpCombatManager.BossDefeated: Super; EventToSendWhenDone cleared.</summary>
        public override void BossDefeated()
        {
            base.BossDefeated();
            EventToSendWhenDone = default;
        }

        /// <summary>HGame.ImpCombatManager.StartFight_FoundInitialEnemy: an imp joins ImpArray with the manager's
        /// non-zero tweaks and is triggered (woken) by the manager.</summary>
        public override void StartFight_FoundInitialEnemy(Actor A)
        {
            if (!(A is Imp imp)) return;
            ImpArray.Add(imp);
            if (fCrackerDamage != 0) imp.fCrackerDamage = fCrackerDamage;
            if (fCrackerFuseDelay != 0) imp.fCrackerFuseDelay = fCrackerFuseDelay;
            if (fCrackerInaccuracy != 0) imp.fCrackerInaccuracy = fCrackerInaccuracy;
            if (iCrackerRange != 0) imp.iCrackerRange = iCrackerRange;
            if (fCrackerRangeTweak != 0) imp.fCrackerRangeTweak = fCrackerRangeTweak;
            if (fCrackerDamageRadius != 0) imp.fCrackerDamageRadius = fCrackerDamageRadius;
            if (fEvadeRange != 0) imp.fEvadeRange = fEvadeRange;
            if (fThrowMin != 0) imp.fThrowMin = fThrowMin;
            if (fThrowMax != 0) imp.fThrowMax = fThrowMax;
            if (fThrowRate != 0) imp.fThrowRate = fThrowRate;
            A.Trigger(this, Level.PlayerHeroActor);
        }

        /// <summary>HGame.ImpCombatManager.TriggerNextImpWave: trigger up to NumImpsToAttackPerWave imps not yet sent;
        /// none left → BossDefeated.</summary>
        public virtual void TriggerNextImpWave()
        {
            NumImpsToAttackThisWave = 0;
            for (int i = 0; i < ImpArray.Count; i++)
            {
                if (ImpArray[i] == null || ImpArray[i].bDeleteMe) continue;
                ImpArray[i].Trigger(this, Level.PlayerHeroActor);
                ImpArray[i] = null;
                if (++NumImpsToAttackThisWave >= NumImpsToAttackPerWave) break;
            }
            if (NumImpsToAttackThisWave <= 0) BossDefeated();
        }

        /// <summary>HGame.ImpCombatManager.WizardCrackerThrown: the imps still waiting avoid the cracker.</summary>
        public virtual void WizardCrackerThrown(Actor wc)
        {
            foreach (var imp in ImpArray) (imp?.Controller as ImpController)?.AvoidWizardCracker(wc);
        }

        /// <summary>HGame.ImpCombatManager.EnemyKilled: Super; the wave beaten → the next.</summary>
        public override void EnemyKilled(Pawn Killer)
        {
            base.EnemyKilled(Killer);
            if (--NumImpsToAttackThisWave <= 0) TriggerNextImpWave();
        }
    }
}
