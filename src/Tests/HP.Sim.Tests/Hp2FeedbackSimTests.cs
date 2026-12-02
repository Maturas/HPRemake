using System.Diagnostics;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Owner feedback L1–L8 (H2.md, first HP2 build), the simulation side: Harry's footstep/landing sounds (L6), his cast
/// channel state (L3), and what a Grandstaircase_hub tick costs with and without the collider grid (L1, report only).
/// </summary>
[Collection("Collider grid configuration")]
public class Hp2FeedbackSimTests
{
    readonly ITestOutputHelper _o;
    public Hp2FeedbackSimTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Ch1Rictusempra after the arrival scene: run (footsteps of the floor's surface set), jump (landing sound when he
    /// lands), aim (the cast channel loops CastAim while HarryAnimType is AT_Combine).
    /// </summary>
    [SkippableFact]
    public void Ch1FootstepsLandingAndCastChannel()
    {
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" };
        var sounds = new List<(int f, string s)>();
        bool combineWithAim = false;
        H24TransitionTests.Leg("Ch1Rictusempra", travel, 40, 2960, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [2420] = run => { var h = (harry)run.Host.PawnOf(0); h.AddToSpellBook(typeof(spellRictusempra)); h.AddToSpellBook(typeof(spellFlipendo)); },
        }, (run, f) =>
        {
            foreach (var e in run.Host.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Source is harry) sounds.Add((f, e.Asset));
            var h = (harry)run.Host.PawnOf(0);
            if (f > 2905 && h.HarryAnimType == EAnimType.AT_Combine && h.HarryAnimChannel?.AnimSequence.ToString() == "CastAim") combineWithAim = true;
        }, f => new List<DeviceInput> { new DeviceInput {
            aForward = f >= 2500 && f < 2560 ? 1f : 0f,
            Buttons = (f >= 2600 && f < 2602) ? DeviceButtons.Jump : (f >= 2900 && f < 2960) ? DeviceButtons.AltFire : 0,
            Pressed = f == 2600 ? DeviceButtons.Jump : f == 2900 ? DeviceButtons.AltFire : 0 } });
        foreach (var (f, s) in sounds.Where(x => x.f > 2400)) _o.WriteLine($"{f} {s}");
        Assert.Contains(sounds, x => x.f > 2500 && x.s.StartsWith("HPSounds.FootSteps.HAR_foot_"));
        Assert.Contains(sounds, x => x.f > 2600 && x.s.StartsWith("HPSounds.FootSteps.HAR_landing_"));
        Assert.True(combineWithAim, "aiming: the cast channel loops CastAim with HarryAnimType AT_Combine");
    }

    /// <summary>L1 report: ms per Grandstaircase_hub tick, collider grid off and on (interleaved, three rounds).</summary>
    [SkippableFact]
    public void GrandStaircaseGridCost()
    {
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020", ["PreviousLevelName"] = "Entryhall_hub" };
        var res = new Dictionary<bool, List<double>> { [false] = new List<double>(), [true] = new List<double>() };
        try
        {
            for (int rep = 0; rep < 3; rep++)
                foreach (var g in new[] { false, true })
                {
                    World.ColliderGridEnabled = g;
                    var r = H24TransitionTests.Leg("Grandstaircase_hub", travel, 0, 300, null, null, null, f => new List<DeviceInput>());
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < 600; i++) r.Host.Step(r.Host.Tick, null);
                    sw.Stop();
                    res[g].Add(sw.Elapsed.TotalMilliseconds / 600);
                }
        }
        finally { World.ColliderGridEnabled = true; }
        foreach (var kv in res) _o.WriteLine($"grid {(kv.Key ? "on " : "off")}: {string.Join(", ", kv.Value.Select(v => v.ToString("0.00")))} ms/tick (best {kv.Value.Min():0.00})");
    }
}
