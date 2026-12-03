using HP.Sim.Collision;

namespace HP.Sim.Engine
{
    // hp3content3: the UE2 (KW-UE2, HP3) falling physics of non-pawn actors, ported from HP3 Engine.dll
    // (AActor::physFalling !0x104837c0, AActor::GetNetBuoyancy !0x1047c9a0). Runs instead of the UE1 physFalling in
    // worlds loaded from UE2 maps (World.IsUE2); HP1/HP2 never reach it. Actor offsets used to read the decompile:
    // Region.Zone +0xa8 (KillZ +0x40c, bSoftKillZ bit 1 of +0x414), Region.ZoneNumber +0xb0, PhysicsVolume +0x14c,
    // Location +0x150, Velocity +0x168, Acceleration +0x174, bit field +0x2ec (bIgnoreOutOfWorld 0x2000, bBounce 0x4000,
    // bJustTeleported 0x40000), CollisionHeight +0x2e4, Mass +0x30c, Buoyancy +0x310.
    public partial class Actor
    {
        /// <summary>
        /// UE2 AActor::physFalling: below the zone's KillZ (2500 lower in a soft kill zone) or outside the BSP (not
        /// bIgnoreOutOfWorld) → FellOutOfWorld. Sub-steps of at most 0.05 s (≤ 8 iterations): Velocity·(1 − net fluid
        /// friction·dt) + ½·dt·(the <b>physics volume's Gravity</b>·(1 − net buoyancy/Mass) + Acceleration), MoveActor by
        /// (Velocity + the volume's ZoneVelocity)·dt; a hit: bBounce → HitWall (two re-tries of the rest of the tick);
        /// else a floor (Normal.Z ≥ 0.7) lands with the rest of the time, a wall → processHitWall and a slide along it
        /// (halved when it goes up; a second hit lands on a floor or adjusts between the two walls; a ditch lands).
        /// Velocity from the displacement (2·new − old when falling faster), clamped to the volume's TerminalVelocity.
        /// Not ported: AActor::ShrinkCollision (0 for every actor; AProjectile's needs bSwitchToZeroCollision, which no
        /// HP3 class sets) and Decoration.numLandings (engine bookkeeping no HP3 script reads).
        /// </summary>
        [Ue2]
        public void Ue2PhysFallingActor(float deltaTime, int Iterations)
        {
            var zone = Region.Zone;
            if (zone != null)
            {
                float killZ = zone.bSoftKillZ ? zone.KillZ - 2500f : zone.KillZ;
                if (Location.Z < killZ) { FellOutOfWorld(); return; }
            }
            if (OutsideWorld() && !bIgnoreOutOfWorld) { FellOutOfWorld(); return; }

            var oldAccel = Acceleration;
            float remainingTime = deltaTime;
            int numBounces = 0;
            while (true)
            {
                if (remainingTime <= 0f || Iterations > 7) { Acceleration = oldAccel; return; }
                Iterations++;
                float timeTick;
                if (remainingTime <= 0.05f) timeTick = remainingTime;
                else { timeTick = remainingTime * 0.5f; if (0.05f < timeTick) timeTick = 0.05f; }
                var oldLocation = Location;
                remainingTime -= timeTick;
                bJustTeleported = false;
                var oldVel = Velocity;

                Ue2GetNetBuoyancy(out float netBuoyancy, out float netFluidFriction);
                var pv = Ue2PhysicsVolumeOrDefault();
                var g = pv != null ? pv.Gravity : new Vector(0f, 0f, -800f);
                // 1 − netBuoyancy/Mass; with no buoyancy written as 1 so a zero Mass gives 1 instead of NaN (same value
                // for any non-zero Mass).
                float bf = netBuoyancy == 0f ? 1f : 1f - netBuoyancy / Mass;
                float fr = 1f - netFluidFriction * timeTick;
                var a = Acceleration;
                Velocity = new Vector(oldVel.X * fr + (bf * g.X + a.X) * 0.5f * timeTick,
                                      oldVel.Y * fr + (bf * g.Y + a.Y) * 0.5f * timeTick,
                                      oldVel.Z * fr + (bf * g.Z + a.Z) * 0.5f * timeTick);
                var zv = pv != null ? pv.ZoneVelocity : Vector.Zero;
                var adjusted = new Vector((Velocity.X + zv.X) * timeTick, (Velocity.Y + zv.Y) * timeTick, (Velocity.Z + zv.Z) * timeTick);
                XLevel.MoveActor(this, adjusted, Rotation, out var hit);
                if (bDeleteMe) return;
                if (hit.Time < 1f)
                {
                    if (bBounce)
                    {
                        HitWall(hit.Normal, hit.Actor);
                        if (Physics == EPhysics.PHYS_None) return;
                        if (numBounces < 2) remainingTime = (1f - hit.Time) * timeTick + remainingTime;
                        numBounces++;
                    }
                    else
                    {
                        if (0.7f <= hit.Normal.Z)
                        {
                            remainingTime = (1f - hit.Time) * timeTick + remainingTime;
                            if (!bJustTeleported && 0.1f < hit.Time && 0.003f < hit.Time * timeTick)
                                Velocity = (Location - oldLocation) / (timeTick * hit.Time);
                            processLanded(hit.Normal, hit.Actor, remainingTime, Iterations);
                            return;
                        }
                        processHitWall(hit.Normal, hit.Actor);
                        var oldHitNormal = hit.Normal;
                        var n = hit.Normal;
                        float dot = n.X * adjusted.X + n.Y * adjusted.Y + n.Z * adjusted.Z;
                        float k = 1f - hit.Time;
                        var delta = new Vector((adjusted.X - n.X * dot) * k, (adjusted.Y - n.Y * dot) * k, (adjusted.Z - n.Z * dot) * k);
                        if (0f <= delta.X * adjusted.X + delta.Y * adjusted.Y + delta.Z * adjusted.Z)
                        {
                            if (0f < delta.Z) delta = delta * 0.5f;
                            XLevel.MoveActor(this, delta, Rotation, out hit);
                            if (hit.Time < 1f)
                            {
                                if (0.7f <= hit.Normal.Z) { processLanded(hit.Normal, hit.Actor, 0f, Iterations); return; }
                                processHitWall(hit.Normal, hit.Actor);
                                TwoWallAdjust(adjusted.SafeNormal(), ref delta, hit.Normal, oldHitNormal, hit.Time);
                                bool ditch = 0f < oldHitNormal.Z && 0f < hit.Normal.Z && delta.Z == 0f &&
                                             oldHitNormal.X * hit.Normal.X + oldHitNormal.Y * hit.Normal.Y + oldHitNormal.Z * hit.Normal.Z < 0f;
                                XLevel.MoveActor(this, delta, Rotation, out hit);
                                if (ditch || 0.7f <= hit.Normal.Z) { processLanded(hit.Normal, hit.Actor, 0f, Iterations); return; }
                            }
                        }
                        var moved = (Location - oldLocation) / timeTick;
                        oldVel = new Vector(moved.X, moved.Y, oldVel.Z);
                    }
                }
                if (!bBounce && !bJustTeleported)
                {
                    var pv2 = Ue2PhysicsVolumeOrDefault();
                    var zv2 = pv2 != null ? pv2.ZoneVelocity : Vector.Zero;
                    Velocity = (Location - oldLocation) / timeTick - zv2;
                    if (Velocity.Z < oldVel.Z || 0f <= oldVel.Z)
                        Velocity = new Vector(Velocity.X + Velocity.X - oldVel.X, Velocity.Y + Velocity.Y - oldVel.Y, Velocity.Z + Velocity.Z - oldVel.Z);
                    float term = pv2 != null ? pv2.TerminalVelocity : 2500f;
                    if (term * term < Velocity.SizeSquared()) Velocity = Velocity.SafeNormal() * term;
                }
            }
        }

        /// <summary>The actor's physics volume (AActor::SetZone keeps it), else the level's default one.</summary>
        [Ue2]
        PhysicsVolume Ue2PhysicsVolumeOrDefault() => PhysicsVolume ?? XLevel?.GetDefaultPhysicsVolume();

        /// <summary>
        /// AActor::GetNetBuoyancy: in a water volume Buoyancy and the volume's FluidFriction scaled by the submerged
        /// fraction (the original traces the volume's brush from the top of the cylinder down; **uncertain**: taken as
        /// fully submerged, as the pawn port); out of water 0, or half of both when the volume's gravity differs from the
        /// default volume's.
        /// </summary>
        [Ue2]
        public void Ue2GetNetBuoyancy(out float netBuoyancy, out float netFluidFriction)
        {
            netBuoyancy = 0f; netFluidFriction = 0f;
            var pv = PhysicsVolume;
            if (pv == null) return;
            if (pv.bWaterVolume)
            {
                netBuoyancy = Buoyancy;
                netFluidFriction = pv.FluidFriction;
                return;
            }
            var def = XLevel?.GetDefaultPhysicsVolume();
            if (def == null || pv.Gravity.Z == def.Gravity.Z) return;
            netBuoyancy = Buoyancy * 0.5f;
            netFluidFriction = pv.FluidFriction * 0.5f;
        }
    }
}
