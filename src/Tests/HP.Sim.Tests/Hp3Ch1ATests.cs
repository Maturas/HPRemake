using System;
using System.Linq;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.12: HP3_Ch1CarpeRetractum from the intro landing to the second block by input (Room A/B: the post, the lever
/// shutter, the Spongify tile, the first pulled block), then the rest of the map
/// (<see cref="Hp3Ch1Tests.Ch1_PlaysFromTheSecondBlockThroughTheFireCrabRooms"/>'s route).
/// </summary>
public class Hp3Ch1ATests
{
    readonly ITestOutputHelper _o;
    public Hp3Ch1ATests(ITestOutputHelper o) { _o = o; }

    internal sealed class Run
    {
        public World w; public SimHost host; public KWHeroController controller; public HPHeroPawn ron; public ITestOutputHelper o;
        public void Follow(int ticks, string goal, params Hp3Autopilot.Waypoint[] waypoints)
        {
            var route = new Hp3Autopilot(w, waypoints);
            for (int i = 0; i < ticks && !route.Done; i++)
            {
                var input = new DeviceInput();
                route.Think(ref input);
                host.Step(host.Tick, new[] { input });
            }
            o.WriteLine(string.Join("\n", route.Log));
            Assert.True(route.Done, $"Ron should {goal} from {ron.Location} on {ron.Base} with {ron.Health} health");
        }
        public void Idle(int ticks, Func<bool> until = null)
        {
            for (int i = 0; i < ticks && (until == null || !until()); i++) host.Step(host.Tick, null);
        }
        public void WaitScenes(float maxSeconds = 60f)
        {
            Idle(10);
            for (int i = 0; i < 60 * maxSeconds && KWCutScene.Playing(w) != null; i++) host.Step(host.Tick, null);
        }
        public Actor Cast(Actor target) => Hp3Ch1Tests.AimAndLock(host, controller, target);
        public string Where => $"Ron {ron.Location} {ron.Physics} on {ron.Base} health {ron.Health} scene {KWCutScene.Playing(w)?.ScriptFileName}";
    }

    internal static Run Start(ITestOutputHelper o)
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        Hp3Ch1Tests.RunIntro(w, host);
        var controller = Hp3Game.GetHeroController(w);
        return new Run { w = w, host = host, controller = controller, ron = Assert.IsType<Ron>(controller.Pawn), o = o };
    }

    /// <summary>The intro landing (Ron where 6010Ch1Intro leaves him) to the second block's landing ((3456, −250, 367)).</summary>
    internal static void IntroToSecondBlock(Run r)
    {
        var w = r.w;
        // The first pit: RetractumTarget19 (landing cr1).
        var firstAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget19"));
        Assert.Same(firstAnchor, r.Cast(firstAnchor));
        r.Idle(240, () => r.ron.Physics == EPhysics.PHYS_Walking && (r.ron.Location - firstAnchor.Location).Size2D() < 90f);
        r.WaitScenes();
        r.o.WriteLine($"after the first pit: {r.Where}");
        // The post: SpellTrigger17 (PostDispatcher) raises Mover5 with RetractumTarget26 (landing cr2).
        var postSwitch = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger17"));
        var post = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover5"));
        var postAnchor = Assert.IsType<RetractumTarget>(w.FindActor("RetractumTarget26"));
        r.o.WriteLine($"post switch locked {r.Cast(postSwitch)?.ObjectName}");
        r.Idle(240, () => post.KeyNum != 0 && !post.bInterpolating);
        r.WaitScenes();
        r.o.WriteLine($"post key {post.KeyNum} anchor active {postAnchor.bActive}: {r.Where}");
        r.o.WriteLine($"post anchor locked {r.Cast(postAnchor)?.ObjectName}");
        r.Idle(300, () => r.ron.Physics == EPhysics.PHYS_Walking && (r.ron.Location - postAnchor.Location).Size2D() < 150f);
        r.WaitScenes();
        r.o.WriteLine($"after the post: {r.Where}");
        // The lever: SpellTrigger11 (shutter03Dis) slides the platform Mover16 and opens the way to the Spongify tile.
        var lever = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger11"));
        var platform = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover16"));
        r.o.WriteLine($"lever locked {r.Cast(lever)?.ObjectName}");
        r.Idle(300, () => platform.KeyNum != 0 && !platform.bInterpolating);
        r.WaitScenes();
        r.o.WriteLine($"platform key {platform.KeyNum} at {platform.Location}: {r.Where}; spells {string.Join(",", r.ron.GetType().GetFields().Where(f => f.Name.StartsWith("b") && f.FieldType == typeof(bool) && f.Name.Contains("Spell")).Select(f => f.Name + "=" + f.GetValue(r.ron)))}");
        // The Spongify tile (SpongifyPad4): spongified, Ron hops on and bounces up to the room above.
        var pad = Assert.IsType<SpongifyPad>(w.FindActor("SpongifyPad4"));
        r.o.WriteLine($"pad locked {r.Cast(pad)?.ObjectName}; pad state {pad.GetStateName()}");
        r.Idle(90);
        r.WaitScenes();
        // The tile bounces on landing (HPCharacter.Landed → Tick): a running jump from ≈245 UU before it.
        r.Follow(600, "bounce off the Spongify tile",
            Hp3Autopilot.P(pad.Location.X, pad.Location.Y - 300f, 10f),
            Hp3Autopilot.P(pad.Location.X, pad.Location.Y - 245f, 8f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(pad.Location.X, pad.Location.Y, 0), Radius = 12f, Name = "hop on the tile",
                DoneWhen = () => pad.bUsed });
        r.Idle(600, () => r.ron.Physics == EPhysics.PHYS_Walking);
        r.WaitScenes();
        r.o.WriteLine($"after the bounce (target {pad.Target?.ObjectName} {pad.Target?.Location}): {r.Where}");
        Assert.True(r.ron.Location.Z > 300f, "the bounce lands Ron on the upper floor");
        // North down the hall to the first block (6025Ch1IntroBlock on the way); Carpe Retractum on SpellTrigger0 pulls
        // Mover10 (crb1) out of the wall.
        r.Follow(600, "walk to the first block",
            Hp3Autopilot.P(3264f, -900f, 14f),
            Hp3Autopilot.P(3264f, -640f, 14f));
        r.WaitScenes();
        var firstBlockSwitch = Assert.IsType<SpellTrigger>(w.FindActor("SpellTrigger0"));
        var firstBlock = Assert.IsAssignableFrom<Mover>(w.FindActor("Mover10"));
        r.o.WriteLine($"first block switch locked {r.Cast(firstBlockSwitch)?.ObjectName}");
        r.Idle(300, () => firstBlock.KeyNum != 0 && !firstBlock.bInterpolating);
        r.WaitScenes();
        r.o.WriteLine($"first block key {firstBlock.KeyNum} at {firstBlock.Location}: {r.Where}");
        Assert.NotEqual(0, firstBlock.KeyNum);
        // Up the block (hall floor ≈110 → block top ≈239 → upper floor ≈366, each a jump and a mount).
        r.Follow(900, "climb the first block to the upper floor",
            Hp3Autopilot.P(3222f, -600f, 12f),
            Hp3Autopilot.P(3222f, -545f, 8f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(3222f, -450f, 0), Radius = 15f, Name = "stand on the first block",
                Until = () => r.ron.Physics == EPhysics.PHYS_Walking && r.ron.Base == firstBlock && !r.ron.IsMounting() },
            Hp3Autopilot.P(3222f, -440f, 8f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(3222f, -320f, 0), Radius = 20f, Name = "climb to the upper floor",
                Until = () => r.ron.Physics == EPhysics.PHYS_Walking && r.ron.Location.Z > 330f && !r.ron.IsMounting() },
            Hp3Autopilot.P(3456f, -250f, 10f));
        r.WaitScenes();
        r.o.WriteLine($"second block landing: {r.Where}");
    }

    [SkippableFact]
    public void Ch1A_IntroToTheSecondBlockByInput()
    {
        var r = Start(_o);
        _o.WriteLine($"start: {r.Where}");
        IntroToSecondBlock(r);
        Assert.InRange((r.ron.Location - new Vector(3456f, -250f, 367.5f)).Size2D(), 0f, 30f);
    }

    /// <summary>
    /// H3.12: the whole Carpe Retractum challenge by input — the A map from its intro (all six shields) to its exit,
    /// the found shields carried over the level change (ChallengeStarManager.SaveFound/RestoreFound, as Hp3Simulation's
    /// travel), then the B map to the win, the bean bonus round and the Inside Hub door (no staging).
    /// </summary>
    [SkippableFact]
    public void Ch1_PlaysAThenBByInputToTheStory() => PlayCh1Whole();

    /// <summary>The test's play; returns the B map's world at its end (H3.28: <see cref="Hp3LongRouteTests"/>).</summary>
    internal World PlayCh1Whole()
    {
        var r = Start(_o);
        IntroToSecondBlock(r);
        Hp3Ch1Tests.PlayFromTheSecondBlock(r.w, r.host, _o);
        var m = Hp3Game.ChallengeStarManagerOf(r.w);
        for (int n = 1; n <= 6; n++) Assert.True(m.HasChallengeStarBeenFound($"CRS{n:00}"), $"CRS{n:00} collected by input");
        string travel = Hp3Game.PendingTravel(r.w);
        Assert.StartsWith("HP3_Ch1CarpeRetractumB", travel, StringComparison.OrdinalIgnoreCase);
        string carried = m.SaveFound();
        _o.WriteLine($"A done: travel {travel}, shields carried '{carried}'");
        var b = Hp3Ch1BTests.Start(_o, carried);
        Assert.Equal(6, Hp3Game.ChallengeStarManagerOf(b.w).NumFound());
        Hp3Ch1BTests.PlayWholeMap(b);
        return b.w;
    }
}
