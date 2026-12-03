using System;
using System.Collections.Generic;
using HP.Sim.Engine;

namespace HP.Sim.Collision
{
    /// <summary>
    /// PERF round 2 (docs/milestones/PERF.md; not the original, performance): where an extent line check against a brush
    /// model can hit, as a box in the model's local space.
    ///
    /// The box line traversal (<see cref="BspModel"/> BoxCheck.LineRecurse, Engine.dll!0x12a130) reports a hit only after
    /// clipping the line against the leaf hull of some node (SetupHull: the planes at LeafHulls[iCollisionBound]), each
    /// plane pushed out by the extent (ClipLine: Push = |p.X·Ext.X| + |p.Y·Ext.Y| + |p.Z·Ext.Z|), and the hit needs part
    /// of the line inside every pushed plane. With owner coords (every mover) the leaf's bounding-box slabs are NOT
    /// applied, so a hull that is open on one side reaches arbitrarily far (H213 corridor pipes: hits 600 uu outside the
    /// model's BoundingBox — why a test against GetCollisionBoundingBox was wrong). Bevels only cut more away.
    ///
    /// So every hit lies in the union, over all nodes with a hull, of the polytope {x : p_i·x − W_i ≤ |p_i|·R} with
    /// R ≥ |Ext| (Push ≤ |p|·|Ext| by Cauchy–Schwarz, for any rotation of the plane). This class computes that union's
    /// AABB exactly (vertex enumeration, double precision) inside a ±<see cref="Far"/> box; when a vertex lies on that far
    /// box the region is unbounded and the model gets no box (always checked). The caller adds a margin and maps the box
    /// through the brush's rigid ToWorld. Zero-extent checks take another code path: <see cref="TryLocalSolidBox"/>.
    /// </summary>
    public static class BrushHullBounds
    {
        const double Far = 1.0e6;
        /// <summary>Hulls with more planes than this are not enumerated (the model gets no box).</summary>
        const int MaxHullPlanes = 40;

        /// <summary>
        /// The local AABB of every point an extent line check of reach <paramref name="r"/> (≥ |extent|) can hit; false when
        /// the region is unbounded (or too costly to bound): no box.
        /// </summary>
        public static bool TryLocalBox(BspModel m, double r, out Vector3d min, out Vector3d max)
        {
            min = new Vector3d(double.MaxValue, double.MaxValue, double.MaxValue);
            max = new Vector3d(double.MinValue, double.MinValue, double.MinValue);
            if (m.Nodes.Length == 0 || m.LeafHulls == null) return false;
            var seen = new HashSet<int>();
            var planes = new List<(double X, double Y, double Z, double W)>(MaxHullPlanes + 6);
            bool any = false;
            var lh = m.LeafHulls;
            foreach (var n in m.Nodes)
            {
                int ib = n.iCollisionBound;
                if (ib == -1 || !seen.Add(ib)) continue;
                planes.Clear();
                // The same planes as SetupHull (at most 64, -1 terminated, bit 30 = flipped).
                for (int k = 0; k < 64 && ib + k < lh.Length && lh[ib + k] != -1; k++)
                {
                    if (k >= MaxHullPlanes) return false;
                    int raw = lh[ib + k];
                    int iNode = raw & 0x3fffffff;
                    if (iNode < 0 || iNode >= m.Nodes.Length) return false;
                    var p = m.Nodes[iNode].Plane;
                    double px = p.X, py = p.Y, pz = p.Z, pw = p.W;
                    if ((raw & 0x40000000) != 0) { px = -px; py = -py; pz = -pz; pw = -pw; }
                    double len = Math.Sqrt(px * px + py * py + pz * pz);
                    if (!(len > 0) || double.IsNaN(pw) || double.IsInfinity(pw)) return false;
                    planes.Add((px, py, pz, pw + len * r));
                }
                // An empty hull never hits (T0 stays −1); otherwise the far box closes the region.
                if (planes.Count == 0) continue;
                planes.Add((1, 0, 0, Far)); planes.Add((-1, 0, 0, Far));
                planes.Add((0, 1, 0, Far)); planes.Add((0, -1, 0, Far));
                planes.Add((0, 0, 1, Far)); planes.Add((0, 0, -1, Far));
                if (!Enumerate(planes, ref min, ref max, ref any)) return false;
            }
            return any;
        }

        /// <summary>Path planes beyond this many (a deep tree) are not enumerated (the model gets no zero-extent box).</summary>
        const int MaxPathPlanes = 48;

        /// <summary>
        /// The zero-extent counterpart (UModel::LineCheck zero extent, Engine.dll!0x129170 → BspModel.LineCheckZero): a hit
        /// is the start of the part of the line that reaches a leaf whose "outside" flag is false, so it lies in that
        /// leaf's cell — the node half-spaces on the way down (back: dist ≤ 0.001, front: dist ≥ −0.001; taken here with
        /// 1 uu of slack). The flag of a leaf depends on the CSG flags of the nodes above it and the check's extra node
        /// flags; a leaf counts when ANY extra flags could leave it false. Bounded the same way as <see cref="TryLocalBox"/>.
        /// </summary>
        public static bool TryLocalSolidBox(BspModel m, out Vector3d min, out Vector3d max)
        {
            min = new Vector3d(double.MaxValue, double.MaxValue, double.MaxValue);
            max = new Vector3d(double.MinValue, double.MinValue, double.MinValue);
            if (m.Nodes.Length == 0) return false;   // LineCheck: an empty model always hits (at the start)
            var path = new List<(double X, double Y, double Z, double W)>(MaxPathPlanes + 6);
            bool any = false;
            if (!SolidCells(m, 0, !m.RootOutside, path, ref min, ref max, ref any, 0)) return false;
            return any;   // no solid cell at all: left to the full check (never hit; not worth a special case)
        }

        static bool SolidCells(BspModel m, int iNode, bool canBeInside, List<(double X, double Y, double Z, double W)> path,
            ref Vector3d min, ref Vector3d max, ref bool any, int depth)
        {
            if (iNode == -1)
            {
                if (!canBeInside) return true;
                var pl = new List<(double X, double Y, double Z, double W)>(path);
                pl.Add((1, 0, 0, Far)); pl.Add((-1, 0, 0, Far));
                pl.Add((0, 1, 0, Far)); pl.Add((0, -1, 0, Far));
                pl.Add((0, 0, 1, Far)); pl.Add((0, 0, -1, Far));
                return Enumerate(pl, ref min, ref max, ref any);
            }
            if (iNode < 0 || iNode >= m.Nodes.Length || path.Count >= MaxPathPlanes || depth > 4096) return false;
            ref readonly var n = ref m.Nodes[iNode];
            double px = n.Plane.X, py = n.Plane.Y, pz = n.Plane.Z, pw = n.Plane.W;
            double len = Math.Sqrt(px * px + py * py + pz * pz);
            if (!(len > 0) || double.IsNaN(pw) || double.IsInfinity(pw)) return false;
            const double Slack = 1.0;
            // IsCsg(n, extra) = NumVertices != 0 && ((extra | 0x21) & NodeFlags) == 0 (the inline variant masks extra):
            // it can be false for some extra flags when NumVertices == 0 or NodeFlags != 0, true when 0x21 is clear.
            bool csgCanBeFalse = n.NumVertices == 0 || n.NodeFlags != 0;
            bool csgCanBeTrue = n.NumVertices != 0 && (n.NodeFlags & 0x21) == 0;
            // Front: outside || csg.
            path.Add((-px, -py, -pz, -pw + Slack * len));
            bool ok = SolidCells(m, n.iFront, canBeInside && csgCanBeFalse, path, ref min, ref max, ref any, depth + 1);
            path.RemoveAt(path.Count - 1);
            if (!ok) return false;
            // Back: outside && !csg.
            path.Add((px, py, pz, pw + Slack * len));
            ok = SolidCells(m, n.iBack, canBeInside || csgCanBeTrue, path, ref min, ref max, ref any, depth + 1);
            path.RemoveAt(path.Count - 1);
            return ok;
        }

        /// <summary>Grows the box by the polytope's vertices; false when one lies on the far box (unbounded).</summary>
        static bool Enumerate(List<(double X, double Y, double Z, double W)> pl, ref Vector3d min, ref Vector3d max, ref bool any)
        {
            int n = pl.Count;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    for (int k = j + 1; k < n; k++)
                    {
                        var a = pl[i]; var b = pl[j]; var c = pl[k];
                        // Solve [a; b; c] x = (W) by Cramer's rule.
                        double c0x = b.Y * c.Z - b.Z * c.Y, c0y = b.Z * c.X - b.X * c.Z, c0z = b.X * c.Y - b.Y * c.X;
                        double det = a.X * c0x + a.Y * c0y + a.Z * c0z;
                        if (Math.Abs(det) < 1e-9) continue;
                        double c1x = c.Y * a.Z - c.Z * a.Y, c1y = c.Z * a.X - c.X * a.Z, c1z = c.X * a.Y - c.Y * a.X;
                        double c2x = a.Y * b.Z - a.Z * b.Y, c2y = a.Z * b.X - a.X * b.Z, c2z = a.X * b.Y - a.Y * b.X;
                        double x = (a.W * c0x + b.W * c1x + c.W * c2x) / det;
                        double y = (a.W * c0y + b.W * c1y + c.W * c2y) / det;
                        double z = (a.W * c0z + b.W * c1z + c.W * c2z) / det;
                        bool inside = true;
                        for (int q = 0; q < n && inside; q++)
                        {
                            var p = pl[q];
                            double tol = 1e-6 * (1.0 + Math.Abs(p.W));
                            if (p.X * x + p.Y * y + p.Z * z - p.W > tol) inside = false;
                        }
                        if (!inside) continue;
                        if (Math.Abs(x) >= Far * 0.999 || Math.Abs(y) >= Far * 0.999 || Math.Abs(z) >= Far * 0.999) return false;
                        any = true;
                        min = new Vector3d(Math.Min(min.X, x), Math.Min(min.Y, y), Math.Min(min.Z, z));
                        max = new Vector3d(Math.Max(max.X, x), Math.Max(max.Y, y), Math.Max(max.Z, z));
                    }
            return true;
        }

        public readonly struct Vector3d
        {
            public readonly double X, Y, Z;
            public Vector3d(double x, double y, double z) { X = x; Y = y; Z = z; }
        }
    }
}
