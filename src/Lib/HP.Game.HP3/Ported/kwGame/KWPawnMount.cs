using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.3 part 5: hand port of kwGame.KWPawn ledge mounting (work/hp3/src/kwGame/KWPawn.uc: CanDoMount, IsMounting,
    /// Mount, InAnAir, states Mounting / MountHanging / MountFinish). The engine side is HP.Sim Pawn.Ue2Mount (HP3
    /// APawn::Mount !0x10481090), which sends <see cref="Pawn.Ue2MountEvent"/>; the script decides (CanDoMount,
    /// ShimmyNode bFallDown, the level needs a touching MountVolume, other actors bIsMountable).
    /// The heroes use the new mount code (HPHeroPawn.default.bUseNewMountCode): a hidden InfoAnimHelper plays the
    /// animation with root motion (climb32/climb64/climb96start/climb96end) while the pawn plays the NoTrans variant;
    /// MountFinish moves the pawn by the helper's root-bone motion plus MountDelta over the first 20 % of the clip and
    /// lerps onto the ledge (MountSetLocation) from 85 % to 95 %.
    /// Not the original (labelled): GetBoneCoords is the root bone only (HP.Sim Actor.GetRootBoneOrigin, no tween
    /// blending); animation channels are HP.Sim's kept channels (TweenOutAnimChannels blends those out, H3.10);
    /// MountVolume touching tests the pawn's collision extent against the volume brush. The helper is hidden (bSpecialHidden);
    /// ShimmyNodes (CheckForTouchingShimmyNodes), StaticMeshActor shimmy bounces, climbing sounds and debug logs are not
    /// ported (no ShimmyNode and no hanging mount in HP3_Adv1Express).
    /// </summary>
    public partial class KWPawn
    {
        Actor _mountArg;
        bool _mountResult;

        /// <summary>UE2 event Mount(Delta, A) from APawn::Mount: delivered through the state-dispatched Mount (states that
        /// ignore Mount answer false, as an ignored event returns 0).</summary>
        public override bool Ue2MountEvent(Vector Delta, Actor A)
        {
            _mountArg = A;
            _mountResult = false;
            Mount(Delta);
            _mountArg = null;
            return _mountResult;
        }

        /// <summary>kwGame.KWPawn.CanDoMount: an AI controller may refuse (KWAIController.CanDoMount).</summary>
        public virtual bool Global_CanDoMount()
        {
            if (KWAIController != null && !KWAIController.CanDoMount()) return false;
            return true;
        }

        /// <summary>kwGame.KWPawn.IsMounting: false outside the mount states.</summary>
        public virtual bool Global_IsMounting() => false;

        /// <summary>
        /// kwGame.KWPawn.Mount (event): CanDoMount; a touched ShimmyNode with bFallDown refuses; A None → the level; the
        /// level needs a touching MountVolume, other actors bIsMountable. Trailing companions are told to jump after a
        /// falling lead char (JumpToLeadCharLoc returns at once in HP3). New mount code: the destination drops onto the
        /// floor below it (cylinder trace 100 down, +0.8). SetBase(A), stop, Mounting.
        /// </summary>
        public override void Global_Mount(Vector Delta)
        {
            var A = _mountArg;
            if (!CanDoMount()) return;
            if (A == null) A = Level;
            else if (A is LevelInfo)
            {
                bool inVolume = false;
                var extent = GetCylinderExtent();
                foreach (var v in AllActors<Volume>())
                    if (v.bCollideActors && v.IsA("MountVolume") && v.Overlaps(Location, extent)) { inVolume = true; break; }
                if (!inVolume) return;
            }
            else if (!A.bIsMountable) return;
            bDoingMountThatTCsShouldFollow = false;
            if (IsLeadChar() && Physics == EPhysics.PHYS_Falling)
                for (int i = 0; i < 2; i++)
                {
                    var tc = TrailingChar[i];
                    if (tc != null && Dot((Location + Delta - tc.Location) * new Vector(1f, 1f, 0f), Delta * new Vector(1f, 1f, 0f)) > 0f)
                    {
                        tc.KWAIController?.JumpToLeadCharLoc(true, Delta);
                        bDoingMountThatTCsShouldFollow = true;
                    }
                }
            MountDestination = Location + Delta;
            if (bUseNewMountCode)
            {
                if (Trace(out var HitLocation, out _, MountDestination - new Vector(0f, 0f, 100f), MountDestination, true, new Vector(CollisionRadius, CollisionRadius, CollisionHeight)) != null)
                    MountDestination.Z = HitLocation.Z + 0.8f;
            }
            MountBase = A;
            SetBase(A);
            Velocity = Vector.Zero;
            Acceleration = Vector.Zero;
            bMountFinished = false;
            GotoState("Mounting");
            _mountResult = true;
        }

        /// <summary>kwGame.KWPawn.InAnAir: no actor below the centre (1.1 × CollisionHeight down) nor below any of 16
        /// points around the cylinder edge.</summary>
        public virtual bool InAnAir()
        {
            var down = new Vector(0f, 0f, -1f) * 1.1f * CollisionHeight;
            if (TraceAny(Location, Location + down)) return false;
            var Rot = Rotation;
            for (int i = 0; i < 16; i++)
            {
                var start = Location + Rot.Vector() * CollisionRadius;
                if (TraceAny(start, start + down)) return false;
                Rot.Yaw += 4096;
            }
            return true;
        }

        bool TraceAny(Vector start, Vector end) => Trace(out _, out _, end, start, true, Vector.Zero) != null;

        /// <summary>
        /// kwGame.KWPawn.TweenOutAnimChannels: AnimBlendParams(i, 0) (bZeroOutNow) or AnimBlendToAlpha(i, 0, tweenTime) for
        /// channels 1..19. H3.10 (owner feedback T13, the climb drawn under the run cycle): the channels the simulation
        /// keeps are blended out — channel 1 (the KW jump), the movement channels 4..7 (HP.Sim's one dominant movement
        /// channel; the native update is off while mounting, so the script blend moves it) and HPCharacter's cast channels
        /// 12/14. The others (2/3 turn-in-place, 13 upper body) are not kept by the simulation.
        /// </summary>
        public virtual void TweenOutAnimChannels(float tweenTime, bool bZeroOutNow = default)
        {
            float t = bZeroOutNow ? 0f : tweenTime;
            if (bZeroOutNow) Ue2SetBlendAlphaChannel1(0f); else Ue2BlendToAlphaChannel1(0f, t);
            Ue2BlendMovementTo(0f, t);
            if (this is HP.Game.HP3.HGame.HPCharacter hc)
                foreach (int ch in new[] { hc.castChannel, hc.castChannel2 })
                    if (ch >= 1 && ch < 20) { if (bZeroOutNow) hc.CastAnimBlendParams(ch, 0f); else hc.CastAnimBlendToAlpha(ch, 0f, t); }
        }

        /// <summary>kwGame.KWPawn.isAJumpAnimation: a takeoff or double-jump sequence.</summary>
        public virtual bool isAJumpAnimation(Name animseq)
        {
            if (animseq == TakeoffStillAnim) return true;
            for (int i = 0; i < 4; i++) if (animseq == TakeoffAnims[i] || animseq == DoubleJumpAnims[i]) return true;
            return false;
        }

        /// <summary>Core.Object.FClampScale (KW): v mapped from [a, b] onto [c, d], clamped.</summary>
        internal static float FClampScale(float v, float a, float b, float c, float d)
        {
            float t = b != a ? (v - a) / (b - a) : 0f;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            return c + (d - c) * t;
        }

        static Vector Normal2dM(Vector v) { v.Z = 0f; return Normal(v); }

        /// <summary>The hidden helper's root bone (GetBoneCoords(RootBone).Origin, root bone only — labelled above).</summary>
        Vector HelperRootBone() => aHiddenMountActor != null ? aHiddenMountActor.GetRootBoneOrigin() : Location;

        /// <summary>The mount states' CancelMount: helper back to 'run', finished, walking, StateIdle.</summary>
        /// <summary>kwGame.KWPawn.Mounting.BeginState: no double jump, stop, PHYS_Projectile on MountBase, no movement anims, OnEvent ClimbStart.</summary>
        internal void MountingBeginState()
        {
            var self = this;
            self.bDoingDoubleJump = false;
            // H3.10: a jump on channel 1 becomes the air-still loop there (AnimBlendParams(1, 1.0, …, RootBone);
            // LoopAnim(AirStillAnim, 1.0, 0.3, 1)); the tween time is not modelled.
            if (self.isAJumpAnimation(self.Chan1Sequence))
            {
                self.Ue2SetBlendAlphaChannel1(1f);
                self.Ue2PlayAnimChannel1(self.AirStillAnim, 1f, true);
            }
            self.bFallingMount = self.Physics == EPhysics.PHYS_Falling || (int)self.Physics == 11;
            self.Velocity = Vector.Zero;
            self.Acceleration = Vector.Zero;
            self.SetPhysics(EPhysics.PHYS_Projectile);
            self.SetBase(self.MountBase);
            self.bPhysicsAnimUpdate = false;
            self.OnEvent("ClimbStart");
        }

        void MountCancel()
        {
            if (bUseNewMountCode) aHiddenMountActor?.LoopAnim("run");
            bMountFinished = true;
            SetPhysics(EPhysics.PHYS_Walking);
            bPhysicsAnimUpdate = true;
            GotoState("StateIdle");
        }

        // ------------------------------------------------------------------------------------------------
        // state Mounting

        public partial class Mounting
        {
            public override void BeginState(Actor a) => ((KWPawn)a).MountingBeginState();
            public override bool CanDoMount(KWPawn self) => false;
            public override bool IsMounting(KWPawn self) => true;
            public override bool CanGrabLadder(KWPawn self) => false;
            public override void Falling(Actor a) { var self = (KWPawn)a; if (self.bUseNewMountCode) self.CancelMount(); else self.Global_Falling(); }
            public override void PlayFalling(KWPawn self) { if (self.bUseNewMountCode) self.CancelMount(); else self.Global_PlayFalling(); }
            public override void CancelMount(KWPawn self) => self.MountCancel();
            public override void FaceRotation(KWPawn self, Rotator NewRotation, float DeltaTime) { }
            public override void PlayWaiting(Pawn self) { }
            public override bool DoJump(KWPawn self, bool bUpdating) => false;
            public override void DoDoubleJump(KWPawn self, bool bUpdating) { }
            public override bool StateIsInterruptible(KWPawn self) => false;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (KWPawn)a;
                float ds = self.DrawScale;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.DesiredRotation.Yaw = (new Vector(self.MountDestination.X, self.MountDestination.Y, self.Location.Z) - self.Location).Rotation().Yaw;
                        self.DesiredRotation.Pitch = 0;
                        self.MountDelta = self.MountDestination - self.Location;
                        self.MountStartLocation = self.Location;
                        self.MountDeltaAccum = Vector.Zero;
                        self.MountDelta = self.MountDelta * new Vector(0f, 0f, 1f) + Normal2dM(self.MountDelta) * 0.01f;
                        self.vPullAwayFromWallDelta = Normal2dM(self.MountDelta) * -self.PullAwayFromWallDelta2d;
                        self.TweenOutAnimChannels(0.1f);
                        if (self.bUseNewMountCode)
                        {
                            if (self.aHiddenMountActor == null)
                            {
                                self.aHiddenMountActor = self.Spawn(typeof(InfoAnimHelper), self);
                                if (self.aHiddenMountActor != null)
                                {
                                    self.aHiddenMountActor.bHidden = true;   // Not the original: InfoAnimHelper.bSpecialHidden (not drawn)
                                    self.aHiddenMountActor.Mesh = self.Mesh;   // LinkMesh(Mesh)
                                    self.aHiddenMountActor.LoopAnim("run", self.BigClimbAnimRate_Temp, 0f);
                                }
                                self.Sleep(0.0001f);
                                return 1;
                            }
                        }
                        goto case 1;
                    case 1:
                        if (self.bUseNewMountCode && self.aHiddenMountActor != null)
                        {
                            self.aHiddenMountActor.SetLocation(self.Location + (self.Rotation + new Rotator(0, 16000, 0)).Vector() * 40f);
                            self.aHiddenMountActor.SetRotation((self.MountDelta * new Vector(1f, 1f, 0f)).Rotation());
                            self.vLastMountBonePos = Vector.Zero;
                        }
                        if (!self.bFallingMount) self.bFallingMount = self.InAnAir();
                        self.TempFloat1 = 0f;
                        var mb = self.MountBase;
                        var helper = self.aHiddenMountActor;
                        if (self.bFallingMount && (self.bAllFallingMountsUseBigClimb || self.MountDelta.Z >= 80f * ds && !self.bAllFallingMountsUseBigClimb) && mb.MountAction != 3)
                        {
                            self.MountDelta.Z -= self.BigClimbOffset * ds;
                            if (!self.bAbleToDoShimmy || mb.MountAction == 0)
                            {
                                if (self.bUseNewMountCode)
                                {
                                    helper?.PlayAnim(self.BigClimbEnd, self.BigClimbAnimRate_Temp, 0.2f);
                                    self.PlayAnim(self.BigClimbEndNoTrans, self.BigClimbAnimRate_Temp, 0.2f);
                                }
                                else self.PlayAnim(self.BigClimbEnd, self.BigClimbAnimRate_Temp, 0.2f);
                                self.TempFloat1 = 16.5f;
                            }
                            else if (self.bUseNewMountCode)
                            {
                                helper?.PlayAnim(self.JumpToHangAnim, 1f, 0.2f);
                                self.PlayAnim(self.JumpToHangNoTransAnim, 1f, 0.2f);
                                if (mb is LevelInfo || mb.MountAction == 0) self.GotoState("MountFinish");
                                else self.GotoState("MountHanging");
                                return Stop;
                            }
                            else
                            {
                                self.PlayAnim(self.JumpToHangAnim, 1f);
                                self.GotoState("MountHanging");
                                return Stop;
                            }
                        }
                        else if (!self.bAbleToDoShimmy && self.MountDelta.Z < 48f * ds)
                        {
                            self.MountDelta.Z -= self.Climb32Offset * ds;
                            if (self.bUseNewMountCode)
                            {
                                helper?.PlayAnim("climb32", 1f, 0.2f);
                                self.PlayAnim(self.Climb32NoTransAnimName, 1f, 0.2f);
                            }
                            else self.PlayAnim(self.BigClimbStart, self.BigClimbAnimRate_Temp, 0.2f);
                        }
                        else if (!self.bAbleToDoShimmy && self.MountDelta.Z < 80f * ds)
                        {
                            self.MountDelta.Z -= self.Climb64Offset * ds;
                            if (self.bUseNewMountCode)
                            {
                                helper?.PlayAnim("climb64", 1f, 0.2f);
                                self.PlayAnim(self.Climb64NoTransAnimName, 1f, 0.2f);
                            }
                            else self.PlayAnim(self.BigClimbStart, self.BigClimbAnimRate_Temp, 0.2f);
                            self.TempFloat1 = 2.5f;
                        }
                        else if (self.bAbleToDoShimmy && mb.MountAction == 3)
                        {
                            if (self.MountDelta.Z < self.StepUpOffset * ds)
                            {
                                self.MountDelta.Z -= self.StepUpOffset * ds;
                                if (self.bUseNewMountCode)
                                {
                                    helper?.PlayAnim(self.StepUpAnim, 1f, 0.2f);
                                    self.PlayAnim(self.StepUpNoTransAnim, 1f, 0.2f);
                                }
                                else self.PlayAnim(self.StepUpAnim, self.BigClimbAnimRate_Temp, 0.2f);
                            }
                            else { self.CancelMount(); return Stop; }
                        }
                        else
                        {
                            if (self.HasAnim(self.BigClimbStart) && self.BigClimbStartOffset != 0f) self.MountDelta.Z -= self.BigClimbStartOffset * ds;
                            else self.MountDelta.Z -= self.BigClimbOffset * ds;
                            if (self.bUseNewMountCode)
                            {
                                if (self.HasAnim(self.BigClimbStart))
                                {
                                    helper?.PlayAnim(self.BigClimbStart, self.BigClimbAnimRate_Temp, 0.2f);
                                    self.PlayAnim(self.BigClimbStartNoTrans, self.BigClimbAnimRate_Temp, 0.2f);
                                }
                                else
                                {
                                    helper?.PlayAnim(self.BigClimbEnd, self.BigClimbAnimRate_Temp, 0.2f);
                                    self.PlayAnim(self.BigClimbEndNoTrans, self.BigClimbAnimRate_Temp, 0.2f);
                                }
                            }
                            else self.PlayAnim(self.BigClimbStart, self.BigClimbAnimRate_Temp, 0.2f);
                            if (self.bAbleToDoShimmy)
                            {
                                if (mb is LevelInfo || mb.MountAction == 0) self.GotoState("MountFinish");
                                else self.GotoState("MountHanging");
                                return Stop;
                            }
                        }
                        self.GotoState("MountFinish");
                        return Stop;
                }
                return Stop;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // state MountHanging (shimmying along a ledge: MountAction 1/2 with bAbleToDoShimmy)

        public partial class MountHanging
        {
            public override bool CanDoMount(KWPawn self) => false;
            public override bool IsMounting(KWPawn self) => true;
            public override void SetWalking(KWPawn self, bool bNewIsWalking) { }
            public override void PlayFootStepsSound(KWPawn self) { }
            public override void Touch(Actor a, Actor Other) { ((KWPawn)a).Global_Touch(Other); }   // ShimmyNode bFallDown: no ShimmyNode ported
            public override void FaceRotation(KWPawn self, Rotator NewRotation, float DeltaTime) { }
            public override bool AbleToDoShimmy(KWPawn self, Name SeqName)
            {
                if (SeqName == self.ShimmyRightAnim || SeqName == self.ShimmyRightNoTransAnim || SeqName == self.ShimmyLeftAnim
                    || SeqName == self.ShimmyLeftNoTransAnim || SeqName == self.HangToLandAnim || SeqName == self.AirStillAnim
                    || SeqName == self.LandAnims[0]) return false;
                if (self.MountBase.MountAction == 0) return false;
                return true;
            }
            public override void MoveShimmy(KWPawn self, Name SeqName, float AnimFrame, float AnimRate, float DeltaTime)
            {
                if (self.AbleToDoShimmy(SeqName)) return;
                var Loc = self.Location;
                GetAxes(self.ShimmyDir, out _, out var Y, out _);
                if (SeqName == self.ShimmyRightAnim || SeqName == self.ShimmyRightNoTransAnim)
                    Loc = Loc + Y * (self.ShimmySpeed * DeltaTime * AnimRate);
                else if (SeqName == self.ShimmyLeftAnim || SeqName == self.ShimmyLeftNoTransAnim)
                    Loc = Loc - Y * (self.ShimmySpeed * DeltaTime * AnimRate);
                self.SetLocation(Loc);
            }
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (KWPawn)a;
                self.Global_Tick(DeltaTime);
                self.GetAnimParams(0, out var SeqName, out var AnimFrame, out var AnimRate);
                float AnimFrames = self.GetAnimNumFrames();
                if ((SeqName == self.JumpToHangAnim || SeqName == self.BigClimbStart || SeqName == self.JumpToHangNoTransAnim || SeqName == self.BigClimbStartNoTrans)
                    && AnimFrame > 0f && AnimFrame < AnimFrames / 8f)
                {
                    var V = self.MountDelta * DeltaTime * AnimRate * new Vector(0f, 0f, 8f);
                    self.Move(V);
                }
                if (self.Controller != null) self.Controller.DesiredRotation = self.ShimmyDir;
                self.DesiredRotation = self.ShimmyDir;
                self.fShimmyDelay -= DeltaTime;
                self.fTimeDoingShimmy -= DeltaTime;
                if (self.fShimmyDelay > 0f) return;
                if (SeqName == self.LandAnims[0] && AnimFrame > 13f)
                {
                    self.PlayAnim(self.GetIdleAnimName(), 1f);
                    self.GotoState("StateIdle");
                    return;
                }
                if (self.ShimmyControlUp > 0f && self.MountBase.MountAction == 1) self.GotoState("MountFinish");
                else if (self.ShimmyControlUp < 0f && (int)self.Physics == 6)
                {
                    if (self.bUseNewMountCode)
                    {
                        self.SetPhysics(EPhysics.PHYS_Falling);
                        self.bPhysicsAnimUpdate = true;
                        self.JumpFromShimmy();
                        self.GotoState("StateIdle");
                    }
                    else if (SeqName != self.HangToLandAnim && SeqName != self.AirStillAnim && SeqName != self.LandAnims[0])
                        self.PlayAnim(self.HangToLandAnim);
                }
                else if (self.AbleToDoShimmy(SeqName))
                {
                    if (self.ShimmyControlRight > 0f) self.PlayAnim(self.bUseNewMountCode ? self.ShimmyRightNoTransAnim : self.ShimmyRightAnim);
                    else if (self.ShimmyControlRight < 0f) self.PlayAnim(self.bUseNewMountCode ? self.ShimmyLeftNoTransAnim : self.ShimmyLeftAnim);
                }
                self.MoveShimmy(SeqName, AnimFrame, AnimRate, DeltaTime);
                if (self.fTimeDoingShimmy < 0f && !self.bSaidShimmyBumpLine) self.bSaidShimmyBumpLine = true;   // SayShimmyBumpLine: dialogue not ported
            }
            public override void BeginState(Actor a)
            {
                var self = (KWPawn)a;
                self.fShimmyDelay = 1f;
                self.fTimeDoingShimmy = 10f;
                self.bSaidShimmyBumpLine = false;
                self.ShimmyNodeNext = null;
                self.ShimmyNodePrev = null;
                self.ShimmyNodeCurr = null;
                self.ShimmyDir = (self.MountDelta * new Vector(1f, 1f, 0f)).Rotation();
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                if (self.bUseNewMountCode)
                {
                    self.MountDelta.Z += self.BigClimbOffset * self.DrawScale;
                    self.MountDelta.Z -= self.BigShimmyOffset * self.DrawScale;
                    self.SetCollisionSize(self.CollisionRadius * 0.5f, self.CollisionHeight * 0.5f);
                }
            }
            public override void EndState(Actor a)
            {
                var self = (KWPawn)a;
                self.MountDelta.Z = 0f;
                if (self.bUseNewMountCode) self.SetCollisionSize(self.CollisionRadius * 2f, self.CollisionHeight * 2f);
            }
            public override void PlayWaiting(Pawn self) { }
            public override bool StateIsInterruptible(KWPawn self) => false;
            public override bool DoJump(KWPawn self, bool bUpdating) => false;
            public override void DoDoubleJump(KWPawn self, bool bUpdating) { }
            public override void AnimEnd(Actor a)
            {
                var self = (KWPawn)a;
                var s = self.GetAnimSequence(0);
                if (s == self.ShimmyRightAnim) self.PlayAnim(self.ShimmyRightEndAnim, 1f);
                else if (s == self.ShimmyRightNoTransAnim) self.PlayAnim(self.ShimmyRightEndNoTransAnim, 1f);
                else if (s == self.ShimmyLeftAnim) self.PlayAnim(self.ShimmyLeftEndAnim, 1f);
                else if (s == self.ShimmyLeftNoTransAnim) self.PlayAnim(self.ShimmyLeftEndNoTransAnim, 1f);
                else if (s == self.ShimmyRightEndAnim || s == self.ShimmyLeftEndAnim) self.LoopAnim(self.HangIdleAnim, 1f);
                else if (s == self.ShimmyRightEndNoTransAnim || s == self.ShimmyLeftEndNoTransAnim) self.LoopAnim(self.HangIdleNoTransAnim, 1f);
                else if (s == self.LandAnims[0]) { self.PlayAnim(self.GetIdleAnimName(), 1f); self.GotoState("StateIdle"); }
                else if (s == self.HangToLandAnim)
                {
                    self.SetPhysics(EPhysics.PHYS_Falling);
                    self.LoopAnim(self.AirStillAnim, 1f);
                    self.bPhysicsAnimUpdate = true;
                    self.GotoState("StateIdle");
                }
                else if (s == self.JumpToHangAnim || s == self.BigClimbStart)
                {
                    if (self.MountBase.MountAction == 0) self.GotoState("MountFinish");
                }
            }
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (KWPawn)a;
                self.Global_Landed(HitNormal);
                self.PlayAnim(self.LandAnims[0], 1f);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (KWPawn)a;
                switch (pc)
                {
                    case 0: self.FinishAnim(); return 1;
                    case 1:
                        if (self.bUseNewMountCode) self.LoopAnim(self.HangIdleNoTransAnim);
                        else self.LoopAnim(self.HangIdleAnim, 1f, 0.5f);
                        return Stop;
                }
                return Stop;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // state MountFinish

        public partial class MountFinish
        {
            public override bool CanDoMount(KWPawn self) => false;
            public override bool IsMounting(KWPawn self) => true;
            public override void PlayFootStepsSound(KWPawn self) { }
            public override bool CanGrabLadder(KWPawn self) => false;
            public override void FaceRotation(KWPawn self, Rotator NewRotation, float DeltaTime) { }
            public override void Falling(Actor a) { var self = (KWPawn)a; if (self.bUseNewMountCode) self.CancelMount(); else self.Global_Falling(); }
            public override void PlayFalling(KWPawn self) { if (self.bUseNewMountCode) self.CancelMount(); else self.Global_PlayFalling(); }

            /// <summary>MountFinish.MountSetLocation: there, else 2/4/6 units to either side.</summary>
            public override bool MountSetLocation(KWPawn self, Vector NewLocation, int ForwardYaw)
            {
                var vSide = new Rotator(0, ForwardYaw + 16384, 0).Vector();
                if (self.SetLocation(NewLocation)) return true;
                for (float R = 2f; R < 8f; R += 2f)
                {
                    if (self.SetLocation(NewLocation + vSide * R)) return true;
                    if (self.SetLocation(NewLocation - vSide * R)) return true;
                }
                return false;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (KWPawn)a;
                self.Global_Tick(DeltaTime);
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                if (self.bUseNewMountCode)
                {
                    if (!self.bMountFinished)
                    {
                        if (self.vLastMountBonePos == Vector.Zero)
                        {
                            self.vLastMountBonePos = self.HelperRootBone();
                            self.vTotalBoneMovement = Vector.Zero;
                        }
                        var v2 = self.HelperRootBone();
                        var V = v2 - self.vLastMountBonePos;
                        self.vLastMountBonePos = v2;
                        if (self.bClimbEndAnimStarted)
                        {
                            self.bClimbEndAnimStarted = false;
                            V = Vector.Zero;
                        }
                        self.vTotalBoneMovement += V;
                        var seq = self.GetAnimSequence();
                        if (seq != self.BigClimbStart && seq != self.BigClimbStartNoTrans && seq != self.JumpToHangAnim && seq != self.JumpToHangNoTransAnim
                            && seq != self.HangIdleAnim && seq != self.HangIdleNoTransAnim && self.GetAnimTime() > 0.85f)
                        {
                            if (self.fLastAnimTime <= 0.85f)
                            {
                                self.fMountSave = self.Location;
                                self.MountDeltaAccum = self.fMountSave;
                                v2 = self.Location;
                                self.SetCollisionSize(self.CollisionRadius * self.MountCylScaleMag, self.CollisionHeight * self.MountCylScaleMag);
                                if (!self.bUseCollisionDuringMount) { self.SetCollision(true, true, true); self.bCollideWorld = true; }
                                self.TempVector = v2 * new Vector(1f, 1f, 0f) + self.MountDestination * new Vector(0f, 0f, 1f) + self.Rotation.Vector() * self.TempFloat1;
                                if (self.MountSetLocation(self.TempVector, self.Rotation.Yaw)) self.MountDestination = self.Location;
                                self.SetCollisionSize(self.CollisionRadius / self.MountCylScaleMag, self.CollisionHeight / self.MountCylScaleMag);
                                if (!self.bUseCollisionDuringMount) { self.SetCollision(false, false, false); self.bCollideWorld = false; }
                                self.SetLocation(v2);
                            }
                            var f = self.fMountSave + (self.MountDestination - self.fMountSave) * FClampScale(self.GetAnimTime(), 0.85f, 0.95f, 0f, 1f);
                            V = f - self.MountDeltaAccum;
                            self.MountDeltaAccum = f;
                        }
                        else
                        {
                            float t = self.GetAnimTime();
                            if (t < 0f) t = 0f; else if (t > 0.2f) t = 0.2f;
                            var f = (self.MountDelta + self.vPullAwayFromWallDelta) * t / 0.2f;
                            V += f - self.MountDeltaAccum;
                            self.MountDeltaAccum = f;
                        }
                        self.Move(V * new Vector(0f, 0f, 1f));
                        self.Move(V * new Vector(1f, 1f, 0f));
                    }
                }
                else
                {
                    self.GetAnimParams(0, out _, out _, out var AnimRate);
                    var V = self.MountDelta * DeltaTime * AnimRate * new Vector(0f, 0f, 1f);
                    self.Move(V);
                }
                self.fLastAnimTime = self.GetAnimTime();
                var r = (self.MountDelta * new Vector(1f, 1f, 0f)).Rotation();
                if (self.Controller != null) self.Controller.DesiredRotation = r;
                self.DesiredRotation = r;
            }

            public override void BeginState(Actor a)
            {
                var self = (KWPawn)a;
                if (self.bUseNewMountCode)
                {
                    self.SetCollisionSize(self.CollisionRadius / self.MountCylScaleMag, self.CollisionHeight / self.MountCylScaleMag);
                    if (!self.bUseCollisionDuringMount) { self.SetCollision(false, false, false); self.bCollideWorld = false; }
                }
                self.bColCylChanged = true;
                self.vTotalBoneMovement = Vector.Zero;
                self.bClimbEndAnimStarted = false;
            }

            public override void EndState(Actor a)
            {
                var self = (KWPawn)a;
                if (self.bUseNewMountCode && self.bColCylChanged)
                {
                    self.SetCollisionSize(self.CollisionRadius * self.MountCylScaleMag, self.CollisionHeight * self.MountCylScaleMag);
                    if (!self.bUseCollisionDuringMount) { self.SetCollision(true, true, true); self.bCollideWorld = true; }
                }
                self.StateToGotoAfterMount = Name.None;
            }

            public override void AnimEnd(Actor a) => ((KWPawn)a).Global_AnimEnd();
            public override void PlayWaiting(Pawn self) { }
            public override bool StateIsInterruptible(KWPawn self) => false;
            public override void PreCutPossess(KWPawn self) { self.CancelMount(); self.Global_PreCutPossess(); }
            public override void CancelMount(KWPawn self) => self.MountCancel();
            public override bool DoJump(KWPawn self, bool bUpdating) => false;
            public override void DoDoubleJump(KWPawn self, bool bUpdating) { }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (KWPawn)a;
                switch (pc)
                {
                    case 0:
                    {
                        self.TempName = self.GetAnimSequence();
                        self.MountAnimNameSave = self.TempName;
                        self.aHiddenMountActor?.SetAnimTime(0f);
                        self.SetAnimTime(0f);
                        var t = self.TempName;
                        if (t == self.BigClimbStart || t == self.BigClimbStartNoTrans || t == self.HangIdleAnim || t == self.HangIdleNoTransAnim
                            || t == self.ShimmyRightAnim || t == self.ShimmyRightNoTransAnim || t == self.ShimmyLeftAnim || t == self.ShimmyLeftNoTransAnim
                            || t == self.JumpToHangAnim || t == self.JumpToHangNoTransAnim)
                        {
                            self.FinishAnim();
                            return 1;
                        }
                        goto case 2;
                    }
                    case 1:
                        self.MountDelta *= new Vector(1f, 1f, 0f);
                        if (self.bUseNewMountCode)
                        {
                            self.aHiddenMountActor?.PlayAnim(self.BigClimbEnd, self.BigClimbAnimRate_Temp);
                            self.vDebugMountRootBoneLoc = self.Location;   // GetBoneCoords(RootBone): debug check only
                            self.PlayAnim(self.BigClimbEndNoTrans, self.BigClimbAnimRate_Temp);
                            self.TempFloat1 = 16.5f;
                            self.MountAnimNameSave = self.BigClimbEndNoTrans;
                            self.aHiddenMountActor?.SetAnimTime(0f);
                            self.SetAnimTime(0f);
                            self.MountDeltaAccum = Vector.Zero;
                            self.bClimbEndAnimStarted = true;
                        }
                        else self.PlayAnim(self.BigClimbEnd, self.BigClimbAnimRate_Temp);
                        goto case 2;
                    case 2:
                        self.FinishAnim();
                        return 3;
                    case 3:
                        if (self.bUseNewMountCode)
                        {
                            self.aHiddenMountActor?.LoopAnim("run");
                            self.bMountFinished = true;
                            self.PlayAnim("Idle", 1f, 0.3f);
                            self.Sleep(0.001f);
                            return 4;
                        }
                        Hp3Game.FancySetLocation(self, self.GetRootBoneOrigin());
                        self.bMountFinished = true;
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        self.PlayAnim("Idle");
                        self.Sleep(0.0001f);
                        return 5;
                    case 4:
                        self.SetCollisionSize(self.CollisionRadius * self.MountCylScaleMag, self.CollisionHeight * self.MountCylScaleMag);
                        if (!self.bUseCollisionDuringMount) { self.SetCollision(true, true, true); self.bCollideWorld = true; }
                        self.bColCylChanged = false;
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        goto case 5;
                    case 5:
                        self.OnEvent("ClimbDone");
                        self.KWAIController?.OnEvent("ClimbDone");
                        self.bPhysicsAnimUpdate = true;
                        self.GotoState("StateIdle");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPCharacter
    {
        public new partial class Mounting
        {
            /// <summary>HGame.HPCharacter.Mounting.BeginState: StopCasting, then KWPawn's.</summary>
            public override void BeginState(Actor a)
            {
                ((HPCharacter)a).StopCasting();
                ((HPCharacter)a).MountingBeginState();
            }
        }
    }
}
