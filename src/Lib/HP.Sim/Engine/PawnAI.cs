using System;

namespace HP.Sim.Engine
{
    // Latent movement natives of Engine.Pawn (APawn::execMoveTo & co., UnPawn.cpp in the HP1 Engine.dll) and the
    // helpers they use (moveToward, setMoveTimer). The acceleration they set is applied by the ported pawn physics
    // (physWalking/physFlying, docs/specs/ue1-physics.md); MoveTimer counts down in APawn::performPhysics.
    public partial class Pawn
    {
        /// <summary>
        /// APawn::setMoveTimer (Engine.dll!0xd9330): MoveTimer = MoveSize·1.3 / (MaxSpeed·DesiredSpeed) + 1 (0.5 if
        /// that speed is 0), MaxSpeed by physics (Walking/Falling/Spider GroundSpeed, Flying AirSpeed, Swimming
        /// WaterSpeed, else 200).
        /// </summary>
        public void setMoveTimer(float MoveSize)
        {
            float maxSpeed = 200f;
            switch (Physics)
            {
                case EPhysics.PHYS_Walking: case EPhysics.PHYS_Falling: case EPhysics.PHYS_Spider: maxSpeed = GroundSpeed; break;
                case EPhysics.PHYS_Flying: maxSpeed = AirSpeed; break;
                case EPhysics.PHYS_Swimming: maxSpeed = WaterSpeed; break;
            }
            float s = maxSpeed * DesiredSpeed;
            if (s == 0f) { MoveTimer = 0.5f; return; }
            MoveTimer = (float)((double)MoveSize * 1.3 / s + 1.0);
        }

        /// <summary>
        /// APawn::moveToward (Engine.dll!0xd93d0): sets Acceleration toward <paramref name="Dest"/> (walking: 2D); true
        /// when the destination is reached (2D within 16 and vertically within max(CollisionHeight, 48)), when the
        /// MoveTimer ran out, or when touching a Pawn MoveTarget. Falling pawns steer only in low gravity. Close to the
        /// destination the pawn slows down (bReducedSpeed: DesiredSpeed halved, capped at 200/speed); walking pawns
        /// faster than 100 bend their acceleration to cancel sideways velocity.
        /// </summary>
        public bool moveToward(Vector Dest)
        {
            float dx = Dest.X - Location.X, dy = Dest.Y - Location.Y, dz = Dest.Z - Location.Z;
            if (Physics == EPhysics.PHYS_Walking) dz = 0f;
            else if (Physics == EPhysics.PHYS_Falling)
            {
                // Only steer in a zone with weaker gravity than its class default (×0.9).
                var zone = Region.Zone;
                float defGravZ = zone != null ? DefaultGravityZ(zone.GetType()) : -512f;
                if (zone == null || zone.ZoneGravity.Z <= defGravZ * 0.9f) return false;
                Acceleration = new Vector(dx, dy, 0f).SafeNormal() * AccelRate;
                if (0f <= Velocity.Z) return false;
                return Location.Z + 100f < Dest.Z;
            }

            if (MoveTarget is Actor invt && invt.IsA("Inventory"))
            {
                // Touch inventory we are standing in (APawn::moveToward: MoveTarget->eventTouch(this)).
                float ddz = Location.Z - invt.Location.Z; if (ddz < 0f) ddz = -ddz;
                float ex = Location.X - invt.Location.X, ey = Location.Y - invt.Location.Y;
                if (ddz < CollisionHeight && ex * ex + ey * ey < CollisionRadius * CollisionRadius) invt.Touch(this);
            }

            float dist = (float)Math.Sqrt((double)dz * dz + (double)dx * dx + (double)dy * dy);
            bool turnFirst = !bCanStrafe && (Physics == EPhysics.PHYS_Flying || Physics == EPhysics.PHYS_Swimming);
            bool notMoved = false;
            if (XLevel != null && XLevel.IsKwV79)
            {
                // H2.2, KW v79 (HP2 APawn::moveToward, Engine.dll!0xe6ed0): arrival is "just passed the destination" —
                // the last move went toward it from OldLocation, the destination is now behind, and that move covered more
                // than a third of the remaining 2D distance; a pawn that did not move but has a velocity arrives within
                // 4 uu (2D² < 16) and its MoveTimer is capped at 0.25. Then the same height test as HP1.
                var md = Location - OldLocation;
                float spd = (float)Math.Sqrt((double)Velocity.Z * Velocity.Z + (double)Velocity.Y * Velocity.Y + (double)Velocity.X * Velocity.X);
                notMoved = md.X == 0f && md.Y == 0f && md.Z == 0f && spd != 0f;
                float d2 = dx * dx + dy * dy;
                float m2 = md.Y * md.Y + md.X * md.X;
                bool arrive = notMoved
                    ? d2 < 16f
                    : 0f < (Dest.Z - OldLocation.Z) * md.Z + (Dest.Y - OldLocation.Y) * md.Y + (Dest.X - OldLocation.X) * md.X
                      && md.Z * dz + md.X * dx + md.Y * dy < 0f
                      && d2 * 0.11111111f < m2;
                if (arrive)
                {
                    float adz = dz < 0f ? -dz : dz;
                    float h = CollisionHeight; if (h <= 48f) h = 48f;
                    if (adz < h)
                    {
                        if (!turnFirst) Acceleration = Vector.Zero;
                        return true;
                    }
                }
            }
            else if (dx * dx + dy * dy < 256f)
            {
                float adz = dz < 0f ? -dz : dz;
                float h = CollisionHeight; if (h <= 48f) h = 48f;
                if (adz < h)
                {
                    if (!turnFirst) Acceleration = Vector.Zero;
                    return true;
                }
            }
            if (turnFirst)
            {
                var x = Coords.FromRotation(Rotation).XAxis;
                dx = x.X; dy = x.Y; dz = x.Z;
            }
            else if (0f < dist)
            {
                double inv = 1.0 / dist;
                dz = (float)(inv * dz); dy = (float)(inv * dy); dx = (float)(inv * dx);
            }
            Acceleration = new Vector(AccelRate * dx, AccelRate * dy, AccelRate * dz);
            if (notMoved && MoveTimer > 0.25f) MoveTimer = 0.25f;   // v79 only (notMoved is never set for v76)
            if (MoveTimer < 0f) return true;
            if (MoveTarget is Pawn tp)
                return !(MeleeRange * 0.8f + tp.CollisionRadius + CollisionRadius <= dist);

            float speed = (float)Math.Sqrt((double)Velocity.Z * Velocity.Z + (double)Velocity.Y * Velocity.Y + (double)Velocity.X * Velocity.X);
            if (!turnFirst && 100f < speed)
            {
                float invs = 1f / speed;
                float k = (float)((1.0 - ((double)invs * Velocity.X * dx + (double)invs * Velocity.Z * dz + (double)invs * Velocity.Y * dy)) * speed * 0.2);
                Acceleration = new Vector(
                    Acceleration.X - (invs * Velocity.X - dx) * k,
                    Acceleration.Y - (invs * Velocity.Y - dy) * k,
                    Acceleration.Z - k * (invs * Velocity.Z - dz));
            }
            if (dist < AvgPhysicsTime * speed * 1.4f)
            {
                if (!bReducedSpeed)
                {
                    bReducedSpeed = true;
                    DesiredSpeed = DesiredSpeed * 0.5f;
                }
                if (0f < speed)
                {
                    float cap = 200f / speed;
                    DesiredSpeed = DesiredSpeed <= cap ? DesiredSpeed : cap;
                }
                if (turnFirst) return true;
            }
            return false;
        }

        static readonly System.Collections.Generic.Dictionary<Type, float> _defGravZ = new System.Collections.Generic.Dictionary<Type, float>();

        /// <summary>ZoneGravity.Z of a zone class's default object (Zone->GetClass()->GetDefaultObject()).</summary>
        static float DefaultGravityZ(Type zoneClass)
        {
            lock (_defGravZ)
            {
                if (!_defGravZ.TryGetValue(zoneClass, out var z))
                    _defGravZ[zoneClass] = z = ((ZoneInfo)Activator.CreateInstance(zoneClass)).ZoneGravity.Z;
                return z;
            }
        }

        /// <summary>event AlterDestination (bAdvancedTactics walking pawns, called around moveToward). Empty in Engine.Pawn.</summary>
        public virtual void AlterDestination() { }

        float ClampDesiredSpeed(float speed)
        {
            float s = speed < MaxDesiredSpeed ? speed : MaxDesiredSpeed;
            return s <= 0f ? 0f : s;
        }

        /// <summary>
        /// Latent MoveTo(NewDestination, optional speed = 1) (APawn::execMoveTo, native 500, Engine.dll!0xd8260):
        /// MoveTarget = None, DesiredSpeed = clamp(speed, 0, MaxDesiredSpeed), MoveTimer from the distance, then
        /// Destination = Focus = NewDestination, rotateToward, moveToward; polled by execPollMoveTo until moveToward
        /// reports arrival.
        /// </summary>
        public void MoveTo(Vector NewDestination, float speed = 1f)
        {
            MoveTarget = null;
            bReducedSpeed = false;
            DesiredSpeed = ClampDesiredSpeed(speed);
            setMoveTimer((float)Math.Sqrt(X87.Sq(NewDestination.X - Location.X) + X87.Sq(NewDestination.Y - Location.Y) + X87.Sq(NewDestination.Z - Location.Z)));
            LatentAction = Latent.MoveTo;
            Destination = NewDestination;
            Focus = NewDestination;
            rotateToward(Focus);
            moveToward(Destination);
        }

        /// <summary>
        /// Latent MoveToward(NewTarget, optional speed = 1) (native 502, Engine.dll!0xd8480): nothing when NewTarget is
        /// None; MoveTimer 1.2 for a Pawn target (re-assessed often), else from the distance; polled by
        /// execPollMoveToward (!0xd86a0), which re-aims at the target every tick.
        /// </summary>
        public void MoveToward(Actor NewTarget, float speed = 1f)
        {
            if (NewTarget == null) return;
            var d = NewTarget.Location - Location;
            bReducedSpeed = false;
            DesiredSpeed = ClampDesiredSpeed(speed);
            if (NewTarget is Pawn) MoveTimer = 1.2f;
            else setMoveTimer((float)Math.Sqrt(X87.Sq(d.X) + X87.Sq(d.Y) + X87.Sq(d.Z)));
            MoveTarget = NewTarget;
            Destination = NewTarget.Location;
            Focus = NewTarget.Location;
            LatentAction = Latent.MoveToward;
            rotateToward(Focus);
            moveToward(Destination);
        }

        float StrafeSpeed() => bIsPlayer ? MaxDesiredSpeed : MaxDesiredSpeed * 0.8f;

        /// <summary>Latent StrafeTo(NewDestination, NewFocus) (native 504, Engine.dll!0xd8940).</summary>
        public void StrafeTo(Vector NewDestination, Vector NewFocus)
        {
            MoveTarget = null;
            bReducedSpeed = false;
            DesiredSpeed = StrafeSpeed();
            setMoveTimer((float)Math.Sqrt(X87.Sq(NewDestination.X - Location.X) + X87.Sq(NewDestination.Y - Location.Y) + X87.Sq(NewDestination.Z - Location.Z)));
            LatentAction = Latent.StrafeTo;
            Destination = NewDestination;
            Focus = NewFocus;
            rotateToward(Focus);
            moveToward(Destination);
        }

        /// <summary>Latent StrafeFacing(NewDestination, NewTarget) (native 506, Engine.dll!0xd8b40): nothing when NewTarget is None.</summary>
        public void StrafeFacing(Vector NewDestination, Actor NewTarget)
        {
            if (NewTarget == null) return;
            bReducedSpeed = false;
            DesiredSpeed = StrafeSpeed();
            setMoveTimer((float)Math.Sqrt(X87.Sq(NewDestination.X - Location.X) + X87.Sq(NewDestination.Y - Location.Y) + X87.Sq(NewDestination.Z - Location.Z)));
            Destination = NewDestination;
            FaceTarget = NewTarget;
            Focus = NewTarget.Location;
            LatentAction = Latent.StrafeFacing;
            rotateToward(Focus);
            moveToward(Destination);
        }

        /// <summary>
        /// Latent TurnToward(NewTarget) (native 508, Engine.dll!0xd8e10): nothing when NewTarget is None; FaceTarget =
        /// NewTarget, rotate until facing it (execPollTurnToward !0xd8f70 follows the target).
        /// </summary>
        public void TurnToward(Actor NewTarget)
        {
            if (NewTarget == null) return;
            FaceTarget = NewTarget;
            LatentAction = Latent.TurnToward;
            TurnToAccel();
            Focus = FaceTarget.Location;
            rotateToward(Focus);
        }

        /// <summary>Polls of the latent moves (APawn::execPoll*). Returns false if the latent action is not one of them.</summary>
        bool PollMoveLatent()
        {
            switch (LatentAction)
            {
                case Latent.MoveTo:
                case Latent.StrafeTo:
                    // execPollMoveTo !0xd8410 / execPollStrafeTo !0xd8ad0
                    rotateToward(Focus);
                    if (moveToward(Destination)) LatentAction = 0;
                    return true;
                case Latent.MoveToward:
                    PollMoveToward();
                    return true;
                case Latent.StrafeFacing:
                {
                    // execPollStrafeFacing !0xd8cf0
                    if (FaceTarget == null) { LatentAction = 0; return true; }
                    Focus = FaceTarget.Location;
                    var save = Destination;
                    rotateToward(Focus);
                    if (bAdvancedTactics && Physics == EPhysics.PHYS_Walking) AlterDestination();
                    if (moveToward(Destination)) LatentAction = 0;
                    Destination = save;
                    return true;
                }
                case Latent.TurnToward:
                    // execPollTurnToward !0xd8f70
                    if (FaceTarget != null)
                    {
                        TurnToAccel();
                        Focus = FaceTarget.Location;
                        if (!rotateToward(Focus)) return true;
                    }
                    LatentAction = 0;
                    return true;
            }
            return false;
        }

        /// <summary>APawn::execPollMoveToward (Engine.dll!0xd86a0).</summary>
        void PollMoveToward()
        {
            var target = MoveTarget;
            if (target == null) { LatentAction = 0; return; }
            Destination = target.Location;
            if (Physics == EPhysics.PHYS_Flying && target is Pawn)
                Destination.Z = target.CollisionHeight * 0.7f + Destination.Z;
            else if (Physics == EPhysics.PHYS_Spider)
                Destination = new Vector(Destination.X - target.CollisionRadius * Floor.X, Destination.Y - target.CollisionRadius * Floor.Y, Destination.Z - target.CollisionRadius * Floor.Z);
            Focus = Destination;
            rotateToward(Focus);
            float oldDesired = DesiredSpeed;
            bool tactics = bAdvancedTactics && Physics == EPhysics.PHYS_Walking;
            if (tactics) AlterDestination();
            if (moveToward(Destination)) LatentAction = 0;
            if (MoveTarget == null) return;
            if (tactics) Destination = MoveTarget.Location;
            if (MoveTarget is Pawn)
            {
                DesiredSpeed = oldDesired;
                if (!bCanSwim && MoveTarget.Region.Zone != null && MoveTarget.Region.Zone.bWaterZone) MoveTimer = -1f;
            }
        }
    }
}
