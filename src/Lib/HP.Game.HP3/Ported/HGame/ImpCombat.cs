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
            SetMovementPhysics();
            LoopAnim("Idle");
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

        public override void Global_Destroyed()
        {
            if (bIsDead) return;
            bIsDead = true;
            wc?.Destroy();
            wc = null;
            if (bCreatureActivated) ccm?.EnemyKilled(null);
            if (Controller is ImpController controller) controller.Destroy();
            base.Global_Destroyed();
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

    public partial class ImpController
    {
        public override void Global_Possess(Pawn pawn)
        {
            base.Global_Possess(pawn);
            Imp = pawn as Imp;
        }

        public override void Global_Trigger(Actor other, Pawn instigator)
        {
            if (Imp == null || IsActive()) return;
            Enemy = instigator as HPHeroPawn ?? Level.PlayerHeroActor;
            vHome = Imp.Location;
            if (other is ImpCombatManager manager)
            {
                Imp.ccm = manager;
                GotoState("WatchFight_Taunt");
            }
            else HandleWatchFightTrigger(other, instigator);
        }

        public virtual void HandleWatchFightTrigger(Actor other, Pawn instigator)
        {
            Enemy = instigator as HPHeroPawn ?? Level.PlayerHeroActor;
            Imp.bCreatureActivated = true;
            fWatchTauntAutoMoveTime = 0f;
            GotoState("HarassPlayer");
        }

        public virtual bool Global_IsActive() => Imp?.bCreatureActivated == true && !IsInState("CrackerHitMe");
        public virtual void ArmIt() => Imp?.ArmIt();
        public virtual void ThrowIt() => Imp?.ThrowIt();

        public virtual void CrackerHitImp()
        {
            if (!IsActive()) return;
            Imp.Acceleration = Vector.Zero;
            Imp.Velocity = Vector.Zero;
            Imp.PlayAnim("Knockdown", 1f, 0.1f);
            GotoState("CrackerHitMe");
            SetTimer(0.01f, false);
        }

        public partial class StateIdle
        {
            public override bool IsActive(ImpController self) => false;
        }

        public partial class WatchFight_Taunt
        {
            public override void Trigger(Actor actor, Actor other, Pawn instigator) =>
                ((ImpController)actor).HandleWatchFightTrigger(other, instigator);

            public override void BeginState(Actor actor)
            {
                var self = (ImpController)actor;
                self.Imp.PlayAnim("Taunt", 1f, 0.3f);
            }

            public override void EndState(Actor actor) { }
            public override void Tick(Actor actor, float delta) { }
            public override void Timer(Actor actor) { }
            public override void AvoidWizardCracker(ImpController self, Actor cracker) { }
        }

        public partial class HarassPlayer
        {
            public override void Tick(Actor actor, float delta)
            {
                var self = (ImpController)actor;
                if (self.Imp is not Imp imp || imp.bDeleteMe) return;
                if (KWCutScene.Playing(self.XLevel) != null) return;
                if (self.Enemy == null || self.Enemy.bDeleteMe) self.Enemy = self.Level.PlayerHeroActor;
                if (self.Enemy == null) return;

                self.fWatchTauntAutoMoveTime -= delta;
                imp.Acceleration = Vector.Zero;
                if (imp.IsInState("ThrowCracker")) return;
                var toEnemy = self.Enemy.Location - imp.Location;
                var direction = new Vector(toEnemy.X, toEnemy.Y, 0f).SafeNormal();
                if (direction.SizeSquared() == 0f) return;
                var rotation = direction.Rotation();
                imp.DesiredRotation = rotation;
                if (toEnemy.Size2D() > imp.iCrackerRange)
                {
                    if (Math.Abs(toEnemy.Z) < imp.CollisionHeight * 2f)
                        imp.Acceleration = direction * imp.AccelRate;
                    return;
                }
                if (self.fWatchTauntAutoMoveTime > 0f || imp.Physics != EPhysics.PHYS_Walking) return;
                imp.SetRotation(rotation);
                self.fWatchTauntAutoMoveTime = self.RandRange(imp.fThrowRate * 0.5f, imp.fThrowRate);
                imp.OnEvent("ThrowCracker");
            }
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
