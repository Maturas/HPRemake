using HP.Game.HP3.Automation;
using HP.Sim;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.3 part 5/6: HP3_Adv1Express from the intro to the level change, beat by beat in the simulation (single player).
/// The script is <see cref="Hp3ExpressRunThrough"/> (shared with the Unity PlayMode run-through and the player's
/// -hp3runthrough capture): the player is placed at each beat's trigger and does what the beat asks with the real input
/// path (aims with the camera and casts, touches pickups). Each beat's outcome is checked (the cut scene it starts, the
/// gate it opens); the run ends with the 0180 DemExit ChangeLevel to HP3_GroundsDADA. Log: work\hp3dev2\runthrough.txt.
/// Skips without HP3\.
/// </summary>
public class Hp3RunThroughTests
{
    readonly ITestOutputHelper _o;
    public Hp3RunThroughTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Hp3Express_StartToFinish()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var run = new Hp3ExpressRunThrough(w);
        var shots = new List<string>();
        while (run.Next() is DeviceInput inp)
        {
            host.Step(host.Tick, new[] { inp });
            for (string s; (s = run.TakeShot()) != null;) shots.Add($"{s}@{host.Tick}");
        }
        var sb = run.Log;
        sb.AppendLine($"ticks {run.Ticks}; captures: {string.Join(", ", shots)}");
        foreach (var kv in HP.Game.HP3.Unported.Calls().OrderByDescending(k => k.Value).Take(40)) sb.AppendLine($"unported {kv.Key} x{kv.Value}");
        var dir = TestData.Work("hp3dev2");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "runthrough.txt"), sb.ToString());
        _o.WriteLine(sb.ToString());
        Assert.Null(run.Failure);
        Assert.True(run.Has("0020ADV1AloTut") && run.Alohomora, "Alohomora tutorial");
        Assert.True(run.Has("0115ADV1Lumos"), "the lock box opened with the companions (0115 Lumos)");
        Assert.True(run.Has("0127ADV1PixieExit"), "the flying books were beaten (PoxieManager → PixieExit)");
        Assert.True(run.Has("0157ADV1MBOMVictory"), "the Monster Book was beaten");
        Assert.Equal("HP3_GroundsDADA", run.Travel, ignoreCase: true);
        // H3.3 part 6: Ron and Hermione join both fights through their combat controllers.
        Assert.True(run.CompanionShots.TryGetValue("0120-0127 flying books", out int books) && books > 0, "companions shoot the flying books");
        Assert.True(run.CompanionShots.TryGetValue("0150 monster book", out int pages) && pages > 0, "companions shoot the Monster Book's pages");
    }
}
