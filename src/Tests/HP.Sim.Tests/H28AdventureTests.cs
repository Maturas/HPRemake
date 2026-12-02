using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.8 adventures (goldens h2_8, tools/reflauncher2/scripts/h2/adv*.txt; docs/milestones/H2.8.md). Adv3DungeonQuest is
/// entered from Entryhall_hub in GSTATE060 at global frame 40.
/// </summary>
public class H28AdventureTests
{
    readonly ITestOutputHelper _o;
    public H28AdventureTests(ITestOutputHelper o) { _o = o; }

    internal static readonly Dictionary<string, object> Adv3Travel = new() { ["CurrentGameState"] = "GSTATE060", ["PreviousLevelName"] = "Entryhall_hub" };

    /// <summary>The value of a watched key on a sim actor (the launcher's watch names: @State, KeyNum, bLumosOn, ...).</summary>
    static string Value(Actor a, string key) => key switch
    {
        "@State" => a.GetStateName().ToString(),
        "KeyNum" => a is Mover m ? m.KeyNum.ToString() : null,
        "bLumosOn" => a is LumosLight l ? (l.bLumosOn ? "True" : "False") : a is PlayerPawn p ? (p.bLumosOn ? "True" : "False") : null,
        "bOpened" => a is chestbronze c ? (c.bOpened ? "True" : "False") : null,
        "bFound" => a is SecretAreaMarker s ? (s.bFound ? "True" : "False") : null,
        "bFirstEventSent" => a is LumosTrigger t ? (t.bFirstEventSent ? "True" : "False") : null,
        "CurrentGameState" => a is PlayerPawn pp ? pp.CurrentGameState : null,
        "nCount" => a is StatusItem si ? si.nCount.ToString() : null,
        "bIsGoyle" => a is harry hg ? (hg.bIsGoyle ? "True" : "False") : null,
        "Mesh" => a is harry hm ? $"SkeletalMesh'{hm.Mesh}'" : null,
        "bActive" => a is SavePoint sv ? (sv.bActive ? "True" : "False") : null,
        "bNoSpellBookCheck" => a is harry hh ? (hh.bNoSpellBookCheck ? "True" : "False") : null,
        "numSpells" => a is Spider sp ? sp.numSpells.ToString() : null,
        "Counter" => a is SpiderSpawner ss ? ss.Counter.ToString() : null,
        "bInitiallyActive" => a is Trigger tr ? (tr.bInitiallyActive ? "True" : "False") : null,
        _ => null,
    };

    /// <summary>
    /// Replays golden `name` (its launcher script) on the sim from the Adv3 arrival and compares the first frame of each
    /// (actor, key, value) milestone in `keys` (actor object names, harry as Harry0) after frame 60: prints golden/sim
    /// frames, returns (milestone, golden frame, sim frame or -1).
    /// </summary>
    List<(string m, int g, int s)> Milestones(string name, int to, (string actor, string key)[] keys, string map = "Adv3DungeonQuest", Dictionary<string, object> travel = null, int from = 60)
    {
        var want = keys.ToHashSet();
        var gold = new Dictionary<string, int>();
        foreach (var e in H23WillowTests.Events("h2_8", name))
        {
            // The original's object names count on across the levels of a process (UE1 MakeUniqueObjectName: Entryhall_hub's
            // harry and wand light take number 0, so the travelled level's are Harry1/LumosLight1); the sim loads the
            // adventure alone: one harry and one wand light, matched as Harry0/LumosLight0.
            string actor = e.cls == "harry" ? "Harry0" : e.cls == "LumosLight" ? "LumosLight0" : e.actor;
            if (e.f > from && e.f <= to && want.Contains((actor, e.key)))
                gold.TryAdd($"{actor}.{e.key}={e.v}", e.f);
        }
        var sim = new Dictionary<string, int>();
        var last = new Dictionary<string, string>();
        var sc = LauncherScript.Load(name);
        foreach (var e in H23WillowTests.Events("h2_8", name, "level"))
            if (e.f > from && e.f <= to) { gold.TryAdd("travel", e.f); break; }
        var leg = H24TransitionTests.Leg(map, travel ?? Adv3Travel, 40, to, null, null, (run, f) =>
        {
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                string an = a is harry ? "Harry0" : a.ObjectName.ToString();
                foreach (var (actor, key) in keys)
                {
                    // a status item is matched by class (the sim names spawned items in its own order)
                    if (actor != an && !(a is StatusItem && actor.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') == a.GetType().Name)) continue;
                    var v = Value(a, key);
                    if (v == null) continue;
                    string k = $"{actor}.{key}";
                    // the first observation (the level's first tick) is the recorded init row, not a change
                    if (!last.TryGetValue(k, out var o) && f <= from + 1) { last[k] = v; continue; }
                    if (o == v) continue;
                    last[k] = v;
                    if (f > from) sim.TryAdd($"{k}={v}", f);
                }
            }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        if (leg.Travel != null) sim["travel"] = leg.Ticks;
        // the sim stops at the level change: later golden rows (the next level) are not compared
        if (gold.TryGetValue("travel", out var tf)) foreach (var k in gold.Where(k => k.Value > tf).Select(k => k.Key).ToList()) gold.Remove(k);
        var r = new List<(string, int, int)>();
        foreach (var kv in gold.OrderBy(k => k.Value))
        {
            int s = sim.TryGetValue(kv.Key, out var sf) ? sf : -1;
            r.Add((kv.Key, kv.Value, s));
            _o.WriteLine($"{kv.Key,-48} golden {kv.Value,5}  sim {s,5}  {(s < 0 ? "MISSING" : (s - kv.Value).ToString("+0;-0;0"))}");
        }
        foreach (var kv in sim.Where(k => !gold.ContainsKey(k.Key)).OrderBy(k => k.Value)) _o.WriteLine($"{kv.Key,-48} extra in sim {kv.Value,5}");
        foreach (var s in sc.Skipped) _o.WriteLine("skipped " + s);
        return r;
    }

    static void AssertWithin(List<(string m, int g, int s)> r, string prefix, int tol)
    {
        foreach (var (m, g, s) in r.Where(x => x.m.StartsWith(prefix)))
        {
            Assert.True(s >= 0, m + " missing in the sim");
            Assert.True(Math.Abs(s - g) <= tol, $"{m}: golden {g}, sim {s} (tolerance {tol})");
        }
    }

    /// <summary>
    /// Golden adv3_arrival (no input): no arrival scene — Harry stands at the start; in map tick 2 the ectoplasm and the
    /// ecto blobs show, the fire crabs idle, the spiders head for their markers — exact. The Cornish pixies start their
    /// loop splines after Sleep(FRand() * 2) (44–135 recorded): within 2 s, frames not compared. Later states follow the
    /// random stream (wandering spiders, frogs' jumps, gnome patrols: H2.5 open item) and are not compared.
    /// </summary>
    [SkippableFact]
    public void Adv3ArrivalFirstStates()
    {
        var keep = new HashSet<string> { "Ectoblob", "Ectoplasma", "EctoplasmaBIG", "firecrabSmall", "SpiderSmall", "CornishPixie", "harry" };
        const int to = 170;
        var exp = H23WillowTests.Events("h2_8", "adv3_arrival")
            .Where(e => e.f > 40 && e.f <= 140 && e.key == "@State" && keep.Contains(e.cls) && e.cls != "CornishPixie" && !(e.cls == "SpiderSmall" && e.v != "moveToMarker"))
            .Select(e => $"{e.f:00000} {e.actor}.@State = {e.v}").ToHashSet();
        var act = new HashSet<string>();
        var pixies = new Dictionary<string, int>();
        var last = new Dictionary<Actor, string>();
        var r = H24TransitionTests.Leg("Adv3DungeonQuest", Adv3Travel, 40, to, null, null, (run, f) =>
        {
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe || !keep.Contains(a.GetType().Name)) continue;
                string v = a.GetStateName().ToString();
                if (a is CornishPixie && v == "stateLoopSplinePath" && !pixies.ContainsKey(a.ObjectName.ToString())) pixies[a.ObjectName.ToString()] = f;
                if (a is CornishPixie) { last[a] = v; continue; }
                if (f <= 140 && last.TryGetValue(a, out var o) && o != v && !(a is SpiderSmall && v != "moveToMarker"))
                    act.Add($"{f:00000} {(a is harry ? "Harry0" : a.ObjectName.ToString())}.@State = {v}");
                last[a] = v;
            }
        });
        foreach (var m in exp.Except(act).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("missing " + m);
        foreach (var m in act.Except(exp).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {exp.Count}, matched {exp.Intersect(act).Count()}, extra {act.Except(exp).Count()}");
        var h = r.Host.PawnOf(0);
        _o.WriteLine($"harry {h.Location} {h.GetStateName()}");
        foreach (var kv in Unported.Calls().Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.Equal(exp.OrderBy(x => x), act.Where(exp.Contains).OrderBy(x => x));
        _o.WriteLine("pixies " + string.Join(" ", pixies.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}")));
        Assert.Equal(8, pixies.Count);
        Assert.All(pixies.Values, f => Assert.InRange(f, 42, 40 + 121));
        // Harry stands at the recorded start (-3061.0, -4261.7, 28.5).
        Assert.InRange(h.Location.X, -3061.1f, -3060.9f);
        Assert.InRange(h.Location.Y, -4261.8f, -4261.6f);
        Assert.InRange(h.Location.Z, 28.4f, 28.6f);
    }

    /// <summary>Golden adv3_lumos: Lumos on gargoyle3 (wand light, Green, LumosStairsQuickCut), the Lumos stairs.</summary>
    [SkippableFact]
    public void Adv3Lumos()
    {
        var keys = new[] { ("gargoyle3", "@State"), ("CutScene2", "@State"), ("Harry0", "bLumosOn"), ("LumosLight0", "bLumosOn") }
            .Concat(new[] { "LumosTrigger3", "LumosTrigger4", "LumosTrigger5", "LumosTrigger6", "LumosTrigger7", "LumosTrigger8" }.SelectMany(n => new[] { (n, "@State"), (n, "bFirstEventSent") }))
            .Concat(new[] { "Mover50", "Mover84", "Mover82", "Mover53", "Mover0", "Mover56" }.Select(n => (n, "KeyNum"))).ToArray();
        var r = Milestones("adv3_lumos", 2400, keys);
        Assert.True(r.Count >= 37);
        AssertWithin(r, "", 0);
    }

    /// <summary>Golden adv3_alohomora: Padlock0 → FirstCorridorDoor; spellTrigger0 → SecretFace1; SecretAreaMarker2; ChestIron1.</summary>
    [SkippableFact]
    public void Adv3Alohomora()
    {
        var keys = new[] { ("Padlock0", "@State"), ("Mover4", "KeyNum"), ("Mover5", "KeyNum"), ("spellTrigger0", "@State"), ("Mover44", "KeyNum"), ("Mover45", "KeyNum"),
            ("SecretAreaMarker2", "bFound"), ("ChestIron1", "@State"), ("ChestIron1", "bOpened") };
        var r = Milestones("adv3_alohomora", 1500, keys);
        Assert.True(r.Count >= 7);
        AssertWithin(r, "", 0);
    }

    /// <summary>Golden adv3_end: the Bicorn picked up → FinalStorageRoomExit (CutScene3 Adv3DungeonQuestEnd, exit doors), GSTATE070.</summary>
    [SkippableFact]
    public void Adv3End()
    {
        var keys = new[] { ("Bicorn0", "@State"), ("CutScene3", "@State"), ("Mover68", "KeyNum"), ("Mover69", "KeyNum"), ("Harry0", "CurrentGameState"), ("Harry0", "@State"), ("TriggerChangeLevel0", "@State") };
        var r = Milestones("adv3_end", 320, keys);
        Assert.True(r.Count >= 6);
        AssertWithin(r, "", 0);
    }

    internal static readonly Dictionary<string, object> Adv4Travel = new() { ["CurrentGameState"] = "GSTATE090", ["PreviousLevelName"] = "Grounds_hub" };

    /// <summary>
    /// Golden adv4_greenhouse: the arrival scene (CutScene3), then Harry on Trigger3 (event Spider1): SpiderLarge0 walks
    /// forward, attacks (AttackHarry), bites (stateBiteHarry, 15 × 1.2 = 18 health each, every 78-79 frames) down to 10 health. Harry's death (1593:
    /// harry.KillHarry/stateDead and the reload, 1923 Save0) is not ported and not compared.
    /// </summary>
    [SkippableFact]
    public void Adv4LargeSpider()
    {
        var keys = new[] { ("CutScene3", "@State"), ("Harry0", "@State"), ("SpiderLarge0", "@State"), ("StatusItemHealth2", "nCount") };
        var r = Milestones("adv4_greenhouse", 1592, keys, "Adv4Greenhouse", Adv4Travel);
        Assert.True(r.Count >= 14);
        AssertWithin(r, "CutScene3", 0);
        AssertWithin(r, "Harry0", 0);
        // the spider's walk speed is NormalSpeed + FRand() * 10 (the random stream differs): its attack runs up to 3 frames
        // off (early before H2.9, 2 late since the GestureSprite's Pawn.PreBeginPlay draws its FRand)
        AssertWithin(r, "SpiderLarge0", 3);
        AssertWithin(r, "StatusItemHealth2", 3);
    }

    /// <summary>
    /// Golden adv4_greenhouse, Harry's death: the fifth bite takes the last health → harry.KillHarry(true) → stateDead
    /// (1593: faint line, Sleep 0.666, MoveTo the faint location, the faint anim, Sleep 0.5) → "LoadGame 0": the level
    /// is entered again (Save0, 1923, 330 frames after the death). The death follows the spider's bites (2-3 frames
    /// early, its random walk speed); the reload is compared relative to it.
    /// </summary>
    [SkippableFact]
    public void Adv4DeathReloads()
    {
        var keys = new[] { ("Harry0", "@State"), ("StatusItemHealth2", "nCount") };
        // run 3 frames past the recorded reload (1923): the sim's death may come up to 3 frames late
        var r = Milestones("adv4_greenhouse", 1926, keys, "Adv4Greenhouse", Adv4Travel);
        var dead = r.Single(x => x.m == "Harry0.@State=stateDead");
        var travel = r.Single(x => x.m == "travel");
        // within the spider's ±3 (H2.9: the GestureSprite's Pawn.PreBeginPlay now draws its FRand as the original, which
        // moved the unmatched random stream: the bites now land 2 frames late instead of 3 early)
        Assert.InRange(dead.s - dead.g, -3, 3);
        Assert.True(travel.s > 0, "no reload");
        Assert.InRange(travel.s - dead.s - (travel.g - dead.g), -1, 1);
    }

    static Dictionary<string, object> Travel(string gstate, string from) => new() { ["CurrentGameState"] = gstate, ["PreviousLevelName"] = from };

    /// <summary>Golden adv4_end: the boomslang picked up → DoneCS (GState095, Trigger Exit) → Entryhall_hub.</summary>
    [SkippableFact]
    public void Adv4End()
    {
        var keys = new[] { ("BoomSlang0", "@State"), ("CutScene1", "@State"), ("Harry0", "@State"), ("Harry0", "CurrentGameState") };
        var r = Milestones("adv4_end", 2600, keys, "Adv4Greenhouse", Adv4Travel);
        Assert.True(r.Count >= 4);
        AssertWithin(r, "", 0);
    }

    /// <summary>Golden adv6_goyle: Harry bumps the sleeping Goyle → statePickBitOfGoyle → the Goyle's level change.</summary>
    [SkippableFact]
    public void Adv6Goyle()
    {
        var keys = new[] { ("SleepingGoyle0", "@State"), ("Harry0", "@State") };
        var r = Milestones("adv6_goyle", 1500, keys, "Adv6Goyle", Travel("GSTATE110", "Entryhall_hub"));
        Assert.Contains(r, x => x.m == "travel");
        AssertWithin(r, "", 0);
    }

    [SkippableFact]
    public void Adv6GoyleLateJoinSpectatesThePickupThenTravelsWithTheParty()
    {
        var script = LauncherScript.Load("adv6_goyle");
        PlayerPawn guest = null;
        var run = H24TransitionTests.Leg("Adv6Goyle", Travel("GSTATE110", "Entryhall_hub"), 40, 1500, null,
            each: (r, _) =>
            {
                if (guest != null || !r.Host.PawnOf(0).IsInState("statePickBitOfGoyle")) return;
                Assert.True(r.World.InSoloSection);
                Assert.True(r.Host.AddPlayer(1));
                guest = r.Host.PawnOf(1);
                Assert.True(guest.bSoloSpectator && guest.bHidden && !guest.bCollideActors);
            },
            input: f => new List<DeviceInput> { script.Input(f) }, beforeEach: (r, f) => script.Before(r, f));
        Assert.NotNull(guest);
        Assert.False(guest.bSoloSpectator);
        Assert.False(run.World.InSoloSection);
        Assert.Equal("Grandstaircase_hub", Hp2LevelFlow.MapOfUrl(run.Travel), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Golden sepia: Riddle's memory (CutScene34 14050Riddle at level load): Tom, young Hagrid and Aragog
    /// exact, the level change to Transition 2977. Harry's state stays PlayerWalking in Sepia_Hallway in the original
    /// as in the sim (no state change to compare).</summary>
    [SkippableFact]
    public void SepiaHallway()
    {
        var keys = new[] { ("CutScene34", "@State"), ("Harry0", "@State"), ("TomRiddleSepia0", "@State"), ("HagridYoung0", "@State"), ("YoungAragog0", "@State") };
        var r = Milestones("sepia", 6000, keys, "Sepia_Hallway", Travel("GSTATE150", "Grandstaircase_hub"));
        Assert.Contains(r, x => x.m == "travel");
        AssertWithin(r, "", 0);
    }

    /// <summary>Golden ch7_arrival: Ch7Gryffindor's arrival (no arrival scene: Harry keeps PlayerWalking); the fire
    /// crabs' patrols, the gnomes, SavePoint1.</summary>
    [SkippableFact]
    public void Ch7Arrival()
    {
        var keys = new[] { ("Harry0", "@State"), ("Harry0", "bNoSpellBookCheck"), ("SavePoint1", "bActive"),
            ("firecrabSmall0", "@State"), ("firecrabSmall5", "@State"), ("firecrabSmall6", "@State"), ("firecrabSmall7", "@State"),
            ("GNOME0", "@State"), ("GNOME1", "@State"), ("GNOME4", "@State"), ("GNOME5", "@State") };
        var r = Milestones("ch7_arrival", 2000, keys, "Ch7Gryffindor", Travel("GSTATE150", "Entryhall_hub"));
        Assert.True(r.Count >= 9);
        // SavePoint1 turns active at 642 (before the teleport): exact
        AssertWithin(r, "SavePoint1", 0);
        // the fire crabs reach their first patrol points 0-1 frame early (crab 7 exact): open item
        AssertWithin(r, "firecrabSmall", 1);
        // the gnomes' patrol waits are FRand() (the random stream differs, H2.5 open item): listed, not compared
    }

    /// <summary>Golden adv7_arrival: CutScene4 at level load triggers HarryToGoyleTrigger1 (KW v79
    /// Trigger.GlobalTriggerHandler → TriggerEvent override → stateMagic): Harry becomes Goyle (bIsGoyle, then the mesh).</summary>
    [SkippableFact]
    public void Adv7Polyjuice()
    {
        var keys = new[] { ("CutScene4", "@State"), ("HarryToGoyleTrigger1", "@State"), ("Harry0", "@State"), ("Harry0", "bIsGoyle"), ("Harry0", "Mesh") };
        var r = Milestones("adv7_arrival", 1500, keys, "Adv7SlythComRoom", Travel("GSTATE120", "Entryhall_hub"), 40);
        Assert.Contains(r, x => x.m == "Harry0.bIsGoyle=True");
        AssertWithin(r, "", 0);
    }

    /// <summary>
    /// Golden adv7_caught (H2.8 sneaking): CutScene10 (12060GoyleBackToHarry, toggled and touched by the script) turns
    /// Goyle back into Harry (HarryToGoyleTrigger2); Harry put in front of the common-room students at 1600: the watch
    /// Tick (once a second) sees him → SaySomethingFirstTime → followHarry → the bump → CaughtHarry (the others idle) →
    /// CallSnape (CutScene17, 12060SnapeCaughtYou) → ResetLevel: every student's RestartPatrol (patrol, then the first
    /// patrol point's pause). All exact but one random pick (below).
    /// </summary>
    [SkippableFact]
    public void Adv7Caught()
    {
        var keys = new[] { ("CutScene10", "@State"), ("CutScene17", "@State"), ("HarryToGoyleTrigger0", "@State"), ("Harry0", "@State"), ("Harry0", "bIsGoyle"),
            ("GFemSly9", "@State"), ("GMaleSly1", "@State"), ("GMaleSly2", "@State"), ("GFemSly11", "@State"), ("GOldMaleSly3", "@State"), ("GMaleSly3", "@State") };
        var r = Milestones("adv7_caught", 3400, keys, "Adv7SlythComRoom", Travel("GSTATE120", "Entryhall_hub"), 40);
        Assert.True(r.Count >= 35);
        Assert.Contains(r, x => x.m == "Harry0.bIsGoyle=False");
        Assert.Contains(r, x => x.m == "CutScene17.@State=Running");
        // Before the first student follows, everything is exact. After it, which student reaches Harry first depends on
        // the watch line each picked (Rand; the stream differs from the original's, H2.5 open item, and hp2potion's
        // GestureSprite start-up draw shifted it, 2026-11-18): a student catches Harry, and Harry's states and the cut
        // scenes (the catch, Snape's scene, the reset) land within 60 frames of the original.
        int firstFollow = r.Where(x => x.m.EndsWith("=followHarry")).Min(x => x.g);
        var catchM = r.First(x => x.m == "Harry0.@State=stateCutIdle" && x.g >= firstFollow);
        int d = catchM.s - catchM.g;
        Assert.True(Math.Abs(d) <= 60, $"catch: golden {catchM.g}, sim {catchM.s}");
        foreach (var (m, g, s) in r.Where(x => !x.m.EndsWith("=followHarry")))
            if (g < firstFollow) Assert.True(s == g, $"{m}: golden {g}, sim {s}");
        foreach (var (m, g, s) in r.Where(x => x.g >= firstFollow && (x.m.StartsWith("Harry0.") || x.m.StartsWith("CutScene"))))
            Assert.True(Math.Abs(s - g) <= 60, $"{m}: golden {g}, sim {s}");
    }

    /// <summary>
    /// Co-op sneaking (AD1, labelled in Sneak.cs): adv7_caught's entry and back-to-Harry scene, then a partner joins and
    /// walks into the common room instead of player 1 — the students see and catch the partner, Snape's scene runs for
    /// the party (player 1 taken to Snape and back, the partner hidden), and afterwards the partner stands beside player 1
    /// at the restart point with every student patrolling again.
    /// </summary>
    [SkippableFact]
    public void Adv7CaughtCoopPartnerRestartsTheParty()
    {
        var sc = new LauncherScript(string.Join('\n', File.ReadAllLines(Path.Combine(Unreal.Formats.Tests.TestData.RepoRoot, "tools", "reflauncher2", "scripts", "h2", "adv7_caught.txt")).Where(l => !l.StartsWith("f1600 "))));
        PlayerPawn guest = null;
        bool caughtByGuest = false, snapeRan = false;
        var states = new Dictionary<HChar, string>();
        var run = H24TransitionTests.Leg("Adv7SlythComRoom", Travel("GSTATE120", "Entryhall_hub"), 40, 3400, null,
            before: new Dictionary<int, Action<H22FlowTests.Run>>
            {
                [1500] = r => { Assert.True(r.Host.AddPlayer(1)); guest = r.Host.PawnOf(1); },
                [1600] = r => H23WillowTests.Teleport(guest, -1521, -11263, -410, 54536),
            },
            each: (r, f) =>
            {
                foreach (var kid in r.World.Actors.OfType<HChar>())
                {
                    if (!kid.bCouldWatchForHarry) continue;
                    string st = kid.GetStateName().ToString();
                    if ((!states.TryGetValue(kid, out var o) || o != st) && f > 1600) _o.WriteLine($"{f} {kid.ObjectName} {st} target={(kid.SneakTarget == guest ? "partner" : kid.SneakTarget?.ObjectName.ToString())}");
                    states[kid] = st;
                    if (st == "CaughtHarry" && kid.SneakTarget == guest) caughtByGuest = true;
                }
                if (r.World.FindActor("CutScene17").IsInState("Running")) snapeRan = true;
            },
            input: f => new List<DeviceInput> { sc.Input(f) }, beforeEach: (r, f) => sc.Before(r, f));
        Assert.NotNull(guest);
        Assert.True(caughtByGuest, "the partner was not caught");
        Assert.True(snapeRan, "Snape's scene did not run");
        Assert.True(run.World.FindActor("CutScene17").IsInState("Idle"));
        var lead = run.Host.PawnOf(0);
        Assert.True((guest.Location - lead.Location).Size() < 200f, $"partner {guest.Location} not beside player 1 {lead.Location}");
        Assert.False(guest.bHidden);
        Assert.Equal("PlayerWalking", guest.GetStateName().ToString());
        foreach (var n in new[] { "GFemSly9", "GMaleSly1", "GMaleSly2", "GFemSly11" })
            Assert.Contains(run.World.FindActor(n).GetStateName().ToString(), new[] { "patrol", "statePatrolPointPause" });
    }

    /// <summary>
    /// Golden adv7_spiders (hp2adv2): Harry put on Trigger6 at 600 → SSHallSpiders1 → SpiderSpawner9/10 (SpawnSomeSpiders,
    /// two small spiders each, 0.25 s apart, then spiderSpawnerWait); at 1000 SpiderDis1 (Dispatcher30) → after 0.5 s
    /// SpiderSpawn1 → SpiderSpawner14 (three spiders 0.5 s apart). The spawns, the spawners' states and counters and each
    /// spider's first walk (WalkForward → moveToMarker, forwardDistance) are compared exactly; later spider states follow
    /// the random stream (wander, attack) and are listed only.
    /// </summary>
    [SkippableFact]
    public void Adv7Spiders()
    {
        var keys = new[] { ("Dispatcher30", "@State"), ("SpawnThingy29", "@State") }
            .Concat(new[] { "SpiderSpawner9", "SpiderSpawner10", "SpiderSpawner14" }.SelectMany(n => new[] { (n, "@State"), (n, "Counter") }))
            .Concat(Enumerable.Range(0, 8).Select(i => ($"SpiderSmall{i}", "@State"))).ToArray();
        var r = Milestones("adv7_spiders", 1500, keys, "Adv7SlythComRoom", Travel("GSTATE120", "Entryhall_hub"), 40);
        Assert.Contains(r, x => x.m == "SpiderSpawner14.Counter=3");
        AssertWithin(r, "SpiderSpawner", 0);
        AssertWithin(r, "Dispatcher30", 0);
        foreach (var (m, g, s) in r.Where(x => x.m.StartsWith("SpiderSmall") && (x.m.EndsWith("=WalkForward") || x.m.EndsWith("=moveToMarker"))))
            Assert.True(s == g, $"{m}: golden {g}, sim {s}");
    }

    /// <summary>
    /// Golden adv7_end (hp2adv2): back to Harry as in adv7_caught (CutScene10 toggled and touched), then Harry put south
    /// of CutScene11 walks north into it (EndingCutScene, its bump start turned on by 12060GoyleBackToHarry):
    /// Trigger ChangeLevelToTransition → the level change to Transition.
    /// </summary>
    [SkippableFact]
    public void Adv7End()
    {
        var keys = new[] { ("CutScene10", "@State"), ("CutScene11", "@State"), ("Harry0", "@State"), ("Harry0", "bIsGoyle"), ("TriggerChangeLevel0", "@State") };
        var r = Milestones("adv7_end", 2300, keys, "Adv7SlythComRoom", Travel("GSTATE120", "Entryhall_hub"), 40);
        Assert.Contains(r, x => x.m == "travel");
        Assert.Contains(r, x => x.m == "Harry0.bIsGoyle=False");
        AssertWithin(r, "", 0);
    }

    /// <summary>
    /// Golden adv7_path (hp2adv2): Adv7 played through by its own scene triggers (teleports between the rooms, no
    /// callstate): Draco's scene (CutScene0, touched) turns BackToHarryCut's bump start on; CutScene10 (touched): Goyle
    /// back to Harry, the ending's bump start on; CutScene11 (touched) → Transition.
    /// </summary>
    [SkippableFact]
    public void Adv7Path()
    {
        var keys = new[] { ("CutScene0", "@State"), ("CutScene10", "@State"), ("CutScene11", "@State"), ("HarryToGoyleTrigger0", "@State"),
            ("Harry0", "@State"), ("Harry0", "bIsGoyle"), ("TriggerChangeLevel0", "@State") };
        var r = Milestones("adv7_path", 7900, keys, "Adv7SlythComRoom", Travel("GSTATE120", "Entryhall_hub"), 40);
        Assert.Contains(r, x => x.m == "travel");
        Assert.Contains(r, x => x.m == "CutScene0.@State=Finished");
        Assert.Contains(r, x => x.m == "Harry0.bIsGoyle=False");
        AssertWithin(r, "", 0);
    }

    /// <summary>
    /// Golden adv3_rooms (hp2adv2): Adv3's moving rooms by their events (callstate) and triggers (teleports): the
    /// cauldron-room mixers (Mixer1Dispatcher → LoopMover0/4/7-10), the rotating platform (both Flipendo button movers →
    /// Platform1Counter → RotatingPlatform1Dispatcher → LoopMover1), the three Alohomora flip gates (Mover49/51/52 with
    /// their attached spellTriggers), the gate room's lift (Trigger7 → GateRoomLiftUp, Mover32 up and down), the chasm's
    /// wandering bridge (Trigger18 → WanderingBridgeDispatcher → LoopMover2/3) and the reward chain Trigger19 → 20 → 21
    /// (OtherTriggerTurnsOn) → the door Mover74.
    /// </summary>
    [SkippableFact]
    public void Adv3Rooms()
    {
        var movers = new[] { "LoopMover0", "LoopMover1", "LoopMover2", "LoopMover3", "LoopMover4", "LoopMover7", "LoopMover8", "LoopMover9", "LoopMover10",
            "Mover32", "Mover49", "Mover51", "Mover52", "Mover70", "Mover71", "Mover74" };
        var keys = movers.Select(n => (n, "KeyNum"))
            .Concat(new[] { ("Dispatcher0", "@State"), ("Dispatcher1", "@State"), ("Dispatcher2", "@State"),
                ("Trigger20", "bInitiallyActive"), ("Trigger21", "bInitiallyActive") }).ToArray();
        var r = Milestones("adv3_rooms", 2400, keys);
        Assert.Contains(r, x => x.m == "LoopMover1.KeyNum=1");
        Assert.Contains(r, x => x.m == "Mover32.KeyNum=1");
        Assert.Contains(r, x => x.m == "Mover74.KeyNum=1");
        Assert.Contains(r, x => x.m == "LoopMover2.KeyNum=1");
        AssertWithin(r, "", 0);
    }

    /// <summary>
    /// Golden adv3_gates (the gate room, GateFlipRoom): Flipendo from the east ledge on the Row1 button (spellTrigger5,
    /// on the button platform's east face below the walkway; the view swept down until the cursor locks on), then on the
    /// Row2 button (spellTrigger4): each row's four gates toggle, its button presses in and comes back, the row's camera
    /// cut (CutScene9 / CutScene8) runs. While Harry stands on the ledge, orangesnail0 (patrolling below since the
    /// arrival) rams him: RamHarry 222, the bump and −30 health at 391, back to its patrol 519 — the original's too.
    /// </summary>
    [SkippableFact]
    public void Adv3Gates()
    {
        var keys = new[] { ("CutScene9", "@State"), ("CutScene8", "@State"), ("Harry0", "@State"),
            ("Mover62", "KeyNum"), ("Mover81", "KeyNum"), ("Mover83", "KeyNum"), ("Mover28", "KeyNum"), ("Mover29", "KeyNum"),
            ("Mover61", "KeyNum"), ("Mover22", "KeyNum"), ("Mover23", "KeyNum"), ("Mover24", "KeyNum"), ("Mover25", "KeyNum"),
            // the -30 on the east ledge (H2.8 §8 open item): orangesnail0 rams Harry there in the original too
            ("orangesnail0", "@State"), ("StatusItemHealth2", "nCount") };
        var r = Milestones("adv3_gates", 2000, keys);
        Assert.Contains(r, x => x.m == "Mover81.KeyNum=1");
        Assert.Contains(r, x => x.m == "Mover22.KeyNum=1");
        Assert.Contains(r, x => x.m == "orangesnail0.@State=BumpedHarryPart1");
        Assert.Contains(r, x => x.m == "StatusItemHealth2.nCount=70");
        // the snail's return to its patrol after the bump (golden 519, sim 499) follows the random stream (H2.5 open
        // item): present, not compared; everything else exact
        Assert.Contains(r, x => x.m == "orangesnail0.@State=patrol" && x.s > 0);
        foreach (var (m, g, s) in r.Where(x => x.m != "orangesnail0.@State=patrol"))
            Assert.True(s == g, $"{m}: golden {g}, sim {s}");
    }
}
