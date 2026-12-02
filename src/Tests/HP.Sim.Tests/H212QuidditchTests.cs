using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.UScript;

namespace HP.Sim.Tests;

/// <summary>
/// H2.12 (hp2quid): Quidditch and broom flight (Quidditch_Intro: Oliver's Snitch lesson and mock game; Quidditch: the
/// matches), the Quidditch board, Peeves. docs/milestones/H2.12.md.
/// </summary>
public class H212QuidditchTests
{
    readonly ITestOutputHelper _o;
    public H212QuidditchTests(ITestOutputHelper o) { _o = o; }

    static string Env(string k, string d) => Environment.GetEnvironmentVariable(k) ?? d;

    internal static Dictionary<string, object> MatchTravel(int match)
    {
        // harry's travel properties for a match start (FEQuidPage: curQuidMatchNum, then LoadLevel("Quidditch.unr")).
        return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["curQuidMatchNum"] = match };
    }

    /// <summary>A watched value as the launcher's event log writes it: actors by name (the log's Class'Map.Name' reduced
    /// to Name), booleans True/False, names (None), integers; floats are not compared.</summary>
    static string Value(Actor a, string key)
    {
        if (key == "@State") return a.GetStateName().ToString();
        var fi = a.GetType().GetField(key);
        if (fi == null) return null;
        var v = fi.GetValue(a);
        return v switch
        {
            null => "None",
            Actor x => x.ObjectName.ToString(),
            bool b => b ? "True" : "False",
            Name n => n.IsNone ? "None" : n.ToString(),
            int i => i.ToString(),
            string str => str,
            Enum e => e.ToString(),
            _ => null,
        };
    }

    static string NormGolden(string v)
    {
        int q = v.IndexOf('\'');
        if (q > 0 && v.EndsWith("'")) { var inner = v.Substring(q + 1, v.Length - q - 2); int dot = inner.LastIndexOf('.'); return dot >= 0 ? inner.Substring(dot + 1) : inner; }
        return v;
    }

    /// <summary>The first frame of every watched (actor, key=value) in the golden and in the sim (same map, the script's
    /// inputs unless <paramref name="input"/> replaces them), printed side by side.</summary>
    internal List<(string m, int g, int s)> Milestones(string map, string name, int to, (string actor, string key)[] keys, Func<int, List<DeviceInput>> input = null,
        Dictionary<string, object> travel = null, int goldFrom = 0)
    {
        // goldFrom: the golden's frame of the level change into the map (a golden that travels in): its frames are taken
        // relative to it and only the rows after it count
        var want = keys.ToHashSet();
        var gold = new Dictionary<string, int>();
        foreach (var e in H23WillowTests.Events("h2_12", name))
            if (e.f - goldFrom > 1 && e.f - goldFrom <= to && want.Contains((e.actor, e.key))) gold.TryAdd($"{e.actor}.{e.key}={NormGolden(e.v)}", e.f - goldFrom);
        foreach (var e in H23WillowTests.Events("h2_12", name, "level"))
            if (e.f - goldFrom > 1 && e.f - goldFrom <= to) { gold.TryAdd("travel", e.f - goldFrom); break; }
        var sim = new Dictionary<string, int>();
        var last = new Dictionary<string, string>();
        var sc = input == null ? LauncherScript.Load(name) : null;
        Unported.Reset();
        var leg = H24TransitionTests.Leg(map, travel, 0, to, null, null, (run, f) =>
        {
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                string an = a.ObjectName.ToString();
                foreach (var (actor, key) in keys)
                {
                    if (actor != an) continue;
                    var v = Value(a, key);
                    if (v == null) continue;
                    string k = $"{actor}.{key}";
                    if (!last.TryGetValue(k, out var o) && f <= 2) { last[k] = v; continue; }
                    if (o == v) continue;
                    last[k] = v;
                    sim.TryAdd($"{k}={v}", f);
                }
            }
        }, input ?? (f => new List<DeviceInput> { sc.Input(f) }), (run, f) => sc?.Before(run, f));
        if (leg.Travel != null) sim["travel"] = leg.Ticks;
        var r = new List<(string, int, int)>();
        foreach (var kv in gold.OrderBy(k => k.Value))
        {
            int s = sim.TryGetValue(kv.Key, out var sf) ? sf : -1;
            r.Add((kv.Key, kv.Value, s));
            _o.WriteLine($"{kv.Key,-64} golden {kv.Value,5}  sim {s,5}  {(s < 0 ? "MISSING" : (s - kv.Value).ToString("+0;-0;0"))}");
        }
        foreach (var kv in sim.Where(k => !gold.ContainsKey(k.Key)).OrderBy(k => k.Value)) _o.WriteLine($"{kv.Key,-64} extra in sim {kv.Value,5}");
        foreach (var kv in Unported.Calls().Take(30)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        return r;
    }

    static readonly (string, string)[] LessonKeys =
    {
        ("QuidditchLessonDirector0", "@State"), ("QuidditchLessonDirector0", "bHarryJoinedPursuit"), ("QuidditchLessonDirector0", "bSeekerJoinedPursuit"),
        ("BroomHarry0", "@State"), ("BroomHarry0", "LookForTarget"), ("BroomHarry0", "KickTargetClassName"),
        ("CutScene0", "@State"), ("CutScene1", "@State"), ("CutScene2", "@State"), ("CutScene5", "@State"), ("CutScene6", "@State"),
        ("Seeker0", "@State"), ("Seeker1", "@State"), ("Bludger0", "@State"), ("Bludger1", "@State"), ("Snitch0", "@State"),
    };

    static readonly (string, string)[] MatchKeys =
    {
        ("QuidditchDirector1", "@State"), ("QuidditchDirector1", "bHarryJoinedPursuit"), ("QuidditchDirector1", "bSeekerJoinedPursuit"), ("QuidditchDirector1", "bGryffWon"),
        ("QuidditchDirector1", "EndCue"), ("QuidditchDirector1", "ScorePhase"),
        ("BroomHarry1", "@State"), ("BroomHarry1", "LookForTarget"),
        ("CutScene0", "@State"), ("CutScene1", "@State"), ("CutScene6", "@State"),
        ("Seeker1", "@State"), ("Seeker1", "bCatchingTarget"), ("Seeker1", "bCaughtTarget"), ("Bludger0", "@State"), ("Bludger1", "@State"),
        ("QuidScoreManager0", "@State"),
    };

    /// <summary>
    /// Golden quid_match (work\ref\hp2\traces\h2_12; Quidditch loaded directly, match 0 against Hufflepuff, no input):
    /// exact through the intro scenes, the start of play (Director StartGame 1485: GamePlay, score phase 1, Harry on the
    /// Snitch, the Bludgers seeking, the teams launched, the score board) and the Seeker's return to its path (1758). From
    /// there the course depends on the flight (the interpolation of the splines and the broom physics are approximations,
    /// H2.2; the random stream differs, H2.5): who joins the pursuit when, the Bludgers' launches and the moment the Seeker
    /// has caught up (golden 3127, sim within 60 frames) are listed and only their presence (and order) required: the
    /// Seeker pursues, catches (GameLost), the loss scene, the level change to Grounds_hub.
    /// </summary>
    [SkippableFact]
    public void MatchMatchesGolden()
    {
        var r = Milestones("Quidditch", "quid_match", 5200, MatchKeys);
        foreach (var x in r.Where(x => x.g <= 1758))
            Assert.True(x.s == x.g, $"{x.m}: golden {x.g}, sim {x.s}");
        Assert.Equal(14, r.Count(x => x.g <= 1758));
        int Sim(string m) => r.First(x => x.m == m).s;
        int lost = Sim("QuidditchDirector1.@State=GameLost"), pursue = Sim("Seeker1.@State=Pursue");
        Assert.True(pursue > 1758 && lost > pursue, $"Seeker pursues {pursue}, catches {lost}");
        Assert.InRange(lost, 3127 - 60, 3127 + 60);
        Assert.Equal(lost + 50, Sim("Seeker1.bCaughtTarget=True"));
        Assert.True(Sim("CutScene6.@State=Running") > lost, "the loss scene");
        Assert.True(Sim("travel") > lost, "the level change to Grounds_hub");
        Assert.True(Sim("Bludger0.@State=Pursue") > 1485 && Sim("Bludger1.@State=Pursue") > 1485, "the Bludgers launch at Harry");
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.Contains("Quidditch") || k.Contains("Broom") || k.Contains("Snitch") || k.Contains("Bludger") || k.Contains("Director"));
    }

    /// <summary>
    /// Golden quid_lesson (Quidditch_Intro loaded directly; Oliver's lesson): exact through the level-load scene (Harry's
    /// cut actions 2688/3102), StartSnitchLesson (3272: GameSnitchLesson, Harry on the Snitch, the Bludgers seeking) and
    /// within 6 frames the pursuit and reach (Harry's flight decides them). The golden's RightMouse presses at 4900–5200
    /// came while the progress was under 98 (the reach animation, no catch) and are not replayed (the sim's flight puts
    /// the progress over 98 earlier, so a press there catches — CatchInTheLesson covers it). The lesson ends on its timer
    /// once Oliver's comment is over (golden 5722; Oliver's lines are a random pick, the sim's end lies within 300
    /// frames); the rest is fixed relative to that end: the mock-game scenes, GameMockGame, the Gryffindor Seeker's
    /// pursuit and catch (the sim's own random lines move it by up to 15 frames), the closing scenes.
    /// </summary>
    [SkippableFact]
    public void LessonMatchesGolden()
    {
        var r = Milestones("Quidditch_Intro", "quid_lesson", 13000, LessonKeys, f => new List<DeviceInput> { new DeviceInput() });
        foreach (var x in r.Where(x => x.g <= 3273))
            Assert.True(x.s == x.g, $"{x.m}: golden {x.g}, sim {x.s}");
        Assert.Equal(12, r.Count(x => x.g <= 3273));
        int G(string m) => r.First(x => x.m == m).g;
        int Sim(string m) => r.First(x => x.m == m).s;
        Assert.InRange(Sim("QuidditchLessonDirector0.bHarryJoinedPursuit=True") - G("QuidditchLessonDirector0.bHarryJoinedPursuit=True"), -6, 6);
        int end = Sim("QuidditchLessonDirector0.@State=GameCutScene"), gEnd = G("QuidditchLessonDirector0.@State=GameCutScene");
        Assert.InRange(end - gEnd, -300, 300);
        foreach (var m in new[] { "CutScene1.@State=Running", "BroomHarry0.LookForTarget=None", "CutScene6.@State=Running", "CutScene1.@State=Finished",
                     "QuidditchLessonDirector0.@State=GameMockGame", "Seeker1.@State=GetBackOnPath", "CutScene6.@State=Finished" })
            Assert.True(Sim(m) - end == G(m) - gEnd, $"{m}: golden {G(m)} ({G(m) - gEnd:+0;-0} after the lesson's end), sim {Sim(m)} ({Sim(m) - end:+0;-0})");
        foreach (var m in new[] { "Seeker1.@State=Fly", "Seeker1.@State=Pursue", "QuidditchLessonDirector0.@State=PendingEvent", "CutScene5.@State=Running" })
            Assert.InRange(Sim(m) - end - (G(m) - gEnd), -15, 15);
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.Contains("Quidditch") || k.Contains("Broom") || k.Contains("Snitch") || k.Contains("Bludger") || k.Contains("Director") || k.Contains("OliverWood"));
    }

    /// <summary>
    /// Golden quid_final (hp2quid2; Quidditch, then the console's BroomHarry curQuidMatchNum 5 / QuidditchDirector
    /// bForceFinalMatch and a relative travel back into Quidditch at frame 10: "Start match: 5, 'Slytherin'"; no input).
    /// Frames relative to the travel. Exact through the final's intro (its own shorter intro: CutScene0 1428, StartGame
    /// 1458: the Bludgers seeking, Harry on the Snitch, the Seeker back on his path; 12 rows); the Seeker's flight exact
    /// (Fly 1731), his pursuit and catch within 15 frames (golden 1782 / 2592–2642, sim −4). Listed only: who joins the
    /// pursuit when and the Bludgers' launches (the flight approximation, H2.2); in the original the Slytherin Seeker's
    /// catch is the loss (GameLost 2592, before the 30 s trench timer), in the sim the Bludgers wear Harry's health down
    /// first (BroomDying 2434, GameLost 2559) — open (§7.5). H2.13: with Engine.Wind ported (its fluctuation draws three
    /// appFrand per tick per wind) the sim's final is lost by the Seeker's catch too (GameLost 2619, +27).
    /// </summary>
    [SkippableFact]
    public void FinalMatchMatchesGolden()
    {
        var r = Milestones("Quidditch", "quid_final", 2700, MatchKeys, f => new List<DeviceInput> { new DeviceInput() }, MatchTravel(5), goldFrom: 10);
        foreach (var x in r.Where(x => x.g <= 1459 && x.m != "travel"))
            Assert.True(x.s == x.g, $"{x.m}: golden {x.g}, sim {x.s}");
        Assert.Equal(12, r.Count(x => x.g <= 1459 && x.m != "travel"));
        int G(string m) => r.First(x => x.m == m).g;
        int Sim(string m) => r.First(x => x.m == m).s;
        Assert.Equal(G("Seeker1.@State=Fly"), Sim("Seeker1.@State=Fly"));
        foreach (var m in new[] { "Seeker1.@State=Pursue", "Seeker1.bCatchingTarget=True", "Seeker1.bCaughtTarget=True" })
            Assert.InRange(Sim(m) - G(m), -30, 30);   // H2.13: with Engine.Wind's per-tick draws (two winds, appFrand) +27; the loss is now the Seeker's catch, as in the original
        Assert.True(Sim("QuidditchDirector1.@State=GameLost") > 1458, "the final is lost without input");
    }

    /// <summary>
    /// The Snitch lesson's catch: the action key while the progress is over 98 and the Snitch in reach — Harry catches
    /// (BroomHarry.Catching, the catch sound, the Snitch's proxy held), SnitchLessonEvents.Caught, then the pending end
    /// (the long whistle after Oliver's line) and the cut-scene state; an early press only plays the miss animation.
    /// </summary>
    [SkippableFact]
    public void CatchInTheLesson()
    {
        int miss = -1, catching = -1, pending = -1, cut = -1;
        bool held = false, pressed = false;
        HPawn proxy = null;
        Unported.Reset();
        var leg = H24TransitionTests.Leg("Quidditch_Intro", null, 0, 6500, null, null, (run, f) =>
        {
            var d = run.World.Actors.OfType<QuidditchLessonDirector>().First();
            var h = (BroomHarry)run.Host.PawnOf(0);
            if (miss < 0 && h.AnimSequence == "Miss") miss = f;
            if (catching < 0 && h.IsInState("Catching")) catching = f;
            if (pending < 0 && d.IsInState("PendingEvent")) pending = f;
            if (pending > 0 && cut < 0 && d.IsInState("GameCutScene")) cut = f;
            if (h.bCaughtTarget && d.Snitch?.CatchProxy != null && d.Snitch.CatchProxy.Owner == h) { held = true; proxy = d.Snitch.CatchProxy; }
            pressed = f == 3500 || (catching < 0 && f > 3600 && f % 20 == 0 && d.bCanReachForSnitch && d.fProgressPercent > 98f);
        }, f => new List<DeviceInput> { pressed ? new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } : new DeviceInput() });
        _o.WriteLine($"miss {miss}, catching {catching}, pending {pending}, cut scene {cut}, proxy held {held} ({proxy?.ObjectName})");
        Assert.InRange(miss, 3501, 3540);
        Assert.True(catching > 3600, "caught");
        Assert.True(held, "the Snitch's catch proxy in Harry's hand");
        Assert.Equal(catching, pending);
        Assert.True(cut >= pending + 300, "the end after Oliver's line and the whistle (at least 5 s)");
    }

    /// <summary>
    /// A test player on the broom: the action key on the Seeker when he is in kicking reach (kicks cost him health; at none
    /// he is stunned and falls away, out of Harry's way) and on the Snitch when it may be caught; steering (the broom
    /// yaw/pitch buttons move Harry's tracking offset) at the Seeker while he is near and in the way, else back behind the
    /// Snitch. From <see cref="From"/> (the start of play).
    /// </summary>
    internal sealed class BroomBot
    {
        public int From = 1485, Catching = -1;
        bool _pressed; float _turn, _up;
        public void Think(QuidditchDirector d, BroomHarry h, int f)
        {
            if (Catching < 0 && h.IsInState("Catching")) Catching = f;
            bool active = Catching < 0 && f > From && h.IsInState("PlayerWalking");
            bool seekerClose = d.Seeker != null && !d.Seeker.bStunned && VSize(d.Seeker.Location - h.Location) < h.CollisionRadius * 3f;
            _pressed = active && f % 10 == 0 && ((d.bCanReachForSnitch && d.fProgressPercent > 98f) || (!d.bCanReachForSnitch && seekerClose));
            _turn = _up = 0f;
            if (active && d.Snitch != null)
            {
                bool chase = !d.bCanReachForSnitch && d.Seeker != null && !d.Seeker.bStunned && VSize(d.Seeker.Location - h.Location) < 800f;
                var to = (chase ? d.Seeker.Location : d.Snitch.Location) - h.Location;
                GetAxes(h.Rotation, out _, out var y, out var z);
                float side = Dot(to, y), vert = Dot(to, z);
                if (Abs(side) > 15f) _turn = side > 0 ? 1f : -1f;
                if (Abs(vert) > 15f) _up = vert > 0 ? 1f : -1f;
            }
        }
        public List<DeviceInput> Input() => new List<DeviceInput> { _pressed
            ? new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump, aTurn = _turn, aForward = _up }
            : new DeviceInput { aTurn = _turn, aForward = _up } };
    }

    void Status(QuidditchDirector d, BroomHarry h, int f) =>
        _o.WriteLine($"{f} {d.GetStateName()} progress {d.fProgressPercent:0.0} reach {d.bCanReachForSnitch} trench {d.bInTrench} phase {d.ScorePhase} score {d.GryffScore}-{d.OpponentScore} harry {h.GetStateName()} health {h.GetHealthCount()}"
            + $" snitch {(d.Snitch == null ? -1 : VSize(d.Snitch.Location - h.Location)):0} seeker {(d.Seeker == null ? -1 : VSize(d.Seeker.Location - h.Location)):0} offs {h.fTargetTrackHorzOffset:0},{h.fTargetTrackVertOffset:0}");

    /// <summary>
    /// A match won (match 0, against Hufflepuff; the test player above, no test help): the catch onto the win path
    /// (BroomHarry.Catching → GetOnPath IP_HarryWin_Loop), the Seeker to the loser's spot, GameWon: 150 to Gryffindor,
    /// the result stored in quidGameResults[0] (won, scores, house points = the margin, also on the house-points counter),
    /// the win scene and the level change.
    /// </summary>
    [SkippableFact]
    public void MatchWonStoresTheResult()
    {
        int won = -1;
        int housePointsBefore = -1, housePointsAfter = -1;
        harry.QuidGameResult res = default;
        int gryff = 0, opp = 0;
        var bot = new BroomBot();
        var leg = H24TransitionTests.Leg("Quidditch", null, 0, 12000, null, null, (run, f) =>
        {
            var d = run.World.Actors.OfType<QuidditchDirector>().First();
            var h = (BroomHarry)run.Host.PawnOf(0);
            if (housePointsBefore < 0 && f > 10) housePointsBefore = h.managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)).nCount;
            bot.Think(d, h, f);
            if (won < 0 && d.IsInState("GameWon")) won = f;
            if (won > 0 && f == won + 600)
            {
                res = h.quidGameResults[0];
                gryff = d.GryffScore; opp = d.OpponentScore;
                housePointsAfter = h.managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)).nCount;
            }
            if (f % 120 == 0) Status(d, h, f);
        }, f => bot.Input());
        int catching = bot.Catching;
        _o.WriteLine($"catching {catching}, won {won}, score {gryff}-{opp}, result won {res.bWon} {res.myScore}-{res.OpponentScore} points {res.HousePoints}, house points {housePointsBefore} → {housePointsAfter}, travel {leg.Travel} at {leg.Ticks}");
        Assert.True(catching > 1485 && won == catching, "caught → GameWon");
        Assert.True(res.bWon);
        Assert.Equal(gryff, res.myScore);
        Assert.Equal(opp, res.OpponentScore);
        Assert.True(gryff >= 150);
        Assert.Equal(Math.Max(gryff - opp, 0), res.HousePoints);
        Assert.Equal(housePointsBefore + res.HousePoints, housePointsAfter);
        Assert.Equal("Grounds_Hub.unr", leg.Travel);
    }

    /// <summary>
    /// The final (match 5, against Slytherin; Harry with the Nimbus 2001 and the Quidditch armour from the shop, as the
    /// game's progression gives them; the test player above): the progress is held at 98 outside the trench; 30 s into
    /// play the GoingIntoTrench scene, ContinueGame (bInTrench, the Snitch onto IPSnitchTrench), the trench run; the catch
    /// in the trench (no win path: BroomHarry.CatchTarget without one), GameWon, the cup won, the result stored in
    /// quidGameResults[5], the level change.
    /// </summary>
    [SkippableFact]
    public void FinalTrenchRunWon()
    {
        int won = -1, trench = -1, trenchScene = -1, play = -1;
        float maxOutside = 0f;
        harry.QuidGameResult res = default;
        bool cup = false;
        var bot = new BroomBot();
        var last = new Dictionary<string, string>();
        Unported.Reset();
        var leg = H24TransitionTests.Leg("Quidditch", MatchTravel(5), 0, 12000, null, null, (run, f) =>
        {
            var d = run.World.Actors.OfType<QuidditchDirector>().First();
            var h = (BroomHarry)run.Host.PawnOf(0);
            if (f == 2)
            {
                Assert.True(d.bFinalMatch);
                h.managerStatus.GetStatusItem(typeof(StatusGroupQGear), typeof(StatusItemNimbus)).IncrementCount(1);
                h.managerStatus.GetStatusItem(typeof(StatusGroupQGear), typeof(StatusItemQArmor)).IncrementCount(1);
            }
            bot.Think(d, h, f);
            if (play < 0 && d.IsInState("GamePlay")) play = f;
            if (play > 0 && !d.bInTrench && d.IsInState("GamePlay")) maxOutside = Math.Max(maxOutside, d.fProgressPercent);
            if (trenchScene < 0 && run.World.Actors.OfType<CutScene>().Any(c => c.ObjectName.ToString() == "CutScene7" && c.IsInState("Running"))) trenchScene = f;
            if (trench < 0 && d.bInTrench) trench = f;
            if (won < 0 && d.IsInState("GameWon")) won = f;
            if (won > 0 && f == won + 600) { res = h.quidGameResults[5]; cup = d.bWonCup; }
            if (f % 600 == 0) Status(d, h, f);
        }, f => bot.Input());
        _o.WriteLine($"play {play}, trench scene {trenchScene}, in trench {trench}, max progress outside {maxOutside:0.0}, catching {bot.Catching}, won {won}, cup {cup}, result {res.bWon} {res.myScore}-{res.OpponentScore}, travel {leg.Travel} at {leg.Ticks}");
        foreach (var kv in Unported.Calls().Take(20)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.True(play > 0);
        Assert.True(maxOutside <= 98f, "held at 98 before the trench");
        Assert.InRange(trenchScene - play, 30 * 60 - 60, 30 * 60 + 300);   // the 30 s timer, then the scene starts on the next chance
        Assert.True(trench > trenchScene, "ContinueGame after the scene");
        Assert.True(bot.Catching > trench && won == bot.Catching, "caught in the trench → GameWon");
        Assert.True(cup, "bWonCup");
        Assert.True(res.bWon);
        Assert.Equal("Grounds_Hub.unr", leg.Travel);
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.Contains("Quidditch") || k.Contains("Broom") || k.Contains("Snitch") || k.Contains("Director"));
    }

    /// <summary>
    /// The functions the HP.Coverage rerun still reached (H2.12 follow-up, hp2quid2): the Credits map's script runs
    /// harry's RunCredits (the book's credits page, "CREDITS" to the host); BeanRewardRoom's timer lasts by Gryffindor's
    /// lead; Ch6WizardCard's gold card timer has its own bar; harry's cut commands for house points and the potion
    /// ingredients. No stub of these is reached.
    /// </summary>
    [SkippableFact]
    public void CoverageStubsPorted()
    {
        Unported.Reset();
        string page = null;
        H24TransitionTests.Leg("Credits", null, 0, 600, null, null, (run, f) => { if (page == null) Hp2MenuRequests.Take(run.World, out page); });
        Assert.Equal("CREDITS", page);

        // Engine.TriggerLight (Adv1Willow's 7): resolved to the hand port, its brightness remembered at BeginPlay
        var leg = H24TransitionTests.Leg("Adv1Willow", null, 0, 60, null, null);
        var tls = leg.Host.World.Actors.OfType<HP.Game.HP2.Engine.TriggerLight>().ToList();
        foreach (var tl in tls) _o.WriteLine($"{tl.ObjectName} state {tl.GetStateName()} on {tl.bInitiallyOn} change {tl.ChangeTime} remain {tl.RemainOnTime} initial {tl.InitialBrightness} now {tl.LightBrightness} alpha {tl.Alpha:0.00}");
        Assert.Equal(7, tls.Count);
        Assert.All(tls, tl => Assert.True(tl.InitialBrightness > 0f && tl.DrawType == EDrawType.DT_None));

        leg = H24TransitionTests.Leg("Ch6WizardCard", null, 0, 30, null, null);
        var gold = leg.Host.World.Actors.OfType<GoldCardTimerManager>().FirstOrDefault();
        if (gold != null)
        {
            Assert.Equal(55f, gold.fFULL_OFFSET_X);
            Assert.Equal("HP2_Menu.Icon.HP2GoldCardTimerEmpty", gold.textureTimerEmpty.Path);
        }

        leg = H24TransitionTests.Leg("BeanRewardRoom", null, 0, 30, null, null);
        var h = (harry)leg.Host.PawnOf(0);
        var sg = h.managerStatus.GetStatusGroup(typeof(StatusGroupHousePoints));
        int Pts(Type t) => sg.GetStatusItem(t).nCount;
        int lead = Pts(typeof(StatusItemGryffindorPts)) - Math.Max(Math.Max(Pts(typeof(StatusItemRavenclawPts)), Pts(typeof(StatusItemHufflePuffPts))), Pts(typeof(StatusItemSlytherinPts)));
        var bt = leg.Host.World.Actors.OfType<BeanRoomTimerManager>().First();
        bt.fDuration = 0f;
        h.CutCommand("AddHPointsG " + (200 - lead), "", false);
        _o.WriteLine($"lead before {lead}, after {Pts(typeof(StatusItemGryffindorPts))}");
        Assert.Equal(150f, bt.GetTimerDuration());   // a lead of 200: over 190
        bt.fDuration = 0f;
        h.CutCommand("AddHPointsG 2000", "", false);
        Assert.Equal(400f, bt.GetTimerDuration());

        h.managerStatus.AddBicorn(1);
        int bicorn = h.managerStatus.GetStatusItem(typeof(StatusGroupPolyIngr), typeof(StatusItemBicorn)).nCount;
        Assert.True(bicorn > 0);
        Assert.True(h.CutCommand("GiveHermioneBicorn", "", false));
        Assert.Equal(bicorn - 1, h.managerStatus.GetStatusItem(typeof(StatusGroupPolyIngr), typeof(StatusItemBicorn)).nCount);
        Assert.True(h.CutCommand("SetHub9CeremonyFlag", "", false));
        Assert.True(h.bHub9CeremonyFlag);
        Assert.True(h.CutCommand("PutGryffInLead", "", false));
        foreach (var kv in Unported.Calls()) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.Contains("RunCredits") || k.Contains("TimerManager") || k.Contains("ClientPlaySound") || k.Contains("harry.CutCommand"));
    }

    /// <summary>Diagnostics: the test player in match H212_MATCH (default 5, the final) for H212_TO frames.</summary>
    [SkippableFact]
    public void BotDiag()
    {
        Skip.If(Environment.GetEnvironmentVariable("H212_DIAG") == null, "diagnostic (H212_DIAG=1)");
        int match = int.Parse(Env("H212_MATCH", "5")), to = int.Parse(Env("H212_TO", "9000"));
        var bot = new BroomBot();
        var last = new Dictionary<string, string>();
        Unported.Reset();
        var leg = H24TransitionTests.Leg("Quidditch", MatchTravel(match), 0, to, null, null, (run, f) =>
        {
            var d = run.World.Actors.OfType<QuidditchDirector>().First();
            var h = (BroomHarry)run.Host.PawnOf(0);
            bot.Think(d, h, f);
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe || !(a is Director || a is CutScene || a is BroomHarry || a is Snitch)) continue;
                string k = a.ObjectName.ToString(), v = a.GetStateName().ToString();
                if (last.TryGetValue(k, out var o) && o == v) continue;
                last[k] = v;
                _o.WriteLine($"{f,6} {k} -> {v}");
            }
            if (f % 120 == 0) Status(d, h, f);
        }, f => bot.Input());
        _o.WriteLine($"catching {bot.Catching}, travel {leg.Travel} at {leg.Ticks}");
        foreach (var kv in Unported.Calls().Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }

    /// <summary>
    /// Grounds_hub's Quidditch board (hgame.QuidditchKiosk): bumped by Harry it asks the front end for the book's Quidditch
    /// page ("QUID", once; then 2 s of debounce); the match the page starts (curQuidMatchNum, harry.LoadLevel) travels to
    /// Quidditch with the match number.
    /// </summary>
    [SkippableFact]
    public void QuidditchBoardOpensTheMatchPage()
    {
        string page = null;
        int asked = -1;
        var leg = H24TransitionTests.Leg("Grounds_hub", null, 0, 400, null, null, (run, f) =>
        {
            var k = run.World.Actors.OfType<QuidditchKiosk>().FirstOrDefault();
            var h = (harry)run.Host.PawnOf(0);
            if (f == 99) h.bIsGoyle = false;   // Grounds_hub without travel starts with the Goyle flag of the default game state
            if (f == 100 && k != null) { _o.WriteLine($"kiosk {k.ObjectName} state {k.GetStateName()} node {k.StateNode.GetType().FullName} probing {k.IsProbing("Bump")} in gstate {k.bInCurrentGameState} harry {h.GetType().Name} goyle {h.bIsGoyle}"); k.Bump(h); }
            if (asked < 0 && Hp2MenuRequests.Take(run.World, out page)) asked = f;
            if (f == 110 && k != null) Assert.True(k.IsInState("debounce"), "kiosk state " + k.GetStateName());
            if (f == 200) { h.curQuidMatchNum = 2; h.LoadLevel("Quidditch.unr"); }
        });
        Assert.Equal("QUID", page);
        Assert.Equal(100, asked);
        Assert.Equal("Quidditch", Hp2LevelFlow.MapOfUrl(leg.Travel));
        var travel = Hp2LevelFlow.CaptureTravel((PlayerPawn)leg.Host.PawnOf(0), H22FlowTests.Registry(TestData.RequireHP2()));
        Assert.Equal(2, Convert.ToInt32(travel["curQuidMatchNum"]));
    }


    /// <summary>
    /// Grandstaircase_hub's Peeves (hgame.Peeves, Type Annoyance): he laughs and would throw ectoplasm, but the hub's
    /// level-load scene captures Harry at once, so he flies off along his DeathPatrolPoint chain laughing at each point
    /// and vanishes (stateDestroyPeeves). No Peeves stub reached.
    /// </summary>
    [SkippableFact]
    public void PeevesAnnoysHarryAndLeaves()
    {
        var states = new Dictionary<string, int>();
        int ecto = -1, gone = -1;
        Unported.Reset();
        var leg = H24TransitionTests.Leg("Grandstaircase_hub", null, 0, 1500, null, null, (run, f) =>
        {
            var p = run.World.Actors.OfType<Peeves>().FirstOrDefault(a => !a.bDeleteMe);
            if (p == null) { if (gone < 0 && states.Count > 0) gone = f; return; }
            states.TryAdd(p.GetStateName().ToString(), f);
            if (ecto < 0 && run.World.Actors.OfType<spellEcto>().Any(e => !e.bDeleteMe)) ecto = f;
        });
        foreach (var kv in states.OrderBy(k => k.Value)) _o.WriteLine($"{kv.Value,5} {kv.Key}");
        _o.WriteLine($"ecto {ecto}, gone {gone}");
        // The hub's level-load scene captures the player at frame 14: an annoying Peeves goes away at once
        // (Peeves.PlayerCutCapture), laughing at each point of his chain, and vanishes at its end.
        Assert.Equal(2, states["stateAnnoyHarry"]);
        Assert.Equal(14, states["GoAway"]);
        Assert.True(states["stateDestroyPeeves"] > 14, "the chain's end");
        Assert.True(gone > states["stateDestroyPeeves"], "destroyed");
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.Contains("Peeves"));
    }

    /// <summary>Diagnostics: the golden comparisons printed (H212_DIAG; H212_GOLDEN quid_lesson | quid_match).</summary>
    [SkippableFact]
    public void GoldenDiag()
    {
        Skip.If(Environment.GetEnvironmentVariable("H212_DIAG") == null, "diagnostic (H212_DIAG=1)");
        string g = Env("H212_GOLDEN", "quid_match");
        if (g == "quid_lesson") Milestones("Quidditch_Intro", "quid_lesson", 13000, LessonKeys, f => new List<DeviceInput> { new DeviceInput() });
        else Milestones("Quidditch", "quid_match", 5200, MatchKeys);
    }

    /// <summary>Diagnostics (no assertions): H212_MAP (Quidditch_Intro), H212_TO frames, H212_SKIP "from-to" frames with
    /// the skip key, H212_MATCH (travel curQuidMatchNum), H212_ACTION "f1,f2,.." action presses; prints the state changes
    /// of the Quidditch actors, Harry every 300 frames, the unported functions reached.</summary>
    [SkippableFact]
    public void Diag()
    {
        Skip.If(Environment.GetEnvironmentVariable("H212_DIAG") == null, "diagnostic (H212_DIAG=1)");
        string map = Env("H212_MAP", "Quidditch_Intro");
        int to = int.Parse(Env("H212_TO", "3000"));
        var skip = Env("H212_SKIP", "").Split('-', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        var actions = Env("H212_ACTION", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
        string matchS = Env("H212_MATCH", "");
        var travel = matchS == "" ? null : MatchTravel(int.Parse(matchS));
        var last = new Dictionary<string, string>();
        Unported.Reset();
        var leg = H24TransitionTests.Leg(map, travel, 0, to, null, null, (run, f) =>
        {
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                if (!(a is Director || a is BroomHarry || a is QuidditchPlayer || a is QuidditchPawn || a is CutScene || a is BroomHoopTrail || a is Peeves || a is QuidScoreManager)) continue;
                if (a is QuidditchCameraTarget) continue;
                string k = a.ObjectName.ToString(), v = a.GetStateName().ToString();
                if (last.TryGetValue(k, out var o) && o == v) continue;
                last[k] = v;
                _o.WriteLine($"{f,6} {k} -> {v}");
            }
            if (Environment.GetEnvironmentVariable("H212_PROBE") != null && f % 60 == 0 && run.Host.PawnOf(0) is BroomHarry hp && hp.Cam != null)
                foreach (var b in run.World.Actors.OfType<Bludger>())
                {
                    var cam = hp.Cam;
                    var dir = Normal(b.Location - cam.Location);
                    float dot = Dot(dir, ToVector(cam.Rotation));
                    _o.WriteLine($"{f,6} {b.ObjectName} {b.GetStateName()} dist {VSize(b.Location - hp.Location):0} prox {b.fLaunchProximity} cansee {cam.CanSee(b)} camrot {cam.Rotation} dot {dot:0.00} sight {cam.SightRadius} periph {cam.PeripheralVision} target {b.Target?.ObjectName}");
                }
            if (f % 300 == 0 && run.Host.PawnOf(0) is BroomHarry h)
            {
                var d = run.World.Actors.OfType<QuidditchDirector>().FirstOrDefault();
                _o.WriteLine($"{f,6} harry {h.Location} rot {h.Rotation} vel {VSize(h.Velocity):0} phys {h.Physics} health {h.GetHealthCount()} look {h.LookForTarget?.ObjectName}"
                    + (d != null ? $" progress {d.fProgressPercent:0.0} trackdist {d.fSnitchTrackDist:0.0} score {d.GryffScore}-{d.OpponentScore}" : ""));
            }
        }, f =>
        {
            var b = DeviceButtons.None;
            if (skip.Length == 2 && f >= skip[0] && f <= skip[1]) b |= DeviceButtons.SkipCutScene;
            if (actions.Contains(f)) b |= DeviceButtons.Jump;
            return new List<DeviceInput> { new DeviceInput { Buttons = b, Pressed = b } };
        });
        _o.WriteLine($"travel {leg.Travel} at {leg.Ticks}");
        foreach (var kv in Unported.Calls().Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }

    /// <summary>
    /// The snapshot round trip on both Quidditch maps (as HP.Coverage checks it): a snapshot taken during play restores
    /// into a fresh load byte-identically and both worlds stay identical for 30 ticks. It failed while the CutScript's
    /// unique cue counter was process-wide (a restored world generated other cue names).
    /// </summary>
    [SkippableTheory]
    [InlineData("Quidditch_Intro", 600)]
    [InlineData("Quidditch_Intro", 3400)]
    [InlineData("Quidditch", 600)]
    [InlineData("Quidditch", 2000)]
    public void SnapshotRoundTrip(string map, int at)
    {
        var game = TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), map, null);
        var host = new SimHost(w);
        host.AddPlayer(0);
        for (int t = 0; t < at; t++) host.Step(host.Tick, null);
        var bytes = host.Snapshot();
        var w2 = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), map, null);
        Snapshot.Restore(w2, bytes);
        Assert.True(bytes.AsSpan().SequenceEqual(Snapshot.Save(w2)), "save → restore → save");
        var host2 = new SimHost(w2);
        for (int t = 0; t < 30; t++) { host.Step(host.Tick, null); host2.Step(host2.Tick, null); }
        bool same = Snapshot.Save(w).AsSpan().SequenceEqual(Snapshot.Save(w2));
        if (!same) DiffWorlds(w, w2, 30);
        Assert.True(same, "the restored world differs after 30 ticks");
    }

    /// <summary>Diagnostics: the first field that differs between a world and its snapshot-restored copy (H212_MAP,
    /// H212_TO ticks before the snapshot, then up to 60 ticks compared).</summary>
    [SkippableFact]
    public void SnapshotDivergence()
    {
        Skip.If(Environment.GetEnvironmentVariable("H212_DIAG") == null, "diagnostic (H212_DIAG=1)");
        var game = TestData.RequireHP2();
        string map = Env("H212_MAP", "Quidditch_Intro");
        int to = int.Parse(Env("H212_TO", "600"));
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), map, null);
        var host = new SimHost(w);
        host.AddPlayer(0);
        for (int t = 0; t < to; t++) host.Step(host.Tick, null);
        var bytes = host.Snapshot();
        var w2 = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), map, null);
        Snapshot.Restore(w2, bytes);
        var host2 = new SimHost(w2);
        if (!bytes.AsSpan().SequenceEqual(Snapshot.Save(w2))) { _o.WriteLine("save→restore→save differs:"); if (DiffWorlds(w, w2, -1)) return; }
        for (int t = 0; t < 60; t++)
        {
            host.Step(host.Tick, null);
            host2.Step(host2.Tick, null);
            if (DiffWorlds(w, w2, t)) return;
        }
        _o.WriteLine("no divergence in 60 ticks");
    }

    /// <summary>The first serialised value that differs between two worlds (live actors in order; actor references by
    /// their index among the live actors, as the snapshot writes them).</summary>
    bool DiffWorlds(World w, World w2, int t)
    {
        var la = w.Actors.Where(a => a != null && !a.bDeleteMe).ToList();
        var lb = w2.Actors.Where(a => a != null && !a.bDeleteMe).ToList();
        if (la.Count != lb.Count) { _o.WriteLine($"t={t} live actors {la.Count} vs {lb.Count}"); return true; }
        var ia = new Dictionary<Actor, int>(ReferenceEqualityComparer.Instance); var ib = new Dictionary<Actor, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < la.Count; i++) { ia[la[i]] = i; ib[lb[i]] = i; }
        string Ref(Actor a, Dictionary<Actor, int> idx) => a == null ? "null" : idx.TryGetValue(a, out var i) ? i.ToString() : $"-1({a.ObjectName}{(a.bDeleteMe ? " deleted" : " not listed")})";
        string Cmp(object x, object y, Type ft, string path)
        {
            if (typeof(Actor).IsAssignableFrom(ft))
            {
                string rx = Ref(x as Actor, ia), ry = Ref(y as Actor, ib);
                bool sx = rx.StartsWith("-1") || rx == "null", sy = ry.StartsWith("-1") || ry == "null";
                return (sx && sy) || rx == ry ? null : $"{path} {rx} vs {ry}";
            }
            if (x == null || y == null) return x == null && y == null ? null : $"{path} {x ?? "null"} vs {y ?? "null"}";
            if (x is Array arx)
            {
                var ary = (Array)y;
                if (arx.Length != ary.Length) return $"{path} length {arx.Length} vs {ary.Length}";
                for (int i = 0; i < arx.Length; i++) { var r = Cmp(arx.GetValue(i), ary.GetValue(i), ft.GetElementType(), $"{path}[{i}]"); if (r != null) return r; }
                return null;
            }
            if (x is System.Collections.IList lx)
            {
                var ly = (System.Collections.IList)y;
                if (lx.Count != ly.Count) return $"{path} count {lx.Count} vs {ly.Count}";
                var et = ft.GetGenericArguments()[0];
                for (int i = 0; i < lx.Count; i++) { var r = Cmp(lx[i], ly[i], et, $"{path}[{i}]"); if (r != null) return r; }
                return null;
            }
            if (ft.IsValueType && !ft.IsPrimitive && !ft.IsEnum && ft != typeof(Name) && ft != typeof(ObjRef) && ft != typeof(Vector) && ft != typeof(Rotator))
            {
                foreach (var sf in Snapshot.Layout.StructFields(ft)) { var r = Cmp(sf.GetValue(x), sf.GetValue(y), sf.FieldType, path + "." + sf.Name); if (r != null) return r; }
                return null;
            }
            return Equals(x, y) ? null : $"{path} {x} vs {y}";
        }
        int n = 0;
        foreach (var kv in w.ClassUnique) if (!w2.ClassUnique.TryGetValue(kv.Key, out var v2) || v2 != kv.Value) { _o.WriteLine($"t={t} ClassUnique[{kv.Key}] {kv.Value} vs {v2}"); n++; }
        for (int i = 0; i < la.Count && n < 12; i++)
        {
            var x = la[i]; var y = lb[i];
            if (x.GetType() != y.GetType()) { _o.WriteLine($"t={t} slot {i} {x.GetType().Name} vs {y.GetType().Name}"); return true; }
            if (x.GetStateName() != y.GetStateName()) { _o.WriteLine($"t={t} {x.ObjectName} state {x.GetStateName()} vs {y.GetStateName()}"); n++; }
            if (x.CodePC != y.CodePC || x.LatentAction != y.LatentAction) { _o.WriteLine($"t={t} {x.ObjectName} pc {x.CodePC}/{x.LatentAction} vs {y.CodePC}/{y.LatentAction}"); n++; }
            foreach (var fi in Snapshot.Layout.For(x.GetType()).Fields)
            {
                var r = Cmp(fi.GetValue(x), fi.GetValue(y), fi.FieldType, $"{x.ObjectName}.{fi.Name}");
                if (r != null) { _o.WriteLine($"t={t} {r}"); n++; }
            }
        }
        return n > 0;
    }
}

/// <summary>
/// The wand's bookkeeping, asserted on HP.Game.HP2.Unported (a process-wide record): run in the non-parallel collection
/// with the story test, so stubs reached by other tests running at the same time (a pawn with a wand destroyed elsewhere)
/// cannot show up in its record.
/// </summary>
[Collection(nameof(H213StoryAlone))]
public class H212WandItemTests
{
    readonly ITestOutputHelper _o;
    public H212WandItemTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// The wand's bookkeeping (Engine.Inventory / Weapon, H2.9 §5 item 1): Harry's wand is his inventory and weapon, an
    /// item (no collision, owner-only view flags, the player-view mesh) and idle after its select (Active → Finish → Idle);
    /// no Inventory/Weapon stub is reached.
    /// </summary>
    [SkippableFact]
    public void WandIsHarrysWeaponItem()
    {
        Unported.Reset();
        var leg = H24TransitionTests.Leg("Grounds_hub", null, 0, 120, null, null);
        var h = (harry)leg.Host.PawnOf(0);
        var w = h.Weapon as baseWand;
        Assert.NotNull(w);
        Assert.Same(w, h.Inventory);
        Assert.Same(h, w.Owner);
        Assert.True(w.IsInState("Idle"), "wand state " + w.GetStateName());
        Assert.False(w.bCollideActors);
        Assert.True(w.bOnlyOwnerSee);
        Assert.False(w.bHidden);
        Assert.True(w.bWeaponUp);
        foreach (var kv in Unported.Calls()) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.StartsWith("Engine.Inventory") || k.StartsWith("Engine.Weapon"));
    }

    /// <summary>Engine.Weapon/Inventory.Destroyed (FB1119 L70 reaches them: Peeves' stateDestroy): a destroyed wand leaves
    /// its owner's Weapon and inventory chain and has no owner; no Inventory/Weapon stub is reached.</summary>
    [SkippableFact]
    public void DestroyedWandLeavesItsOwner()
    {
        Unported.Reset();
        var leg = H24TransitionTests.Leg("Grounds_hub", null, 0, 120, null, null);
        var h = (harry)leg.Host.PawnOf(0);
        var w = h.Weapon as baseWand;
        Assert.NotNull(w);
        w.Destroy();
        Assert.Null(h.Weapon);
        Assert.Null(h.Inventory);
        Assert.Null(w.Owner);
        foreach (var kv in Unported.Calls()) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.StartsWith("Engine.Inventory") || k.StartsWith("Engine.Weapon"));
    }
}
