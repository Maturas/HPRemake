using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.HProps;
using HP.Game.HP1.Hub2;
using HP.Game.HP1.Hub5;
using HP.Game.HP1.Hog2;
using HP.Game.HP1.Quidditch;
using HP.Game.HP1.Tut2;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.11 whole-game flow (docs/milestones/M4.md 4.11, sim side): the story from Lev_Tut1 through every level change to
/// the credits book (Snapes_Office → storybook 16 → startup), 1 and 3 players, with the broom flights / Quidditch
/// matches skipped (the current defaults) and played (the original flow).
///
/// How each level is left (the harness of M4GroundworkTests/M43FlowTests/M45FlowTests/M48FlowTests):
/// • the level's start-up cut scenes run to their end (the original's flow ends them);
/// • then the party walks onto the volume that starts the level's **own exit** (a Trigger whose Event names the exit;
///   else the exit cut scene itself when touchable, or the TriggerChangeLevel) and touches it (an exit started by a
///   lesson, a boss or nothing touchable is triggered); the exit cut scene plays to its CHANGELEVEL. The other touch cut scenes on the way are marked played (bPlayOnce), as
///   the earlier flow tests do: the exit is reached by walking, after them.
/// • **Forced outcomes** (documented, the existing test helpers): lessons and the walk to an exit are not played (the
///   exit is fired once the start-up scenes are over); Lev3_Troll's VictoryCutscene is fired as the M4.3 flow does;
///   Chapter 5 goals as M45FlowTests (Fluffy's heads put to sleep, the snare kids hit, the chess pieces exploded,
///   Quirrell's last hit); broom levels as M48FlowTests (hoops flown through by teleport, Draco's bumps, the key
///   tracked); the story Quidditch matches as M410QuidditchTests (progress forced to 100 %, a grab inside the window).
///   Storybooks are skipped (Hp1LevelFlow.SkipStoryBooks).
///
/// Checked on every level: the travel values (house points, beans, wizard cards, stars, lifePotions, the flute and the
/// other item flags; every captured travel property, per player slot as the Unity host carries them) arrive unchanged;
/// the start-up cut scenes leave them unchanged; every player has a wand (HP1 has no spell travel variable: what Harry
/// can cast comes from each map's wand and spell triggers, so "spells" = the wand arrives); in co-op every partner ends
/// up visible, colliding and beside player 1 once the level is handed to the players. To make the travel check
/// meaningful the test adds one bean, one Gryffindor point and one wizard card on every level before its exit (test
/// markers) and checks at the end that all of them arrived. The flute is taken in Lev2_fire1 (touching it, as Harry
/// does in Hagrid's hut) and must still be owned at the credits.
/// </summary>
public class M411WholeGameFlowTests
{
    readonly ITestOutputHelper _o;
    public M411WholeGameFlowTests(ITestOutputHelper o) { _o = o; }

    /// <summary>The travel properties the brief names (per slot; compared with every other captured one too).</summary>
    static readonly string[] Named =
    {
        "numHousePointsHarry", "numHousePointsGryffindor", "numHousePointsSlytherin", "numHousePointsHufflepuff",
        "numHousePointsRavenclaw", "numBeans", "numStars", "WizardCards", "lifePotions", "bHasFlute",
    };

    sealed class Run
    {
        public World World;
        public SimHost Host;
        public int Players;
        public List<string> Events = new();
        public List<string> Life = new();
        float _life = float.NaN;
        public void Step(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                Host.Step(Host.Tick, null);
                Collect();
            }
        }
        void Collect()
        {
            foreach (var e in World.Events) if (e.Kind == SimEventKind.Custom) Events.Add(e.Asset);
            // Player 1's lifePotions changes (the forced flow never fights: a loss is reported with its tick and state).
            if (Host.PawnOf(0) is baseHarry h && h.lifePotions != _life)
            {
                if (!float.IsNaN(_life)) Life.Add($"{Host.Tick}: {_life} → {h.lifePotions} ({h.GetStateName()})");
                _life = h.lifePotions;
            }
        }
        public bool StepUntil(Func<bool> until, int max, Func<DeviceInput> input = null)
        {
            for (int t = 0; t < max; t++)
            {
                if (until()) return true;
                Host.Step(Host.Tick, input == null ? null : Enumerable.Range(0, Players).Select(i => i == 0 ? input() : default).ToArray());
                Collect();
            }
            return until();
        }
        public bool Travelled => Hp1LevelFlow.PendingTravel(World) != null;
        public baseHarry Harry => (baseHarry)Host.PawnOf(0);
    }

    [SkippableTheory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    public void StoryFromTut1ToTheCredits(int players, bool brooms)
    {
        var game = TestData.RequireHP1();
        var reg = Tut1.Registry();
        var flow = Hp1LevelFlow.Load(game);
        flow.PlayBroomFlights = brooms;
        flow.SkipQuidditchLevels = !brooms;
        // The expected route: every story map not skipped, then startup.
        var expected = flow.Story.Where(l => !flow.IsSkipped(l)).Select(l => l.Map).ToList();
        var visited = new List<string>();
        var travel = new Dictionary<int, Dictionary<string, object>>();
        int markers = 0;
        string map = "Lev_Tut1";
        var problems = new List<string>();
        for (int guard = 0; guard < 45 && !map.Equals("startup", StringComparison.OrdinalIgnoreCase); guard++)
        {
            var real = flow.Find(map)?.Map;
            Assert.True(real != null, $"unknown map {map}");
            map = real;
            visited.Add(map);
            // Diagnostics: M411_TRACE=<file> appends each map as it starts (a crashed test host loses the test output).
            if (Environment.GetEnvironmentVariable("M411_TRACE") is string tf) File.AppendAllText(tf, $"{players}p brooms {brooms}: {map}" + Environment.NewLine);
            var r = Start(game, reg, flow, map, players, travel, problems);
            // Markers (test values): one bean, one Gryffindor point, one wizard card per level, on player 1.
            var h = r.Harry;
            h.numBeans += 1;
            h.numHousePointsGryffindor += 1;
            h.WizardCards[markers % h.WizardCards.Length].bHasCard = true;
            markers++;
            Leave(r, map);
            string url = Hp1LevelFlow.PendingTravel(r.World);
            _o.WriteLine($"  {map} → {url ?? "(no travel)"} @{r.Host.Tick} life {h.lifePotions}; {string.Join(" | ", r.Events.Where(e => e.StartsWith("ChangeLevel") || e.StartsWith("BroomSkip") || e.StartsWith(Hp1LevelFlow.StoryBookEvent)).Distinct())}");
            if (r.Life.Count > 0) _o.WriteLine("    life: " + string.Join("; ", r.Life));
            Assert.True(url != null, $"{map}: the exit did not travel");
            if (h.lifePotions <= 0f) problems.Add($"{map}: player 1 left the level dead (life {string.Join("; ", r.Life)})");
            travel.Clear();
            for (int s = 0; s < players; s++) travel[s] = Hp1LevelFlow.CaptureTravel(r.Host.PawnOf(s), reg);
            if (map == "Snapes_Office") Assert.Contains(r.Events, e => e.StartsWith(Hp1LevelFlow.StoryBookEvent + ":16:"));
            map = Hp1LevelFlow.MapOfUrl(url);
        }
        Assert.Equal("startup", map, StringComparer.OrdinalIgnoreCase);
        _o.WriteLine("route: " + string.Join(" → ", visited));
        foreach (var p in problems) _o.WriteLine("!! " + p);
        Assert.Equal(expected, visited);
        Assert.Empty(problems);
        // Every marker arrived at the end: beans, points and cards accumulated over the whole story.
        var t0 = travel[0];
        Assert.True((int)t0["numBeans"] >= markers, $"beans {t0["numBeans"]} < {markers} markers");
        Assert.True((int)t0["numHousePointsGryffindor"] >= markers, $"Gryffindor points {t0["numHousePointsGryffindor"]} < {markers}");
        var cards = (baseHarry.WizardList[])t0["WizardCards"];
        Assert.True(cards.Count(c => c.bHasCard) >= Math.Min(markers, cards.Length), "wizard cards lost");
        Assert.True((bool)t0["bHasFlute"], "the flute did not travel to the end");
    }

    /// <summary>
    /// A Harry who travels dead (lifePotions 0: a broom game / Quidditch match lost by dying, restarted with travel items
    /// kept) starts the map with his default lifePotions; the other travel values arrive.
    /// </summary>
    [SkippableFact]
    public void HarryTravellingDeadStartsWithHisDefaultLifePotions()
    {
        var game = TestData.RequireHP1();
        var reg = Tut1.Registry();
        var w = MapSmoke.Load(game, reg, "Lev_Tut3");
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var h = (baseHarry)host.PawnOf(0);
        float life = h.lifePotions;
        Assert.True(life > 0f);
        h.lifePotions = 0f;
        h.numBeans = 12;
        var t = Hp1LevelFlow.CaptureTravel(h, reg);
        var w2 = MapSmoke.Load(game, reg, "Lev_Tut3");
        w2.BeginPlay();
        var host2 = MapSmoke.Host(w2);
        host2.AddPlayer(0);
        var h2 = (baseHarry)host2.PawnOf(0);
        Hp1LevelFlow.ApplyTravel(h2, t);
        Assert.Equal(life, h2.lifePotions);
        Assert.Equal(12, h2.numBeans);
        Assert.False(((Harry)h2).HarryIsDead());
    }

    // ------------------------------------------------------------------------------------------------ level start

    Run Start(Unreal.Formats.Core.GameData game, Unreal.Formats.Script.ClassRegistry reg, Hp1LevelFlow flow, string map, int players,
              Dictionary<int, Dictionary<string, object>> travel, List<string> problems)
    {
        var w = MapSmoke.Load(game, reg, map);
        Hp1LevelFlow.Attach(w, flow);
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        var r = new Run { World = w, Host = host, Players = players };
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s), $"{map}: slot {s} did not join");
        for (int s = 0; s < players; s++)
            if (travel.TryGetValue(s, out var t))
            {
                var p = host.PawnOf(s);
                Hp1LevelFlow.ApplyTravel(p, t);
                var now = Hp1LevelFlow.CaptureTravel(p, reg);
                foreach (var kv in t)
                    if (kv.Key == "lifePotions" && kv.Value is float lp && lp <= 0f) continue;   // travelled dead: default (ApplyTravel)
                    else if (!now.TryGetValue(kv.Key, out var v) || !Same(v, kv.Value)) problems.Add($"{map} slot {s}: {kv.Key} arrived as {Show(v)}, left as {Show(kv.Value)}");
            }
        // The level's start-up cut scenes (and the start of a solo section) run to their end.
        int wait = 0;
        do r.Step();
        while (w.AllActors<CutScene>().Any(c => c.bPlaying) && !r.Travelled && wait++ < 60 * 300);
        r.Step(2);
        if (r.Travelled) return r;
        // A lesson that the start-up hands over to (Lev2_Inc_A's Incendio lesson): a player-1-only section — the partners
        // spectate. Forced outcome (the M4.0 spectator test's way): the lesson ends (its SpellLearnTrigger is destroyed),
        // then whatever cut scene follows it runs out.
        if (w.InSoloSection)
        {
            for (int s = 1; s < players; s++)
            {
                var p = host.PawnOf(s);
                if (p != null && !(p.bSoloSpectator && p.bHidden)) problems.Add($"{map} slot {s}: not spectating the {w.SoloSection} section");
            }
            _o.WriteLine($"    {map}: solo section {w.SoloSection} at the start");
            // A broom map / Quidditch match is a player-1-only section as a whole (AD1, M4.8/M4.10): it stays.
            if (w.SoloSection.Text != "SpellLesson") return r;
            foreach (var slt in w.AllActors<SpellLearnTrigger>().Where(x => x.Player != null).ToList()) slt.Destroy();
            wait = 0;
            do r.Step();
            while ((w.InSoloSection || w.AllActors<CutScene>().Any(c => c.bPlaying)) && !r.Travelled && wait++ < 60 * 120);
            r.Step(2);
            if (r.Travelled) return r;
        }
        for (int s = 0; s < players; s++)
        {
            var p = host.PawnOf(s);
            if (p == null) { problems.Add($"{map}: slot {s} has no pawn"); continue; }
            if (p.Weapon == null && !(p is BroomHarry)) problems.Add($"{map} slot {s}: no wand");
            if (travel.TryGetValue(s, out var t))
            {
                var now = Hp1LevelFlow.CaptureTravel(p, reg);
                foreach (var k in Named)
                    if (t.TryGetValue(k, out var before) && now.TryGetValue(k, out var after) && !Same(before, after)
                        && !(k == "lifePotions" && before is float lb && lb <= 0f))   // travelled dead: default (ApplyTravel)
                        problems.Add($"{map} slot {s}: {k} changed by the start-up: {Show(before)} → {Show(after)}");
            }
        }
        // Co-op: every partner is playable and beside player 1 once the level is the players' (not in a solo section).
        if (players > 1 && !w.InSoloSection)
        {
            var lead = host.PawnOf(0);
            for (int s = 1; s < players; s++)
            {
                var p = host.PawnOf(s);
                if (p == null) continue;
                float reach = 2f * (lead.CollisionRadius + p.CollisionRadius + 10f) + 1f;
                float d = (p.Location - lead.Location).Size2D();
                float dz = Math.Abs(p.Location.Z - lead.Location.Z);
                string where = $"{map} slot {s}: d {d:0.#} dz {dz:0.#} (reach {reach:0.#}) hidden {p.bHidden} collide {p.bCollideActors} state {p.GetStateName()} lead {lead.GetStateName()}";
                _o.WriteLine("    " + where);
                if (d > reach || dz > lead.CollisionHeight + p.CollisionHeight + 20f || p.bHidden || !p.bCollideActors)
                    problems.Add("partner not beside player 1: " + where);
            }
        }
        return r;
    }

    static bool Same(object a, object b)
    {
        if (a is Array x && b is Array y) return x.Length == y.Length && x.Cast<object>().Zip(y.Cast<object>()).All(p => Equals(p.First, p.Second));
        return Equals(a, b);
    }

    static string Show(object v) => v is Array a ? $"[{a.Length}: {a.Cast<object>().Count(o => o?.ToString()?.Contains("True") == true || (o is baseHarry.WizardList wl && wl.bHasCard))} set]" : v?.ToString() ?? "null";

    // ------------------------------------------------------------------------------------------------ leaving a level

    static readonly Dictionary<string, string> Exits = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lev_Tut1"] = "CutScene60", ["Lev_Tut1b"] = "CutScene5", ["Lev_Tut3"] = "CutScene1", ["Lev_Tut3b"] = "CutScene8",
        ["Lev2_HogFront"] = "CutScene6", ["Lev2_Inc_A"] = "CutScene2", ["Lev2_Inc_B"] = "TriggerChangeLevel1",
        ["Lev2_HogFront_2"] = "CutScene5", ["Lev2_HogFront_3"] = "CutScene3", ["Lev2_Fire2"] = "CutScene0", ["Lev2_fire1"] = "CutScene2",
        ["Lev3_Intro"] = "CutScene4", ["Lev3_Lumos"] = "TriggerChangeLevel0", ["Lev3_PreDungeon"] = "CutScene4",
        ["Lev3_Dungeon"] = "CutScene5", ["Lev3_DungeonB"] = "CutScene1", ["Lev3_PreTroll"] = "CutScene5", ["Lev3_Troll"] = "CutScene3",
        ["Lev4_Sneak"] = "CutScene17", ["Lev4_Sneak2"] = "CutScene0",
    };

    void Leave(Run r, string map)
    {
        if (r.Travelled) return;
        var w = r.World;
        var h = r.Harry;
        switch (map.ToLowerInvariant())
        {
            case "lev2_fire1":
                // Hagrid's hut: Harry takes the flute (HProps.Flute.Touch → killFlute → bHasFlute).
                foreach (var f in w.AllActors<Flute>().ToList()) { Enter(r, f); f.Touch(h); }
                r.Step(2);
                Assert.True(h.bHasFlute, "Lev2_fire1: the flute was not taken");
                FireExit(r, Exits[map]);
                break;
            case "lev_tut2": FlyingLesson(r); break;
            case "lev2_remchase": RemembrallChase(r); break;
            case "lev5_flykeys": FlyingKeys(r); break;
            case "lev2_quid1":
            case "lev3_quid2": Quidditch(r); break;
            case "lev5_fluffy":
            {
                var cut = (CutScene)w.FindActor("CutScene2");
                if (cut.bTriggerStarts) cut.Trigger(h, h); else { Enter(r, cut); cut.Touch(h); }
                var hst = w.AllActors<Fluffy>().Single();
                r.StepUntil(() => !cut.bPlaying && h.IsInState("PlayerWalking"), 60 * 120);
                Assert.NotNull(((HarryL502)h).Flute);
                foreach (var head in hst.Heads) head.GotoState("fall_asleep");
                break;
            }
            case "lev5_snare":
                foreach (var k in w.AllActors<SausageRollKidOnAStick>().ToList())
                    for (int i = 0; i < 5; i++) { k._DevilKidHead?.HandleIncendioSpell(); r.Step(); }
                break;
            case "lev5_chess":
            {
                var board = w.AllActors<ChessBoard>().Single();
                board.Touch(h);
                foreach (var p in w.AllActors<ChessPiece>().ToList()) p.Explode();
                for (int k = 0; k < 8; k++) board.ChessSet[k].Piece = null;
                break;
            }
            case "lev5_final":
            {
                var q = w.AllActors<BossQuirrel>().Single();
                q.Trigger(null, null);
                q.Health = 10;
                q.HandleHitByColumn();
                break;
            }
            case "snapes_office": break;   // the epilogue plays from the load to the credits book
            default:
                Assert.True(Exits.TryGetValue(map, out var exit), $"{map}: no exit known");
                FireExit(r, exit);
                break;
        }
        r.StepUntil(() => r.Travelled, 60 * 300);
    }

    /// <summary>
    /// The level's exit as the player reaches it: the volume that starts it — the exit cut scene itself when it can be
    /// touched (bTouchStarts), the TriggerChangeLevel, or the Trigger whose Event names a trigger-started exit cut scene — is
    /// walked onto (the party is placed on it) and touched. An exit that no volume starts (triggered by another scene or
    /// a dispatcher) is triggered directly. Harry is never left to walk the exit cut scene's scripted path from wherever
    /// the start-up left him: on Lev4_Sneak2 that walk went off the balcony and he died of the fall.
    /// </summary>
    void FireExit(Run r, string exitActor)
    {
        var w = r.World;
        var h = r.Harry;
        var exit = w.FindActor(exitActor);
        Assert.True(exit != null, exitActor + " not found");
        foreach (var c in w.AllActors<CutScene>())
            if (c != exit && c.bTouchStarts && c.bPlayOnce && !c.bPlaying) c.bCanPlay = false;
        // Who starts it in the map: actors whose Event names the exit's Tag. A Trigger volume among them is walked onto;
        // another starter (the lesson's SpellLearnTrigger, the knocked-out troll) is a forced outcome: the exit is
        // triggered. Started by nobody, a touchable exit cut scene / TriggerChangeLevel is walked into.
        var starters = exit.Tag.IsNone ? new List<Actor>() : w.Actors.Where(a => a != null && a != exit && !a.bDeleteMe && a.Event == exit.Tag).ToList();
        Actor volume = starters.FirstOrDefault(a => a is Trigger t && a.bCollideActors && t.IsRelevant(h));
        if (volume == null && starters.Count == 0)
        {
            if (exit is CutScene cs && cs.bTouchStarts && exit.bCollideActors) volume = exit;
            else if (exit is Trigger && exit.bCollideActors) volume = exit;
        }
        if (volume != null)
        {
            Enter(r, volume);
            volume.Touch(h);
            r.Step(2);
        }
        bool started = r.Travelled || (exit is CutScene c2 ? c2.bPlaying : volume != null);
        if (!started) exit.Trigger(h, h);
        _o.WriteLine($"    exit {exitActor} via {(volume == null ? "trigger" : volume.ObjectName.Text)}{(started ? "" : " (then triggered)")}: "
            + string.Join(" ", Enumerable.Range(0, r.Players).Select(s => r.Host.PawnOf(s)).Select(p => $"[{(p.Location - exit.Location).Size2D():0}/{p.Location.Z - exit.Location.Z:0} {p.GetStateName()}]")));
    }

    /// <summary>
    /// The party walks onto <paramref name="volume"/>: player 1 onto it (unless he already stands within its margin),
    /// the partners beside him (World.PlaceBeside), inside the margin — a touch exit waits for the whole party in co-op
    /// (docs/specs/coop-rules.md §3).
    /// </summary>
    static void Enter(Run r, Actor volume)
    {
        var w = r.World;
        var lead = r.Harry;
        var dv = lead.Location - volume.Location;
        if (dv.Size2D() >= volume.CollisionRadius + lead.CollisionRadius + World.CoopPartyMargin
            || Math.Abs(dv.Z) >= volume.CollisionHeight + lead.CollisionHeight + World.CoopPartyMargin)
        {
            if (!w.FarMoveActor(lead, volume.Location, false, false)) w.PlaceBeside(lead, volume, 0);
            lead.Velocity = lead.Acceleration = Vector.Zero;
        }
        var placed = new List<Actor> { lead };
        for (int s = 1; s < r.Players; s++)
        {
            var p = r.Host.PawnOf(s);
            if (p == null || p.bHidden) continue;
            w.PlaceBeside(p, lead, s - 1, placed);
            placed.Add(p);
        }
    }

    // ------------------------------------------------------------------------------------------------ brooms

    void FlyingLesson(Run r)
    {
        var w = r.World;
        var h = (BroomHarry)r.Harry;
        var rf = w.AllActors<BroomPracticeReferee>().Single();
        Assert.True(r.StepUntil(() => rf.IsInState("GameTrial"), 60 * 120), "Lev_Tut2: no trial; " + rf.GetStateName());
        for (int n = 0; n < 400 && rf.IsInState("GameTrial"); n++)
        {
            var next = rf.Hoops[rf.HoopIndex(rf.CurrentPath, rf.CurrentStage, rf.NextHoopToHit)];
            h.SetLocation(next.Location);
            rf.OnTouchEvent(h, next);
            r.Step(20);
        }
    }

    void RemembrallChase(Run r)
    {
        var w = r.World;
        var h = (BroomHarry)r.Harry;
        var rf = w.AllActors<RemembrallReferee>().Single();
        var d = w.AllActors<BroomDraco>().Single();
        Assert.True(r.StepUntil(() => rf.IsInState("GamePlay"), 60 * 120), "Lev2_RemChase: no play; " + rf.GetStateName());
        for (int b = 0; b < d.BumpsToWin - 1; b++)
        {
            d.bHit = false;
            h.SetLocation(d.Location - 60f * d.Rotation.Vector());
            d.Touch(h);
            r.Step(30);
        }
        d.bHit = false;
        r.StepUntil(() => d.IsInState("SpinOut"), 1, () => new DeviceInput { Buttons = DeviceButtons.Jump });
    }

    void FlyingKeys(Run r)
    {
        var w = r.World;
        var h = (BroomHarry)r.Harry;
        var rf = w.AllActors<FlyingKeyReferee>().Single();
        var key = w.AllActors<FlyingKey>().Single();
        Assert.True(r.StepUntil(() => rf.IsInState("GamePlay"), 60 * 120), "Lev5_FlyKeys: no play; " + rf.GetStateName());
        Assert.True(r.StepUntil(() =>
        {
            if (rf.IsInState("GameCatch")) return true;
            h.SetLocation(key.Location - 20f * h.Rotation.Vector());
            return false;
        }, 60 * 20), $"Lev5_FlyKeys: progress {rf.fProgressPercent}");
        var hud = (QuidHud)h.myHUD;
        Assert.True(r.StepUntil(() => hud.QHUDGame != null && hud.QHUDGame.iTargetPos < hud.QHUDGame.iCatchPos, 60 * 9), "Lev5_FlyKeys: icon never in the window");
        r.StepUntil(() => rf.IsInState("GameWon"), 1, () => new DeviceInput { Buttons = DeviceButtons.Jump });
        Assert.True(rf.IsInState("GameWon"), rf.GetStateName().Text);
    }

    /// <summary>A story match: the intro plays out, the snitch is caught (progress forced, grab inside the window).</summary>
    void Quidditch(Run r)
    {
        var w = r.World;
        var rf = w.AllActors<QuidditchReferee>().Single();
        Assert.True(r.StepUntil(() => rf.IsInState("GamePlay"), 60 * 180), "Quidditch: no play; " + rf.GetStateName());
        var hud = (QuidHud)rf.Harry.myHUD;
        rf.fProgressPercent = 100f;
        w.FarMoveActor(rf.Harry, rf.Snitch.Location, false, true);
        Assert.True(r.StepUntil(() => rf.IsInState("GameCatch") && hud.QHUDGame != null, 60 * 5), "Quidditch: no catch; " + rf.GetStateName());
        hud.QHUDGame.iTargetPos = 0;
        rf.OnActionKeyPressed();
        Assert.True(rf.IsInState("GameWon"), rf.GetStateName().Text);
    }
}
