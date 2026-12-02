using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.Hub2;
using HP.Game.HP1.Quidditch;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.10 Quidditch + league (docs/milestones/M4.10.md §4): the league table (FEQuidMatchPage logic), the commentator's
/// line selection, the referee's progress rates, the catch bar, and the matches on the real maps played to a result.
/// </summary>
public class M410QuidditchTests
{
    readonly ITestOutputHelper _o;
    public M410QuidditchTests(ITestOutputHelper o) { _o = o; }

    // ---------------------------------------------------------------------------------------------------------
    // League

    static QuidLeague League(params int[] draws)
    {
        int i = 0;
        return new QuidLeague(n => draws.Length == 0 ? 0 : draws[i++ % draws.Length] % n);
    }

    [Fact]
    public void LeagueHasTheOriginalScheduleAndUnlocks()
    {
        var l = League();
        Assert.Equal(4, l.NumTeams);
        Assert.Equal(6, l.NumGames);
        Assert.Equal("Quid_SlythA.unr", l.Games[0].Level);
        Assert.Equal(new[] { "Quid_RavenC.unr", "Quid_HuffleC.unr", "Quid_SlythC.unr" }, l.FinalLevelNames.Skip(1));
        Assert.False(l.PressStartMatch());
        int saved = -1;
        l.SaveConfig = u => saved = u;
        l.UnlockQuidditch("League");
        Assert.Equal(2, saved);
        Assert.True(l.PressStartMatch());
        Assert.Equal(QuidLeague.Screen.Instructions, l.CurScreen);
        l.HandleForward();
        Assert.Equal(QuidLeague.Screen.Matchup, l.CurScreen);
        Assert.Equal(("Quidditch_09", 1), l.PageTitle());
        Assert.Equal("Round 1", QuidLeague.InsertNumber("Round #", 1));
    }

    /// <summary>Gryffindor wins every round: 6 wins, top of the table, in the final against the second team, whose final map is played.</summary>
    [Fact]
    public void LeagueRoundsStandingsAndFinal()
    {
        var l = League(3, 5, 1, 7, 2, 4);
        l.UnlockQuidditch("league");
        l.PressStartMatch();
        string run = null;
        l.RunUrl = u => run = u;
        for (int round = 0; round < 6; round++)
        {
            Assert.Equal(l.Games[round].Level, l.StartGame());
            Assert.True(l.PlayingQuidditch);
            l.FinishGame(200, 50);
            Assert.False(l.PlayingQuidditch);
        }
        Assert.True(l.Finals);
        Assert.Equal(QuidLeague.Screen.Results, l.CurScreen);
        Assert.Equal(6, l.Teams[0].nWins);
        Assert.Equal(0, l.Teams[0].nLoses);
        Assert.Equal(1200, l.Teams[0].nTotalPoints);
        int otherWins = l.Teams.Skip(1).Sum(t => t.nWins);
        Assert.Equal(6, otherWins);   // one off-screen winner per round
        Assert.Equal(0, l.Standings[0]);
        Assert.False(l.SortError);
        var final = l.Games[6];
        Assert.Equal(0, final.home);
        Assert.Equal(l.Standings[1], final.visitor);
        Assert.Equal(l.FinalLevelNames[l.Standings[1]], final.Level);
        // The final: team 0 at home; 0 + 160 > 0 + 30 wins the league.
        Assert.True(l.DoesTeam0WinLeagueWithThisScore(160, 30));
        Assert.False(l.DoesTeam0WinLeagueWithThisScore(30, 160));
        l.FinishGame(160, 30);
        Assert.Equal(QuidLeague.Screen.FinalResults, l.CurScreen);
        Assert.Equal(0, l.Champion);
        Assert.Equal(("Quidditch_15", 0), l.PageTitle());
        l.HandleForward();
        Assert.Equal(QuidLeague.Screen.Start, l.CurScreen);
    }

    /// <summary>Gryffindor loses every round: the final is played off screen (no map; StartGame finishes it 0–0 at once).</summary>
    [Fact]
    public void LeagueFinalWithoutGryffindorIsFakedOffScreen()
    {
        var l = League(0, 13, 4, 9);
        l.UnlockQuidditch("LEAGUE");
        l.PressStartMatch();
        for (int round = 0; round < 6; round++) { l.StartGame(); l.FinishGame(0, 150); }
        Assert.True(l.Finals);
        Assert.Equal(0, l.Teams[0].nWins);
        Assert.Equal("", l.Games[6].Level);
        Assert.Equal(l.Games[6].home, l.Games[6].otherHome);
        Assert.Null(l.StartGame());
        Assert.Equal(QuidLeague.Screen.FinalResults, l.CurScreen);
        Assert.Equal(13, l.Teams.Sum(t => t.nWins));   // 6 rounds × 2 matches + the final
    }

    /// <summary>SortTeams: wins first, then points; an exact tie bumps the points by 10 (the original's kludge).</summary>
    [Fact]
    public void StandingsTieRule()
    {
        var l = League();
        l.Teams[0].nWins = 2; l.Teams[0].nTotalPoints = 300;
        l.Teams[1].nWins = 3; l.Teams[1].nTotalPoints = 100;
        l.Teams[2].nWins = 2; l.Teams[2].nTotalPoints = 400;
        l.Teams[3].nWins = 1; l.Teams[3].nTotalPoints = 900;
        l.SortTeams();
        Assert.Equal(new[] { 1, 2, 0, 3 }, l.Standings);
        l.Teams[0].nTotalPoints = 400;
        l.SortTeams();
        Assert.Equal(410, l.Teams[0].nTotalPoints);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Referee maths, catch bar

    [Fact]
    public void ProgressRateFollowsTheRadii()
    {
        Assert.Equal(-10f, QuidditchReferee.ProgressRate(true, 0f, 100f, 500f, 1200f, 20f, 10f));
        Assert.Equal(20f, QuidditchReferee.ProgressRate(false, 50f, 100f, 500f, 1200f, 20f, 10f));
        Assert.Equal(-10f, QuidditchReferee.ProgressRate(false, 1300f, 100f, 500f, 1200f, 20f, 10f));
        Assert.Equal(0f, QuidditchReferee.ProgressRate(false, 500f, 100f, 500f, 1200f, 20f, 10f), 4);
        Assert.Equal(10f, QuidditchReferee.ProgressRate(false, 300f, 100f, 500f, 1200f, 20f, 10f), 4);
        Assert.Equal(-5f, QuidditchReferee.ProgressRate(false, 850f, 100f, 500f, 1200f, 20f, 10f), 4);
        var r = new QuidditchReferee { fProgressPercent = 100f };
        r.ProximityToSnitch(out var gain, out var neutral, out var loss);
        Assert.Equal(30f, gain, 3);
        Assert.Equal(150f, neutral, 3);
        Assert.Equal(360f, loss, 3);
    }

    static World Empty()
    {
        var w = new World();
        w.CreateLevelInfo();
        return w;
    }

    static T Add<T>(World w, T a) where T : Actor
    {
        a.ObjectName = typeof(T).Name + w.Actors.Count;
        return w.AddLevelActor(a);
    }

    [Fact]
    public void CatchBarMovesAndGrabsLeftOfTheCatchPosition()
    {
        var w = Empty();
        var bar = Add(w, new baseQHudGame());
        Assert.Equal(128, bar.iTargetPos);
        Assert.False(bar.Grab());
        Assert.Equal(0.5f, bar.fGrabTime);
        var seen = new HashSet<int>();
        for (int i = 0; i < 600; i++) { bar.Global_Tick(1f / 60f); seen.Add(bar.iTargetPos); Assert.InRange(bar.iTargetPos, 0, 255); }
        Assert.Contains(seen, p => p < bar.iCatchPos);
        bar.iTargetPos = 10;
        Assert.True(bar.Grab());
    }

    // ---------------------------------------------------------------------------------------------------------
    // Commentator

    sealed class FakeDialog : IDialogSource
    {
        public string LocalizeDialog(string id) => id;
        public bool TryGetDialogSound(string id, out ObjRef sound, out float duration)
        {
            sound = new ObjRef("AllDialog." + id);
            duration = 2f;
            return true;
        }
    }

    [Fact]
    public void CommentatorPicksOldestVariantAndKeepsGaps()
    {
        var t = new string[(int)QuidCommentator.QuidComment.QC_NumComments, 4, 8];
        for (int c = 0; c < t.GetLength(0); c++) for (int h = 0; h < 4; h++) for (int v = 0; v < 8; v++) t[c, h, v] = "";
        int k = (int)QuidCommentator.QuidComment.QC_HasQuaffle;
        t[k, 0, 0] = "G1"; t[k, 0, 1] = "G2";
        t[k, 1, 0] = "Opp1";
        t[k, 3, 0] = "Sly1";
        try
        {
            QuidCommentator.SetCommentTable(t);
            var w = Empty();
            Hp1Content.AttachDialog(w, new FakeDialog());
            var c = Add(w, new QuidCommentator());
            c.Global_PostBeginPlay();
            c.SetOpponent(QuidCommentator.HouseAffiliation.HA_Hufflepuff);
            w.Level.TimeSeconds = 10f;
            Assert.True(c.SayComment(QuidCommentator.QuidComment.QC_HasQuaffle, QuidCommentator.TeamAffiliation.TA_Gryffindor));
            string first = c.LastDlgName;
            Assert.Contains(first, new[] { "G1", "G2" });
            Assert.True(c.CommentHasBeenSaidBefore(QuidCommentator.QuidComment.QC_HasQuaffle));
            // Too soon: the line lasts 2 s, then a 1.0–2.4 s gap (bNoGap: 0.1 s).
            w.Level.TimeSeconds = 11f;
            Assert.False(c.SayComment(QuidCommentator.QuidComment.QC_HasQuaffle, QuidCommentator.TeamAffiliation.TA_Gryffindor));
            w.Level.TimeSeconds = 12.2f;
            Assert.True(c.SayComment(QuidCommentator.QuidComment.QC_HasQuaffle, QuidCommentator.TeamAffiliation.TA_Gryffindor, true));
            Assert.NotEqual(first, c.LastDlgName);   // the never-said variant
            // Both said within 45 s: no repeat.
            w.Level.TimeSeconds = 20f;
            Assert.False(c.SayComment(QuidCommentator.QuidComment.QC_HasQuaffle, QuidCommentator.TeamAffiliation.TA_Gryffindor));
            // Opponent Hufflepuff has no own line: the generic opponent (house 1) line.
            Assert.True(c.SayComment(QuidCommentator.QuidComment.QC_HasQuaffle, QuidCommentator.TeamAffiliation.TA_Opponent));
            Assert.Equal("Opp1", c.LastDlgName);
            // After 45 s the oldest Gryffindor variant comes back.
            w.Level.TimeSeconds = 70f;
            Assert.True(c.SayComment(QuidCommentator.QuidComment.QC_HasQuaffle, QuidCommentator.TeamAffiliation.TA_Gryffindor));
            Assert.Equal(first, c.LastDlgName);
            // No line for this kind at all.
            w.Level.TimeSeconds = 100f;
            Assert.False(c.SayComment(QuidCommentator.QuidComment.QC_Foul));
        }
        finally { QuidCommentator.SetCommentTable(null); }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Real maps

    sealed class Match
    {
        public World World;
        public SimHost Host;
        public QuidditchReferee Referee;
        public List<string> Events = new();
        public void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Host.Step(Host.Tick, null);
                foreach (var e in World.Events) if (e.Kind == SimEventKind.Custom) Events.Add(e.Asset);
            }
        }
    }

    /// <summary>
    /// Harry right on the snitch with full progress: the next tick keeps 100 % and starts the catch phase; then the HUD's
    /// tick spawns the catch bar (BroomHud: on the tick, not while drawing).
    /// </summary>
    static void CatchUp(Match m, QuidditchReferee r)
    {
        // The tests skip the intro cut scene's playback (its events are sent directly): leave the HUD's cut-scene mode
        // and the intro's icon message as their end would, or the HUD never shows the catch bar.
        var hud = (QuidHud)r.Harry.myHUD;
        hud.bCutSceneMode = false;
        hud.curIconMessage.valid = false;
        r.fProgressPercent = 100f;
        m.World.FarMoveActor(r.Harry, r.Snitch.Location, false, true);
        m.Run(1);
        for (int i = 0; i < 10 && r.IsInState("GameCatch") && hud.QHUDGame == null; i++) m.Run(1);
    }

    Match Load(string map, QuidLeague league)
    {
        var game = TestData.RequireHP1();
        var w = MapSmoke.Load(game, Tut1.Registry(), map);
        if (league != null) QuidLeague.Attach(w, league);
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var m = new Match { World = w, Host = host, Referee = w.AllActors<QuidditchReferee>().Single() };
        _o.WriteLine($"{map}: referee state {m.Referee.GetStateName()}, players {string.Join(",", w.AllActors<QuidPlayer>().Select(p => p.ObjectName + ":" + p.InitialState + "/" + p.GetStateName()))}, harry {m.Referee.Harry?.ObjectName}");
        return m;
    }

    /// <summary>
    /// Quid_SlythA from the league page: the referee finds its actors and spawns the commentator with its lines, plays
    /// in league mode, the snitch flies its path; the match is then played to a win (progress forced to 100 %, a
    /// grab with the bar left of the catch position) and the league records it.
    /// </summary>
    [SkippableFact]
    public void LeagueMatchPlaysToAResult()
    {
        var league = new QuidLeague(n => 0);
        league.UnlockQuidditch("League");
        league.PressStartMatch();
        league.HandleForward();
        string url = league.StartGame();
        Assert.Equal("Quid_SlythA.unr", url);

        var m = Load("Quid_SlythA", league);
        var r = m.Referee;
        Assert.NotNull(r.Snitch);
        Assert.NotNull(r.Commentator);
        Assert.False(string.IsNullOrEmpty(r.Commentator.Comments[(int)QuidCommentator.QuidComment.QC_TheresTheSnitch].House[0].Variant[0].DlgName));
        Assert.True(r.bLeagueMode);
        Assert.NotNull(r.Seeker);
        Assert.NotNull(r.Crowds[2]);   // the maps' crowds are all neutral (Affiliation 4)
        var snitchStart = r.Snitch.Location;
        m.Run(600);
        _o.WriteLine($"referee {r.GetStateName()}, snitch {snitchStart} → {r.Snitch.Location}, events {string.Join(" | ", m.Events.Distinct().Take(10))}");
        Assert.NotEqual(snitchStart, r.Snitch.Location);

        // Intro → play: the cut scene's events (as the intro cut scene sends them) until GamePlay.
        for (int i = 0; i < 3 && !r.IsInState("GamePlay"); i++) r.OnCutSceneEvent("Intro");
        Assert.True(r.IsInState("GamePlay"));
        CatchUp(m, r);
        Assert.True(r.IsInState("GameCatch"));
        var hud = (QuidHud)r.Harry.myHUD;
        Assert.NotNull(hud.QHUDGame);
        hud.QHUDGame.iTargetPos = 0;
        r.OnActionKeyPressed();
        Assert.True(r.IsInState("GameWon"));
        m.Run(60 * 60);
        Assert.Equal(1, league.CurGame);
        Assert.True(r.GryffScore >= 150 && r.GryffScore > r.OpponentScore);
        Assert.Equal(1, league.Teams[0].nWins);
        Assert.Equal(QuidLeague.Screen.Results, league.CurScreen);
        Assert.Contains(m.Events, e => e.StartsWith(QuidditchReferee.LeagueFinishedEvent + ":"));
    }

    /// <summary>
    /// Lev2_Quid1 (story, vs Slytherin): three missed grabs go back to play at 75 %; a win unlocks the league and
    /// triggers 'End', whose cut scene changes level to Lev3_Intro.
    /// </summary>
    [SkippableFact]
    public void StoryMatchWinUnlocksTheLeagueAndEnds()
    {
        var league = new QuidLeague(n => 0);
        var m = Load("Lev2_Quid1", league);
        var r = m.Referee;
        Assert.False(r.bLeagueMode);
        Assert.Equal(QuidCommentator.HouseAffiliation.HA_Slytherin, r.Opponent);
        m.Run(120);
        for (int i = 0; i < 4 && !r.IsInState("GamePlay"); i++) r.OnCutSceneEvent("Intro");
        Assert.True(r.IsInState("GamePlay"));
        CatchUp(m, r);
        Assert.True(r.IsInState("GameCatch"));
        var bar = ((QuidHud)r.Harry.myHUD).QHUDGame;
        for (int i = 0; i < 3; i++) { bar.iTargetPos = 255; r.OnActionKeyPressed(); }
        Assert.True(r.IsInState("GamePlay"));
        Assert.Equal(75f, r.fProgressPercent, 1);
        CatchUp(m, r);
        ((QuidHud)r.Harry.myHUD).QHUDGame.iTargetPos = 0;
        r.OnActionKeyPressed();
        Assert.True(r.IsInState("GameWon"));
        m.Run(60 * 60);
        Assert.Equal(2, league.Unlocked);
        _o.WriteLine($"travel {Hp1LevelFlow.PendingTravel(m.World)}; {string.Join(" | ", m.Events.Where(e => e.StartsWith("ChangeLevel")))}");
        Assert.Equal("Lev3_Intro", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(m.World)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>RestartGame's "?Restart" URL has no map: the level flow reads it as the current map again.</summary>
    [Fact]
    public void RestartUrlMeansTheCurrentMap()
    {
        Assert.True(Hp1LevelFlow.IsRestart("?Restart"));
        Assert.True(Hp1LevelFlow.IsRestart("?restart?x=1"));
        Assert.False(Hp1LevelFlow.IsRestart("Lev2_Quid1?Restart"));
        Assert.False(Hp1LevelFlow.IsRestart("?x=1"));
        Assert.False(Hp1LevelFlow.IsRestart(null));
    }

    /// <summary>Lev2_Quid1 lost (story): GameLost's commentary, then the match again — a level change to Lev2_Quid1 itself.</summary>
    [SkippableFact]
    public void StoryMatchLossRestartsTheMatch()
    {
        var m = Load("Lev2_Quid1", new QuidLeague(n => 0));
        var r = m.Referee;
        m.Run(60);
        for (int i = 0; i < 4 && !r.IsInState("GamePlay"); i++) r.OnCutSceneEvent("Intro");
        Assert.True(r.IsInState("GamePlay"));
        r.OnPlayersDeath();
        Assert.True(r.IsInState("GameLost"));
        for (int i = 0; i < 60 * 30 && Hp1LevelFlow.PendingTravel(m.World) == null; i++) m.Run(1);
        _o.WriteLine($"travel {Hp1LevelFlow.PendingTravel(m.World)}; {string.Join(" | ", m.Events.Where(e => e.StartsWith("ChangeLevel")))}");
        Assert.True(r.OpponentScore >= 150 && r.OpponentScore > r.GryffScore);
        Assert.Equal("Lev2_Quid1", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(m.World)), StringComparer.OrdinalIgnoreCase);
    }
}
