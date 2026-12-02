using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    public partial class baseHarry
    {
        /// <summary>
        /// Engine.PlayerPawn.CameraToWorld with HarryPotter.Harry.PlayerCalcView (the view is the ViewTarget's location
        /// and rotation, else Harry's location and ViewRotation): camera-relative c (X, Y in −1..1, Z the distance) to
        /// world: w = (c.Z, c.X·u, c.Y·u) with u = c.Z·tan(FovAngle·π/360), turned by the view rotation, plus the view
        /// location. Used by pickups flying into the camera (FireSeeds, the defeated doxie, M4.2).
        /// </summary>
        public Vector CameraToWorld(Vector c)
        {
            float unproj = c.Z * (float)Math.Tan(FovAngle * 3.1415926535897932 / 360.0);
            var w = new Vector(c.Z, c.X * unproj, c.Y * unproj);
            Vector CamLoc = Location;
            Rotator CamRot = ViewRotation;
            if (ViewTarget != null)
            {
                CamLoc = ViewTarget.Location;
                CamRot = ViewTarget.Rotation;
            }
            return Rot(w, CamRot) + CamLoc;
        }

        /// <summary>
        /// Not the original (co-op, M4.2 §5 owner decision "one shared bag"): the Harry whose seed count the fire-seed
        /// triggers, Hagrid and the HUD read — player 1's (the first player baseHarry). Seeds picked up by any Harry are
        /// added to it.
        /// </summary>
        public baseHarry SeedBagOwner()
        {
            foreach (var h in AllActors<baseHarry>()) if (h.bIsPlayer) return h;
            return this;
        }
    }
}
