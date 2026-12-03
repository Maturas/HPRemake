using System;
using System.Linq;
using HP.Game.HP3;
using Unreal.Formats.Tests;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.12: HP3_InsideHub in GState010 — the castle hub the Carpe Retractum challenge returns to
/// (0700Ch1Chal_InsHubDoor_010: SetGameState GState010, ChangeLevel HP3_InsideHub).
/// </summary>
public class Hp3InsideHubTests
{
    readonly ITestOutputHelper _o;
    public Hp3InsideHubTests(ITestOutputHelper o) { _o = o; }

    /// <summary>The hub as the travel from the challenge loads it: the game state carried in the URL (?GameState=).</summary>
    internal static World Load(string gameState, out SimHost host, int players = 1)
    {
        HP.Game.HP3.Unported.Reset();
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_InsideHub");
        w.Ue2GameStateOption = gameState;
        w.BeginPlay();
        host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s), $"slot {s} could not join");
        return w;
    }

    /// <summary>Probe (HP_PROBE=1): the GState010 hub after its opening scenes — the cut scenes that played, the hero, and
    /// the in-state cut-scene triggers, level changes and spell triggers by distance. Output: work\logs\sim\hp3_insidehub_010.txt.</summary>
    [SkippableFact]
    public void Probe010()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Load("GSTATE010", out var host);
        var lines = new System.Collections.Generic.List<string> { $"state {w.Level.CurrentGameState}" };
        var started = new System.Collections.Generic.List<string>();
        for (int t = 0; t < 60 * 180; t++)
        {
            host.Step(host.Tick, null);
            var p = KWCutScene.Playing(w)?.ScriptFileName;
            if (p != null && !started.Contains(p)) { started.Add(p); lines.Add($"t{t / 60f:0.0} scene {p}"); }
            if (t > 120 && p == null && t % 60 == 0 && started.Count > 0 && KWCutScene.Playing(w) == null) break;
        }
        var hc = Hp3Game.GetHeroController(w);
        var hero = hc?.Pawn;
        lines.Add($"hero {hero?.GetType().Name} {hero?.ObjectName} at {hero?.Location} ctrl {hc?.GetStateName()} travel {Hp3Game.PendingTravel(w)}");
        foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState && (a is CutSceneTrigger || a is ChangeLevelTrigger || a is SpellTrigger || a.GetType().Name.Contains("Trigger") && a.Event.ToString().StartsWith("Cut", StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(a => hero == null ? 0 : (a.Location - hero.Location).Size()))
        {
            string extra = a is ChangeLevelTrigger cl ? $" -> {cl.NewMapName}" : "";
            lines.Add($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} group {a.Group} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight} dist {(hero == null ? 0 : (a.Location - hero.Location).Size()):0}{extra}");
        }
        void Pawns(string when)
        {
            foreach (var p in w.Actors.OfType<KWPawn>().Where(p => p.bInCurrentGameState && !p.bHidden && hero != null && (p.Location - hero.Location).Size() < 1500f))
                lines.Add($"{when}: {p.GetType().Name} {p.ObjectName} tag {p.Tag} at {p.Location} state {p.GetStateName()} ctrl {p.Controller?.GetType().Name} {p.Controller?.GetStateName()}");
        }
        Pawns("after scenes");
        for (int t = 0; t < 60 * 15; t++) host.Step(host.Tick, null);
        Pawns("15 s later");
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "hp3_insidehub_010.txt"), lines);
        _o.WriteLine(string.Join("\n", lines.Take(60)));
    }
}
