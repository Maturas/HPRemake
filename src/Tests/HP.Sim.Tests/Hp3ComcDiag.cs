using System;
using System.Linq;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>hp3content4 probes (HP_PROBE=1) for HP3_COMC (Buckbeak's flight). Output: work\logs\sim\hp3_comc_*.txt.</summary>
public class Hp3ComcDiag
{
    readonly ITestOutputHelper _o;
    public Hp3ComcDiag(ITestOutputHelper o) { _o = o; }

    static void Write(string file, System.Collections.Generic.IEnumerable<string> lines)
    {
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, file), lines);
    }

    /// <summary>The course: path markers by chain from each PathManager's start, rings, triggers (PROBE_STATE, default GSTATE040).</summary>
    [SkippableFact]
    public void Layout()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string state = Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE040";
        HP.Game.HP3.Unported.Reset();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_COMC");
        w.Ue2GameStateOption = state;
        w.BeginPlay();
        var lines = new System.Collections.Generic.List<string>();
        var markers = w.Actors.OfType<PathMarker>().ToList();
        foreach (var pm in w.Actors.OfType<PathManager>())
        {
            lines.Add($"== {pm.ObjectName} tag {pm.Tag} start {pm.StartingPathTag} end {pm.EndingPathTag} inState {pm.bInCurrentGameState} active {pm.bActive}");
            var m = markers.FirstOrDefault(x => x.Tag == pm.StartingPathTag);
            for (int i = 0; m != null && i < 200; i++)
            {
                lines.Add($"  {m.ObjectName} tag {m.Tag} event {m.Event} at {m.Location} r {m.CollisionRadius} h {m.CollisionHeight} speed {m.fSpeedModifier} scale {m.bUsePathSizeScalingForDirection}");
                if (m.Tag == pm.EndingPathTag || m.Event.IsNone) break;
                var next = markers.FirstOrDefault(x => x.Tag == m.Event);
                m = next;
            }
        }
        foreach (var r in w.Actors.OfType<HippoRing>().OrderBy(r => r.ObjectName.ToString()))
            lines.Add($"ring {r.ObjectName} tag {r.Tag} at {r.Location} rot {r.Rotation} r {r.CollisionRadius} w {r.CollisionWidth} h {r.CollisionHeight} type {r.CollideType} paths [{string.Join(",", r.PathManagerTags.Where(t => !t.IsNone))}] pts {r.iPointValue} boost {r.boostAmount} inState {r.bInCurrentGameState} coll {r.bCollideActors}");
        foreach (var a in w.Actors.Where(a => a is Trigger || a is HippoFlyGame || a is AviforPawn || a is PlayerStart))
            lines.Add($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} at {a.Location} rot {a.Rotation} r {a.CollisionRadius} w {a.CollisionWidth} h {a.CollisionHeight} type {a.CollideType} inState {a.bInCurrentGameState} coll {a.bCollideActors}");
        Write($"hp3_comc_layout_{state}.txt", lines);
        _o.WriteLine($"{lines.Count} lines");
    }

    /// <summary>Every in-state actor of a map (PROBE_MAP, PROBE_STATE) whose name, tag, event or class contains one of
    /// PROBE_FILTER's comma-separated words. Output: hp3_find_{map}_{state}.txt.</summary>
    [SkippableFact]
    public void Find()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_InsideHub";
        string state = Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE060";
        var words = (Environment.GetEnvironmentVariable("PROBE_FILTER") ?? "6180,6150,6170").Split(',', StringSplitOptions.RemoveEmptyEntries);
        HP.Game.HP3.Unported.Reset();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.Ue2GameStateOption = state;
        w.BeginPlay();
        var lines = new System.Collections.Generic.List<string>();
        foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState))
        {
            string s = $"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event}";
            if (!words.Any(x => s.Contains(x, StringComparison.OrdinalIgnoreCase))) continue;
            string extra = a is ChangeLevelTrigger cl ? $" -> {cl.NewMapName}" : a is Trigger t ? $" {t.TriggerType} once {t.bTriggerOnceOnly}" : "";
            lines.Add($"{s} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight} coll {a.bCollideActors} state {a.GetStateName()}{extra}");
        }
        Write($"hp3_find_{map}_{state}.txt", lines);
        _o.WriteLine(string.Join("\n", lines));
    }
}
