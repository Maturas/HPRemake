using System;

namespace Unreal.Formats.Meshes
{
    /// <summary>Unreal FVector (3 floats). Plain value type, no engine dependency.</summary>
    public struct Vec3 : IEquatable<Vec3>
    {
        public float X, Y, Z;

        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 operator *(float s, Vec3 a) => new Vec3(a.X * s, a.Y * s, a.Z * s);

        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);

        public Vec3 Normalized(Vec3 fallback)
        {
            float l = Length;
            return l > 1e-12f ? this * (1f / l) : fallback;
        }

        /// <summary>Engine lerp: a*(1-t) + b*t (Engine.dll!0x11f270, used by ApplyAnim for key positions).</summary>
        public static Vec3 Lerp(Vec3 a, Vec3 b, float t)
        {
            float u = 1f - t;
            return new Vec3(t * b.X + u * a.X, t * b.Y + u * a.Y, t * b.Z + u * a.Z);
        }

        public float this[int i] => i == 0 ? X : i == 1 ? Y : Z;

        public bool Equals(Vec3 o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object obj) => obj is Vec3 v && Equals(v);
        public override int GetHashCode() => X.GetHashCode() ^ (Y.GetHashCode() * 397) ^ (Z.GetHashCode() * 7919);
        public override string ToString() => FormattableString.Invariant($"({X:G6}, {Y:G6}, {Z:G6})");
    }

    /// <summary>Unreal FQuat (X, Y, Z, W), Hamilton product, rotate(v) = q v q^-1.</summary>
    public struct Quat
    {
        public float X, Y, Z, W;

        public Quat(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }

        public static readonly Quat Identity = new Quat(0, 0, 0, 1);

        public Quat Conjugate => new Quat(-X, -Y, -Z, W);

        public static Quat operator -(Quat q) => new Quat(-q.X, -q.Y, -q.Z, -q.W);

        /// <summary>Hamilton product a*b (apply b first, then a).</summary>
        public static Quat operator *(Quat a, Quat b) => new Quat(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        public static float Dot(Quat a, Quat b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

        public float LengthSquared => X * X + Y * Y + Z * Z + W * W;

        public Quat Normalized()
        {
            double l = Math.Sqrt((double)X * X + (double)Y * Y + (double)Z * Z + (double)W * W);
            if (l < 1e-12) return Identity;
            float k = (float)(1.0 / l);
            return new Quat(X * k, Y * k, Z * k, W * k);
        }

        /// <summary>q v q^-1 (q assumed unit length).</summary>
        public Vec3 Rotate(Vec3 v)
        {
            // t = 2 * cross(q.xyz, v); v' = v + w*t + cross(q.xyz, t)
            float tx = 2f * (Y * v.Z - Z * v.Y);
            float ty = 2f * (Z * v.X - X * v.Z);
            float tz = 2f * (X * v.Y - Y * v.X);
            return new Vec3(
                v.X + W * tx + (Y * tz - Z * ty),
                v.Y + W * ty + (Z * tx - X * tz),
                v.Z + W * tz + (X * ty - Y * tx));
        }

        /// <summary>
        /// Core.dll!0x4f590 SlerpQuat, reproduced operation by operation: shortest arc (the second quaternion's
        /// weight is negated when the dot product is negative), no blending when |dot| &gt;= 1 (returns <paramref name="a"/>),
        /// and the engine's one-step renormalisation (1.5 - 0.5*|q|^2) when the result drifts more than 1e-5.
        /// </summary>
        public static Quat Slerp(Quat a, Quat b, float t)
        {
            float cosom = b.W * a.W + a.Y * b.Y + a.Z * b.Z + a.X * b.X;
            float abs = cosom < 0f ? -cosom : cosom;
            if (!(abs < 1f)) return a;
            float omega = (float)Math.Acos(abs);
            double sinom = Math.Sin(omega);
            float s0 = (float)Math.Sin((1f - t) * omega) * (float)(1.0 / sinom);
            float s1 = (float)Math.Sin(omega * t) * (float)(1.0 / sinom);
            if (cosom < 0f) s1 = -s1;
            var r = new Quat(s1 * b.X + s0 * a.X, s1 * b.Y + s0 * a.Y, s1 * b.Z + s0 * a.Z, s0 * a.W + s1 * b.W);
            float sq = r.X * r.X + r.Y * r.Y + r.Z * r.Z + r.W * r.W;
            float d = sq - 1f;
            if (d < 0f) d = -d;
            if (d > 1e-5f)
            {
                if (sq < 1e-5f) return new Quat(0f, 0f, 0.1f, 0f); // sic: the engine's degenerate fallback
                float k = 1.5f - sq * 0.5f;
                r = new Quat(k * r.X, k * r.Y, k * r.Z, k * r.W);
            }
            return r;
        }

        public override string ToString() => FormattableString.Invariant($"({X:G6}, {Y:G6}, {Z:G6}, {W:G6})");
    }

    /// <summary>
    /// A rigid transform: rotate by <see cref="Rotation"/>, then translate by <see cref="Translation"/>.
    /// For bone poses produced by this library the rotation is the REAL rotation (child space → parent space),
    /// i.e. the conjugate of what the files store (see <see cref="SkeletalPose"/>).
    /// </summary>
    public struct BoneTransform
    {
        public Quat Rotation;
        public Vec3 Translation;

        public BoneTransform(Quat rotation, Vec3 translation) { Rotation = rotation; Translation = translation; }

        public static readonly BoneTransform Identity = new BoneTransform(Quat.Identity, Vec3.Zero);

        public Vec3 TransformPoint(Vec3 p) => Rotation.Rotate(p) + Translation;

        /// <summary>parent ∘ child: first the child transform, then the parent.</summary>
        public static BoneTransform operator *(BoneTransform parent, BoneTransform child) =>
            new BoneTransform(parent.Rotation * child.Rotation, parent.Translation + parent.Rotation.Rotate(child.Translation));

        public override string ToString() => $"R{Rotation} T{Translation}";
    }

    /// <summary>Unreal FRotator as stored (INT pitch, yaw, roll; 65536 = 360 degrees).</summary>
    public struct Rotator
    {
        public int Pitch, Yaw, Roll;
        public Rotator(int pitch, int yaw, int roll) { Pitch = pitch; Yaw = yaw; Roll = roll; }
        public bool IsZero => Pitch == 0 && Yaw == 0 && Roll == 0;
        public override string ToString() => $"(P{Pitch} Y{Yaw} R{Roll})";
    }

    /// <summary>Unreal FCoords: origin and three axes.</summary>
    public struct Coords
    {
        public Vec3 Origin, XAxis, YAxis, ZAxis;
    }
}
