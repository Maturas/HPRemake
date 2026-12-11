using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;
using MoveType = HP.Game.HP3.Core.Object.enumMoveType;

// H3.4 (hp3dev4): HGame.Poxie's flight and attack (work/hp3/src/HGame/Poxie.uc statePause / stateMove / stateAttack),
// used by the pixies and the Hogwarts Express flying books (HGame.FlyingBook extends Poxie: 'Attack' anim at 0.3666,
// FlyingBookProjectile trail), and HGame.Pebble, the projectile they throw. Before H3.4 an active book only hovered.
// H3.CHK: the sounds are ported (Fights.cs: Poxie/FlyingBook Play*Sound, stateMove's slide).
namespace HP.Game.HP3.HGame
{
    public partial class Poxie
    {
        /// <summary>Poxie.TurnToTarget: the AI controller turns to the actor.</summary>
        public virtual void TurnToTarget(Actor A) { if (A != null) KWAIController?.TurnToActor(A); }
        public virtual bool ShouldDoAttack() => false;
        /// <summary>Poxie.PlayMoveStartAnim.</summary>
        public virtual void PlayMoveStartAnim() => PlayAnim(MoveStartAnimName, RandRange(0.8f, 1.2f), 0.1f);

        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            PoxieTrailEmitter?.Kill();
        }

        public partial class statePause
        {
            /// <summary>statePause.PickTargetKid: the player hero or one of his trailing characters, at random.</summary>
            public override Actor PickTargetKid(Poxie self)
            {
                var A = new Actor[3];
                int C = 0;
                A[C++] = self.Level.PlayerHeroActor;
                if (self.Level.PlayerHeroActor is KWPawn k)
                    for (int i = 0; i < 2; i++)
                        if (k.TrailingChar[i] != null) A[C++] = k.TrailingChar[i];
                return A[self.Rand(C)];
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Poxie)a;
                switch (pc)
                {
                    case 0:
                        self.StopMoveSound();
                        self.LoopAnim(self.IdleAnimName, self.RandRange(0.8f, 1.2f), 0.2f);
                        if (self.FRand() < self.ChanceOfPauseTalk / 100f) self.PlayTalkSound();
                        self.aTarget = self.PickTargetKid();
                        self.TurnToTarget(self.aTarget);
                        self.Sleep(self.RandRange(self.PauseTime.Min, self.PauseTime.Max));
                        return 1;
                    case 1:
                        if ((self.bCanThrowRocks && self.FRand() < self.fRockThrowChance) || self.ShouldDoAttack()) { self.GotoState("stateAttack"); return Stop; }
                        self.GotoState("stateMove");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateMove
        {
            /// <summary>stateMove.BeginState: the next point — a random move point at least 10 UU away, else a random
            /// horizontal offset of MovementDistRange from the start location, ±30 UU up/down.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Poxie)a;
                self.vLastLoc = self.Location;
                if (self.MovePointsArray.Count >= 2)
                {
                    Actor A;
                    int guard = 0;
                    do A = self.MovePointsArray[self.Rand(self.MovePointsArray.Count)];
                    while ((A.Location - self.Location).Size() <= 10f && ++guard < 64);   // guard: not the original (no endless loop)
                    self.vNewLoc = A.Location;
                }
                else
                {
                    var V = Normal(Hp3Game.VRand(self) * new Vector(1f, 1f, 0f));
                    V *= self.RandRange(self.MovementDistRange.Min, self.MovementDistRange.Max);
                    V.Z = self.RandRange(-30f, 30f);
                    self.vNewLoc = self.vStartLoc + V;
                }
            }

            public override void EndState(Actor a) => ((Poxie)a).FlyToDel?.GoInactive();

            /// <summary>stateMove.Tick: face the destination for the first third of the flight, then the hero.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (Poxie)a;
                if (self.FlyToDel != null && !self.FlyToDel.IsInactive())
                {
                    if (self.FlyToDel.GetFlyToPercent() < 0.33f) self.KWAIController?.TurnToPoint(self.vNewLoc);
                    else self.TurnToTarget(self.Level.PlayerHeroActor);
                }
            }

            /// <summary>stateMove.DoMovementFlyTo: fly to vNewLoc at RandRange(fMoveSpeedMin, Max) along a curve bent
            /// up/down/sideways by MoveCurveFactor, then statePause; the delegate moves with MoveSmooth.</summary>
            public override void DoMovementFlyTo(Poxie self)
            {
                float MoveTimeTotal = (self.vNewLoc - self.vLastLoc).Size() / self.RandRange(self.fMoveSpeedMin, self.fMoveSpeedMax);
                Vector V = default;
                switch (self.Rand(4))
                {
                    case 0: V = new Vector(0f, 0f, self.MoveCurveFactor); break;
                    case 1: V = new Vector(0f, 0f, -self.MoveCurveFactor); break;
                    case 2: V = new Vector(0f, self.MoveCurveFactor, 0f); break;
                    case 3: V = new Vector(0f, -self.MoveCurveFactor, 0f); break;
                }
                self.PlayMoveSound();
                self.DoFlyTo(self.vNewLoc, self.bUseEaseBetweenForMovement ? MoveType.MOVE_TYPE_EASE_FROM_AND_TO : MoveType.MOVE_TYPE_EASE_TO, MoveTimeTotal, "statePause", V);
                if (self.FlyToDel != null) self.FlyToDel.bUseMoveSmoothInsteadOfSetLocation = true;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Poxie)a;
                switch (pc)
                {
                    case 0:
                        if (self.bTurnBeforeMoving) self.Controller?.TurnToPoint(self.vNewLoc);
                        goto case 1;
                    case 1:
                        if (self.bTurnBeforeMoving && Vector.Dot(self.Rotation.Vector(), Normal(self.vNewLoc - self.Location)) < 0.71f) { self.Sleep(0.0001f); return 1; }
                        self.DoMovementFlyTo();
                        // H3.CHK: as decompiled — door_sliding02, volume 20, the RandRange in the Radius argument.
                        self.PlaySound(new ObjRef("SoundEffects.Objects.door_sliding02"), SoundSlot.None, 20f, false, new FxRandom(self, 31).RandRange(0.5f, 0.7f));   // FxRandom (labelled)
                        self.PlayMoveStartAnim();
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.LoopAnim(self.MoveLoopAnimName, self.RandRange(0.8f, 1.2f), 0.3f);
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateAttack
        {
            /// <summary>stateAttack.ThrowRock: a Pebble toward the target (5 UU out, 5 up), life 5–8 s, thrown on a
            /// 30° arc at ThrowVelScalar of gravity (the rest cancelled by ConstantAcceleration), its trail emitter; the
            /// manager's ProjectileDamage.</summary>
            public override void ThrowRock(Poxie self)
            {
                if (self.aTarget == null || self.aTarget.bDeleteMe) return;
                var A = self.FancySpawn(typeof(Pebble), null, default, self.Location + Normal(self.aTarget.Location - self.Location) * 5f + new Vector(0f, 0f, 5f)) as KWPawn;
                if (A == null) return;
                A.LifeSpan = self.RandRange(5f, 8f);
                float gz = self.PhysicsVolume != null ? self.PhysicsVolume.Gravity.Z : -950f;
                A.Velocity = Hp3Game.ComputeTrajectoryByAngle(A.Location, self.aTarget.Location + new Vector(0f, 0f, 30f), 30f, gz * self.ThrowVelScalar);
                A.ConstantAcceleration = new Vector(0f, 0f, -(1f - self.ThrowVelScalar) * gz);
                (A as Pebble)?.SpawnPebbleEmitter(self.RocksTrailEmitterClass, self.RocksBurstEmitterClass);
                if (self.manager != null) A.Damage = self.manager.ProjectileDamage;
                A.Instigator = self;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Poxie)a;
                switch (pc)
                {
                    case 0:
                        self.TurnToTarget(self.aTarget);
                        self.PlayAnim(self.ThrowProjAnimName, self.fRockThrowAnimRate, 0.25f);
                        self.Sleep(self.ThrowAnimFrame * 1f / self.fRockThrowAnimRate);
                        return 1;
                    case 1:
                        self.PlayAttackSound();
                        self.ThrowRock();
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.GotoState("stateMove");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class Pebble
    {
        public override bool GiveDamageToBase(Actor Base) => false;

        /// <summary>Pebble.Landed / HitWall: gone in 0.05–0.1 s with its trail; the burst emitter.</summary>
        public override void Global_Landed(Vector Normal)
        {
            base.Global_Landed(Normal);
            Burst();
        }

        public override void Global_HitWall(Vector Normal, Actor Wall)
        {
            base.Global_HitWall(Normal, Wall);
            Burst();
        }

        void Burst()
        {
            LifeSpan = RandRange(0.05f, 0.1f);
            if (pEmitter != null) pEmitter.LifeSpan = LifeSpan;
            if (PebbleBurstEmitterClass != null) Spawn(PebbleBurstEmitterClass);
        }

        /// <summary>Pebble.SpawnPebbleEmitter: the trail emitter (owned, PHYS_Trailer, same life span), spawned with no
        /// collision size; the explode class for later.</summary>
        public virtual void SpawnPebbleEmitter(Type eTrailClass, Type eExplodeClass)
        {
            if (eTrailClass == null) return;
            float CollisionR = CollisionRadius, CollisionH = CollisionHeight;
            SetCollisionSize(0f, 0f);
            pEmitter = Spawn(eTrailClass, this) as HP.Game.HP3.Engine.Emitter;
            if (pEmitter != null)
            {
                pEmitter.SetPhysics(EPhysics.PHYS_Trailer);
                pEmitter.LifeSpan = LifeSpan;
            }
            SetCollisionSize(CollisionR, CollisionH);
            PebbleBurstEmitterClass = eExplodeClass;
        }

        /// <summary>Pebble.Bump: the first hero it bumps hears sparkleball_hit01–03 (SLOT_None, volume 10, pitch 0.9–1.1;
        /// H3.CHK) and takes Damage (Crushed).</summary>
        public override void Global_Bump(Actor Other)
        {
            base.Global_Bump(Other);
            if (!bGaveDamage && Other is HPHeroPawn)
            {
                bGaveDamage = true;
                var fx = new FxRandom(this, 32);   // FxRandom (labelled)
                PlaySound(new ObjRef("SoundEffects.Magic.sparkleball_hit0" + (fx.Rand(3) + 1)), SoundSlot.None, 10f, false, null, fx.RandRange(0.9f, 1.1f));
                Other.TakeDamage((int)Damage, Instigator, Location, Vector.Zero, "Crushed");
            }
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>
        /// Actor.ComputeTrajectoryByAngle(Start, End, AngleDegrees, GravityZ) (KW-UE2 native): the launch velocity that
        /// reaches End from Start when thrown at the angle above the horizontal under gravity GravityZ (negative).
        /// **Not the original (reconstructed, uncertain):** the native was not traced; this is the ballistic solution
        /// v² = g·d² / (2·cos²θ·(d·tanθ − h)); when the target is out of reach at that angle, the direct line at 45°
        /// reach speed.
        /// </summary>
        public static Vector ComputeTrajectoryByAngle(Vector Start, Vector End, float AngleDeg, float GravityZ)
        {
            var D = End - Start;
            var H = new Vector(D.X, D.Y, 0f);
            float d = H.Size(), h = D.Z, g = -GravityZ;
            float th = AngleDeg * (float)Math.PI / 180f;
            float c = (float)Math.Cos(th), t = (float)Math.Tan(th);
            float den = 2f * c * c * (d * t - h);
            if (d < 1e-3f || g <= 0f || den <= 0f)
            {
                float v0 = (float)Math.Sqrt(Math.Max(1f, g * Math.Max(d, 1f)));
                return D.SafeNormal() * v0;
            }
            float v = (float)Math.Sqrt(g * d * d / den);
            var dir = H * (1f / d);
            return dir * (v * c) + new Vector(0f, 0f, v * (float)Math.Sin(th));
        }
    }
}
