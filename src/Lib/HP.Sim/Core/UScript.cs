
namespace HP.Sim
{
    /// <summary>
    /// UnrealScript Core.Object natives shared by the HP1 and HP2 hand ports (moved from HP.Game.HP1 in H2.2;
    /// HP.Game.HP1.UScript forwards here), with the float behaviour of the HP1 natives
    /// (each native stores a float result; within one native the x87 keeps double intermediates,
    /// docs/specs/ue1-physics.md §1).
    /// </summary>
    public static class UScript
    {
        /// <summary>Core.Object.Normal (native 226, execNormal → FVector::SafeNormal).</summary>
        public static Vector Normal(Vector a) => a.SafeNormal();

        /// <summary>
        /// <c>a.Location</c> where <paramref name="a"/> may be None: UnrealScript logs "Accessed None" and the
        /// expression reads a zero vector.
        /// </summary>
        public static Vector LocationOf(Engine.Actor a) => a != null ? a.Location : Vector.Zero;

        /// <summary>Core.Object.VSize (native 225, FVector::Size).</summary>
        public static float VSize(Vector a) => a.Size();

        /// <summary>Core.Object.VSize2D (KW script function: A.Z = 0; return VSize(A)).</summary>
        public static float VSize2D(Vector a) { a.Z = 0f; return a.Size(); }

        /// <summary>vector Dot vector (native 219): x87 dot product stored as float.</summary>
        public static float Dot(Vector a, Vector b) => Vector.Dot(a, b);

        /// <summary>rotator(vector) (EX_VectorToRotator → FVector::Rotation, Core.dll!0x4e450).</summary>
        public static Rotator ToRotator(Vector v) => v.Rotation();

        /// <summary>vector(rotator) (EX_RotatorToVector → FRotator::Vector).</summary>
        public static Vector ToVector(Rotator r) => r.Vector();

        /// <summary>
        /// vector &gt;&gt; rotator (native 276: A.TransformVectorBy(GMath.UnitCoords / B)), i.e. a local offset turned into
        /// world space: A.X·X + A.Y·Y + A.Z·Z with the GetAxes axes, each component one x87 dot product stored as float.
        /// **uncertain** for non-zero pitch/roll: the axes come from the closed form (HP.Sim Coords.FromRotation), the
        /// original composes them with FCoords operators; exact for yaw-only rotators.
        /// </summary>
        public static Vector Rot(Vector a, Rotator r)
        {
            var c = Coords.FromRotation(r);
            return new Vector(
                (float)((double)a.X * c.XAxis.X + (double)a.Y * c.YAxis.X + (double)a.Z * c.ZAxis.X),
                (float)((double)a.X * c.XAxis.Y + (double)a.Y * c.YAxis.Y + (double)a.Z * c.ZAxis.Y),
                (float)((double)a.X * c.XAxis.Z + (double)a.Y * c.YAxis.Z + (double)a.Z * c.ZAxis.Z));
        }

        /// <summary>vector &lt;&lt; rotator (native 275): world vector into the rotator's local frame (dot with each axis).</summary>
        public static Vector Unrot(Vector a, Rotator r)
        {
            var c = Coords.FromRotation(r);
            return new Vector(Vector.Dot(a, c.XAxis), Vector.Dot(a, c.YAxis), Vector.Dot(a, c.ZAxis));
        }

        /// <summary>Engine.Actor.GetAxes (native 229).</summary>
        public static void GetAxes(Rotator r, out Vector X, out Vector Y, out Vector Z)
        {
            var c = Coords.FromRotation(r);
            X = c.XAxis; Y = c.YAxis; Z = c.ZAxis;
        }

        /// <summary>float → int assignment (EX_FloatToInt, truncation).</summary>
        public static int Int(float f) => UMath.Ftol(f);

        /// <summary>Core.Object.Abs (float).</summary>
        public static float Abs(float f) => f < 0f ? -f : f;

        /// <summary>Core.Object.MirrorVectorByNormal (native 300): v − 2·(v·n)·n.</summary>
        public static Vector MirrorVectorByNormal(Vector v, Vector n) => v - n * (2f * Vector.Dot(v, n));

        /// <summary>KW Core.Object.vec(x, y, z).</summary>
        public static Vector Vec(float x, float y, float z) => new Vector(x, y, z);
    }
}
