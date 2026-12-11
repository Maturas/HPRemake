using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.3 step 3: companions — kwGame.KWPawn's leader side (AddTrailingChar, DropTrailingChar, SetTargetLocations,
    /// CreateKWAIController) and kwGame.KWAIController's trailing (stateTrailLeadChar: TickTCMovement, SetTCYaw,
    /// GetTargetLoc, SetMovementVars, the char/obstruction dodges) and corrals (WaitInCorralActor, stateWaitInCorral,
    /// stateWaitInCorral2). Work/hp3/src/kwGame/KWPawn.uc, KWAIController.uc.
    /// Not ported (labelled where they would run): navigation back to the leader over the path network
    /// (stateNavBackToLeadChar; UE2 reach specs are not ported — a lost companion is placed behind the leader instead),
    /// idle wandering / random idle animations (IdleWander, stateRandomIdleAnim: the companion stays trailing),
    /// companion jumping/climbing after the leader, goodie pickups, bump lines, corral bump lines/avoidance.
    /// </summary>
    public partial class KWPawn
    {
        /// <summary>KWPawn.StateIsInterruptible: true (states like mounting say no).</summary>
        public virtual bool Global_StateIsInterruptible() => true;

        /// <summary>KWPawn.IsTrailingChar: the controller is a KWAIController with a leader.</summary>
        public virtual bool IsTrailingChar() => Controller is KWAIController k && k.IsTrailingChar();

        /// <summary>KWPawn.CompanionInit: remember the original follow offsets.</summary>
        public virtual void CompanionInit()
        {
            DegreeOffsetFromBehindOriginal = DegreeOffsetFromBehind;
            DistanceOffsetOriginal = DistanceOffset;
        }

        /// <summary>
        /// KWPawn.AddTrailingChar: H starts following this pawn (at most two followers; not the main player; not while a
        /// cut controller holds H): H gets a KWAIController, its leader, a slot, 10 % more speed, stateTrailLeadChar; the
        /// followers' target points are set.
        /// </summary>
        public virtual void AddTrailingChar(KWPawn H)
        {
            if (H == null) return;
            if (H.bIsMainPlayer) return;
            if (TrailingChar[0] != null && TrailingChar[1] != null) return;
            if (H.Controller is KWCutController) return;
            if (H.IsTrailingChar())
            {
                if (H.KWAIController.LeadChar != this) H.KWAIController.LeadChar.DropTrailingChar(H);
                else return;
            }
            if (H.IsLeadChar()) StopLeading();
            for (int i = 0; i < 2; i++)
            {
                if (TrailingChar[i] != null) continue;
                TrailingChar[i] = H;
                H.CreateKWAIController();
                if (H.KWAIController == null) return;
                H.KWAIController.LeadChar = this;
                H.KWAIController.iWhichTrailingChar = i;
                var def = Hp3Game.Defaults<KWPawn>(H.GetType());
                H.GroundRunSpeed = def.GroundRunSpeed * 1.1f;
                H.GroundWalkSpeed = def.GroundWalkSpeed * 1.1f;
                H.GroundSpeed = H.GroundRunSpeed;
                break;
            }
            if (TrailingChar[0]?.KWAIController != null) TrailingChar[0].KWAIController.OtherTrailingChar = TrailingChar[1];
            if (TrailingChar[1]?.KWAIController != null) TrailingChar[1].KWAIController.OtherTrailingChar = TrailingChar[0];
            if (H.KWAIController == null) return;
            H.KWAIController.GotoState("stateTrailLeadChar");
            H.bPhysicsAnimUpdate = true;   // H3.CHK: KWPawn.AddTrailingChar turns the follower's movement animation on (was not ported)
            H.OnStartTrailingLeadChar();
            SetTargetLocations();
        }

        public virtual void OnStartTrailingLeadChar() => KWAIController?.NotifyOnStartTrailingLeadChar();

        /// <summary>KWPawn.DropTrailingChar: H stops following (unless bFinal: it already did).</summary>
        public virtual void DropTrailingChar(KWPawn H, bool bFinal = default)
        {
            int i;
            if (H == TrailingChar[0]) i = 0;
            else if (H == TrailingChar[1]) i = 1;
            else return;
            if (!bFinal) TrailingChar[i].KWAIController?.StopTrailingLeadChar(true);
            TrailingChar[i] = null;
        }

        /// <summary>KWPawn.StopLeading: drop both followers.</summary>
        public virtual void StopLeading()
        {
            for (int i = 0; i < 2; i++) if (TrailingChar[i] != null) DropTrailingChar(TrailingChar[i]);
        }

        /// <summary>KWPawn.CreateKWAIController: make sure a KWAIController possesses this pawn (ControllerClass, else
        /// KWAIController); a non-KW controller is replaced (never a player's).</summary>
        public virtual void CreateKWAIController(Type clsType = null)
        {
            if (Controller != null && Controller is KWAIController && clsType == null) return;
            if (Controller != null)
            {
                if (Controller is PlayerController) return;
                var old = Controller;
                old.UnPossess();
                old.Destroy();
            }
            if (clsType == null)
                clsType = ControllerClass != null && typeof(KWAIController).IsAssignableFrom(ControllerClass) ? ControllerClass : typeof(KWAIController);
            var c = Spawn(clsType) as Controller;
            c?.SetOwner(null);   // no owner (see SpawnDefaultAIController)
            c?.Possess(this);
        }

        /// <summary>
        /// KWPawn.SetTargetLocations: the two follow points behind the leader (DegreeOffsetFromBehind either side,
        /// DistanceOffset back — each follower's own values), each follower assigned the nearer one (both: the pairing
        /// with the smaller sum of squares); vLCLocation = here.
        /// </summary>
        public virtual void SetTargetLocations()
        {
            KWPawn src0 = this, src1 = this;
            if (TrailingChar[0]?.KWAIController != null && TrailingChar[0].KWAIController.iWhichTarget == 0) src0 = TrailingChar[0];
            else if (TrailingChar[1]?.KWAIController != null && TrailingChar[1].KWAIController.iWhichTarget == 0) src0 = TrailingChar[1];
            if (TrailingChar[0]?.KWAIController != null && TrailingChar[0].KWAIController.iWhichTarget == 1) src1 = TrailingChar[0];
            else if (TrailingChar[1]?.KWAIController != null && TrailingChar[1].KWAIController.iWhichTarget == 1) src1 = TrailingChar[1];
            var R = new Rotator(0, Rotation.Yaw + 32767 + (int)(src0.DegreeOffsetFromBehind * 65536f / 360f), 0);
            vTCTarget[0] = Location + R.Vector() * src0.DistanceOffset;
            R = new Rotator(0, Rotation.Yaw + 32767 - (int)(src1.DegreeOffsetFromBehind * 65536f / 360f), 0);
            vTCTarget[1] = Location + R.Vector() * src1.DistanceOffset;
            var t0 = TrailingChar[0]; var t1 = TrailingChar[1];
            if (t0?.KWAIController != null && t1?.KWAIController != null)
            {
                float d1A = VSize2D(t0.Location - vTCTarget[0]), d1B = VSize2D(t0.Location - vTCTarget[1]);
                float d2A = VSize2D(t1.Location - vTCTarget[0]), d2B = VSize2D(t1.Location - vTCTarget[1]);
                if (d1A * d1A + d2B * d2B < d1B * d1B + d2A * d2A) { t0.KWAIController.iWhichTarget = 0; t1.KWAIController.iWhichTarget = 1; }
                else { t0.KWAIController.iWhichTarget = 1; t1.KWAIController.iWhichTarget = 0; }
            }
            else
            {
                var A = t0 ?? t1;
                if (A?.KWAIController != null)
                    A.KWAIController.iWhichTarget = VSize2D(A.Location - vTCTarget[0]) < VSize2D(A.Location - vTCTarget[1]) ? 0 : 1;
            }
            vLCLocation = Location;
            if (t0 != null) t0.vLCLocation = Location;
            if (t1 != null) t1.vLCLocation = Location;
        }
    }

    public partial class KWAIController
    {
        public virtual bool IsTrailingChar() => LeadChar != null;

        /// <summary>KWAIController.CompanionInit: remember tolerances and wait times; a new wait time-out; the pawn's part.</summary>
        public virtual void CompanionInit()
        {
            Target2dToleranceOriginal = Target2dTolerance;
            Target2dToleranceDeltaOriginal = Target2dToleranceDelta;
            TCWaitToMoveTimeOutMinOriginal = TCWaitToMoveTimeOutMin;
            TCWaitToMoveTimeOutMaxOriginal = TCWaitToMoveTimeOutMax;
            SetNewTCWaitToMoveTimeOut();
            KWPawn?.CompanionInit();
        }

        /// <summary>KWAIController.SetNewTCWaitToMoveTimeOut: random in Min..Max, at least 0.4 s apart from the other
        /// follower's.</summary>
        public virtual void SetNewTCWaitToMoveTimeOut()
        {
            TCWaitToMoveTimeOut = RandRange(TCWaitToMoveTimeOutMin, TCWaitToMoveTimeOutMax);
            var o = OtherTrailingChar?.KWAIController;
            if (o != null && Math.Abs(TCWaitToMoveTimeOut - o.TCWaitToMoveTimeOut) < 0.4f) TCWaitToMoveTimeOut = o.TCWaitToMoveTimeOut + 0.4f;
        }

        /// <summary>KWAIController.StopTrailingLeadChar: leave the leader (it drops us unless bFinal), stop, run speed back,
        /// StateIdle.</summary>
        public virtual void StopTrailingLeadChar(bool bFinal = default)
        {
            if (LeadChar == null) return;
            if (!bFinal) LeadChar.DropTrailingChar(KWPawn, true);
            OnStopTrailingLeadChar();
            LeadChar = null;
            OtherTrailingChar = null;
            if (Pawn != null)
            {
                Pawn.Acceleration = Vector.Zero;
                Pawn.Velocity = new Vector(0f, 0f, Pawn.Velocity.Z);
            }
            if (KWPawn != null)
            {
                KWPawn.GroundRunSpeed = Hp3Game.Defaults<KWPawn>(KWPawn.GetType()).GroundRunSpeed;
                KWPawn.GroundSpeed = KWPawn.GroundRunSpeed;
            }
            GotoState("StateIdle");
        }

        public virtual void OnStopTrailingLeadChar() { }

        /// <summary>KWAIController.NotifyOnStartTrailingLeadChar: move to the target point for 0.4–1 s first.</summary>
        public virtual void NotifyOnStartTrailingLeadChar() { TCMoveToTargetLocTimer = RandRange(0.4f, 1f); }

        public virtual bool InsideTCFollowRadius() => (LeadChar.Location - Pawn.Location).Size() < TrailCharFollowRadius - 50f;
        public virtual bool OutsideTCFollowRadius() => (LeadChar.Location - Pawn.Location).Size() > TrailCharFollowRadius;

        /// <summary>KWAIController.CharMovingTowardsMe: Char is near and accelerating at me.</summary>
        public virtual bool CharMovingTowardsMe(Pawn Char) =>
            VSize2D(Char.Location - Pawn.Location) < LeadCharToleranceTowards && Dot(Char.Acceleration.SafeNormal(), (Pawn.Location - Char.Location).SafeNormal()) > 0.4f;

        Actor Trace2(out Vector HitLocation, out Vector HitNormal, Vector TraceEnd, Vector TraceStart, bool bTraceActors, Vector Extent)
            => Trace(out HitLocation, out HitNormal, TraceEnd, TraceStart, bTraceActors, Extent);

        /// <summary>
        /// KWAIController.GetTargetLoc: this follower's target point, pulled in where the leader's position cannot reach
        /// it (extent traces from the leader to the point, and via the midpoints of the two points: the closest
        /// reachable hit).
        /// </summary>
        public virtual Vector Global_GetTargetLoc(int WhichTarget)
        {
            var v1 = LeadChar.vTCTarget[WhichTarget];
            var v2 = LeadChar.vTCTarget[1 - WhichTarget];
            int bPerformTraces = 1;
            v1 = ModifyTCTarget(v1, v2, ref bPerformTraces);
            if (bPerformTraces == 0) return v1;
            var ext = new Vector(Pawn.CollisionRadius, Pawn.CollisionRadius, Pawn.CollisionHeight * 0.5f);
            Vector hit, N, vClosest;
            float fClosest;
            var A = Trace2(out hit, out N, v1, LeadChar.vLCLocation, false, ext);
            if (A == null) return v1;
            fClosest = VSize2D(hit - v1);
            vClosest = hit;
            var V = LeadChar.vLCLocation + (v1 - v2) * 0.5f;
            A = Trace2(out hit, out N, V, LeadChar.vLCLocation, false, ext);
            if (A != null) { if (VSize2D(hit - v1) < fClosest) { fClosest = VSize2D(hit - v1); vClosest = hit; } }
            else
            {
                A = Trace2(out hit, out N, v1, V, false, ext);
                if (A == null) return v1;
                if (VSize2D(hit - v1) < fClosest) { fClosest = VSize2D(hit - v1); vClosest = hit; }
            }
            V = (v1 + v2) * 0.5f;
            A = Trace2(out hit, out N, V, LeadChar.vLCLocation, false, ext);
            if (A != null) { if (VSize2D(hit - v1) < fClosest) { vClosest = hit; } }
            else
            {
                A = Trace2(out hit, out N, v1, V, false, ext);
                if (A == null) return v1;
                if (VSize2D(hit - v1) < fClosest) vClosest = hit;
            }
            return vClosest;
        }

        public virtual Vector Global_ModifyTCTarget(Vector v1, Vector v2, ref int bPerformTraces) => v1;

        /// <summary>KWAIController.WaitInCorralActor: stop trailing and wait in the corral (stateWaitInCorral).</summary>
        public virtual void WaitInCorralActor(CompanionCorral cc)
        {
            if (this is KWCutController) return;
            if (LeadChar != null) StopTrailingLeadChar();
            aCorral = cc;
            GotoState("stateWaitInCorral");
        }

        /// <summary>KWAIController.FindCorralSideLocRot: the side of the corral facing away across the player's line.</summary>
        public virtual Rotator FindCorralSideLocRot(Pawn P)
        {
            var h = Level.PlayerHeroActor.Location - aCorral.Location;
            var a = new Vector(h.X, h.Y, 0f);
            var b = P.Location - aCorral.Location; b.Z = 0f;
            return Vector.Cross(Vector.Cross(a, b), h).Rotation();
        }

        /// <summary>KWAIController.PickNewCorralLoc: a point on the corral's rim (two companions take the two sides).</summary>
        public virtual void PickNewCorralLoc(bool bFirstPick)
        {
            KWPawn A = null;
            foreach (var p in AllActors<KWPawn>())
                if (p != KWPawn && !p.bDeleteMe && p.KWAIController != null && p.KWAIController.IsInState("stateWaitInCorral") && p.KWAIController.aCorral == aCorral) { A = p; break; }
            var R = FindCorralSideLocRot(Pawn);
            float rr = aCorral.CollisionRadius - Pawn.CollisionRadius;
            if (A == null) { vPosInCorral = aCorral.Location + R.Vector() * rr; return; }
            var r2 = FindCorralSideLocRot(A);
            int d = (r2.Yaw - R.Yaw) & 65535; if ((d & 32768) != 0) d |= -32768;
            if (Math.Abs(d) > 32000) { vPosInCorral = aCorral.Location + R.Vector() * rr; return; }
            var v1 = aCorral.Location + new Rotator(R.Pitch, R.Yaw + 10922, R.Roll).Vector() * rr;
            var v2 = aCorral.Location + new Rotator(R.Pitch, R.Yaw - 10922, R.Roll).Vector() * rr;
            float a1 = VSize2D(Pawn.Location - v1), a2 = VSize2D(A.Location - v2), b1 = VSize2D(Pawn.Location - v2), b2 = VSize2D(A.Location - v1);
            vPosInCorral = a1 * a1 + a2 * a2 < b1 * b1 + b2 * b2 ? v1 : v2;
        }

        public partial class stateTrailLeadChar
        {
            public override void BeginState(Actor a)
            {
                var self = (KWAIController)a;
                if (self.KWPawn != null) self.KWPawn.IdleMonitorTimeOut = Hp3Game.Defaults<KWPawn>(self.KWPawn.GetType()).IdleMonitorTimeOut * self.RandRange(0.9f, 2f);
                self.SetNewTCWaitToMoveTimeOut();
            }

            public override void EndState(Actor a)
            {
                var self = (KWAIController)a;
                self.fTimeLeftTrailingState = self.Level.TimeSeconds;
                self.iIdleAnimCounter = 0;
            }

            /// <summary>
            /// stateTrailLeadChar.Tick: falling → limit the air speed and brake; else TickTCMovement; SetTCYaw; a follower
            /// left behind (outside the follow radius for &gt; 0.25 s, following &gt; 2 s) navigates back — **not the
            /// original:** without the path network it is placed behind the leader when the camera cannot see it
            /// (RelocateLostTC's behind-the-player case), else keeps trailing directly; idle animations: not ported.
            /// Then Global.Tick.
            /// </summary>
            public override void Tick(Actor a, float dtime) => ((KWAIController)a).TrailStateTick(dtime);

            /// <summary>stateTrailLeadChar.TickTCMovement: decide whether to move to the target point (outside the
            /// tolerance, the leader walking at me, or the start-up timer) after the wait time-out; accelerate toward it
            /// (SetMovementVars) at a speed growing with the distance (SetGroundSpeed); else stop.</summary>
            public override void TickTCMovement(KWAIController self, float dtime) => self.TrailTickMovement(dtime);

            public override void SetTCYaw(KWAIController self) => self.TrailSetYaw();

            public override void SetGroundSpeed(KWAIController self, float D, float tolerance)
            {
                float run = Hp3Game.Defaults<KWPawn>(self.Pawn.GetType()).GroundRunSpeed;
                float s = run * (1f + (D - tolerance) * 0.7f / tolerance);
                self.Pawn.GroundSpeed = Math.Max(run, Math.Min(run * 1.25f, s));
            }

            public override void SetMovementVars(KWAIController self, float dtime, bool bMoveTowards, float fDistFromLeadChar) => self.TrailSetMovementVars(dtime, bMoveTowards, fDistFromLeadChar);

            public override Vector GetAccelForCharDodge(KWAIController self, Vector vTarget, Vector vAccel, float DistFromChar, float fInner, float fOuter)
            {
                var P = self.Pawn;
                var V = new Vector(self.LeadChar.Location.X - P.Location.X, self.LeadChar.Location.Y - P.Location.Y, 0f).SafeNormal();
                var vn = new Vector(vTarget.X - P.Location.X, vTarget.Y - P.Location.Y, 0f).SafeNormal();
                float f = Dot(vn, V);
                var v2 = Vector.Cross(vn, V).SafeNormal();
                v2 = Vector.Cross(-v2, V);
                v2 *= f;
                v2 *= (DistFromChar - fOuter) * (DistFromChar - fOuter) / (DistFromChar - fInner);
                return v2 * 100f;
            }

            public override Vector GetAccelForObstructionDodge(KWAIController self, float dtime, Vector vAccel) => self.TrailObstructionDodge(dtime);

            /// <summary>HandleNonTrailingIdleAnim: idle animations / wandering beside a standing leader (KWAIControllerIdle.cs, H3.11).</summary>
            public override void HandleNonTrailingIdleAnim(KWAIController self, float dtime) => self.TrailHandleNonTrailingIdleAnim();

            public override void NotifyOnStartedAccelerating(KWAIController self) { self.DontFaceMoveDirTimer = self.RandRange(0.2f, 0.4f); }
        }

        /// <summary>stateTrailLeadChar.Tick's body (shared with statePickupGoodies, which extends the state).</summary>
        internal void TrailStateTick(float dtime)
        {
            var self = this;
            var P = self.Pawn;
            if (self.LeadChar != null && P != null)
            {
                if (P.Physics == EPhysics.PHYS_Falling)
                {
                    var h = new Vector(P.Velocity.X, P.Velocity.Y, 0f);
                    if (h.Size() > P.GroundSpeed) P.Velocity = new Vector(0f, 0f, P.Velocity.Z) + h.SafeNormal() * P.GroundSpeed;
                    P.Velocity -= new Vector(P.Velocity.X, P.Velocity.Y, 0f).SafeNormal() * 500f * dtime;
                }
                else self.TickTCMovement(dtime);
            }
            self.SetTCYaw();
            if (self.IsTrailingChar() && self.OutsideTCFollowRadius() && self.fRelocateTimer > 0.25f && self.fTimeFollowing > 2f
                && self.KWPawn != null && self.KWPawn.StateIsInterruptible() && self.Level.TimeSeconds - self.fBlindRunningTime > 1.5f)
            {
                // FB1126 T14: run back to the leader (NavigateToward -> stateNavBackToLeadChar, NavBack.cs) as the original,
                // instead of the old stand-in that placed the follower behind the leader.
                self.SavedTrailingState = self.GetStateName();
                self.NavigateToward(self.LeadChar, bRun: true, Speed: self.KWPawn.GroundRunSpeed * 1.3f, OptionalState: new Name("stateNavBackToLeadChar"));
                self.fRelocateTimer = 0f;
            }
            else self.fRelocateTimer += dtime;
            if (self.IsInState("stateTrailLeadChar")) self.HandleNonTrailingIdleAnim(dtime);   // H3.11
            self.Global_Tick(dtime);
        }

        void TrailTickMovement(float dtime)
        {
            var P = Pawn;
            vTargetLoc = GetTargetLoc(iWhichTarget);
            float fDistFromLeadChar = VSize2D(LeadChar.Location - P.Location);
            float fDistFromTargetLoc = VSize2D(vTargetLoc - P.Location);
            float D = bUseDistFromLeadCharForMovement ? fDistFromLeadChar : fDistFromTargetLoc;
            float tolerance = Target2dTolerance;
            if (!P.Acceleration.IsZero()) tolerance -= Target2dToleranceDelta;
            bool bMoveTowards = LeadCharToleranceTowards > 0f && CharMovingTowardsMe(LeadChar);
            bOutsideOfTolerance = D > tolerance;
            bool bMove = false;
            if (bOutsideOfTolerance || bMoveTowards || TCMoveToTargetLocTimer > 0f)
            {
                bTCWantsToMove = true;
                TCWaitToMoveTimer -= dtime;
                if (TCWaitToMoveTimer <= 0f) { bMove = true; TCWaitToMoveTimer = 0f; }
                bTCTurningToTarget = false;
                if (TCTurnBeforeMoving != ETurnBeforeMoving.TBM_FALSE)
                {
                    int d = ((vTargetLoc - P.Location).Rotation().Yaw - P.Rotation.Yaw) & 65535; if ((d & 32768) != 0) d |= -32768;
                    if (Math.Abs(d) > 5000) { bTCTurningToTarget = true; bMove = false; }
                }
                if (bMoveTowards) bMove = true;
            }
            else bTCWantsToMove = false;
            if (bMove && fDistFromTargetLoc > 15f)
            {
                SetMovementVars(dtime, bMoveTowards, fDistFromLeadChar);
                SetGroundSpeed(D, tolerance);
                if (TCTurnBeforeMoving == ETurnBeforeMoving.TBM_JUSTONCE) TCTurnBeforeMoving = ETurnBeforeMoving.TBM_FALSE;
            }
            else
            {
                P.Acceleration = Vector.Zero;
                if (fDistFromTargetLoc <= 15f) TCMoveToTargetLocTimer = 0f;
            }
            if (TCWaitToMoveTimer == 0f) TCMoveToTargetLocTimer -= dtime;
            if (TCMoveToTargetLocTimer <= 0f || D <= 15f) TCMoveToTargetLocTimer = 0f;
            DontFaceMoveDirTimer -= dtime;
            if (DontFaceMoveDirTimer <= 0f) DontFaceMoveDirTimer = 0f;
        }

        /// <summary>stateTrailLeadChar.SetTCYaw: turn to the target point while turning first; else face the movement
        /// direction while moving; a non-follower faces the hero.</summary>
        void TrailSetYaw()
        {
            if (Pawn == null) return;
            if (bTCTurningToTarget) { TurnToPoint(vTargetLoc); return; }
            if (VSize2D(Pawn.Velocity) > 1f && !Pawn.Acceleration.IsZero())
            {
                if (DontFaceMoveDirTimer > 0f) return;
                TurnToPoint(Pawn.Location + Pawn.Velocity.SafeNormal() * 10000f);   // TurnToAlign(Velocity)
            }
            if (!IsTrailingChar() && Level.PlayerHeroActor != null) TurnToActor(Level.PlayerHeroActor);
        }

        void TrailSetMovementVars(float dtime, bool bMoveTowards, float fDistFromLeadChar)
        {
            var P = Pawn;
            if (bMoveTowards)
            {
                var n = LeadChar.Acceleration.SafeNormal();
                var side = Vector.Cross(Vector.Cross(n, P.Location - LeadChar.Location).SafeNormal(), n);
                float c = Math.Max(30f, Math.Min(70f, fDistFromLeadChar));
                float D = 3f + (c - 30f) / 40f * (0.25f - 3f);   // FClampScale(d, 30, 70, 3, 0.25)
                P.Acceleration = (n * D + side) * 10000f;
            }
            else
            {
                var n = new Vector(vTargetLoc.X - P.Location.X, vTargetLoc.Y - P.Location.Y, 0f).SafeNormal();
                P.Acceleration = n * 10000f;
                fCharDodgeDistInner = LeadChar.CollisionRadius + P.CollisionRadius - 0.1f;
                fCharDodgeDistOuter = fCharDodgeDistInner + 20f;
                float D = VSize2D(LeadChar.Location - P.Location);
                if (D > fCharDodgeDistInner && D < fCharDodgeDistOuter)
                    P.Acceleration += GetAccelForCharDodge(vTargetLoc, P.Acceleration, D, fCharDodgeDistInner, fCharDodgeDistOuter);
            }
            P.Acceleration += GetAccelForObstructionDodge(dtime, P.Acceleration);
        }

        Vector TrailObstructionDodge(float dtime)
        {
            var P = Pawn;
            var v2 = Vector.Zero;
            var A = Trace2(out var hit, out var hn, vTargetLoc, P.Location, false, new Vector(P.CollisionRadius, P.CollisionRadius, P.CollisionHeight / 2f));
            if (A != null)
            {
                float D = VSize2D(hit - P.Location);
                const float f1 = -0.1f, f2 = -0.1f + 15f;
                fTimeCantSeeTargetLoc += dtime;
                if (D < f2)
                {
                    var hn2 = new Vector(hn.X, hn.Y, 0f);
                    if (fTimeDoingObjDodge == 0f)
                    {
                        bWallFollowDirNormal = true;
                        v2 = Vector.Cross(hn2, new Vector(0f, 0f, 1f)).SafeNormal();
                        if (Dot(v2, vTargetLoc - P.Location) < 0f) { bWallFollowDirNormal = false; v2 = -v2; }
                        fTimeToSpendFollowingWall = 1f;
                    }
                    else
                    {
                        if (fTimeDoingObjDodge >= fTimeToSpendFollowingWall)
                        {
                            bWallFollowDirNormal = !bWallFollowDirNormal;
                            fTimeToSpendFollowingWall += 0.5f;
                            fTimeDoingObjDodge = 0.0001f;
                        }
                        v2 = Vector.Cross(hn2, new Vector(0f, 0f, 1f));
                        if (!bWallFollowDirNormal) v2 = -v2;
                    }
                    v2 *= (D - f2) * (D - f2) / (D - f1);
                    v2 *= 100f;
                    fTimeDoingObjDodge += dtime;
                }
                else fTimeDoingObjDodge = 0f;
            }
            else { fTimeDoingObjDodge = 0f; fTimeCantSeeTargetLoc = 0f; }
            return v2;
        }

        public virtual BaseCam GetBaseCam()
        {
            if (cam == null || cam.bDeleteMe)
                foreach (var a in XLevel.Actors) if (a is BaseCam b && !b.bDeleteMe) { cam = b; break; }
            return cam;
        }

        public partial class StateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>StateIdle code: Sleep(RandRange(0.01, 1)); KWPawn.PlayIdle (animation: a stub).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (KWAIController)a;
                switch (pc)
                {
                    case 0: self.Sleep(self.RandRange(0.01f, 1f)); return 1;
                    case 1: self.KWPawn?.PlayIdle(); return Stop;
                }
                return Stop;
            }
        }

        public partial class stateWaitInCorral
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// stateWaitInCorral code: wait until the pawn's state can be interrupted; pick a place on the corral's rim; turn
            /// to it; go there — **not the original:** NavigateTo (path network) is a direct MoveTo here; a failed move
            /// places the pawn there (stateMovingToCorral.MoveToFailed teleports when the camera cannot see it) —
            /// then stateWaitInCorral2.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (KWAIController)a;
                switch (pc)
                {
                    case 0:
                        if (self.KWPawn != null && !self.KWPawn.StateIsInterruptible()) { self.Sleep(0.1f); return 0; }
                        self.PickNewCorralLoc(true);
                        self.TurnToPoint(self.vPosInCorral);
                        self.FinishRotation();
                        return 1;
                    case 1:
                        self.Pawn?.SetMovementPhysics();
                        self.MoveTo(self.vPosInCorral, null, false);
                        return 2;
                    case 2:
                        if (!self.bMoveToSuccess && self.Pawn != null && VSize2D(self.vPosInCorral - self.Pawn.Location) > 75f)
                            Hp3Game.FancySetLocation(self.Pawn, self.vPosInCorral);
                        if (self.Pawn != null) self.Pawn.Acceleration = Vector.Zero;
                        self.GotoState("stateWaitInCorral2");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// H3.11: KWAIController.TickAvoidLeadChar (KWAIController.uc 1288): a waiting companion steps aside when the lead
        /// char runs at it (CharMovingTowardsMe: away along the lead's acceleration plus sideways, ×10000), held inside the
        /// anchor (the corral) — otherwise it stands (Acceleration 0).
        /// </summary>
        public virtual void TickAvoidLeadChar(float dt, Actor aAnchorActor = null, float RadiusFromAnchor = 0f)
        {
            var P = Pawn;
            if (P == null) return;
            Pawn aLeadChar = LeadChar ?? Level.PlayerHeroActor;
            bool bHeldByAnchor = false;
            if (aAnchorActor != null)
            {
                if (aAnchorActor is CompanionCorral cc && cc.bAllowCompanionCorralBreachIfBigZDiff && Math.Abs(aAnchorActor.Location.Z - P.Location.Z) > 100f)
                    bHeldByAnchor = false;
                else
                    bHeldByAnchor = VSize2D(P.Location - aAnchorActor.Location) > RadiusFromAnchor;
            }
            if (aLeadChar != null && LeadCharToleranceTowards > 0f && CharMovingTowardsMe(aLeadChar))
            {
                var n = new Vector(aLeadChar.Acceleration.X, aLeadChar.Acceleration.Y, 0f).SafeNormal();
                var side = Vector.Cross(Vector.Cross(n, P.Location - aLeadChar.Location).SafeNormal(), n);
                float D = KWPawn.FClampScale(VSize2D(aLeadChar.Location - P.Location), 30f, 70f, 3f, 0.25f);
                P.Acceleration = (n * D + side) * 10000f;
                if (bHeldByAnchor)
                {
                    var acc = new Vector(P.Acceleration.X, P.Acceleration.Y, 0f).SafeNormal();
                    var to = new Vector(aAnchorActor.Location.X - P.Location.X, aAnchorActor.Location.Y - P.Location.Y, 0f);
                    if (Vector.Dot(acc, to) < 0.7f) P.Acceleration = Vector.Zero;
                }
            }
            else P.Acceleration = Vector.Zero;
        }

        public partial class stateWaitInCorral2
        {
            public override bool IsWaitingInCorral(KWAIController self) => true;

            /// <summary>Begin/EndState: the corral's bump-line set while waiting (bump lines: dialogue, not ported).</summary>
            public override void BeginState(Actor self)
            {
                var c = (KWAIController)self;
                if (c.Pawn is KWPawn kp && c.aCorral is CompanionCorral cc)
                {
                    c.CorralSavedBumpLineSet = kp.BumpLineSet;
                    kp.BumpLineSet = cc.BumpLineSet;
                    c.CorralSavedbUseBumpLine = kp.bUseBumpLine;
                    kp.bUseBumpLine = true;
                }
            }

            public override void EndState(Actor self)
            {
                var c = (KWAIController)self;
                if (c.Pawn is KWPawn kp) { kp.BumpLineSet = c.CorralSavedBumpLineSet; kp.bUseBumpLine = c.CorralSavedbUseBumpLine; }
            }

            /// <summary>NotifyBump → WaitInCorralNotifyBump (a bump line, BumpLines.cs); false.</summary>
            public override bool NotifyBump(KWAIController self, Actor Other) => self.WaitInCorralNotifyBump(Other);

            /// <summary>Tick: Global.Tick, step aside from the lead char inside the corral (CheckForDoCorralBumpLine:
            /// dialogue, not ported).</summary>
            public override void Tick(Actor self, float DeltaTime)
            {
                var c = (KWAIController)self;
                c.Global_Tick(DeltaTime);
                if (c.aCorral != null) { c.TickAvoidLeadChar(DeltaTime, c.aCorral, c.aCorral.CollisionRadius); c.CheckForDoCorralBumpLine(c.aCorral as CompanionCorral); }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>stateWaitInCorral2 code: Sleep 0.2–0.4 s, face the hero, Sleep 1.2–2.4 s, then IdleWanderCorral —
            /// not ported: the companion stays here facing the hero (bump lines, avoidance not ported).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (KWAIController)a;
                switch (pc)
                {
                    case 0: self.Sleep(self.RandRange(0.2f, 0.4f)); return 1;
                    case 1:
                        if (self.Level.PlayerHeroActor != null) self.TurnToPoint(self.Level.PlayerHeroActor.Location);
                        self.Sleep(self.RandRange(1.2f, 2.4f));
                        return 2;
                    case 2: self.GotoState("IdleWanderCorral"); return Stop;   // H3.11 (KWAIControllerIdle.cs)
                }
                return Stop;
            }
        }
    }

    public static partial class Hp3Game
    {
        static readonly System.Collections.Generic.Dictionary<Type, Actor> _defaults = new System.Collections.Generic.Dictionary<Type, Actor>();

        /// <summary>Class'X'.default: a cached default instance of an actor class (constructor values).</summary>
        public static T Defaults<T>(Type t) where T : Actor
        {
            lock (_defaults)
            {
                if (!_defaults.TryGetValue(t, out var a)) _defaults[t] = a = (Actor)Activator.CreateInstance(t);
                return (T)a;
            }
        }
    }
}
