using HP.Game.HP1.HarryPotter;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>K5 (owner 2026-11-13, not the original, World option Harry.DeepFallScreamOption): no scream on ordinary jumps.</summary>
public class K5FallScreamTests
{
    readonly ITestOutputHelper _o;
    public K5FallScreamTests(ITestOutputHelper o) { _o = o; }

    static int Screams(World w, Harry h, int ticks, Func<int, InputFrame> input)
    {
        int n = 0;
        for (int t = 0; t < ticks; t++)
        {
            w.SetInput(0, input(t));
            w.Tick(MagicHarness.Dt);
            foreach (var e in w.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Source == h && e.Asset.EndsWith("falldeep2", StringComparison.OrdinalIgnoreCase)) n++;
        }
        return n;
    }

    [SkippableFact]
    public void OrdinaryJumpsDoNotScreamDeepFallsDo()
    {
        var w = MagicHarness.LoadTut1(out var h);
        w.SetOption(Harry.DeepFallScreamOption, true);
        MagicHarness.Place(w, h, Tut1.StartLocation, Tut1.StartYaw);
        var jump = InputMapping.ToUE1(new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump }, MagicHarness.Dt);
        var run = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, MagicHarness.Dt);
        var runJump = InputMapping.ToUE1(new DeviceInput { aForward = 1f, Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump }, MagicHarness.Dt);
        // Standing and running jumps.
        int jumps = Screams(w, h, 240, t => t % 80 == 5 ? jump : InputFrame.Empty);
        jumps += Screams(w, h, 120, t => t % 60 == 5 ? runJump : run);
        _o.WriteLine($"screams on ordinary jumps: {jumps}");
        Assert.Equal(0, jumps);
        // A deep fall: dropped 600 units above the start.
        MagicHarness.Place(w, h, Tut1.StartLocation + new Vector(0f, 0f, 600f), Tut1.StartYaw);
        h.SetPhysics(EPhysics.PHYS_Falling);
        h.PlayInAir();
        int deep = Screams(w, h, 120, t => InputFrame.Empty);
        _o.WriteLine($"screams on the deep fall: {deep}");
        Assert.Equal(1, deep);
    }
}
