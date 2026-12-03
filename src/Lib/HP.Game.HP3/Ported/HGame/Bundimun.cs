using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// hp3content7: the bundimun (work/hp3/src/HGame/Bundimun.uc, BundimunController.uc, BundimunSpell.uc) — HP3_Ch2DraconiforsB's
// floor slimes. Triggered by the hero it rises (RiseUp: 2 s, the Rise animation, then collision and a spell target), turns
// slowly in place spitting goo (StateGetFriendly: the looping Attack animation's notifies launch a BundimunSpell; it keeps
// its distance from the hero round its home; after fFallTime it sinks). Rictusempra (RictusempraSpell_Combat) knocks it
// dizzy (DoRictoHit → DoFreeze: frozen for fFreezeTime), then it sinks (DoFall) and is destroyed — its DestroyedEvent opens
// the way on; a hero landing on a frozen bundimun bounces off it (PawnLandedOnMe → PlayBounce: the goodies, destroyed).
// Labelled deviations:
// * the action animation channel is not modelled (the Play* animations run on the base channel, AnimBlendToAlpha /
//   AnimBlendParams are not called) and FinishAnim(channel) is a poll on the bundimun's animation (as ImpController);
// * effects (BundRise, BundDizzy, BundDie, BundStomp, BundGoo, BundSteam, BundBall) are spawned as the script does but have
//   no simulation role; KWAddShadow is not called; sounds (AnimNotify_KWSound) are not played;
// * KWPawn.PlayIdle → AnimateStanding is not ported: the bundimun's PlayIdle loops IdleAnimName ('Underground');
// * KWAIController.Init's route lookup is not run (no bundimun has a RouteName);
// * SetCollision(true) keeps the blocking flags (UE2 AActor::execSetCollision: the omitted optional arguments default to the
//   current flags — uncertain; DraconisForsFireSpell's port assumes false), so a hero can stand on a risen bundimun;
// * GetBoneRotation('SnoutEnd') is the rotation of the bone's axes when the mesh's bone data is loaded, else the pawn's.
namespace HP.Game.HP3.HGame
{
    public partial class Bundimun
    {
        /// <summary>Bundimun.PostBeginPlay: Super — Creatures.PostBeginPlay: myRandSeed, RandomlyChangeAtts, HPPawn's,
        /// CreateKWAIController — then the collision 0.8 × the radius × DrawScale and the height × DrawScale, walking
        /// physics, idle.</summary>
        public override void Global_PostBeginPlay()
        {
            myRandSeed = FRand();
            RandomlyChangeAtts(myRandSeed);
            HPPawnPostBeginPlay();
            CreateKWAIController();
            AddAnimNotifys();
            SetCollisionSize(CollisionRadius * 0.8f * DrawScale, CollisionHeight * DrawScale);
            SetMovementPhysics();
            PlayIdle();
        }

        /// <summary>Creatures.RandomlyChangeAtts (inherited unchanged; as LapiforPawn's copy): every RandRange drawn as the
        /// script (the bundimun's ranges are 1-1).</summary>
        public override void RandomlyChangeAtts(float randSeed)
        {
            float SizeModifier = RandRange(RandSizeRange.Min, RandSizeRange.Max);
            DrawScale *= SizeModifier;
            SetCollisionSize(CollisionRadius * SizeModifier, CollisionHeight * SizeModifier);
            float sx = RandRange(RandSizeRange_X.Min, RandSizeRange_X.Max);
            float sy = RandRange(RandSizeRange_Y.Min, RandSizeRange_Y.Max);
            float sz = RandRange(RandSizeRange_Z.Min, RandSizeRange_Z.Max);
            DrawScale3D = new Vector(DrawScale3D.X * sx, DrawScale3D.Y * sy, DrawScale3D.Z * sz);
            float speedModifier = RandRange(RandSpeedRange.Min, RandSpeedRange.Max);
            GroundRunSpeed *= speedModifier;
            GroundWalkSpeed *= speedModifier;
            BaseMovementRate *= speedModifier;
            fAttackRange *= RandRange(0.8f, 1.2f);
            TimeBetweenAttacks *= RandRange(0.8f, 1.2f);
            if (RandColorRange.Min != 1f || RandColorRange.Max != 1f)
            {
                RandRange(RandColorRange.Min, RandColorRange.Max);
                RandRange(RandColorRange.Min, RandColorRange.Max);
                RandRange(RandColorRange.Min, RandColorRange.Max);
                Unported.Call("HGame.Creatures.RandomlyChangeAtts(SetSkinColor)");
            }
        }

        /// <summary>KWPawn.PlayIdle (see the file note): the idle animation looped.</summary>
        public override void PlayIdle() => LoopAnim(IdleAnimName, 1f, 0.3f);

        public override void Global_Tick(float delta) => KWPawnTick(delta);

        /// <summary>KWPawn.Destroyed's DestroyedEvent (scoped, see KWPawn.Global_Destroyed): Ibundi opens Iport.</summary>
        public override bool Ue2SendsDestroyedEvent => true;

        /// <summary>Creatures.Trigger (inherited): the controller's Trigger (no DefaultTriggerState on a bundimun).</summary>
        public override void Global_Trigger(Actor Other, Pawn inst) => Controller?.Trigger(Other, inst);

        /// <summary>Bundimun.AddAnimNotifys: Super; Bounce 15.17 → AnimNotify_Bounce, Attack 6 and 18 → AnimNotify_Attack,
        /// Rise 25 → AnimNotify_Rise (the GreaterBundimun animation set).</summary>
        public override void AddAnimNotifys()
        {
            base.AddAnimNotifys();
            Hp3Game.AddNotifyUe2(this, "Bounce", 15.17f, "AnimNotify_Bounce");
            Hp3Game.AddNotifyUe2(this, "Attack", 6f, "AnimNotify_Attack");
            Hp3Game.AddNotifyUe2(this, "Attack", 18f, "AnimNotify_Attack");
            Hp3Game.AddNotifyUe2(this, "Rise", 25f, "AnimNotify_Rise");
        }

        public virtual void AnimNotify_Bounce()
        {
            if (BouncePawn == null) return;
            CalcLanderBounce(BouncePawn);
            BouncePawn.SetPhysics(EPhysics.PHYS_Falling);
        }

        public virtual void AnimNotify_Attack() => (Controller as BundimunController)?.LaunchBundBall();
        public virtual void AnimNotify_Rise() => (Controller as BundimunController)?.KillBundiFX();

        /// <summary>Bundimun.SetVelocityToTarget: the lander thrown at the bundimun or BounceTarget tagged TargetTag in
        /// fTimeToHitTarget.</summary>
        public virtual bool SetVelocityToTarget(KWPawn lander)
        {
            foreach (var b in AllActors<Bundimun>())
                if (TargetTag == b.Tag) { lander.Velocity = ComputeTrajectoryByTime(Location, b.Location, fTimeToHitTarget); return true; }
            foreach (var t in AllActors<BounceTarget>())
                if (TargetTag == t.Tag) { lander.Velocity = ComputeTrajectoryByTime(Location, t.Location, fTimeToHitTarget); return true; }
            return false;
        }

        /// <summary>Bundimun.CalcLanderBounce: the lander pushed off sideways (at least a quarter out in X and Y), falling.</summary>
        public virtual void CalcLanderBounce(KWPawn lander)
        {
            var N = Normal(lander.Location - Location);
            if (Math.Abs(N.X) + Math.Abs(N.Y) < 0.5f)
            {
                N.X += N.X > 0f ? 0.25f : -0.25f;
                N.Y += N.Y > 0f ? 0.25f : -0.25f;
                N = Normal(N);
            }
            var V = Location + N * 4f;
            lander.Velocity = ComputeTrajectoryByTime(Location, V, 0.01f);
            lander.SetPhysics(EPhysics.PHYS_Falling);
        }

        /// <summary>Bundimun.PawnLandedOnMe: not frozen → Super; frozen → the stomp effect, the bounce, the hero's bundimun
        /// jump, EventToSendOnBounce; the lander does not land.</summary>
        public override bool PawnLandedOnMe(KWPawn lander)
        {
            if (!bFrozen) return base.PawnLandedOnMe(lander);
            BouncePawn = lander;
            BouncePawnVelocity = lander.Velocity;
            if (fxBundStomp == null)
            {
                fxBundStomp = Spawn<BundStomp>(SpawnLocation: Location + new Vector(0f, 0f, 1f) * CollisionHeight);
                fxBundStomp?.SetOwner(this);
            }
            (Controller as BundimunController)?.PlayBounceAnimation();
            (lander as HPHeroPawn)?.DoBundimunJump();
            TriggerEvent(EventToSendOnBounce, this, null);
            return false;
        }

        public virtual void KillBundStomp()
        {
            if (fxBundStomp != null) { fxBundStomp.Kill(); fxBundStomp = null; }
        }

        public virtual int PlayFriendly() { LoopAnim("Attack", fAttackAnimSpeed, 0.001f); return ActionAnimationChannel; }
        public virtual int PlayRise() { PlayAnim("Rise", 1f, 0.001f); return ActionAnimationChannel; }
        public virtual int PlayRictuHit() { PlayAnim("RictuHit", 1f, 0.001f); return ActionAnimationChannel; }
        public virtual int PlayDazed() { LoopAnim("Dazed", 1f, 0f); return ActionAnimationChannel; }
        public virtual int PlayBounce() { PlayAnim("Bounce", 1f, 0f); return ActionAnimationChannel; }
        public virtual int PlaySink() { PlayAnim("Sink", 1f, 0.001f); return ActionAnimationChannel; }

        /// <summary>FinishAnim(ActionAnimationChannel) of the controller's code (see the file note).</summary>
        internal bool AnimDone() => bDeleteMe || bAnimFinished || bAnimLoop || (AnimRate == 0f && TweenRate == 0f);

        /// <summary>GetBoneRotation (see the file note).</summary>
        internal Rotator SnoutRotation(Coords c, bool ok) => ok ? Pawn.OrthoRotationTrunc(c.XAxis, c.YAxis, c.ZAxis) : Rotation;
    }

    public partial class HPHeroPawn
    {
        /// <summary>HPHeroPawn.DoBundimunJump: StateBundimunJump (the bundimun-jump animations).</summary>
        public virtual void DoBundimunJump() => GotoState("StateBundimunJump");

        public partial class StateBundimunJump
        {
            public override void BeginState(Actor actor) => ((HPHeroPawn)actor).BundiJumpAnimChannel = 1;
            public override void PlayJump(KWPawn self) { }

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>Begin: BundiJump1Anim once, then BundiJump2Anim looped, back to the global state (the animation channel
            /// as the file note: the base channel).</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (HPHeroPawn)actor;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(self.BundiJump1Anim, 1f, 0.3f);
                        return 1;
                    case 1:
                        if (!(self.bAnimFinished || self.bAnimLoop || (self.AnimRate == 0f && self.TweenRate == 0f))) { self.Sleep(0.05f); return 1; }
                        self.LoopAnim(self.BundiJump2Anim, 1f, 0.3f);
                        self.GotoState(Name.None);
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class BundimunController
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        public override void Global_Possess(Pawn aPawn)
        {
            base.Global_Possess(aPawn);
            Bundimun = aPawn as Bundimun;
        }

        /// <summary>BundimunController.Init: Super (CreatureController: Creature; KWAIController: see the file note); walking
        /// physics, home (z 0) and the start yaw.</summary>
        public override void Init()
        {
            if (KWPawn == null) KWPawn = Pawn as KWPawn;
            Creature = Pawn as Creatures;
            Pawn.SetMovementPhysics();
            vHome = Pawn.Location;
            vHome.Z = 0f;
            YawAngle = Pawn.Rotation.Yaw;
        }

        public virtual void Global_KillBundiFX() { }

        /// <summary>BundimunController.IsSafeDir: nothing two radii that way, and floor below there.</summary>
        public virtual bool IsSafeDir(Vector direction)
        {
            var newPoint = Pawn.Location + Normal(direction) * 2f * Pawn.CollisionRadius;
            if (Trace(out _, out _, newPoint, Pawn.Location, false) != null) return false;
            if (Trace(out _, out _, newPoint + new Vector(0f, 0f, -(Pawn.CollisionHeight + 5f)), newPoint, false) == null) return false;
            return true;
        }

        /// <summary>BundimunController.DoGoodieSpawning: GoodieCount goodies thrown out of the bundimun.</summary>
        public virtual void DoGoodieSpawning()
        {
            for (int i = 0; i < Bundimun.GoodieCount; i++)
            {
                var v1 = Pawn.Location + Normal(new Vector(RandRange(-100f, 100f), RandRange(-100f, 100f), RandRange(0f, 200f)));
                var V = Pawn.ComputeTrajectoryByTime(Pawn.Location, v1, 0.01f);
                var A = FancySpawn(Bundimun.GoodieToSpawn, this, default, Pawn.Location);
                if (A == null) continue;
                A.Velocity = V;
                A.SetPhysics(EPhysics.PHYS_Falling);
            }
        }

        /// <summary>BundimunController.OnHandleSpell: not from a creature; HPAIController's (the pawn's handler); idle or
        /// friendly: EventToSendOnRictusempra, and the hit that beats it → DoRictoHit.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (castedBy != null && castedBy is Creatures) return false;
            base.Global_OnHandleSpell(spell, vHitLocation, castedBy);
            if (!(IsInState("StateIdle") || IsInState("StateGetFriendly"))) return true;
            TriggerEvent(Bundimun.EventToSendOnRictusempra, this, null);
            if (--Bundimun.iNumHitsToBeat <= 0) GotoState("DoRictoHit");
            return true;
        }

        public virtual void PlayBounceAnimation() => GotoState("PlayBounce");

        public virtual void SeePlayer(Pawn P) { }

        /// <summary>BundimunController.Trigger: by a hero → the enemy, RiseUp.</summary>
        public override void Global_Trigger(Actor Other, Pawn P)
        {
            if (!(Other is HPHeroPawn)) return;
            Enemy = P;
            GotoState("RiseUp");
        }

        /// <summary>BundimunController.LaunchBundBall: a goo ball from the snout, iGooRange (±fGooRangeTweak) out at
        /// (-0.5, 1, 0) in the snout's frame, thrown at 45°, attached to the snout, its damage and life time set.</summary>
        public virtual void LaunchBundBall()
        {
            var b = Bundimun;
            if (b == null || b.bDeleteMe) return;
            bool ok = b.Ue2GetBoneCoords("SnoutEnd", out var c);
            var VStart = ok ? c.Origin : b.Location;
            var rot = b.SnoutRotation(c, ok);
            GetAxes(rot, out var ax, out var ay, out var az);
            var dir = Normal(new Vector(-0.5f, 1f, 0f));   // >> GetBoneRotation
            vTemp2 = VStart + (ax * dir.X + ay * dir.Y + az * dir.Z) * b.iGooRange * RandRange(1f - b.fGooRangeTweak, 1f + b.fGooRangeTweak);
            vTemp = Hp3Game.ComputeTrajectoryByAngle(VStart, vTemp2, 45f, b.PhysicsVolume?.Gravity.Z ?? -950f);
            var smallSpell = b.SpawnSpellEx(b.spellClass, VStart, (vTemp2 - VStart).Rotation());
            if (smallSpell == null) return;
            b.AttachToBone(smallSpell, "SnoutEnd");
            smallSpell.Velocity = vTemp;
            smallSpell.Damage = b.fGooDamage;
            smallSpell.SpellLifeTime = b.fGooLifetime;
            smallSpell.Launch();
        }

        public virtual void KillDizzyFX() => DizzyFX?.Destroy();

        Actor FX(Type t, Vector loc)
        {
            var fx = Spawn(t, this, default, loc);
            if (fx == null) return null;
            fx.SetOwner(Pawn);
            fx.bCollideWorld = true;
            fx.bBlockActors = false;
            fx.bBlockPlayers = false;
            return fx;
        }

        public partial class PlayBounce
        {
            public override void PlayBundiFX(BundimunController self)
            {
                var Loc = self.Pawn.Location; Loc.Z -= self.CollisionHeight + 1f;
                self.DieFX = self.FX(typeof(BundDie), Loc) as BundDie;
            }
            public override void KillBundiFX(BundimunController self) => self.DieFX?.Destroy();

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;
            public override int Code(Actor actor, int pc)
            {
                var self = (BundimunController)actor;
                var b = self.Bundimun;
                if (b == null || b.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:
                        self.AnimationChannel = b.PlayBounce();
                        return 1;
                    case 1:
                        if (!b.AnimDone()) { self.Sleep(0.05f); return 1; }
                        self.DoGoodieSpawning();
                        self.KillDizzyFX();
                        self.PlayBundiFX();
                        b.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class StateIdle
        {
            public override void BeginState(Actor self) { }
            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;
            public override int Code(Actor actor, int pc)
            {
                ((BundimunController)actor).Bundimun?.PlayIdle();
                return Stop;
            }
        }

        public partial class RiseUp
        {
            public override void BeginState(Actor actor)
            {
                var self = (BundimunController)actor;
                if (self.Bundimun != null) self.Bundimun.bUnlit = false;
            }
            public override void PlayBundiFX(BundimunController self)
            {
                var Loc = self.Location; Loc.Z -= self.CollisionHeight + 1f;
                self.RiseFX = self.FX(typeof(BundRise), Loc) as BundRise;
            }
            public override void KillBundiFX(BundimunController self) => self.RiseFX?.Destroy();

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;
            /// <summary>Begin: the rise effect, 2 s, the Rise animation; then a collider (blocking kept, see the file note)
            /// and a spell target, StateGetFriendly.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (BundimunController)actor;
                var b = self.Bundimun;
                if (b == null || b.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:
                        self.PlayBundiFX();
                        self.Sleep(2f);
                        return 1;
                    case 1:
                        self.AnimationChannel = b.PlayRise();
                        return 2;
                    case 2:
                        if (!b.AnimDone()) { self.Sleep(0.05f); return 2; }
                        b.SetCollision(true, b.bBlockActors, b.bBlockPlayers);
                        b.bProjTarget = true;
                        self.GotoState("StateGetFriendly");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class StateGetFriendly
        {
            public override void BeginState(Actor actor)
            {
                var self = (BundimunController)actor;
                self.Pawn.bPhysicsAnimUpdate = Hp3Game.Defaults<Pawn>(self.Pawn.GetType()).bPhysicsAnimUpdate;
                self.SetTimer(self.Bundimun.fFallTime, false);
            }

            public override void Tick(Actor actor, float fDeltaTime)
            {
                var self = (BundimunController)actor;
                self.YawAngle += (int)(self.Bundimun.iRotationRate * fDeltaTime * 100f);
                Hp3Game.TurnToYaw(self, self.YawAngle);
            }

            public override void Timer(Actor actor) => ((BundimunController)actor).GotoState("DoFall");

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;
            /// <summary>Begin (every 0.3 s): the Attack loop; away from a hero within 2 goo ranges; toward one within the
            /// chase threshold (beyond 2.2 goo ranges) while near home or the hero is homeward; else home.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (BundimunController)actor;
                var b = self.Bundimun;
                if (b == null || b.bDeleteMe) return Stop;
                self.AnimationChannel = b.PlayFriendly();
                self.Pawn.Acceleration *= new Vector(0f, 0f, 1f);
                if (self.Enemy == null) { self.GotoState("StateIdle"); return Stop; }
                self.vEnemyDir = self.Enemy.Location - self.Pawn.Location;
                self.vHomeDir = self.vHome - self.Pawn.Location;
                float d = self.vEnemyDir.Size();
                if (d < b.iGooRange * 2f) self.Pawn.Acceleration += Normal(-self.vEnemyDir) * b.fChaseSpeed;
                else if (b.fChaseThreasold != 0f)
                {
                    if (d < b.fChaseThreasold && d > b.iGooRange * 2.2f)
                    {
                        if (self.vHomeDir.Size() < b.fChaseRadius || Vector.Dot(self.vHomeDir, self.vEnemyDir) > 0f)
                            self.Pawn.Acceleration += Normal(self.vEnemyDir) * b.fChaseSpeed;
                    }
                    else self.Pawn.Acceleration += Normal(self.vHomeDir) * b.fChaseSpeed;
                }
                self.Sleep(0.3f);
                return 0;
            }
        }

        public partial class DoFreeze
        {
            public override void BeginState(Actor actor)
            {
                var self = (BundimunController)actor;
                var b = self.Bundimun;
                b.bFrozen = true;
                b.fChaseSpeed = 0f;
                b.iRotationRate = 0;
                self.Pawn.Acceleration = Vector.Zero;
                self.Pawn.Velocity = Vector.Zero;
                self.SetTimer(b.fFreezeTime, false);
            }
            public override void PlayBundiFX(BundimunController self)
            {
                var Loc = self.Pawn.Location; Loc.Z += self.CollisionHeight;
                self.DizzyFX = self.FX(typeof(BundDizzy), Loc) as BundDizzy;
            }
            public override void Timer(Actor actor) => ((BundimunController)actor).GotoState("DoFall");

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;
            public override int Code(Actor actor, int pc)
            {
                ((BundimunController)actor).PlayBundiFX();
                return Stop;
            }
        }

        public partial class DoFall
        {
            public override void BeginState(Actor actor) => ((BundimunController)actor).Bundimun.bFrozen = false;
            public override void PlayBundiFX(BundimunController self)
            {
                var Loc = self.Pawn.Location; Loc.Z -= self.CollisionHeight + 1f;
                self.RiseFX = self.FX(typeof(BundRise), Loc) as BundRise;
            }
            public override void KillBundiFX(BundimunController self) => self.RiseFX?.Destroy();

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;
            /// <summary>Begin: the dizzy effect off, the sink effect, the Sink animation, 2 s, destroyed.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (BundimunController)actor;
                var b = self.Bundimun;
                if (b == null || b.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:
                        self.KillDizzyFX();
                        self.PlayBundiFX();
                        self.AnimationChannel = b.PlaySink();
                        return 1;
                    case 1:
                        if (!b.AnimDone()) { self.Sleep(0.05f); return 1; }
                        self.Sleep(2f);
                        return 2;
                    case 2:
                        self.KillBundiFX();
                        b.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class DoRictoHit
        {
            public override void BeginState(Actor self) { }
            public override bool NotifyBump(KWAIController self, Actor Other) => true;
            public override bool NotifyHitWall(Controller self, Vector HitNormal, Actor Wall)
            {
                var p = self.Pawn;
                p.Acceleration = MirrorVectorByNormal(p.Acceleration, HitNormal);
                p.Velocity = MirrorVectorByNormal(p.Velocity, HitNormal);
                return true;
            }

            static readonly string[] labels = { "Begin", "flip", "Wait" };
            public override string[] Labels => labels;
            /// <summary>Begin/flip: the RictuHit animation; Wait: until it is down (not falling); dazed, DoFreeze.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (BundimunController)actor;
                var b = self.Bundimun;
                if (b == null || b.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.AnimationChannel = b.PlayRictuHit();
                        return 3;
                    case 3:
                        if (!b.AnimDone()) { self.Sleep(0.05f); return 3; }
                        goto case 2;
                    case 2:
                        self.Sleep(0.05f);
                        return 4;
                    case 4:
                        if (self.Pawn.Physics == EPhysics.PHYS_Falling) return 2;
                        self.AnimationChannel = b.PlayDazed();
                        self.GotoState("DoFreeze");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class BundimunSpell
    {
        /// <summary>BundimunSpell.Launch: SetCollision(true) (as DraconisForsFireSpell's port: blocking off), colliding with
        /// the world, the launch time, StateProjectile.</summary>
        public override void Launch()
        {
            SetCollision(true, false, false);
            bCollideWorld = true;
            CreationTime = Level.TimeSeconds;
            GotoState("StateProjectile");
        }

        /// <summary>BundimunSpell.OnSpellHitHPawn: only heroes and the player pawn are hurt (the spell's damage, a push).</summary>
        public override bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation)
        {
            if (!(aHit is HPHeroPawn) && !aHit.IsPlayerPawn()) return false;
            aHit.TakeDamage((int)Damage, null, Location, Normal2D(Velocity) * 50f, Name.None);
            return true;
        }

        public override void Global_Bump(Actor Other)
        {
            if (!(Other is HPHeroPawn) && Other != Level.PlayerHeroActor) return;
            Other.TakeDamage((int)Damage, null, Location, Normal2D(Velocity) * 50f, Name.None);
        }

        static Vector Normal2D(Vector v) => Normal(new Vector(v.X, v.Y, 0f));

        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            fxFlyParticleEffect?.Kill();
            fxGooParticleEffect?.Kill();
            fxSteamParticleEffect?.Kill();
        }

        public partial class StateProjectile
        {
            public override void BeginState(Actor actor)
            {
                var self = (BundimunSpell)actor;
                self.SetPhysics(EPhysics.PHYS_Falling);
                self.bCollideWorld = true;
                if (self.fxFlyParticleEffect == null && self.fxFlyParticleEffectClass != null)
                {
                    self.fxFlyParticleEffect = self.Spawn(self.fxFlyParticleEffectClass, self) as SpellFlyEmitter;
                    self.fxFlyParticleEffect?.DoSetup(self);
                }
                self.SetTimer(2.5f, false);
            }
            public override void Landed(Actor actor, Vector HitNormal)
            {
                actor.SetTimer(0f, false);
                actor.GotoState("StateOnFloor");
            }
            public override void Timer(Actor actor) => Landed(actor, new Vector(0f, 0f, 1f));
        }

        public partial class StateOnFloor
        {
            public override void BeginState(Actor actor)
            {
                var self = (BundimunSpell)actor;
                self.fxFlyParticleEffect?.Kill();
                if (self.fxGooParticleEffect == null) { self.fxGooParticleEffect = self.Spawn<BundGoo>(self); self.fxGooParticleEffect?.SetOwner(self); }
                if (self.fxSteamParticleEffect == null) { self.fxSteamParticleEffect = self.Spawn<BundSteam>(self); self.fxSteamParticleEffect?.SetOwner(self); }
                self.SetTimer(Math.Max(0.1f, self.SpellLifeTime - (self.Level.TimeSeconds - self.CreationTime)), false);
            }
            public override void Timer(Actor actor)
            {
                var self = (BundimunSpell)actor;
                self.fxGooParticleEffect?.Kill();
                self.fxSteamParticleEffect?.Kill();
                self.OnSpellShutdown();
                self.Destroy();
            }
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPPawn
    {
        /// <summary>HPPawn.Destroyed (hp3content7): Super (KWPawn.Destroyed); the pawn's companion spell trigger destroyed.
        /// **Not ported:** GenericAttachedEmitter, EmitterToSpawnOnDestroy (effects) and DamageDestroySounds.</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            if (aCompanionSpellTrigger != null) aCompanionSpellTrigger.Destroy();
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>KWPawn.Destroyed (hp3content7): DestroyedEvent (not when destroyed in the tick it was made: CreationTime);
        /// Super. **Not ported:** the shadow, the attached actors (AttachedActorArray: emitters killed, others destroyed) and
        /// DestroySounds. **Not the original (scope, labelled):** only pawns that opt in (<see cref="Ue2SendsDestroyedEvent"/>:
        /// the bundimun) send DestroyedEvent — for every pawn, the Ch1 fire-crab route changes
        /// (Hp3Ch1Tests.Ch1_PlaysFromTheSecondBlockThroughTheFireCrabRooms failed); widening it needs Ch1 re-verified.</summary>
        public virtual bool Ue2SendsDestroyedEvent => false;

        public override void Global_Destroyed()
        {
            if (Ue2SendsDestroyedEvent && Level.TimeSeconds != CreationTime) TriggerEvent(DestroyedEvent, this, this);
            base.Global_Destroyed();
        }
    }
}
