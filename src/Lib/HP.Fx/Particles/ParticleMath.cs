using System;

namespace HP.Fx.Particles
{
    /// <summary>A float 3-vector (engine-free; HP.Sim's Vector is not referenced by HP.Fx).</summary>
    public struct Vec3
    {
        public float X, Y, Z;
        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static readonly Vec3 Zero = default;
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 operator *(float s, Vec3 a) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static bool operator ==(Vec3 a, Vec3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
        public static bool operator !=(Vec3 a, Vec3 b) => !(a == b);
        public override bool Equals(object o) => o is Vec3 v && v == this;
        public override int GetHashCode() => X.GetHashCode() ^ (Y.GetHashCode() * 7) ^ (Z.GetHashCode() * 13);
        public float Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public float SizeSquared => X * X + Y * Y + Z * Z;
        public float Size => (float)Math.Sqrt((double)X * X + (double)Y * Y + (double)Z * Z);
        /// <summary>FVector::SafeNormal: zero for a (nearly) zero vector.</summary>
        public Vec3 SafeNormal()
        {
            double sq = (double)X * X + (double)Y * Y + (double)Z * Z;
            if (sq < 1e-8) return Zero;
            float inv = (float)(1.0 / Math.Sqrt(sq));
            return new Vec3(X * inv, Y * inv, Z * inv);
        }
        public override string ToString() => $"({X}, {Y}, {Z})";
    }

    /// <summary>A UE1 rotator (65536 units per turn).</summary>
    public struct Rot3
    {
        public int Pitch, Yaw, Roll;
        public Rot3(int pitch, int yaw, int roll) { Pitch = pitch; Yaw = yaw; Roll = roll; }
        public static bool operator ==(Rot3 a, Rot3 b) => a.Pitch == b.Pitch && a.Yaw == b.Yaw && a.Roll == b.Roll;
        public static bool operator !=(Rot3 a, Rot3 b) => !(a == b);
        public override bool Equals(object o) => o is Rot3 r && r == this;
        public override int GetHashCode() => Pitch ^ (Yaw << 8) ^ (Roll << 16);
    }

    /// <summary>
    /// The UE1 trig table (FGlobalMath::TrigFLOAT, 16384 entries over a turn; index = (angle &gt;&gt; 2) &amp; 0x3fff, cos =
    /// sin(angle + 0x4000)) and the rotation axes (FCoords * FRotator, as GetAxes) the particle code uses.
    /// </summary>
    public static class UMathFx
    {
        static readonly float[] Trig = BuildTrig();

        static float[] BuildTrig()
        {
            var t = new float[16384];
            for (int i = 0; i < t.Length; i++) t[i] = (float)Math.Sin(i * 2.0 * Math.PI / 16384.0);
            return t;
        }

        public static float Sin(int angle) => Trig[(angle >> 2) & 0x3fff];
        public static float Cos(int angle) => Trig[((angle + 0x4000) >> 2) & 0x3fff];

        /// <summary>The rotator's X/Y/Z axes in world space (GetAxes; Coords.FromRotation in HP.Sim).</summary>
        public static void Axes(Rot3 r, out Vec3 X, out Vec3 Y, out Vec3 Z)
        {
            float SR = Sin(r.Roll), CR = Cos(r.Roll), SP = Sin(r.Pitch), CP = Cos(r.Pitch), SY = Sin(r.Yaw), CY = Cos(r.Yaw);
            X = new Vec3(CP * CY, CP * SY, SP);
            Y = new Vec3(SR * SP * CY - CR * SY, SR * SP * SY + CR * CY, -SR * CP);
            Z = new Vec3(-(CR * SP * CY + SR * SY), CY * SR - CR * SP * SY, CR * CP);
        }

        /// <summary>local (x, y, z) → world: x·X + y·Y + z·Z.</summary>
        public static Vec3 ToWorld(Vec3 local, Rot3 r)
        {
            Axes(r, out var X, out var Y, out var Z);
            return X * local.X + Y * local.Y + Z * local.Z;
        }

        /// <summary>world → local: (v·X, v·Y, v·Z).</summary>
        public static Vec3 ToLocal(Vec3 v, Rot3 r)
        {
            Axes(r, out var X, out var Y, out var Z);
            return new Vec3(v.Dot(X), v.Dot(Y), v.Dot(Z));
        }
    }

    /// <summary>
    /// The particle systems' own random numbers. Not the original: in Engine.dll the emission draws from the global
    /// appFrand (msvcrt rand); particles are presentation here and must never consume the simulation's RNG, so each
    /// system has its own generator with the same LCG and FRand scaling (the reference launcher likewise gives the
    /// particle code a private RNG so traces stay deterministic).
    /// </summary>
    public sealed class FxRandom
    {
        public uint State;
        public FxRandom(uint seed) { State = seed == 0 ? 1u : seed; }
        public int Rand() { State = unchecked(State * 214013u + 2531011u); return (int)((State >> 16) & 0x7fff); }
        static readonly double Scale = (float)(1.0 / 32767.0);
        /// <summary>appFrand: 0..1.</summary>
        public float FRand() => (float)(Rand() * Scale);
        /// <summary>appFrand(Min, Max).</summary>
        public float FRand(float min, float max) => (float)((max - min) * (double)FRand() + min);
    }
}
