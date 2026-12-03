using System;
using System.Collections.Generic;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>
    /// hp3content3: one UE2 Engine.ReachSpec of a map's navigation network (NavigationPoint.PathList; the editor's path
    /// build): from Start to End, Distance (the path cost), the largest collision cylinder that fits, the movement
    /// reachFlags (R_WALK 1, R_FLY 2, R_SWIM 4, R_JUMP 8, R_DOOR 16, R_SPECIAL 32, R_LADDER 64, R_PROSCRIBED 128,
    /// R_FORCED 256, R_PLAYERONLY 512), MaxLandingVelocity, bPruned, bForced. Map content (read by the level loader;
    /// nav points by object name, so a snapshot restore needs no relink).
    /// </summary>
    [Ue2]
    public sealed class Ue2ReachSpec
    {
        public Name Start, End;
        public int Distance, CollisionRadius, CollisionHeight, ReachFlags, MaxLandingVelocity;
        public byte bPruned;
        public bool bForced;

        /// <summary>UReachSpec::supports (HP3 Engine.dll!0x10333e80): the cylinder fits, every flag of the spec is in
        /// <paramref name="moveFlags"/>, and the landing speed is within <paramref name="maxFallSpeed"/> (or forced).</summary>
        public bool Supports(int radius, int height, int moveFlags, int maxFallSpeed)
            => radius <= CollisionRadius && height <= CollisionHeight && (ReachFlags & moveFlags) == ReachFlags
               && (MaxLandingVelocity <= maxFallSpeed || bForced);
    }

    public sealed partial class World
    {
        /// <summary>hp3content3: the UE2 navigation network — each navigation point's PathList by its object name (map
        /// content, not state).</summary>
        [NonSnapshot] public readonly Dictionary<Name, List<Ue2ReachSpec>> Ue2PathLists = new Dictionary<Name, List<Ue2ReachSpec>>();

        [NonSnapshot] readonly Dictionary<Name, NavigationPoint> _navByName = new Dictionary<Name, NavigationPoint>();

        /// <summary>The navigation point actor of this world named <paramref name="n"/> (cached; RelinkUe2Content clears
        /// the cache when a snapshot restore re-creates the actors).</summary>
        public NavigationPoint NavPointNamed(Name n)
        {
            if (_navByName.TryGetValue(n, out var a) && a != null && !a.bDeleteMe && ReferenceEquals(a.XLevel, this)) return a;
            a = null;
            foreach (var x in Actors) if (x is NavigationPoint np && !np.bDeleteMe && x.ObjectName == n) { a = np; break; }
            _navByName[n] = a;
            return a;
        }

        /// <summary>The PathList of <paramref name="nav"/> (empty when it has none).</summary>
        public IReadOnlyList<Ue2ReachSpec> PathListOf(NavigationPoint nav)
            => nav != null && Ue2PathLists.TryGetValue(nav.ObjectName, out var l) ? l : Array.Empty<Ue2ReachSpec>();
    }
}
