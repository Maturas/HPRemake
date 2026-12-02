using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hog2;
using HP.Game.HP1.Hub5;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.5 level flow through Chapter 5 to the end (docs/milestones/M4.5.md): Lev5_fluffy → Lev5_Snare → (Lev5_FlyKeys
/// skipped, AD4) → Lev5_Chess → Lev5_Final → Snapes_Office → the end-game book (16) → startup. Each level is left the
/// way it is played — its goal reached by gameplay actions (Fluffy's heads asleep, both kids freed, the chess pieces
/// gone, Quirrell's last 10 health), not by firing the exit actor — and its own exit cut scene / trigger chain runs.
/// Same harness as M43FlowTests (host with player 1, travel values carried, start-up cut scenes first).
/// </summary>
public class M45FlowTests
{
    readonly ITestOutputHelper _o;
    public M45FlowTests(ITestOutputHelper o) { _o = o; }

    sealed class Step
    {
        public World World;
        public SimHost Host;
        public string Travel;
        public List<string> Events = new();
    }

    Step Play(string map, Dictionary<string, object> travel, Action<World, Harry, Action<int>> goal, int maxTicks = 60 * 240)
    {
        var game = TestData.RequireHP1();
        var w = MapSmoke.Load(game, Tut1.Registry(), map);
        M48Flows.SkipBroomFlights(w);   // this M4.5 flow keeps FlyKeys skipped (M48FlowTests plays it)
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var harry = (Harry)host.PawnOf(0);
        Hp1LevelFlow.ApplyTravel(harry, travel);
        var s = new Step { World = w, Host = host };
        void Collect() { foreach (var e in w.Events) if (e.Kind == SimEventKind.Custom) s.Events.Add(e.Asset); }
        int wait = 0;
        do { host.Step(host.Tick, null); Collect(); }
        while (w.AllActors<CutScene>().Any(c => c.bPlaying) && Hp1LevelFlow.PendingTravel(w) == null && wait++ < 60 * 300);
        if (Hp1LevelFlow.PendingTravel(w) == null) goal?.Invoke(w, harry, n => { for (int i = 0; i < n; i++) { host.Step(host.Tick, null); Collect(); } });
        for (int t = 0; t < maxTicks && Hp1LevelFlow.PendingTravel(w) == null; t++)
        {
            host.Step(host.Tick, null);
            Collect();
        }
        s.Travel = Hp1LevelFlow.PendingTravel(w);
        _o.WriteLine($"{map} → {s.Travel ?? "(no travel)"}; {string.Join(" | ", s.Events.Where(e => e.StartsWith("ChangeLevel") || e.StartsWith("BroomSkip") || e.StartsWith(Hp1LevelFlow.StoryBookEvent)))}");
        return s;
    }

    [SkippableFact]
    public void ChapterFiveFlowReachesTheEnd()
    {
        Dictionary<string, object> travel = null;

        // Lev5_fluffy: the doors open on Fluffy (CutScene2: Harry gets the flute); all three heads are put to sleep.
        var s = Play("Lev5_fluffy", travel, (w, h, run) =>
        {
            var cut = (CutScene)w.FindActor("CutScene2");
            if (cut.bTriggerStarts) cut.Trigger(h, h); else cut.Touch(h);
            var hst = w.AllActors<Fluffy>().Single();
            for (int i = 0; i < 60 * 120 && (cut.bPlaying || !h.IsInState("PlayerWalking")); i++) run(1);
            Assert.NotNull(((HarryL502)h).Flute);
            foreach (var head in hst.Heads) head.GotoState("fall_asleep");
        });
        Assert.Equal("Lev5_snare", Hp1LevelFlow.MapOfUrl(s.Travel), StringComparer.OrdinalIgnoreCase);
        travel = Hp1LevelFlow.CaptureTravel(s.Host.PawnOf(0), Tut1.Registry());

        // Lev5_Snare: Incendio on both sausage kids until both are free (five hits each).
        s = Play("Lev5_Snare", travel, (w, h, run) =>
        {
            foreach (var k in w.AllActors<SausageRollKidOnAStick>().ToList())
                for (int i = 0; i < 5; i++) { k._DevilKidHead?.HandleIncendioSpell(); run(1); }
        });
        Assert.Contains(s.Events, e => e.StartsWith("BroomSkip:Lev5_FlyKeys"));
        Assert.Equal("Lev5_Chess", Hp1LevelFlow.MapOfUrl(s.Travel), StringComparer.OrdinalIgnoreCase);
        travel = Hp1LevelFlow.CaptureTravel(s.Host.PawnOf(0), Tut1.Registry());

        // Lev5_Chess: Harry steps onto the board (the game starts), the pieces are taken off, his move ends: EndGame.
        s = Play("Lev5_Chess", travel, (w, h, run) =>
        {
            var board = w.AllActors<ChessBoard>().Single();
            board.Touch(h);
            foreach (var p in w.AllActors<ChessPiece>().ToList()) p.Explode();
            for (int k = 0; k < 8; k++) board.ChessSet[k].Piece = null;
        });
        Assert.Equal("lev5_final", Hp1LevelFlow.MapOfUrl(s.Travel), StringComparer.OrdinalIgnoreCase);
        travel = Hp1LevelFlow.CaptureTravel(s.Host.PawnOf(0), Tut1.Registry());

        // Lev5_Final: the mirror fight; Quirrell takes his last hit.
        int points = 0;
        s = Play("Lev5_Final", travel, (w, h, run) =>
        {
            var q = w.AllActors<BossQuirrel>().Single();
            q.Trigger(null, null);
            points = h.numHousePointsGryffindor;
            q.Health = 10;
            q.HandleHitByColumn();
        });
        Assert.Contains(s.Events, e => e.StartsWith(Hp1LevelFlow.StoryBookEvent + ":6:"));
        Assert.Equal("snapes_office", Hp1LevelFlow.MapOfUrl(s.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(points + 60, ((Harry)s.Host.PawnOf(0)).numHousePointsGryffindor);
        travel = Hp1LevelFlow.CaptureTravel(s.Host.PawnOf(0), Tut1.Registry());

        // Snapes_Office: the epilogue cut scenes play from the load to GotoCreditsStoryBook (book 16 = the end-game book:
        // folio, then the credits page); the done event (skipped books) changes to startup.
        s = Play("Snapes_Office", travel, null, 60 * 300);
        Assert.Contains(s.Events, e => e.StartsWith(Hp1LevelFlow.StoryBookEvent + ":16:"));
        Assert.Equal("startup", Hp1LevelFlow.MapOfUrl(s.Travel), StringComparer.OrdinalIgnoreCase);
    }
}
