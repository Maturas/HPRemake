using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hub5;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;

namespace HP.Sim.Tests;

/// <summary>Co-op rules: player-1-only sections (chess) with three players (lead, Chapter 5 tour 2026-11-13).</summary>
public partial class CoopRulesTests
{
    /// <summary>
    /// Lev5_Chess with three players, played as the tour does: the arrival cut scene, then player 1 walks onto the board
    /// alone, his partners standing back. The board's touch starts the game at once as a player-1-only section (a solo
    /// start is not held for the party): players 2/3 spectate (hidden, no collision, no input) while player 1 plays in
    /// ChessMode; when the section ends they stand beside him again. The potion puzzle's start (a trigger chain) too.
    /// </summary>
    [SkippableFact]
    public void ChessStartsAPlayerOneSectionWithThreePlayers()
    {
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), "Lev5_Chess");
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        for (int s = 0; s < 3; s++) Assert.True(host.AddPlayer(s));
        var h1 = (Harry)host.PawnOf(0);
        var board = w.AllActors<ChessBoard>().Single();
        for (int t = 0; t < 60 * 60 && (t < 30 || CutMode(h1) || w.AllActors<CutScene>().Any(c => c.bPlaying)); t++) StepWorld(w, false);
        var cut = (CutScene)w.FindActor("CutScene1");
        // The arrival scene at the board (started directly: the party is assumed at its volume).
        cut.StartPlaying();
        for (int t = 0; t < 60 * 120 && (cut.bPlaying || CutMode(h1)); t++) StepWorld(w, false);
        for (int t = 0; t < 5; t++) StepWorld(w, false);
        _o.WriteLine($"after CutScene1 (played {!cut.bCanPlay}): p1 {h1.GetStateName()} at {h1.Location}; p2 {host.PawnOf(1).Location} hidden {host.PawnOf(1).bHidden}; board {board.GetStateName()} at {board.Location} r{board.CollisionRadius}");
        int yaw = (board.Location - h1.Location).Rotation().Yaw;
        var fwd = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, Dt);
        int tick = 0;
        for (; tick < 600 && board.IsInState("NormalTrigger"); tick++)
        {
            // As in the tour: player 1 walks onto the board, his partners stay behind (beside the arrival spot).
            h1.Rotation = h1.ViewRotation = h1.DesiredRotation = new Rotator(0, yaw, 0);
            w.SetInput(0, fwd); w.SetInput(1, InputFrame.Empty); w.SetInput(2, InputFrame.Empty);
            w.Tick(Dt);
        }
        _o.WriteLine($"{tick} ticks: board {board.GetStateName()}, solo '{host.SoloSection}', p1 {h1.GetStateName()}, held {string.Join(",", w.Level.CoopHeldGates.Where(g => g != null).Select(g => g.ObjectName))}");
        for (int s = 1; s < 3; s++)
        {
            var p = (baseHarry)host.PawnOf(s);
            _o.WriteLine($"  p{s + 1} {p.GetStateName()} at {p.Location}, {(p.Location - board.Location).Size2D():0} from the board; hidden {p.bHidden} spectating {p.bSoloSpectator} cam {p.Cam?.ObjectName} (p1 cam {h1.Cam?.ObjectName})");
        }
        Assert.False(board.IsInState("NormalTrigger"), "the party did not start the chess game");
        Assert.Equal("Chess", host.SoloSection);
        Assert.True(h1.IsInState("ChessMode"));
        for (int t = 0; t < 120; t++) StepWorld(w);
        for (int s = 1; s < 3; s++)
        {
            var p = (baseHarry)host.PawnOf(s);
            Assert.True(host.IsSpectating(s));
            Assert.True(p.bHidden && !p.bCollideActors, $"player {s + 1} hidden and non-colliding during chess");
        }
        // The section's end (the game won: the board leaves cut-scene mode and ends the section) puts them beside player 1.
        ((baseHud)h1.myHUD).bCutSceneMode = false;
        w.EndSoloSection();
        for (int t = 0; t < 2; t++) StepWorld(w, false);
        for (int s = 1; s < 3; s++)
        {
            var p = (baseHarry)host.PawnOf(s);
            float d = (p.Location - h1.Location).Size2D();
            _o.WriteLine($"  after the section: p{s + 1} {d:0} from player 1, hidden {p.bHidden}, state {p.GetStateName()}");
            Assert.False(p.bHidden);
            Assert.InRange(d, 20f, 250f);
        }
    }

    /// <summary>
    /// Lev5_Final's potion puzzle with three players: a one-shot trigger chain that starts it is classified as a solo
    /// start and not held; triggering the controller makes it a player-1-only section with players 2/3 spectating.
    /// </summary>
    [SkippableFact]
    public void PotionPuzzleStartsAPlayerOneSectionWithThreePlayers()
    {
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), "Lev5_Final");
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        for (int s = 0; s < 3; s++) Assert.True(host.AddPlayer(s));
        var h1 = (Harry)host.PawnOf(0);
        for (int t = 0; t < 60 * 60 && (t < 30 || CutMode(h1)); t++) StepWorld(w, false);
        var c = w.AllActors<HP.Game.HP1.Hub4.PotionPuzzleControler>().Single();
        Assert.Equal(CoopPartyKind.SoloSection, c.CoopPartyEffect(false, true));
        c.Trigger(h1, h1);
        StepWorld(w, false);
        _o.WriteLine($"potion: controller {c.GetStateName()}, solo '{host.SoloSection}', p2 spectating {host.IsSpectating(1)} hidden {host.PawnOf(1).bHidden}");
        Assert.Equal("PotionPuzzle", host.SoloSection, ignoreCase: true);
        for (int s = 1; s < 3; s++) Assert.True(host.IsSpectating(s) && host.PawnOf(s).bHidden);
    }

    /// <summary>
    /// Lead (2026-11-13): a player joining while player 1 is in a player-1-only section (Lev_Tut3's Alohomora lesson,
    /// SpellLearnTrigger0) becomes a hidden, non-colliding spectator at once — also with the per-player camera the Unity
    /// host spawns for it — and is placed beside player 1, visible and walking, when the lesson ends.
    /// </summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayerJoiningDuringALessonSpectatesAndIsReleasedAfterIt(bool ownCamera)
    {
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        var host = LoadAfterStart("Lev_Tut3", 1);
        var w = host.World;
        var h1 = (Harry)host.PawnOf(0);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        slt.Trigger(h1, h1);
        for (int t = 0; t < 30; t++) StepWorld(w, false);
        Assert.Equal("SpellLesson", host.SoloSection);
        Assert.True(host.AddPlayer(1));
        var h2 = (baseHarry)host.PawnOf(1);
        if (ownCamera)
        {
            var shared = (BaseCam)w.FindActor("PotCam0") ?? w.AllActors<BaseCam>().First();
            var cam = (BaseCam)w.SpawnActor(shared.GetType(), h2, Name.None, h2.Location + new Vector(0f, 0f, 60f), h2.Rotation, null);
            Assert.NotNull(cam);
            cam.P = h2; h2.ViewTarget = cam; h2.Cam = cam;
        }
        for (int t = 0; t < 30; t++) StepWorld(w);
        _o.WriteLine($"joined during the lesson: p2 spectating {h2.bSoloSpectator} hidden {h2.bHidden} collide {h2.bCollideActors} state {h2.GetStateName()}; p1 {h1.GetStateName()}");
        Assert.True(host.IsSpectating(1));
        Assert.True(h2.bHidden && !h2.bCollideActors);
        Assert.True(h1.IsInState("SpellLearning"), "player 1 still in the lesson");
        int rounds = 0;
        while (!slt.bDeleteMe && rounds < 6) { M41SystemsTests.LessonRound(w, slt, 1f); rounds++; }
        Assert.True(slt.bDeleteMe);
        // The lesson hands over to a cut scene (Flitwick); wait until neither runs for 30 ticks in a row.
        int k = 0, free = 0;
        for (; k < 60 * 120 && free < 30; k++)
        {
            StepWorld(w, false);
            free = host.SoloSection == "" && !CutMode(h1) ? free + 1 : 0;
            Assert.True(!h2.bCollideActors == h2.bHidden);
            if (host.SoloSection != "" || CutMode(h1)) Assert.True(h2.bHidden, $"player 2 visible during the lesson / its cut scene (+{k})");
        }
        _o.WriteLine($"lesson over ({rounds} rounds, +{k} ticks): p1 {h1.GetStateName()}, p2 {h2.GetStateName()} hidden {h2.bHidden}");
        AssertBeside(h1, h2, _o, "after the lesson");
        var at = h2.Location;
        for (int t = 0; t < 60; t++)
        {
            StepWorld(w);
            if (t % 20 == 0) _o.WriteLine($"  +{t}: p2 {h2.GetStateName()} phys {h2.Physics} vel {h2.Velocity} acc {h2.Acceleration} anim {h2.AnimSequence} base {h2.Base?.ObjectName} input {w.GetInput(1).aBaseY} collideWorld {h2.bCollideWorld} hidden {h2.bHidden}");
        }
        // Its input moves it (the classroom spot beside player 1 is against a desk: it slides, slowly).
        Assert.True(h2.Acceleration.Size() > 100f && (h2.Location - at).Size2D() > 5f, "player 2 walks after the lesson");
    }
}
