using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.HGame;

// H3.11: KW pawn ↔ AI controller notifications reached on the Hogwarts Express (work/hp3/src/kwGame/KWPawn.uc
// BaseChange 690, HitWall 1712, Touch 1721, Falling 2905, PawnLandedOnMe, OnLeadCharStoppedAccelerating;
// KWAIController.uc NotifyTouch/NotifyFalling 243/249, NotifyOnStopped/StartedAccelerating 645/651,
// NotifyOnLeadCharStoppedAccelerating).

namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        public override void Global_BaseChange()
        {
            bool callSuper = true;
            if (bCanBePickedUp) return;
            if (Base is KWPawn kb) callSuper = kb.PawnLandedOnMe(this);
            if (callSuper) { base.Global_BaseChange(); PawnBaseChangeUe2(); }
        }

        /// <summary>
        /// FB1126 T15: Engine.Pawn.BaseChange (UE2, Pawn.uc; was not ported — a hero could stay standing on another hero):
        /// no base and no physics → falling; a pawn that cannot be a base (bCanBeBaseForPawns false: every hero) →
        /// damage to it unless GiveDamageToBase (HPPawn: false), then JumpOffPawn (a random push of 100 + radius, 200 +
        /// height up, falling). Landing on a decoration fast (no damage here: HPPawn). Controller.SetFall is empty.
        /// </summary>
        void PawnBaseChangeUe2()
        {
            if (bInterpolating) return;
            if (Base == null && Physics == EPhysics.PHYS_None) SetPhysics(EPhysics.PHYS_Falling);
            else if (Base is Pawn pb && !pb.bCanBeBaseForPawns)
            {
                bool give = this is HP.Game.HP3.HGame.HPPawn hp ? hp.GiveDamageToBase(Base) : true;
                if (give) { /* Base.TakeDamage((1 - Velocity.Z/400)·Mass/Base.Mass, class'Crushed'): no KW pawn reaches it on the Express (not ported) */ }
                JumpOffPawn();
            }
        }

        /// <summary>Engine.Pawn.GiveDamageToBase: true (HGame.HPPawn: false).</summary>
        public virtual bool GiveDamageToBase(Actor aBase) => !(this is HP.Game.HP3.HGame.HPPawn);

        /// <summary>Object.VRand (UE2 native): a random unit vector (FRand components in a unit ball, normalised).</summary>
        Vector VRandUe2()
        {
            Vector r;
            do { r = new Vector(FRand() * 2f - 1f, FRand() * 2f - 1f, FRand() * 2f - 1f); } while (r.SizeSquared() > 1f);
            return r.SafeNormal();
        }

        /// <summary>Engine.Pawn.JumpOffPawn.</summary>
        public virtual void JumpOffPawn()
        {
            Velocity += VRandUe2() * (100f + CollisionRadius);
            Velocity = new Vector(Velocity.X, Velocity.Y, 200f + CollisionHeight);
            SetPhysics(EPhysics.PHYS_Falling);
            bNoJumpAdjust = true;
        }

        public virtual bool PawnLandedOnMe(KWPawn lander) => true;

        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            base.Global_HitWall(HitNormal, Wall);
            if (bDestroyOnHitWall) Destroy();
        }

        public override void Global_Touch(Actor Other)
        {
            if (KWAIController != null) KWAIController.NotifyTouch(Other);
            else if (Controller is KWHeroController hc) hc.NotifyTouch(Other);
            base.Global_Touch(Other);
        }

        public override void Global_Falling()
        {
            KWAIController?.NotifyFalling();
            PlayFalling();
        }

        public virtual void OnLeadCharStoppedAccelerating() => KWAIController?.NotifyOnLeadCharStoppedAccelerating();

        /// <summary>H3.11: kwGame.KWPawn.Bump (KWPawn.uc 882): Super.Bump; Karma impulses on KWKarmaActor/KActor (no Karma
        /// in HP.Sim: not ported).</summary>
        public override void Global_Bump(Actor Other) => base.Global_Bump(Other);

        /// <summary>Start a pickup when the hero contacts an eligible pawn while walking.</summary>
        public virtual void PickupActor(Actor Other)
        {
            if ((!bIsMainPlayer && !(Other is WizardCracker && IsHumanControlled())) || !(Other is KWPawn kp)
                || !kp.bCanBePickedUp || Physics != EPhysics.PHYS_Walking
                || Controller == null || !Controller.IsInState("PlayerWalking") || aHolding != null || !CanDoPickupActor()) return;
            ActorToCarry = Other;
            SavedColActors = Other.bCollideActors;
            SavedBlockActors = Other.bBlockActors;
            SavedBlockPlayers = Other.bBlockPlayers;
            GotoState("statePickupItem");
        }

        public virtual bool Global_CanDoPickupActor() => true;

        public virtual void ThrowCarryingActor()
        {
            if (aHolding is not WizardCracker || Physics != EPhysics.PHYS_Walking || !IsInState("StateCarryItem")) return;
            GotoState("stateThrowItem");
        }

        public virtual void PlayerThrowCarryingActor() => PlayerThrowCarryingActorGeneral(0f);

        public virtual void DropCarryingActor()
        {
            if (aHolding is not WizardCracker cracker) return;
            aHolding = null;
            RestoreCrackerCarryMovement();
            if (cracker.bDeleteMe) return;
            DetachFromBone(cracker);
            cracker.hp = null;
            cracker.SetOwner(null);
            cracker.SetPhysics(EPhysics.PHYS_Falling);
            cracker.Velocity = new Vector(0f, 0f, 125f);
            cracker.SetCollision(SavedColActors, SavedBlockActors, SavedBlockPlayers);
        }

        void RestoreCrackerCarryMovement()
        {
            var defaults = Hp3Game.Defaults<KWPawn>(GetType());
            for (int i = 0; i < MovementAnims.Length; i++) MovementAnims[i] = defaults.MovementAnims[i];
            IdleAnimName = defaults.IdleAnimName;
            BaseMovementRate = defaults.BaseMovementRate;
            GroundSpeed = GroundRunSpeed;
            SetWalking(false);
        }

        public partial class statePickupItem
        {
            public override void BeginState(Actor actor)
            {
                if (actor is not HPHeroPawn self || self.ActorToCarry is not WizardCracker)
                {
                    actor.GotoState("StateIdle");
                    return;
                }
                self.StopCasting();
                self.Acceleration = Vector.Zero;
                self.Velocity = new Vector(0f, 0f, self.Velocity.Z);
                self.DesiredRotation = (self.ActorToCarry.Location - self.Location).Rotation();
                self.SetWalking(true);
                self.StartCrackerAnimation(self.PickupAnimName, self.PickupAnimRate, self.PickupAnimStartFrame, 0.4f);
            }

            public override void EndState(Actor actor)
            {
                var self = (KWPawn)actor;
                self.ActorToCarry = null;
                self.SetWalking(false);
                if (self is HPHeroPawn hero) hero.CastAnimBlendToAlpha(hero.CastChannelNumber(1), 0f, 0.4f);
            }

            public override bool CanDoMount(KWPawn self) => false;
            public override bool CanDoPickupActor(KWPawn self) => false;
            public override bool StateIsInterruptible(KWPawn self) => false;
            public override void AnimEnd(Actor actor) { }
            public override void ChangeAnimation(KWPawn self) => self.Global_ChangeAnimation();
            public override void Tick(Actor actor, float delta)
            {
                var self = (KWPawn)actor;
                self.Global_Tick(delta);
                self.Acceleration = Vector.Zero;
                if (self.ActorToCarry == null || self.ActorToCarry.bDeleteMe) self.GotoState("StateIdle");
                else if (self is HPHeroPawn hero && hero.CastGetAnimSequence(hero.CastChannelNumber(1)) != hero.PickupAnimName)
                    hero.FinishCrackerPickup();
            }
        }

        public partial class StateCarryItem
        {
            public override void BeginState(Actor actor)
            {
                var self = (KWPawn)actor;
                self.MovementAnims[0] = self.CarryForwardAnimName;
                self.MovementAnims[1] = self.CarryBackwardAnimName;
                self.MovementAnims[2] = self.CarryStrafeLeftAnimName;
                self.MovementAnims[3] = self.CarryStrafeRightAnimName;
                self.IdleAnimName = self.CarryIdleAnimName;
                self.GroundSpeed = self.GroundCarrySpeed;
                if (self.BaseCarryMovementRate != 0f) self.BaseMovementRate = self.BaseCarryMovementRate;
                self.SetWalking(true);
                self.LoopAnim(self.IdleAnimName, 1f, 0.35f);
            }

            public override void EndState(Actor actor) => ((KWPawn)actor).SetWalking(false);
            public override bool CanDoMount(KWPawn self) => false;
            public override bool CanDoPickupActor(KWPawn self) => false;
            public override void ChangeAnimation(KWPawn self) => self.Global_ChangeAnimation();
            public override void Tick(Actor actor, float delta)
            {
                var self = (KWPawn)actor;
                self.Global_Tick(delta);
                if (self.aHolding != null && !self.aHolding.bDeleteMe) return;
                self.aHolding = null;
                self.RestoreCrackerCarryMovement();
                self.GotoState("StateIdle");
            }
        }

        public partial class stateThrowItem
        {
            public override void BeginState(Actor actor)
            {
                var self = (HPHeroPawn)actor;
                self.Acceleration = Vector.Zero;
                self.StartCrackerAnimation(self.ThrowAnimName, 1f, self.ThrowAnimStartFrame, 0.2f);
            }

            public override void EndState(Actor actor)
            {
                var self = (HPHeroPawn)actor;
                self.CastAnimBlendToAlpha(self.CastChannelNumber(1), 0f, 0.3f);
            }

            public override bool CanDoMount(KWPawn self) => false;
            public override bool CanDoPickupActor(KWPawn self) => false;
            public override bool StateIsInterruptible(KWPawn self) => false;
            public override void Tick(Actor actor, float delta)
            {
                var self = (KWPawn)actor;
                self.Global_Tick(delta);
                if (!self.bAllowMovementWhilePickupAndCarry) self.Acceleration = Vector.Zero;
                if (self is HPHeroPawn hero && hero.CastGetAnimSequence(hero.CastChannelNumber(1)) != hero.ThrowAnimName)
                    hero.FinishCrackerThrow();
            }
        }
    }

    public partial class KWAIController
    {
        public virtual void NotifyTouch(Actor Other) { }
        public virtual void NotifyFalling() { }

        public virtual void Global_NotifyOnStoppedAccelerating()
        {
            TCWaitToMoveTimer = TCWaitToMoveTimeOut;
            SetNewTCWaitToMoveTimeOut();
        }

        public virtual void Global_NotifyOnStartedAccelerating() { }

        public virtual void NotifyOnLeadCharStoppedAccelerating() =>
            MoveToLeadCharsSideTimer = Hp3Game.Defaults<KWAIController>(GetType()).MoveToLeadCharsSideTimer * RandRange(0.4f, 1.1f);
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPPawn
    {
        /// <summary>H3.11: HGame.HPPawn.Bump (HPPawn.uc 162): Super; PickupActor; a DamageThisTypeOnBump bumper is damaged
        /// and this pawn destroyed.</summary>
        public override void Global_Bump(Actor Other)
        {
            base.Global_Bump(Other);
            PickupActor(Other);
            if (DamageThisTypeOnBump != null && Other != null && DamageThisTypeOnBump.IsInstanceOfType(Other))
            {
                Other.TakeDamage((int)DamageAmount, this, Location, Velocity, null);
                Destroy();
            }
        }
    }

    public partial class HPCharacter
    {
        /// <summary>H3.11: HGame.HPCharacter.Bump (HPCharacter.uc 99): a lower-priority character bumped by a higher one
        /// steps aside for GetOutOfMyWayMoveTime (ConstantAcceleration across the bumper's way; KWPawn's tick clears it).</summary>
        public override void Global_Bump(Actor Other)
        {
            if (GetOutOfMyWayPriority > 0 && ExtraAccelTimer == 0f && Other is HPCharacter A && GetOutOfMyWayPriority < A.GetOutOfMyWayPriority)
            {
                Vector V;
                static Vector N2(Vector v) => new Vector(v.X, v.Y, 0f).SafeNormal();
                static Vector V2(Vector v) => new Vector(v.X, v.Y, 0f);
                if (!(A.Acceleration + A.ConstantAcceleration).IsZero()) V = N2(A.Acceleration + A.ConstantAcceleration);
                else if (!A.Velocity.IsZero()) V = N2(A.Velocity);
                else if (!vOldVelocity.IsZero()) V = V2(vOldVelocity);
                else if (!(Acceleration + ConstantAcceleration).IsZero()) V = V2(Acceleration + ConstantAcceleration);
                else return;
                ExtraAccelTimer = GetOutOfMyWayMoveTime;
                ConstantAcceleration = N2(Vector.Cross(Vector.Cross(V, V2(Location - A.Location)), V)) * 1000f;
            }
            base.Global_Bump(Other);
        }
    }
}
