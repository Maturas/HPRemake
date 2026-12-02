using HP.Fx.Gestures;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;

namespace HP.Fx.Tests;

/// <summary>
/// UGesture::execCompareGesture / execCompareGesturePoint ports (docs/specs/hp1-magic.md §2). Expected values are worked
/// out by hand from the disassembly (Engine.dll!0xa36a0 scoring rules) on inputs with exact binary fractions.
/// </summary>
public class GestureTests
{
    static GesturePoint P(float x, float y, float z = 0f) => new(x, y, z);
    static readonly GesturePoint[] Line = { P(0f, 0f), P(1f, 0f) };

    [Fact]
    public void ExpandsEachSegmentIntoEighths()
    {
        var o = new List<(float X, float Y)>();
        Assert.Equal(9, GestureMatch.ExpandPattern(Line, o));
        for (int k = 0; k <= 8; k++) Assert.Equal((k / 8f, 0f), o[k]);
        Assert.Equal(0, GestureMatch.ExpandPattern(Array.Empty<GesturePoint>(), o));
    }

    [Fact]
    public void DrawnFilterSkipsOnlyUnusedSlots()
    {
        // The original's duplicate test compares with the next (unwritten) slot, so near duplicates are kept.
        var o = new List<(float X, float Y)>();
        var drawn = new[] { P(0.5f, 0.5f), P(0.5005f, 0.5f), P(0.2f, 0.2f, -1f), P(0.502f, 0.5f), P(0.3f, 0.3f, -0.5f) };
        GestureMatch.FilterDrawn(drawn, o);
        Assert.Equal(new[] { (0.5f, 0.5f), (0.5005f, 0.5f), (0.502f, 0.5f), (0.3f, 0.3f) }, o);
    }

    [Fact]
    public void PerfectTraceScoresOne()
    {
        var o = new List<(float X, float Y)>();
        var corner = new[] { P(0f, 0f), P(1f, 0f), P(1f, 1f) };    // 17 expanded points (≥ 10, no +500 penalty)
        GestureMatch.ExpandPattern(corner, o);
        var drawn = o.Select(p => P(p.X, p.Y)).ToArray();
        Assert.Equal(1f, GestureMatch.CompareGesture(corner, drawn, 0.0625f));
    }

    [Fact]
    public void NothingDrawnScoresZero()
    {
        var drawn = Enumerable.Repeat(P(0f, 0f, -1f), 500).ToArray();
        Assert.Equal(0f, GestureMatch.CompareGesture(Line, drawn, 0.0625f));
    }

    [Fact]
    public void HandComputedScore()
    {
        // 9 drawn points 1/32 above the 9 expanded pattern points (within accuracy: total += 2 each = 18) and one outlier
        // at (0.5, 0.5): nearest pattern point 0.5 away, ftol(0.5 / 0.0625) = 8 capped at 3 → errors 3, total 21.
        var drawn = Enumerable.Range(0, 9).Select(k => P(k / 8f, 1f / 32f)).Append(P(0.5f, 0.5f)).ToArray();
        Assert.Equal((float)(1.0 - 3.0 / 21.0), GestureMatch.CompareGesture(Line, drawn, 0.0625f));
    }

    [Fact]
    public void FewerThanTenPointsAddFiveHundred()
    {
        // 9 drawn points exactly on the pattern: no errors, total 18, then < 10 points → errors 500, total 518.
        var drawn = Enumerable.Range(0, 9).Select(k => P(k / 8f, 0f)).ToArray();
        Assert.Equal((float)(1.0 - 500.0 / 518.0), GestureMatch.CompareGesture(Line, drawn, 0.0625f));
    }

    [Fact]
    public void FarPatternPointsCostAtMostTwo()
    {
        // Pattern point far from every drawn point: e = ftol(min / (5·acc) + 1) capped at 2; min starts at 1.0.
        var pattern = new[] { P(0f, 0f), P(0f, 0f) };                // 9 points at the origin
        var drawn = Enumerable.Range(0, 10).Select(k => P(0.75f, k / 16f)).ToArray();
        // loop 1: each origin point: nearest drawn (0.75, 0) = 0.75 → ftol(0.75/0.3125 + 1) = 3 → 2: errors 18, total 18
        // loop 2: each drawn: distance ≥ 0.75 → ftol(≥ 12) → 3: errors 30, total 30 → score 0
        Assert.Equal(0f, GestureMatch.CompareGesture(pattern, drawn, 0.0625f));
    }

    [Fact]
    public void ComparePointIsNearestExpandedPointCappedAtOne()
    {
        Assert.Equal(0.25f, GestureMatch.CompareGesturePoint(Line, 0.5f, 0.25f));
        Assert.Equal(0.0625f, GestureMatch.CompareGesturePoint(Line, 0.25f, 0.0625f));
        Assert.Equal(1f, GestureMatch.CompareGesturePoint(Line, 0.5f, 3f));
        Assert.Equal(1f, GestureMatch.CompareGesturePoint(Array.Empty<GesturePoint>(), 0f, 0f));
    }

    [SkippableFact]
    public void RealFlipendoPatternPerfectAndShiftedTraces()
    {
        var reg = ClassRegistry.Load(TestData.RequireHP1());
        var flip = Gesture.LoadAll(reg).Single(g => g.Path == "HPBase.FlipPattern");
        var pattern = flip.Points.Select(p => P(p.X, p.Y, p.Z)).ToArray();
        Assert.Equal(20, pattern.Length);
        var o = new List<(float X, float Y)>();
        GestureMatch.ExpandPattern(pattern, o);
        var perfect = o.Select(p => P(p.X, p.Y)).ToArray();
        Assert.Equal(1f, GestureMatch.CompareGesture(pattern, perfect, 0.1f));
        // The same stroke shifted right: the score falls monotonically with the offset.
        float prev = 1f;
        foreach (float dx in new[] { 0.05f, 0.1f, 0.2f, 0.4f })
        {
            float s = GestureMatch.CompareGesture(pattern, perfect.Select(p => P(p.X + dx, p.Y)).ToArray(), 0.1f);
            Assert.True(s <= prev, $"dx {dx}: {s} > {prev}");
            prev = s;
        }
        Assert.True(prev < 0.5f);
    }
}
