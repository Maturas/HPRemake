using System;

namespace HP.Sim.Engine
{
    /// <summary>
    /// H3.3: the AI half of Engine.Controller (UE2) that HP3's cut scenes and companions need — the latent moves
    /// (MoveToward, MoveTo, FinishRotation, WaitForLanding), the per-tick rotation of an AI pawn toward the controller's
    /// Focus/FocalPoint (AController::Tick) and the script helpers TurnToActor/TurnToRot/TurnToPoint. HP3 worlds only.
    /// Sources: HP3 Engine.dll (work/hp3/decomp/Engine) and work/hp3/src/Engine/Controller.uc.
    /// </summary>
    public partial class Controller
    {
        /// <summary>Engine.Controller.MoveTarget: the actor a MoveToward heads for.</summary>
        public Actor MoveTarget;
        /// <summary>Engine.Controller.bMoveToSuccess (KW, Controller+0x430 bit 0): set by MoveToward/MoveTo, cleared by
        /// the poll when the move timed out or the target was lost.</summary>
        public bool bMoveToSuccess;
        /// <summary>Engine.Controller.bControlAnimations: the pawn's AnimEnd goes to the controller (cut scenes).</summary>
        public bool bControlAnimations;

        /// <summary>Latent poll indices of AController's natives (GNatives index + 1, as UE1).</summary>
        public const int LatentMoveTo = 501, LatentMoveToward = 503, LatentFinishRotation = 509, LatentWaitForLanding = 528;

        /// <summary>
        /// AController::Tick (HP3 Engine.dll!0x10436bb0): a controller in stasis only marks itself ticked (no state code,
        /// timer or physics). The AI part runs before ProcessState: an AI pawn rotates toward Focus (else FocalPoint),
        /// APawn::rotateToward (!0x10475f10), and the controller takes the pawn's rotation.
        /// **uncertain**: the pawn flag tested before rotateToward (pawn+0x2ee bit 0) is taken as "always" for AI pawns.
        /// Not ported: enemy sight checks (SightCounter), monitored-pawn alerts.
        /// </summary>
        public override bool TickActor(float DeltaSeconds, ELevelTick TickType)
        {
            if (XLevel != null && XLevel.IsUE2 && bStasis)
            {
                bTicked = XLevel.Ticked;
                return true;
            }
            if (XLevel != null && XLevel.IsUE2 && !(this is PlayerController) && Pawn != null && !Pawn.bDeleteMe)
            {
                Ue2PawnRotateToward(Pawn, Focus, FocalPoint);
                Rotation = Pawn.Rotation;
            }
            return base.TickActor(DeltaSeconds, TickType);
        }

        /// <summary>
        /// APawn::rotateToward (UE2, HP3 Engine.dll!0x10475f10): flying/swimming pawns that cannot strafe accelerate along
        /// their facing; DesiredRotation = (target − Location).Rotation() with the yaw kept to 16 bits; walking pawns not
        /// focused on a Pawn keep pitch 0. The focus actor's location wins over the focal point.
        /// </summary>
        public static void Ue2PawnRotateToward(Pawn p, Actor focus, Vector focalPoint)
        {
            if (p.Physics == EPhysics.PHYS_Spider) return;
            if (!p.bCanStrafe && (p.Physics == EPhysics.PHYS_Flying || p.Physics == EPhysics.PHYS_Swimming))
                p.Acceleration = p.Rotation.Vector() * p.AccelRate;
            var target = focus != null ? focus.Location : focalPoint;
            var r = (target - p.Location).Rotation();
            r.Yaw &= 0xffff;
            if (p.Physics == EPhysics.PHYS_Walking && !(p.Controller?.MoveTarget is Pawn)) r.Pitch = 0;
            p.DesiredRotation = r;
        }

        // ------------------------------------------------------------------------------------------------
        // Latent moves

        /// <summary>
        /// MoveToward(NewTarget, optional ViewFocus, optional DestinationOffset, optional bUseStrafing, optional bShouldWalk)
        /// (AController::execMoveToward, HP3 Engine.dll!0x10402e00): bMoveToSuccess = true; the pawn walks or runs as
        /// asked (eventSetWalking when it differs); bReducedSpeed off, DesiredSpeed = MaxDesiredSpeed; MoveTarget =
        /// NewTarget; MoveTimer 1.2 for a Pawn target, else APawn::setMoveTimer(distance); Destination = target location;
        /// Focus = ViewFocus (or the target); latent until the poll ends it; then a first APawn::moveToward.
        /// Not ported: navigation-point move preparation (reach specs, SuggestMovePreparation), serpentine moves.
        /// </summary>
        public void MoveToward(Actor NewTarget, Actor ViewFocus = null, bool bUseStrafing = false, bool bShouldWalk = false)
        {
            bMoveToSuccess = true;
            if (NewTarget == null || Pawn == null) return;
            if (bShouldWalk != Pawn.bIsWalking) Pawn.Ue2SetWalking(bShouldWalk);
            var d = NewTarget.Location - Pawn.Location;
            Pawn.bReducedSpeed = false;
            Pawn.DesiredSpeed = Pawn.MaxDesiredSpeed;
            MoveTarget = NewTarget;
            Focus = ViewFocus ?? NewTarget;
            if (NewTarget is Pawn) MoveTimer = 1.2f;
            else MoveTimer = Ue2MoveTimer(Pawn, d.Size());
            Destination = NewTarget.Location;
            FocalPoint = Destination;
            LatentAction = LatentMoveToward;
            Ue2PawnMoveToward(Pawn, Destination, MoveTarget);
        }

        /// <summary>MoveTo(NewDestination, optional ViewFocus, optional bShouldWalk) (AController::execMoveTo,
        /// !0x103febf0): as MoveToward without a target actor.</summary>
        public void MoveTo(Vector NewDestination, Actor ViewFocus = null, bool bShouldWalk = false)
        {
            bMoveToSuccess = true;
            if (Pawn == null) return;
            if (bShouldWalk != Pawn.bIsWalking) Pawn.Ue2SetWalking(bShouldWalk);
            Pawn.bReducedSpeed = false;
            Pawn.DesiredSpeed = Pawn.MaxDesiredSpeed;
            MoveTarget = null;
            Focus = ViewFocus;
            MoveTimer = Ue2MoveTimer(Pawn, (NewDestination - Pawn.Location).Size());
            Destination = NewDestination;
            FocalPoint = NewDestination;
            LatentAction = LatentMoveTo;
            Ue2PawnMoveToward(Pawn, Destination, null);
        }

        /// <summary>FinishRotation() (AController::execFinishRotation, !0x103fc7a0): latent until the pawn's yaw is within
        /// 2000 of its DesiredRotation (execPollFinishRotation !0x103ff8a0).</summary>
        public void FinishRotation() { LatentAction = LatentFinishRotation; }

        /// <summary>WaitForLanding() (AController::execWaitForLanding, !0x103fc2a0): latent while the pawn falls.</summary>
        public void Ue2WaitForLanding()
        {
            if (Pawn != null && Pawn.Physics == EPhysics.PHYS_Falling) LatentAction = LatentWaitForLanding;
        }

        /// <summary>The controller polls (execPollMoveToward !0x103ff300, execPollMoveTo !0x10402c30,
        /// execPollFinishRotation, execPollWaitForLanding !0x103fd7c0).</summary>
        protected override void PollLatentExtra(float DeltaSeconds)
        {
            if (XLevel == null || !XLevel.IsUE2) { base.PollLatentExtra(DeltaSeconds); return; }
            switch (LatentAction)
            {
                case LatentMoveToward:
                    if (MoveTarget == null || MoveTarget.bDeleteMe || Pawn == null || MoveTimer < 0f)
                    {
                        LatentAction = 0;
                        bMoveToSuccess = false;
                        return;
                    }
                    Destination = MoveTarget.Location;
                    if (Pawn.Physics == EPhysics.PHYS_Flying && MoveTarget is Pawn mp) Destination.Z += 0.7f * mp.CollisionHeight;
                    if (Ue2PawnMoveToward(Pawn, Destination, MoveTarget)) LatentAction = 0;
                    if (MoveTarget != null) FocalPoint = MoveTarget.Location;
                    return;
                case LatentMoveTo:
                    if (Pawn == null || MoveTimer < 0f) { LatentAction = 0; bMoveToSuccess = false; return; }
                    if (Ue2PawnMoveToward(Pawn, Destination, null)) LatentAction = 0;
                    return;
                case LatentFinishRotation:
                    if (Pawn != null)
                    {
                        int d = Pawn.DesiredRotation.Yaw - (Pawn.Rotation.Yaw & 0xffff);
                        int ad = d < 0 ? -d : d;
                        if (ad > 1999 && ad < 0xf830) return;
                    }
                    LatentAction = 0;
                    return;
                case LatentWaitForLanding:
                    if (Pawn == null || Pawn.Physics != EPhysics.PHYS_Falling) LatentAction = 0;
                    return;
            }
            base.PollLatentExtra(DeltaSeconds);
        }

        /// <summary>APawn::setMoveTimer (UE2): MoveSize·1.3/(MaxSpeed·DesiredSpeed) + 1 (0.5 when the speed is 0),
        /// MaxSpeed by physics (GroundSpeed/AirSpeed/WaterSpeed). Kept on the controller (UE2 moved MoveTimer there).</summary>
        static float Ue2MoveTimer(Pawn p, float MoveSize)
        {
            float maxSpeed = 200f;
            switch (p.Physics)
            {
                case EPhysics.PHYS_Walking: case EPhysics.PHYS_Falling: case EPhysics.PHYS_Spider: maxSpeed = p.GroundSpeed; break;
                case EPhysics.PHYS_Flying: maxSpeed = p.AirSpeed; break;
                case EPhysics.PHYS_Swimming: maxSpeed = p.WaterSpeed; break;
            }
            float s = maxSpeed * p.DesiredSpeed;
            return s == 0f ? 0.5f : (float)((double)MoveSize * 1.3 / s + 1.0);
        }

        /// <summary>
        /// APawn::moveToward (UE2, HP3 Engine.dll!0x10474eb0), the walking/flying case: sets the pawn's Acceleration toward
        /// <paramref name="dest"/> (walking: 2D) and returns true on arrival (ReachedDestination: 2D within the pawn's
        /// radius plus the goal's, height within the pawn's height plus the goal's). Close to the destination the speed is
        /// reduced (bReducedSpeed). **Not the original (approximation):** the UE2 detail (ladders, the falling case's
        /// NotifyMissedJump, jump-over-wall adjustments, the velocity-bending term of the UE1 port is reused) is simplified;
        /// the arrival radii follow AActor::ReachedBy only roughly.
        /// </summary>
        public static bool Ue2PawnMoveToward(Pawn p, Vector dest, Actor goal)
        {
            var dir = dest - p.Location;
            if (p.Physics == EPhysics.PHYS_Walking) dir.Z = 0f;
            else if (p.Physics == EPhysics.PHYS_Falling) return false;
            float dz = dest.Z - p.Location.Z;
            float radius = p.CollisionRadius;
            float height = p.CollisionHeight;
            if (goal != null && goal.bCollideActors) { radius += goal.CollisionRadius; height += goal.CollisionHeight; }
            else { if (radius < 16f) radius = 16f; height += 48f; }
            float d2 = dir.X * dir.X + dir.Y * dir.Y;
            if (d2 < radius * radius && Math.Abs(dz) < height)
            {
                p.Acceleration = Vector.Zero;
                return true;
            }
            float dist = dir.Size();
            var n = dist > 0f ? dir * (1f / dist) : Vector.Zero;
            p.Acceleration = n * p.AccelRate;
            float speed = p.Velocity.Size();
            if (dist < p.AvgPhysicsTime * speed * 1.4f)
            {
                if (!p.bReducedSpeed) { p.bReducedSpeed = true; p.DesiredSpeed *= 0.5f; }
                if (speed > 0f) { float cap = 200f / speed; if (p.DesiredSpeed > cap) p.DesiredSpeed = cap; }
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------------
        // Engine.Controller script helpers (Controller.uc)

        /// <summary>Engine.Controller.TurnToActor: Focus = A; pawn and controller rotate to desired; a pawn without
        /// physics rotates (PHYS_Rotating).</summary>
        public virtual void TurnToActor(Actor A)
        {
            Focus = A;
            if (Pawn == null) return;
            Pawn.bRotateToDesired = true;
            bRotateToDesired = true;
            if (Pawn.Physics == EPhysics.PHYS_None) Pawn.SetPhysics(EPhysics.PHYS_Rotating);
        }

        /// <summary>Engine.Controller.TurnToPoint: Focus = None, FocalPoint = P, rotate to desired (as TurnToActor).</summary>
        public virtual void TurnToPoint(Vector P)
        {
            Focus = null;
            FocalPoint = P;
            if (Pawn == null) return;
            Pawn.bRotateToDesired = true;
            bRotateToDesired = true;
            if (Pawn.Physics == EPhysics.PHYS_None) Pawn.SetPhysics(EPhysics.PHYS_Rotating);
        }

        /// <summary>Engine.Controller.TurnToRot: TurnToPoint 10000 UU along R.</summary>
        public virtual void TurnToRot(Rotator R)
        {
            if (Pawn == null) return;
            TurnToPoint(Pawn.Location + R.Vector() * 10000f);
        }
    }
}
