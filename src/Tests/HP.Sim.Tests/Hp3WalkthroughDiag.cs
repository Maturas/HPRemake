using HP.Game.HP3;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.3 step 4 probe (HP_PROBE=1): the Hogwarts Express beat by beat — after the intro, harry is placed at each beat's
/// trigger; the probe logs the cut scenes that start/end, the cut-scene log and the unported functions reached per beat.
/// Output: the test log (and work\hp3play\walkthrough.txt).
/// </summary>
public class Hp3WalkthroughDiag
{
    readonly ITestOutputHelper _o;
    public Hp3WalkthroughDiag(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Walkthrough()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var sb = new System.Text.StringBuilder();
        void Log(string s) { _o.WriteLine(s); sb.AppendLine(s); }
        int logged = 0;
        var lastUnported = new Dictionary<string, int>();
        void Flush(string beat)
        {
            var lines = CutLog.Lines(w);
            for (; logged < lines.Count; logged++) Log("  cut: " + lines[logged]);
            foreach (var kv in Unported.Calls())
            {
                lastUnported.TryGetValue(kv.Key, out var n);
                if (kv.Value != n) Log($"  unported {kv.Key} +{kv.Value - n}");
                lastUnported[kv.Key] = kv.Value;
            }
        }
        string playing = null;
        void Step(int ticks, DeviceInput? inp = null)
        {
            for (int i = 0; i < ticks; i++)
            {
                host.Step(host.Tick, inp.HasValue ? new[] { inp.Value } : null);
                var p = KWCutScene.Playing(w)?.ScriptFileName;
                if (p != playing) { Log($"  t{w.Level.TimeSeconds:0.0}: cut scene {playing ?? "-"} -> {p ?? "-"}"); playing = p; }
            }
        }
        // Intro
        Step(60);
        for (int i = 0; i < 60 * 150 && KWCutScene.Playing(w) != null; i += 60) Step(60);
        Flush("intro");
        var harry = w.Level.PlayerHeroActor;
        var beats = (Environment.GetEnvironmentVariable("HP_BEATS") ?? "Trigger2,Trigger6,CutSceneTrigger6,Trigger20,Trigger31,Trigger22,Trigger19,Trigger25,Trigger0,CutSceneTrigger7,CutSceneTrigger3,CutSceneTrigger4,CutSceneTrigger1,CutSceneTrigger0").Split(',');
        foreach (var b in beats)
        {
            var t = w.Actors.FirstOrDefault(a => a != null && a.ObjectName == b);
            if (t == null) { Log($"beat {b}: no actor"); continue; }
            Log($"beat {b} ({t.GetType().Name} ev {t.Event}) at {t.Location}: harry from {harry.Location}");
            bool moved = harry.SetLocation(t.Location + new Vector(0, 0, 10));
            if (!moved) moved = HP.Game.HP3.kwGame.Hp3Game.FancySetLocation(harry, t.Location, true);
            Log($"  moved {moved} -> {harry.Location}");
            Step(30);
            for (int i = 0; i < 90 && KWCutScene.Playing(w) != null; i++) Step(60);
            Step(60);
            Flush(b);
            var hc = Hp3Game.GetHeroController(w);
            Log($"  after: harry {harry.Location} ctrl {hc?.GetStateName()} pawn {hc?.Pawn?.ObjectName} cut {KWCutScene.Playing(w)?.ScriptFileName}");
        }
        var dir = TestData.Work("hp3play");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "walkthrough.txt"), sb.ToString());
    }
}
