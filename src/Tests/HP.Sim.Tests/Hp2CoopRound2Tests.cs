using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.UScript;

namespace HP.Sim.Tests;

/// <summary>
/// O2 round 2 (hp2net2): HP2 co-op on the boss levels and the broom levels. Bosses are co-op (owner AD1): the party plays
/// the fight, the boss triggers stay per Harry, so player 1's fight must play as alone with partners beside him. The broom
/// levels (Quidditch_Intro's lesson, the Quidditch matches) are player 1's (AD1, coop-rules.md): partners spectate the
/// whole map. Everything tested here is **not the original** (HP2 has one player).
/// </summary>
public class Hp2CoopRound2Tests
{
    readonly ITestOutputHelper _o;
    public Hp2CoopRound2Tests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Runs a golden script's step; when it teleports player 1 (a console "set … Location", a jump over 300 uu) the
    /// partners are put beside him, as a party walking together would stand (the bump-start scenes wait for the party).
    /// A party volume the step touches directly (the script's "callstate X Touch", from outside the volume: the
    /// launcher's shortcut for walking in) is delivered as if the party had walked in with player 1 — the partners do not
    /// count for that one touch; the next co-op sync hides them for the scene it starts.
    /// One player: the step only.
    /// </summary>
    internal static void WithParty(H22FlowTests.Run run, Action step)
    {
        var lead = run.Host.PawnOf(0);
        var from = lead?.Location ?? default;
        var held = run.World.Level.CoopHeldGates.Where(g => g != null).ToHashSet();
        step();
        if (lead == null || run.Host.PawnOf(1) == null) return;
        var gates = run.World.Level.CoopHeldGates;
        for (int i = 0; i < gates.Length; i++)
        {
            var g = gates[i];
            if (g == null || held.Contains(g)) continue;
            gates[i] = null;
            var partners = Enumerable.Range(1, 3).Select(s => run.Host.PawnOf(s)).Where(p => p != null && !p.bSoloSpectator).ToList();
            foreach (var p in partners) p.bSoloSpectator = true;
            g.Touch(lead);
            foreach (var p in partners) p.bSoloSpectator = false;
        }
        if ((lead.Location - from).Size() < 300f) return;
        var placed = new List<Actor> { lead };
        for (int s = 1; s < 4; s++)
        {
            var p = run.Host.PawnOf(s);
            if (p == null) continue;
            run.World.PlaceBeside(p, lead, s - 1, placed);
            placed.Add(p);
        }
    }

    static void AssertSpectating(H22FlowTests.Run r, int players, int f)
    {
        Assert.True(r.World.SoloSection == BroomHarry.SoloBroom, $"tick {f}: solo section {r.World.SoloSection}");
        for (int s = 1; s < players; s++)
        {
            var p = r.Host.PawnOf(s);
            Assert.True(p is BroomHarry, $"partner {s} is {p?.GetType().Name}");
            Assert.True(p.bSoloSpectator && p.bHidden && !p.bCollideActors, $"tick {f}: partner {s} not spectating");
        }
    }

    /// <summary>
    /// Quidditch_Intro with three players (as H212QuidditchTests.CatchInTheLesson): the lesson is player 1's — both
    /// partners spectate on every tick (hidden, no collision, their pads pushing ignored), and player 1 catches the
    /// Snitch, the lesson's end follows.
    /// </summary>
    [SkippableFact]
    public void QuidditchLessonIsPlayerOnesWithThreePlayers()
    {
        int catching = -1, pending = -1;
        bool pressed = false;
        var leg = H24TransitionTests.Leg("Quidditch_Intro", null, 0, 6500, null, null, (run, f) =>
        {
            AssertSpectating(run, 3, f);
            var d = run.World.Actors.OfType<QuidditchLessonDirector>().First();
            var h = (BroomHarry)run.Host.PawnOf(0);
            if (catching < 0 && h.IsInState("Catching")) catching = f;
            if (pending < 0 && d.IsInState("PendingEvent")) pending = f;
            pressed = catching < 0 && f > 3600 && f % 20 == 0 && d.bCanReachForSnitch && d.fProgressPercent > 98f;
        }, f => new List<DeviceInput>
        {
            pressed ? new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump } : new DeviceInput(),
            new DeviceInput { aForward = 1f, aTurn = 1f, Buttons = DeviceButtons.Jump, Pressed = f % 30 == 0 ? DeviceButtons.Jump : 0 },
            new DeviceInput { aForward = 1f, aTurn = -1f },
        }, players: 3);
        _o.WriteLine($"catching {catching}, pending {pending}, travel {leg.Travel} at {leg.Ticks}");
        Assert.True(catching > 3600, "player 1 caught the Snitch");
        Assert.Equal(catching, pending);
    }

    /// <summary>
    /// A Quidditch match with a partner (match 0, the test player of H212QuidditchTests): the partner spectates the whole
    /// match, player 1 wins (the result stored on his Harry), the level changes to Grounds_Hub; there the partner is a
    /// walking Harry again (no section on the next map), beside player 1.
    /// </summary>
    [SkippableFact]
    public void QuidditchMatchIsPlayerOnesAndThePartnerWalksOnTheNextMap()
    {
        int won = -1;
        var bot = new H212QuidditchTests.BroomBot();
        // O2 round 3: the match as the story enters it (GState 080 from Grounds_hub, H213StoryTests.GroundsAfterWonMatchGivesControlBack).
        // Loaded without a story state (CurrentGameState None) every Grounds_Hub cut scene matched the state and started
        // at once, capturing Harry for good: the "stuck in stateCutIdle after a won match" seen in round 2 was this fixture.
        var start = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["CurrentGameState"] = "GSTATE080", ["PreviousLevelName"] = "Grounds_hub", ["curQuidMatchNum"] = 0 };
        var leg = H24TransitionTests.Leg("Quidditch", start, 0, 12000, null, null, (run, f) =>
        {
            AssertSpectating(run, 2, f);
            var d = run.World.Actors.OfType<QuidditchDirector>().First();
            var h = (BroomHarry)run.Host.PawnOf(0);
            Assert.Same(h, d.harry);
            bot.Think(d, h, f);
            if (won < 0 && d.IsInState("GameWon")) won = f;
        }, f => { var i = bot.Input(); i.Add(new DeviceInput { aForward = 1f }); return i; }, players: 2);
        var lead = (harry)leg.Host.PawnOf(0);
        _o.WriteLine($"catching {bot.Catching}, won {won}, travel {leg.Travel} at {leg.Ticks}, result {lead.quidGameResults[0].bWon}");
        Assert.True(won > 1485 && won == bot.Catching, "player 1 caught → GameWon");
        Assert.True(lead.quidGameResults[0].bWon);
        Assert.Equal("Grounds_Hub.unr", leg.Travel);

        var travel = Hp2LevelFlow.CaptureTravel((PlayerPawn)leg.Host.PawnOf(0), H22FlowTests.Registry(Unreal.Formats.Tests.TestData.RequireHP2()));
        void Log(H22FlowTests.Run r, int t)
        {
            if (t % 300 != 0) return;
            var cuts = string.Join(" ", r.World.AllActors<CutScene>().Where(c => c.bPlaying).Select(c => c.ObjectName + ":" + c.GetStateName()));
            _o.WriteLine($"  t{t} {string.Join("; ", Enumerable.Range(0, 2).Select(s => r.Host.PawnOf(s)).Where(p => p != null).Select(p => $"{p.ObjectName} {p.GetStateName()} {p.Location} hid={p.bHidden}"))} cuts[{cuts}] held[{string.Join(",", r.World.Level.CoopHeldGates.Where(g => g != null).Select(g => g.ObjectName))}]");
        }
        var solo = H22FlowTests.Play("Grounds_Hub", new Dictionary<string, object>(travel), 3000, players: 1, skip: t => t % 20 < 3, each: Log);
        _o.WriteLine("co-op:");
        var next = H22FlowTests.Play("Grounds_Hub", travel, 3000, players: 2, skip: t => t % 20 < 3, each: Log);
        var p1 = next.Host.PawnOf(0);
        var p2 = next.Host.PawnOf(1);
        _o.WriteLine($"Grounds_Hub: {p1.GetType().Name} {p1.GetStateName()} at {p1.Location}, partner {p2.GetType().Name} {p2.GetStateName()} at {p2.Location}, solo {next.World.SoloSection}");
        // Player 1 plays Grounds_Hub as alone (Hp2CoopRulesTests: the partner never changes his run); the partner is an
        // ordinary Harry, no section holds him. Both walk once the arrival scenes end (round 3: with the story state).
        Assert.Equal(solo.Host.PawnOf(0).Location, p1.Location);
        Assert.Equal(solo.Host.PawnOf(0).GetStateName(), p1.GetStateName());
        Assert.Equal("PlayerWalking", p1.GetStateName().ToString());
        Assert.Equal("PlayerWalking", p2.GetStateName().ToString());
        Assert.False(p2.bHidden);
        Assert.False(next.World.InSoloSection);
        Assert.IsNotType<BroomHarry>(p2);
        Assert.False(p2.bSoloSpectator);
        bool cut = ((harry)p1).CoopCutSceneRunning();
        Assert.Equal(cut, p2.bCoopCutHidden);
        if (!cut) Assert.True((p2.Location - p1.Location).Size2D() < 300f, "the partner beside player 1");
    }

    /// <summary>
    /// Adv9Aragog with three players (golden adv9_aragog's script, partners possessed beside player 1 before the first
    /// tick): player 1's fight plays as alone — every milestone the solo test compares exactly is reached on the same frame
    /// (the lair scene, the anchors, the fall scene, the encounter, the beating, the rescue scene, the level change).
    /// </summary>
    [SkippableFact]
    public void AragogFightWithThreePlayers()
    {
        var r = new H210AragogTests(_o).Milestones("Adv9Aragog", "adv9_aragog", 3700, H210AragogTests.FightKeys, players: 3);
        bool Random((string m, int g, int s) x) => x.g > 1698 && x.g < 2500;
        foreach (var x in r.Where(x => !Random(x)))
            Assert.True(x.s == x.g, $"{x.m}: golden {x.g}, sim {x.s}");
        Assert.Contains(r, x => x.m == "travel" && x.s == 2987);
    }

    /// <summary>Adv12Chamber with three players (golden adv12_basilisk's script): both battles and the victory as alone.</summary>
    [SkippableFact]
    public void BasiliskFightWithThreePlayers()
    {
        var r = new H210BasiliskTests(_o).Milestones("adv12_basilisk", 3300, H210BasiliskTests.FightKeys, players: 3);
        foreach (var x in r)
            Assert.True(x.s == x.g, $"{x.m}: golden {x.g}, sim {x.s}");
        Assert.Contains(r, x => x.m == "travel");
    }

    /// <summary>
    /// Adv12Chamber as the online test plays it (Hp2OnlineCoopPlayModeTests): both players push forward from the entrance
    /// corridor down into the chamber; the intro (CutScene1, bump start) starts from the party's own touch, hides the
    /// partner (no fall into the pit while hidden), and after it (skipped) both stand and walk; the first battle runs.
    /// </summary>
    [SkippableFact]
    public void BasiliskIntroStartsWhenThePartyWalksIn()
    {
        int started = -1, released = -1;
        var r = H24TransitionTests.Leg("Adv12Chamber", null, 0, 1500, null, null, (run, f) =>
        {
            var cs = (CutScene)run.World.FindActor("CutScene1");
            if (started < 0 && cs.bPlaying) { started = f; _o.WriteLine($"CutScene1 at {cs.Location} r={cs.CollisionRadius} h={cs.CollisionHeight} started {f}"); }
            if (started > 0 && released < 0 && !((harry)run.Host.PawnOf(0)).CoopCutSceneRunning()) released = f;
        }, f => started < 0
            ? new List<DeviceInput> { new DeviceInput { aForward = 1f }, new DeviceInput { aForward = 1f } }
            : new List<DeviceInput> { new DeviceInput { Buttons = f % 20 < 3 ? DeviceButtons.SkipCutScene : 0 } }, null, players: 2);
        var lead = r.Host.PawnOf(0);
        var guest = r.Host.PawnOf(1);
        var basilisk = r.World.FindActor("Basilisk1");
        _o.WriteLine($"intro {started}..{released}; lead {lead.GetStateName()} {lead.Location}; guest {guest.GetStateName()} {guest.Location} hidden {guest.bHidden}; basilisk {basilisk.GetStateName()}");
        Assert.True(started > 0, "the intro started");
        Assert.True(released > started);
        Assert.Equal("PlayerWalking", guest.GetStateName().ToString());
        Assert.False(guest.bHidden);
        Assert.True(guest.Health > 0);
        Assert.True((guest.Location - lead.Location).Size2D() < 300f);
    }

    /// <summary>
    /// Ch2Skurge's Peeves (BossRailMove0, as Hp2Feedback3SimTests.L38PeevesFightsAfterHisCutScene) with three players: the
    /// party walks into CutScene11 together (its bump start waits for the party), the partners are hidden through it and
    /// stand beside player 1 after it, the encounter is player 1's (boss camera), Peeves patrols and throws, five Skurge
    /// hits beat him and the encounter ends; the partners walk throughout the fight.
    /// </summary>
    [SkippableFact]
    public void PeevesBossWithThreePlayers()
    {
        int encounterF = -1, endF = -1, hits = 0, partnersWalking = 0, hiddenInScene = 0;
        bool bossCam = false;
        BossRailMove p = null;
        var states = new List<string>();
        var r = H24TransitionTests.Leg("Ch2Skurge", H26SkurgeTests.Ch2Travel, 40, 4800, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [3000] = run =>
            {
                var cs = run.World.FindActor("CutScene11");
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, cs.Location.X, cs.Location.Y, cs.Location.Z, h.Rotation.Yaw);
                var placed = new List<Actor> { h };
                for (int s = 1; s < 3; s++) { var q = run.Host.PawnOf(s); run.World.PlaceBeside(q, h, s - 1, placed); placed.Add(q); }
            },
        }, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            p ??= run.World.Actors.OfType<BossRailMove>().First();
            var st = p.GetStateName().Text;
            if (states.Count == 0 || states[^1].Split(' ')[0] != st) states.Add($"{st} f={f}");
            if (h.CoopCutSceneRunning() && f > 3000 && Enumerable.Range(1, 2).All(s => run.Host.PawnOf(s).bCoopCutHidden)) hiddenInScene++;
            if (h.BossTarget == p && encounterF < 0) encounterF = f;
            if (h.BossTarget == p && h.Cam.IsInState("StateBossCam")) bossCam = true;
            if (encounterF > 0 && endF < 0 && Enumerable.Range(1, 2).All(s => run.Host.PawnOf(s).IsInState("PlayerWalking") && !run.Host.PawnOf(s).bHidden)) partnersWalking++;
            if (encounterF > 0 && f > encounterF + 60 && (f - encounterF) % 180 == 0 && p.iNumHits < p.iNumHitsToBeat) { p.HandleSpellSkurge(null, p.Location); hits++; }
            if (endF < 0 && p.iNumHits >= p.iNumHitsToBeat && h.BossTarget == null) endF = f;
        }, null, null, players: 3);
        foreach (var s in states.Take(30)) _o.WriteLine("peeves " + s);
        _o.WriteLine($"scene with partners hidden {hiddenInScene} ticks, encounter {encounterF}, boss cam {bossCam}, hits {hits}, end {endF}, partners walking {partnersWalking} ticks of the fight");
        Assert.True(hiddenInScene > 30, "the partners are hidden through CutScene11");
        Assert.True(encounterF > 0 && bossCam, "player 1's boss encounter");
        Assert.Contains(states, s => s.StartsWith("throwing"));
        Assert.Equal(5, hits);
        Assert.True(endF > 0, "five Skurge hits beat him");
        Assert.True(partnersWalking > (endF - encounterF) / 2, $"the partners walk during the fight ({partnersWalking} of {endF - encounterF})");
    }

    /// <summary>Diagnostics (O2R2_DIAG=1): each player's state, health and position on Adv12Chamber with the golden's script.</summary>
    [SkippableFact]
    public void BasiliskDiag()
    {
        Skip.If(Environment.GetEnvironmentVariable("O2R2_DIAG") == null, "diagnostic");
        int players = int.Parse(Environment.GetEnvironmentVariable("O2R2_PLAYERS") ?? "3");
        var sc = LauncherScript.Load("adv12_basilisk");
        var leg = H24TransitionTests.Leg("Adv12Chamber", null, 0, 160, null, null, (run, f) =>
        {
            for (int s = 0; s < players; s++)
            {
                var h = (harry)run.Host.PawnOf(s);
                if (h == null) continue;
                if (f >= 60 && f % 4 == 0) _o.WriteLine(FormattableString.Invariant($"{f} s{s} {h.ObjectName} {h.GetStateName()} hp={h.GetHealthCount()} ({h.Location.X:F0},{h.Location.Y:F0},{h.Location.Z:F0}) phys={h.Physics} hid={h.bHidden} active={World.IsActivePartyMember(h)}"));
            }
            var c1 = run.World.FindActor("CutScene1");
            if (f >= 60 && f % 4 == 0) _o.WriteLine($"{f}   CutScene1 {c1.GetStateName()} at {c1.Location} r={c1.CollisionRadius} present={run.World.PartyPresent(c1)} held[{string.Join(",", run.World.Level.CoopHeldGates.Where(g => g != null).Select(g => g.ObjectName))}]");
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => WithParty(run, () => sc.Before(run, f)), players);
        _o.WriteLine($"travel {leg.Travel} at {leg.Ticks}");
    }
}
