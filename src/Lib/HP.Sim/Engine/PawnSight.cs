using System;

namespace HP.Sim.Engine
{
    // Pawn sight natives (M4.2: Doxie1/FireCrab/gnomes use CanSee). Port of APawn::LineOfSightTo (Engine.dll!0xd9d50)
    // as decompiled; APawn::execCanSee (!0xd5ad0) is LineOfSightTo(Other, bShowSelf = 1).
    public partial class Pawn
    {
        /// <summary>Engine.Pawn.CanSee (native 533, APawn::execCanSee Engine.dll!0xd5ad0): LineOfSightTo(Other, 1).</summary>
        public bool CanSee(Actor Other) => LineOfSightTo(Other, true);

        /// <summary>
        /// APawn::LineOfSightTo (Engine.dll!0xd9d50). Without bShowSelf (the script's LineOfSightTo, or Other == Enemy):
        /// a distance cap (a PlayerPawn: (4000·min(1, (Visibility+16)·0.015))², 5000 and 2.5e7 for a player looker;
        /// else 9e6 / 1.6e7). With bShowSelf (CanSee; flips bLOSflag): SightRadius scaled by the other PlayerPawn's
        /// Visibility/128 (squared, capped 1.2e7 / 1.6e7 for players), the peripheral-vision stimulus
        /// ((dir·facing − PeripheralVision) ·0.8 or ·0.17, + 0.2) and the height term (|dz| / max(1, Skill + 1)).
        /// Then BSP line checks from the eye (Location + BaseEyeHeight): beyond 1000 uu (weighted) only the centre
        /// (a non-player looker gives up on a PlayerPawn with appFrand() &lt; 0.5, and without bLOSflag beyond half the
        /// range); closer the head (0.8·CollisionHeight), then within 500 uu two of four side points of a PlayerPawn.
        /// **uncertain**: the decompiled class test (`PrivateStaticClass`) is taken to be PlayerPawn; the side points are
        /// ranked by their own squared length as the decompile reads (not their distance to the eye).
        /// </summary>
        public bool LineOfSightTo(Actor Other, bool bShowSelf = false)
        {
            if (Other == null) return false;
            if (Other == Enemy) bShowSelf = false;
            else if (bShowSelf) bLOSflag = !bLOSflag;
            bool otherIsPlayerPawn = Other is PlayerPawn;
            float dx = Other.Location.X - Location.X, dy = Other.Location.Y - Location.Y, dz = Other.Location.Z - Location.Z;
            float distSq = dz * dz + dy * dy + dx * dx;
            float maxDistSq;
            float weighted;
            if (!bShowSelf)
            {
                if (!bIsPlayer)
                {
                    if (otherIsPlayerPawn)
                    {
                        float v = (((PlayerPawn)Other).Visibility + 16) * 0.015f;
                        if (1f <= v) v = 1f;
                        maxDistSq = v * 4000f * v * 4000f;
                        if (!(maxDistSq < 1.6e7f)) maxDistSq = 1.6e7f;
                    }
                    else maxDistSq = 9e6f;
                }
                else
                {
                    if (otherIsPlayerPawn)
                    {
                        float v = (((PlayerPawn)Other).Visibility + 16) * 0.015f;
                        if (1f <= v) v = 1f;
                        maxDistSq = v * 5000f * v * 5000f;
                        if (2.5e7f <= maxDistSq) maxDistSq = 2.5e7f;
                    }
                    else maxDistSq = 1.6e7f;
                }
                weighted = distSq;
                if (maxDistSq < distSq) return false;
            }
            else
            {
                if (otherIsPlayerPawn)
                {
                    float m = ((PlayerPawn)Other).Visibility * 0.0078125f;
                    if (1f <= m) m = 1f;
                    m = m * SightRadius;
                    m = m * m;
                    if (!bIsPlayer) { if (1.2e7f <= m) m = 1.2e7f; }
                    else if (1.6e7f <= m) m = 1.6e7f;
                    maxDistSq = m;
                }
                else maxDistSq = SightRadius * SightRadius;
                if (maxDistSq < distSq) return false;
                var sightDir = new Vector(dx, dy, dz).SafeNormal();
                var look = Coords.FromRotation(Rotation).XAxis;
                float stim = (look.Z * sightDir.Z + look.Y * sightDir.Y + look.X * sightDir.X) - PeripheralVision;
                Stimulus = stim;
                stim = stim <= 0f ? stim * 0.17f : stim * 0.8f;
                Stimulus = stim + 0.2f;
                if (Stimulus <= 0f) return false;
                float h = Math.Abs(Other.Location.Z - Location.Z);
                float f = Skill + 1f;
                if (f <= 1f) f = 1f;
                weighted = ((h / f) * (h / f) + distSq) / (Stimulus * Stimulus);
                if (maxDistSq < weighted) return false;
                Stimulus = 1f;
            }
            var eye = new Vector(Location.X, Location.Y, Location.Z + BaseEyeHeight);
            if (Other == Enemy)
            {
                if (FastTrace(Other.Location, eye) || FastTrace(Other.Location, Location))
                {
                    LastSeeingPos = Location;
                    LastSeenPos = Other.Location;
                    return true;
                }
                if (1e6f < weighted) return false;
            }
            else if (1e6f < weighted)
            {
                if (otherIsPlayerPawn)
                {
                    if (!bLOSflag && maxDistSq * 0.5f < weighted) return false;
                    if (!bIsPlayer && XLevel.Random.FRand() < 0.5f) return false;
                }
                return FastTrace(Other.Location, eye);
            }
            if (!bShowSelf || !bLOSflag)
            {
                var head = new Vector(Other.Location.X, Other.Location.Y, Other.CollisionHeight * 0.8f + Other.Location.Z);
                if (FastTrace(head, eye)) return true;
            }
            if (250000f < weighted) return false;
            if (!otherIsPlayerPawn) return false;
            float R = Other.CollisionRadius;
            var o = Other.Location;
            var pts = new[]
            {
                new Vector(o.X - R, o.Y + R, o.Z), new Vector(R + o.X, R + o.Y, o.Z),
                new Vector(o.X - R, o.Y - R, o.Z), new Vector(R + o.X, -R + o.Y, o.Z),
            };
            int nearest = 0, farthest = 0;
            float maxSq = pts[0].Z * pts[0].Z + pts[0].Y * pts[0].Y + pts[0].X * pts[0].X, minSq = maxSq;
            for (int i = 1; i < 4; i++)
            {
                float s = pts[i].Z * pts[i].Z + pts[i].Y * pts[i].Y + pts[i].X * pts[i].X;
                if (s <= maxSq) { if (s < minSq) { minSq = s; nearest = i; } }
                else { farthest = i; maxSq = s; }
            }
            bool flag = bLOSflag;
            for (int i = 0; i < 4; i++)
            {
                if (i == nearest || i == farthest) continue;
                if (!flag || !bShowSelf)
                {
                    flag = true;
                    if (FastTrace(pts[i], eye)) return true;
                }
                else flag = false;
            }
            return false;
        }
    }

    public partial class Actor
    {
        /// <summary>
        /// Engine.Actor.PlayerCanSeeMe (native 532, AActor::execPlayerCanSeeMe Engine.dll!0xd5b40): standalone, true when
        /// a local player (each viewport's PlayerPawn: here every possessed PlayerPawn, PlayerIndex &gt;= 0) passes
        /// <see cref="TestCanSeeMe"/>.
        /// </summary>
        public bool PlayerCanSeeMe()
        {
            var list = XLevel.Actors;
            for (int i = 0; i < list.Count; i++)
                if (list[i] is PlayerPawn p && !p.bDeleteMe && p.PlayerIndex >= 0 && TestCanSeeMe(p)) return true;
            return false;
        }

        /// <summary>
        /// AActor::TestCanSeeMe (Engine.dll!0xd5da0): the viewer's ViewTarget is this actor; or this actor is within
        /// sqrt((CollisionRadius + 3.6)·100000) of it, in front of its view (unless bBehindView: the squared distance along
        /// ViewRotation's X axis at least a quarter of the squared distance — the sign is lost, so behind counts too) and
        /// the viewer's LineOfSightTo(this, 0) holds.
        /// </summary>
        public bool TestCanSeeMe(PlayerPawn Viewer)
        {
            if (Viewer == null) return false;
            if (Viewer.ViewTarget == this) return true;
            float dx = Location.X - Viewer.Location.X, dy = Location.Y - Viewer.Location.Y, dz = Location.Z - Viewer.Location.Z;
            float distSq = dz * dz + dy * dy + dx * dx;
            if (!(distSq < (CollisionRadius + 3.6f) * 100000f)) return false;
            if (!Viewer.bBehindView)
            {
                var x = Coords.FromRotation(Viewer.ViewRotation).XAxis;
                float d = x.Z * dz + x.Y * dy + x.X * dx;
                if (d * d < distSq * 0.25f) return false;
            }
            return Viewer.LineOfSightTo(this, false);
        }
    }
}
