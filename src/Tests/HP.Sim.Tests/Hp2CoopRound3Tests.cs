using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.UScript;

namespace HP.Sim.Tests;

/// <summary>
/// O2 round 3 (hp2coop3): co-op boss targeting. Bosses are co-op (owner AD1): where the original attacks "the player"
/// (PlayerHarry, player 1's Harry) a boss now attacks the party member who last hit it (baseBoss.Victim, Coop.cs), while
/// he is an active party member; else player 1. Deterministic (no random draws), nothing changes with one player.
/// **Not the original** (HP2 has one player).
/// </summary>
public class Hp2CoopRound3Tests
{
    readonly ITestOutputHelper _o;
    public Hp2CoopRound3Tests(ITestOutputHelper o) { _o = o; }

    /// <summary>A real spell of <paramref name="caster"/> reaching <paramref name="target"/> (baseSpell.ProcessTouch).</summary>
    internal static void SpellHit(harry caster, Actor target, Type spellClass)
    {
        var s = (baseSpell)(caster.Spawn(spellClass, caster, default, target.Location) ?? caster.Spawn(spellClass, caster, default, caster.Location));
        Assert.NotNull(s);
        s.InitSpell(caster, target);
        s.Global_ProcessTouch(target, target.Location);
    }

    static int SlotOf(H22FlowTests.Run r, Actor a)
    {
        for (int s = 0; s < 4; s++) if (r.Host.PawnOf(s) == a) return s;
        return -1;
    }

    /// <summary>Every Harry topped up each tick: a partner's death would reload the level (not what these tests look at).</summary>
    static void KeepAlive(H22FlowTests.Run r, int players)
    {
        for (int s = 0; s < players; s++)
            if (r.Host.PawnOf(s) is harry h && h.managerStatus != null) h.managerStatus.SetHealthCount(h.managerStatus.GetHealthPotentialCount());
    }

    /// <summary>
    /// Ch2Skurge's Peeves (BossRailMove) with 2 and 3 players: the party walks into CutScene11, the encounter starts; each
    /// Skurge hit comes from the next slot in turn (a real spell through baseSpell.ProcessTouch). Every ectoplasm ball he
    /// throws afterwards seeks the Harry whose hit came last; every player is thrown at; five hits beat him and player 1's
    /// encounter ends.
    /// </summary>
    [SkippableTheory]
    [InlineData(2)]
    [InlineData(3)]
    public void PeevesThrowsAtWhoeverHitHimLast(int players)
    {
        int encounterF = -1, endF = -1, hits = 0, lastHitSlot = 0;
        BossRailMove p = null;
        var seen = new HashSet<Actor>();
        var throws = new List<(int f, int target, int expected)>();
        var r = H24TransitionTests.Leg("Ch2Skurge", H26SkurgeTests.Ch2Travel, 40, 7000, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [3000] = run =>
            {
                var cs = run.World.FindActor("CutScene11");
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, cs.Location.X, cs.Location.Y, cs.Location.Z, h.Rotation.Yaw);
                var placed = new List<Actor> { h };
                for (int s = 1; s < players; s++) { var q = run.Host.PawnOf(s); run.World.PlaceBeside(q, h, s - 1, placed); placed.Add(q); }
            },
        }, (run, f) =>
        {
            KeepAlive(run, players);
            var h = (harry)run.Host.PawnOf(0);
            p ??= run.World.Actors.OfType<BossRailMove>().First();
            if (h.BossTarget == p && encounterF < 0) encounterF = f;
            foreach (var e in run.World.Actors.OfType<spellEcto>())
                if (seen.Add(e) && encounterF > 0) throws.Add((f, SlotOf(run, e.TargetActor), lastHitSlot));
            if (encounterF > 0 && f > encounterF + 60 && (f - encounterF) % 420 == 0 && p.iNumHits < p.iNumHitsToBeat)
            {
                int slot = (hits + 1) % players;
                SpellHit((harry)run.Host.PawnOf(slot), p, typeof(spellSkurge));
                lastHitSlot = slot;
                hits++;
                Assert.Same(run.Host.PawnOf(slot), p.Victim);
            }
            if (endF < 0 && p.iNumHits >= p.iNumHitsToBeat && h.BossTarget == null) endF = f;
        }, null, null, players: players);
        _o.WriteLine($"encounter {encounterF}, hits {hits}, end {endF}, throws {throws.Count}: {string.Join(" ", throws.Select(t => $"{t.f}:{t.target}/{t.expected}"))}");
        Assert.True(encounterF > 0, "player 1's boss encounter");
        Assert.Equal(5, hits);
        Assert.True(endF > 0, "five Skurge hits beat him; player 1's encounter ends");
        Assert.All(throws, t => Assert.Equal(t.expected, t.target));
        for (int s = 0; s < players; s++) Assert.Contains(throws, t => t.target == s);
    }

    /// <summary>
    /// Adv9Aragog with 2 and 3 players (golden adv9_aragog's script for player 1, partners beside him): once Aragog hunts,
    /// the players stop (the script's debug beating is left out) and a Rictusempra from the next slot in turn hits him every 300 ticks. Every attack he starts afterwards (charge, spit)
    /// turns on the Harry whose hit came last: the charge runs to distanceFromHarry before that Harry, the spit's targets
    /// lie around him; every player is attacked.
    /// </summary>
    [SkippableTheory]
    [InlineData(2)]
    [InlineData(3)]
    public void AragogAttacksWhoeverHitHimLast(int players)
    {
        var sc = LauncherScript.Load("adv9_aragog");
        int huntF = -1, hits = 0, lastHitSlot = 0, lastSpell = -2;
        string lastState = "";
        var attacks = new List<(int f, string kind, int target, int expected)>();
        var seenSpit = new HashSet<Actor>();
        H24TransitionTests.Leg("Adv9Aragog", null, 0, 4800, null, null, (run, f) =>
        {
            KeepAlive(run, players);
            var ar = run.World.Actors.OfType<Aragog>().FirstOrDefault();
            if (ar == null) return;
            var st = ar.GetStateName().Text;
            if (huntF < 0 && st == "stateHarryHunting") huntF = f;
            if (huntF > 0 && ar.Health > 0 && (f - huntF) % 300 == 150 && st != "stateBeatAragog")
            {
                int slot = (hits + 1) % players;
                var caster = (harry)run.Host.PawnOf(slot);
                if (World.IsActivePartyMember(caster))
                {
                    SpellHit(caster, ar, typeof(spellRictusempra));
                    lastHitSlot = slot;
                    hits++;
                }
            }
            int Nearest(Vector v)
            {
                int best = -1; float d = float.MaxValue;
                for (int s = 0; s < players; s++)
                {
                    var p = run.Host.PawnOf(s);
                    float x = (p.Location - v).Size2D();
                    if (x < d) { d = x; best = s; }
                }
                return best;
            }
            if (st == "stateMovetoAttack" && ar.bMove && lastState != "stateMovetoAttack+")
            {
                attacks.Add((f, "charge", SlotOf(run, ar.Victim), lastHitSlot));
                lastState = "stateMovetoAttack+";
            }
            else if (st != "stateMovetoAttack") lastState = st;
            foreach (var sp in run.World.Actors.OfType<AragogSpellAttack>())
                if (seenSpit.Add(sp) && huntF > 0 && f > huntF + 150) attacks.Add((f, "spit", Nearest(sp.hitTarget), lastHitSlot));
            if (st == "stateSpellAttack" && lastSpell != f - 1) attacks.Add((f, "spell", SlotOf(run, ar.Victim), lastHitSlot));
            if (st == "stateSpellAttack") lastSpell = f;
        }, f => huntF < 0 ? new List<DeviceInput> { sc.Input(f) } : null, (run, f) => { if (huntF < 0) Hp2CoopRound2Tests.WithParty(run, () => sc.Before(run, f)); }, players);
        _o.WriteLine($"hunting from {huntF}, hits {hits}; attacks {string.Join(" ", attacks.Select(a => $"{a.f}:{a.kind}:{a.target}/{a.expected}"))}");
        Assert.True(huntF > 0 && hits >= players, "Aragog hunted and every slot hit him");
        var after = attacks.Where(a => a.f > huntF + 150).ToList();
        Assert.All(after.Where(a => a.kind != "spit"), a => Assert.Equal(a.expected, a.target));
        for (int s = 0; s < players; s++) Assert.Contains(after, a => a.target == s && a.expected == s);
    }

    /// <summary>
    /// Adv12Chamber with 2 and 3 players (golden adv12_basilisk's script for player 1 until the first battle is on): the
    /// players then stand still, the partners spread around the Basilisk (±70° from player 1), and a sword shot from the
    /// next slot in turn hits its head every 400 ticks (uncharged: no damage). Every lunge it makes afterwards turns the
    /// head (RotateToHarry) to the Harry whose shot came last; every player is attacked. (With the party ±70° apart at
    /// player 1's distance every attack is the lunge; the spit aims at the same Victim.)
    /// </summary>
    [SkippableTheory]
    [InlineData(2)]
    [InlineData(3)]
    public void BasiliskLungesAtWhoeverHitItLast(int players)
    {
        var sc = LauncherScript.Load("adv12_basilisk");
        int battleF = -1, hits = 0, lastHitSlot = 0;
        var seen = new HashSet<Actor>();
        var spits = new List<(int f, int target, int expected)>();
        var states = new List<string>();
        H24TransitionTests.Leg("Adv12Chamber", null, 0, 3600, null, null, (run, f) =>
        {
            KeepAlive(run, players);
            var b = run.World.Actors.OfType<Basilisk>().FirstOrDefault();
            var lead = (harry)run.Host.PawnOf(0);
            if (b == null) return;
            var bst = b.GetStateName().Text;
            if (states.Count == 0 || !states[^1].StartsWith(bst + " "))
            {
                states.Add($"{bst} {f} hp={b.Health} v={SlotOf(run, b.Victim)}");
                // the head turns to its target before the lunge (RotateToHarry: DegreeRotToHarry)
                if (bst == "stateAttackLunge" && hits > 0)
                {
                    int best = -1; float bestD = float.MaxValue;
                    for (int s = 0; s < players; s++)
                    {
                        float d = Math.Abs(b.DegreeRotToActor(run.Host.PawnOf(s)) - b.DesiredYaw);
                        if (d < bestD) { bestD = d; best = s; }
                    }
                    spits.Add((f, best, lastHitSlot));
                }
            }
            if (battleF < 0 && f >= 420 && !b.bIdleState && !lead.CoopCutSceneRunning())
            {
                battleF = f;
                for (int s = 1; s < players; s++)
                {
                    var d = lead.Location - b.Location;
                    float a = (s == 1 ? 70f : -70f) * (float)Math.PI / 180f;
                    var to = b.Location + new Vector(d.X * MathF.Cos(a) - d.Y * MathF.Sin(a), d.X * MathF.Sin(a) + d.Y * MathF.Cos(a), d.Z);
                    var h = (harry)run.Host.PawnOf(s);
                    H23WillowTests.Teleport(h, to.X, to.Y, lead.Location.Z, h.Rotation.Yaw);
                    _o.WriteLine($"f{f}: basilisk {b.GetStateName()} at {b.Location}, lead {lead.Location}, partner {s} to {to} -> {h.Location}");
                }
            }
            if (battleF > 0 && f > battleF + 30 && (f - battleF) % 400 == 30 && !b.bIdleState)
            {
                int slot = (hits + 1) % players;
                var caster = (harry)run.Host.PawnOf(slot);
                if (World.IsActivePartyMember(caster) && b._BasiliskHeadColObj != null)
                {
                    SpellHit(caster, b._BasiliskHeadColObj, typeof(spellSwordFire));
                    lastHitSlot = slot;
                    hits++;
                    Assert.Same(caster, b.Victim);
                    _o.WriteLine($"f{f} hit by {slot}: " + string.Join(", ", Enumerable.Range(0, players).Select(s => { var p = run.Host.PawnOf(s); return $"{s} {p.Location} hp={p.Health} active={World.IsActivePartyMember(p)} {p.GetStateName()}"; })));
                }
            }
            foreach (var sp in run.World.Actors.OfType<spellAcidSpit>())
            {
                if (!seen.Add(sp) || hits == 0 || sp.Velocity.Size2D() < 1f) continue;
                int best = -1; float bestDot = -2f;
                for (int s = 0; s < players; s++)
                {
                    var dir = run.Host.PawnOf(s).Location - sp.Location;
                    float dot = (dir.X * sp.Velocity.X + dir.Y * sp.Velocity.Y) / (dir.Size2D() * sp.Velocity.Size2D());
                    if (dot > bestDot) { bestDot = dot; best = s; }
                }
                spits.Add((f, best, lastHitSlot));
            }
        }, f => battleF < 0 ? new List<DeviceInput> { sc.Input(f) } : null, (run, f) => { if (battleF < 0) Hp2CoopRound2Tests.WithParty(run, () => sc.Before(run, f)); }, players);
        _o.WriteLine(string.Join(" | ", states));
        _o.WriteLine($"battle from {battleF}, hits {hits}; spits {string.Join(" ", spits.Select(s => $"{s.f}:{s.target}/{s.expected}"))}");
        Assert.True(battleF > 0 && hits >= players, "the first battle and a hit from every slot");
        Assert.True(spits.Count >= players * 2, "lunges recorded");
        Assert.All(spits, s => Assert.Equal(s.expected, s.target));
        for (int s = 0; s < players; s++) Assert.Contains(spits, x => x.target == s);
    }

    /// <summary>
    /// Party counters (coop-rules.md): a partner's bean pickup counts in player 1's (the party's) manager, the one every
    /// HUD and menu shows, and nothing in his own; a partner's chocolate frog heals the partner, not player 1 (health is
    /// each Harry's own). Alone the frog heals player 1, as the original.
    /// </summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PartnerPickupsCreditThePartyAndHealThePicker(int players)
    {
        int picker = players - 1;
        int leadBeans0 = 0, pickerHealth0 = 0, leadHealth0 = 0;
        harry lead = null, p = null;
        H24TransitionTests.Leg("Ch2Skurge", H26SkurgeTests.Ch2Travel, 40, 400, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [200] = run =>
            {
                lead = (harry)run.Host.PawnOf(0);
                p = (harry)run.Host.PawnOf(picker);
                for (int s = 0; s < players; s++)
                {
                    var h = (harry)run.Host.PawnOf(s);
                    h.managerStatus.SetHealthCount(h.managerStatus.GetHealthPotentialCount() - 40);
                }
                leadBeans0 = lead.managerStatus.GetBeanCount();
                leadHealth0 = lead.managerStatus.GetHealthCount();
                pickerHealth0 = p.managerStatus.GetHealthCount();
                var bean = (HProp)p.Spawn(typeof(Jellybean), null, default, p.Location + new Vector(0, 0, 40));
                var frog = (HProp)p.Spawn(typeof(ChocolateFrog), null, default, p.Location + new Vector(0, 0, 40));
                Assert.NotNull(bean);
                Assert.NotNull(frog);
                bean.Touch(p);
                frog.Touch(p);
                Assert.Same(p, bean.CoopPicker);
                Assert.Same(p, frog.CoopPicker);
            },
        }, null, null, null, players: players);
        _o.WriteLine($"lead beans {leadBeans0}->{lead.managerStatus.GetBeanCount()}, lead health {leadHealth0}->{lead.managerStatus.GetHealthCount()}, picker {picker} health {pickerHealth0}->{p.managerStatus.GetHealthCount()} beans {p.managerStatus.GetBeanCount()}");
        Assert.True(lead.managerStatus.GetBeanCount() > leadBeans0, "the bean counts for the party (player 1's manager)");
        Assert.True(p.managerStatus.GetHealthCount() > pickerHealth0, "the frog heals the Harry who picked it up");
        if (picker > 0)
        {
            Assert.Equal(0, p.managerStatus.GetBeanCount());
            Assert.Equal(leadHealth0, lead.managerStatus.GetHealthCount());
            Assert.Same(lead.managerStatus, p.CoopPartyStatus);
        }
    }

    /// <summary>
    /// Item 3 (duels from any seat, owner HD1: the duel is player 1's): Duel01 with three players — the duel trigger's and
    /// the duellist's Harry is player 1's, both partners spectate on every duel tick and walk again after it.
    /// </summary>
    [SkippableFact]
    public void DuelWithThreePlayersIsPlayerOnesAndBothPartnersSpectate()
    {
        int duelTicks = 0;
        bool sawEnd = false;
        var r = H24TransitionTests.Leg("Duel01", null, 0, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1] = run => { Assert.True(run.Host.AddPlayer(1)); Assert.True(run.Host.AddPlayer(2)); },
        }, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            Assert.Same(h, run.World.Actors.OfType<DuelTrigger>().First().PlayerHarry);
            if (h.bInDuelingMode)
            {
                duelTicks++;
                Assert.Same(h, run.World.Actors.OfType<Duellist>().First().PlayerHarry);
                for (int s = 1; s < 3; s++)
                {
                    var p = (harry)run.Host.PawnOf(s);
                    Assert.True(p.bSoloSpectator && p.bHidden && !p.bInDuelingMode, $"{f}: partner {s} not spectating the duel");
                }
                if (f == 700) { h.AddHealth(-h.GetHealthCount()); h.CheckIfHarryLostDuel(); }
            }
            else if (duelTicks > 0)
            {
                for (int s = 1; s < 3; s++) Assert.False(run.Host.PawnOf(s).bSoloSpectator, $"{f}: partner {s} still spectating");
                sawEnd = true;
            }
        }, players: 1);
        _o.WriteLine($"duel {duelTicks} ticks, travel {r.Travel} at {r.Ticks}");
        Assert.True(duelTicks > 100);
        Assert.True(sawEnd);
    }

    /// <summary>
    /// Item 3: a partner bumping the duelling club's kiosk (hgame.WizDuelKiosk: any harry, as the original) opens the
    /// DUEL page of the host's menu book — player 1's, who then duels (harry.LoadLevel → Duel0n, partners spectate).
    /// </summary>
    [SkippableFact]
    public void PartnerAtTheDuelKioskOpensTheDuelPage()
    {
        var r = H24TransitionTests.Leg("Entryhall_hub", null, 0, 20, null, null, null, null, null, players: 2);
        var kiosk = r.World.Actors.OfType<WizDuelKiosk>().FirstOrDefault();
        Skip.If(kiosk == null, "no WizDuelKiosk on Entryhall_hub in its default state");
        Hp2MenuRequests.Take(r.World, out _);
        kiosk.Bump(r.Host.PawnOf(1));
        Assert.True(Hp2MenuRequests.Take(r.World, out var page));
        Assert.Equal("DUEL", page);
    }

    /// <summary>
    /// Item 5's chain in the simulation (the standalone NetBatch.Hp2Coop (f) runs the same maps): three players on
    /// Grandstaircase_hub in GSTATE170 (the story's state for the Chamber chain, H2.13), travel to Adv11bSecrets (the
    /// adventure), travel to Adv12Chamber; all push forward, the party walks
    /// into the Chamber (a seat left behind teleports to the waiting players), the intro plays (skipped) and the first battle runs, with every Harry walking afterwards.
    /// </summary>
    [SkippableFact]
    public void HubAdventureBossChainWithThreePlayers()
    {
        var reg = H22FlowTests.Registry(Unreal.Formats.Tests.TestData.RequireHP2());
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE170", ["PreviousLevelName"] = "Adv11aCorridor" };
        var hub = H24TransitionTests.Leg("Grandstaircase_hub", start, 0, 200, null, null, null, f => Enumerable.Repeat(new DeviceInput { aForward = 1f }, 3).ToList(), null, players: 3);
        var t1 = Hp2LevelFlow.CaptureTravel((PlayerPawn)hub.Host.PawnOf(0), reg);
        var adv = H24TransitionTests.Leg("Adv11bSecrets", t1, 0, 300, null, null, null, f => Enumerable.Repeat(new DeviceInput { aForward = 1f }, 3).ToList(), null, players: 3);
        var t2 = Hp2LevelFlow.CaptureTravel((PlayerPawn)adv.Host.PawnOf(0), reg);
        _o.WriteLine($"states: hub {t1["CurrentGameState"]}, adventure {t2["CurrentGameState"]}");
        int started = -1, battle = -1;
        var boss = H24TransitionTests.Leg("Adv12Chamber", t2, 0, 3000, null, null, (run, f) =>
        {
            KeepAlive(run, 3);
            var cs = (CutScene)run.World.FindActor("CutScene1");
            if (started < 0 && cs.bPlaying) started = f;
            var b = run.World.Actors.OfType<Basilisk>().First();
            if (battle < 0 && started > 0 && !b.bIdleState && !((harry)run.Host.PawnOf(0)).CoopCutSceneRunning()) battle = f;
        }, f => started < 0
            // forward; a seat left behind uses the gather prompt (coop-rules.md §8: teleport to the waiting player)
            ? Enumerable.Range(0, 3).Select(s => new DeviceInput { aForward = 1f, Buttons = f % 30 == 0 ? DeviceButtons.CoopTeleport : 0, Pressed = f % 30 == 0 ? DeviceButtons.CoopTeleport : 0 }).ToList()
            : new List<DeviceInput> { new DeviceInput { Buttons = f % 20 < 3 ? DeviceButtons.SkipCutScene : 0 } }, null, players: 3);
        { var cs1 = (CutScene)boss.World.FindActor("CutScene1"); _o.WriteLine($"CutScene1 at {cs1.Location} inState={cs1.bInCurrentGameState} played={cs1.nPlayedCount}; lead at {boss.Host.PawnOf(0).Location}; gs {((harry)boss.Host.PawnOf(0)).CurrentGameState}"); }
        _o.WriteLine($"chamber intro {started}, battle {battle}; " + string.Join("; ", Enumerable.Range(0, 3).Select(s => { var p = boss.Host.PawnOf(s); return $"{s} {p.GetStateName()} hid={p.bHidden} at {p.Location} frozen={p.bCoopGatherFrozen}"; })));
        Assert.True(started > 0, "the party walked into the Chamber intro");
        Assert.True(battle > started, "the first battle runs");
        for (int s = 0; s < 3; s++) Assert.False(boss.Host.PawnOf(s).bHidden);
    }

    static readonly Dictionary<string, Dictionary<string, object>> CreatureTravel = new()
    {
        ["Ch1Rictusempra"] = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" },
        ["Ch3Diffindo"] = new() { ["CurrentGameState"] = "GSTATE090", ["PreviousLevelName"] = "Grounds_hub" },
        ["Grounds_hub"] = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Entryhall_hub" },
        ["Adv4Greenhouse"] = new() { ["CurrentGameState"] = "GSTATE090", ["PreviousLevelName"] = "Grounds_hub" },
        ["Ch4Spongify"] = new() { ["CurrentGameState"] = "GSTATE140", ["PreviousLevelName"] = "Grandstaircase_hub" },
    };

    /// <summary>
    /// Round 3b, creatures (coop-rules.md §9): on each creature map, with 2 and 3 players, every creature class that
    /// hunts (HPawn.CoopHuntsNearestHarry) found there is visited by the last slot's Harry (placed 150 uu from it, player 1
    /// stays at the start): within a few ticks the creature's target (PlayerHarry) is that partner, the nearest; when the
    /// partner is hidden by a solo section it falls back to player 1. Damage the partner takes is reported per class.
    /// </summary>
    [SkippableTheory]
    [InlineData("Ch1Rictusempra", 2)]
    [InlineData("Ch1Rictusempra", 3)]
    [InlineData("Adv4Greenhouse", 3)]
    [InlineData("Grounds_hub", 3)]
    [InlineData("Adv4Greenhouse", 2)]
    [InlineData("Ch4Spongify", 3)]
    public void CreaturesHuntTheNearestPartyHarry(string map, int players)
    {
        int slot = players - 1;
        var report = new List<string>();
        var seenTypes = new HashSet<Type>();
        int targeted = 0, checkedN = 0;
        harry partner = null, lead = null;
        HPawn current = null;
        int visitStart = -1, minHealth = int.MaxValue, startHealth = 0;
        bool targetOk = false;
        int applicable = 0, hits = 0, misses = 0, wrong = 0;
        void Finish()
        {
            if (current == null) return;
            // one tick of lag is allowed: the creature retargets at the start of its tick, the partner moves later in it
            targetOk = applicable > 0 && misses <= 2;
            if (applicable > 0) { checkedN++; if (targetOk) targeted++; }
            if (misses > 2) wrong += misses;
            report.Add($"{current.GetType().Name} {current.ObjectName}: ticks partner nearest+active {applicable}, targeted {hits}, wrong {misses}; partner health {startHealth}->{minHealth}");
            applicable = hits = misses = 0;
            current = null;
        }
        H24TransitionTests.Leg(map, CreatureTravel[map], 40, 600 + 200 * 12, null, null, (run, f) =>
        {
            lead = (harry)run.Host.PawnOf(0);
            partner = (harry)run.Host.PawnOf(slot);
            if (current != null)
            {
                minHealth = Math.Min(minHealth, partner.GetHealthCount());
                // applicable ticks: the partner active and nearer than player 1 (a cut scene hides him: player 1 is the target)
                bool nearer = (partner.Location - current.Location).Size() < (lead.Location - current.Location).Size();
                if (f - visitStart >= 5 && World.IsActivePartyMember(partner) && nearer && !lead.CoopCutSceneRunning())
                {
                    applicable++;
                    if (current.PlayerHarry == partner) hits++; else misses++;
                }
                if (f - visitStart >= 5 && !World.IsActivePartyMember(partner) && current.PlayerHarry == partner) misses++;
                if (f - visitStart == 10) _o.WriteLine($"  {current.ObjectName}: partner active {World.IsActivePartyMember(partner)} hp={partner.Health} d={(partner.Location - current.Location).Size():F0}, lead d={(lead.Location - current.Location).Size():F0}, target slot {SlotOf(run, current.PlayerHarry)}, stasis {current.bStasis}, cut {lead.CoopCutSceneRunning()}, solo {run.World.SoloSection}");
                if (f - visitStart >= 199) Finish();
                return;
            }
            if (f < 600 || !World.IsActivePartyMember(partner) || lead.CoopCutSceneRunning()) return;
            for (int s = 0; s < players; s++)
                if (run.Host.PawnOf(s) is harry h && h.managerStatus != null) h.managerStatus.SetHealthCount(h.managerStatus.GetHealthPotentialCount());
            var next = run.World.Actors.OfType<HPawn>().FirstOrDefault(a => a.CoopHuntsNearestHarry && !a.bDeleteMe && !a.bHidden && !seenTypes.Contains(a.GetType())
                && (a.Location - lead.Location).Size() > 400f);
            if (next == null) return;
            seenTypes.Add(next.GetType());
            var spot = next.Location + new Vector(150f, 0f, 0f);
            H23WillowTests.Teleport(partner, spot.X, spot.Y, partner.Location.Z > spot.Z + 200 ? spot.Z : Math.Max(spot.Z, partner.Location.Z - 200), partner.Rotation.Yaw);
            if ((partner.Location - next.Location).Size() > 600f) partner.SetLocation(new Vector(spot.X, spot.Y, next.Location.Z + 40f));
            current = next;
            visitStart = f;
            startHealth = minHealth = partner.GetHealthCount();
            targetOk = false;
        }, null, null, players: players);
        Finish();
        foreach (var l in report) _o.WriteLine(l);
        _o.WriteLine($"{map} x{players}: {targeted} of {checkedN} creature classes targeted the partner");
        Assert.True(checkedN >= 2, $"at least two hunting creature classes checked on {map}");
        Assert.Equal(0, wrong);
        Assert.Equal(checkedN, targeted);
    }

    /// <summary>One player: Peeves' victim is always PlayerHarry (no partner ever provokes him) — the original's aim.</summary>
    [SkippableFact]
    public void BossVictimIsPlayerOneAlone()
    {
        var game = Unreal.Formats.Tests.TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), "Ch2Skurge", H26SkurgeTests.Ch2Travel);
        var host = new SimHost(w);
        host.AddPlayer(0);
        host.Step(host.Tick, null);
        var p = w.Actors.OfType<BossRailMove>().First();
        var h = (harry)host.PawnOf(0);
        Assert.Same(h, p.Victim);
        SpellHit(h, p, typeof(spellSkurge));
        Assert.Null(p.CoopVictim);
        Assert.Same(h, p.Victim);
    }
}
