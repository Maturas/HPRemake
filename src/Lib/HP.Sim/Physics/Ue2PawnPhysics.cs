using System;
using HP.Sim.Collision;

namespace HP.Sim.Engine
{
    // H3.1b: the UE2 (KW-UE2, HP3) pawn physics, ported from HP3 Engine.dll. Runs instead of the UE1 rules in worlds
    // loaded from UE2 maps (World.IsUE2); HP1/HP2 never reach it. Pawn offsets used to read the decompile:
    // Location +0x150, Velocity +0x168, Acceleration +0x174, PhysicsVolume +0x14c, Controller +0x3f8, bit field +0x408
    // (bCanJump 0x2000, bNoVelocityUpdate 0x8000000, bCanWalkOffLedges 0x10000000, bIsWalking|bIsCrouched 0x88),
    // GroundSpeed +0x470, AccelRate +0x480, AirControl +0x488, WalkingPct +0x48c, ConstantAcceleration +0x498,
    // fMinFloorZ +0x4a4, Floor +0x4c8, GroundFrictionOverride +0x638, bOverrideGroundFriction +0x63c, MaxStepHeight
    // +0x648; PhysicsVolume ZoneVelocity +0x474, Gravity +0x480, GroundFriction +0x48c, TerminalVelocity +0x490,
    // FluidFriction +0x4b0, bWaterVolume/bAffectAllActors bits 0x20/0x40 of +0x4cc. Not ported (UE1 stand-ins or none):
    // physSwimming/physFlying/physLadder/physSpider/physRootMotion/Karma, APawn::physicsRotation (Actor's rotation to
    // DesiredRotation is used), crouching, APawn::CheckForLedges (AI).
    public partial class Pawn
    {
        /// <summary>APawn::IsHumanControlled (!0x104709b0): the controller is a PlayerController.</summary>
        [Ue2] public bool IsHumanControlled() => Controller is PlayerController;

        /// <summary>
        /// Engine.Pawn.ModifyVelocity (event, empty in Pawn): UE2 calls it when the pawn probes it — APawn::calcVelocity
        /// (!0x10480710) before the speed limit with the velocity it started with, APawn::physFalling (!0x1048a930) after
        /// each sub-step's NewFallVelocity with the velocity before it. Game classes override (KW: KWPawn.ModifyVelocity,
        /// HGame.AviforPawn's flight path pull). hp3content4.
        /// </summary>
        [Ue2] protected internal virtual void Ue2ModifyVelocity(float DeltaTime, Vector OldVelocity) { }

        /// <summary>The ground friction the UE2 walking physics uses: the KW override, else the physics volume's.</summary>
        [Ue2]
        public float Ue2GroundFriction() => bOverrideGroundFriction ? GroundFrictionOverride : (PhysicsVolume != null ? PhysicsVolume.GroundFriction : 8f);

        Vector Ue2Gravity => PhysicsVolume != null ? PhysicsVolume.Gravity : new Vector(0f, 0f, -800f);
        Vector Ue2ZoneVelocity => PhysicsVolume != null ? PhysicsVolume.ZoneVelocity : Vector.Zero;

        /// <summary>
        /// APawn::performPhysics (!0x104892d0): KillZ (Region.Zone.KillZ; −2500 more for non-walking pawns in a soft
        /// kill zone) → FellOutOfWorld unless there is no controller and KillZType is KILLZ_Suicide; outside the BSP
        /// (bCollideWorld, zone 0, not bIgnoreOutOfWorld) → FellOutOfWorld; OldZ; startNewPhysics; bSimulateGravity;
        /// MoveTimer −= dt and (with a controller, not interpolating, when crawling, turning, rolling or player
        /// controlled) the rotation physics; OldAcceleration; AvgPhysicsTime; PendingTouch.
        /// </summary>
        [Ue2]
        public void Ue2PerformPhysics(float DeltaSeconds)
        {
            var zone = Region.Zone;
            if (zone != null)
            {
                float killZ = zone.bSoftKillZ && Physics != EPhysics.PHYS_Walking ? zone.KillZ - 2500f : zone.KillZ;
                if (Location.Z < killZ && (Controller != null || zone.KillZType != 2))
                {
                    FellOutOfWorld();
                    if (bDeleteMe) return;
                }
            }
            if (bCollideWorld && Region.ZoneNumber == 0 && XLevel.Model != null && !bIgnoreOutOfWorld)
            {
                FellOutOfWorld();
                return;
            }
            var oldVelocity = Velocity;
            OldZ = Location.Z;
            Ue2StartNewPhysics(DeltaSeconds, 0);
            bSimulateGravity = Physics == EPhysics.PHYS_Falling || Physics == EPhysics.PHYS_Walking;
            if (Controller != null)
            {
                Controller.MoveTimer -= DeltaSeconds;
                if (!bInterpolating && (bCrawler || Rotation != DesiredRotation || 0 < RotationRate.Roll || IsHumanControlled()))
                    Ue2PhysicsRotation(DeltaSeconds, oldVelocity);   // H3.2: APawn::physicsRotation (UE2)
            }
            OldAcceleration = ConstantAcceleration + Acceleration;
            AvgPhysicsTime = DeltaSeconds * 0.2f + AvgPhysicsTime * 0.8f;
            ProcessPendingTouch();
            // H3.3: APawn::UpdateMovementAnimation (Engine/Ue2PawnAnimation.cs) — UE2 runs it from the pawn's tick when
            // bPhysicsAnimUpdate; here after the physics of the same tick.
            if (!bDeleteMe) Ue2UpdateMovementAnimation(DeltaSeconds);
        }

        /// <summary>APawn::startNewPhysics (!0x10488370): dt ≥ 0.0003 and Iterations &lt; 8, by Physics.</summary>
        [Ue2]
        public void Ue2StartNewPhysics(float deltaTime, int Iterations)
        {
            if (!(0.0003f <= deltaTime) || Iterations >= 8) return;
            switch (Physics)
            {
                case EPhysics.PHYS_Walking: Ue2PhysWalking(deltaTime, Iterations); break;
                case EPhysics.PHYS_Falling: Ue2PhysFalling(deltaTime, Iterations); break;
                case EPhysics.PHYS_Swimming: physSwimming(deltaTime, Iterations); break;   // UE1 stand-in
                case EPhysics.PHYS_Flying: physFlying(deltaTime, Iterations); break;       // UE1 stand-in
                case EPhysics.PHYS_Spider: physFlying(deltaTime, Iterations); break;       // **not ported**: physSpider
                case EPhysics.PHYS_Projectile: physProjectile(deltaTime, Iterations); break;
                case EPhysics.PHYS_Rotating: break;
                case EPhysics.PHYS_Trailer: physTrailer(deltaTime); break;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // APawn::calcVelocity (!0x10480710)

        /// <summary>
        /// UE2 friction/acceleration (KW: ConstantAcceleration added, walking pawns' Z dropped, WalkingPct limits for
        /// walking/crouched pawns, optional AccelRate braking). Braking without acceleration: 0.03 s sub-steps of
        /// V −= 2V·0.03·friction averaged (bUseAccelRateForWalkingBrake: V −= AccelRate·V̂·dt instead); reversed or
        /// slower than 10 → stop. Accelerating: the total acceleration is clamped to AccelRate (× WalkingPct when walking
        /// or crouched), V −= (V − AccelDir·|V|)·dt·friction. Then V = V·(1 − bFluid·dt·friction) + accel·dt, maxSpeed
        /// × DesiredSpeed for AI, buoyancy, and the speed limit (× WalkingPct when walking/crouched).
        /// The accelerations are local: Acceleration itself is not changed.
        /// </summary>
        [Ue2]
        public void Ue2CalcVelocity(Vector AccelDir, float deltaTime, float maxSpeed, float friction, int bFluid, int bBrake, int bBuoyant)
        {
            bool slow = bIsWalking || bIsCrouched;
            var entryVelocity = Velocity;
            float velSize = Velocity.Size();
            var total = ConstantAcceleration + Acceleration;
            if (Physics == EPhysics.PHYS_Walking) total.Z = 0f;
            if (bBrake != 0 && total.IsZero())
            {
                var oldVel = Velocity;
                if (!bUseAccelRateForWalkingBrake)
                {
                    var sum = Vector.Zero;
                    float remaining = deltaTime;
                    float tx, ty, tz;
                    while (true)
                    {
                        tz = Velocity.Z + Velocity.Z; ty = Velocity.Y + Velocity.Y; tx = Velocity.X + Velocity.X;
                        if (remaining <= 0.03f) break;
                        Velocity = new Vector(Velocity.X - tx * 0.03f * friction, Velocity.Y - ty * 0.03f * friction, Velocity.Z - tz * 0.03f * friction);
                        if (0f < oldVel.X * Velocity.X + oldVel.Z * Velocity.Z + oldVel.Y * Velocity.Y)
                            sum += new Vector(Velocity.X * 0.03f, Velocity.Y * 0.03f, Velocity.Z * 0.03f) / deltaTime;
                        remaining -= 0.03f;
                    }
                    Velocity = new Vector(Velocity.X - tx * remaining * friction, Velocity.Y - ty * remaining * friction, Velocity.Z - tz * remaining * friction);
                    if (0f < oldVel.X * Velocity.X + oldVel.Z * Velocity.Z + oldVel.Y * Velocity.Y)
                        sum += new Vector(remaining * Velocity.X, remaining * Velocity.Y, remaining * Velocity.Z) / deltaTime;
                    Velocity = sum;
                    if (!(0f <= oldVel.X * Velocity.X + oldVel.Z * Velocity.Z + oldVel.Y * Velocity.Y) || Velocity.SizeSquared() < 100f)
                        Velocity = Vector.Zero;
                }
                else if (0f < velSize)
                {
                    var n = Velocity / velSize;
                    Velocity = new Vector(Velocity.X - AccelRate * n.X * deltaTime, Velocity.Y - AccelRate * n.Y * deltaTime, Velocity.Z - AccelRate * n.Z * deltaTime);
                    if (oldVel.X * Velocity.X + oldVel.Z * Velocity.Z + oldVel.Y * Velocity.Y < 0f) Velocity = Vector.Zero;
                }
            }
            else
            {
                if (!slow)
                {
                    if (AccelRate * AccelRate < total.SizeSquared()) total = new Vector(AccelDir.X * AccelRate, AccelDir.Y * AccelRate, AccelDir.Z * AccelRate);
                }
                else if (AccelRate * AccelRate * WalkingPct * WalkingPct < total.SizeSquared())
                    total = new Vector(AccelDir.X * AccelRate * WalkingPct, AccelDir.Y * AccelRate * WalkingPct, AccelRate * AccelDir.Z * WalkingPct);
                Velocity = new Vector(
                    Velocity.X - (Velocity.X - AccelDir.X * velSize) * deltaTime * friction,
                    Velocity.Y - (Velocity.Y - AccelDir.Y * velSize) * deltaTime * friction,
                    Velocity.Z - (Velocity.Z - AccelDir.Z * velSize) * deltaTime * friction);
            }
            float k = 1f - bFluid * deltaTime * friction;
            Velocity = new Vector(k * Velocity.X + total.X * deltaTime, k * Velocity.Y + total.Y * deltaTime, total.Z * deltaTime + k * Velocity.Z);
            if (!IsHumanControlled()) maxSpeed *= DesiredSpeed;
            if (bBuoyant != 0)
            {
                var g = Ue2Gravity;
                float b = 1f - Buoyancy / Mass;
                Velocity = new Vector(deltaTime * g.X * b + Velocity.X, deltaTime * g.Y * b + Velocity.Y, deltaTime * g.Z * b + Velocity.Z);
            }
            Ue2ModifyVelocity(deltaTime, entryVelocity);   // eventModifyVelocity when probed (!0x10480710, before the limit)
            if (slow && WalkingPct * WalkingPct * maxSpeed * maxSpeed < Velocity.SizeSquared())
            {
                float s = maxSpeed * WalkingPct;
                Velocity = Velocity.SafeNormal() * s;
                return;
            }
            if (Velocity.SizeSquared() <= maxSpeed * maxSpeed) return;
            Velocity = Velocity.SafeNormal() * maxSpeed;
        }

        // ------------------------------------------------------------------------------------------------
        // APawn::physWalking (!0x10486910)

        /// <summary>
        /// UE2 ground movement. Without a controller nothing happens (the original returns at once). Velocity.Z and
        /// Acceleration.Z = 0 (NaNs cleared); calcVelocity on (Acceleration + ConstantAcceleration) with the ground
        /// friction (KW override); ZoneVelocity·25·dt added for player-controlled pawns, strong zone velocities or
        /// bAffectAllActors volumes. Sub-steps of ≤ 0.05 s (≤ 8 iterations): MoveActor; a hit → stepUp (and a pawn that
        /// began falling hands the rest of the time to startNewPhysics). Floor: (KW) a pawn whose feet are inside
        /// geometry is lifted out first (zero-extent trace to the feet; on a hit a (R, R, 2) box trace and a move up
        /// by (1 − t)·CollisionHeight + 2); then the cylinder trace down MaxStepHeight + 2: a steep floor met while moving
        /// into it slides the pawn down by the step height along the slope; a floor within 2.4 of the same base is kept
        /// (lifted to 2.15 when closer than 1.9); else the pawn moves down onto it (SetBase). No walkable floor
        /// (Normal.Z &lt; fMinFloorZ): MayFall, then either back to the old location (cannot jump, or walking/crouched
        /// without bCanWalkOffLedges) or falling. A walkable slope with Normal.Z·friction &lt; 3.3 slides. At the end
        /// Velocity = displacement / dt (unless teleported or bNoVelocityUpdate), Z = 0.
        /// </summary>
        [Ue2]
        public void Ue2PhysWalking(float deltaTime, int Iterations)
        {
            if (Controller == null) return;
            Velocity.Z = 0f;
            Acceleration.Z = 0f;
            if (IsNaN(Acceleration)) { Acceleration = Vector.Zero; }
            if (IsNaN(Velocity)) { Velocity = Vector.Zero; }
            if (IsNaN(ConstantAcceleration)) ConstantAcceleration = Vector.Zero;
            var accel = new Vector(ConstantAcceleration.X + Acceleration.X, ConstantAcceleration.Y + Acceleration.Y, 0f);
            var accelDir = accel.IsZero() ? accel : accel.SafeNormal();
            Ue2CalcVelocity(accelDir, deltaTime, GroundSpeed, Ue2GroundFriction(), 0, 1, 0);
            var desiredMove = Velocity;
            var zv = Ue2ZoneVelocity;
            float zv2 = zv.SizeSquared();
            if (0f < zv2 && (IsHumanControlled() || 10000f < zv2 || (PhysicsVolume != null && PhysicsVolume.bAffectAllActors)))
                desiredMove = new Vector(zv.X * 25f * deltaTime + desiredMove.X, desiredMove.Y + zv.Y * 25f * deltaTime, zv.Z * 25f * deltaTime + desiredMove.Z);
            desiredMove.Z = 0f;
            var gravDir = new Vector(0f, 0f, Ue2Gravity.Z <= 0f ? -1f : 1f);
            float stepPlus2 = MaxStepHeight + 2f;
            var down = new Vector(stepPlus2 * 0f, stepPlus2 * 0f, gravDir.Z * stepPlus2);
            var oldLocation = Location;
            var oldFloor = Floor;
            var oldBase = Base;
            var hit = CheckResult.NoHit;
            bJustTeleported = false;
            bool bCheckedFall = false, bMustJump = false;
            float remainingTime = deltaTime;
            float timeTick = 0f;
            Vector delta = Vector.Zero, subLoc = Location;

            while (true)
            {
                if (remainingTime <= 0f || Iterations > 7 || Controller == null)
                {
                    if (!bJustTeleported && !bNoVelocityUpdate) Velocity = (Location - oldLocation) / deltaTime;
                    Velocity.Z = 0f;
                    bNoVelocityUpdate = false;
                    return;
                }
                Iterations++;
                if (remainingTime <= 0.05f) timeTick = remainingTime;
                else { timeTick = remainingTime * 0.5f; if (0.05f < timeTick) timeTick = 0.05f; }
                remainingTime -= timeTick;
                subLoc = Location;
                delta = new Vector(desiredMove.X * timeTick, desiredMove.Y * timeTick, timeTick * desiredMove.Z);
                if (delta.IsNearlyZero()) remainingTime = 0f;
                else
                {
                    if (Controller != null && Controller.WantsLedgeCheck())
                    {
                        // APawn::CheckForLedges: **not ported** (AI ledge probing; WantsLedgeCheck is false here).
                        if (Controller.MoveTimer == -1f) remainingTime = 0f;
                    }
                    XLevel.MoveActor(this, delta, Rotation, out hit);
                    if (hit.Time < 1f)
                    {
                        var desiredDir = delta.SafeNormal();
                        float desiredDist = delta.Size();
                        Ue2StepUp(gravDir, desiredDir, delta * (1f - hit.Time), ref hit);
                        if (Physics == EPhysics.PHYS_Falling)
                        {
                            float actual = (Location - subLoc).Size2D() / desiredDist;
                            if (1f < actual) actual = 1f;
                            remainingTime = (1f - actual) * timeTick + remainingTime;
                            Falling();
                            if (Physics == EPhysics.PHYS_Flying)
                            {
                                Velocity = new Vector(0f, 0f, AirSpeed);
                                Acceleration = new Vector(0f, 0f, AccelRate);
                            }
                            Ue2StartNewPhysics(remainingTime, Iterations);
                            return;
                        }
                    }
                    if (Physics == EPhysics.PHYS_Swimming) return;   // **not ported**: startSwimming
                }

                // Drop to floor. KW: lift a pawn whose feet are inside geometry.
                var feet = new Vector(Location.X, Location.Y, Location.Z - CollisionHeight);
                XLevel.SingleLineCheck(out hit, this, feet, Location, TraceFlags.AllBlocking, Vector.Zero);
                if (hit.Time < 1f)
                {
                    XLevel.SingleLineCheck(out hit, this, feet, Location, TraceFlags.AllBlocking, new Vector(CollisionRadius, CollisionRadius, 2f));
                    XLevel.MoveActor(this, new Vector(0f, 0f, (1f - hit.Time) * CollisionHeight + 2f), Rotation, out hit);
                }
                XLevel.SingleLineCheck(out hit, this, new Vector(down.X + Location.X, down.Y + Location.Y, down.Z + Location.Z), Location, TraceFlags.AllBlocking, GetCylinderExtent());
                float floorDist = (MaxStepHeight + 2f) * hit.Time;
                Floor = hit.Normal;
                if (hit.Normal.Z < fMinFloorZ && !delta.IsNearlyZero() && (delta.X * hit.Normal.X + delta.Y * hit.Normal.Y + delta.Z * hit.Normal.Z) < 0f)
                {
                    // Slide down the steep slope by the step height (−(Up − N·(Up·N))).
                    var n = hit.Normal;
                    float f = MaxStepHeight * n.Z + (n.Y + n.X) * 0f;
                    var slide = new Vector(n.X * f, n.Y * f, (MaxStepHeight - n.Z * f) * -1f);
                    XLevel.MoveActor(this, slide, Rotation, out hit);
                    if (hit.Actor != Base && Physics == EPhysics.PHYS_Walking) Ue2SetBase(hit.Actor, hit.Normal);
                }
                else if (1f <= hit.Time || (hit.Actor == Base && floorDist <= 2.4f))
                {
                    if (floorDist < 1.9f)
                    {
                        var realNorm = hit.Normal;
                        XLevel.MoveActor(this, new Vector(0f, 0f, 2.15f - floorDist), Rotation, out hit);
                        hit.Time = 0f;
                        hit.Normal = realNorm;
                    }
                }
                else
                {
                    XLevel.MoveActor(this, down, Rotation, out hit);
                    if (hit.Actor != Base && Physics == EPhysics.PHYS_Walking) Ue2SetBase(hit.Actor, hit.Normal);
                }
                if (Physics == EPhysics.PHYS_Swimming) return;   // **not ported**: startSwimming

                if (!bMustJump)
                {
                    if (1f <= hit.Time || hit.Normal.Z < fMinFloorZ)
                    {
                        if (bCanJump && !bCheckedFall && Controller != null && Controller.IsProbing("MayFall")) Controller.MayFall();
                    }
                    else
                    {
                        float friction = Ue2GroundFriction();
                        if (hit.Normal.Z < 1f && friction * hit.Normal.Z < 3.3f)
                        {
                            // Slide down a slippery slope: (dt·Gravity / (2·max(0.5, friction)))·dt along the floor.
                            float fr = Math.Max(friction, 0.5f);
                            var g = Ue2Gravity * deltaTime / (fr + fr);
                            var slide = g * deltaTime;
                            var n = hit.Normal;
                            float dot = slide.X * n.X + n.Y * slide.Y + slide.Z * n.Z;
                            var d = new Vector(slide.X - n.X * dot, slide.Y - n.Y * dot, slide.Z - n.Z * dot);
                            delta = d;
                            if (0f <= d.Z * slide.Z + d.Y * slide.Y + d.X * slide.X) XLevel.MoveActor(this, d, Rotation, out hit);
                            if (Physics == EPhysics.PHYS_Swimming) return;
                        }
                        continue;
                    }
                }

                // No floor (or a forced jump).
                if (!bJustTeleported && !bMustJump && (!bCanJump || (!bCanWalkOffLedges && (bIsWalking || bIsCrouched))))
                {
                    Velocity = Vector.Zero;
                    Acceleration = Vector.Zero;
                    XLevel.FarMoveActor(this, oldLocation, false, false);
                    // The original re-bases only for some bases (flags 0x8000100 at +0x70 or bit 0x100 of +0x2c0 clear;
                    // names not recovered, **uncertain**): every old base here.
                    if (oldBase != null) Ue2SetBase(oldBase, oldFloor);
                    if (Controller != null) Controller.MoveTimer = -1f;
                    return;
                }
                {
                    float desiredDist = delta.Size();
                    float actualDist = (Location - subLoc).Size2D();
                    if (desiredDist == 0f) remainingTime = 0f;
                    else
                    {
                        float f = actualDist / desiredDist;
                        if (1f < f) f = 1f;
                        remainingTime = (1f - f) * timeTick + remainingTime;
                    }
                }
                Velocity.Z = 0f;
                Falling();
                if (Physics == EPhysics.PHYS_Walking) SetPhysicsUe2(EPhysics.PHYS_Falling, null, new Vector(0f, 0f, 1f));
                Ue2StartNewPhysics(remainingTime, Iterations);
                return;
            }
        }

        static bool IsNaN(Vector v) => float.IsNaN(v.X) || float.IsNaN(v.Y) || float.IsNaN(v.Z);

        // ------------------------------------------------------------------------------------------------
        // APawn::Mount (!0x10481090), H3.3 part 5

        /// <summary>Engine.Pawn.bUseStaticMeshSizeForMount (KW-UE2, +0x634 bit 0): mounting a StaticMeshActor reaches its
        /// box height instead of MaxMountHeight.</summary>
        [Ue2] public bool bUseStaticMeshSizeForMount;

        /// <summary>Engine.Pawn.bCanPickupInventory (UE2): Pickup.ValidTouch accepts this pawn (Pawn.CanPickupInventory).
        /// H3.3 part 5.</summary>
        [Ue2] public bool bCanPickupInventory;

        /// <summary>Engine.Pawn.bLumosOn / bLumosOff (KW-UE2): the hero's wand light is on / about to go out
        /// (HGame.LumosLight). H3.3 part 5.</summary>
        [Ue2] public bool bLumosOn, bLumosOff;

        /// <summary>
        /// UE2 event Mount(Delta, A) (KW, returns bool): the script's answer whether the pawn starts mounting. Overridden
        /// by the game layer (kwGame.KWPawn); the engine pawn does not mount.
        /// </summary>
        [Ue2] public virtual bool Ue2MountEvent(Vector Delta, Actor A) => false;

        /// <summary>
        /// APawn::Mount (HP3 Engine.dll!0x10481090), KW-UE2 ledge mounting: MaxMountHeight &gt; 0 (+0x630), the wall is
        /// vertical (−0.1 &lt; Normal.Z &lt; 0.17 — HP1's limit was 0.7) and faced (Rotation.Vector · Normal &lt; 0); unlike
        /// KW-UE1 there is <b>no</b> mountable-surface flag test (the script decides: bIsMountable / MountVolume). The probe
        /// is HP1's (<see cref="Mount(Vector, ref CheckResult)"/>): down from MaxMountHeight·Dir + (2R + h·N.Z) into the
        /// wall onto the ledge top, the rise at least MaxStepHeight (0 when falling, Physics 2), then room straight up and
        /// over; on success eventMount(Delta to the ledge top + 2, Hit.Actor) — its return value is the result.
        /// The decompile repeats the probe once when the first attempt fails (the trace arguments are hidden): the first
        /// attempt traces the world, the second all blocking actors (<b>uncertain</b>). bUseStaticMeshSizeForMount (box
        /// extent Z + a pawn field) is not ported (no HP3 class sets it).
        /// </summary>
        [Ue2]
        public bool Ue2Mount(Vector Dir, ref CheckResult Hit)
        {
            if (!(0f < MaxMountHeight)) return false;
            if (!(-0.1f < Hit.Normal.Z && Hit.Normal.Z < 0.17f)) return false;
            var f = Rotation.Vector();
            if (0f <= f.X * Hit.Normal.X + f.Y * Hit.Normal.Y + f.Z * Hit.Normal.Z) return false;
            var into = new Vector(-Hit.Normal.X, -Hit.Normal.Y, 0f);
            float s = into.X * into.X + into.Y * into.Y;
            if (1e-08f <= s) { float inv = 1f / UMath.Sqrt(s); into = new Vector(into.X * inv, into.Y * inv, 0f); }
            float mh = MaxMountHeight;
            var ext = GetCylinderExtent();
            var top = new Vector(mh * Dir.X + Location.X, mh * Dir.Y + Location.Y, mh * Dir.Z + Location.Z);
            float hn = mh * Hit.Normal.Z;
            float reach = hn + CollisionRadius + CollisionRadius;
            var downStart = new Vector(reach * into.X + top.X, reach * into.Y + top.Y, top.Z);
            var downEnd = new Vector(downStart.X - mh * Dir.X - hn * into.X, downStart.Y - mh * Dir.Y - hn * into.Y, downStart.Z - mh * Dir.Z);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                uint flags = attempt == 0 ? TraceFlags.World : TraceFlags.AllBlocking;
                if (XLevel.SingleLineCheck(out var lh, this, downEnd, downStart, flags, ext)) continue;
                float minRise = Physics == EPhysics.PHYS_Falling ? 0f : MaxStepHeight;
                if (!(minRise <= lh.Location.Z - Location.Z)) continue;
                var dest = new Vector(lh.Location.X, lh.Location.Y, lh.Location.Z + 2f);
                var riseTo = new Vector(Location.X, Location.Y, dest.Z);
                if (!XLevel.SingleLineCheck(out _, this, riseTo, Location, flags, ext)) continue;
                if (!XLevel.SingleLineCheck(out _, this, dest, riseTo, flags, ext)) continue;
                return Ue2MountEvent(new Vector(dest.X - Location.X, dest.Y - Location.Y, dest.Z - Location.Z), Hit.Actor);
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------------
        // APawn::stepUp (!0x104816b0)

        /// <summary>
        /// UE2 step-up: Mount first (KW); a vertical wall (|N.Z| &lt; 0.08) or a walkable surface: up MaxStepHeight and
        /// forward; a steep slope: walking pawns do not move here, others move along it (Delta + (0,0,|Delta|·N.Z)).
        /// A further hit: a player pushing a pushable Decoration slows by the mass ratio (bNoVelocityUpdate); a vertical
        /// wall with more than 12 units left steps again (down first); otherwise processHitWall, slide along the wall
        /// (normal flattened), TwoWallAdjust on a second hit. Finally down MaxStepHeight.
        /// </summary>
        [Ue2]
        public void Ue2StepUp(Vector GravDir, Vector DesiredDir, Vector Delta, ref CheckResult Hit)
        {
            if (Ue2Mount(-GravDir, ref Hit)) return;   // KW-UE2 mount (APawn::Mount !0x10481090)
            var down = GravDir * MaxStepHeight;
            float nz = Math.Abs(Hit.Normal.Z);
            if (nz < 0.08f || fMinFloorZ <= Hit.Normal.Z)
            {
                XLevel.MoveActor(this, down * -1f, Rotation, out Hit);
                XLevel.MoveActor(this, Delta, Rotation, out Hit);
            }
            else if (Physics != EPhysics.PHYS_Walking)
            {
                float dist = Delta.Size();
                XLevel.MoveActor(this, new Vector(Delta.X, Delta.Y, dist * Hit.Normal.Z + Delta.Z), Rotation, out Hit);
            }
            if (Hit.Time < 1f)
            {
                if (IsHumanControlled() && Hit.Actor is Decoration dec && dec.bPushable
                    && DesiredDir.X * Hit.Normal.X + DesiredDir.Z * Hit.Normal.Z + DesiredDir.Y * Hit.Normal.Y < -0.9f)
                {
                    bNoVelocityUpdate = true;
                    float k = Mass / (dec.Mass + Mass);
                    Velocity = Velocity * k;
                    Ue2ProcessHitWall(Hit.Normal, dec);
                    if (Physics == EPhysics.PHYS_Falling) return;
                }
                else if (Math.Abs(Hit.Normal.Z) < 0.08f && 144f < Delta.SizeSquared() * Hit.Time)
                {
                    XLevel.MoveActor(this, down, Rotation, out Hit);
                    Ue2StepUp(GravDir, DesiredDir, Delta * (1f - Hit.Time), ref Hit);
                    return;
                }
                Ue2ProcessHitWall(Hit.Normal, Hit.Actor);
                if (Physics == EPhysics.PHYS_Falling) return;
                var n = new Vector(Hit.Normal.X, Hit.Normal.Y, 0f).SafeNormal();
                Hit.Normal = n;
                var oldHitNormal = n;
                float dot = Delta.X * n.X + Delta.Z * n.Z + Delta.Y * n.Y;
                float k2 = 1f - Hit.Time;
                var nd = new Vector((Delta.X - dot * n.X) * k2, (Delta.Y - dot * n.Y) * k2, (Delta.Z - dot * n.Z) * k2);
                if (0f <= nd.X * Delta.X + nd.Z * Delta.Z + nd.Y * Delta.Y)
                {
                    XLevel.MoveActor(this, nd, Rotation, out Hit);
                    if (Hit.Time < 1f)
                    {
                        Ue2ProcessHitWall(Hit.Normal, Hit.Actor);
                        if (Physics == EPhysics.PHYS_Falling) return;
                        TwoWallAdjust(DesiredDir, ref nd, Hit.Normal, oldHitNormal, Hit.Time);
                        XLevel.MoveActor(this, nd, Rotation, out Hit);
                    }
                }
            }
            XLevel.MoveActor(this, down, Rotation, out Hit);
        }

        // ------------------------------------------------------------------------------------------------
        // APawn::physFalling (!0x1048a930)

        /// <summary>
        /// UE2 falling. Air control: with AirControl &gt; 0.05 a cylinder trace along the air-control move (blocked →
        /// 0.05); horizontal acceleration limited to AccelRate·AirControl (boosted below 10 uu/s; above GroundSpeed with
        /// little air control: 1 and the horizontal speed is capped at its current value). Sub-steps (≤ 0.05 s, ≤ 8):
        /// NewFallVelocity (½ of (gravity + acceleration + ConstantAcceleration)·(1 − buoyancy)·dt, fluid friction),
        /// jump apex notification, MoveActor by (Velocity + ZoneVelocity)·dt; a walkable hit lands (processLanded with
        /// the rest of the time); else Mount, processHitWall, slide along the wall (a second walkable hit lands; two
        /// opposite floors = a ditch, lands too). Velocity from the displacement (Verlet: 2·new − old when falling
        /// faster), clamped to TerminalVelocity. Acceleration is restored at the end.
        /// </summary>
        [Ue2]
        public void Ue2PhysFalling(float deltaTime, int Iterations)
        {
            var realAccel = Acceleration;
            Acceleration.Z = 0f;
            float tickAirControl = AirControl;
            var hit = CheckResult.NoHit;
            if (0.05f < tickAirControl)
            {
                var n = Acceleration.SafeNormal();
                float tx = (tickAirControl * AccelRate * n.X + Velocity.X) * deltaTime;
                float ty = (tickAirControl * AccelRate * n.Y + Velocity.Y) * deltaTime;
                XLevel.SingleLineCheck(out hit, this, new Vector(tx + Location.X, ty + Location.Y, Location.Z), Location, TraceFlags.AllBlocking,
                    new Vector(CollisionRadius, CollisionRadius, CollisionHeight));
                if (hit.Actor != null) tickAirControl = 0.05f;
            }
            float maxAccel = tickAirControl * AccelRate;
            float speed2D = new Vector(Velocity.X, Velocity.Y, 0f).Size2D();
            float maxSpeed2D = 0f;
            if (speed2D < 10f && 0f < tickAirControl) maxAccel = (10f - speed2D) / deltaTime + maxAccel;
            else if (GroundSpeed <= speed2D)
            {
                if (tickAirControl <= 0.05f) maxAccel = 1f;
                else maxSpeed2D = speed2D;
            }
            if (maxAccel * maxAccel < Acceleration.SizeSquared()) Acceleration = Acceleration.SafeNormal() * maxAccel;

            float remainingTime = deltaTime;
            while (true)
            {
                if (remainingTime <= 0f || Iterations > 7) { Acceleration = realAccel; return; }
                Iterations++;
                float timeTick;
                if (remainingTime <= 0.05f) timeTick = remainingTime;
                else { timeTick = remainingTime * 0.5f; if (0.05f < timeTick) timeTick = 0.05f; }
                remainingTime -= timeTick;
                var oldLocation = Location;
                bJustTeleported = false;
                var oldVelocity = Velocity;
                var g = Ue2Gravity;
                Velocity = NewFallVelocityUe2(Velocity, new Vector(Acceleration.X + g.X + ConstantAcceleration.X, Acceleration.Y + g.Y + ConstantAcceleration.Y, g.Z + Acceleration.Z + ConstantAcceleration.Z), timeTick);
                Ue2ModifyVelocity(timeTick, oldVelocity);   // eventModifyVelocity when probed (!0x1048a930)
                if (Controller != null && Controller.bNotifyApex && Velocity.Z <= 0f)
                {
                    bJustTeleported = true;
                    Controller.bNotifyApex = false;
                    Controller.NotifyJumpApex();
                    Controller.bJumpOverWall = false;
                }
                if (maxSpeed2D != 0f)
                {
                    var h = new Vector(Velocity.X, Velocity.Y, 0f);
                    if (maxSpeed2D * maxSpeed2D < h.SizeSquared())
                    {
                        var hn = h.SafeNormal();
                        Velocity = new Vector(hn.X * maxSpeed2D, hn.Y * maxSpeed2D, Velocity.Z);
                    }
                }
                var zv = Ue2ZoneVelocity;
                var adjusted = new Vector((Velocity.X + zv.X) * timeTick, (Velocity.Y + zv.Y) * timeTick, (zv.Z + Velocity.Z) * timeTick);
                XLevel.MoveActor(this, adjusted, Rotation, out hit);
                if (bDeleteMe) return;
                if (Physics == EPhysics.PHYS_Swimming) return;   // **not ported**: startSwimming
                if (hit.Time < 1f)
                {
                    if (fMinFloorZ <= hit.Normal.Z)
                    {
                        remainingTime = (1f - hit.Time) * timeTick + remainingTime;
                        if (!bJustTeleported && 0.1f < hit.Time && 0.003f < hit.Time * timeTick)
                            Velocity = (Location - oldLocation) / timeTick;
                        Ue2ProcessLanded(hit.Normal, hit.Actor, remainingTime, Iterations);
                        return;
                    }
                    if (Ue2Mount(new Vector(0f, 0f, 1f), ref hit)) return;
                    if (realAccel.IsZero() && Controller is AIController)
                    {
                        // AI without acceleration: accelerate along the horizontal velocity (no wall notification).
                        var a = new Vector(Velocity.X, Velocity.Y, 0f).SafeNormal() * AccelRate;
                        Acceleration = a;
                        realAccel = a;
                    }
                    else Ue2ProcessHitWall(hit.Normal, hit.Actor);
                    var oldHitNormal = hit.Normal;
                    var n = hit.Normal;
                    float dot = n.X * adjusted.X + n.Y * adjusted.Y + adjusted.Z * n.Z;
                    float k = 1f - hit.Time;
                    var d = new Vector((adjusted.X - n.X * dot) * k, (adjusted.Y - n.Y * dot) * k, (adjusted.Z - n.Z * dot) * k);
                    if (0f <= d.X * adjusted.X + adjusted.Y * d.Y + adjusted.Z * d.Z)
                    {
                        XLevel.MoveActor(this, d, Rotation, out hit);
                        if (hit.Time < 1f)
                        {
                            if (fMinFloorZ <= hit.Normal.Z) { Ue2ProcessLanded(hit.Normal, hit.Actor, remainingTime, Iterations); return; }
                            Ue2ProcessHitWall(hit.Normal, hit.Actor);
                            TwoWallAdjust(adjusted.SafeNormal(), ref d, hit.Normal, oldHitNormal, hit.Time);
                            bool ditch = 0f < oldHitNormal.Z && 0f < hit.Normal.Z && d.Z == 0f
                                         && oldHitNormal.X * hit.Normal.X + oldHitNormal.Y * hit.Normal.Y + oldHitNormal.Z * hit.Normal.Z < 0f;
                            XLevel.MoveActor(this, d, Rotation, out hit);
                            if (ditch || fMinFloorZ <= hit.Normal.Z) { Ue2ProcessLanded(hit.Normal, hit.Actor, remainingTime, Iterations); return; }
                        }
                    }
                    var moved = (Location - oldLocation) / timeTick;
                    oldVelocity = new Vector(moved.X, moved.Y, oldVelocity.Z);
                }
                if (!bJustTeleported)
                {
                    var v = (Location - oldLocation) / timeTick - zv;
                    Velocity = v;
                    if (Velocity.Z < oldVelocity.Z || 0f <= oldVelocity.Z)
                        Velocity = new Vector(Velocity.X + Velocity.X - oldVelocity.X, Velocity.Y + Velocity.Y - oldVelocity.Y, Velocity.Z + Velocity.Z - oldVelocity.Z);
                    float term = PhysicsVolume != null ? PhysicsVolume.TerminalVelocity : 2500f;
                    if (term * term < Velocity.SizeSquared()) Velocity = Velocity.SafeNormal() * term;
                }
            }
        }

        /// <summary>
        /// APawn::NewFallVelocity (!0x22de thunk): V·(1 − FluidFriction·dt) + A·(1 − Buoyancy/Mass)·½·dt with the net
        /// buoyancy/fluid friction of AActor::GetNetBuoyancy (water volumes only: buoyancy and fluid friction scaled by the
        /// submerged fraction — **uncertain**: the depth trace is taken as fully submerged; out of water both 0, except
        /// half when the volume's gravity differs from the default volume's).
        /// </summary>
        [Ue2]
        public Vector NewFallVelocityUe2(Vector oldVelocity, Vector accel, float timeTick)
        {
            float netBuoyancy = 0f, netFluidFriction = 0f;
            var pv = PhysicsVolume;
            if (pv != null)
            {
                if (pv.bWaterVolume)
                {
                    netBuoyancy = Buoyancy;               // submerged fraction taken as 1 (**uncertain**)
                    netFluidFriction = pv.FluidFriction;
                }
                else
                {
                    var def = XLevel.GetDefaultPhysicsVolume();
                    if (def != null && pv.Gravity.Z != def.Gravity.Z)
                    {
                        netBuoyancy = Buoyancy * 0.5f;
                        netFluidFriction = pv.FluidFriction * 0.5f;
                    }
                }
            }
            float b = 1f - netBuoyancy / Mass;
            float fr = 1f - netFluidFriction * timeTick;
            return new Vector(oldVelocity.X * fr + accel.X * b * 0.5f * timeTick, oldVelocity.Y * fr + accel.Y * b * 0.5f * timeTick, oldVelocity.Z * fr + accel.Z * b * 0.5f * timeTick);
        }

        // ------------------------------------------------------------------------------------------------
        // APawn::processLanded (!0x104884a0), APawn::processHitWall (!0x104826d0)

        /// <summary>
        /// UE2 landing: if a (0.9 × cylinder) trace down by 0.2·CollisionHeight + 8 finds nothing (landed on an edge),
        /// FindSpot with 1.1 × the cylinder and, when it moves the pawn, FarMoveActor there and nudge the horizontal
        /// velocity by FRand·60 − 30 per axis; else Floor = HitNormal, NotifyLanded/Landed, Walking (Health &gt; 0, else
        /// None) on the hit actor, Acceleration normalised for walking pawns, then startNewPhysics with the rest.
        /// </summary>
        [Ue2]
        public void Ue2ProcessLanded(Vector HitNormal, Actor HitActor, float remainingTime, int Iterations)
        {
            var ext = GetCylinderExtent();
            XLevel.SingleLineCheck(out var hit, this, new Vector(Location.X, Location.Y, Location.Z - (CollisionHeight * 0.2f + 8f)), Location,
                TraceFlags.AllBlocking, ext * 0.9f);
            if (hit.Time == 1f)
            {
                var loc = Location;
                if (XLevel.FindSpot(ext * 1.1f, ref loc) && loc != Location)
                {
                    XLevel.FarMoveActor(this, loc, false, false);
                    Velocity.X = (FRand() * 60f - 30f) + Velocity.X;
                    Velocity.Y = (FRand() * 60f - 30f) + Velocity.Y;
                    return;
                }
            }
            Floor = HitNormal;
            if (Controller == null || !Controller.NotifyLanded(HitNormal)) Landed(HitNormal);
            if (Physics == EPhysics.PHYS_Falling) SetPhysicsUe2(0f < Health ? EPhysics.PHYS_Walking : EPhysics.PHYS_None, HitActor, HitNormal);
            if (Physics == EPhysics.PHYS_Walking) Acceleration = Acceleration.SafeNormal();
            Ue2StartNewPhysics(remainingTime, Iterations);
        }

        /// <summary>
        /// UE2 wall hit: nothing for no actor or a pawn; for a controlled pawn (not bDirectHitWall) with acceleration,
        /// unless the wall faces away from the controller's destination by more than MinHitWall: NotifyHitWall (true
        /// ends it), then for non-falling pawns AdjustFromWall (**not ported**: AI crouch-walk probing); then the HitWall
        /// event.
        /// </summary>
        [Ue2]
        public void Ue2ProcessHitWall(Vector HitNormal, Actor HitActor)
        {
            if (HitActor == null || HitActor is Pawn) return;
            if (!bDirectHitWall && Controller != null)
            {
                if (Acceleration.IsZero()) return;
                var dir = (Controller.Destination - Location).SafeNormal();
                var n = HitNormal;
                if (Physics == EPhysics.PHYS_Walking)
                {
                    n = new Vector(n.X, n.Y, 0f).SafeNormal();
                    dir = new Vector(dir.X, dir.Y, 0f).SafeNormal();
                }
                if (Controller.MinHitWall < dir.X * n.X + dir.Y * n.Y + dir.Z * n.Z) return;
                if (Controller.NotifyHitWall(n, HitActor)) return;
                if (Physics != EPhysics.PHYS_Falling) Controller.AdjustFromWall(n, HitActor);
            }
            HitWall(HitNormal, HitActor);
        }

        // ------------------------------------------------------------------------------------------------
        // AActor::setPhysics (!0x1047f6e0), APawn::SetBase (!0x103e5a40)

        /// <summary>
        /// UE2 setPhysics: Walking/None/Rotating/Spider (and RootMotion) find or take a base (NewFloor via SetBase with
        /// its normal), other modes drop the base; None/Rotating stop; the physics volume's PhysicsChangedFor.
        /// </summary>
        [Ue2]
        public void SetPhysicsUe2(EPhysics newPhysics, Actor NewFloor, Vector FloorNormal)
        {
            if (Physics == newPhysics) return;
            Physics = newPhysics;
            if (Physics == EPhysics.PHYS_Walking || Physics == EPhysics.PHYS_None || Physics == EPhysics.PHYS_Rotating || Physics == EPhysics.PHYS_Spider)
            {
                if (NewFloor == null) FindBase();
                else if (Base != NewFloor) Ue2SetBase(NewFloor, FloorNormal);
            }
            else if (Base != null) Ue2SetBase(null, new Vector(0f, 0f, 1f));
            if (Physics == EPhysics.PHYS_None || Physics == EPhysics.PHYS_Rotating)
            {
                Velocity = Vector.Zero;
                Acceleration = Vector.Zero;
            }
            PhysicsVolume?.PhysicsChangedFor(this);
        }

        /// <summary>APawn::SetBase: Floor = NewFloor, then AActor::SetBase (with notification).</summary>
        [Ue2]
        public void Ue2SetBase(Actor NewBase, Vector NewFloor)
        {
            Floor = NewFloor;
            SetBase(NewBase, true);
        }

        // ------------------------------------------------------------------------------------------------
        // Engine.Pawn script the engine layer calls (H3.2). HP.Sim does not declare these under their script names
        // (Pawn's UE1 port owns the class): the HP3 KW pawns override the Ue2* hooks with their script dispatchers
        // (HP.Game.HP3 Ported/kwGame/KWPawn.cs); the bodies here are Engine.Pawn's.

        /// <summary>The pawn's DefaultPlayerControllerClass (a KWPawn variable; KWGame.Login spawns it). HP.Sim pawns:
        /// Engine.PlayerController.</summary>
        [Ue2] public virtual Type Ue2DefaultPlayerControllerClass => typeof(PlayerController);

        /// <summary>Engine.Pawn.PossessedBy: Controller = C, owner, EyeHeight = BaseEyeHeight (view target, replication
        /// roles and ChangeAnimation: presentation, not ported).</summary>
        [Ue2] public virtual void Ue2PossessedBy(Controller C) => EnginePossessedBy(C);

        /// <summary>Engine.Pawn.PossessedBy (the body, for subclasses' Super calls).</summary>
        [Ue2]
        public void EnginePossessedBy(Controller C)
        {
            Controller = C;
            SetOwner(C);
            EyeHeight = BaseEyeHeight;
        }

        /// <summary>Engine.Pawn.UnPossessed: no owner, Controller = None.</summary>
        [Ue2] public virtual void Ue2UnPossessed() => EngineUnPossessed();

        /// <summary>Engine.Pawn.UnPossessed (the body).</summary>
        [Ue2]
        public void EngineUnPossessed()
        {
            SetOwner(null);
            Controller = null;
        }

        /// <summary>Engine.Pawn.SetWalking (event): bIsWalking (ChangeAnimation: presentation).</summary>
        [Ue2] public virtual void Ue2SetWalking(bool bNewIsWalking) { if (bNewIsWalking != bIsWalking) bIsWalking = bNewIsWalking; }

        /// <summary>Engine.Pawn.DoJump_Player: DoJump.</summary>
        [Ue2] public virtual bool Ue2DoJumpPlayer(bool bUpdating) => EngineDoJump(bUpdating);

        /// <summary>Engine.Pawn.CanDoubleJump (declared, no body: false).</summary>
        [Ue2] public virtual bool Ue2CanDoubleJump() => false;

        /// <summary>Engine.Pawn.DoDoubleJump (declared, no body).</summary>
        [Ue2] public virtual void Ue2DoDoubleJump(bool bUpdating) { }

        /// <summary>Engine.Pawn.CannotJumpNow: false.</summary>
        [Ue2] public virtual bool Ue2CannotJumpNow() => false;

        /// <summary>Engine.Pawn.ShouldCrouch: bWantsToCrouch (crouching itself is not ported).</summary>
        [Ue2] public virtual void Ue2ShouldCrouch(bool Crouch) { bWantsToCrouch = Crouch; }

        /// <summary>Engine.Pawn.CheckBob: view bob for first-person weapons (KW pawns have bWeaponBob false, so the
        /// script only resets WalkBob). **Not ported** beyond that reset.</summary>
        [Ue2] public virtual void Ue2CheckBob(float DeltaTime, Vector Y) { WalkBob = Vector.Zero; }

        /// <summary>Engine.Pawn.FaceRotation: walking/falling pawns keep zero pitch; SetRotation. (Ladder: not ported.)</summary>
        [Ue2]
        public virtual void Ue2FaceRotation(Rotator NewRotation, float DeltaTime)
        {
            if (Physics == EPhysics.PHYS_Walking || Physics == EPhysics.PHYS_Falling) NewRotation.Pitch = 0;
            SetRotation(NewRotation);
        }

        /// <summary>Engine.Pawn.PlayFalling (animation; KW pawns override it). H3.2.</summary>
        [Ue2] public virtual void Ue2PlayFalling() { }

        /// <summary>
        /// Engine.Pawn.DoJump: not crouched, walking/ladder/spider: Velocity = JumpZ·Floor (spider), Default.JumpZ when
        /// walking slowly (bIsWalking), else JumpZ; plus a moving base's Z velocity; falling; Controller.SetFall. Not
        /// ported: noise/inventory notifications (GameDifficulty, bCountJumps); the ladder case (no PHYS_Ladder in
        /// HP.Sim's EPhysics yet).
        /// </summary>
        [Ue2]
        public bool EngineDoJump(bool bUpdating)
        {
            if (bIsCrouched || bWantsToCrouch || !(Physics == EPhysics.PHYS_Walking || Physics == EPhysics.PHYS_Spider)) return false;
            if (Physics == EPhysics.PHYS_Spider) Velocity = Floor * JumpZ;
            else if (bIsWalking) Velocity.Z = DefaultFloat("JumpZ", JumpZ);
            else Velocity.Z = JumpZ;
            if (Base != null && !Base.bWorldGeometry) Velocity.Z += Base.Velocity.Z;
            SetPhysicsUe2(EPhysics.PHYS_Falling, null, new Vector(0f, 0f, 1f));
            Controller?.SetFall();
            return true;
        }

        static readonly System.Collections.Generic.Dictionary<(Type, string), float> _defaultFloats = new System.Collections.Generic.Dictionary<(Type, string), float>();

        /// <summary>
        /// <c>Default.X</c> for a float field of this actor's class: the C# default of the class (the generated
        /// constructors carry the original defaultproperties, docs/specs/sim-core.md §3). Cached per class. H3.2.
        /// </summary>
        [Ue2]
        public float DefaultFloat(string field, float fallback)
        {
            var key = (GetType(), field);
            lock (_defaultFloats)
            {
                if (_defaultFloats.TryGetValue(key, out var v)) return v;
                var f = GetType().GetField(field);
                v = f != null && f.FieldType == typeof(float) ? (float)f.GetValue(Activator.CreateInstance(GetType())) : fallback;
                _defaultFloats[key] = v;
                return v;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // APawn::physicsRotation (UE2, !0x1047fba0)

        /// <summary>
        /// APawn::physicsRotation (HP3 Engine.dll!0x1047fba0): bFixedRotationDir cleared; a human-controlled pawn takes
        /// bRotateToDesired and DesiredRotation (pitch, yaw; roll when bRollToDesired and not walking) from its
        /// controller (AI pawns: not ported — they keep their own DesiredRotation, turned by round(RotationRate.Yaw·dt));
        /// yaw and pitch turn toward DesiredRotation by fixedTurn (round(RotationRate·dt)) or, with bSmoothDesiredRot, by
        /// smoothTurn (RotationalAcceleration, current*Velocity, fRotationalTightness); walking/falling pawns aim at zero
        /// pitch; a controller with bRotateToDesired is turned with the pawn; roll: bRollToDesired → toward
        /// DesiredRotation.Roll, else the lean into turns from the change of velocity (max 1096 walking, 8096 falling,
        /// 28000 otherwise, smoothed by min(1, 8·dt); a walking pawn below 200 uu/s levels out), zero without a roll
        /// rate. The new rotation is set by MoveActor(0, NewRotation).
        /// Not ported: bCrawler (FindSlopeRotation), PHYS_Ladder's wall direction. **uncertain**: the rounding of the
        /// lean (FUN_105f8858 taken as appRound) and the levelling branch's exact form.
        /// </summary>
        [Ue2]
        public void Ue2PhysicsRotation(float deltaTime, Vector OldVelocity)
        {
            int pitch = Rotation.Pitch, yaw = Rotation.Yaw, roll = Rotation.Roll;
            bool walkingish = Physics == EPhysics.PHYS_Walking;   // UE2: Walking or Ladder (11, not in HP.Sim's enum)
            bFixedRotationDir = false;
            int yawRate;
            if (IsHumanControlled())
            {
                bRotateToDesired = Controller.bRotateToDesired;
                yawRate = UMath.Round(RotationRate.Yaw * deltaTime);
                if (bRotateToDesired)
                {
                    DesiredRotation.Pitch = Controller.DesiredRotation.Pitch;
                    DesiredRotation.Yaw = Controller.DesiredRotation.Yaw;
                    if (bRollToDesired && !walkingish) DesiredRotation.Roll = Controller.DesiredRotation.Roll;
                }
            }
            else yawRate = UMath.Round(RotationRate.Yaw * deltaTime);
            if (bRotateToDesired)
            {
                if (!bSmoothDesiredRot)
                {
                    if (DesiredRotation.Yaw != yaw) yaw = fixedTurn(yaw, DesiredRotation.Yaw, yawRate);
                    if (!bRollToDesired && (walkingish || Physics == EPhysics.PHYS_Falling)) DesiredRotation.Pitch = 0;
                    if (DesiredRotation.Pitch != pitch) pitch = fixedTurn(pitch, DesiredRotation.Pitch, UMath.Round(RotationRate.Pitch * deltaTime));
                    if (Controller != null && Controller.bRotateToDesired)
                    {
                        var cr = Controller.Rotation;
                        cr.Yaw = yaw;
                        cr.Pitch = fixedTurn(cr.Pitch, Controller.DesiredRotation.Pitch, UMath.Round(RotationRate.Pitch * deltaTime));
                        Controller.Rotation = cr;
                    }
                }
                else
                {
                    if (DesiredRotation.Yaw != yaw) yaw = smoothTurn(yaw, DesiredRotation.Yaw, RotationRate.Yaw, deltaTime, RotationalAcceleration.Yaw, ref currentYawVelocity);
                    if (!bRollToDesired && (walkingish || Physics == EPhysics.PHYS_Falling)) DesiredRotation.Pitch = 0;
                    if (DesiredRotation.Pitch != pitch) pitch = smoothTurn(pitch, DesiredRotation.Pitch, RotationRate.Pitch, deltaTime, RotationalAcceleration.Pitch, ref currentPitchVelocity);
                    if (Controller != null && Controller.bRotateToDesired)
                    {
                        var cr = Controller.Rotation;
                        cr.Yaw = yaw;
                        cr.Pitch = smoothTurn(pitch, Controller.DesiredRotation.Pitch, RotationRate.Pitch, deltaTime, RotationalAcceleration.Pitch, ref currentPitchVelocity);
                        Controller.Rotation = cr;
                    }
                }
            }
            if (!bRollToDesired)
            {
                if (RotationRate.Roll < 1) roll = 0;
                else
                {
                    roll &= 0xffff;
                    if (roll < 0x8000) { if (RotationRate.Roll < roll) roll = RotationRate.Roll; }
                    else if (roll < 0x10000 - RotationRate.Roll) roll = 0x10000 - RotationRate.Roll;
                    float smooth = Math.Min(1f, 8f * deltaTime);
                    int signedRoll = roll > 0x8000 ? roll - 0x10000 : roll;
                    if (Physics != EPhysics.PHYS_Walking || Velocity.SizeSquared() >= 40000f)
                    {
                        var realAccel = (Velocity - OldVelocity) / deltaTime;
                        if (realAccel.SizeSquared() > 10000f)
                        {
                            float maxRoll = Physics == EPhysics.PHYS_Walking ? 1096f : Physics == EPhysics.PHYS_Falling ? 8096f : 28000f;
                            var local = UScript.Unrot(realAccel, new Rotator(pitch, yaw, 0));
                            int newRoll = local.Y > 0f
                                ? Math.Min(RotationRate.Roll, UMath.Round(local.Y * maxRoll / AccelRate))
                                : Math.Max(0x10000 - RotationRate.Roll, UMath.Round(65536f + local.Y * maxRoll / AccelRate));
                            int cur = roll;
                            if (newRoll > 0x8000) { if (cur < 0x8000) cur += 0x10000; }
                            else if (cur > 0x8000) cur -= 0x10000;
                            roll = UMath.Round(newRoll * smooth + cur * (1f - smooth));
                        }
                        else roll = UMath.Round(signedRoll * (1f - smooth));
                    }
                    else roll = UMath.Round(signedRoll * (1f - smooth));
                }
            }
            else if (DesiredRotation.Roll != roll)
            {
                roll = bSmoothDesiredRot
                    ? smoothTurn(roll, DesiredRotation.Roll, RotationRate.Roll, deltaTime, RotationalAcceleration.Roll, ref currentRollVelocity)
                    : fixedTurn(roll, DesiredRotation.Roll, UMath.Round(RotationRate.Roll * deltaTime));
            }
            var nr = new Rotator(pitch, yaw, roll);
            if (nr != Rotation) XLevel.MoveActor(this, Vector.Zero, nr, out _);
        }
    }
}
