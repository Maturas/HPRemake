using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.3: HP3's cut-scene interpreter (kwGame.CutFactory / KWCutScene / KWCutControllerII and the KWACTION_* actions) on
/// HP3_Adv1Express: the PlayerStart event starts 0010Intro, it plays its threads (camera fly-tos, dialogue with
/// ScriptTimes durations, cues) and hands control back to Harry. Skips without HP3\.
/// </summary>
public class Hp3CutSceneTests
{
    [SkippableTheory]
    [InlineData("GSTATE075")]
    [InlineData(null)]
    public void BuckbeakStorySceneTravelsToTheShack(string gameState)
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_BuckyExecuted", gameState);
        r.Idle(60 * 300, () => !string.IsNullOrEmpty(Hp3Game.PendingTravel(r.w)));
        Assert.True(r.Played("8180BuckExecuted") || r.Played("8180BuckExecuted_02Temp"), $"Buckbeak story scene should play: {r.Where}");
        Assert.StartsWith("HP3_Adv5Shack", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
        var shack = Hp3InsideHubTests.StartMap(_o, "HP3_Adv5Shack", r.w.Level.CurrentGameState);
        Assert.True(shack.Played("8600ADV5INTRO"), $"The Shrieking Shack intro should play: {shack.Where}");
        shack.WaitScenes();
        Assert.NotNull(shack.Hero);
        Assert.Null(KWCutScene.Playing(shack.w));
        var stairs = shack.w.FindActor("CutSceneTrigger9");
        Hp3GlaciusTests.WalkTo(shack, stairs.Location, "reach the stairs in the Shrieking Shack", () => shack.Played("8605ADV5stairs"), 60 * 25);
        shack.WaitScenes();
        var skeletons = shack.w.FindActor("CutSceneTrigger1");
        Hp3GlaciusTests.WalkTo(shack, skeletons.Location, "enter the Shrieking Shack's first fight", () => shack.Played("8610ADV5IntroSkele"), 60 * 35);
    }

    readonly ITestOutputHelper _o;
    public Hp3CutSceneTests(ITestOutputHelper o) { _o = o; }

    [SkippableTheory]
    [InlineData("HP3_InsideHub", 3, 1800)]
    [InlineData("HP3_Adv1Express", 1, 150)]
    public void SaveInCutsceneResumesTheSameActions(string map, int players, int saveTick)
    {
        var world = Load(map, out var host, players);
        while (host.Tick < saveTick) host.Step(host.Tick, null);
        var scene = Assert.IsType<KWCutScene>(KWCutScene.Playing(world));
        Assert.Contains(scene.CutControllers, controller => controller is KWCutControllerII { CurrentAction: not null });

        var saved = host.Snapshot();
        int end = saveTick + 600;
        while (host.Tick < end) host.Step(host.Tick, null);
        var expected = host.Snapshot();

        host.Restore(saved);
        Assert.True(saved.AsSpan().SequenceEqual(host.Snapshot()), "The active cutscene should round-trip");
        while (host.Tick < end) host.Step(host.Tick, null);
        Assert.True(expected.AsSpan().SequenceEqual(host.Snapshot()), "The resumed cutscene should advance identically");
    }

    [SkippableFact]
    public void OldCutsceneSaveRebuildsTheActionList()
    {
        var world = Load("HP3_InsideHub", out var host, players: 3);
        while (host.Tick < 1800) host.Step(host.Tick, null);
        var scene = Assert.IsType<KWCutScene>(KWCutScene.Playing(world));
        foreach (var controller in scene.CutControllers) controller.Actions.Clear();
        var legacy = host.Snapshot();

        host.Restore(legacy);
        for (int tick = 0; tick < 60 * 120 && KWCutScene.Playing(world) != null; tick++) host.Step(host.Tick, null);
        Assert.Null(KWCutScene.Playing(world));
        for (int slot = 0; slot < 3; slot++) Assert.NotNull(host.PlayerPawnOf(slot));
    }

    [SkippableFact]
    public void ShriekingShackDirectStartPlaysItsIntro()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Adv5Shack", null);
        Assert.True(r.Played("8600ADV5INTRO"), $"The Shrieking Shack intro should play from Level Select: {r.Where}");
    }

    internal static World Load(string map, out SimHost host, int players = 1)
    {
        HP.Game.HP3.Unported.Reset();
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.BeginPlay();
        host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s), $"{map}: slot {s} could not join");
        return w;
    }

    /// <summary>
    /// 0010Intro: the CutFactory builds the scenes, the PlayerStart event starts the intro (camera, Harry, Ron, Hermione,
    /// Lupin, Sirius … threads), the subtitle shows lines from HPdialog.int, the scene ends by itself, harry is back with
    /// his HarryController in PlayerWalking and Ron/Hermione got their OnExit "follow Harry".
    /// </summary>
    [SkippableFact]
    public void Hp3Intro_PlaysAndHandsControlBack()
    {
        var w = Load("HP3_Adv1Express", out var host);
        var harry = w.Level.PlayerHeroActor;
        Assert.NotNull(harry);
        KWCutScene intro = null;
        bool sawSubtitle = false, sawPlaying = false;
        int endTick = -1;
        float maxFov = 0, minFov = 999;
        for (int i = 0; i < 60 * 240; i++)
        {
            host.Step(host.Tick, null);
            intro ??= System.Linq.Enumerable.FirstOrDefault(w.AllActors<KWCutScene>(), c => c.ScriptFileName == "0010INTRO");
            var playing = KWCutScene.Playing(w);
            if (playing != null) sawPlaying = true;
            var hc = Hp3Game.GetHeroController(w);
            var hud = Hp3Game.HudOf(hc);
            if (!string.IsNullOrEmpty(hud?.CutTextController?.strText)) sawSubtitle = true;
            if (hc != null) { maxFov = Math.Max(maxFov, hc.FovAngle); minFov = Math.Min(minFov, hc.FovAngle); }
            if (sawPlaying && playing == null && endTick < 0) { endTick = i; break; }
        }
        foreach (var l in CutLog.Lines(w)) _o.WriteLine(l);
        foreach (var kv in HP.Game.HP3.Unported.Calls()) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.NotNull(intro);
        Assert.True(sawPlaying, "0010Intro never played");
        Assert.True(endTick > 0, "0010Intro did not end within 240 s");
        _o.WriteLine($"intro ended after {endTick / 60f:0.0} s; FOV range {minFov}..{maxFov}");
        Assert.True(sawSubtitle, "no subtitle text was shown");
        foreach (var p in w.AllActors<KWPawn>()) if (p.Tag == "Ron" || p.Tag == "Hermione" || p.Tag == "harry") _o.WriteLine($"at intro end: {p.ObjectName} {p.Location} phys {p.Physics}");
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        var c = Assert.IsType<HarryController>(host.ControllerOf(0));
        Assert.Same(harry, c.Pawn);
        Assert.Equal("PlayerWalking", c.GetStateName().ToString());
        Assert.False(c.bStasis);
        Assert.Equal("StateStandardCam", c.Camera.GetStateName().ToString());
        // H3.3: the intro's fly-to delegates of the camera and its target are gone (BaseCam.DestroyDelegates) — a leftover
        // locked delegate kept snapping the gameplay camera through the train walls.
        foreach (var fd in w.AllActors<FlyToDelegate>())
            Assert.False(!fd.IsInactive() && (fd.Controlled == c.Camera || fd.Controlled == c.Camera.CamTarget), $"{fd.ObjectName} still flies {fd.Controlled?.ObjectName}");

        // OnExit "Ron follow Harry", "Hermione follow Harry": both trail harry (KWPawn.AddTrailingChar).
        var hk = (KWPawn)harry;
        Assert.NotNull(hk.TrailingChar[0]);
        Assert.NotNull(hk.TrailingChar[1]);
        foreach (var t in hk.TrailingChar)
        {
            Assert.IsAssignableFrom<KWAIController>(t.Controller);
            // H3.11: a trailing companion beside a standing leader goes idle (stateRandomIdleAnim / IdleWander /
            // DoNotBlockCamera) and trails again when the leader runs off.
            Assert.Contains(t.Controller.GetStateName().ToString(), new[] { "stateTrailLeadChar", "stateRandomIdleAnim", "IdleWander", "DoNotBlockCamera" });
        }
        // Harry runs forward 3 s; the companions follow within their follow radius.
        bool harryRan = false, companionMoved = false;
        float lastFrame = -1; bool frameAdvanced = false;
        for (int i = 0; i < 180; i++)
        {
            host.Step(host.Tick, new[] { new DeviceInput { aForward = 1f } });
            // H3.3: APawn::UpdateMovementAnimation — the forward movement anim (MovementAnims[0] = run) blends in and cycles.
            if (harry.MoveAnimSequence == "run" && harry.MoveAnimAlpha >= 1f) harryRan = true;
            if (harryRan && lastFrame >= 0 && harry.MoveAnimFrame != lastFrame) frameAdvanced = true;
            lastFrame = harry.MoveAnimFrame;
            foreach (var t in hk.TrailingChar) if (t.MoveAnimAlpha > 0.5f && !t.MoveAnimSequence.IsNone) companionMoved = true;
        }
        _o.WriteLine($"harry anim: base {harry.AnimSequence} move {harry.MoveAnimSequence} alpha {harry.MoveAnimAlpha} frame {harry.MoveAnimFrame:0.00}");
        Assert.True(harryRan && frameAdvanced, "harry's movement animation did not play");
        Assert.True(companionMoved, "the companions' movement animation did not play");
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        Assert.Equal(0f, harry.MoveAnimAlpha);
        string far = null;
        foreach (var t in hk.TrailingChar)
        {
            float d = (t.Location - harry.Location).Size();
            var tc = (KWAIController)t.Controller;
            _o.WriteLine($"{t.ObjectName} {d:0} UU from harry at {t.Location} phys {t.Physics} state {t.GetStateName()} ctrl {tc.GetStateName()} accel {t.Acceleration} vel {t.Velocity} target {tc.vTargetLoc} following {tc.fTimeFollowing:0.0}");
            if (d >= 600f) far = t.ObjectName + " " + d.ToString("0");
        }
        Assert.True(far == null, "companion did not follow: " + far);
    }
}
