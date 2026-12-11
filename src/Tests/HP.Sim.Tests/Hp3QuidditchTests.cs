using System;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content8: HP3_Quidditch (GState070, from DracLoadQuidditch) and the next story step, HP3_GroundsDada at GState070.
/// The original's Quidditch level is a cut scene: the PlayerStart's event Cut_7010QuidDem_all plays 7010QuidDem_ALL
/// (NOBYPASS: the match in the rain, the Dementors, Harry's fall, the black dog), whose OnExit loads HP3_GroundsDADA;
/// there 7020PatronusIntro_Start (the PlayerStart of GState070) walks Harry to Lupin and loads HP3_Adv2ExpPatronum.
/// No player control on either (the hero is the cut scene's), so "by input" means: skip keys do not skip them.
/// </summary>
public class Hp3QuidditchTests
{
    readonly ITestOutputHelper _o;
    public Hp3QuidditchTests(ITestOutputHelper o) { _o = o; }

    internal static Hp3InsideHubTests.Run Load(ITestOutputHelper o, string map, string state)
    {
        HP.Game.HP3.Unported.Reset();
        var w = Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.Ue2GameStateOption = state;
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        Assert.True(host.AddPlayer(0));
        return new Hp3InsideHubTests.Run { w = w, host = host, controller = Hp3Game.GetHeroController(w), o = o };
    }

    /// <summary>The Quidditch match plays 7010QuidDem_ALL to its end (≈63 s) with the jump/fire buttons pressed throughout
    /// (NOBYPASS), sets GState070 and travels to HP3_GroundsDADA.</summary>
    [SkippableFact]
    public void Quid070_TheMatchCutScenePlaysToGroundsDada()
    {
        var r = Load(_o, "HP3_Quidditch", "GSTATE070");
        var press = new DeviceInput { Buttons = DeviceButtons.Jump | DeviceButtons.Fire };
        for (int i = 0; i < 60 * 120 && Hp3Game.PendingTravel(r.w) == null; i++) r.Step(new[] { i % 20 < 10 ? press : new DeviceInput() });
        _o.WriteLine($"end t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(",", r.Scenes)} travel {Hp3Game.PendingTravel(r.w)} state {r.w.Level.CurrentGameState}");
        Assert.Equal(new[] { "7010QUIDDEM_ALL" }, r.Scenes);
        Assert.True(r.w.Level.TimeSeconds > 55f, "NOBYPASS: the scene is not skipped");
        Assert.Equal("GState070", r.w.Level.CurrentGameState, ignoreCase: true);
        Assert.StartsWith("HP3_GroundsDADA", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>HP3_GroundsDada at GState070: 7020PatronusIntro_Start plays and loads HP3_Adv2ExpPatronum.</summary>
    [SkippableFact]
    public void Grounds070_PatronusIntroStartLoadsAdv2()
    {
        var r = Load(_o, "HP3_GroundsDada", "GSTATE070");
        for (int i = 0; i < 60 * 90 && Hp3Game.PendingTravel(r.w) == null; i++) r.Step(null);
        _o.WriteLine($"end t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(",", r.Scenes)} travel {Hp3Game.PendingTravel(r.w)}");
        Assert.True(r.Played("7020PatronusIntro_Start"));
        Assert.StartsWith("HP3_Adv2ExpPatronum", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Probe (HP_PROBE=1): PROBE_MAP at PROBE_STATE idled up to PROBE_SECONDS; events, scenes, unported calls
    /// (PROBE_ALL=1: every actor of the game state).</summary>
    [SkippableFact]
    public void Quid_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Quidditch";
        string state = Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE070";
        float secs = float.Parse(Environment.GetEnvironmentVariable("PROBE_SECONDS") ?? "150", System.Globalization.CultureInfo.InvariantCulture);
        var r = Load(_o, map, state);
        var w = r.w;
        foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState && (!a.Event.IsNone && (a is PlayerStart || a is CutSceneTrigger || a.Event.Text.StartsWith("Cut", StringComparison.OrdinalIgnoreCase)))))
            _o.WriteLine($"actor {a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} group {a.Group} at {a.Location}");
        if (Environment.GetEnvironmentVariable("PROBE_ALL") == "1")
        {
            var skip = new[] { "StaticMeshActor", "Light", "CutKeyPointMark", "LookTarget", "CutCamPosition", "PathNode", "Jellybean", "AIMarker", "BlockingVolume", "AntiPortalActor", "ZoneInfo", "Brush", "Note" };
            foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState && !skip.Contains(a.GetType().Name)).OrderBy(a => a.GetType().Name))
                _o.WriteLine($"all {a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} state {a.GetStateName()} at {a.Location} group {a.Group}");
        }
        foreach (var dm in w.Actors.OfType<DementorManager>())
            foreach (var wd in dm.WaveData)
                _o.WriteLine($"wave {dm.ObjectName}: n {wd.NumDementors} spawn {wd.DementorSpawnPointsTag} ev {wd.EventToSendWhenWaveCompleted} touch {wd.TouchDamage} freeze {wd.FreezeTimeLong} rad {wd.RadialMovementSpeed} acc {wd.AngularMovementAccel} max {wd.AngularMovementSpeedMax} min {wd.AngularMovementSpeedMin}");
        for (int i = 0; i < 60 * secs && Hp3Game.PendingTravel(w) == null; i++)
        {
            r.Step(null);
            if (i % 300 == 0) _o.WriteLine($"t{w.Level.TimeSeconds:0.0} {r.Where} state {w.Level.CurrentGameState}");
        }
        _o.WriteLine($"end t{w.Level.TimeSeconds:0.0} {r.Where} scenes {string.Join(",", r.Scenes)} travel {Hp3Game.PendingTravel(w)} state {w.Level.CurrentGameState}");
        foreach (var u in HP.Game.HP3.Unported.Calls().Take(80)) _o.WriteLine($"unported {u.Key} {u.Value}");
    }
}
