using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H2.6 Diffindo and Horklumps (golden h2_4 hub_gnome; docs/specs/hp2-hubs-traces.md §2, H2.6.md).</summary>
public class H26SpellTests
{
    readonly ITestOutputHelper _o;
    public H26SpellTests(ITestOutputHelper o) { _o = o; }

    static readonly Dictionary<string, object> GroundsTravel = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Entryhall_hub" };

    /// <summary>
    /// Golden hub_gnome 900–1400: Grounds_hub from Entryhall_hub (GSTATE030, frame 40), Diffindo given (debug console,
    /// 700), Harry teleported into the courtyard at 900 (-704,1150, yaw 16384) — next to Horklumps6, which puffs a
    /// PoisonCloud at once (905) and again every 2 s or more while he stays within 200 uu (1086, 1208, 1330; the gaps come
    /// from Sleep(Rand(2)) and the Attack anim, so they follow the random stream). LeftMouse 950 → locked on
    /// DiffindoVines3 (Diffindo) 950; release 1060 → cast 1065; the spell hits the vines in the frame it is cast (they
    /// enclose Harry's wand) → stateHitByDiffindo (impact sound) 1065 → after the map's fDiffindoTimer the explosion
    /// particles and the cut sound, Event, destroyed 1095. The clouds are too far to hurt Harry here (Health stays 100).
    /// The recording's small mouse aim is replaced by pointing the camera at the vines while aiming.
    /// </summary>
    [SkippableFact]
    public void DiffindoCutsTheVinesAndHorklumpsPuffs()
    {
        var game = TestData.RequireHP2();
        var gold = H23WillowTests.Events("h2_4", "hub_gnome", "spawn").Where(e => e.cls == "PoisonCloud" && e.f < 1400).Select(e => e.f).ToList();
        Actor vines = null;
        HP.Game.HP2.Engine.ParticleFX cutEffect = null;
        int lockF = -1, castF = -1, hitF = -1, goneF = -1;
        var clouds = new List<int>();
        var seen = new HashSet<Actor>();
        int health = -1;
        var r = H24TransitionTests.Leg("Grounds_hub", GroundsTravel, 40, 1400, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [700] = run => ((harry)run.Host.PawnOf(0)).AddToSpellBook(typeof(spellDiffindo)),
            [900] = run =>
            {
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, -704f, 1150f, 45f, 16384);
                h.Cam.rCurrRotation.Yaw = 16384; h.Cam.rDestRotation.Yaw = 16384;
            },
        }, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            vines ??= run.World.FindActor("DiffindoVines3");
            if (lockF < 0 && h.SpellCursor?.aCurrentTarget == vines && vines != null) lockF = f;
            if (castF < 0 && (h.Weapon as baseWand)?.LastCastedSpell is spellDiffindo) castF = f;   // the spell hits and is gone in its first tick
            if (hitF < 0 && vines is HDiffindo obstacle && obstacle.GetStateName() == "stateHitByDiffindo")
            {
                hitF = f;
                cutEffect = obstacle.fxCut;
                Assert.True(cutEffect?.bEmit);
            }
            if (goneF < 0 && vines != null && vines.bDeleteMe)
            {
                goneF = f;
                Assert.False(cutEffect?.bEmit);
            }
            foreach (var c in run.World.AllActors<PoisonCloud>()) if (seen.Add(c)) clouds.Add(f);
            health = h.GetHealthCount();
            if (vines != null && !vines.bDeleteMe && f >= 949 && f < 1060)
            {
                var d = (vines.Location - h.Cam.Location).Rotation(); int cy = h.Cam.rCurrRotation.Yaw; d.Yaw = cy + (short)(d.Yaw - cy); h.Cam.rDestRotation = d;
            }
        }, f => new List<DeviceInput> { new DeviceInput {
            Buttons = f >= 950 && f < 1060 ? DeviceButtons.AltFire : 0, Pressed = f == 950 ? DeviceButtons.AltFire : 0 } });
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("Diffindo") || k.Key.Contains("Horklump") || k.Key.Contains("Poison") || k.Key.Contains("harry")).Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        _o.WriteLine($"lock {lockF} (950), cast {castF} (1065), hit {hitF} (1065), destroyed {goneF} (1095); clouds {string.Join(",", clouds)} ({string.Join(",", gold)}); health {health}");
        Assert.Equal(950, lockF);
        Assert.Equal(1065, castF);
        Assert.Equal(1065, hitF);
        Assert.Equal(1095, goneF);
        Assert.True(cutEffect?.bDeleteMe);
        // The first cloud: Horklumps6's loop wakes within a second of the teleport (Sleep(Rand(2))): 905 recorded.
        Assert.InRange(clouds.First(), 901, 961);
        // Every later cloud at least 2 s after the previous (waitTime > 2), at most 2 s + Sleep(1) + Attack later (the
        // recording: 181, 122, 122 frames).
        // ±1: the clouds' Sleep(Rand(2)) draws follow the shared random stream, which harry.PlayIncantationEmoteSound's
        // Rand(3) at the cast (L30, as the original) shifts; the schedule itself is checked below.
        Assert.InRange(clouds.Count, gold.Count - 1, gold.Count + 1);
        foreach (var (a, b) in clouds.Zip(clouds.Skip(1))) Assert.InRange(b - a, 121, 121 + 60 + 60);
        Assert.Equal(100, health);
    }
}
