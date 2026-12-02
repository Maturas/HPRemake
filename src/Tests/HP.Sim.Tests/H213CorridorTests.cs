using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp2Autopilot;
using static HP.Sim.Tests.Hp2StoryRunner;

namespace HP.Sim.Tests;

/// <summary>H2.13 §35: Adv11aCorridor (the Chamber's pipes after the rock fall) by player input, damage on.</summary>
[Collection(nameof(H213StoryAlone))]
public class H213CorridorTests
{
    readonly ITestOutputHelper _output;
    public H213CorridorTests(ITestOutputHelper output) { _output = output; }

    internal static Dictionary<string, object> EntryTravel()
    {
        var h = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo), typeof(spellSpongify) })
            h.AddToSpellBook(spell);
        return new Dictionary<string, object>
        {
            ["CurrentGameState"] = "GSTATE170",
            ["PreviousLevelName"] = "Grandstaircase_hub",
            [nameof(harry.SpellBook)] = h.SpellBook,
        };
    }

    /// <summary>H2.13 §35: the whole of Adv11aCorridor by input, damage on, to Adv11bSecrets.</summary>
    [SkippableFact]
    public void CorridorByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        int potions = int.TryParse(Environment.GetEnvironmentVariable("H213_POTIONS"), out var pn) ? pn : 1;
        run.Play("Adv11aCorridor", EntryTravel(), (_, _, _, _) => Beats(potions), maxLegs: 1,
            legBudget: int.TryParse(Environment.GetEnvironmentVariable("H213_BUDGET"), out var b) ? b : 22000);
        _output.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        Assert.Empty(leg.NewUnported);
        Assert.Equal("GSTATE170", leg.GsOut);
        Assert.Contains("Adv11bSecrets", leg.Travel, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The corridor's beats. With <paramref name="potions"/> Harry carries Wiggenweld potions (a player brings the
    /// ones brewed in the potion lessons; test provision, labelled) that harry.TakeDamage drinks by itself when he is low.</summary>
    internal static List<Beat> Beats(int potions = 0) => new()
    {
        Act($"carry {potions} Wiggenweld potions", (_, h) =>
        {
            if (potions > 0) h.managerStatus.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell)).IncrementCount(potions);
        }, now: true),
        Walk("the pipes to Adv11bSecrets", Route()),
    };

    [SkippableFact]
    public void CorridorExplore()
    {
        Skip.If(Environment.GetEnvironmentVariable("H213_CORR_EXPLORE") != "1", "exploration only");
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = Environment.GetEnvironmentVariable("H213_NODMG") == "1" };
        int potions = int.TryParse(Environment.GetEnvironmentVariable("H213_POTIONS"), out var pn) ? pn : 0;
        run.Play("Adv11aCorridor", EntryTravel(), (_, _, _, _) => new()
        {
            Act($"carry {potions} Wiggenweld potions", (_, h) =>
            {
                if (potions > 0) h.managerStatus.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell)).IncrementCount(potions);
            }, now: true),
            Walk("explore", Route().Concat(Explore()).ToArray()),
        }, maxLegs: 1,
            legBudget: int.TryParse(Environment.GetEnvironmentVariable("H213_BUDGET"), out var b) ? b : 6000);
        _output.WriteLine(run.Log.ToString());
    }

    /// <summary>Diagnostics (env H213_CORR_TRACE=x,y,z@x,y,z): the first hit of a line through the level, movers and actors.</summary>
    [SkippableFact]
    public void CorridorTrace()
    {
        var spec = Environment.GetEnvironmentVariable("H213_CORR_TRACE");
        Skip.If(string.IsNullOrEmpty(spec), "H213_CORR_TRACE not set");
        var p = spec.Split('@').Select(s => s.Split(',').Select(float.Parse).ToArray()).ToArray();
        var r = H24TransitionTests.Leg("Adv11aCorridor", new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["CurrentGameState"] = "GSTATE170", ["PreviousLevelName"] = "Grandstaircase_hub" }, 0, 2, null);
        var lv = r.World.Actors.First(x => x != null).XLevel;
        var a = new Vector(p[0][0], p[0][1], p[0][2]); var b = new Vector(p[1][0], p[1][1], p[1][2]);
        lv.SingleLineCheck(out var hit, null, b, a, Environment.GetEnvironmentVariable("H213_CORR_TRACEALL") == "1" ? HP.Sim.Collision.TraceFlags.AllColliding : HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, Vector.Zero);
        _output.WriteLine($"hit t {hit.Time} at {hit.Location} actor {hit.Actor?.ObjectName} ({hit.Actor?.GetType().Name}) normal {hit.Normal}");
    }

    static bool CrabUp(Actor a) => a.GetStateName().ToString() is not ("stayFlipped" or "FallOverLedge");

    static bool ImpComing(Actor a) => a.GetStateName().ToString() is "stateMoveTowardHarry" or "stateBiteHarry" or "takeABreather";

    static IEnumerable<Waypoint> Explore() => Spec(Environment.GetEnvironmentVariable("H213_CORR_WPS"));

    /// <summary>The route notation of <see cref="Spec"/> for other levels' routes.</summary>
    internal static IEnumerable<Waypoint> SpecRoute(string spec) => Spec(spec);

    /// <summary>
    /// A short route notation (also used for exploring, env H213_CORR_WPS), ';' between points:
    /// <c>x,y</c> walk; <c>x,y,j</c> take-off for a jump; <c>x,y,wN</c> stop and wait N ticks; <c>x,y,,Target</c> stop and
    /// cast at Target (its own spell); <c>x,y,aN,Target</c> the same aimed from the camera for N ticks; <c>x,y,s</c> stand
    /// still there; <c>x,y,b</c> stay over a Spongify pad until it throws Harry; <c>x,y,uZ,Mover</c> wait until the mover is
    /// below Z; <c>imps|crab|pix,x,y,rounds[,name]</c> the fights below.
    /// </summary>
    static IEnumerable<Waypoint> Spec(string spec)
    {
        if (string.IsNullOrEmpty(spec)) yield break;
        foreach (var p in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var a = p.Split(',');
            if (a.Length > 3 && a[2].StartsWith('u'))
            {
                float below = float.Parse(a[2][1..]);
                string mover = a[3];
                yield return new Waypoint { At = new Vector(float.Parse(a[0]), float.Parse(a[1]), 0), Radius = 20, Name = $"ride {mover} down", Until = (w, _) => w.FindActor(mover).Location.Z < below };
                continue;
            }
            if (a[0] == "imps")
            {
                foreach (var w in FightFoes(float.Parse(a[1]), float.Parse(a[2]), "the imps", new[] { "Imp0", "Imp1", "Imp3" }, ImpComing, int.Parse(a[3]), range: 450f, hold: 30))
                    yield return w;
                continue;
            }
            if (a[0] == "crab")
            {
                foreach (var w in FightFoes(float.Parse(a[1]), float.Parse(a[2]), "the platform crab", new[] { a[4] }, CrabUp, int.Parse(a[3]), range: 600f, hold: 40))
                    yield return w;
                continue;
            }
            if (a[0] == "pix")
            {
                foreach (var w in FightPixies(float.Parse(a[1]), float.Parse(a[2]), "the pixies", new[] { "CornishPixie9", "CornishPixie10" }, int.Parse(a[3]), range: 600f, maxWait: 60))
                    yield return w;
                continue;
            }
            string target = a.Length > 3 ? a[3] : null;
            int wait = a.Length > 2 && a[2].StartsWith('w') ? int.Parse(a[2][1..]) : 0;
            var wp = P(float.Parse(a[0]), float.Parse(a[1]), radius: 20, jump: a.Length > 2 && a[2] == "j",
                cast: target != null ? 90 : 0, wait: target != null ? 30 : wait, castTarget: target, strafe: target != null);
            wp.AimFromCamera = a.Length > 2 && a[2].StartsWith('a');
            if (wp.AimFromCamera) wp.Cast = a[2].Length > 1 ? int.Parse(a[2][1..]) : 200;
            if (a.Length > 2 && a[2] == "s") { wp.Radius = 8; wp.Until = (_, h) => new Vector(h.Velocity.X, h.Velocity.Y, 0).Size() < 5f; }
            // "b": keep over this point until a pad throws Harry (upward speed well above a jump's)
            if (a.Length > 2 && a[2] == "b") { wp.Radius = 30; wp.Until = (_, h) => h.Velocity.Z > 350f; }
            yield return wp;
        }
    }

    /// <summary>From the rock fall (CutScene1 leaves Harry at HPoint03, (−3, −675)) through the pipes to TriggerChangeLevel0.</summary>
    internal static Waypoint[] Route() => Upper().Concat(Lower()).Concat(Spec(Pipes)).Concat(Spec(Stalactites)).Concat(Spec(Pinball)).ToArray();

    /// <summary>
    /// The cave and the pipes: Skurge the ectoplasm under the stuck grate from the cave (GrateStuck: Mover14 drops into the
    /// slot as a step, Mover20 slides off the blade pipe's mouth), climb to the pit room, Spongify SpongifyPad1 and bounce up
    /// to the upper pipe (Trigger18 drops the BlockPipe01 movers behind Harry), down the shaft and east under the blades.
    /// </summary>
    const string Pipes =
        "400,-2100; 400,-1920; 300,-1920; 300,-1921,,EctoplasmaBIG11; 240,-1920; 100,-1920; -100,-1920;" +
        "-250,-1960; -250,-1961,,SpongifyPad1; -383,-1922,s; -383,-1923,j; -383,-1922,b; -250,-1920;" +
        "-100,-1920; 0,-1920; 150,-1920; 250,-1920; 400,-1920; 600,-1920; 850,-1920; 1000,-1920";

    /// <summary>
    /// South past the rock fall (CutScene7), Flipendo at the stalactite's spell trigger (spellTrigger5) so it falls into
    /// the pipe and the hall above can be climbed; SpongifyPad3 to the upper corridor (the StepTrap starts the crushing
    /// walls), Diffindo the web at its far end, drop to the west room, Skurge the ectoplasm barrier, Diffindo the slanted
    /// web on the stairs and the web before SavePoint2, and on west to the chute into the pinball room.
    /// </summary>
    const string Stalactites =
        "1023,-2300; 1023,-2620; 1023,-2621,w200; 1023,-2700; 1023,-2701,a,spellTrigger5; 1023,-2702,w300;" +
        "1023,-3040; 1023,-3060,j; 1023,-3170; 1100,-3170; 1300,-3150; 1450,-3140; 1450,-3141,,SpongifyPad3;" +
        "1600,-3137,s; 1600,-3138,j; 1600,-3137,b; 1440,-3137; 1440,-3138,w60; 1100,-3137; 740,-3137; 740,-3138,,DiffindoWeb4;" +
        "600,-3137; 450,-3137; 400,-3137; 700,-3250; 710,-3650; 710,-3651,,EctoplasmaBIG9; 710,-4000; 710,-4001,,DiffindoWeb2;" +
        "710,-4240; 700,-4410; 660,-4415,,DiffindoWeb3; 450,-4415; 300,-4415; 150,-4415; 0,-4415; -150,-4415; -420,-4415";

    /// <summary>
    /// The pinball room: Lumos from gargoyle3, SpongifyPad4 over the east channel (LumosTrigger3 slides the Mover37 bridge in),
    /// the north corridor west, Lumos from gargoyle2, SpongifyPad5 over the west channel (LumosTrigger2, Mover40), SpongifyPad7
    /// up to the imps' walkway (Flipendo), Diffindo the rope from the lift's ring (Grate01 drops for good), the lift down,
    /// the small fire crab and the pixies on the platform, SpongifyPad6 through the open grate, and west to the exit
    /// (CutScene2, TriggerChangeLevel0).
    /// </summary>
    const string Pinball =
        "-400,-4600; -400,-4900; -384,-5350; -384,-5351,,gargoyle3; -390,-4300,w30; -385,-5050; -385,-5051,,SpongifyPad4;" +
        "-385,-5184,s; -385,-5185,j; -385,-5184,b; -384,-3968; -384,-3700; -384,-3420; -900,-3400; -1408,-3420; -1408,-3421,,gargoyle2;" +
        "-1408,-3520; -1408,-3521,,SpongifyPad5; -1408,-3647,s; -1408,-3648,j; -1408,-3647,b; -1407,-4864; -1408,-5100;" +
        "-1408,-5300; -1408,-5301,,SpongifyPad7; -1409,-5440,s; -1409,-5441,j; -1409,-5440,b; -1331,-5440; -1250,-5440;" +
        "imps,-1250,-5440,10; -1100,-5440; -900,-5440; -900,-5000; -900,-4750; -1150,-4580; -1150,-4416; -1151,-4416,a,DiffindoRope0;" +
        "-896,-4417,u-1800,Mover45; -1010,-4480; crab,-1010,-4480,14,firecrabSmall3; pix,-1010,-4480,3; -1010,-4470,,SpongifyPad6;" +
        "-1088,-4416,s; -1088,-4417,j; -1088,-4416,b; -1537,-4415; -1700,-4416; -2400,-4420; -2800,-4300; -2950,-4000; -3000,-3900; -3150,-3908";

    static bool SpiderUp(Actor a) => a.GetStateName().ToString() is not ("OutForTheCount" or "stateCrushSpider");

    /// <summary>The round room above the pipes: the west ring (ectoplasm and the large fire crab), over the moat to
    /// SpongifyPad0, the bounce onto the long lift (LoopMover4) and down it.</summary>
    static IEnumerable<Waypoint> Upper()
    {
        // the ring's way in (west) is shut by ectoplasm (Ecto04: two puddles, one Skurge)
        yield return P(-300, -760, radius: 24);
        yield return P(-300, -760, radius: 24, cast: 90, wait: 30, castTarget: "EctoplasmaBIG3", name: "skurge the west ring's ectoplasm", strafe: true);
        // the large crab in the west ring: three Rictusempra hits turn it on its back for good
        yield return P(-580, -880, radius: 24);
        foreach (var w in FightFoes(-580, -880, "the large fire crab", new[] { "firecrabLarge5" },
                     a => a.GetStateName().ToString() is not ("stayFlipped" or "DoFlip" or "stateHitBySpell"), 4, range: 500f, hold: 60))
            yield return w;
        yield return P(-620, -1000, radius: 24);
        yield return P(-620, -1250, radius: 24);
        yield return P(-620, -1250, radius: 24, cast: 90, wait: 30, castTarget: "EctoplasmaBIG7", name: "skurge the ring's south ectoplasm", strafe: true);
        // over the moat (about 60 uu) to the bowl's south slope
        yield return P(-580, -1332, radius: 16);
        yield return P(-480, -1335, radius: 20, jump: true, name: "jump the moat");
        yield return P(-350, -1350, radius: 24);
        yield return P(-200, -1500, radius: 24);
        yield return P(-200, -1500, radius: 24, cast: 90, wait: 30, castTarget: "SpongifyPad0", name: "Spongify the lift pad", strafe: true);
        // a jump on the spot on the pad throws Harry onto the lift's top (SpongifyTarget0); Trigger8 starts it
        yield return P(-60, -1474, radius: 16);
        yield return P(0, -1472, radius: 10, jump: true, name: "jump on the lift pad");
        yield return P(0, -1440, radius: 30);
        yield return new Waypoint
        {
            At = new Vector(-20, -1130, 0), Radius = 20, Name = "ride the long lift down",
            Until = (w, _) => w.FindActor("LoopMover4") is Mover m && m.Location.Z < -1460f,
        };
    }

    /// <summary>The pipes: south to the web over the spiders' cave (Diffindo), the three large spiders, the ectoplasm
    /// that holds the grate (GrateStuck), …</summary>
    static IEnumerable<Waypoint> Lower()
    {
        yield return P(0, -1300, radius: 24);
        yield return P(0, -1700, radius: 24);
        yield return P(0, -2120, radius: 20);
        yield return P(0, -2120, radius: 20, cast: 90, wait: 20, castTarget: "DiffindoWeb0", name: "cut the web over the cave", strafe: true);
        yield return new Waypoint
        {
            At = new Vector(0, -2300, 0), Radius = 20, Name = "drop into the spiders' cave",
            DoneWhen = (_, h) => h.Location.Z < -1780f && h.Physics == EPhysics.PHYS_Walking,
        };
        // Trigger7 (Spider1) wakes three large spiders east of the landing: two Rictusempra each
        foreach (var w in FightFoes(-60, -2300, "the cave spiders", new[] { "SpiderLarge0", "SpiderLarge1", "SpiderLarge2" }, SpiderUp, 10, range: 600f, hold: 30))
            yield return w;
        // Trigger23 (Spider2) further east wakes two more (from the north part of the cave)
        yield return P(300, -2290, radius: 24, name: "wake the second pair");
        foreach (var w in FightFoes(200, -2300, "the second pair", new[] { "SpiderLarge3", "SpiderLarge4" }, SpiderUp, 8, range: 600f, hold: 30))
            yield return w;
    }
}
