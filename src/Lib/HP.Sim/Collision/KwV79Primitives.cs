using System;
using HP.Sim.Collision;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>
    /// H2.1: the KnowWonder v79 (HP2) collision primitives that HP1's Engine.dll lacks (docs/specs/hp2-engine-diff.md §2).
    /// HP2 AActor::GetPrimitive (Engine.dll!0x815e0) picks by CollideType: CT_Shape with a mesh/brush → that primitive;
    /// CT_OrientedCylinder → UOrientedCylinder, CT_Box → UBox, CT_AlignedOvalCylinder → UAlignedOvalCylinder,
    /// CT_OrientedOvalCylinder → UOrientedOvalCylinder, else the plain cylinder (UPrimitive). HP1 maps keep treating
    /// CT_OrientedCylinder as the aligned cylinder (HP1 has no UOrientedCylinder), so the oriented cylinder is v79 only.
    /// <para>
    /// Oval cylinders: X semi-axis = CollisionWidth, Y semi-axis = CollisionRadius, half height = CollisionHeight
    /// (UAlignedOvalCylinder::GetCollisionBoundingBox !0x1084c0). Point and line checks (!0x1085e0, !0x108850) scale X
    /// by s = Radius / Width so the ellipse becomes the cylinder of radius Radius, run UPrimitive's cylinder check with
    /// the actor's Location.X scaled and CollisionWidth (the KW cylinder's vertical offset) temporarily 0, then divide
    /// the hit's Location.X and Normal.X by s and renormalise the normal (when its squared size ≥ 1e-8). Radius or Width
    /// below 0.0001 → no collision. The oriented variants (!0x107a40/!0x107e90 cylinder, !0x108fe0/!0x109430 oval)
    /// move the query into the actor's rotated frame around Location (ToLocal; the extent box becomes the half size of
    /// its local AABB), call the aligned check, and rotate the hit back.
    /// **uncertain**: float evaluation order of the oriented transforms follows HP.Sim's UBox port, not line by line.
    /// </para>
    /// </summary>
    public sealed partial class World
    {
        /// <summary>CollideType 4 / 5 (HP2's ECollideType additions).</summary>
        public static bool IsOval(Actor a) => a.CollideType == ECollideType.CT_AlignedOvalCylinder || a.CollideType == ECollideType.CT_OrientedOvalCylinder;

        /// <summary>A v79 primitive this file handles (ovals always; the oriented cylinder only in a v79 world).</summary>
        static bool IsKwPrimitive(Actor a) =>
            IsOval(a) || (a.CollideType == ECollideType.CT_OrientedCylinder && a.XLevel != null && a.XLevel.IsKwV79);

        static bool IsOriented(Actor a) => a.CollideType == ECollideType.CT_OrientedCylinder || a.CollideType == ECollideType.CT_OrientedOvalCylinder;

        /// <summary>Point check through the v79 primitive; true = free.</summary>
        static bool KwPointCheck(Actor a, ref CheckResult r, Vector p, Vector extent)
        {
            if (!IsOriented(a)) return AlignedPointCheck(a, ref r, p, extent);
            var c = Coords.FromRotation(a.Rotation);
            var lp = a.Location + LocalOf(p - a.Location, c);
            var le = LocalExtent(extent, c);
            if (AlignedPointCheck(a, ref r, lp, le)) return true;
            r.Location = a.Location + WorldOf(r.Location - a.Location, c);
            r.Normal = WorldOf(r.Normal, c);
            return false;
        }

        /// <summary>Line check through the v79 primitive; true = free.</summary>
        static bool KwLineCheck(Actor a, ref CheckResult r, Vector end, Vector start, Vector extent)
        {
            if (!IsOriented(a)) return AlignedLineCheck(a, ref r, end, start, extent);
            var c = Coords.FromRotation(a.Rotation);
            var le = a.Location + LocalOf(end - a.Location, c);
            var ls = a.Location + LocalOf(start - a.Location, c);
            var lx = LocalExtent(extent, c);
            if (AlignedLineCheck(a, ref r, le, ls, lx)) return true;
            r.Location = a.Location + WorldOf(r.Location - a.Location, c);
            r.Normal = WorldOf(r.Normal, c);
            return false;
        }

        static bool AlignedPointCheck(Actor a, ref CheckResult r, Vector p, Vector extent)
        {
            if (!IsOval(a)) return CylinderPointCheck(a, ref r, p, extent);
            if (!(a.CollisionRadius >= 0.0001f && a.CollisionWidth >= 0.0001f)) return true;
            float s = a.CollisionRadius / a.CollisionWidth;
            var loc = a.Location; float w = a.CollisionWidth;
            a.CollisionWidth = 0f;
            a.Location.X = s * a.Location.X;
            bool free;
            try { free = CylinderPointCheck(a, ref r, new Vector(p.X * s, p.Y, p.Z), new Vector(extent.X * s, extent.Y, extent.Z)); }
            finally { a.Location = loc; a.CollisionWidth = w; }
            if (!free) UnscaleHit(ref r, s);
            return free;
        }

        static bool AlignedLineCheck(Actor a, ref CheckResult r, Vector end, Vector start, Vector extent)
        {
            if (!IsOval(a)) return CylinderLineCheck(a, ref r, end, start, extent);
            if (!(a.CollisionRadius >= 0.0001f && a.CollisionWidth >= 0.0001f)) return true;
            float s = a.CollisionRadius / a.CollisionWidth;
            var loc = a.Location; float w = a.CollisionWidth;
            a.CollisionWidth = 0f;
            a.Location.X = s * a.Location.X;
            bool free;
            try
            {
                free = CylinderLineCheck(a, ref r, new Vector(end.X * s, end.Y, end.Z), new Vector(start.X * s, start.Y, start.Z),
                                         new Vector(extent.X * s, extent.Y, extent.Z));
            }
            finally { a.Location = loc; a.CollisionWidth = w; }
            if (!free) UnscaleHit(ref r, s);
            return free;
        }

        static void UnscaleHit(ref CheckResult r, float s)
        {
            r.Location.X = r.Location.X / s;
            r.Normal.X = r.Normal.X / s;
            float n2 = r.Normal.Z * r.Normal.Z + r.Normal.Y * r.Normal.Y + r.Normal.X * r.Normal.X;
            if (1e-08f <= n2)
            {
                double k = 1.0 / Math.Sqrt(n2);
                r.Normal = new Vector((float)(k * r.Normal.X), (float)(k * r.Normal.Y), (float)(k * r.Normal.Z));
            }
        }

        static Vector LocalOf(Vector d, Coords c) => new Vector(Vector.Dot(d, c.XAxis), Vector.Dot(d, c.YAxis), Vector.Dot(d, c.ZAxis));
        static Vector WorldOf(Vector l, Coords c) => c.XAxis * l.X + c.YAxis * l.Y + c.ZAxis * l.Z;
        static Vector LocalExtent(Vector e, Coords c) => new Vector(
            Math.Abs(c.XAxis.X) * e.X + Math.Abs(c.XAxis.Y) * e.Y + Math.Abs(c.XAxis.Z) * e.Z,
            Math.Abs(c.YAxis.X) * e.X + Math.Abs(c.YAxis.Y) * e.Y + Math.Abs(c.YAxis.Z) * e.Z,
            Math.Abs(c.ZAxis.X) * e.X + Math.Abs(c.ZAxis.Y) * e.Y + Math.Abs(c.ZAxis.Z) * e.Z);

        /// <summary>
        /// World bounding box of a v79 primitive: aligned oval ±(Width, Radius, Height) around Location (no KW vertical
        /// offset); oriented ones: the AABB of the local box's eight corners through ToWorld (rotation, Location)
        /// (UOrientedOvalCylinder::GetCollisionBoundingBox !0x108cc0; UOrientedCylinder !0x107480 alike with ±(R, R, H)).
        /// </summary>
        internal static void KwBoundingBox(Actor a, out Vector min, out Vector max)
        {
            float ex = IsOval(a) ? a.CollisionWidth : a.CollisionRadius, ey = a.CollisionRadius, ez = a.CollisionHeight;
            if (!IsOriented(a))
            {
                min = new Vector(a.Location.X - ex, a.Location.Y - ey, a.Location.Z - ez);
                max = new Vector(a.Location.X + ex, a.Location.Y + ey, a.Location.Z + ez);
                return;
            }
            var rc = Coords.FromRotation(a.Rotation);
            min = max = default;
            for (int i = 0; i < 8; i++)
            {
                // the oriented (non-oval) cylinder keeps the KW vertical CollisionWidth offset in its own frame
                float lx = (i & 1) == 0 ? -ex : ex, ly = (i & 2) == 0 ? -ey : ey, lz = ((i & 4) == 0 ? -ez : ez) + (IsOval(a) ? 0f : a.CollisionWidth);
                var p = rc.XAxis * lx + rc.YAxis * ly + rc.ZAxis * lz + a.Location;
                if (i == 0) { min = max = p; continue; }
                min = new Vector(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new Vector(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }
        }

        /// <summary>Bounding-sphere radius² of a v79 primitive around Location (broad phase).</summary>
        static double KwBoundRadius2(Actor a)
        {
            double ex = IsOval(a) ? a.CollisionWidth : a.CollisionRadius, ey = a.CollisionRadius, ez = a.CollisionHeight;
            return ex * ex + ey * ey + ez * ez;
        }
    }
}
