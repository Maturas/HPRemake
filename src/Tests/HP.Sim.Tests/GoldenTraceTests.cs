using System.Text;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Golden traces recorded on the original engine (work/ref/hp1/traces/m2, docs/specs/hp1-movement-traces.md):
/// replay each trace's inputs into the simulation on Lev_Tut1 and compare Harry's Location/Velocity per tick.
/// </summary>
public class GoldenTraceTests
{
    readonly ITestOutputHelper _o;
    public GoldenTraceTests(ITestOutputHelper o) { _o = o; }

    static string TracePath(string name)
    {
        var p = Path.Combine(TraceReplay.M2Dir, name + ".csv");
        Skip.IfNot(File.Exists(p), $"trace {name} not recorded");
        return p;
    }

    [SkippableFact]
    public void AllTracesReport()
    {
        Tut1.Registry();
        Skip.IfNot(Directory.Exists(TraceReplay.M2Dir), "no m2 traces");
        var sb = new StringBuilder();
        foreach (var f in Directory.GetFiles(TraceReplay.M2Dir, "*.csv").OrderBy(x => x))
        {
            try { sb.AppendLine(TraceReplay.Run(f).ToString()); }
            catch (Exception e) { sb.AppendLine($"{Path.GetFileNameWithoutExtension(f)}: {e.GetType().Name} {e.Message}"); }
        }
        _o.WriteLine(sb.ToString());
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "hp_sim_golden.txt"), sb.ToString());
    }

    /// <summary>Bit-exact Location every tick (and Velocity within 1 ulp-ish).</summary>
    [SkippableTheory]
    [InlineData("run_stop")] [InlineData("stand_idle")] [InlineData("wall90")] [InlineData("wall45")]
    [InlineData("jump_run")] [InlineData("jump_stand")] [InlineData("jump_wall")] [InlineData("jump_wall160_nomount")]
    [InlineData("fall_ledge64")] [InlineData("turn_run_keys")] [InlineData("turn_run_mouse")]
    public void ExactTraces(string name)
    {
        var r = TraceReplay.Run(TracePath(name));
        _o.WriteLine(r.ToString());
        Assert.Equal(r.Frames, r.ExactLoc);
        Assert.True(r.MaxVelErr <= 3.1e-5f, r.ToString());
        Assert.Equal(-1, r.SimMountFrame);
    }

    /// <summary>Within tolerance: stairs (≤ 1e-3 uu, last-bit drift on the ramp) and tut1_run_jump (CT_Box blocker, approximate sweep).</summary>
    [SkippableTheory]
    [InlineData("stairs_up_down", 1e-3f)]
    [InlineData("tut1_run_jump", 0.5f)]
    public void NearTraces(string name, float tol)
    {
        var r = TraceReplay.Run(TracePath(name));
        _o.WriteLine(r.ToString());
        Assert.True(r.MaxLocErr <= tol, r.ToString());
    }

    /// <summary>
    /// Ledge mounts: the native APawn::Mount fires on the original's frame; after it, Harry's climb (script state
    /// Mounting/MountFinish, not ported) takes over, so the comparison ends there.
    /// </summary>
    [SkippableTheory]
    [InlineData("mount32")] [InlineData("mount64")] [InlineData("mount96_32")] [InlineData("jump_mount96")] [InlineData("fall_mount160")]
    public void MountTraces(string name)
    {
        var r = TraceReplay.Run(TracePath(name));
        _o.WriteLine(r.ToString());
        Assert.Equal(r.RefMountFrame, r.SimMountFrame);
        Assert.True(r.FirstDivergeFrame < 0 || r.FirstDivergeFrame > r.RefMountFrame, r.ToString());
    }

    [SkippableTheory]
    [InlineData("run_stop")]
    public void Detail(string name)
    {
        var probe = Environment.GetEnvironmentVariable("HP_PROBE");
        Skip.If(probe == null, "manual probe");
        if (probe.Length > 1) name = probe;
        var sb = new StringBuilder();
        var r = TraceReplay.Run(TracePath(name), sb, -1);
        _o.WriteLine(r.ToString());
        _o.WriteLine(sb.ToString());
    }
}
