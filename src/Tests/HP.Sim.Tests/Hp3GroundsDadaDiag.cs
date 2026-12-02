using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H3.4 probe (HP_PROBE=1): what HP3_GroundsDADA does from its start — scenes, triggers, unported calls.</summary>
public class Hp3GroundsDadaDiag
{
    readonly ITestOutputHelper _o;
    public Hp3GroundsDadaDiag(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Probe()
    {
        Skip.If(System.Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = System.Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_GroundsDADA";
        var w = Hp3CutSceneTests.Load(map, out var host);
        var lines = new System.Collections.Generic.List<string>();
        foreach (var c in w.AllActors<KWCutScene>()) lines.Add($"scene {c.ObjectName} file {c.ScriptFileName} event {c.Event} tag {c.Tag}");
        var classes = w.Actors.Where(a => a != null).GroupBy(a => a.GetType().Name).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} x{g.Count()}");
        lines.Add("classes: " + string.Join(", ", classes.Take(80)));
        foreach (var t in w.Actors.OfType<Trigger>()) lines.Add($"trigger {t.GetType().Name} {t.ObjectName} at {t.Location} event {t.Event} tag {t.Tag} state {t.GetStateName()}");
        lines.Add($"game state {w.Level.CurrentGameState} (default {w.Level.DefaultGameState})");
        foreach (var a in w.Actors)
            if (a != null && (a.ExcludeFromGameStates.Count > 0 || !a.bInCurrentGameState))
                lines.Add($"gstate {a.ObjectName} in {a.bInCurrentGameState} group {a.Group} exclude [{string.Join(",", a.ExcludeFromGameStates)}]");
        var harry = w.Level.PlayerHeroActor;
        lines.Add($"harry {harry?.ObjectName} at {harry?.Location}");
        string lastScene = null;
        for (int i = 0; i < 60 * 200; i++)
        {
            host.Step(host.Tick, null);
            var p = KWCutScene.Playing(w);
            string n = p?.ScriptFileName;
            if (n != lastScene) { lines.Add($"t {i / 60f:0.0}: scene {n ?? "-"}"); lastScene = n; }
            if (i % 60 == 0 && System.Environment.GetEnvironmentVariable("PROBE_CAM") != null)
            {
                var cam = w.AllActors<BaseCam>().FirstOrDefault();
                var lup = w.Actors.FirstOrDefault(a => a is Pawn && a.Tag == "Lupin");
                lines.Add($"cam t {i / 60} {cam?.Location} rot {cam?.Rotation.Pitch},{cam?.Rotation.Yaw} target {cam?.CamTarget?.Location} lupin {lup?.ObjectName} {lup?.Location} h {lup?.CollisionHeight} phys {lup?.Physics} anim {lup?.AnimSequence}");
            }
        }
        lines.Add($"harry end {harry?.Location} controller {host.ControllerOf(0)?.GetStateName()} travel {Hp3Game.PendingTravel(w)}");
        foreach (var l in CutLog.Lines(w)) lines.Add("cut: " + l);
        foreach (var kv in HP.Game.HP3.Unported.Calls().OrderByDescending(k => k.Value)) lines.Add($"unported {kv.Key} x{kv.Value}");
        var path = System.IO.Path.Combine(TestData.RepoRoot, "work", "hp3dev5", map.ToLowerInvariant() + "_probe.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        System.IO.File.WriteAllLines(path, lines);
        _o.WriteLine(path);
    }
}
