using System;

namespace HP.Sim
{
    /// <summary>
    /// UnrealScript <c>vector</c> / C++ FVector: three IEEE single floats in Unreal space (X forward, Y right, Z up).
    /// Every operation is written with float intermediates in the operation order of the HP1 natives
    /// (Core.dll FVector members, docs/specs/ue1-physics.md §1). Never use FMA or double maths here.
    /// </summary>
    public struct Vector : IEquatable<Vector>
    {
        public float X, Y, Z;

        public Vector(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static readonly Vector Zero = new Vector(0f, 0f, 0f);

        public static Vector operator +(Vector a, Vector b) => new Vector(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector operator -(Vector a, Vector b) => new Vector(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector operator -(Vector a) => new Vector(-a.X, -a.Y, -a.Z);
        public static Vector operator *(Vector a, float s) => new Vector(a.X * s, a.Y * s, a.Z * s);
        public static Vector operator *(float s, Vector a) => new Vector(s * a.X, s * a.Y, s * a.Z);
        /// <summary>Component product (UnrealScript vector * vector).</summary>
        public static Vector operator *(Vector a, Vector b) => new Vector(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
        /// <summary>FVector::operator/(float) (Core.dll!0x19300): multiply by the reciprocal, kept in an x87 register (double).</summary>
        public static Vector operator /(Vector a, float s) { double r = 1.0 / s; return new Vector((float)(r * a.X), (float)(r * a.Y), (float)(r * a.Z)); }
        public static bool operator ==(Vector a, Vector b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
        public static bool operator !=(Vector a, Vector b) => !(a == b);

        /// <summary>FVector::operator| (Core.dll!0x19180): X*X' + Y*Y' + Z*Z' in x87 double, rounded on store.</summary>
        public static float Dot(Vector a, Vector b) => (float)((double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z);
        /// <summary>FVector::operator^ (Core.dll!0x19100): (Y*V.Z - V.Y*Z, Z*V.X - X*V.Z, V.Y*X - Y*V.X), each in double.</summary>
        public static Vector Cross(Vector a, Vector b) => new Vector((float)((double)a.Y * b.Z - (double)b.Y * a.Z), (float)((double)a.Z * b.X - (double)a.X * b.Z), (float)((double)b.Y * a.X - (double)a.Y * b.X));

        /// <summary>FVector::SizeSquared: Z*Z + Y*Y + X*X (same order as Size, Core.dll!0x196f0/0x196b0).</summary>
        public float SizeSquared() => (float)((double)Z * Z + (double)Y * Y + (double)X * X);
        /// <summary>FVector::Size (Core.dll!0x196b0): appSqrt(Z*Z+Y*Y+X*X), the sum in x87 double.</summary>
        public float Size() => (float)Math.Sqrt((double)Z * Z + (double)Y * Y + (double)X * X);
        /// <summary>FVector::Size2D (Core.dll!0x19720): appSqrt(Y*Y + X*X).</summary>
        public float Size2D() => (float)Math.Sqrt((double)Y * Y + (double)X * X);
        public float SizeSquared2D() => (float)((double)Y * Y + (double)X * X);
        public bool IsZero() => X == 0f && Y == 0f && Z == 0f;
        /// <summary>FVector::IsNearlyZero: every |component| &lt; 0.0001 (ULevel::MoveActor Engine.dll!0xaa080).</summary>
        public bool IsNearlyZero() => Math.Abs(X) < 0.0001f && Math.Abs(Y) < 0.0001f && Math.Abs(Z) < 0.0001f;

        /// <summary>FVector::SafeNormal (Core.dll!0x4f4d0): 0 if SizeSquared &lt; 1e-8, else X * (1/sqrt).</summary>
        public Vector SafeNormal()
        {
            double sq = (double)Z * Z + (double)Y * Y + (double)X * X;
            if (sq < 1e-8f) return Zero;
            double scale = 1.0 / (float)Math.Sqrt(sq); // sqrt stored as float, reciprocal in a register
            return new Vector((float)(scale * X), (float)(scale * Y), (float)(scale * Z));
        }

        /// <summary>FVector::UnsafeNormal (Core.dll!0x19ad0): no threshold.</summary>
        public Vector UnsafeNormal()
        {
            double scale = 1.0 / Math.Sqrt((double)Z * Z + (double)Y * Y + (double)X * X);
            return new Vector((float)(scale * X), (float)(scale * Y), (float)(scale * Z));
        }

        /// <summary>FVector::Normalize (Core.dll!0x198c0): in place, returns false (unchanged) if SizeSquared &lt; 1e-8.</summary>
        public bool Normalize()
        {
            double sq = (double)Z * Z + (double)Y * Y + (double)X * X;
            if (sq < 1e-8f) return false;
            double scale = 1.0 / Math.Sqrt(sq);
            X = (float)(scale * X); Y = (float)(scale * Y); Z = (float)(scale * Z);
            return true;
        }

        /// <summary>
        /// FVector::Rotation (Core.dll!0x4e450): Yaw = ftol(appAtan2(Y,X) * MAXWORD / (2*PI)), Pitch likewise with
        /// atan2(Z, sqrt(X²+Y²)) — UE1 scales by 65535 (MAXWORD), not 65536, and truncates the x87 double (the decompile
        /// hides the constant; the golden traces show it: a camera looking exactly along -Y has yaw -16383, not -16384,
        /// work/ref/hp1/traces/m2/mount32.csv f3630, HarryTraceTests).
        /// </summary>
        public Rotator Rotation()
        {
            int yaw = (int)Math.Truncate(Math.Atan2(Y, X) * 65535.0 / (2.0 * Math.PI));
            int pitch = (int)Math.Truncate(Math.Atan2(Z, Math.Sqrt((double)X * X + (double)Y * Y)) * 65535.0 / (2.0 * Math.PI));
            return new Rotator(pitch, yaw, 0);
        }

        public bool Equals(Vector o) => this == o;
        public override bool Equals(object obj) => obj is Vector v && this == v;
        public override int GetHashCode() => X.GetHashCode() ^ (Y.GetHashCode() * 397) ^ (Z.GetHashCode() * 7919);
        public override string ToString() => $"({X:R}, {Y:R}, {Z:R})";
    }

    /// <summary>UnrealScript <c>rotator</c>: Pitch, Yaw, Roll in 65536-per-turn units.</summary>
    public struct Rotator : IEquatable<Rotator>
    {
        public int Pitch, Yaw, Roll;
        public Rotator(int pitch, int yaw, int roll) { Pitch = pitch; Yaw = yaw; Roll = roll; }
        public static readonly Rotator Zero = new Rotator(0, 0, 0);

        public static Rotator operator +(Rotator a, Rotator b) => new Rotator(a.Pitch + b.Pitch, a.Yaw + b.Yaw, a.Roll + b.Roll);
        public static Rotator operator -(Rotator a, Rotator b) => new Rotator(a.Pitch - b.Pitch, a.Yaw - b.Yaw, a.Roll - b.Roll);
        public static bool operator ==(Rotator a, Rotator b) => a.Pitch == b.Pitch && a.Yaw == b.Yaw && a.Roll == b.Roll;
        public static bool operator !=(Rotator a, Rotator b) => !(a == b);

        /// <summary>UnrealScript vector(Rotator) / FRotator::Vector: the X axis of the rotation (table trig, Core.dll FGlobalMath).</summary>
        public Vector Vector() => Coords.FromRotation(this).XAxis;

        public bool Equals(Rotator o) => this == o;
        public override bool Equals(object obj) => obj is Rotator r && this == r;
        public override int GetHashCode() => Pitch ^ (Yaw * 397) ^ (Roll * 7919);
        public override string ToString() => $"(P={Pitch}, Y={Yaw}, R={Roll})";
    }

    /// <summary>FPlane: normal X,Y,Z and W with PlaneDot(P) = N|P - W.</summary>
    public struct Plane
    {
        public float X, Y, Z, W;
        public Plane(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        /// <summary>FPlane(FVector InBase, FVector InNormal): normal and W = InBase | InNormal.</summary>
        public Plane(Vector basePoint, Vector normal) { X = normal.X; Y = normal.Y; Z = normal.Z; W = Vector.Dot(basePoint, normal); }
        public Vector Normal => new Vector(X, Y, Z);
        /// <summary>FPlane::PlaneDot: X*P.X + Y*P.Y + Z*P.Z - W.</summary>
        public float PlaneDot(Vector p) => X * p.X + Y * p.Y + Z * p.Z - W;
        public Plane Flip() => new Plane(-X, -Y, -Z, -W);
    }

    /// <summary>FCoords: origin and three axes (only what the ported physics needs).</summary>
    public struct Coords
    {
        public Vector Origin, XAxis, YAxis, ZAxis;

        /// <summary>
        /// GMath.UnitCoords / Rotation (FCoords::operator/=(FRotator), Core.dll!0x1e180) for the world-space axes of a
        /// rotator, built from FGlobalMath::SinTab/CosTab exactly like UE1 UnMath.h (yaw, pitch, roll order).
        /// The transposed form used by GetAxes: XAxis = facing, YAxis = right, ZAxis = up.
        /// </summary>
        public static Coords FromRotation(Rotator r)
        {
            float SR = UMath.SinTab(r.Roll), SP = UMath.SinTab(r.Pitch), SY = UMath.SinTab(r.Yaw);
            float CR = UMath.CosTab(r.Roll), CP = UMath.CosTab(r.Pitch), CY = UMath.CosTab(r.Yaw);
            var c = new Coords();
            // UE1 GetAxes / FRotator::Vector: X = (CP*CY, CP*SY, SP), Y = (SR*SP*CY-CR*SY, SR*SP*SY+CR*CY, -SR*CP),
            // Z = (-(CR*SP*CY+SR*SY), CY*SR-CR*SP*SY, CR*CP). **uncertain**: float op order of the KW build not checked.
            c.XAxis = new Vector(CP * CY, CP * SY, SP);
            c.YAxis = new Vector(SR * SP * CY - CR * SY, SR * SP * SY + CR * CY, -SR * CP);
            c.ZAxis = new Vector(-(CR * SP * CY + SR * SY), CY * SR - CR * SP * SY, CR * CP);
            return c;
        }
    }
}
