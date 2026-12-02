using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>FB1126 (agent hp3fb) manual probes: HP_PROBE=1. Not assertions.</summary>
public class Hp3FbDiag
{
    readonly ITestOutputHelper _o;
    public Hp3FbDiag(ITestOutputHelper o) { _o = o; }

    /// <summary>FB1126: the whole by-input Express route; per beat: the sounds asked for (by source class), the actors
    /// spawned (class, owner), and at each beat change the visible DT_Sprite actors (what the presentation draws as an
    /// editor icon). Written to work\logs\hp3fb\route_probe.txt.</summary>
    [SkippableFact]
    public void Probe_Route()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") != "1");
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w, byInput: true);
        var known = new HashSet<Actor>(w.Actors.Where(a => a != null));
        var placed = new HashSet<Actor>(known);
        var sb = new System.Text.StringBuilder();
        string beat = run.Beat;
        void Sprites()
        {
            foreach (var a in w.Actors.Where(a => a != null && !a.bDeleteMe && !a.bHidden && a.DrawType == EDrawType.DT_Sprite && !(a is Mover)))
                sb.AppendLine($"  sprite {(placed.Contains(a) ? "placed" : "SPAWNED")} {a.GetType().Name} {a.ObjectName} tex {a.Texture} owner {a.Owner?.ObjectName} base {a.Base?.ObjectName} at {a.Location}");
        }
        int tick = 0;
        while (run.Next() is DeviceInput inp)
        {
            host.Step(host.Tick, new[] { inp });
            run.TakeShot();
            tick++;
            if (run.Beat != beat)
            {
                sb.AppendLine($"t{tick} === end of {beat}");
                Sprites();
                if (beat.StartsWith("0070"))
                {
                    var rt = w.Actors.FirstOrDefault(a => a != null && a.ObjectName == "RictusempraTrigger0");
                    if (rt != null)
                        foreach (var a in w.Actors.Where(a => a != null && !a.bDeleteMe && (a.Location - rt.Location).Size() < 300f && !(a is Controller)))
                            sb.AppendLine($"  near {a.GetType().Name} {a.ObjectName} draw {a.DrawType}/{(byte)a.DrawType} hidden {a.bHidden} tex {a.Texture} mesh {a.Mesh} static {a.bStatic} tag {a.Tag} event {a.Event} d {(a.Location - rt.Location).Size():0}");
                }
                beat = run.Beat;
                sb.AppendLine($"t{tick} === {beat}");
            }
            foreach (var e in host.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Asset != null && !e.Asset.StartsWith("AllDialog", StringComparison.OrdinalIgnoreCase) && e.Asset.IndexOf("foot", StringComparison.OrdinalIgnoreCase) < 0)
                    sb.AppendLine($"t{tick} sound {e.Asset} on {e.Source?.GetType().Name} {e.Source?.ObjectName} vol {e.A:0.##} pitch {e.B:0.##} r {e.C}");
            foreach (var a in w.Actors)
                if (a != null && known.Add(a) && !(a is HP.Game.HP3.HGame.HPGenericStudent))
                    sb.AppendLine($"t{tick} spawn {a.GetType().Name} {a.ObjectName} owner {a.Owner?.ObjectName} draw {a.DrawType} hidden {a.bHidden} amb {a.AmbientSound}");
        }
        sb.AppendLine($"=== end {beat}, failure {run.Failure}");
        Sprites();
        var dir = Path.Combine(TestData.Work("logs"), "hp3fb");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "route_probe.txt"), sb.ToString());
        _o.WriteLine($"route done at t{tick}, failure {run.Failure}");
    }

    [SkippableFact]
    public void Probe_PadlockAnimsStruct()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") != "1");
        var game = TestData.RequireHP3();
        var reg = Unreal.Formats.Script.ClassRegistry.Load(game);
        var sc = reg.FindClass("AlohomoraPadLock");
        var defs = reg.GetDefaults(sc);
        foreach (var ep in defs.Effective)
            if (ep.Property.Name == "Anims" && ep.Property.Value is Unreal.Formats.Script.StructValue st)
                _o.WriteLine($"default Anims: {string.Join(", ", st.Fields.Select(kv => kv.Key + "=" + kv.Value))}");
        var pkg = game.Packages.Get("HP3_Adv1Express");
        foreach (var ex in pkg.Exports.Where(e => e.ClassName == "AlohomoraPadLock"))
        {
            var props = Unreal.Formats.Core.ObjectReader.ReadObject(pkg, ex, out _);
            var typed = reg.Decode(pkg, props, sc);
            foreach (var dp in typed.Items)
                _o.WriteLine($"{ex.Name} {dp.Name}[{dp.ArrayIndex}]: {(dp.Value is Unreal.Formats.Script.StructValue s2 ? string.Join(", ", s2.Fields.Select(kv => kv.Key + "=" + kv.Value)) : dp.Value?.ToString())}");
        }
    }

    [SkippableTheory]
    [InlineData("HP3_GroundsDADA", 60 * 60)]
    [InlineData("HP3_Ch1CarpeRetractum", 60 * 60)]
    public void Probe_DialoguePitch(string map, int ticks)
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") != "1");
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load(map, out var host);
        for (int i = 0; i < ticks; i++)
        {
            host.Step(host.Tick, null);
            foreach (var e in host.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Asset != null)
                    _o.WriteLine($"t{i} {e.Asset} on {e.Source?.GetType().Name} {e.Source?.ObjectName} vol {e.A} pitch {e.B} radius {e.C} slot {e.Slot} flags {e.Flags} srcTSP {e.Source?.TransientSoundPitch}");
        }
    }
}
