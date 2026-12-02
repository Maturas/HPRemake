using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.8 (hp2adv2) sim tests without a golden (the casts need aiming; the spawns draw the random stream): Adv7's
/// GenericSpawner props (Knightspawn, MucusSpawn, BarkSpawn: defaults on the ported hgame.GenericSpawner) hit with
/// Flipendo by Harry as Goyle, the SpiderSpawner's map parameters, and Adv3's Ectoblob event (Skurge → the mixers).
/// </summary>
public class H28Adv2SimTests
{
    readonly ITestOutputHelper _o;
    public H28Adv2SimTests(ITestOutputHelper o) { _o = o; }

    static readonly Dictionary<string, object> Adv7Travel = new() { ["CurrentGameState"] = "GSTATE120", ["PreviousLevelName"] = "Entryhall_hub" };

    Hp2Feedback3SimTests.Cast Flipendo(string name, float dist = 150f)
    {
        string last = null;
        var r = Hp2Feedback3SimTests.CastAt("Adv7SlythComRoom", Adv7Travel, new[] { typeof(spellFlipendo) }, w => w.FindActor(name), 300, dist, 600, (run, f, c) =>
        {
            var t = c.Target;
            string s = $"{t.GetStateName()} {t.AnimSequence} {t.AnimFrame:F2} rate {t.AnimRate:F2} latent {t.LatentAction} {t.LatentFloat:F2}";
            if (s.Split(' ')[0] + s.Split(' ')[1] != last?.Split(' ')[0] + last?.Split(' ')[1]) _o.WriteLine($"{f} {s}");
            last = s;
        });
        _o.WriteLine($"target {r.Target.ObjectName} start {r.StartFrame} cast {r.CastFrame} locked {r.LockedSpell} state {r.Target.GetStateName()} deleted {r.Target.bDeleteMe}");
        foreach (var s in r.Spawned.Take(30)) _o.WriteLine("spawned " + s);
        return r;
    }

    /// <summary>
    /// Knightspawn0 (map: Limits 3/3, Lives 1, GoodieDelay 0.5): Flipendo opens it â€” the knight_hit sound, exactly three
    /// Jellybeans thrown out, no lives left (stateEnd: the knight stays, its end pose), no longer a target.
    /// </summary>
    [SkippableFact]
    public void KnightSpawnsThreeBeans()
    {
        var r = Flipendo("Knightspawn0");
        var k = (Knightspawn)r.Target;
        Assert.Equal("spellFlipendo", r.LockedSpell);
        Assert.Equal(3, k.Limits.Max);
        Assert.Equal(0, k.Lives);
        Assert.Equal(3, r.Spawned.Count(s => s.StartsWith("Jellybean ")));
        Assert.True(k.IsInState("stateEnd"));
        Assert.False(k.bDeleteMe);
        Assert.Equal(ESpellType.SPELL_None, k.eVulnerableToSpell);
    }

    /// <summary>
    /// MucusSpawn1 / BarkSpawn1 (the potion-ingredient jars, bDestroable): Flipendo breaks the jar (gone) and one
    /// ingredient (Limits 1/1) comes out: FlobberwormMucus / WiggentreeBark.
    /// </summary>
    [SkippableTheory]
    [InlineData("MucusSpawn1", "FlobberwormMucus")]
    [InlineData("BarkSpawn1", "WiggentreeBark")]
    public void IngredientJarBreaks(string jar, string ingredient)
    {
        var r = Flipendo(jar);
        Assert.Equal("spellFlipendo", r.LockedSpell);
        Assert.True(r.Target.bDeleteMe, jar + " not gone");
        Assert.Equal(1, r.Spawned.Count(s => s.StartsWith(ingredient + " ")));
    }

    /// <summary>
    /// Adv3DungeonQuest's Ectoblob (hgame.Ectoblob: Ectoplasma defaults, ported in Skurge.cs): Ectoblob4 sits on the
    /// cauldron room's mixer and the generic aimed cast (CastAt) does not lock on it, so the Skurge hit is delivered
    /// directly (HandleSpellSkurge, as the spell's hit does): it shrinks away and sends its Event Mixer1Dispatcher → the
    /// mixers (LoopMover0/4/7-10) start their loops.
    /// </summary>
    [SkippableFact]
    public void Adv3EctoblobStartsTheMixers()
    {
        bool dispatched = false, handled = false;
        var run = H24TransitionTests.Leg("Adv3DungeonQuest", H28AdventureTests.Adv3Travel, 40, 140, null, null, (r, f) =>
        {
            var blob = (Ectoplasma)r.World.FindActor("Ectoblob4");
            if (f == 100) handled = blob.HandleSpellSkurge(null, blob.Location);
            if (r.World.FindActor("Dispatcher0").IsInState("Dispatch")) dispatched = true;
        });
        var b = run.World.FindActor("Ectoblob4");
        _o.WriteLine($"handled {handled} blob {b.GetStateName()} dispatched {dispatched}");
        Assert.True(handled);
        Assert.True(b.IsInState("stateHiding"));
        Assert.True(dispatched, "Mixer1Dispatcher not triggered");
        foreach (var n in new[] { "LoopMover0", "LoopMover4", "LoopMover7", "LoopMover8", "LoopMover9", "LoopMover10" })
            Assert.True(((Mover)run.World.FindActor(n)).KeyNum != 0, n + " not moving");
    }

    /// <summary>The SpiderSpawners' theSpiders structs load from the map (SpiderSpawner5: 2 spiders, group SpiderRoom2,
    /// 0.25 s apart, 2 spells; the defaults elsewhere).</summary>
    [SkippableFact]
    public void SpiderSpawnerParametersLoad()
    {
        var game = TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), "Adv7SlythComRoom", Adv7Travel);
        var s = (SpiderSpawner)w.FindActor("SpiderSpawner5");
        var p = s.theSpiders[0];
        _o.WriteLine($"n={s.numSpiders} small={s.bSmallSpiders} speed={p.NormalSpeed}/{p.attackSpeed} wander={p.canWander} wait={p.waitForTrigger} fwd={p.forwardDistance} group={p.GroupName} rot={p.iRotation} delay={p.nextSpiderDelay} scale={p.drawingScale} jump={p.jumpingDistanceFromHarry} spells={p.numSpellsLargeSpider} dead={p.leaveSmallDeadSpider}");
        Assert.Equal(2, s.numSpiders);
        Assert.True(s.bSmallSpiders);
        Assert.Equal(75f, p.NormalSpeed);
        Assert.Equal(100f, p.attackSpeed);
        Assert.True(p.canWander);
        Assert.Equal(60f, p.forwardDistance);
        Assert.Equal("SpiderRoom2", p.GroupName);
        Assert.Equal(0.25f, p.nextSpiderDelay);
        Assert.Equal(250f, p.jumpingDistanceFromHarry);
        Assert.Equal(2, p.numSpellsLargeSpider);
        Assert.Equal(5f, p.leaveSmallDeadSpider);
        Assert.True(s.IsInState("spiderSpawnerWait"));
    }
}
