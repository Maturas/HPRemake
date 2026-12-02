using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hog2;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>
/// The trace agent's Chapter 2 findings (docs/specs/hp1-ch2-traces.md §3) checked on the port: what the original does
/// on the real maps that a reading of the scripts alone could get wrong. Hagrid staying in his hut until CutScene5 is
/// checked by the f1_* goldens (M42GoldenTests: his traced location and the card / no-card cut scenes).
/// </summary>
public class M42FindingsTests
{
    readonly ITestOutputHelper _o;
    public M42FindingsTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Lev2_Inc_A's three JumpLineTriggers keep the class default bEnabled = False (the map does not set it), so Harry
    /// running across one does not jump (inca_jump).
    /// </summary>
    [SkippableFact]
    public void IncAJumpLinesAreDisabled()
    {
        var w = M42SystemsTests.LoadMap("Lev2_Inc_A", out var h);
        var lines = w.AllActors<JumpLineTrigger>().ToList();
        Assert.Equal(3, lines.Count);
        Assert.All(lines, l => Assert.False(l.bEnabled));
        // Harry placed just behind a line facing it, then moved across: no jump.
        var l0 = lines[0];
        var facing = JumpLineTrigger.GetFacing(l0);
        w.FarMoveActor(h, l0.Location - facing * 20f, false, false);
        h.Rotation = h.DesiredRotation = l0.Rotation;
        Run(w, 5);
        h.OldLocation = h.Location;
        w.MoveActor(h, facing * 40f, h.Rotation, out _);
        l0.Tick(1f / 60f);
        Assert.NotEqual(EPhysics.PHYS_Falling, h.Physics);
    }

    /// <summary>
    /// The Devil's Snare encounter is never started on Lev2_Inc_A: no actor names its tag as Event (the plants are fought
    /// directly; inca_snare), so the boss encounter and its growth timer do not run.
    /// </summary>
    [SkippableFact]
    public void IncASnareEncounterIsNeverTriggered()
    {
        var w = M42SystemsTests.LoadMap("Lev2_Inc_A", out var h);
        var dse = w.AllActors<DevilsSnareEncounter>().Single();
        Assert.False(dse.Tag.IsNone);
        Assert.DoesNotContain(w.Actors, a => a != null && a != dse && a.Event == dse.Tag);
        foreach (var cs in w.AllActors<CutScene>())
            Assert.DoesNotContain(cs.Cast, c => c.actorName != null && string.Equals(c.actorName.ToString(), dse.ObjectName.Text, StringComparison.OrdinalIgnoreCase));
        Run(w, 60 * 10);
        Assert.False(dse.bGrowing);
        Assert.Null(h.BossTarget);
    }

    /// <summary>
    /// FireSeedTrigger0 (Lev2_fire1, 18 seeds) counts the seeds collected after Harry touched it, not his bag: with 10
    /// seeds already at the touch, 17 more do nothing and the 18th fires its Event (TurnOnWizardCard; f1_card_hatch /
    /// f1_nocard).
    /// </summary>
    [SkippableFact]
    public void FireSeedTriggerCountsSeedsCollectedAfterTheTouch()
    {
        var w = M42SystemsTests.LoadMap("Lev2_fire1", out var h);
        var trig = (FireSeedTrigger)w.FindActor("FireSeedTrigger0");
        Assert.Equal(18, trig.iNumSeedsToCollect);
        h.iFireSeedCount = 10;
        trig.Activate(h, h);
        Assert.True(trig.IsInState("Active"));
        h.iFireSeedCount = 10 + 17;
        Run(w, 3);
        Assert.False(trig.bDeleteMe);
        h.iFireSeedCount = 10 + 18;
        Run(w, 3);
        Assert.True(trig.bDeleteMe);
    }
}
