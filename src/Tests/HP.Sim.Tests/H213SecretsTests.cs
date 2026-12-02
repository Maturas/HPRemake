using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp2Autopilot;
using static HP.Sim.Tests.Hp2StoryRunner;

namespace HP.Sim.Tests;

/// <summary>H2.13 §36: Adv11bSecrets after the boulder crash (the room below, the pendulum room) by player input.</summary>
[Collection(nameof(H213StoryAlone))]
public class H213SecretsTests
{
    readonly ITestOutputHelper _output;
    public H213SecretsTests(ITestOutputHelper output) { _output = output; }

    internal static Dictionary<string, object> EntryTravel()
    {
        var h = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo), typeof(spellSpongify) })
            h.AddToSpellBook(spell);
        return new Dictionary<string, object>
        {
            ["CurrentGameState"] = "GSTATE170",
            ["PreviousLevelName"] = "Adv11aCorridor",
            [nameof(harry.SpellBook)] = h.SpellBook,
        };
    }

    /// <summary>
    /// H2.13 §36/§39/§42: Adv11bSecrets from the arrival to Adv12Chamber by input with damage on: the upper rooms to the
    /// shaft corridor's junction (§42), the boulder chase (§39), the room below and the pendulum room. Still labelled: the
    /// shafts and beams between the junction and the chase's start (Touch CutScene9). Harry carries Wiggenweld potions
    /// (labelled test provision, as §34/§35/§38): the crab room's fireballs alone cost about 60.
    /// </summary>
    [SkippableFact]
    public void PendulumRoomByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        run.Play("Adv11bSecrets", EntryTravel(), (_, _, _, _) => Beats(potions: TestPotions), maxLegs: 1, legBudget: 22000);
        _output.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        foreach (var step in new[] { "the crab room's door opens", "bounce from the first grate's pad", "bounce from the second grate's pad",
            "bounce from the third grate's pad", "ride the cage down", "the shaft corridor's junction", "on the first beam", "on the south beam", "past the trap floor",
            "SavePoint2", "the chase's start (CutScene9)", "crash point (the floor drops)" })
            Assert.Contains(leg.Notes, line => line.Contains("reached " + step));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene8"));
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        Assert.DoesNotContain(leg.Notes, line => line.Contains("walk: STUCK"));
        Assert.Empty(leg.NewUnported);
        Assert.Contains("Adv12Chamber", leg.Travel, StringComparison.OrdinalIgnoreCase);
    }

    const int TestPotions = 2;

    /// <summary>The level's beats (H2.13 §42); the campaign (damage off) uses them without potions.</summary>
    internal static List<Beat> Beats(int potions = 0)
    {
        var beats = UpperBeats(potions);

        beats.Add(Walk("the boulder chase", ChaseRoute()));
        beats.Add(Walk("the room below and the pendulum room", PendulumRoute().ToArray()));
        return beats;
    }

    [SkippableFact]
    public void SecretsExplore()
    {
        Skip.If(Environment.GetEnvironmentVariable("H213_SEC_EXPLORE") != "1", "exploration only");
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = Environment.GetEnvironmentVariable("H213_NODMG") == "1" };
        run.Play("Adv11bSecrets", EntryTravel(), (_, _, _, _) => new()
        {
            Touch("CutScene8"), Touch("CutScene9"),
            Walk("the chase and below", ChaseRoute().Concat(PendulumRoute()).Concat(H213CorridorTests.SpecRoute(Environment.GetEnvironmentVariable("H213_SEC_WPS"))).ToArray()),
        }, maxLegs: 1, legBudget: int.TryParse(Environment.GetEnvironmentVariable("H213_BUDGET"), out var b) ? b : 6000);
        _output.WriteLine(run.Log.ToString());
    }

    /// <summary>
    /// The room below the crash and the pendulum room: west and north through the door Trigger1 opens (ShowExitDoor),
    /// Diffindo on the rope (DiffindoRope9 → PendulumSequence) sets the pendulum platform (LoopMover8) swinging over the
    /// pit between x −128 and 640; on its east swing Trigger25 breaks the wall (BreakWall). Harry boards it at its west end,
    /// rides it east and steps off to TriggerChangeLevel0.
    /// </summary>
    internal static IEnumerable<Waypoint> PendulumRoute()
    {
        yield return P(-430, -620, radius: 24, name: "the room below, west");
        yield return P(-430, -900, radius: 24, name: "the door to the pendulum room");
        yield return P(-430, -1000, radius: 20, wait: 60);
        yield return P(-431, -1000, radius: 20, cast: 90, wait: 30, castTarget: "DiffindoRope9", name: "Diffindo the pendulum's rope", strafe: true);
        // the platform swings between x ≈ −45 (its west edge 50 uu short of the floor) and ≈ 565 (east edge 45 uu short)
        float lastX = 0f;
        yield return new Waypoint
        {
            At = new Vector(-300, -1088, 0), Radius = 16, Name = "wait at the edge for the platform",
            Until = (w, _) =>
            {
                float x = w.FindActor("LoopMover8").Location.X;
                bool coming = x < lastX && x < 10f;
                lastX = x;
                return coming;
            },
        };
        yield return P(-290, -1088, radius: 14, jump: true, name: "jump onto the swinging platform");
        yield return new Waypoint { Follow = "LoopMover8", At = new Vector(-20, 0, 0), Radius = 24, Name = "board the swinging platform",
            DoneWhen = (w, h) => h.Base?.ObjectName.ToString() == "LoopMover8" && h.Physics == EPhysics.PHYS_Walking };
        yield return new Waypoint
        {
            Follow = "LoopMover8", At = new Vector(20, 0, 0), Radius = 60, Name = "ride it east",
            Until = (w, _) => w.FindActor("LoopMover8") is Mover m && m.Location.X > 540f,
        };
        yield return new Waypoint { Follow = "LoopMover8", At = new Vector(150, 0, 0), Radius = 30, Name = "jump off at the east side", Jump = true };
        yield return P(900, -1088, radius: 24, name: "off at the east side");
        yield return P(1104, -1088, radius: 20, name: "TriggerChangeLevel0");
    }

    /// <summary>
    /// The boulder chase run by the walking test player down the corridor (Y = −624) with damage on (H2.13 §7, §39): five
    /// pits and three vines (Diffindo) to the crash point (Trigger33, ChaserCrash) where the floor drops him into the room
    /// below. The boulder (BoulderChase, 170 uu/s after its second trigger) kills on touch; Harry (210 uu/s) keeps ahead only
    /// if no cast stops him at the vines: the first vines (DiffindoVines1) are cut from the landing of gap 1, before gap 2,
    /// and the fifth (DiffindoVines5) from the far side of the last pit. The two pits after the fourth vines (700 and 750
    /// deep) are jumped.
    /// </summary>
    const int ChaseCast = 60, ChaseWait = 5;

    /// <summary>
    /// Route work (exploration only, env H213_UPPER_PROBE=1): <see cref="UpperBeats"/> then the waypoints of H213_SEC_WPS
    /// (<see cref="H213ForestTests.SpecRoute"/>), logging every course change and Harry's place every H213_EVERY ticks to
    /// work\hp2leftA\(H213_OUT).
    /// </summary>
    [SkippableFact]
    public void UpperProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("H213_UPPER_PROBE") != "1", "exploration only");
        Unported.Reset();
        int every = int.TryParse(Environment.GetEnvironmentVariable("H213_EVERY"), out var ev) ? ev : 50;
        var sb = new System.Text.StringBuilder();
        var last = new Dictionary<string, string>();
        var run = new Hp2StoryRunner { PreventDamage = Environment.GetEnvironmentVariable("H213_NODMG") == "1" };
        run.Play("Adv11bSecrets", EntryTravel(), (_, _, _, _) =>
        {
            var beats = new List<Beat>
            {
                new Beat { Text = "probe", Now = true, Bot = (World w, harry h, int t, ref DeviceInput din) =>
                {
                    foreach (var (k, v) in H214WizardCardTests.CourseState(w, h))
                    {
                        if (last.TryGetValue(k, out var o) && o == v) continue;
                        if (o != null) sb.AppendLine($"{t}: {k} {o} -> {v}");
                        last[k] = v;
                    }
                    if (t % every == 0) sb.AppendLine(FormattableString.Invariant($"{t}: harry ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}) v ({h.Velocity.X:0},{h.Velocity.Y:0},{h.Velocity.Z:0}) {h.Physics} {h.GetStateName()} hp {h.GetHealthCount()}"));
                    if (t % every == 0)
                        foreach (var n in (Environment.GetEnvironmentVariable("H213_WATCH") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                            if (w.FindActor(n) is Actor wa) sb.AppendLine(FormattableString.Invariant($"{t}:   {n} ({wa.Location.X:0},{wa.Location.Y:0},{wa.Location.Z:0}) {wa.GetStateName()}{(wa is Trigger tr ? " active " + tr.bInitiallyActive : "")}{(wa is Mover mv ? " key " + mv.KeyNum + " by " + mv.SavedTrigger?.ObjectName + "/" + mv.Instigator?.ObjectName : "")}"));
                    return _probeNext?.Invoke(w, h, t, ref din) ?? false;
                } },
            };
            var upper = UpperBeats(int.TryParse(Environment.GetEnvironmentVariable("H213_POTIONS"), out var p) ? p : 0,
                ProbeSpec(Environment.GetEnvironmentVariable("H213_SEC_WPS")).ToArray());
            // the crab room's test player runs from the probe bot (one bot at a time)
            _probeNext = upper[1].Bot;
            upper.RemoveAt(1);
            beats.AddRange(upper);
            return beats;
        }, maxLegs: 1, legBudget: int.TryParse(Environment.GetEnvironmentVariable("H213_BUDGET"), out var b) ? b : 6000);
        sb.Append(H213ForestTests.LayersText(run.LastWorld, Environment.GetEnvironmentVariable("H213_LAYERS")));
        H213ForestTests.AppendRays(run.LastWorld, sb);
        if (Environment.GetEnvironmentVariable("H213_PATH") is { Length: > 0 } ps)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var pts = ps.Split('@').Select(q => q.Split(',').Select(s => float.Parse(s, ci)).ToArray()).Select(c => new Vector(c[0], c[1], c.Length > 2 ? c[2] : 0f)).ToList();
            var path = H213ForestTests.ClimbPath(run.LastWorld, pts[0], pts[1], out var note);
            sb.AppendLine(path == null ? "no path: " + note : "path: " + string.Join("; ", path.Select(v => FormattableString.Invariant($"{v.X:0},{v.Y:0}[{v.Z:0}]"))));
        }
        sb.Insert(0, run.Log + "\nunported: " + string.Join(", ", Unported.Calls().Select(kv => kv.Key)) + "\n----\n");
        File.WriteAllText(Path.Combine(TestData.Work("hp2leftA"), Environment.GetEnvironmentVariable("H213_OUT") ?? "upper_probe.txt"), sb.ToString());
    }

    static BotThink _probeNext;

    /// <summary>The forest's route notation plus "ppad,Pad,sx,sy,Target" (<see cref="PadInPlace"/>).</summary>
    static IEnumerable<Waypoint> ProbeSpec(string spec)
    {
        foreach (var part in (spec ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var a = part.Split(',');
            var ws = a[0] == "ppad" ? PadInPlace(a[1], (float.Parse(a[2]), float.Parse(a[3])), a[4], a[1])
                : a[0] == "snail" ? FightFoes(float.Parse(a[1]), float.Parse(a[2]), "the snail", new[] { a[3] }, SnailUp, int.Parse(a[4]), range: 500f, hold: 30, maxWait: 200)
                : H213ForestTests.SpecRoute(part);
            foreach (var w in ws) yield return w;
        }
    }

    /// <summary>
    /// The crab room (H2.13 §40): Flipendo on both plate covers' spell triggers from the room's south end, Rictusempra flips
    /// the crabs, then one crab flipped and knocked (Flipendo) onto each plate (Trigger11/Trigger8 → FCDis01/02 count
    /// FCCounter down; at 0 the door FCDoor opens north). CoursePlayer steps (H214WizardCardTests' test player).
    /// </summary>
    internal const string CrabRoom =
        "-2943,-3300;-2943,-2950 r=20|@cast t=spellTrigger2 tries=1 skip=none|@cast t=spellTrigger9 tries=1 skip=none" +
        "|@cast t=firecrabSmall0,firecrabSmall1,firecrabSmall2,firecrabSmall3 tries=8 hold=25 wait=10 skip=DoFlip,stayFlipped" +
        "|@push t=firecrabSmall0 to=-3312,-2624 done=count:Counter1:1|@push t=firecrabSmall1 to=-2576,-2624 done=count:Counter1:0";

    /// <summary>
    /// The upper rooms from the arrival to the boulder chase's start (H2.13 §40) by input: the crab room's test player
    /// (<see cref="CrabRoom"/>), then the walk (<see cref="UpperRooms"/>, plus <paramref name="more"/>). Harry carries
    /// <paramref name="potions"/> Wiggenweld potions (labelled test provision when not 0).
    /// </summary>
    internal static List<Beat> UpperBeats(int potions = 0, params Waypoint[] more)
    {
        var crab = new CoursePlayer(CrabRoom) { StartTick = 0 };
        return new()
        {
            Act($"carry {potions} Wiggenweld potions", (_, h) =>
            {
                if (potions > 0) h.managerStatus.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell)).IncrementCount(potions);
            }, now: true),
            new Beat { Text = "the crab room (test player)", Now = true, Bot = (World w, harry h, int t, ref DeviceInput din) =>
                !crab.Done && h.CutNotifyActor == null && h.GetStateName().ToString() == "PlayerWalking" && crab.Think(w, h, t, ref din) },
            Walk("the upper rooms", new[] { new Waypoint { At = new Vector(-2944, -2900, 0), Radius = 4, Name = "the crab room's door opens", DoneWhen = (w, _) => crab.Done } }
                .Concat(UpperRooms()).Concat(ShaftsAndBeams()).Concat(more)),
        };
    }

    /// <summary>The upper rooms after the crab room, to the boulder chase's start (H2.13 §40).</summary>
    internal static IEnumerable<Waypoint> UpperRooms()
    {
        yield return P(-2944, -2300, radius: 20, name: "through the crab room");
        yield return P(-2944, -2050, radius: 20, name: "through FCDoor");
        yield return P(-2944, -1950, radius: 16, cast: 90, wait: 30, castTarget: "spellTrigger4", name: "Flipendo on the first grate's button", strafe: true);
        // the grate (FloorGrate01: Mover3) slides north; Harry drops into the pit below and SpongifyPad0 throws him up to
        // the imps' floor (Pad11, −1791)
        yield return P(-2943, -1857, radius: 20, name: "drop into the first grate's pit");
        yield return P(-2943, -1960, radius: 20);
        foreach (var w in H213ForestTests.Pad("SpongifyPad0", (-2943, -1960), (-2943, -1915), "SpongifyTarget0", "the first grate's pad")) yield return w;
        // Trigger22 (Imps1) sends the two imps from their homes at Harry; Flipendo stuns each (as H2.13 §38)
        yield return P(-2600, -1850, radius: 24, name: "the imps' room");
        foreach (var w in FightFoes(-2600, -1850, "the imps", new[] { "Imp0", "Imp1" }, ImpComing, 8, range: 450f, hold: 30)) yield return w;
        // round the stunned imps (walking into one picks it up) and south to the second grate (FloorGrate02: Mover1, its
        // button spellTrigger5 high on the south wall)
        yield return P(-2450, -1960, radius: 20);
        yield return P(-2300, -2050, radius: 20);
        yield return P(-2200, -2100, radius: 20);
        yield return P(-2200, -2350, radius: 20, name: "south to the second grate");
        yield return P(-2176, -2560, radius: 20, cast: 90, wait: 30, castTarget: "spellTrigger5", name: "Flipendo on the second grate's button", strafe: true);
        foreach (var w in PadInPlace("SpongifyPad1", (-2176, -2545), "SpongifyTarget1", "the second grate's pad")) yield return w;
        // west on the −1535 floor over the crab room: the plates raised Platform02/01 (Mover37/35), a running jump over the
        // gap between them; Flipendo on the third grate's button (spellTrigger6, FloorGrate03: Mover41) and its pad
        // (SpongifyPad2 → Pad13) up to the top floor (−1023)
        yield return P(-2450, -2624, radius: 20);
        yield return P(-2700, -2624, radius: 20, name: "onto Platform02");
        yield return P(-2830, -2624, radius: 20, jump: true, name: "jump to Platform01");
        yield return P(-3150, -2624, radius: 20);
        yield return P(-3450, -2624, radius: 20, name: "west of the crab room's shaft");
        yield return P(-3500, -2625, radius: 20, cast: 90, wait: 30, castTarget: "spellTrigger6", name: "Flipendo on the third grate's button", strafe: true);
        foreach (var w in PadInPlace("SpongifyPad2", (-3585, -2624), "SpongifyTarget2", "the third grate's pad")) yield return w;
        // the top floor: east into the cage (Mover18) hanging over the crab room; Diffindo on both its ropes (DiffindoRope1 west,
        // DiffindoRope0 east; CageDropCounter → CageDrop, CutScene1) and it falls through the crab room's floor (CrackFloor)
        // to the basement with Harry in it
        yield return P(-3300, -2624, radius: 20);
        yield return P(-3080, -2624, radius: 20);
        yield return P(-2970, -2624, radius: 20, name: "into the cage");
        yield return P(-2971, -2624, radius: 20, cast: 90, wait: 30, castTarget: "DiffindoRope1", name: "Diffindo on the cage's west rope", strafe: true);
        yield return P(-2910, -2624, radius: 16);
        yield return new Waypoint { At = new Vector(-2911, -2624, 0), Radius = 16, Cast = 90, WaitAfter = 30, CastTarget = "DiffindoRope0", UseStrafe = true, Name = "Diffindo on the cage's east rope",
            Until = (w, _) => w.FindActor("DiffindoRope0").GetStateName().ToString() != "stateIdle" };
        yield return new Waypoint { At = new Vector(-2960, -2624, 0), Radius = 30, Name = "ride the cage down",
            Until = (w, _) => w.FindActor("Mover18") is Mover { bInterpolating: false } m && m.Location.Z < -2800f };
        // the basement: out of the cage north past SavePoint0, along the corridor where the two orange snails patrol
        // (Rictusempra stuns each for 15 s; walked past while stunned), CutScene8 on the way, to the junction at the shaft
        // corridor (Trigger9 → BeamDis)
        yield return P(-2960, -2450, radius: 20, name: "out of the cage");
        yield return P(-2944, -2300, radius: 20);
        yield return P(-2944, -2191, radius: 20, name: "SavePoint0");
        yield return P(-2944, -1950, radius: 20);
        foreach (var w in FightFoes(-2944, -1950, "the first snail", new[] { "orangesnail0" }, SnailUp, 3, range: 500f, hold: 30, maxWait: 200)) yield return w;
        yield return P(-2900, -1600, radius: 20, name: "past the first snail");
        yield return P(-2944, -1350, radius: 20);
        foreach (var w in FightFoes(-2944, -1350, "the second snail", new[] { "orangesnail1" }, SnailUp, 3, range: 500f, hold: 30, maxWait: 200)) yield return w;
        yield return P(-2944, -1216, radius: 20, name: "the shaft corridor's junction");
    }

    /// <summary>
    /// A Spongify pad in a pit as a player uses it: Spongify it from <paramref name="stand"/>, stand on it, jump straight up
    /// (no steering: a pad throws only on a landing from a jump), then steer at its target until Harry lands.
    /// </summary>
    internal static IEnumerable<Waypoint> PadInPlace(string pad, (float x, float y) stand, string target, string name, Func<World, bool> ready = null)
    {
        yield return new Waypoint { At = new Vector(stand.x, stand.y, 0), Radius = 16, Name = $"Spongify {name}", UseStrafe = true, Cast = 90, WaitAfter = 40, CastTarget = pad, AimFromCamera = true,
            Until = (w, _) => !w.FindActor(pad).IsInState("stateDisabled") };
        yield return new Waypoint { Follow = pad, At = default, Radius = 8, Name = $"onto {name}",
            Until = (w, h) => new Vector(h.Velocity.X, h.Velocity.Y, 0).Size() < 5f && h.Physics == EPhysics.PHYS_Walking && (ready == null || ready(w)) };
        yield return new Waypoint { Follow = pad, At = default, Radius = 30, Jump = true, Name = $"jump on {name}" };
        yield return new Waypoint { Follow = pad, At = default, Radius = 40, Name = $"land on {name}", Until = (_, h) => h.Velocity.Z > 300f, DoneWhen = (_, h) => h.Velocity.Z > 300f };
        Vector? to = null;
        yield return new Waypoint
        {
            At = default, Follow = target, Radius = 4, Name = $"bounce from {name}", UseStrafe = true,
            DoneWhen = (w, h) => { to ??= w.FindActor(target).Location; return h.Physics == EPhysics.PHYS_Walking && (h.Location - to.Value).Size() < 260f; },
        };
    }

    /// <summary>
    /// The shafts and beams (H2.13 §42), from the shaft corridor's junction to the chase's start. The corridor's floor
    /// (DropFloor: Mover13/14) drops under Harry at Trigger4/Trigger18 into a fatal pit; the ropes over the two shafts, cut
    /// from the moving beams above, lower the DropBeam elevators (ElevatorMover6/7) onto the corridor floor and switch those
    /// triggers off (Shaft01/Shaft02). North room: SpongifyPad3 throws Harry onto the first beam (LoopMover0; the jump on the
    /// pad waits for the beam's phase so that it is high when he comes down), Diffindo on DiffindoRope2, a running jump onto
    /// LoopMover2, Diffindo on DiffindoRope4, west onto the −2815 ledge, south off it into the south room; SpongifyPad4 onto
    /// LoopMover3, Diffindo on DiffindoRope6, a running jump onto LoopMover5, Diffindo on DiffindoRope5, east onto the −2815
    /// floor. Then down over the shelf (−2974) into the corridor, west over the lowered beams, down to the −3327 ledge,
    /// SavePoint2, and east down the ramp onto CutScene9 (the chase's start).
    /// </summary>
    internal static IEnumerable<Waypoint> ShaftsAndBeams()
    {
        yield return P(-2944, -1100, radius: 20);
        yield return P(-3150, -1000, radius: 20);
        yield return P(-3250, -950, radius: 20, name: "the north room");
        foreach (var w in PadInPlace("SpongifyPad3", (-3250, -960), "SpongifyTarget3", "the north room's pad", BeamPhase("LoopMover0"))) yield return w;
        yield return new Waypoint { Follow = "LoopMover0", At = default, Radius = 40, Name = "on the first beam",
            Until = (_, h) => h.Base?.ObjectName.ToString() == "LoopMover0" && h.Physics == EPhysics.PHYS_Walking };
        // the beams' Cornish pixies (CornishPixie0/3 north, 1/2 south) bite and break off casts: Rictusempra first
        foreach (var w in FightPixies(-3560, -900, "the north beams' pixies", new[] { "CornishPixie0", "CornishPixie3" }, 6, range: 600f, maxWait: 90)) yield return w;
        foreach (var w in CutRope(-3560, -900, "DiffindoRope2", "Diffindo on the first shaft's north rope")) yield return w;
        yield return P(-3640, -896, radius: 20, jump: true, name: "jump to the second beam");
        yield return P(-3880, -896, radius: 20);
        foreach (var w in CutRope(-3881, -900, "DiffindoRope4", "Diffindo on the second shaft's north rope")) yield return w;
        yield return P(-4000, -896, radius: 20);
        yield return P(-4200, -896, radius: 20, name: "the west ledge");
        yield return P(-4300, -1000, radius: 20);
        yield return P(-4300, -1200, radius: 20);
        yield return P(-4300, -1400, radius: 20);
        yield return P(-4300, -1500, radius: 20, name: "down into the south room");
        foreach (var w in PadInPlace("SpongifyPad4", (-4300, -1520), "SpongifyTarget4", "the south room's pad", BeamPhase("LoopMover3"))) yield return w;
        yield return new Waypoint { Follow = "LoopMover3", At = default, Radius = 40, Name = "on the south beam",
            Until = (_, h) => h.Base?.ObjectName.ToString() == "LoopMover3" && h.Physics == EPhysics.PHYS_Walking };
        foreach (var w in FightPixies(-3872, -1500, "the south beams' pixies", new[] { "CornishPixie1", "CornishPixie2" }, 6, range: 600f, maxWait: 90)) yield return w;
        foreach (var w in CutRope(-3872, -1500, "DiffindoRope6", "Diffindo on the second shaft's south rope")) yield return w;
        // the running jump to LoopMover5 while both south beams rise (it lands while they are high)
        float z5 = 0f;
        yield return new Waypoint { At = new Vector(-3920, -1560, 0), Radius = 20, Name = "wait for the fourth beam to rise",
            Until = (w, _) => { float z = w.FindActor("LoopMover5").Location.Z; bool ok = z > z5 && z > -2700f && z < -2650f; z5 = z; return ok; } };
        yield return P(-3830, -1560, radius: 20, jump: true, name: "jump to the fourth beam");
        yield return P(-3560, -1560, radius: 20);
        foreach (var w in CutRope(-3561, -1520, "DiffindoRope5", "Diffindo on the first shaft's south rope")) yield return w;
        yield return P(-3300, -1560, radius: 20, name: "the south-east floor");
        // down to the corridor over the lowered beams (the path finder's floor route), west to the −3327 ledge and SavePoint2
        // down to the corridor east of the trap floor
        foreach (var (x, y) in new (float, float)[] { (-3168, -1440), (-3072, -1440), (-3057, -1381), (-3150, -1300) })
            yield return P(x, y, radius: 16);
        // the trap floor still drops whenever Trigger9 (BeamDis) at the junction is touched (by Harry earlier, or by a snail
        // patrolling into the corridor) and comes back 300 ticks later: the snails stunned, cross it while it is up and no
        // snail is near Trigger9; over the two lowered beams (DropBeam01/02, tops about 95 uu up: mounted)
        foreach (var w in FightFoes(-3150, -1300, "the corridor's snails", new[] { "orangesnail0", "orangesnail1" }, SnailUp, 4, range: 450f, hold: 30, maxWait: 60)) yield return w;
        yield return new Waypoint { At = new Vector(-3150, -1250, 0), Radius = 16, Name = "wait for the trap floor",
            Until = (w, _) => w.FindActor("Trigger4") is Trigger { bInitiallyActive: false } && w.FindActor("Trigger18") is Trigger { bInitiallyActive: false } && w.FindActor("Mover13") is Mover { KeyNum: 0, bInterpolating: false } && w.FindActor("Mover14") is Mover { KeyNum: 0, bInterpolating: false }
                && w.AllActors<orangesnail>().All(s => s.GetStateName().ToString() is "Stunned" || (s.Location - w.FindActor("Trigger9").Location).Size() > 450f) };
        foreach (var (x, y) in new (float, float)[] { (-3450, -1250), (-3552, -1250), (-3720, -1250), (-3872, -1250), (-4176, -1296), (-4464, -1296),
            (-4608, -1320), (-4704, -1344), (-4752, -1320), (-4896, -1176), (-4944, -1032), (-4944, -744), (-4824, -648) })
            yield return P(x, y, radius: 16, name: x == -4176 ? "past the trap floor" : null);
        yield return P(-4776, -624, radius: 20, name: "SavePoint2");
        yield return P(-4600, -624, radius: 20);
        // onto CutScene9 (the chase's start); the walk ends when its scene has played
        yield return new Waypoint { At = new Vector(-4351, -629, 0), Radius = 30, Name = "the chase's start (CutScene9)",
            Until = (w, _) => w.FindActor("CutScene9") is CutScene cs && cs.GetStateName().ToString() is "Finished",
            DoneWhen = (w, _) => w.FindActor("CutScene9") is CutScene cs && cs.GetStateName().ToString() is "Finished" };
    }
    /// <summary>Diffindo on a rope from (x, y), again (up to three casts) while it is uncut: a pixie's hit breaks off a cast.</summary>
    static IEnumerable<Waypoint> CutRope(float x, float y, string rope, string name)
    {
        bool Cut(World w) => w.FindActor(rope) is not Actor a || a.bDeleteMe || a.GetStateName().ToString() != "stateIdle";
        for (int i = 0; i < 3; i++)
            yield return new Waypoint { At = new Vector(x, y, 0), Radius = 20, Cast = 90, WaitAfter = 30, CastTarget = rope, CastIfPresent = true, UseStrafe = true,
                Name = i == 0 ? name : $"{name} ({i + 1})", DoneWhen = (w, _) => Cut(w) };
    }

    /// <summary>True while the bobbing beam is going down through the lower quarter of its travel (min/max as seen so far).</summary>
    static Func<World, bool> BeamPhase(string beam)
    {
        float lastZ = 0f, lo = float.MaxValue, hi = float.MinValue;
        return w =>
        {
            float z = w.FindActor(beam).Location.Z;
            lo = MathF.Min(lo, z); hi = MathF.Max(hi, z);
            float f = hi - lo < 100f ? -1f : (z - lo) / (hi - lo);
            bool ok = z < lastZ && f > 0.12f && f < 0.27f;
            lastZ = z;
            return ok;
        };
    }

    static bool SnailUp(Actor a) => a.GetStateName().ToString() is not ("Stunned" or "Dazed");

    static bool ImpComing(Actor a) => a.GetStateName().ToString() is "stateMoveTowardHarry" or "stateBiteHarry" or "takeABreather" or "RandomWait" or "patrol";

    internal static Waypoint[] ChaseRoute() => new[]
    {
        P(-3840, -624, radius: 20, jump: true, name: "take-off gap 1"), P(-3480, -624, radius: 30, name: "over gap 1"),
        P(-3470, -624, radius: 30, cast: ChaseCast, wait: ChaseWait, castTarget: "DiffindoVines1", name: "Diffindo on the vines from gap 1", strafe: true),
        P(-3420, -624, radius: 20, jump: true, name: "take-off gap 2"), P(-3080, -624, radius: 40, name: "over gap 2"),
        // the third pit (x -3020..-2460) is crossed along its south ledge (y -540..-500, floor -44xx..-46xx) and a
        // jump to the middle landing (-2460.., y -640..-560); the fourth (x -1840..-1740) by a jump from the south
        // side's step (49/50) to the far side's (H2.13 §7, floor grids of hp2story3)
        P(-3045, -600, radius: 16, name: "past the vines"), P(-3030, -522, radius: 16), P(-2700, -505, radius: 20, name: "south ledge"),
        P(-2618, -532, radius: 14, jump: true, name: "take-off pit 3"), P(-2430, -600, radius: 30, name: "over pit 3"),
        P(-2240, -600, radius: 20), P(-2200, -522, radius: 16), P(-1930, -510, radius: 20), P(-1872, -525, radius: 14, jump: true, name: "take-off pit 4"),
        P(-1700, -525, radius: 30, name: "over pit 4"), P(-1600, -600, radius: 24, cast: ChaseCast, wait: ChaseWait, name: "Diffindo on the vines (4)"),
        // the two pits after the fourth vines (x −1425…−1275, 700 deep; x −1100…−850, 750 deep) are jumped, the fifth
        // vines (DiffindoVines5) cut from the far side of the second
        P(-1470, -615, radius: 14, jump: true, name: "take-off pit 5"), P(-1200, -620, radius: 30, name: "over pit 5"),
        P(-1140, -620, radius: 12, jump: true, name: "take-off pit 6"), P(-800, -620, radius: 30, name: "over pit 6"),
        P(-790, -620, radius: 30, cast: ChaseCast, wait: ChaseWait, castTarget: "DiffindoVines5", name: "Diffindo on the vines (5)", strafe: true),
        P(-163, -622, name: "corridor end"),
        // the crash point (Trigger33 → ChaserCrash): the floor's blocks (Mover16/17/36/39/42-44) drop 440 uu
        // 1.3 s later and Harry, standing on them, falls to the pendulum room
        P(100, -624, radius: 30, name: "corridor's last step"),
        P(180, -624, radius: 12, wait: 30, name: "on the crash blocks"),
        new Waypoint { At = new Vector(180, -624, 0), Radius = 12, Name = "crash point (the floor drops)", Until = (w, h) => h.Location.Z < -6300 },
    };
}