using System;
using HP.Sim.Collision;

namespace HP.Sim.Engine
{
    // Native APawn physics (HP1 Engine.dll). docs/specs/ue1-physics.md §5-§8.
    public partial class Pawn
    {
        /// <summary>
        /// APawn::performPhysics (Engine.dll!0xe5200): Walking/Falling/Swimming/Flying/Projectile/Spider/Trailer (no
        /// Rotating/Interpolating case for pawns), physicsRotation always for PlayerPawns (else when Rotation differs
        /// from DesiredRotation or RotationRate.Roll &gt; 0), MoveTimer -= dt, AvgPhysicsTime, PendingTouch.
        /// </summary>
        public override void performPhysics(float DeltaSeconds)
        {
            // H3.1b: UE2 (HP3) worlds run the UE2 pawn physics (Physics/Ue2PawnPhysics.cs).
            if (XLevel != null && XLevel.IsUE2) { Ue2PerformPhysics(DeltaSeconds); return; }
            var oldVelocity = Velocity;
            switch (Physics)
            {
                case EPhysics.PHYS_Walking: physWalking(DeltaSeconds, 0); break;
                case EPhysics.PHYS_Falling: physFalling(DeltaSeconds, 0); break;
                case EPhysics.PHYS_Swimming: physSwimming(DeltaSeconds, 0); break;
                case EPhysics.PHYS_Flying: physFlying(DeltaSeconds, 0); break;
                case EPhysics.PHYS_Projectile: physProjectile(DeltaSeconds, 0); break;
                case EPhysics.PHYS_Rolling: physFalling(DeltaSeconds, 0); break; // **uncertain**: physRolling not ported
                case EPhysics.PHYS_Spider: physFlying(DeltaSeconds, 0); break;   // **uncertain**: physSpider not ported
                case EPhysics.PHYS_Trailer: physTrailer(DeltaSeconds); break;
            }
            if (XLevel != null && XLevel.IsKwV79)
            {
                // KW v79 (HP2) APawn::performPhysics (HP2 Engine.dll!0x103f2b80): not for PHYS_Spider/PHYS_Interpolating;
                // a PlayerPawn, a bRotateToDesired pawn away from its DesiredRotation, or a bFixedRotationDir pawn without
                // bRotateToDesired (the spinning challenge stars, owner feedback L22) rotates. HP1's rule (below) never
                // turned a fixed-direction pawn whose Rotation equals DesiredRotation.
                if (Physics != EPhysics.PHYS_Spider && Physics != EPhysics.PHYS_Interpolating
                    && (this is PlayerPawn || (bRotateToDesired && Rotation != DesiredRotation) || (!bRotateToDesired && bFixedRotationDir)))
                    physicsRotation(DeltaSeconds, oldVelocity);
            }
            else if (Physics != EPhysics.PHYS_Spider)
            {
                if (this is PlayerPawn || Rotation != DesiredRotation || 0 < RotationRate.Roll)
                    physicsRotation(DeltaSeconds, oldVelocity);
            }
            MoveTimer -= DeltaSeconds;
            AvgPhysicsTime = DeltaSeconds * 0.2f + AvgPhysicsTime * 0.8f;
            ProcessPendingTouch();
        }

        // ------------------------------------------------------------------------------------------------
        // calcVelocity (APawn::calcVelocity, Engine.dll!0xeb0c0)

        /// <summary>
        /// Friction/acceleration integration. Braking (no acceleration): sub-steps of 0.03 s of V -= 2V*t*friction,
        /// averaged; stop if reversed or slower than 10. Accelerating: clamp Acceleration to AccelRate (walking
        /// players to 0.3*AccelRate), V -= (V - AccelDir*|V|)*dt*friction, V += Acceleration*dt, clamp to maxSpeed.
        /// </summary>
        public void calcVelocity(Vector AccelDir, float deltaTime, float maxSpeed, float friction, int bFluid, int bBrake, int bBuoyant)
        {
            float effectiveFriction = bFluid;
            if (effectiveFriction < friction) effectiveFriction = friction;
            bool bWalkingPlayer = this is PlayerPawn && bIsWalking;
            if (bBrake != 0 && Acceleration.X == 0f && Acceleration.Y == 0f && Acceleration.Z == 0f)
            {
                var oldVel = Velocity;
                var sum = Vector.Zero;
                float remaining = deltaTime;
                Vector twoV;
                while (true)
                {
                    twoV = new Vector(Velocity.X + Velocity.X, Velocity.Y + Velocity.Y, Velocity.Z + Velocity.Z);
                    if (remaining <= 0.03f) break;
                    var s = new Vector(twoV.X * 0.03f * effectiveFriction, twoV.Y * 0.03f * effectiveFriction, twoV.Z * 0.03f * effectiveFriction);
                    Velocity = new Vector(Velocity.X - s.X, Velocity.Y - s.Y, Velocity.Z - s.Z);
                    if (0f < oldVel.X * Velocity.X + oldVel.Y * Velocity.Y + oldVel.Z * Velocity.Z)
                    {
                        float inv = 1f / deltaTime;
                        sum = new Vector(Velocity.X * 0.03f * inv + sum.X, sum.Y + Velocity.Y * 0.03f * inv, sum.Z + Velocity.Z * 0.03f * inv);
                    }
                    remaining -= 0.03f;
                }
                var st = new Vector(twoV.X * remaining * effectiveFriction, twoV.Y * remaining * effectiveFriction, twoV.Z * remaining * effectiveFriction);
                Velocity = new Vector(Velocity.X - st.X, Velocity.Y - st.Y, Velocity.Z - st.Z);
                if (0f < oldVel.X * Velocity.X + oldVel.Y * Velocity.Y + oldVel.Z * Velocity.Z)
                {
                    float inv = 1f / deltaTime;
                    sum = new Vector(remaining * Velocity.X * inv + sum.X, sum.Y + remaining * Velocity.Y * inv, sum.Z + remaining * Velocity.Z * inv);
                }
                Velocity = sum;
                if (oldVel.X * Velocity.X + oldVel.Y * Velocity.Y + oldVel.Z * Velocity.Z < 0f ||
                    Velocity.Z * Velocity.Z + Velocity.Y * Velocity.Y + Velocity.X * Velocity.X < 100f)
                    Velocity = Vector.Zero;
            }
            else
            {
                float velSize = UMath.Sqrt(Velocity.Z * Velocity.Z + Velocity.Y * Velocity.Y + Velocity.X * Velocity.X);
                float a2 = Acceleration.Z * Acceleration.Z + Acceleration.Y * Acceleration.Y + Acceleration.X * Acceleration.X;
                float r2 = AccelRate * AccelRate;
                if (!bWalkingPlayer)
                {
                    if (r2 < a2) Acceleration = new Vector(AccelDir.X * AccelRate, AccelDir.Y * AccelRate, AccelDir.Z * AccelRate);
                }
                else if (r2 * 0.09f < a2)
                {
                    var t = new Vector(AccelDir.X * AccelRate, AccelDir.Y * AccelRate, AccelDir.Z * AccelRate);
                    Acceleration = new Vector(t.X * 0.3f, t.Y * 0.3f, t.Z * 0.3f);
                }
                var ad = new Vector(AccelDir.X * velSize, AccelDir.Y * velSize, AccelDir.Z * velSize);
                var d = new Vector(Velocity.X - ad.X, Velocity.Y - ad.Y, Velocity.Z - ad.Z);
                d = new Vector(d.X * deltaTime * effectiveFriction, d.Y * deltaTime * effectiveFriction, d.Z * deltaTime * effectiveFriction);
                Velocity = new Vector(Velocity.X - d.X, Velocity.Y - d.Y, Velocity.Z - d.Z);
            }
            // Velocity = Velocity * (1 - bFluid*friction*dt) + Acceleration * dt
            float fl = 1f - bFluid * friction * deltaTime;
            var acc = new Vector(Acceleration.X * deltaTime, Acceleration.Y * deltaTime, Acceleration.Z * deltaTime);
            Velocity = new Vector(Velocity.X * fl + acc.X, Velocity.Y * fl + acc.Y, Velocity.Z * fl + acc.Z);
            if (!(this is PlayerPawn)) maxSpeed = maxSpeed * DesiredSpeed;
            if (bBuoyant != 0)
            {
                var g = Region.Zone.ZoneGravity;
                float b = 1f - Buoyancy / Mass;
                Velocity = new Vector(g.X * deltaTime * b + Velocity.X, g.Y * deltaTime * b + Velocity.Y, g.Z * deltaTime * b + Velocity.Z);
            }
            if (!bWalkingPlayer || Velocity.SizeSquared() <= maxSpeed * maxSpeed * 0.09f)
            {
                if (Velocity.SizeSquared() <= maxSpeed * maxSpeed) return;
                var n = Velocity.SafeNormal();
                Velocity = new Vector(n.X * maxSpeed, n.Y * maxSpeed, n.Z * maxSpeed);
            }
            else
            {
                float speed = Velocity.Size();
                Velocity = Velocity / speed;
                float k = (1f - (effectiveFriction * deltaTime + effectiveFriction * deltaTime)) * speed;
                if (k <= maxSpeed * 0.3f) k = maxSpeed * 0.3f;
                Velocity = new Vector(Velocity.X * k, Velocity.Y * k, Velocity.Z * k);
            }
        }

        // ------------------------------------------------------------------------------------------------
        // PHYS_Walking (APawn::physWalking, Engine.dll!0xe6840)

        /// <summary>
        /// Ground movement: calcVelocity with ZoneGroundFriction, sub-steps of ≤ 0.05 s for players, move with sloped
        /// wall probing, stepUp on hits, floor trace of MaxStepHeight+2 (snap down; keep ≥ 1.9 above floor), falling
        /// when there is no walkable floor, slope sliding, and the final velocity = displacement / dt projected on the
        /// floor plane keeping its speed (HP1, stock UE1 zeroes Velocity.Z). Not ported: the AI/walking-player ledge
        /// probe block and bAutoJump ledge jumps (KW), see ue1-physics.md §5.
        /// </summary>
        public void physWalking(float deltaTime, int Iterations)
        {
            if (OutsideWorld())
            {
                FellOutOfWorld();
                return;
            }
            Acceleration = new Vector(Acceleration.X, Acceleration.Y, 0f);
            var floor = new Vector(0f, 0f, 1f);
            Vector accelDir = (Acceleration.X == 0f && Acceleration.Y == 0f && Acceleration.Z == 0f) ? Acceleration : Acceleration.SafeNormal();
            var zone = Region.Zone;
            if (XLevel != null && XLevel.IsKwV79)
                // H2.6, KW v79 (HP2 APawn::physWalking, Engine.dll!0xf4130, call at !0xf429a): the friction is
                // ZoneGroundFriction * !bNoZoneFriction (zero during scripted MoveTo walks, so a pawn keeps the velocity
                // it had when a new destination is set and curves toward it) and bBrake is 0 (no 0.03 s braking sub-steps:
                // without acceleration the velocity decays by friction*dt per tick).
                calcVelocity(accelDir, deltaTime, GroundSpeed, bNoZoneFriction ? 0f : zone.ZoneGroundFriction, 0, 0, 0);
            else
                calcVelocity(accelDir, deltaTime, GroundSpeed, zone.ZoneGroundFriction, 0, 1, 0);
            var desiredMove = Velocity;
            var zv = zone.ZoneVelocity;
            if (this is PlayerPawn || 90000f < zv.Z * zv.Z + zv.Y * zv.Y + zv.X * zv.X)
            {
                float fy = zv.Y * 25f * deltaTime;
                float fx = zv.X * 25f * deltaTime;
                desiredMove = new Vector(desiredMove.X + fx, desiredMove.Y + fy, zv.Z * 25f * deltaTime + desiredMove.Z);
            }
            var gravDir = new Vector(0f, 0f, 0f < zone.ZoneGravity.Z ? 1f : -1f);
            float stepPlus2 = MaxStepHeight + 2f;
            var down = new Vector(stepPlus2 * 0f, stepPlus2 * 0f, stepPlus2 * gravDir.Z);
            var extent = GetCylinderExtent();
            var hit = CheckResult.NoHit;
            OldLocation = Location;
            bool bCheckedFall = false;
            bool bMustJump = false;
            bJustTeleported = false;
            float remainingTime = deltaTime;

            while (remainingTime > 0f && Iterations <= 7)
            {
                Iterations++;
                float timeTick;
                if (remainingTime <= 0.05f) timeTick = remainingTime;
                else if (this is PlayerPawn ||
                         400f < (desiredMove.X * desiredMove.X + desiredMove.Z * desiredMove.Z + desiredMove.Y * desiredMove.Y) * remainingTime * remainingTime)
                {
                    timeTick = remainingTime * 0.5f;
                    if (0.05f <= timeTick) timeTick = 0.05f;
                }
                else timeTick = remainingTime;
                remainingTime -= timeTick;
                var subLoc = Location;
                var delta = new Vector(desiredMove.X * timeTick, desiredMove.Y * timeTick, desiredMove.Z * timeTick);
                var subMove = delta;
                bool bZeroMove = false;

                if (Math.Abs(delta.X) < 0.0001f && Math.Abs(delta.Y) < 0.0001f && Math.Abs(delta.Z) < 0.0001f)
                {
                    bZeroMove = true;
                    remainingTime = 0f;
                    bHitSlopedWall = false;
                }
                else
                {
                    // (AI / walking-player ledge probing block not ported; players that are not walking skip it.)
                    if (!bHitSlopedWall)
                    {
                        XLevel.MoveActor(this, delta, Rotation, out hit);
                        bHitSlopedWall = !(1f <= hit.Time || hit.Normal.Z < 0.01f || 0.7f <= hit.Normal.Z);
                    }
                    else
                    {
                        float dist = UMath.Sqrt(delta.X * delta.X + delta.Z * delta.Z + delta.Y * delta.Y);
                        float inv = 1f / dist;
                        var dir = new Vector(inv * delta.X, delta.Y * inv, delta.Z * inv);
                        float probe = dist + 4f;
                        if (probe <= 30f) probe = 30f;
                        var end = new Vector(probe * dir.X + Location.X, probe * dir.Y + Location.Y, probe * dir.Z + Location.Z);
                        XLevel.SingleLineCheck(out hit, this, end, Location, TraceFlags.AllColliding, extent);
                        bHitSlopedWall = !(1f <= hit.Time || hit.Normal.Z < 0.01f || 0.7f <= hit.Normal.Z);
                        if (!bHitSlopedWall)
                        {
                            if (this is PlayerPawn)
                            {
                                var s2 = new Vector(Location.X, Location.Y, (Location.Z - CollisionHeight) + MaxStepHeight + 4f);
                                var e2 = new Vector(s2.X + dir.X * 100f, dir.Y * 100f + s2.Y, dir.Z * 100f + s2.Z);
                                XLevel.SingleLineCheck(out hit, this, e2, s2, TraceFlags.AllColliding, Vector.Zero);
                                bHitSlopedWall = !(1f <= hit.Time || hit.Normal.Z < 0.01f || 0.7f <= hit.Normal.Z);
                                if (!bHitSlopedWall)
                                {
                                    var d1 = new Vector(dir.X + dir.Y, dir.Y + dir.X * -1f, dir.Z).SafeNormal();
                                    XLevel.SingleLineCheck(out hit, this, new Vector(d1.X * 100f + s2.X, d1.Y * 100f + s2.Y, s2.Z + d1.Z * 100f), s2, TraceFlags.AllColliding, Vector.Zero);
                                    bHitSlopedWall = !(1f <= hit.Time || hit.Normal.Z < 0.01f || 0.7f <= hit.Normal.Z);
                                }
                                if (!bHitSlopedWall)
                                {
                                    var d2 = new Vector(dir.X + dir.Y * -1f, dir.X + dir.Y, dir.Z).SafeNormal();
                                    var m = new Vector(d2.X * 100f, d2.Y * 100f, d2.Z * 100f);
                                    XLevel.SingleLineCheck(out hit, this, new Vector(m.X + s2.X, m.Y + s2.Y, m.Z + s2.Z), s2, TraceFlags.AllColliding, Vector.Zero);
                                    bHitSlopedWall = !(1f <= hit.Time || hit.Normal.Z < 0.01f || 0.7f <= hit.Normal.Z);
                                }
                            }
                        }
                        else
                        {
                            var n = new Vector(hit.Normal.X, hit.Normal.Y, 0f).SafeNormal();
                            float dot = delta.Z * n.Z + delta.Y * n.Y + n.X * delta.X;
                            delta = new Vector(delta.X - dot * n.X, delta.Y - dot * n.Y, delta.Z - dot * n.Z);
                        }
                        XLevel.MoveActor(this, delta, Rotation, out hit);
                    }

                    if (hit.Time < 1f)
                    {
                        if (0.7f < hit.Normal.Z) floor = hit.Normal;
                        var desiredDir = delta.SafeNormal();
                        float k = 1f - hit.Time;
                        var rest = new Vector(k * delta.X, delta.Y * k, delta.Z * k);
                        stepUp(gravDir, desiredDir, rest, ref hit);
                        if (Physics == EPhysics.PHYS_Falling)
                        {
                            float desiredDist = UMath.Sqrt(subMove.Z * subMove.Z + subMove.Y * subMove.Y + subMove.X * subMove.X);
                            var moved = new Vector(Location.X - subLoc.X, Location.Y - subLoc.Y, Location.Z - subLoc.Z);
                            float actual = UMath.Sqrt(moved.X * moved.X + moved.Y * moved.Y);
                            float f = actual / desiredDist;
                            if (1f <= f) f = 1f;
                            remainingTime = (1f - f) * timeTick + remainingTime;
                            Falling();
                            if (Physics == EPhysics.PHYS_Falling)
                            {
                                if (remainingTime <= 0.01f) return;
                                physFalling(remainingTime, Iterations);
                                return;
                            }
                            if (Physics != EPhysics.PHYS_Flying) return;
                            Velocity = new Vector(0f, 0f, AirSpeed);
                            Acceleration = new Vector(0f, 0f, AccelRate);
                            if (remainingTime <= 0.01f) return;
                            physFlying(remainingTime, Iterations);
                            return;
                        }
                        if (Physics == EPhysics.PHYS_Projectile) return;
                    }
                    if (Physics == EPhysics.PHYS_Swimming) { startSwimming(Velocity, timeTick, remainingTime, Iterations); return; }
                }

                // Zero move: if the base is still 4.1..4.6 below the feet, skip the floor adjustment this pass.
                if (bZeroMove)
                {
                    var feet = new Vector(Location.X, Location.Y, Location.Z - CollisionHeight);
                    XLevel.SingleLineCheck(out var zh, this, new Vector(feet.X, feet.Y, feet.Z - 20f), feet, TraceFlags.AllColliding, Vector.Zero);
                    float zd = zh.Time * 20f;
                    if (Base == zh.Actor && zd <= 4.6f && 4.1f <= zd) continue;
                }

                // Drop to floor.
                XLevel.SingleLineCheck(out hit, this, new Vector(down.X + Location.X, down.Y + Location.Y, down.Z + Location.Z), Location, TraceFlags.AllColliding, extent);
                float floorDist = (MaxStepHeight + 2f) * hit.Time;
                bool snapUp = true;
                if (hit.Time < 1f)
                {
                    if (0.7f < hit.Normal.Z) floor = hit.Normal;
                    if (!(hit.Actor == Base && floorDist <= 2.4f))
                    {
                        XLevel.MoveActor(this, down, Rotation, out hit);
                        if (hit.Actor != Base) SetBase(hit.Actor, true);
                        if (Physics == EPhysics.PHYS_Swimming) { startSwimming(Velocity, timeTick, remainingTime, Iterations); return; }
                        snapUp = false;
                    }
                }
                if (snapUp && floorDist < 1.9f)
                {
                    var realNorm = hit.Normal;
                    XLevel.MoveActor(this, new Vector(0f, 0f, 2.1f - floorDist), Rotation, out hit);
                    hit.Time = 0f;
                    hit.Normal = realNorm;
                }

                if (!bMustJump)
                {
                    if (1f <= hit.Time || hit.Normal.Z < 0.7f)
                    {
                        if (bCanJump && !bCheckedFall && IsProbing("MayFall"))
                        {
                            bCheckedFall = true;
                            MayFall();
                        }
                        if (!bCanJump || bIsWalking)
                        {
                            Velocity = Vector.Zero;
                            Acceleration = Vector.Zero;
                            XLevel.FarMoveActor(this, OldLocation, false, false);
                            MoveTimer = -1f;
                            return;
                        }
                        // fall
                    }
                    else
                    {
                        if (hit.Normal.Z < 1f && hit.Normal.Z * zone.ZoneGroundFriction < 3.3f)
                        {
                            float f = zone.ZoneGroundFriction;
                            if (f <= 0.5f) f = 0.5f;
                            var g = zone.ZoneGravity;
                            var gd = new Vector(deltaTime * g.X, deltaTime * g.Y, deltaTime * g.Z);
                            float inv = 1f / (f + f);
                            var s1 = new Vector(inv * gd.X, inv * gd.Y, inv * gd.Z);
                            var slide = new Vector(s1.X * deltaTime, s1.Y * deltaTime, s1.Z * deltaTime);
                            var n = hit.Normal;
                            float dot = slide.Y * n.Y + slide.X * n.X + slide.Z * n.Z;
                            var sd = new Vector(slide.X - dot * n.X, slide.Y - dot * n.Y, slide.Z - dot * n.Z);
                            if (0f <= sd.Y * slide.Y + sd.Z * slide.Z + sd.X * slide.X) XLevel.MoveActor(this, sd, Rotation, out hit);
                            if (Physics == EPhysics.PHYS_Swimming) { startSwimming(Velocity, timeTick, remainingTime, Iterations); return; }
                        }
                        continue;
                    }
                }

                // Start falling (or a forced jump).
                if (hit.Time < 1f) bHitSlopedWall = true;
                {
                    float desiredDist = UMath.Sqrt(subMove.Z * subMove.Z + subMove.Y * subMove.Y + subMove.X * subMove.X);
                    var moved = new Vector(Location.X - subLoc.X, Location.Y - subLoc.Y, Location.Z - subLoc.Z);
                    float actual = UMath.Sqrt(moved.Y * moved.Y + moved.X * moved.X);
                    if (desiredDist == 0f) remainingTime = 0f;
                    else
                    {
                        float f = actual / desiredDist;
                        if (1f <= f) f = 1f;
                        remainingTime = (1f - f) * timeTick + remainingTime;
                    }
                }
                Velocity = new Vector(Velocity.X, Velocity.Y, 0f);
                Falling();
                if (Physics == EPhysics.PHYS_Walking) SetPhysics(EPhysics.PHYS_Falling);
                if (!bMustJump && Physics == EPhysics.PHYS_Falling)
                {
                    float vz = Velocity.Z;
                    if (!bJustTeleported && remainingTime < deltaTime)
                    {
                        float inv = 1f / (deltaTime - remainingTime);
                        var d = Location - OldLocation;
                        Velocity = new Vector(d.X * inv, inv * d.Y, inv * d.Z);
                    }
                    Velocity = new Vector(Velocity.X, Velocity.Y, vz);
                    if (remainingTime <= 0.01f) return;
                    physFalling(remainingTime, Iterations);
                    return;
                }
                var jd = new Vector(desiredMove.X * remainingTime, desiredMove.Y * remainingTime, desiredMove.Z * remainingTime);
                XLevel.MoveActor(this, jd, Rotation, out hit);
                remainingTime = 0f;
            }

            if (bJustTeleported) return;
            // Velocity = actual displacement / dt, projected on the floor plane keeping its speed (HP1).
            // x87 (53-bit): the reciprocal stays in a register; each component is rounded when stored.
            double invDt = 1.0 / deltaTime;
            var dl = new Vector(Location.X - OldLocation.X, Location.Y - OldLocation.Y, Location.Z - OldLocation.Z);
            Velocity = new Vector((float)(dl.X * invDt), (float)(invDt * dl.Y), (float)(invDt * dl.Z));
            float size = UMath.Sqrt(X87.Sq(Velocity.Z) + X87.Sq(Velocity.Y) + X87.Sq(Velocity.X));
            if (size <= 0f) return;
            if (floor.Z <= 0f) return;
            Velocity.Z = (float)(Velocity.Z - ((double)floor.X * Velocity.X + (double)floor.Z * Velocity.Z + (double)floor.Y * Velocity.Y) / floor.Z);
            float size2 = UMath.Sqrt(X87.Sq(Velocity.Z) + X87.Sq(Velocity.Y) + X87.Sq(Velocity.X));
            if (size2 <= 0f) return;
            // **uncertain**: the scale operand is hidden in the decompile; old size / new size keeps the speed.
            float scale = (float)((double)size / size2);
            Velocity = new Vector(Velocity.X * scale, Velocity.Y * scale, Velocity.Z * scale);
        }

        // ------------------------------------------------------------------------------------------------
        // stepUp (APawn::stepUp, Engine.dll!0xec370) and Mount (APawn::Mount, Engine.dll!0xebc90)

        /// <summary>
        /// Handles a blocked walking move: try Mount; else move up MaxStepHeight and forward; on a further hit either
        /// slide along a wall (|Normal.Z| ≥ 0.2 or little left) or step again; then step down by MaxStepHeight and slide
        /// down slopes steeper than Normal.Z 0.5. Players pushing a pushable Decoration slow by mass ratio.
        /// </summary>
        public void stepUp(Vector GravDir, Vector DesiredDir, Vector Delta, ref CheckResult Hit)
        {
            if (Mount(-GravDir, ref Hit)) return;
            float h = MaxStepHeight;
            var down = new Vector(GravDir.X * h, GravDir.Y * h, GravDir.Z * h);
            var up = new Vector(down.X * -1f, down.Y * -1f, down.Z * -1f);
            XLevel.MoveActor(this, up, Rotation, out Hit);
            XLevel.MoveActor(this, Delta, Rotation, out Hit);
            if (Hit.Time < 1f)
            {
                if (this is PlayerPawn && Hit.Actor is Decoration dec && dec.bPushable &&
                    DesiredDir.X * Hit.Normal.X + DesiredDir.Y * Hit.Normal.Y + DesiredDir.Z * Hit.Normal.Z < -0.9f)
                {
                    bJustTeleported = true;
                    float k = Mass / (dec.Mass + Mass);
                    Velocity = new Vector(k * Velocity.X, k * Velocity.Y, k * Velocity.Z);
                    processHitWall(Hit.Normal, Hit.Actor);
                    if (Physics == EPhysics.PHYS_Falling) return;
                }
                else
                {
                    float nz = Hit.Normal.Z; if (nz < 0f) nz = -nz;
                    if (0.2f <= nz || (Delta.X * Delta.X + Delta.Z * Delta.Z + Delta.Y * Delta.Y) * Hit.Time <= 144f)
                    {
                        processHitWall(Hit.Normal, Hit.Actor);
                        var oldNormal = Hit.Normal;
                        var n = Hit.Normal;
                        float dot = Delta.X * n.X + Delta.Z * n.Z + Delta.Y * n.Y;
                        float k = 1f - Hit.Time;
                        var nd = new Vector((Delta.X - dot * n.X) * k, (Delta.Y - dot * n.Y) * k, (Delta.Z - dot * n.Z) * k);
                        float check = nd.X * Delta.X + Delta.Z * nd.Z + Delta.Y * nd.Y;
                        Delta = nd;
                        if (0f <= check)
                        {
                            XLevel.MoveActor(this, Delta, Rotation, out Hit);
                            if (Hit.Time < 1f)
                            {
                                processHitWall(Hit.Normal, Hit.Actor);
                                if (Physics == EPhysics.PHYS_Falling) return;
                                TwoWallAdjust(DesiredDir, ref Delta, Hit.Normal, oldNormal, Hit.Time);
                                XLevel.MoveActor(this, Delta, Rotation, out Hit);
                            }
                        }
                    }
                    else
                    {
                        float k = 1f - Hit.Time;
                        stepUp(GravDir, DesiredDir, new Vector(k * Delta.X, Delta.Y * k, Delta.Z * k), ref Hit);
                        if (Physics == EPhysics.PHYS_Falling) return;
                    }
                }
            }
            // Step down.
            XLevel.MoveActor(this, down, Rotation, out Hit);
            if (Hit.Time < 1f && Hit.Normal.Z < 0.5f)
            {
                var n = Hit.Normal;
                float dot = down.X * n.X + down.Z * n.Z + down.Y * n.Y;
                float k = 1f - Hit.Time;
                var d = new Vector((down.X - dot * n.X) * k, (down.Y - dot * n.Y) * k, (down.Z - dot * n.Z) * k);
                if (0f <= d.X * down.X + down.Z * d.Z + down.Y * d.Y) XLevel.MoveActor(this, d, Rotation, out Hit);
            }
        }

        /// <summary>
        /// APawn::Mount (Engine.dll!0xebc90), KW ledge mounting: if MaxMountHeight &gt; 0, the wall is steep
        /// (-0.1 &lt; Normal.Z &lt; 0.7), the pawn faces it and the surface is mountable (PolyFlags 0x1000), probe for a ledge
        /// top within MaxMountHeight; if there is room, SetBase and send event Mount(Delta to the ledge top).
        /// **uncertain**: the probe line arguments are hidden in the decompile (reconstructed, ue1-physics.md §7).
        /// </summary>
        public bool Mount(Vector Dir, ref CheckResult Hit)
        {
            if (!(0f < MaxMountHeight)) return false;
            if (!(-0.1f < Hit.Normal.Z && Hit.Normal.Z < 0.7f)) return false;
            var x = Coords.FromRotation(Rotation).XAxis;
            if (!(x.X * Hit.Normal.X + x.Z * Hit.Normal.Z + x.Y * Hit.Normal.Y < 0f)) return false;
            // Surface lookup tolerance = the cylinder radius (extent X), see IsMountableSurface.
            if (!IsMountableSurface(Hit, GetCylinderExtent().X)) return false;
            // Horizontal direction into the wall.
            var into = new Vector(-Hit.Normal.X, -Hit.Normal.Y, 0f);
            float s = into.X * into.X + into.Y * into.Y;
            if (1e-08f <= s)
            {
                float inv = 1f / UMath.Sqrt(s);
                into = new Vector(into.X * inv, into.Y * inv, 0f);
            }
            float mh = MaxMountHeight;
            var ext = GetCylinderExtent();
            var top = new Vector(mh * Dir.X + Location.X, mh * Dir.Y + Location.Y, mh * Dir.Z + Location.Z);
            float reach = mh * Hit.Normal.Z + CollisionRadius + CollisionRadius;
            var downStart = new Vector(reach * into.X + top.X, into.Y * reach + top.Y, reach * 0f + top.Z);
            // Down to the point 2R in front at the current height: (End - h*Dir) - (h*N.z)*Dir2D.
            float hn = mh * Hit.Normal.Z;
            var downEnd = new Vector(downStart.X - mh * Dir.X - hn * into.X, downStart.Y - mh * Dir.Y - hn * into.Y, downStart.Z - mh * Dir.Z - hn * 0f);
            // The cylinder lands on the ledge top: Hit.Location is the pawn centre standing there.
            if (XLevel.SingleLineCheck(out var lh, this, downEnd, downStart, TraceFlags.World, ext)) return false;
            float minRise = Physics == EPhysics.PHYS_Falling ? 0f : MaxStepHeight;
            if (!(minRise <= lh.Location.Z - Location.Z)) return false;
            var dest = new Vector(lh.Location.X, lh.Location.Y, lh.Location.Z + 2f);
            // Room to rise straight up, then to move over onto the ledge.
            var riseTo = new Vector(Location.X, Location.Y, dest.Z);
            if (!XLevel.SingleLineCheck(out _, this, riseTo, Location, TraceFlags.World, ext)) return false;
            if (!XLevel.SingleLineCheck(out _, this, dest, riseTo, TraceFlags.World, ext)) return false;
            SetBase(Hit.Actor, true);
            Mount(new Vector(dest.X - Location.X, dest.Y - Location.Y, dest.Z - Location.Z));
            return true;
        }

        /// <summary>
        /// The hit BSP surface has PolyFlags bit 0x1000 (KW mountable flag). Engine.dll!0xfee90 (FCheckResult surface
        /// lookup) takes the surface of the polygon node that contains the hit, found in the hit node's coplanar chain by
        /// !0xfe8b0 (BspModel.HitNode) — not of the splitting node the line check reports (Item). K17 (2026-11-13): using
        /// Item's surface made ledges whose flagged polygon is a coplanar fragment unclimbable (Lev_Tut1b Flipendo
        /// challenge softlock; docs/reports/hp1-ledges.md). Mount passes a tolerance (a hit up to that far outside a polygon
        /// still counts; the first such node in the chain wins; none means no mount). The argument is hidden in the decompile
        /// (Mount computes the extent's components and their maximum just before the call); **uncertain**, taken as the
        /// cylinder radius (extent X = 15 for Harry): the original's mount traces need ≥ 12.5 (mount32: the hit is 12.5 outside
        /// its only node; mount64: 8 outside the flagged node, tolerance 0 falls back to the unflagged last node), and the
        /// Lev_Tut1 bean-channel window ledges (K9) need &lt; 17 (the wall node beside the flagged sill is 17 outside, and with
        /// the maximum, 42, it would win). HitNode works in world space; mover brushes (the original transforms the hit into the
        /// mover's local frame) keep Item's surface here (**uncertain**).
        /// </summary>
        public static Action<string> MountDebug;
        bool IsMountableSurface(CheckResult hit, float tolerance)
        {
            var m = hit.Primitive;
            if (m == null || hit.Item < 0 || hit.Item >= m.Nodes.Length) return false;
            int iSurf = m == XLevel.Model ? m.SurfOfNode(m.HitNode(hit.Item, hit.Location, hit.Normal, tolerance)) : m.Nodes[hit.Item].iSurf;
            MountDebug?.Invoke($"mount check at {hit.Location} N={hit.Normal} item={hit.Item} -> surf {iSurf}: " + (m == XLevel.Model ? m.DescribeChain(hit.Item, hit.Location, hit.Normal) : "mover"));
            return iSurf >= 0 && iSurf < m.SurfFlags.Length && (m.SurfFlags[iSurf] & 0x1000u) != 0;
        }

        // ------------------------------------------------------------------------------------------------
        // physicsRotation (APawn::physicsRotation, Engine.dll!0xe5630)

        /// <summary>
        /// Pawn rotation: sets bRotateToDesired, clears bFixedRotationDir; turns Yaw and Pitch toward DesiredRotation by
        /// round(RotationRate*dt); Roll banks with lateral acceleration (RotationRate.Roll &gt; 0) or relaxes to 0.
        /// </summary>
        public void physicsRotation(float deltaTime, Vector OldVelocity)
        {
            int pitch = Rotation.Pitch, yaw = Rotation.Yaw, roll = Rotation.Roll;
            int dYaw = UMath.Round(RotationRate.Yaw * deltaTime);
            if (XLevel != null && XLevel.IsKwV79)
            {
                // KW v79 (HP2 Engine.dll!0x103f2fe0): the flags are left alone; a fixed-direction pawn without
                // bRotateToDesired spins as an actor does (AActor::physicsRotation) — L22's challenge stars.
                if (!bRotateToDesired && bFixedRotationDir) { physicsRotation(deltaTime); return; }
            }
            else
            {
                bFixedRotationDir = false;
                bRotateToDesired = true;
            }
            if (DesiredRotation.Yaw != yaw) yaw = fixedTurn(yaw, DesiredRotation.Yaw, dYaw);
            if (DesiredRotation.Pitch != pitch)
            {
                int dPitch = UMath.Round(RotationRate.Pitch * deltaTime);
                pitch = fixedTurn(pitch, DesiredRotation.Pitch, dPitch);
            }
            if (RotationRate.Roll < 1) roll = 0;
            else
            {
                bool relax;
                float vx = 0, vy = 0, vz = 0;
                // x87: the squared sizes are summed in double (docs/specs/ue1-physics.md §1); turn_run_mouse f3681 runs at |V|² ≈ 40000.
                if (Physics == EPhysics.PHYS_Walking && (double)Velocity.Z * Velocity.Z + (double)Velocity.Y * Velocity.Y + (double)Velocity.X * Velocity.X < 40000.0) relax = true;
                else
                {
                    float inv = 1f / deltaTime;
                    vz = inv * (Velocity.Z - OldVelocity.Z);
                    vy = inv * (Velocity.Y - OldVelocity.Y);
                    vx = inv * (Velocity.X - OldVelocity.X);
                    relax = (double)vz * vz + (double)vy * vy + (double)vx * vx <= 10000.0;
                }
                if (relax)
                {
                    float t = deltaTime * 8f; if (1f <= t) t = 1f;
                    if (roll < 0x8000) roll = UMath.Round((1f - t) * roll);
                    else roll = UMath.Round((0x10000 - roll) * t + roll);
                }
                else
                {
                    float maxRoll = Physics == EPhysics.PHYS_Walking ? 4096f : 28000f;
                    var c = Coords.FromRotation(new Rotator(pitch, yaw, 0));
                    float side = vx * c.YAxis.X + vy * c.YAxis.Y + vz * c.YAxis.Z; // lateral acceleration
                    float f = (side * maxRoll) / AccelRate;
                    int target;
                    if (side <= 0f)
                    {
                        target = UMath.Round(f + 65536f);
                        int lim = 0x10000 - RotationRate.Roll;
                        if (target < lim) target = lim;
                    }
                    else
                    {
                        target = UMath.Round(f);
                        if (RotationRate.Roll < target) target = RotationRate.Roll;
                    }
                    int cur = Rotation.Roll & 0xffff;
                    if (target < 0x8001) { if (0x8000 < cur) cur -= 0x10000; }
                    else if (cur < 0x8000) cur += 0x10000;
                    float t = deltaTime * 5f; if (1f <= t) t = 1f;
                    roll = UMath.Round(target * t + (1f - t) * cur);
                }
            }
            var nr = new Rotator(pitch, yaw, roll);
            if (nr != Rotation) XLevel.MoveActor(this, Vector.Zero, nr, out _);
        }

        // ------------------------------------------------------------------------------------------------
        // Swimming / flying (minimal; not used by the M2 traces)

        /// <summary>APawn::startSwimming: switch to PHYS_Swimming and continue (**uncertain**: simplified).</summary>
        public void startSwimming(Vector OldVelocity, float timeTick, float remainingTime, int Iterations)
        {
            if (Physics != EPhysics.PHYS_Swimming) SetPhysics(EPhysics.PHYS_Swimming);
            if (0.01f < remainingTime) physSwimming(remainingTime, Iterations);
        }

        /// <summary>PHYS_Swimming (**uncertain**: UT-style simplified port).</summary>
        public void physSwimming(float deltaTime, int Iterations)
        {
            var accelDir = Acceleration.IsZero() ? Acceleration : Acceleration.SafeNormal();
            calcVelocity(accelDir, deltaTime, WaterSpeed, Region.Zone.ZoneFluidFriction, 1, 0, 1);
            moveSmooth(Velocity * deltaTime);
        }

        /// <summary>
        /// PHYS_Flying (APawn::physFlying, Engine.dll!0xf1080): calcVelocity with the zone's fluid friction (fluid, no
        /// brake, not buoyant); move by (Velocity + ZoneVelocity when it is a player or faster than 300) · dt; on a hit,
        /// a near-vertical wall (|N.Z| &lt; 0.2) met while moving roughly level steps up (stepUp, OldLocation.Z follows the
        /// step), anything else is processHitWall + a slide along the wall (only when it does not go backwards), then on a
        /// second hit processHitWall + TwoWallAdjust and a third move. Velocity = displacement / dt unless teleported.
        /// A world-colliding pawn in the outside zone (ZoneNumber 0) "flew out of the world" (FellOutOfWorld).
        /// </summary>
        public void physFlying(float deltaTime, int Iterations)
        {
            if (bCollideWorld && OutsideWorld())
            {
                FellOutOfWorld();   // **uncertain**: the original also tests a flag at Pawn+0x25c before it
                return;
            }
            var accelDir = Acceleration.IsZero() ? Acceleration : Acceleration.SafeNormal();
            var zone = Region.Zone;
            calcVelocity(accelDir, deltaTime, AirSpeed, zone.ZoneFluidFriction, 1, 0, 0);
            OldLocation = Location;
            bJustTeleported = false;
            var zv = this is PlayerPawn || 90000f < zone.ZoneVelocity.SizeSquared() ? zone.ZoneVelocity : Vector.Zero;
            var adjusted = (Velocity + zv) * deltaTime;
            XLevel.MoveActor(this, adjusted, Rotation, out var hit);
            if (hit.Time < 1f)
            {
                var gravDir = new Vector(0f, 0f, 0f < zone.ZoneGravity.Z ? 1f : -1f);
                var desiredDir = adjusted.SafeNormal();
                var velDir = Velocity.SafeNormal();
                float upDown = Vector.Dot(gravDir, velDir);
                if (Math.Abs(hit.Normal.Z) < 0.2f && upDown < 0.5f && upDown > -0.2f)
                {
                    float stepZ = Location.Z;
                    stepUp(gravDir, desiredDir, adjusted * (1f - hit.Time), ref hit);
                    OldLocation = new Vector(OldLocation.X, OldLocation.Y, Location.Z + (OldLocation.Z - stepZ));
                }
                else
                {
                    processHitWall(hit.Normal, hit.Actor);
                    var oldHitNormal = hit.Normal;
                    float d = Vector.Dot(adjusted, hit.Normal);
                    var delta = (adjusted - hit.Normal * d) * (1f - hit.Time);
                    if (Vector.Dot(delta, adjusted) >= 0f)
                    {
                        XLevel.MoveActor(this, delta, Rotation, out hit);
                        if (hit.Time < 1f)
                        {
                            processHitWall(hit.Normal, hit.Actor);
                            TwoWallAdjust(desiredDir, ref delta, hit.Normal, oldHitNormal, hit.Time);
                            XLevel.MoveActor(this, delta, Rotation, out hit);
                        }
                    }
                }
            }
            if (!bJustTeleported) Velocity = (Location - OldLocation) / deltaTime;
        }
    }
}
