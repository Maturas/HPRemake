using System;
using System.Collections.Generic;

namespace HP.Fx.Gestures
{
    /// <summary>A gesture point (UnrealScript vector; X/Y in 0..1 screen space, Z = -1 marks an unused drawn slot).</summary>
    public readonly struct GesturePoint
    {
        public readonly float X, Y, Z;
        public GesturePoint(float x, float y, float z = 0f) { X = x; Y = y; Z = z; }
        public override string ToString() => $"({X}, {Y}, {Z})";
    }

    /// <summary>
    /// Port of the HP1 spell-gesture natives of Engine.Gesture (docs/specs/hp1-magic.md §2):
    /// <list type="bullet">
    /// <item><c>UGesture::execCompareGesture</c> (Engine.dll!0xa3c40) + its scoring helper (Engine.dll!0xa36a0),</item>
    /// <item><c>UGesture::execCompareGesturePoint</c> (Engine.dll!0xa39a0).</item>
    /// </list>
    /// The original runs on the x87 with the precision control at 53 bits (docs/specs/ue1-physics.md §1): each
    /// <c>fld dword / fsub dword / fmul / fadd</c> chain is computed in IEEE double and rounded to float only at
    /// <c>fstp dword</c>; the same order is reproduced here operation by operation, so results are bit-exact.
    /// </summary>
    public static class GestureMatch
    {
        /// <summary>Both natives cap the pattern and the drawn array at 0x400 points (cmp 0x400 at !0xa3ccd / !0xa3d7d).</summary>
        public const int MaxPoints = 0x400;

        /// <summary>The duplicate threshold of the (ineffective, see FilterDrawn) duplicate test (double Engine.dll!0x104765a8 = 0.001).</summary>
        public const double DuplicateEpsilon = 0.001;

        /// <summary>Interpolation steps between two pattern points (double constants !0x10476598..!0x10476538).</summary>
        static readonly double[] Steps = { 0.125, 0.25, 0.375, 0.5, 0.625, 0.75, 0.875 };

        /// <summary>
        /// Expands a pattern as execCompareGesture does (!0xa3d8a..!0xa3ea4): every point, followed (except the last)
        /// by 7 points at 1/8..7/8 towards the next one, each coordinate <c>(float)((next - cur) * k + cur)</c> in double.
        /// Returns 8n-7 points (none for an empty pattern).
        /// </summary>
        public static int ExpandPattern(IReadOnlyList<GesturePoint> pattern, List<(float X, float Y)> output)
        {
            output.Clear();
            int n = Math.Min(pattern.Count, MaxPoints);
            for (int i = 0; i < n; i++)
            {
                var p = pattern[i];
                output.Add((p.X, p.Y));
                if (i + 1 < n)
                {
                    var q = pattern[i + 1];
                    foreach (double k in Steps)
                        output.Add(((float)(((double)q.X - p.X) * k + p.X), (float)(((double)q.Y - p.Y) * k + p.Y)));
                }
            }
            return n > 0 ? 8 * n - 7 : 0;
        }

        /// <summary>
        /// Expands a pattern as execCompareGesturePoint does (!0xa3a2f..!0xa3b1e). Same points as
        /// <see cref="ExpandPattern"/> except the rounding of Y: the Y delta is stored to a float (<c>fst dword</c> at
        /// !0xa3a5a) after its first use, so the steps 2/8..7/8 multiply the float-rounded delta; the X delta stays on
        /// the FPU stack in double for all steps. The 1/8 step multiplies by the float constant 0.125 (!0x10476594).
        /// </summary>
        public static int ExpandPatternForPoint(IReadOnlyList<GesturePoint> pattern, List<(float X, float Y)> output)
        {
            output.Clear();
            int n = Math.Min(pattern.Count, MaxPoints);
            for (int i = 0; i < n; i++)
            {
                var p = pattern[i];
                output.Add((p.X, p.Y));
                if (i + 1 < n)
                {
                    var q = pattern[i + 1];
                    double dx = (double)q.X - p.X;
                    double dy = (double)q.Y - p.Y;
                    double dyF = (float)dy;
                    for (int s = 0; s < Steps.Length; s++)
                    {
                        double k = Steps[s];
                        float x = (float)(dx * k + p.X);
                        float y = (float)((s == 0 ? dy : dyF) * k + p.Y);
                        output.Add((x, y));
                    }
                }
            }
            return n > 0 ? 8 * n - 7 : 0;
        }

        /// <summary>
        /// Drawn-point filter of execCompareGesture (!0xa3cdf..!0xa3d77): points whose Z is bitwise -1.0 (0xbf800000,
        /// "unused") are skipped. The loop also means to drop a point within <see cref="DuplicateEpsilon"/> of an
        /// earlier kept point, but its comparison reads [EDX-4]/[EDX] — EDX is the write pointer of the kept buffer, i.e.
        /// the next, not yet written slot (stale stack memory), and it does not change while ESI counts the kept points.
        /// So in practice nothing is dropped: modelled as no duplicate test. Verified against the original: the
        /// calibration stroke (work/ref/hp1/traces/m3/_explore/cal) scores 0.03539823 bit-exact only without the test
        /// (0.0413 with a real duplicate filter). **uncertain**: a point that happens to equal the stale memory of its
        /// slot within 0.001 on both axes would be dropped by the original.
        /// </summary>
        public static int FilterDrawn(IReadOnlyList<GesturePoint> drawn, List<(float X, float Y)> output)
        {
            output.Clear();
            int n = Math.Min(drawn.Count, MaxPoints);
            for (int i = 0; i < n; i++)
            {
                var d = drawn[i];
                if (BitConverter.SingleToInt32Bits(d.Z) == unchecked((int)0xbf800000)) continue;
                output.Add((d.X, d.Y));
            }
            return output.Count;
        }

        /// <summary>
        /// UGesture::execCompareGesture (Engine.dll!0xa3c40): the score (0..1) of a drawn stroke against the pattern,
        /// as used by SpellLearnTrigger.Judge. <paramref name="accuracy"/> is the script's fAccuracy.
        /// </summary>
        public static float CompareGesture(IReadOnlyList<GesturePoint> pattern, IReadOnlyList<GesturePoint> drawn, float accuracy)
        {
            var kept = new List<(float X, float Y)>(64);
            var tmpl = new List<(float X, float Y)>(256);
            FilterDrawn(drawn, kept);
            ExpandPattern(pattern, tmpl);
            int nTemplate = Math.Min(pattern.Count, MaxPoints) * 8 - 7; // lea eax,[edi*8-7] (!0xa3eae), also when 0 points
            return Score(kept, kept.Count, tmpl, nTemplate, accuracy);
        }

        /// <summary>
        /// The scoring helper Engine.dll!0xa36a0 (called from !0xa3ec5 with the kept drawn points and the expanded
        /// pattern):
        /// <list type="number">
        /// <item>for every pattern point, the nearest drawn point (start 1.0): within <c>acc</c> → total += 2, else
        /// e = ftol(min / (acc·5) + 1) capped at 2, errors += e, total += e;</item>
        /// <item>for every drawn point, the nearest pattern point: beyond <c>acc</c> → e = ftol(min / acc) capped at 3,
        /// errors += e, total += e;</item>
        /// <item>fewer than 10 drawn points: both += 500;</item>
        /// <item>result = 1 - errors/total (fild/fidiv in double), clamped to 0..1, stored as float.</item>
        /// </list>
        /// Distances are <c>(float)sqrt(dx² + dy²)</c> in double (appSqrt), compared unrounded against the float minimum.
        /// </summary>
        public static float Score(IReadOnlyList<(float X, float Y)> drawn, int nDrawn, IReadOnlyList<(float X, float Y)> template, int nTemplate, float accuracy)
        {
            int errors = 0, total = 0;
            for (int t = 0; t < nTemplate; t++)
            {
                float min = 1.0f;
                for (int d = 0; d < nDrawn; d++)
                {
                    double s = Dist(drawn[d], template[t]);
                    if (s < min) min = (float)s;
                }
                if (min <= accuracy) total += 2;           // test ah,0x41 (!0xa3723): below or equal
                else
                {
                    int e = Ftol((double)min / ((double)accuracy * 5.0) + 1.0); // !0xa3728..!0xa373b
                    if (e > 2) e = 2;
                    errors += e;
                    total += e;
                }
            }
            for (int d = 0; d < nDrawn; d++)
            {
                float min = 1.0f;
                for (int t = 0; t < nTemplate; t++)
                {
                    double s = Dist(drawn[d], template[t]);
                    if (s < min) min = (float)s;
                }
                if (min > accuracy)
                {
                    int e = Ftol((double)min / accuracy); // !0xa37ee..!0xa37f5
                    if (e > 3) e = 3;
                    errors += e;
                    total += e;
                }
            }
            if (nDrawn < 10) { total += 500; errors += 500; } // !0xa382a
            double r = 1.0 - (double)errors / total;           // fild / fidiv / fsubr 1.0 (!0xa3849)
            if (r < 0.0) return 0f;
            if (r > 1.0) return 1f;
            return (float)r;
        }

        /// <summary>
        /// UGesture::execCompareGesturePoint (Engine.dll!0xa39a0): the distance from (x, y) to the nearest point of the
        /// expanded pattern, starting from 1.0 (so never more than 1). The accuracy argument is read but unused.
        /// </summary>
        public static float CompareGesturePoint(IReadOnlyList<GesturePoint> pattern, float x, float y, float accuracy = 0f)
        {
            var tmpl = new List<(float X, float Y)>(256);
            ExpandPatternForPoint(pattern, tmpl);
            int nTemplate = Math.Min(pattern.Count, MaxPoints) * 8 - 7;
            float min = 1.0f;
            for (int t = 0; t < nTemplate; t++)
            {
                double dx = (double)x - tmpl[t].X;
                double dy = (double)y - tmpl[t].Y;
                double s = Math.Sqrt(dx * dx + dy * dy);
                if (s < min) min = (float)s;
            }
            return min;
        }

        static double Dist((float X, float Y) a, (float X, float Y) b)
        {
            double dx = (double)a.X - b.X;
            double dy = (double)a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>msvcrt _ftol (Engine.dll!0x1598c8 → import): truncation toward zero.</summary>
        static int Ftol(double v) => (int)v;
    }
}
