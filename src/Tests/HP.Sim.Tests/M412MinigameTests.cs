using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.Hub2;
using HP.Game.HP1.Tut2;
using HP.Game.HP1.Quidditch;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.12 minigames run-through (docs/milestones/M4.12.md): the Quidditch matches played start to finish by **input only**
/// — no forced referee state, progress, teleport or cut-scene event. The intro cut scenes run by themselves; a simple
/// autopilot then steers BroomHarry with the player's broom keys (yaw/pitch buttons, boost/brake) at the snitch until
/// the referee's own proximity progress reaches 100 % (GameCatch); the action key is pressed while the catch bar is
/// left of the catch position; GameWon; the story match's 'End' cut scene changes level, a league match finishes its
/// league round. This is the playability evidence for the two story matches and the nine league maps (the earlier
/// M4.10 tests force the progress and the intro events).
/// </summary>
public class M412MinigameTests
{
    readonly ITestOutputHelper _o;
    public M412MinigameTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Broom keys toward <paramref name="target"/>: bang-bang yaw and pitch (the digital broom buttons, as a keyboard
    /// player), boost when far behind, brake when about to overshoot. Not a port of anything — a test player.
    /// </summary>
    public static DeviceInput Steer(Pawn h, Vector target, float keepBehind = 0f)
    {
        var d = target - h.Location;
        float horiz = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y);
        float dist = (float)Math.Sqrt(horiz * horiz + d.Z * d.Z) - keepBehind;
        int wantYaw = (int)Math.Round(Math.Atan2(d.Y, d.X) * 32768.0 / Math.PI);
        int dy = (short)(ushort)((wantYaw - h.Rotation.Yaw) & 0xffff);
        int wantPitch = (int)Math.Round(Math.Atan2(d.Z, horiz) * 32768.0 / Math.PI);
        int pitch = (short)(ushort)(h.Rotation.Pitch & 0xffff);
        int dp = wantPitch - pitch;
        var i = new DeviceInput
        {
            aTurn = dy > 700 ? 1f : dy < -700 ? -1f : 0f,
            aForward = dp > 900 ? 1f : dp < -900 ? -1f : 0f,
        };
        if (dist > 40f && Math.Abs(dy) < 6000) i.Buttons |= DeviceButtons.BroomBoost;
        else if (dist < -20f) i.Buttons |= DeviceButtons.BroomBrake;
        return i;
    }

    /// <summary>
    /// The chase: head for the snitch a little ahead of where it is (its velocity over 0.25 s) and keep the referee's
    /// tracking offset behind it (fSnitchTrackingOffset shrinking with the progress) — what the referee measures.
    /// </summary>
    public static DeviceInput Chase(QuidditchReferee r)
    {
        var s = r.Snitch;
        float off = (1f - r.fProgressPercent / 100f) * r.fSnitchTrackingOffset;
        return Steer(r.Harry, s.Location + 0.25f * s.Velocity, off + 0.25f * VSizeOf(s.Velocity));
    }

    static float VSizeOf(Vector v) => (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    sealed class Match
    {
        public World World;
        public SimHost Host;
        public QuidditchReferee Referee;
        public List<string> Events = new();
        public List<string> States = new();
        string _last;

        public void Step(DeviceInput? input)
        {
            Host.Step(Host.Tick, input == null ? null : new[] { input.Value });
            foreach (var e in World.Events) if (e.Kind == SimEventKind.Custom) Events.Add(e.Asset);
            string s = Referee.GetStateName().Text;
            if (s != _last) { States.Add($"{Host.Tick}:{s}"); _last = s; }
        }

        public bool Until(Func<bool> done, int max, Func<DeviceInput?> input = null)
        {
            for (int t = 0; t < max; t++)
            {
                if (done()) return true;
                Step(input?.Invoke());
            }
            return done();
        }
    }

    Match Load(string map, QuidLeague league)
    {
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), map);
        if (league != null) QuidLeague.Attach(w, league);
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        return new Match { World = w, Host = host, Referee = w.AllActors<QuidditchReferee>().Single() };
    }

    /// <summary>The intro by itself, the chase by input, the catch by the action key; returns after GameWon.</summary>
    void PlayToWin(Match m, bool scores = true)
    {
        var r = m.Referee;
        Assert.True(m.Until(() => r.IsInState("GamePlay"), 60 * 150), "intro did not end by itself: " + string.Join(" ", m.States));
        var h = r.Harry;
        float best = 0f;
        var bh = (BroomHarry)h;
        float life = bh.lifePotions;
        var hurt = new List<string>();
        bool caught = m.Until(() => r.IsInState("GameCatch") || r.IsInState("GameWon"), 60 * 240, () =>
        {
            best = Math.Max(best, r.fProgressPercent);
            if (bh.lifePotions != life)
            {
                var near = m.World.AllActors<Pawn>().Where(p => p != bh).OrderBy(p => VSizeOf(p.Location - bh.Location)).FirstOrDefault();
                hurt.Add($"{m.Host.Tick}:{life}->{bh.lifePotions} wall={bh.bHitWall} near={near?.ClassName}@{VSizeOf(near.Location - bh.Location):F0} z={bh.Location.Z:F0}");
                life = bh.lifePotions;
            }
            return r.Snitch == null ? null : Chase(r);
        });
        _o.WriteLine($"progress best {best:F1}, now {r.fProgressPercent:F1}; states {string.Join(" ", m.States)}");
        _o.WriteLine("hurt: " + string.Join(" | ", hurt.Take(40)));
        Assert.True(caught, "no catch phase by flying: " + r.GetStateName());

        // The catch bar: press the action key while the bar is left of the catch position (a missed grab costs a try;
        // after three the referee goes back to play at 75 % and the autopilot chases again).
        bool pressedLast = false;
        bool won = m.Until(() => r.IsInState("GameWon"), 60 * 120, () =>
        {
            var bar = ((QuidHud)h.myHUD).QHUDGame;
            if (r.IsInState("GameCatch") && bar != null && !pressedLast && bar.iTargetPos < bar.iCatchPos - 4)
            {
                pressedLast = true;
                return new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump };
            }
            pressedLast = false;
            return r.IsInState("GamePlay") && r.Snitch != null ? Chase(r) : null;
        });
        Assert.True(won, "no win: " + string.Join(" ", m.States));
        if (scores) Assert.True(r.GryffScore >= 150 && r.GryffScore > r.OpponentScore, $"score {r.GryffScore}:{r.OpponentScore}");
        _o.WriteLine($"won {r.GryffScore}:{r.OpponentScore} at {m.Host.Tick}");
    }

    /// <summary>The two story matches: played by input to the win, then the 'End' cut scene changes to the next story map.</summary>
    [SkippableTheory]
    [InlineData("Lev2_Quid1", "Lev3_Intro")]
    [InlineData("Lev3_Quid2", "Lev4_Sneak")]
    public void StoryMatchPlayedByInputToTheNextMap(string map, string next)
    {
        var league = new QuidLeague(n => 0);
        var m = Load(map, league);
        Assert.False(m.Referee.bLeagueMode);
        PlayToWin(m);
        Assert.True(m.Until(() => Hp1LevelFlow.PendingTravel(m.World) != null, 60 * 120), "no level change after the win");
        _o.WriteLine($"travel {Hp1LevelFlow.PendingTravel(m.World)}");
        Assert.Equal(next, Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(m.World)), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2, league.Unlocked);
    }

    /// <summary>
    /// The league: each of its nine maps as the league page starts it, played by input to the win, the result recorded
    /// in the league (FinishGame). The three rounds of the schedule use one map each (A/B/C per opponent).
    /// </summary>
    [SkippableTheory]
    [InlineData("Quid_SlythA")] [InlineData("Quid_SlythB")] [InlineData("Quid_SlythC")]
    [InlineData("Quid_RavenA")] [InlineData("Quid_RavenB")] [InlineData("Quid_RavenC")]
    [InlineData("Quid_HuffleA")] [InlineData("Quid_HuffleB")] [InlineData("Quid_HuffleC")]
    public void LeagueMapPlayedByInputToAResult(string map)
    {
        var league = new QuidLeague(n => 0);
        league.UnlockQuidditch("League");
        league.PressStartMatch();
        league.HandleForward();
        int game = league.CurGame;
        var m = Load(map, league);
        Assert.True(m.Referee.bLeagueMode);
        PlayToWin(m);
        Assert.True(m.Until(() => m.Events.Any(e => e.StartsWith(QuidditchReferee.LeagueFinishedEvent + ":")), 60 * 120),
            "the league round was not finished");
        Assert.Equal(1, league.Teams[0].nWins);
        Assert.Equal(game + 1, league.CurGame);
    }

    /// <summary>
    /// The whole league from the book page's logic (QuidLeague = FEQuidMatchPage): every round Gryffindor plays is
    /// loaded from the map the page starts and played by input to a win; the off-screen matches are faked by the page;
    /// after the last round the final (Gryffindor on top) is played the same way → FINALRESULTS, Gryffindor champion.
    /// </summary>
    [SkippableFact]
    public void LeagueSeasonPlayedByInputToTheCup()
    {
        var rng = new Random(7);
        var league = new QuidLeague(n => rng.Next(n));
        league.UnlockQuidditch("League");
        Assert.True(league.PressStartMatch());
        league.HandleForward();
        var played = new List<string>();
        for (int round = 0; round < 10 && league.CurScreen != QuidLeague.Screen.FinalResults; round++)
        {
            Assert.Equal(QuidLeague.Screen.Matchup, league.CurScreen);
            string url = league.StartGame();
            if (url != null)
            {
                string map = Path.GetFileNameWithoutExtension(url);
                var m = Load(map, league);
                Assert.True(m.Referee.bLeagueMode);
                PlayToWin(m);
                Assert.True(m.Until(() => !league.PlayingQuidditch, 60 * 120), map + ": the league round was not finished");
                played.Add($"{map} {m.Referee.GryffScore}:{m.Referee.OpponentScore}");
            }
            else played.Add("(off-screen)");
            if (league.CurScreen == QuidLeague.Screen.Results) league.HandleForward();
        }
        _o.WriteLine("rounds: " + string.Join(", ", played));
        _o.WriteLine("table: " + string.Join(", ", league.Teams.Select((t, i) => $"{i}:{t.nWins}W/{t.nLoses}L/{t.nTotalPoints}")));
        Assert.True(league.Finals);
        Assert.Equal(QuidLeague.Screen.FinalResults, league.CurScreen);
        Assert.Equal(0, league.Champion);
        Assert.Equal(7, played.Count);   // 6 rounds + the final
    }

    /// <summary>
    /// Lev_Tut2 (flying lesson) by input: from the end of the intro the autopilot flies at the next hoop of the current
    /// path (Harry's own Touch counts it); every hoop hit → Perfect, +20 points, the exit cut scene → Lev_Tut3.
    /// </summary>
    [SkippableFact]
    public void FlyingLessonByInputToLevTut3()
    {
        var (w, host, h) = M48Flows.Load("Lev_Tut2");
        var r = w.AllActors<BroomPracticeReferee>().Single();
        var ev = new List<string>();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GameTrial"), 60 * 120, null, ev));
        int points = h.numHousePointsGryffindor;
        int total = r.MaxHoops[r.CurrentPath - 1];
        bool done = M48Flows.StepUntil(host, () => !r.IsInState("GameTrial"), 60 * 600, () =>
        {
            var next = r.Hoops[r.HoopIndex(r.CurrentPath, r.CurrentStage, r.NextHoopToHit)];
            return next == null ? default : Steer(h, next.Location);
        }, ev);
        _o.WriteLine($"hoops {r.HoopsHit}/{total}, referee {r.GetStateName()} at {host.Tick}");
        Assert.True(done, $"lesson not over: {r.HoopsHit}/{total}");
        Assert.Equal(total, r.HoopsHit);
        Assert.True(M48Flows.StepUntil(host, () => Hp1LevelFlow.PendingTravel(w) != null, 60 * 240, null, ev), "no travel; referee " + r.GetStateName());
        Assert.Equal("lev_tut3", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(points + 20, h.numHousePointsGryffindor);
    }

    /// <summary>
    /// Lev2_RemChase by input: the autopilot flies into Draco (his own Touch counts the bumps) until the referee's
    /// GameBump, then the action key; Draco spins out, the win cut scene → Lev2_HogFront_3.
    /// </summary>
    [SkippableFact]
    public void RemembrallChaseByInputToHogFront3()
    {
        var (w, host, h) = M48Flows.Load("Lev2_RemChase");
        var r = w.AllActors<RemembrallReferee>().Single();
        var d = w.AllActors<BroomDraco>().Single();
        var ev = new List<string>();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GamePlay"), 60 * 120, null, ev));
        int tick = 0;
        bool won = M48Flows.StepUntil(host, () => r.IsInState("GameWon"), 60 * 300, () =>
        {
            tick++;
            if (r.IsInState("GameBump") && (tick & 15) == 0) return new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump };
            return Steer(h, d.Location, -10000f);
        }, ev);
        _o.WriteLine($"bumps {d.Bumps}, referee {r.GetStateName()} at {host.Tick}, life {h.lifePotions}");
        Assert.True(won, $"no win: bumps {d.Bumps}, {r.GetStateName()}");
        Assert.True(M48Flows.StepUntil(host, () => Hp1LevelFlow.PendingTravel(w) != null, 60 * 120, null, ev), "no travel");
        Assert.Equal("Lev2_HogFront_3", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Broom practice from the book's Quidditch page (FEQuidMatchPage practice button → Lev_Tut2 with the page's flag):
    /// the referee runs as a replay (BroomPracticeReferee.OnPlayerPossessed PM_Auto = not in hub flow): beans gone,
    /// 'ReplayIntro'; the lesson flown by input → GamePass → GameReplay (the course again), no travel into the story and
    /// no unlock. Before M4.12 the simulation always read "in hub flow" here and the practice ended in Lev_Tut3.
    /// </summary>
    [SkippableFact]
    public void BroomPracticeFromTheLeaguePageReplaysWithoutTravel()
    {
        var league = new QuidLeague(n => 0);
        league.UnlockQuidditch("Broom");
        Assert.True(league.PressStartPractice());
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut2");
        QuidLeague.Attach(w, league);
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var h = (BroomHarry)host.PawnOf(0);
        var r = w.AllActors<BroomPracticeReferee>().Single();
        var ev = new List<string>();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GameTrial"), 60 * 120, null, ev), "intro: " + r.GetStateName());
        Assert.True(r.bReplay);
        int points = h.numHousePointsGryffindor;
        bool done = M48Flows.StepUntil(host, () => !r.IsInState("GameTrial"), 60 * 600, () =>
        {
            var next = r.Hoops[r.HoopIndex(r.CurrentPath, r.CurrentStage, r.NextHoopToHit)];
            return next == null ? default : Steer(h, next.Location);
        }, ev);
        Assert.True(done);
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GameTrial"), 60 * 120, null, ev), "no replay: " + r.GetStateName());
        M48Flows.StepUntil(host, () => false, 60 * 10, null, ev);
        _o.WriteLine($"replay: referee {r.GetStateName()}, events {string.Join(" | ", ev.Distinct().Take(12))}");
        Assert.Null(Hp1LevelFlow.PendingTravel(w));
        Assert.DoesNotContain(ev, e => e.StartsWith(HP.Game.HP1.HPBase.GameReferee.UnlockQuidditchEvent));
        Assert.Equal(points + 20, h.numHousePointsGryffindor);   // the original posts the points in a replay too (GamePass, outside its !bReplay test)
    }

    /// <summary>Lev5_FlyKeys by input: the key chased as the snitch (FlyingKeyReferee is a QuidditchReferee), caught → Lev5_Chess.</summary>
    [SkippableFact]
    public void FlyingKeysByInputToChess()
    {
        var m = Load("Lev5_FlyKeys", null);
        PlayToWin(m, scores: false);
        Assert.True(m.Until(() => Hp1LevelFlow.PendingTravel(m.World) != null, 60 * 120), "no level change after the catch");
        Assert.Equal("Lev5_chess", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(m.World)), StringComparer.OrdinalIgnoreCase);
    }
}
