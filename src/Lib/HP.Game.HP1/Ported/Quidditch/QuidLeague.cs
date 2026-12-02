using System;
using System.Runtime.CompilerServices;
using HP.Sim;
using HP.Game.HP1.HPMenu;

namespace HP.Game.HP1.Quidditch
{
    /// <summary>
    /// The Quidditch league behind HPMenu.FEQuidMatchPage (work/hp1/src/HPMenu/FEQuidMatchPage.uc) as data (M4.10): the
    /// unlock level, the four teams, the six rounds (Gryffindor's match plus one off-screen match each), the final
    /// between the top two, the standings, and the page's screen sequence (START → INSTRUCTIONS → MATCHUP → RESULTS …
    /// FINALRESULTS). The page's drawing is the front end's (Unity agent); it reads this object.
    /// Teams, rounds and final maps are FEQuidMatchPage's defaults (the generated constructor).
    /// Not the original (structure): the original keeps this state in the page object of the console's menu book; the
    /// sim has no menu book in a level, so the league is a plain object attached per world (<see cref="Attach"/>) with
    /// a process-wide fallback (<see cref="Default"/>), and the page's RunURL / OpenBook calls are returned or raised as
    /// callbacks for the host.
    /// </summary>
    public sealed class QuidLeague
    {
        /// <summary>The page's screens (FEQuidMatchPage.curScreen strings).</summary>
        public enum Screen { Start, Instructions, Matchup, Results, FinalResults }

        /// <summary>FEQuidMatchPage.unlocked (globalconfig): 0 locked, 1 broom practice, 2 league too.</summary>
        public int Unlocked;
        public FEQuidMatchPage.QuidTeam[] Teams = new FEQuidMatchPage.QuidTeam[4];
        public int NumTeams;
        /// <summary>FEQuidMatchPage.teamStandings: team index by place (0 = first).</summary>
        public int[] Standings = new int[4];
        public FEQuidMatchPage.QuidGameInfo[] Games = new FEQuidMatchPage.QuidGameInfo[16];
        public int CurGame;
        public int NumGames;
        public bool Finals;
        public string[] FinalLevelNames = new string[4];
        public bool SortError;
        public Screen CurScreen = Screen.Start;
        /// <summary>FEBook.bPlayingQuidditch: a league (or practice) map was started from the page.</summary>
        public bool PlayingQuidditch;

        /// <summary>Core.Object.Rand(n) for the off-screen results (the host passes its RNG; default System.Random).</summary>
        public Func<int, int> Rand;
        /// <summary>Raised for FEBook.RunURL(url, false) (StartGame / broom practice).</summary>
        public Action<string> RunUrl;
        /// <summary>Raised for hpconsole.MenuBook.OpenBook("QUIDMATCH") at the end of FinishGame.</summary>
        public Action OpenBook;
        /// <summary>Raised when the unlock level changes (FEQuidMatchPage.SaveConfig): the host persists <see cref="Unlocked"/>.</summary>
        public Action<int> SaveConfig;

        /// <summary>A league with FEQuidMatchPage's default teams, rounds and final maps.</summary>
        public QuidLeague(Func<int, int> rand = null)
        {
            var page = new FEQuidMatchPage();
            Array.Copy(page.teams, Teams, Teams.Length);
            Array.Copy(page.games, Games, Games.Length);
            Array.Copy(page.FinalLevelNames, FinalLevelNames, FinalLevelNames.Length);
            NumTeams = page.nTeams;
            NumGames = page.nGames;
            Unlocked = page.unlocked;
            var rng = new Random(0);
            Rand = rand ?? (n => n <= 0 ? 0 : rng.Next(n));
        }

        static readonly ConditionalWeakTable<World, QuidLeague> _perWorld = new ConditionalWeakTable<World, QuidLeague>();

        /// <summary>The league used when a world has none attached (one per process, like the console's menu book).</summary>
        public static QuidLeague Default = new QuidLeague();

        public static void Attach(World w, QuidLeague league)
        {
            lock (_perWorld)
            {
                _perWorld.Remove(w);
                if (league != null) _perWorld.Add(w, league);
            }
        }

        public static QuidLeague Of(World w)
        {
            if (w != null) lock (_perWorld) if (_perWorld.TryGetValue(w, out var l)) return l;
            return Default;
        }

        /// <summary>HPMenu.FEQuidMatchPage.UnlockQuidditch: "BROOM" → 1, "LEAGUE" → 2 (no downgrade check, as the original); SaveConfig.</summary>
        public void UnlockQuidditch(string name)
        {
            switch ((name ?? "").ToUpperInvariant())
            {
                case "BROOM": Unlocked = 1; break;
                case "LEAGUE": Unlocked = 2; break;
            }
            SaveConfig?.Invoke(Unlocked);
        }

        /// <summary>HPMenu.FEQuidMatchPage.NewMatch: round 0, no final, all scores and team records cleared.</summary>
        public void NewMatch()
        {
            Finals = false;
            CurGame = 0;
            for (int i = 0; i < NumGames; i++)
            {
                Games[i].bPlayed = false;
                Games[i].HomeScore = 0;
                Games[i].VisitorScore = 0;
            }
            for (int i = 0; i < NumTeams; i++)
            {
                Teams[i].nWins = 0;
                Teams[i].nLoses = 0;
                Teams[i].nTotalPoints = 0;
            }
        }

        /// <summary>
        /// HPMenu.FEQuidMatchPage.StartGame: the current round's map is run (bPlayingQuidditch on, book closed) and
        /// returned; a round without a map (Gryffindor not in the final) finishes at once with 0–0 (null returned).
        /// </summary>
        public string StartGame()
        {
            string level = Games[CurGame].Level;
            if (!string.IsNullOrEmpty(level))
            {
                PlayingQuidditch = true;
                RunUrl?.Invoke(level);
                return level;
            }
            FinishGame(0, 0);
            return null;
        }

        /// <summary>
        /// HPMenu.FEQuidMatchPage.DoesTeam0WinLeagueWithThisScore: only in the final; adds the pending score to the
        /// stored one of the side team 0 is on and compares.
        /// </summary>
        public bool DoesTeam0WinLeagueWithThisScore(int Team0Score, int OpponentScore)
        {
            if (!Finals) return false;
            var g = Games[CurGame];
            if (g.home == 0) return g.HomeScore + Team0Score > g.VisitorScore + OpponentScore;
            return g.VisitorScore + Team0Score > g.HomeScore + OpponentScore;
        }

        /// <summary>
        /// HPMenu.FEQuidMatchPage.SortTeams: each team's place = number of teams with more wins, or equal wins and more
        /// points; on an exact tie of wins and points the team's points are bumped by 10 (the original's kludge, kept).
        /// A clash of places sets <see cref="SortError"/>.
        /// </summary>
        public void SortTeams()
        {
            for (int i = 0; i < 4; i++) Standings[i] = 99;
            for (int t = 0; t < NumTeams; t++)
            {
                int pos = 0;
                for (int o = 0; o < NumTeams; o++)
                {
                    if (o == t) continue;
                    if (Teams[t].nWins < Teams[o].nWins) pos++;
                    else if (Teams[t].nWins == Teams[o].nWins)
                    {
                        if (Teams[t].nTotalPoints < Teams[o].nTotalPoints) pos++;
                        else if (Teams[t].nTotalPoints == Teams[o].nTotalPoints) Teams[t].nTotalPoints += 10;
                    }
                }
                if (Standings[pos] != 99) SortError = true;
                Standings[pos] = t;
            }
        }

        /// <summary>
        /// HPMenu.FEQuidMatchPage.FinishGame: records team 0's match (home/visitor sides), fakes the off-screen match
        /// ((6+Rand(8))·10 each, a tie gives home +10, the winner +150) unless this is a final team 0 played; after the
        /// last round the final is the top two (team 0's final map by its opponent, or no map when team 0 is out);
        /// shows RESULTS or FINALRESULTS and reopens the book.
        /// </summary>
        public void FinishGame(int Team0Score, int OpponentScore)
        {
            PlayingQuidditch = false;
            ref var g = ref Games[CurGame];
            bool bTeam0Played = g.home == 0 || g.visitor == 0;
            if (bTeam0Played)
            {
                if (g.home == 0) { g.HomeScore = Team0Score; g.VisitorScore = OpponentScore; }
                else { g.HomeScore = OpponentScore; g.VisitorScore = Team0Score; }
                if (g.HomeScore > g.VisitorScore) { Teams[g.home].nWins++; Teams[g.visitor].nLoses++; }
                else { Teams[g.visitor].nWins++; Teams[g.home].nLoses++; }
                Teams[g.home].nTotalPoints += g.HomeScore;
                Teams[g.visitor].nTotalPoints += g.VisitorScore;
            }
            if (!Finals || !bTeam0Played)
            {
                g.otherHomeScore = (6 + Rand(8)) * 10;
                g.otherVisitorScore = (6 + Rand(8)) * 10;
                if (g.otherHomeScore == g.otherVisitorScore) g.otherHomeScore += 10;
                if (g.otherHomeScore > g.otherVisitorScore)
                {
                    g.otherHomeScore += 150;
                    Teams[g.otherHome].nWins++;
                    Teams[g.otherVisitor].nLoses++;
                }
                else
                {
                    g.otherVisitorScore += 150;
                    Teams[g.otherVisitor].nWins++;
                    Teams[g.otherHome].nLoses++;
                }
                Teams[g.otherHome].nTotalPoints += g.otherHomeScore;
                Teams[g.otherVisitor].nTotalPoints += g.otherVisitorScore;
            }
            if (!Finals)
            {
                CurGame++;
                if (CurGame == NumGames)
                {
                    Finals = true;
                    SortTeams();
                    ref var f = ref Games[CurGame];
                    f.home = Standings[0];
                    f.visitor = Standings[1];
                    if (Standings[0] == 0) f.Level = FinalLevelNames[Standings[1]];
                    else if (Standings[1] == 0) f.Level = FinalLevelNames[Standings[0]];
                    else
                    {
                        f.Level = "";
                        f.otherHome = f.home;
                        f.otherVisitor = f.visitor;
                    }
                }
                SetCurScreen(Screen.Results);
            }
            else SetCurScreen(Screen.FinalResults);
            OpenBook?.Invoke();
        }

        /// <summary>The champion after the final (FEQuidMatchPage.drawFinalResults: the home team when strictly ahead, else the visitor).</summary>
        public int Champion => Games[CurGame].HomeScore > Games[CurGame].VisitorScore ? Games[CurGame].home : Games[CurGame].visitor;

        /// <summary>HPMenu.FEQuidMatchPage.SetCurScreen (state part; the buttons' visibility follows from the screen).</summary>
        public void SetCurScreen(Screen s) => CurScreen = s;

        /// <summary>
        /// The page title's localisation key and number for the current screen (FEQuidMatchPage.SetCurScreen:
        /// Quidditch_07 instructions, Quidditch_09 round # (CurGame+1), Quidditch_14 final, Quidditch_10 round #
        /// results (CurGame), Quidditch_15 final results; START none). The number replaces the first '#'.
        /// </summary>
        public (string key, int number) PageTitle()
        {
            switch (CurScreen)
            {
                case Screen.Instructions: return ("Quidditch_07", 0);
                case Screen.Matchup: return Finals ? ("Quidditch_14", 0) : ("Quidditch_09", CurGame + 1);
                case Screen.Results:
                case Screen.FinalResults: return Finals ? ("Quidditch_15", 0) : ("Quidditch_10", CurGame);
            }
            return (null, 0);
        }

        /// <summary>HPMenu.FEQuidMatchPage.InsertNumber: the first '#' of <paramref name="str"/> becomes <paramref name="value"/>.</summary>
        public static string InsertNumber(string str, int value)
        {
            int off = str?.IndexOf('#') ?? -1;
            if (off < 0) return str;
            return str.Substring(0, off) + value + str.Substring(off + 1);
        }

        /// <summary>HPMenu.FEQuidMatchPage.Notify for StartMatchButton: with the league unlocked, NewMatch and INSTRUCTIONS.</summary>
        public bool PressStartMatch()
        {
            if (Unlocked <= 1) return false;
            NewMatch();
            SetCurScreen(Screen.Instructions);
            return true;
        }

        /// <summary>HPMenu.FEQuidMatchPage.Notify for StartPracticeButton: with broom practice unlocked, run Lev_Tut2.</summary>
        public bool PressStartPractice()
        {
            if (Unlocked <= 0) return false;
            PlayingQuidditch = true;
            RunUrl?.Invoke("Lev_Tut2.unr");
            return true;
        }

        /// <summary>HPMenu.FEQuidMatchPage.handleForward.</summary>
        public void HandleForward()
        {
            switch (CurScreen)
            {
                case Screen.Instructions: SetCurScreen(Screen.Matchup); break;
                case Screen.Matchup: StartGame(); break;
                case Screen.Results: SetCurScreen(Screen.Matchup); break;
                case Screen.FinalResults: SetCurScreen(Screen.Start); break;
            }
        }

        /// <summary>HPMenu.FEQuidMatchPage.handleBackward; returns true when the book should go to the main page (START).</summary>
        public bool HandleBackward()
        {
            switch (CurScreen)
            {
                case Screen.Start: return true;
                case Screen.Instructions: SetCurScreen(Screen.Start); break;
                case Screen.Matchup: SetCurScreen(CurGame == 0 ? Screen.Start : Screen.Results); break;
            }
            return false;
        }
    }
}
