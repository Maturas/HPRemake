using System;
using HP.Sim;
using HP.Sim.Engine;

// H3.11 round 4 (hp3next): kwGame.HeadLookManager (work/hp3/src/kwGame/HeadLookManager.uc) and KWPawn's head-look
// calls (KWPawn.uc 4454–4520): a speaker (bump lines, cut-scene KWAction_LookAt) turns its neck and head toward a
// target. LockedOnPawn: the yaw to the target's head bone (from the owner's head bone, relative to the body's facing)
// and the pitch, each approaching at most 65536·dt/3 per tick, the neck takes the yaw (±10000) and the head the pitch
// (±5000) on the bone axes the pawn names (NeckRotElement/HeadRotElement) through SetBoneRotation; bTurnToTrack turns
// the body when the target is more than 10000 off (Controller.FocalPoint). StoppingLooking: both back to 0 at the same
// rate, then NotLooking.
// **Not the original (labelled):** the head-look blend channel (AnimBlendParams(23, 1, …, NeckBone) and PlayAnim('AI',
// 0, 1, 23): channel 23 holding the 'AI' pose from the neck down) is not drawn — HP.Sim keeps the main channel and the
// cast channels; the bone turns are applied over the pose the presentation draws. ScanEnvironment: the original logs
// "not implemented" and does nothing either.
namespace HP.Game.HP3.kwGame
{
    public partial class HeadLookManager
    {
        public virtual void EnableHeadLook(bool bEnableIn)
        {
            bEnabled = bEnableIn;
            if (!bEnabled)
            {
                CurrentState = GetStateName();
                StopLooking();
            }
            else if (!CurrentState.IsNone) GotoState(CurrentState);
        }

        public virtual bool IsHeadLookEnabled() => bEnabled;

        public virtual void SetParameters(bool bTurnToTrackIn, bool bIgnoreWhenTrackLostIn)
        {
            bTurnToTrack = bTurnToTrackIn;
            bIgnoreWhenTrackLost = bIgnoreWhenTrackLostIn;
        }

        public virtual void ScanEnvironment() => GotoState("ScanningEnvironment");

        public virtual void LockOnActor(Actor LockTargetIn)
        {
            LookTarget = LockTargetIn;
            if (LookTarget == null) StopLooking();
            else GotoState("LockedOnPawn");
        }

        public virtual void StopLooking() => GotoState("StoppingLooking");

        /// <summary>Object.RotationDir: B − A as a signed 16-bit angle.</summary>
        static int RotationDir(int A, int B)
        {
            A = (B - A) & 65535;
            if ((A & 32768) != 0) A |= -32768;
            return A;
        }

        static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>The bone turn for a value on the pawn's rotation element (and the value read back, signed).</summary>
        static Rotator Element(KWPawn.ERotElement e, int v)
        {
            var r = new Rotator(0, 0, 0);
            switch (e)
            {
                case KWPawn.ERotElement.RE_PitchPos: r.Pitch = v; break;
                case KWPawn.ERotElement.RE_PitchNeg: r.Pitch = -v; break;
                case KWPawn.ERotElement.RE_RollPos: r.Roll = v; break;
                case KWPawn.ERotElement.RE_RollNeg: r.Roll = -v; break;
                case KWPawn.ERotElement.RE_YawPos: r.Yaw = v; break;
                case KWPawn.ERotElement.RE_YawNeg: r.Yaw = -v; break;
            }
            return r;
        }

        static bool Positive(KWPawn.ERotElement e) =>
            e == KWPawn.ERotElement.RE_PitchPos || e == KWPawn.ERotElement.RE_RollPos || e == KWPawn.ERotElement.RE_YawPos;

        /// <summary>LockedOnPawn.Tick (see the file note).</summary>
        internal void LockedTick(float DeltaTime)
        {
            var P = OwnerPawn;
            if (P == null || LookTarget == null) return;
            var rotPlayer = P.Rotation.Vector().Rotation();
            P.Ue2GetBoneCoords(P.HeadBone, out var ownerHead);
            Vector targetHead = default;
            if (LookTarget is KWPawn kt && kt.Ue2GetBoneCoords(kt.HeadBone, out var th)) targetHead = th.Origin;
            var TargetLoc = targetHead.IsZero() ? LookTarget.Location : targetHead;
            var rotObj = (TargetLoc - ownerHead.Origin).Rotation();
            // RotationDiff(rotPlayer, rotObj): RotationDir(A = rotObj, B = rotPlayer) per component.
            int dYaw = RotationDir(rotObj.Yaw, rotPlayer.Yaw), dPitch = RotationDir(rotObj.Pitch, rotPlayer.Pitch);
            int step = (int)(65536f * DeltaTime / 3f);
            if (bTurnToTrack && (dYaw < -10000 || dYaw > 10000) && P.Controller != null) P.Controller.FocalPoint = LookTarget.Location;
            if (dYaw > LastHeadRot.Yaw) dYaw = LastHeadRot.Yaw + Math.Min(dYaw - LastHeadRot.Yaw, step);
            else if (dYaw < LastHeadRot.Yaw) dYaw = LastHeadRot.Yaw - Math.Min(LastHeadRot.Yaw - dYaw, step);
            if (dPitch > LastHeadRot.Pitch) dPitch = LastHeadRot.Pitch + Math.Min(dPitch - LastHeadRot.Pitch, step);
            else if (dPitch < LastHeadRot.Pitch) dPitch = LastHeadRot.Pitch - Math.Min(LastHeadRot.Pitch - dPitch, step);
            if (bIgnoreWhenTrackLost && (dYaw < -10000 || dYaw > 10000)) StopLooking();
            // Neck: the yaw (Pos elements take +yaw, Neg −yaw); LastHeadRot.Yaw keeps the signed yaw applied.
            int neck = Clamp(Positive(P.NeckRotElement) ? dYaw : -dYaw, -MaxNeckTurnYaw, MaxNeckTurnYaw);
            LastHeadRot.Yaw = Positive(P.NeckRotElement) ? neck : -neck;
            P.SetBoneRotation(P.NeckBone, Element(P.NeckRotElement, Positive(P.NeckRotElement) ? neck : -neck), 0, 1f);
            // Head: the pitch (Pos elements take −pitch, Neg +pitch).
            int head = Clamp(Positive(P.HeadRotElement) ? -dPitch : dPitch, -MaxHeadTiltPitch, MaxHeadTiltPitch);
            LastHeadRot.Pitch = Positive(P.HeadRotElement) ? -head : head;
            P.SetBoneRotation(P.HeadBone, Element(P.HeadRotElement, Positive(P.HeadRotElement) ? head : -head), 0, 1f);
        }

        /// <summary>StoppingLooking.Tick (see the file note).</summary>
        internal void StoppingTick(float DeltaTime)
        {
            var P = OwnerPawn;
            if (P == null) return;
            int step = (int)(65536f * DeltaTime / 3f);
            if (LastHeadRot.Yaw > 0) LastHeadRot.Yaw -= Math.Min(LastHeadRot.Yaw, step);
            else if (LastHeadRot.Yaw < 0) LastHeadRot.Yaw += Math.Min(-LastHeadRot.Yaw, step);
            if (LastHeadRot.Pitch > 0) LastHeadRot.Pitch -= Math.Min(LastHeadRot.Pitch, step);
            else if (LastHeadRot.Pitch < 0) LastHeadRot.Pitch += Math.Min(-LastHeadRot.Pitch, step);
            P.SetBoneRotation(P.NeckBone, Element(P.NeckRotElement, LastHeadRot.Yaw), 0, 1f);
            P.SetBoneRotation(P.HeadBone, Element(P.HeadRotElement, -LastHeadRot.Pitch), 0, 1f);
            CheckIfDoneAndBail();
        }

        public partial class NotLooking
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var m = (HeadLookManager)a;
                if (pc == 0 && (m.LastHeadRot.Yaw != 0 || m.LastHeadRot.Pitch != 0)) m.StopLooking();
                return Stop;
            }
        }

        public partial class LockedOnPawn
        {
            /// <summary>BeginState: AnimBlendParams(23 …)/PlayAnim('AI' … 23) — the channel is not modelled (file note).</summary>
            public override void BeginState(Actor self) { }
            public override void Tick(Actor self, float DeltaTime)
            {
                var m = (HeadLookManager)self;
                m.Global_Tick(DeltaTime);
                m.LockedTick(DeltaTime);
            }
        }

        public partial class StoppingLooking
        {
            public override void BeginState(Actor self) => ((HeadLookManager)self).CheckIfDoneAndBail();
            /// <summary>EndState: AnimBlendParams(23, 0 …) — the channel is not modelled (file note).</summary>
            public override void EndState(Actor self) { }
            public override void CheckIfDoneAndBail(HeadLookManager self)
            {
                if (self.LastHeadRot.Pitch == 0 && self.LastHeadRot.Yaw == 0) self.GotoState("NotLooking");
            }
            public override void Tick(Actor self, float DeltaTime) => ((HeadLookManager)self).StoppingTick(DeltaTime);
        }
    }

    public partial class KWPawn
    {
        /// <summary>KWPawn.HeadLookEnable: the manager is spawned on first enable (owned by the pawn); the rotation is
        /// remembered when it is to be restored; enable/disable; disabling with the restore turns the pawn back.</summary>
        public virtual void HeadLookEnable(bool bEnable, bool bRestoreRotOnDisableIn = default)
        {
            if (bEnable)
            {
                if (HeadLookMgr == null)
                {
                    HeadLookMgr = Spawn(typeof(HeadLookManager), this) as HeadLookManager;
                    if (HeadLookMgr == null) return;
                    HeadLookMgr.OwnerPawn = this;
                }
                bRestoreRotOnDisable = bRestoreRotOnDisableIn;
                if (bRestoreRotOnDisable) PreHeadLookRot = Rotation;
            }
            HeadLookMgr?.EnableHeadLook(bEnable);
            if (!bEnable && bRestoreRotOnDisable) Controller?.TurnToRot(PreHeadLookRot);
        }

        public virtual void HeadLookSetParameters(bool bTurnToTrack, bool bIgnoreWhenTrackLost) => HeadLookMgr?.SetParameters(bTurnToTrack, bIgnoreWhenTrackLost);

        public virtual void HeadLookScanEnvironment() => HeadLookMgr?.ScanEnvironment();

        public virtual void HeadLookLockOnActor(Actor LockTarget) => HeadLookMgr?.LockOnActor(LockTarget);
    }
}
