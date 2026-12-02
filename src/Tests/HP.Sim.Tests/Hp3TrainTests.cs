using HP.Game.HP3.Automation;
using HP.Sim;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.11: HP3_Adv1Express from the intro to the level change walked BY INPUT (no teleports): the
/// <see cref="Hp3ExpressRunThrough"/> by-input script (Hp3Autopilot between beats) through every compartment, cut scene,
/// the rat, the luggage, the climbs, the fights and the Dementor encounter to the 0180 DemExit ChangeLevel to
/// HP3_GroundsDADA. Log: work\hp3train\byinput.txt. Skips without HP3\.
/// </summary>
public class Hp3TrainTests
{
    readonly ITestOutputHelper _o;
    public Hp3TrainTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// H3.11: after the intro the player walks into the corridor and stands still; the trailing companions go idle
    /// (stateTrailLeadChar.HandleNonTrailingIdleAnim → stateRandomIdleAnim: a fidget, then IdleWander around the leader),
    /// and when the player runs off they trail again.
    /// </summary>
    [SkippableFact]
    public void Hp3Companions_IdleBesideAStandingPlayer()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        for (int i = 0; i < 60 * 150 && !(i > 120 && HP.Game.HP3.kwGame.KWCutScene.Playing(w) == null); i++) host.Step(host.Tick, null);
        var seen = new HashSet<string>();
        string Seen() => string.Join(" ", seen.OrderBy(s => s));
        void Watch()
        {
            foreach (var h in w.AllActors<HP.Game.HP3.HGame.HPHeroPawn>())
                if (h.Controller is HP.Game.HP3.kwGame.KWAIController c) seen.Add(c.GetStateName().Text);
        }
        for (int i = 0; i < 60; i++) { host.Step(host.Tick, new[] { new DeviceInput { aStrafe = -1f } }); Watch(); }   // out of the compartment door side
        for (int i = 0; i < 60 * 20; i++) { host.Step(host.Tick, null); Watch(); }
        _o.WriteLine($"intro over at t{w.Level.TimeSeconds:0.0}; idle: " + Seen());
        foreach (var h in w.AllActors<HP.Game.HP3.HGame.HPHeroPawn>())
            if (h.Controller is HP.Game.HP3.kwGame.KWAIController c)
                _o.WriteLine($"{h.ObjectName} wants {c.bTCWantsToMove} motionless {h.PawnMotionlessTimer:0.0} acc {h.Acceleration.Size():0} lead {c.LeadChar?.ObjectName} d {(c.LeadChar != null ? (c.LeadChar.Location - h.Location).Size() : 0):0} tol {c.Target2dTolerance} mount {h.IsMounting()} state {h.GetStateName()}");
        Assert.Contains("stateRandomIdleAnim", seen);
        seen.Clear();
        // the player runs down the corridor (the test player, as in the by-input run)
        var ap = new HP.Game.HP3.Automation.Hp3Autopilot(w, new[] { HP.Game.HP3.Automation.Hp3Autopilot.P(-1500f, -140f, 24f) });
        for (int i = 0; i < 60 * 4 && !ap.Done; i++) { var din = default(DeviceInput); ap.Think(ref din); host.Step(host.Tick, new[] { din }); Watch(); }
        _o.WriteLine("after running: " + Seen());
        Assert.Contains("stateTrailLeadChar", seen);
    }

    [SkippableFact]
    public void Hp3Express_ByInput_StartToFinish()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var run = new Hp3ExpressRunThrough(w, byInput: true);
        var shots = new List<string>();
        var harry = w.AllActors<HP.Game.HP3.HGame.harry>().Single();
        var hermione = w.AllActors<HP.Game.HP3.HGame.Hermione>().Single();
        var lupin = w.AllActors<HP.Game.HP3.HGame.Lupin>().Single();
        var departure = w.AllActors<HP.Sim.Engine.Actor>("DemIntroHer4").Single();
        bool checkedDeparture = false;
        int lupinCharged = 0;
        bool lupinReleased = false;
        while (run.Next() is DeviceInput inp)
        {
            host.Step(host.Tick, new[] { inp });
            for (string s; (s = run.TakeShot()) != null;) shots.Add($"{s}@{host.Tick}");
            if (lupin.Controller is HP.Game.HP3.kwGame.KWCutController cut && cut.ScriptFileName.Equals("0180ADV1DEMEXIT", StringComparison.OrdinalIgnoreCase))
            {
                if (lupin.Wand?.currentSpell is HP.Game.HP3.HGame.PatronumSpell charge && charge.IsInState("StateCharge"))
                {
                    lupinCharged++;
                    Assert.NotNull(charge.BodyChargeEffect);
                    Assert.Equal("SpellCast", lupin.AnimSequence.Text, ignoreCase: true);
                    Assert.False(lupin.CastChannelPose(0, out _, out _, out _, out _), "the cast-aim overlay masks the scripted animation");
                }
                if (lupin.Wand?.LastCastedSpell is HP.Game.HP3.HGame.PatronumSpell) lupinReleased = true;
            }
            if (!checkedDeparture && run.Has("0160ADV1DemIntro") && w.Level.PlayerHeroActor is HP.Game.HP3.HGame.Ron
                && HP.Game.HP3.kwGame.KWCutScene.Playing(w) == null)
            {
                checkedDeparture = true;
                Assert.True((hermione.Location - departure.Location).Size2D() < 60f, $"Hermione at {hermione.Location}, departure at {departure.Location}");
                Assert.Null(hermione.KWAIController.LeadChar);
                Assert.True(harry.IsInState("DementorEncounterCollapse"));
                Assert.Equal(HP.Sim.Engine.EPhysics.PHYS_None, harry.Physics);
            }
        }
        var sb = run.Log;
        sb.AppendLine($"students spawned {run.Students.Count}, seen walking {run.StudentsSeenWalking}; head turns {string.Join(" ", run.HeadTurns.Select(kv => kv.Key + ":" + kv.Value))}");
        sb.AppendLine($"side-steps {run.Sidesteps}; controller states {string.Join(" ", run.CompanionStates.OrderBy(x => x))}; objectives {string.Join(" ", run.Objectives)}");
        sb.AppendLine($"ticks {run.Ticks}; failure {run.Failure ?? "none"}; captures: {string.Join(", ", shots)}");
        foreach (var kv in HP.Game.HP3.Unported.Calls().OrderByDescending(k => k.Value).Take(60)) sb.AppendLine($"unported {kv.Key} x{kv.Value}");
        var dir = TestData.Work("hp3train");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "byinput.txt"), sb.ToString());
        _o.WriteLine(sb.ToString());
        Assert.Null(run.Failure);
        if (Environment.GetEnvironmentVariable("HP3_STOPAFTER") != null) return;
        Assert.True(run.Has("0020ADV1AloTut") && run.Alohomora, "Alohomora tutorial");
        Assert.Equal("HP3_GroundsDADA", run.Travel, ignoreCase: true);
        Assert.True(checkedDeparture, "Hermione's departure during the Dementor encounter was verified");
        Assert.True(lupinCharged >= 15, $"Lupin charged for {lupinCharged} ticks");
        Assert.True(lupinReleased, "Lupin released the charged Patronus at the cue");
        Assert.Equal(0, run.Sidesteps);   // every route walks clean (no snag side-steps)
        // H3.11: companions waiting in a corral wander and fidget (IdleWanderCorral, RandomIdleAnimCorral).
        Assert.Contains("IdleWanderCorral", run.CompanionStates);
        Assert.Contains("RandomIdleAnimCorral", run.CompanionStates);
        // H3.11: the cut scenes set the objectives (HPHud.SetObjective → harry.PlayerObjectiveDialogTag).
        Assert.Contains("MenuObjectives_1", run.Objectives);
        Assert.Contains("menuobjectives_26", run.Objectives);
        // H3.11 round 4: the corridor students (HPGenericStudentSpawner, Car1Route) spawn and walk into view.
        Assert.True(run.Students.Count >= 2, "students spawned");
        Assert.True(run.StudentsSeenWalking >= 1, "a student seen walking");
        // H3.11 round 4: head-look turns the speaker's neck during bump lines (HeadLookManager → SetBoneRotation).
        Assert.Contains(run.HeadTurns.Values, v => v > 3000);
        // FB1126 T16/T17: the 0080 chest and the chest in the cage by the save book open by Alohomora and spill beans.
        Assert.True(run.ChestBeans > 0, "0080 chest beans");
        Assert.True(run.Chest2Beans > 0, "caged chest beans (T17)");
        Assert.Equal(3, run.GesturesAtLockBox);   // T19: the leader's gesture and one per casting companion
        // H3.11: bump lines — the waiting companions' hints (CheckForDoCorralBumpLine) and lines when the player bumps.
        Assert.True(run.Log.ToString().Split('\n').Count(l => l.Contains("log: bump line ")) >= 2, "bump lines spoken");
        // H3.11: KWDecoration props animate when triggered — the Lumos cabinet opened (0115), the shaking luggage.
        var cabinet = w.Actors.OfType<HP.Game.HP3.kwGame.KWDecoration>().First(d => d.Tag == "Cut_0115ADV1Lumos");
        Assert.Equal("LumosCabinetOpen", cabinet.AnimSequence.Text);
        Assert.Contains(w.Actors.OfType<HP.Game.HP3.kwGame.KWDecoration>(), d => d.Tag == "AmbSuitcase3" && d.bAnimsStarted);
    }
}
