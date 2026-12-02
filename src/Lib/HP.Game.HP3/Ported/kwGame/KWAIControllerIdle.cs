using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H3.11: companions waiting in a corral wander and fidget (work/hp3/src/kwGame/KWAIController.uc: state IdleWander 3010,
// IdleWanderCorral 3138, stateRandomIdleAnim 2706, RandomIdleAnimCorral 3174). The cycle: stateWaitInCorral2 (face the
// hero) → IdleWanderCorral (1–2 short walks inside the corral) → RandomIdleAnimCorral (face the hero, a fidget) → back.
// The corral states extend states of the same class (IdleWander / stateRandomIdleAnim); the scaffold does not model that
// inheritance, so the parents' functions and state code are shared helpers here.
// **Not the original (labelled):** pointReachable (native path check) is taken as a clear trace (already required);
// the trailing (non-corral)
// IdleWander / stateRandomIdleAnim are not entered by the port (the companions keep trailing).

namespace HP.Game.HP3.kwGame
{
    public partial class KWAIController
    {
        /// <summary>Core.Object.RotationDir (KW): the signed shortest yaw step from A to B.</summary>
        internal static int RotationDirKw(int A, int B) { int d = (B - A) & 65535; return d > 32767 ? d - 65536 : d; }

        BaseCam IdleGetBaseCam() => cam ??= Hp3Game.GetHeroController(XLevel)?.Camera;

        // ---- IdleWander (parent of IdleWanderCorral)

        static void WanderBegin(KWAIController c)
        {
            var P = c.Pawn; var K = c.KWPawn;
            if (P == null || K == null) return;
            K.SetWalking(true);
            P.bCanJump = false;
            P.RotationRate.Yaw = (int)(Hp3Game.Defaults<Pawn>(P.GetType()).RotationRate.Yaw * K.IdleRotationRateScale);
            K.iNumWanderDestinations = 1 + c.Rand(2);
        }

        static void WanderEnd(KWAIController c)
        {
            var P = c.Pawn;
            if (P == null) return;
            (P as KWPawn)?.SetWalking(false);
            P.bCanJump = true;
            var d = Hp3Game.Defaults<Pawn>(P.GetType());
            P.JumpZ = d.JumpZ;
            P.RotationRate = d.RotationRate;
        }

        /// <summary>IdleWander.Tick: Global.Tick; a lead char that runs off (or at me) ends the wandering (trailing again).</summary>
        static void WanderTick(KWAIController c, float dt)
        {
            c.Global_Tick(dt);
            if (c.LeadChar is not KWPawn lead || c.KWPawn == null) return;
            if (lead.PawnAccelerationTimer > 0.15f &&
                (VSize(lead.Location - c.Pawn.Location) > c.Target2dTolerance + c.KWPawn.fIdleToleranceOffset || c.CharMovingTowardsMe(lead)))
            {
                c.TCMoveToTargetLocTimer = c.RandRange(0.25f, 0.5f);
                c.GotoState("stateTrailLeadChar");
                var d = Hp3Game.Defaults<KWPawn>(c.KWPawn.GetType());
                c.KWPawn.fIdleToleranceOffset = c.RandRange(d.fIdleToleranceOffset * 0.5f, d.fIdleToleranceOffset * 1.5f);
            }
        }

        /// <summary>IdleWander.SetTurn: out of the camera's view → back toward the centre; outside the radius → toward the
        /// centre; else up to 10 random headings away from the centre (clear of geometry, not too close to it).</summary>
        static void WanderSetTurn(KWAIController c, Vector center, float radius)
        {
            var P = c.Pawn; var K = c.KWPawn;
            var cm = c.IdleGetBaseCam();
            if (cm != null && Vector.Dot((P.Location + new Vector(0f, 0f, P.CollisionHeight) - cm.Location).SafeNormal(), cm.Rotation.Vector()) < 0.65f)
            {
                c.Destination = P.Location + (center - P.Location).SafeNormal() * Math.Clamp(VSize(center - P.Location) - c.RandRange(50f, 80f), 0f, 100f);
                return;
            }
            if (VSize(center - c.Destination) > radius)
            {
                c.Destination = P.Location + (center - P.Location).SafeNormal() * K.WanderTowardsLeadCharDistance;
                return;
            }
            for (int i = 0; i < 10; i++)
            {
                var R = new Rotator(0, ((P.Location - center).Rotation().Yaw + (int)c.RandRange(-30000f, 30000f)) & 65535, 0);
                var dir = R.Vector();
                c.Destination = P.Location + dir * K.WanderDistance;
                var ext = new Vector(P.CollisionRadius * 0.8f, P.CollisionRadius * 0.8f, P.CollisionHeight * 0.8f);
                var hit = c.Trace(out _, out _, c.Destination, P.Location, true, ext);
                if (hit != null || VSize(c.Destination - center) < 48f) continue;   // pointReachable: the clear trace
                c.TurnToRot(R);
                return;
            }
            K.StopMovement();
            c.GotoState(c.GetStateName(), "AbortTurn");
        }

        static readonly string[] _wanderLabels = { "AbortTurn", "Begin", "WanderLoop", "Moving", "Turn" };

        /// <summary>IdleWander state code (labels AbortTurn 0, Begin 1, WanderLoop 2, Moving 3, Turn 4).</summary>
        static int WanderCode(KWAIController c, int pc, Vector center, float radius, Action onArrived)
        {
            var P = c.Pawn; var K = c.KWPawn;
            if (P == null || K == null) return ActorState.Stop;
            switch (pc)
            {
                case 0: c.Sleep(0.25f); return 4;
                case 1: P.SetPhysics(EPhysics.PHYS_Walking); return 4;
                case 2: return 4;
                case 3: c.MoveTo(c.Destination); return 30;
                case 30: P.Acceleration = Vector.Zero; c.Sleep(0.7f); return 31;
                case 31: { int fv = c.FrameVersion; onArrived(); return c.FrameVersion == fv ? 2 : ActorState.Stop; }
                case 4:
                    if (c.FRand() < K.WanderPauseOdds)
                    {
                        K.StopMovement();
                        c.Sleep(c.RandRange(K.WanderPauseDurationMin, K.WanderPauseDurationMax));
                        return 40;
                    }
                    return 41;
                case 40: P.Acceleration = Vector.Zero; return 41;
                case 41:
                    int v = c.FrameVersion;
                    WanderSetTurn(c, center, radius);
                    if (c.FrameVersion != v) return ActorState.Stop;   // GotoState(.., 'AbortTurn') jumped
                    c.TurnToPoint(c.Destination);
                    c.Sleep(Math.Abs(RotationDirKw(P.Rotation.Yaw, (c.Destination - P.Location).Rotation().Yaw)) / (float)Math.Max(1, P.RotationRate.Yaw));
                    return 3;
            }
            return ActorState.Stop;
        }

        // ---- stateRandomIdleAnim (parent of RandomIdleAnimCorral)

        static void RiaBegin(KWAIController c)
        {
            var P = c.Pawn; var K = c.KWPawn;
            if (P == null || K == null) return;
            P.Velocity = new Vector(0f, 0f, P.Velocity.Z);
            P.Acceleration = Vector.Zero;
            c.TimeOfLastIdleDialogAnim = c.Level.TimeSeconds + c.RandRange(-0.75f, 1.25f);
            P.RotationRate.Yaw = (int)(Hp3Game.Defaults<Pawn>(P.GetType()).RotationRate.Yaw * K.IdleRotationRateScale);
            c.TurnToRot(P.Rotation);
        }

        static void RiaEnd(KWAIController c) { if (c.Pawn != null) c.Pawn.RotationRate = Hp3Game.Defaults<Pawn>(c.Pawn.GetType()).RotationRate; }

        /// <summary>stateRandomIdleAnim.PlayRandomIdleAnim: a fidget other than the last one (the idle if missing).</summary>
        static void RiaPlayRandomIdleAnim(KWAIController c, Action gotoIdleWander)
        {
            var K = c.KWPawn;
            int NumAnims = 0;
            while (NumAnims < K.IdleAnims.Count && !K.IdleAnims[NumAnims].IsNone) NumAnims++;
            int C = 0, i2;
            do
            {
                i2 = c.Rand(Math.Max(1, NumAnims));
                if (++C > 50) { gotoIdleWander(); return; }
            } while (i2 == c.iLastIdleAnim);
            c.iLastIdleAnim = i2;
            if (NumAnims == 0 || !K.HasAnim(K.IdleAnims[i2]))
            {
                K.LoopAnim(K.IdleAnimName, c.RandRange(0.9f, 1.2f), c.RandRange(0.6f, 1f));
                c.fLastIdleAnimLength = K.GetAnimNumFrames(0);
            }
            else
            {
                K.PlayAnim(K.IdleAnims[i2], c.RandRange(0.9f, 1.2f), c.RandRange(0.6f, 1f));
                c.fLastIdleAnimLength = K.GetAnimNumFrames(0);
            }
            c.iIdleAnimCounter++;
        }

        static readonly string[] _riaLabels = { "Begin" };

        /// <summary>stateRandomIdleAnim state code: face the lead (or the hero), a fidget, the idle, then (if allowed) wander;
        /// else wait 8–11 s and again.</summary>
        static int RiaCode(KWAIController c, int pc, Func<bool> shouldWander, Action gotoIdleWander)
        {
            var P = c.Pawn; var K = c.KWPawn;
            if (P == null || K == null) return ActorState.Stop;
            switch (pc)
            {
                case 0: c.Sleep(0.5f); return 10;
                case 10:
                    c.Target = (Actor)c.LeadChar ?? c.Level.PlayerHeroActor;
                    if (c.Target != null && Math.Abs(RotationDirKw(P.Rotation.Yaw, (c.Target.Location - P.Location).Rotation().Yaw)) > 5000) return 11;
                    return 12;
                case 11:
                    if (c.Target == null) return 12;
                    c.TurnToActor(c.Target);
                    c.Sleep(0.05f);
                    return Math.Abs(RotationDirKw(P.Rotation.Yaw, (c.Target.Location - P.Location).Rotation().Yaw)) < 2000 ? 12 : 11;
                case 12:
                    int v = c.FrameVersion;
                    RiaPlayRandomIdleAnim(c, gotoIdleWander);
                    if (c.FrameVersion != v) return ActorState.Stop;
                    c.Sleep(c.iIdleAnimCounter == 1 ? c.RandRange(0.9f, 1.4f) : c.fLastIdleAnimLength / 30f);
                    return 13;
                case 13:
                    P.LoopAnim(K.IdleAnimName, c.RandRange(0.8f, 1.2f), c.RandRange(0.5f, 0.9f));
                    c.Sleep(c.iWhichTrailingChar == 0 ? c.RandRange(2f, 3f) : c.RandRange(4f, 5f));
                    return 14;
                case 14:
                    if (shouldWander()) { int fv = c.FrameVersion; gotoIdleWander(); if (c.FrameVersion != fv) return ActorState.Stop; }
                    c.Sleep(c.RandRange(8f, 11f));
                    return 0;
            }
            return ActorState.Stop;
        }

        // ---- H3.11 round 3: the trailing companions idle beside a standing leader (stateTrailLeadChar.
        // HandleNonTrailingIdleAnim → stateRandomIdleAnim ⇄ IdleWander) and step out of the camera's line to the player
        // (CheckBlockingPlayer → DoNotBlockCamera).

        public virtual bool Global_CanDoMount() => true;
        public virtual Vector Global_GetIdleWanderCenterLoc() => LeadChar != null ? LeadChar.Location : Pawn.Location;
        public virtual float Global_GetIdleWanderRadius() => KWPawn?.IdleWanderRadius ?? 0f;
        public virtual void Global_GotoStateIdleWander() => GotoState("IdleWander");
        public virtual void Global_GotoStateRandomIdleAnim() => GotoState("stateRandomIdleAnim");
        public virtual void GotoIdleWanderStateFromTrailLeadChar() => GotoState("stateRandomIdleAnim");
        public virtual void Global_HandleNonTrailingIdleAnim(float dtime) { }

        /// <summary>KWAIController.CheckBlockingPlayer: this companion is on the line from the hero's camera to the hero.</summary>
        public virtual bool CheckBlockingPlayer()
        {
            var pl = Level.PlayerHeroActor;
            if (!(pl?.Controller is KWHeroController hc) || hc.Camera == null) return false;
            foreach (var h in TraceActors(pl.Location, hc.Camera.Location, Vector.Zero))
                if (h.Actor == Pawn) return true;
            return false;
        }

        /// <summary>stateTrailLeadChar.HandleNonTrailingIdleAnim (KWAIController.uc 2579): motionless for a random 0.5–2 s
        /// (the second follower 1.25–4 s) and not wanting to move → stateRandomIdleAnim.</summary>
        internal void TrailHandleNonTrailingIdleAnim()
        {
            if (KWPawn == null || KWPawn.IsMounting()) return;
            bool go = iWhichTrailingChar == 0 ? KWPawn.PawnMotionlessTimer > RandRange(0.5f, 2f) : KWPawn.PawnMotionlessTimer > RandRange(1.25f, 4f);
            if (go && !bTCWantsToMove) GotoIdleWanderStateFromTrailLeadChar();
        }

        public partial class stateRandomIdleAnim
        {
            public override void BeginState(Actor self) => RiaBegin((KWAIController)self);
            public override void EndState(Actor self) => RiaEnd((KWAIController)self);
            public override bool CanDoMount(KWAIController self) => false;
            public override bool ShouldGoToIdleWanderState(KWAIController self) => self.LeadChar != null && self.KWPawn != null && self.KWPawn.bCanIdleWander;
            public override void PlayRandomIdleAnim(KWAIController self) => RiaPlayRandomIdleAnim(self, () => self.GotoStateIdleWander());
            /// <summary>Tick: Global.Tick; blocking the camera → DoNotBlockCamera; the lead running off (or at me) →
            /// trailing again; the goodies the leader left (HandlePickupGoodies, PickupGoodies.cs).</summary>
            public override void Tick(Actor self, float DeltaTime)
            {
                var c = (KWAIController)self;
                c.Global_Tick(DeltaTime);
                if (!(c.LeadChar is KWPawn lead) || c.KWPawn == null) return;
                if (c.CheckBlockingPlayer() && !c.IsInState("DoNotBlockCamera")) { c.GotoState("DoNotBlockCamera"); return; }
                if ((lead.PawnAccelerationTimer > 0.15f && VSize(lead.Location - c.Pawn.Location) > c.Target2dTolerance + c.KWPawn.fIdleToleranceOffset) ||
                    (lead.PawnAccelerationTimer > 0.01f && c.CharMovingTowardsMe(lead)))
                {
                    c.TCMoveToTargetLocTimer = c.RandRange(0.25f, 0.5f);
                    c.GotoState("stateTrailLeadChar");
                    var d = Hp3Game.Defaults<KWPawn>(c.KWPawn.GetType());
                    c.KWPawn.fIdleToleranceOffset = c.RandRange(d.fIdleToleranceOffset * 0.7f, d.fIdleToleranceOffset * 1.35f);
                    return;
                }
                if (c.IsInState("stateRandomIdleAnim")) c.HandlePickupGoodies(DeltaTime);
            }
            public override string[] Labels => _riaLabels;
            public override int Code(Actor a, int pc)
            {
                var c = (KWAIController)a;
                return RiaCode(c, pc, () => c.ShouldGoToIdleWanderState(), () => c.GotoStateIdleWander());
            }
        }

        public partial class IdleWander
        {
            public override void BeginState(Actor self) => WanderBegin((KWAIController)self);
            public override void EndState(Actor self) => WanderEnd((KWAIController)self);
            public override bool CanDoMount(KWAIController self) => false;
            public override void Tick(Actor self, float DeltaTime) => WanderTick((KWAIController)self, DeltaTime);
            public override bool NotifyHitWall(Controller self, Vector HitNormal, Actor Wall)
            {
                var c = (KWAIController)self;
                c.KWPawn?.StopMovement();
                c.GotoState(c.GetStateName(), "AbortTurn");
                return true;
            }
            public override bool NotifyBump(KWAIController self, Actor Other)
            {
                self.KWPawn?.StopMovement();
                self.GotoState(self.GetStateName(), "AbortTurn");
                return false;
            }
            public override void SetTurn(KWAIController self) => WanderSetTurn(self, self.GetIdleWanderCenterLoc(), self.GetIdleWanderRadius());
            public override void OnIdleWanderGotToMoveDest(KWAIController self)
            {
                if (--self.KWPawn.iNumWanderDestinations <= 0) self.GotoStateRandomIdleAnim();
            }
            public override string[] Labels => _wanderLabels;
            public override int Code(Actor a, int pc)
            {
                var c = (KWAIController)a;
                return WanderCode(c, pc, c.GetIdleWanderCenterLoc(), c.GetIdleWanderRadius(), () => c.OnIdleWanderGotToMoveDest());
            }
        }

        /// <summary>DoNotBlockCamera (KWAIController.uc): walk a few short random steps (sideways first, never straight
        /// back) until off the camera's line, then stateRandomIdleAnim; the lead leaving ends it (trailing).
        /// **Not the original (labelled):** actorReachable(LeadChar) is taken as true; TweenOutAnimChannels is the
        /// presentation's channel blend.</summary>
        public partial class DoNotBlockCamera
        {
            public override void BeginState(Actor self)
            {
                var c = (KWAIController)self; var P = c.Pawn; var K = c.KWPawn;
                if (P == null || K == null) return;
                P.bPhysicsAnimUpdate = false;
                P.GroundSpeed = K.GroundWalkSpeed;
                P.bCanJump = false;
                P.RotationRate.Yaw = (int)(Hp3Game.Defaults<Pawn>(P.GetType()).RotationRate.Yaw * K.IdleRotationRateScale);
                K.iNumWanderDestinations = 1 + c.Rand(2);
            }
            public override void EndState(Actor self)
            {
                var c = (KWAIController)self; var P = c.Pawn;
                if (P == null) return;
                var d = Hp3Game.Defaults<Pawn>(P.GetType());
                P.bPhysicsAnimUpdate = true;
                P.bCanJump = true;
                P.RotationRate = d.RotationRate;
                P.GroundSpeed = d.GroundSpeed;
            }
            public override void Tick(Actor self, float DeltaTime)
            {
                var c = (KWAIController)self;
                c.Global_Tick(DeltaTime);
                if (!(c.LeadChar is KWPawn lead) || c.KWPawn == null) { c.GotoState("stateTrailLeadChar"); return; }
                if (lead.GetStateName() == "Mounting") { c.GotoState("stateTrailLeadChar"); return; }
                if (lead.PawnAccelerationTimer > 0.15f &&
                    (VSize(lead.Location - c.Pawn.Location) > c.Target2dTolerance + c.KWPawn.fIdleToleranceOffset || c.CharMovingTowardsMe(lead)))
                {
                    c.TCMoveToTargetLocTimer = c.RandRange(0.25f, 0.5f);
                    c.GotoState("stateTrailLeadChar");
                    var d = Hp3Game.Defaults<KWPawn>(c.KWPawn.GetType());
                    c.KWPawn.fIdleToleranceOffset = c.RandRange(d.fIdleToleranceOffset * 0.5f, d.fIdleToleranceOffset * 1.5f);
                }
            }
            public override bool NotifyHitWall(Controller self, Vector HitNormal, Actor Wall)
            {
                var c = (KWAIController)self;
                c.KWPawn?.StopMovement();
                c.GotoState("DoNotBlockCamera", "AbortTurn");
                return true;
            }
            public override bool NotifyBump(KWAIController self, Actor Other)
            {
                self.KWPawn?.StopMovement();
                self.GotoState("DoNotBlockCamera", "AbortTurn");
                return true;
            }
            public override void SetTurn(KWAIController c)
            {
                var P = c.Pawn; var K = c.KWPawn; var lead = c.LeadChar;
                Vector rd; do { rd = new Vector(c.FRand() * 2f - 1f, c.FRand() * 2f - 1f, c.FRand() * 2f - 1f); } while (rd.SizeSquared() > 1f);   // VRand (UnMath rejection sampling, **uncertain** draw order)
                rd = rd.SafeNormal(); rd = new Vector(rd.X, rd.Y, 0f);
                if (VSize(lead.Location - c.Destination) > K.IdleWanderRadius)
                {
                    c.Destination = P.Location + (lead.Location - P.Location).SafeNormal() * K.WanderTowardsLeadCharDistance;
                    return;
                }
                c.Destination = P.Location + rd * K.WanderDistance;
                var R = (c.Destination - P.Location).Rotation();
                R = new Rotator(R.Pitch, R.Yaw & 65535, R.Roll);
                int yawErr = (R.Yaw - (P.Rotation.Yaw & 65535)) & 65535;
                Actor hit;
                if (yawErr > 16384 && yawErr < 49151)
                {
                    R = new Rotator(R.Pitch, yawErr > 32768 ? R.Yaw + 16384 : R.Yaw - 16384, R.Roll);
                    c.Destination = P.Location + R.Vector() * K.WanderDistance;
                    hit = c.Trace(out _, out _, c.Destination, P.Location, false);
                }
                else hit = c.Trace(out _, out _, c.Destination, P.Location, true);
                if (hit != null || VSize(c.Destination - lead.Location) < 48f)
                {
                    K.StopMovement();
                    c.GotoState("DoNotBlockCamera", "AbortTurn");
                }
                c.TurnToRot(R);
            }
            public override void OnIdleWanderGotToMoveDest(KWAIController self)
            {
                if (--self.KWPawn.iNumWanderDestinations <= 0) self.GotoState("stateRandomIdleAnim");
            }
            public override string[] Labels => _wanderLabels;
            /// <summary>Code: AbortTurn (0.1 s) → Turn; Begin → walking; Moving: the walk anim, MoveTo, done → next.</summary>
            public override int Code(Actor a, int pc)
            {
                var c = (KWAIController)a; var P = c.Pawn; var K = c.KWPawn;
                if (P == null || K == null) return Stop;
                switch (pc)
                {
                    case 0: c.Sleep(0.1f); return 4;
                    case 1: P.SetPhysics(EPhysics.PHYS_Walking); return 4;
                    case 2: return 4;
                    case 3: K.LoopAnim(K.CompanionWalkAnim, 1f, 0.3f); c.MoveTo(c.Destination); return 30;
                    case 30: { P.Acceleration = Vector.Zero; int fv = c.FrameVersion; c.OnIdleWanderGotToMoveDest(); return c.FrameVersion == fv ? 2 : Stop; }
                    case 4:
                        if (c.FRand() < K.WanderPauseOdds) { K.StopMovement(); c.Sleep(0.1f); return 40; }
                        return 41;
                    case 40: P.Acceleration = Vector.Zero; return 41;
                    case 41:
                        {
                            int fv = c.FrameVersion;
                            c.SetTurn();
                            if (c.FrameVersion != fv) return Stop;
                            c.TurnToPoint(c.Destination);
                            return 3;
                        }
                }
                return Stop;
            }
        }
        // ---- the corral states

        public partial class IdleWanderCorral
        {
            public override void BeginState(Actor self) => WanderBegin((KWAIController)self);
            public override void EndState(Actor self) => WanderEnd((KWAIController)self);
            public override bool IsWaitingInCorral(KWAIController self) => true;
            public override Vector GetIdleWanderCenterLoc(KWAIController self) => self.aCorral?.Location ?? self.Pawn.Location;
            public override float GetIdleWanderRadius(KWAIController self) => (self.aCorral?.CollisionRadius ?? 0f) - self.Pawn.CollisionRadius;
            public override void GotoStateRandomIdleAnim(KWAIController self) => self.GotoState("RandomIdleAnimCorral");
            public override bool CanDoMount(KWAIController self) => false;
            public override void Tick(Actor self, float DeltaTime)
            {
                var c = (KWAIController)self;
                WanderTick(c, DeltaTime);
                if (c.aCorral != null && c.IsInState("IdleWanderCorral"))
                {
                    c.TickAvoidLeadChar(DeltaTime, c.aCorral, c.aCorral.CollisionRadius);
                    c.CheckForDoCorralBumpLine(c.aCorral as CompanionCorral);
                }
            }
            public override bool NotifyBump(KWAIController self, Actor Other) => self.WaitInCorralNotifyBump(Other);
            public override bool NotifyHitWall(Controller self, Vector HitNormal, Actor Wall)
            {
                var c = (KWAIController)self;
                c.KWPawn?.StopMovement();
                c.GotoState(c.GetStateName(), "AbortTurn");
                return true;
            }
            public override void OnIdleWanderGotToMoveDest(KWAIController self)
            {
                if (--self.KWPawn.iNumWanderDestinations <= 0) self.GotoStateRandomIdleAnim();
            }
            public override string[] Labels => _wanderLabels;
            public override int Code(Actor a, int pc)
            {
                var c = (KWAIController)a;
                return WanderCode(c, pc, c.GetIdleWanderCenterLoc(), c.GetIdleWanderRadius(), () => c.OnIdleWanderGotToMoveDest());
            }
        }

        public partial class RandomIdleAnimCorral
        {
            public override void BeginState(Actor self) => RiaBegin((KWAIController)self);
            public override void EndState(Actor self) => RiaEnd((KWAIController)self);
            public override bool IsWaitingInCorral(KWAIController self) => true;
            public override Vector GetIdleWanderCenterLoc(KWAIController self) => self.aCorral?.Location ?? self.Pawn.Location;
            public override float GetIdleWanderRadius(KWAIController self) => (self.aCorral?.CollisionRadius ?? 0f) - self.Pawn.CollisionRadius;
            public override void GotoStateIdleWander(KWAIController self) => self.GotoState("stateWaitInCorral2");
            public override bool ShouldGoToIdleWanderState(KWAIController self) => true;
            public override bool CanDoMount(KWAIController self) => false;
            /// <summary>Tick: stateRandomIdleAnim's (Global.Tick, the lead running off ends it; CheckBlockingPlayer /
            /// DoNotBlockCamera and goodie pick-up are the trailing state's — no lead char in a corral), then avoid the lead.</summary>
            public override void Tick(Actor self, float DeltaTime)
            {
                var c = (KWAIController)self;
                c.Global_Tick(DeltaTime);
                if (c.LeadChar is KWPawn lead && c.KWPawn != null)
                {
                    if ((lead.PawnAccelerationTimer > 0.15f && VSize(lead.Location - c.Pawn.Location) > c.Target2dTolerance + c.KWPawn.fIdleToleranceOffset) ||
                        (lead.PawnAccelerationTimer > 0.01f && c.CharMovingTowardsMe(lead)))
                    {
                        c.TCMoveToTargetLocTimer = c.RandRange(0.25f, 0.5f);
                        c.GotoState("stateTrailLeadChar");
                        var d = Hp3Game.Defaults<KWPawn>(c.KWPawn.GetType());
                        c.KWPawn.fIdleToleranceOffset = c.RandRange(d.fIdleToleranceOffset * 0.7f, d.fIdleToleranceOffset * 1.35f);
                        return;
                    }
                }
                if (c.aCorral != null)
                {
                    c.TickAvoidLeadChar(DeltaTime, c.aCorral, c.aCorral.CollisionRadius);
                    c.CheckForDoCorralBumpLine(c.aCorral as CompanionCorral);
                }
            }
            public override bool NotifyBump(KWAIController self, Actor Other) => self.WaitInCorralNotifyBump(Other);
            public override string[] Labels => _riaLabels;
            public override int Code(Actor a, int pc)
            {
                var c = (KWAIController)a;
                return RiaCode(c, pc, () => c.ShouldGoToIdleWanderState(), () => c.GotoStateIdleWander());
            }
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPAIController
    {
        /// <summary>HGame.HPAIController.GotoIdleWanderStateFromTrailLeadChar (H3.11): in fight stance straight to IdleWander.</summary>
        public override void GotoIdleWanderStateFromTrailLeadChar()
        {
            if (Pawn is HPCharacter hc && hc.bUsingFightStanceAnims) GotoStateIdleWander();
            else base.GotoIdleWanderStateFromTrailLeadChar();
        }

        /// <summary>HGame.HPAIController.GotoStateRandomIdleAnim: in fight stance back to trailing.</summary>
        public override void Global_GotoStateRandomIdleAnim()
        {
            if (Pawn is HPCharacter hc && hc.bUsingFightStanceAnims) GotoState("stateTrailLeadChar");
            else base.Global_GotoStateRandomIdleAnim();
        }
    }
}