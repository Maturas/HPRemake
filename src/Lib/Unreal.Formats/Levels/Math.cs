using System;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>FVector: three floats in Unreal space (left-handed, X forward, Y right, Z up).</summary>
    public struct Vec3
    {
        public float X, Y, Z;

        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static Vec3 Read(UReader r) => new Vec3(r.F32(), r.F32(), r.F32());

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vec3 Cross(Vec3 a, Vec3 b) =>
            new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public bool IsFinite => !(float.IsNaN(X) || float.IsNaN(Y) || float.IsNaN(Z) ||
                                  float.IsInfinity(X) || float.IsInfinity(Y) || float.IsInfinity(Z));

        public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
    }

    /// <summary>FPlane: normal (X,Y,Z) and W, with Dot(N,P) = W on the plane.</summary>
    public struct Plane
    {
        public float X, Y, Z, W;
        public static Plane Read(UReader r) => new Plane { X = r.F32(), Y = r.F32(), Z = r.F32(), W = r.F32() };
        public Vec3 Normal => new Vec3(X, Y, Z);
    }

    /// <summary>FBox: Min, Max, IsValid (byte) = 25 bytes on disk.</summary>
    public struct Box
    {
        public Vec3 Min, Max;
        public byte IsValid;
        public static Box Read(UReader r) => new Box { Min = Vec3.Read(r), Max = Vec3.Read(r), IsValid = r.U8() };
        public bool Contains(Vec3 p, float slack = 0f) =>
            p.X >= Min.X - slack && p.Y >= Min.Y - slack && p.Z >= Min.Z - slack &&
            p.X <= Max.X + slack && p.Y <= Max.Y + slack && p.Z <= Max.Z + slack;
        public override string ToString() => $"[{Min} .. {Max}]";
    }

    /// <summary>FSphere (v&gt;=62): centre + radius W = 16 bytes.</summary>
    public struct Sphere
    {
        public Vec3 Center;
        public float W;
        public static Sphere Read(UReader r) => new Sphere { Center = Vec3.Read(r), W = r.F32() };
    }

    /// <summary>FRotator: Pitch, Yaw, Roll in Unreal angle units (65536 = full turn).</summary>
    public struct Rotator
    {
        public int Pitch, Yaw, Roll;
        public Rotator(int pitch, int yaw, int roll) { Pitch = pitch; Yaw = yaw; Roll = roll; }
        public override string ToString() => $"(P={Pitch}, Y={Yaw}, R={Roll})";
    }

    public struct Vec2
    {
        public float X, Y;
        public Vec2(float x, float y) { X = x; Y = y; }
    }
}
