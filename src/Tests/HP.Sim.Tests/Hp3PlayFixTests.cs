using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Owner feedback on the Hogwarts Express (H3.3 N1–N14, agent hp3playfix): the live input path's cast button (N13),
/// the compartment door at the end of the intro (N7) and the cut-scene skip (N6). Skips without HP3\ where data is needed.
/// </summary>
public class Hp3PlayFixTests
{
    readonly ITestOutputHelper _o;
    public Hp3PlayFixTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// N13: HP3 casts with the Fire alias (defuser.ini LeftMouse=Fire, Alt=Fire). The device layer's left-mouse/Alt/right
    /// trigger button is DeviceButtons.AltFire (named after HP1, which casts with AltFire); in HP3 it must hold bFire.
    /// The jump keys run HP3's bWingFlap alias ("Button bFlap | AltFire"): the AltFire exec, never Button bAltFire.
    /// </summary>
    [Fact]
    public void Hp3Input_CastButtonIsFire()
    {
        const float dt = 1f / 60f;
        var cast = InputMapping.ToKwUe2(new DeviceInput { Buttons = DeviceButtons.AltFire, Pressed = DeviceButtons.AltFire }, dt);
        Assert.Equal(1, cast.bFire);
        Assert.True(cast.ExecFire);
        Assert.Equal(0, cast.bAltFire);
        Assert.False(cast.ExecAltFire);
        var f = InputMapping.ToKwUe2(new DeviceInput { Buttons = DeviceButtons.Fire, Pressed = DeviceButtons.Fire }, dt);
        Assert.Equal(1, f.bFire);
        var jump = InputMapping.ToKwUe2(new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump }, dt);
        Assert.Equal(0, jump.bFire);
        Assert.Equal(0, jump.bAltFire);
        Assert.True(jump.ExecJump);
        Assert.True(jump.ExecAltFire);
        // HP1/HP2 (UE1 path) unchanged: the device AltFire is AltFire.
        var ue1 = InputMapping.ToUE1(new DeviceInput { Buttons = DeviceButtons.AltFire, Pressed = DeviceButtons.AltFire }, dt);
        Assert.Equal(1, ue1.bAltFire);
        Assert.Equal(0, ue1.bFire);
    }

    /// <summary>
    /// N7: in 0010Intro Lupin stirs and the camera thread triggers D1 (Mover13, the compartment's sliding door, a
    /// static-mesh mover in TriggerToggle); Harry, Hermione and Ron run out into the corridor and Ron triggers D1 again
    /// (it closes behind them). The door was frozen: HP3 movers have no Brush, so the sim swept the mover's 160-UU
    /// CollisionRadius box and the move stopped on harry 118 UU away. Now the static mesh's bounding box is swept.
    /// </summary>
    [SkippableFact]
    public void Hp3Intro_CompartmentDoorOpensAndTheKidsRunOut()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var d1 = (Mover)w.Actors.First(a => a != null && a.ObjectName == "Mover13");
        var closed = d1.Location;
        float maxOpen = 0f;
        int i = 0;
        for (; i < 60 * 150 && (i < 60 || KWCutScene.Playing(w) != null); i++)
        {
            host.Step(host.Tick, null);
            maxOpen = Math.Max(maxOpen, (d1.Location - closed).Size());
        }
        _o.WriteLine($"intro ended after {i / 60f:0.0} s; D1 opened {maxOpen:0} UU, now {d1.Location} key {d1.KeyNum}");
        var moveFails = CutLog.Lines(w).Where(l => l.Contains("MoveTo fail")).ToList();
        foreach (var l in moveFails) _o.WriteLine("  " + l);
        var kids = w.AllActors<KWPawn>().Where(p => p.Tag == "Ron" || p.Tag == "Hermione" || p == w.Level.PlayerHeroActor).ToList();
        foreach (var k in kids) _o.WriteLine($"  {k.ObjectName} at {k.Location}");
        Assert.True(maxOpen >= 60f, $"the compartment door slid open (max {maxOpen:0} UU)");
        Assert.Equal(3, kids.Count);
        // The corridor is the y < −60 side of the door line (the compartment with Lupin is y > −60).
        foreach (var k in kids) Assert.True(k.Location.Y < -60f, $"{k.ObjectName} is out in the corridor ({k.Location})");
        Assert.Empty(moveFails);
    }

    /// <summary>
    /// N10: a jump plays the KW channel-1 sequence — takeoff (Jump_Start) when the pawn leaves the ground, the air-still
    /// pose (Jump) from the apex, the landing (JumpLandToStand / JumpLandHardToStand) — and the channel blends out after
    /// landing (HPHeroPawn's landing notify / its 1-s walking hack).
    /// </summary>
    [SkippableFact]
    public void Hp3Jump_PlaysTakeoffAirAndLanding()
    {
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_Adv1Express", cutScenes: false);
        w.BeginPlay();
        var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        Assert.True(host.AddPlayer(0));
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        var harry = (Pawn)host.PlayerPawnOf(0);
        Assert.Equal(EPhysics.PHYS_Walking, harry.Physics);
        var seen = new List<string>();
        float maxAlpha = 0f;
        host.Step(host.Tick, new[] { new DeviceInput { Pressed = DeviceButtons.Jump, Buttons = DeviceButtons.Jump } });
        for (int i = 0; i < 60 * 4; i++)
        {
            host.Step(host.Tick, null);
            string sq = harry.Chan1Sequence.IsNone ? "-" : harry.Chan1Sequence.Text;
            string k = $"{sq}@{(harry.Chan1Alpha >= 0.5f ? "in" : "out")}";
            if (seen.Count == 0 || seen[seen.Count - 1] != k) { seen.Add(k); _o.WriteLine($"t{i / 60f:0.00} {k} phys {harry.Physics} z {harry.Location.Z:0.0} vz {harry.Velocity.Z:0}"); }
            maxAlpha = Math.Max(maxAlpha, harry.Chan1Alpha);
        }
        Assert.Contains("Jump_Start@in", seen);
        Assert.Contains("Jump@in", seen);
        Assert.Contains(seen, s => s.StartsWith("JumpLand") && s.EndsWith("@in"));
        Assert.EndsWith("@out", seen[seen.Count - 1]);
        Assert.Equal(EPhysics.PHYS_Walking, harry.Physics);
    }

    /// <summary>N6 (long hold): ForceFinish of the NOBYPASS intro 6 s in ends it within a few seconds with its end
    /// state (the kids out in the corridor, the door closed again, harry walking, Ron/Hermione following).</summary>
    [SkippableFact]
    public void Hp3CutSceneSkip_ForceFinishEndsTheIntro()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        for (int k = 0; k < 360; k++) host.Step(host.Tick, null);
        Assert.True(Hp3CutSceneSkip.ForceFinish(w));
        Assert.True(KWCutScene.Playing(w)?.bNoBypass ?? true, "the flag is kept");
        int i = 0;
        for (; i < 60 * 30 && Hp3CutSceneSkip.SequenceRunning(w); i++) { Hp3CutSceneSkip.SkipLines(w); host.Step(host.Tick, null); }
        _o.WriteLine($"intro over {i} ticks after ForceFinish");
        foreach (var l in CutLog.Lines(w).Where(l => l.Contains("MoveTo fail") || l.Contains("ExitCommand"))) _o.WriteLine("  " + l);
        Assert.False(Hp3CutSceneSkip.SequenceRunning(w));
        Assert.True(i < 60 * 10, $"ended {i / 60f:0.0} s after the force finish");
        for (int k = 0; k < 60; k++) host.Step(host.Tick, null);
        var c = Assert.IsType<HarryController>(host.ControllerOf(0));
        Assert.Equal("PlayerWalking", c.GetStateName().ToString());
        var kids = w.AllActors<KWPawn>().Where(p => p.Tag == "Ron" || p.Tag == "Hermione" || p == w.Level.PlayerHeroActor).ToList();
        foreach (var k in kids) _o.WriteLine($"  {k.ObjectName} at {k.Location} ctrl {k.Controller?.GetStateName()}");
        foreach (var k in kids) Assert.True(k.Location.Y < -60f, $"{k.ObjectName} is out in the corridor ({k.Location})");
    }

    /// <summary>
    /// N6 (modern skip, not the original): skipping the current line on every tick (what a held skip does) shortens
    /// the NOBYPASS intro, and the scene still ends by itself with its own end state (door opened, control back).
    /// </summary>
    [SkippableFact]
    public void Hp3CutSceneSkip_LinesShortenTheIntro()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var d1 = (Mover)w.Actors.First(a => a != null && a.ObjectName == "Mover13");
        var closed = d1.Location;
        float maxOpen = 0f;
        for (int k = 0; k < 60; k++) host.Step(host.Tick, null);
        Assert.True(Hp3CutSceneSkip.SequenceRunning(w), "the intro plays");
        Assert.True(KWCutScene.Playing(w).bNoBypass, "the intro is NOBYPASS");
        int i = 0, skipped = 0;
        for (; i < 60 * 150 && Hp3CutSceneSkip.SequenceRunning(w); i++)
        {
            skipped += Hp3CutSceneSkip.SkipLines(w);
            host.Step(host.Tick, null);
            maxOpen = Math.Max(maxOpen, (d1.Location - closed).Size());
        }
        _o.WriteLine($"intro with every line skipped: {(i + 60) / 60f:0.0} s ({skipped} skips); door opened {maxOpen:0}");
        Assert.False(Hp3CutSceneSkip.SequenceRunning(w));
        Assert.True((i + 60) / 60f < 70f, $"the skipped intro is shorter than the 88 s played one ({(i + 60) / 60f:0.0} s)");
        Assert.True(maxOpen >= 60f, "the door still opened");
        for (int k = 0; k < 60; k++) host.Step(host.Tick, null);
        var c = Assert.IsType<HarryController>(host.ControllerOf(0));
        Assert.Equal("PlayerWalking", c.GetStateName().ToString());
        Assert.True(string.IsNullOrEmpty(Hp3Game.HudOf(c)?.CutTextController?.strText), "no subtitle left");
    }
}

/// <summary>
/// N11 (moved out of <see cref="Hp3PlayFixTests"/>, backlog1): the test toggles the process-wide
/// <see cref="World.ColliderGridUe2"/>, so it runs in the serial "Collider grid configuration" collection instead of in
/// parallel with the HP3 route tests that use the grid (Hp3TrainTests.Hp3Express_ByInput_StartToFinish and
/// Hp3FbTests.T28_T31_T32_ExpressRoute failed together once in a parallel run).
/// </summary>
[Collection("Collider grid configuration")]
public class Hp3ColliderGridTests
{
    readonly ITestOutputHelper _o;
    public Hp3ColliderGridTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// N11: the collider grid in UE2 worlds is exact — 900 ticks of running and turning through the Express give the
    /// same world (snapshot bytes) with and without it — and it is faster (timings in the output).
    /// </summary>
    [SkippableFact]
    public void Hp3ColliderGrid_SameWorldFaster()
    {
        byte[] Run(bool grid, out double ms, out long queries)
        {
            bool was = World.ColliderGridUe2;
            World.ColliderGridUe2 = grid;
            try
            {
                var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_Adv1Express", cutScenes: false);
                w.BeginPlay();
                var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
                Assert.True(host.AddPlayer(0));
                for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 900; i++)
                {
                    var inp = new DeviceInput { aForward = (i / 60) % 4 == 3 ? 0f : 1f, aTurn = (i / 90) % 2 == 0 ? 0.35f : -0.5f };
                    if (i % 200 == 100) { inp.Buttons = DeviceButtons.Jump; inp.Pressed = DeviceButtons.Jump; }
                    host.Step(host.Tick, new[] { inp });
                }
                ms = sw.Elapsed.TotalMilliseconds / 900.0;
                queries = w.ColliderGridQueries;
                _o.WriteLine($"grid {grid}: {ms:0.00} ms/tick, grid queries {queries}, harry at {host.PlayerPawnOf(0)?.Location}");
                return Snapshot.Save(w);
            }
            finally { World.ColliderGridUe2 = was; }
        }
        var off = Run(false, out double msOff, out _);
        var on = Run(true, out double msOn, out long q);
        Assert.True(q > 0, "the grid was used");
        Assert.True(off.AsSpan().SequenceEqual(on), "the grid changed the simulation");
        _o.WriteLine($"speed-up {msOff / msOn:0.00}x");
    }
}
