using System;

namespace HP.Sim
{
    /// <summary>
    /// Deterministic scalar helpers matching the HP1 natives (citations per member). All results are IEEE single.
    /// </summary>
    public static class UMath
    {
        /// <summary>
        /// appSqrt (Core.dll!0x260f0, fsqrt of a double) applied to a float and stored as float. sqrt of a float
        /// computed in double and rounded to float is the correctly rounded float sqrt, the same as an x87 fsqrt
        /// under 24-bit precision control (docs/specs/ue1-physics.md §1).
        /// </summary>
        public static float Sqrt(float x) => (float)Math.Sqrt(x);
        /// <summary>appSqrt of a double sum (x87 keeps the sum in double), stored as float.</summary>
        public static float Sqrt(double x) => (float)Math.Sqrt(x);

        // FGlobalMath::FGlobalMath (Core.dll!0x4e070): TrigFLOAT[i] = (float)appSin((float)i * 0.0003834952f) for
        // i in 0..16383 (NUM_ANGLES = 16384, 2*PI/16384 as float); the product of a 14-bit int and a float is exact in
        // double, so it is computed in double here.
        static readonly float[] Trig = BuildTrig();

        static float[] BuildTrig()
        {
            var t = new float[16384];
            double step = 0.0003834952f;
            for (int i = 0; i < 16384; i++) t[i] = (float)Math.Sin(i * step);
            return t;
        }

        /// <summary>FGlobalMath::SinTab (Core.dll!0x1c330): TrigFLOAT[(i &gt;&gt; 2) &amp; 0x3fff].</summary>
        public static float SinTab(int i) => Trig[(i >> 2) & 0x3fff];
        /// <summary>FGlobalMath::CosTab (Core.dll!0x1c360): TrigFLOAT[((i + 16384) &gt;&gt; 2) &amp; 0x3fff].</summary>
        public static float CosTab(int i) => Trig[((i + 16384) >> 2) & 0x3fff];

        /// <summary>C cast float→int (MSVC _ftol: truncation toward zero).</summary>
        public static int Ftol(float f)
        {
            if (float.IsNaN(f)) return int.MinValue;
            if (f >= 2147483648f || f < -2147483648f) return int.MinValue; // x87 integer indefinite
            return (int)f;
        }

        /// <summary>
        /// x87 <c>fistp</c> with the default round-to-nearest-even mode (Ghidra shows these as <c>(int)ROUND(x)</c>, e.g.
        /// AActor::Tick timers Engine.dll!0xb3520, APawn::physicsRotation Engine.dll!0xe5630).
        /// </summary>
        public static int Round(float f)
        {
            if (float.IsNaN(f)) return int.MinValue;
            double r = Math.Round((double)f, MidpointRounding.ToEven);
            if (r >= 2147483648.0 || r < -2147483648.0) return int.MinValue;
            return (int)r;
        }

        public static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v < hi ? v : hi);
        public static float FMin(float a, float b) => a < b ? a : b;
        public static float FMax(float a, float b) => a > b ? a : b;
    }

    /// <summary>
    /// x87 evaluation model of the HP1 natives (docs/specs/ue1-physics.md §1): the FPU runs with 53-bit precision
    /// control (MSVC runtime default), so within one C expression intermediates are IEEE doubles and the value is
    /// rounded to float only when stored to a float variable or struct member. Golden traces confirm this (e.g.
    /// Velocity = Δ * (1/dt) matches only with the reciprocal kept in double). Use these helpers where a decompiled
    /// statement combines several operations before its store.
    /// </summary>
    public static class X87
    {
        public static double Sq(float a) => (double)a * a;
        /// <summary>a.X*b.X + a.Y*b.Y + a.Z*b.Z in double (FVector::operator| returns an x87 value).</summary>
        public static double Dot(Vector a, Vector b) => (double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z;
        /// <summary>appSqrt of a double, stored as float.</summary>
        public static float Sqrt(double x) => (float)Math.Sqrt(x);
    }

    /// <summary>
    /// The engine's random numbers: the MSVC runtime <c>rand()</c> (msvcrt.dll, used by Core.dll appRand/appFrand;
    /// the reference launcher seeds it with <c>srand(N)</c>, default seed 1). LCG: holdrand = holdrand*214013 + 2531011,
    /// result (holdrand &gt;&gt; 16) &amp; 0x7fff.
    /// </summary>
    public sealed class SimRandom
    {
        public uint State = 1;

        public void Seed(uint seed) { State = seed; }

        /// <summary>Diagnostics only (not part of the state): draws so far and an optional per-draw observer.</summary>
        public long Draws;
        public System.Action Observer;

        /// <summary>appRand (Core.dll!0x3526) = rand().</summary>
        public int Rand()
        {
            Draws++;
            Observer?.Invoke();
            State = unchecked(State * 214013u + 2531011u);
            return (int)((State >> 16) & 0x7fff);
        }

        // appFrand (Core.dll!0x26140): rand() * 3.051851e-05 (float constant 1/32767) in x87, stored as float.
        // The product of a 15-bit int and a 24-bit float is exact in double, so the result is identical.
        static readonly double FrandScale = (float)(1.0 / 32767.0);

        /// <summary>appFrand / UnrealScript FRand() (Core.dll!0x26140, UObject::execFRand Core.dll!0x39b50).</summary>
        public float FRand() => (float)(Rand() * FrandScale);

        /// <summary>UnrealScript Rand(Max) (UObject::execRand Core.dll!0x38210): Max &gt; 0 ? appRand() % Max : 0.</summary>
        public int RandMax(int max) => max > 0 ? Rand() % max : 0;

        /// <summary>appFrand(Min, Max) / RandRange (Core.dll!0x26160): (Max - Min) * rand * scale + Min.</summary>
        public float RandRange(float min, float max) => (float)((max - min) * (double)(float)(Rand() * FrandScale) + min);
    }
}
