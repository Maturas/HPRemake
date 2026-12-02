using Psx.Formats.Strat;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

/// <summary>P1.3 round 6 (p1more): the transition wipe shapes (<see cref="PsxWipe"/>) and each game's kind numbering.</summary>
public class P13WipeTests
{
    readonly ITestOutputHelper _out;
    public P13WipeTests(ITestOutputHelper o) => _out = o;

    static StratVm Vm(PsxGame g)
    {
        var vm = P12LevelRuns.Boot(g, g == PsxGame.HP1 ? "T1L1M005.WAD" : "T1L4M001.WAD", out _);
        for (int f = 0; f < 20; f++) { PsxPad.Apply(vm, 0); vm.Frame(); }   // past the level's own fade-in
        return vm;
    }

    [SkippableTheory]
    [InlineData(PsxGame.HP1, 1, PsxWipeShape.Fade, 1)] [InlineData(PsxGame.HP1, 3, PsxWipeShape.Fade, 1)]
    [InlineData(PsxGame.HP1, 2, PsxWipeShape.Fade, -1)] [InlineData(PsxGame.HP1, 9, PsxWipeShape.Iris, 1)]
    [InlineData(PsxGame.HP1, 0xA, PsxWipeShape.Iris, -1)] [InlineData(PsxGame.HP1, 0xB, PsxWipeShape.Iris, 1)]
    [InlineData(PsxGame.HP1, 0xD, PsxWipeShape.Arch, 1)] [InlineData(PsxGame.HP1, 0xE, PsxWipeShape.Arch, -1)]
    [InlineData(PsxGame.HP1, 0xF, PsxWipeShape.Bolt, 1)] [InlineData(PsxGame.HP1, 0x10, PsxWipeShape.Bolt, -1)]
    [InlineData(PsxGame.HP2, 8, PsxWipeShape.Iris, 1)] [InlineData(PsxGame.HP2, 9, PsxWipeShape.Iris, -1)]
    [InlineData(PsxGame.HP2, 0xA, PsxWipeShape.Iris, 1)] [InlineData(PsxGame.HP2, 0xB, PsxWipeShape.Arch, 1)]
    [InlineData(PsxGame.HP2, 0xC, PsxWipeShape.Arch, -1)] [InlineData(PsxGame.HP2, 0xD, PsxWipeShape.Bolt, 1)]
    [InlineData(PsxGame.HP2, 0xE, PsxWipeShape.Bolt, -1)] [InlineData(PsxGame.HP2, 0xF, PsxWipeShape.None, 1)]
    public void TransitionKindsDrawEachGamesShape(PsxGame g, int kind, PsxWipeShape shape, int dir)
    {
        var vm = Vm(g);
        vm.StartTransition(kind);
        Assert.Equal(shape, vm.FadeShape);
        var quads = new List<PsxWipeVertex>();
        int v0 = vm.FadeValue, frames = 0;
        PsxWipe.Build(vm, quads);
        int expected = shape switch { PsxWipeShape.Iris => 64 * 4, PsxWipeShape.Arch => 22 * 4, PsxWipeShape.Bolt => 16 * 4, _ => 0 };
        Assert.Equal(expected, quads.Count);
        Assert.Equal(shape == PsxWipeShape.Fade && v0 < 0x100 ? v0 : shape == PsxWipeShape.Fade ? 256 : -1, vm.FadeDarken);
        while (vm.Ram.U32(StratVm.TransitionDone) == 0 && frames++ < 200) { PsxPad.Apply(vm, 0); vm.Frame(); }
        _out.WriteLine($"{g} kind {kind:X}: {shape}, start value {v0:X}, flag after {frames} frames, value {vm.FadeValue}");
        Assert.InRange(frames, 1, kind == 7 && g == PsxGame.HP2 ? 120 : 20);
        if (dir > 0) Assert.True(vm.FadeValue > 0x100);    // out: ends black
        else Assert.Equal(-1, vm.FadeValue);               // in: the callback is removed
    }

    /// <summary>The shapes' geometry: the iris's inner ring at radius (0x100 - v) / 2 (x 1.5 times), centre (0x100, 0x78);
    /// the arch's first point (0, 1600) at a quarter (s / 1024 = 0x100 / 1024) on the frame; HP2 gets the same tables
    /// (copied to the HP1 addresses by Hp2Layout).</summary>
    [SkippableTheory]
    [InlineData(PsxGame.HP1)] [InlineData(PsxGame.HP2)]
    public void WipeGeometryFollowsTheNativePrimitives(PsxGame g)
    {
        var vm = Vm(g);
        var q = new List<PsxWipeVertex>();
        vm.StartTransition(g == PsxGame.HP1 ? 9 : 8);   // iris out, value 0
        PsxWipe.Build(vm, q);
        // segment 8, first quad v0 = P0(8): angle 8 * 0x80 = 0x400 (sin 1.0, cos 0): x = 128 * 1.5 + 256, y = 0x78
        Assert.Equal(448, q[8 * 8].X); Assert.Equal(0x78, q[8 * 8].Y); Assert.Equal(255, q[8 * 8].Grey);
        Assert.Equal(0, q[8 * 8 + 6].Grey);   // the soft edge's inner ring
        vm.StartTransition(g == PsxGame.HP1 ? 0xD : 0xB);   // arch out, value 0
        PsxWipe.Build(vm, q);
        // point 0 (0, 1600): quad 2 of point 0, v0 = s·P0 = (0, 400) -> x 256, y = -(400 >> 1) - (400 >> 3) + 0x80
        Assert.Equal(256, q[4].X); Assert.Equal(-200 - 50 + 0x80, q[4].Y); Assert.Equal(0, q[4].Grey);
        vm.StartTransition(g == PsxGame.HP1 ? 0xF : 0xD);   // bolt out
        PsxWipe.Build(vm, q);
        // entry 0, p0 (-500, 1300) at a quarter: x = -125 + 256, y = -(325 >> 1) - (325 >> 3) + 0x80 (shorts, arithmetic shifts)
        Assert.Equal(131, q[0].X); Assert.Equal((short)(-325 >> 1) + (short)(-325 >> 3) + 0x80, q[0].Y);
    }
}
