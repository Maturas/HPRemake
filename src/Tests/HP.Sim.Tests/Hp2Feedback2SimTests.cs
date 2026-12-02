using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Owner feedback L11–L28 (H2.md, second round, 2026-11-14), the simulation side.</summary>
public class Hp2Feedback2SimTests
{
    readonly ITestOutputHelper _o;
    public Hp2Feedback2SimTests(ITestOutputHelper o) { _o = o; }

    static readonly Dictionary<string, object> Ch1Travel = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Grandstaircase_hub" };

    sealed class CastResult
    {
        public Actor Target;
        public Vector Start;
        public readonly List<string> Spells = new();
        public string LockedSpell, GestureTexture;
        public bool GestureShown;
    }

    /// <summary>
    /// Ch1Rictusempra after the arrival scene: Harry placed (dx, dy) from <paramref name="target"/> facing it, the camera
    /// pointed at it (stands in for the mouse, as H25CreatureTests), LeftMouse 2900–2950; records the spells cast, the
    /// wand's spell at lock-on and the gesture sprite.
    /// </summary>
    CastResult CastAt(string target, float dx, float dy, int yaw, int last = 3200)
    {
        var res = new CastResult();
        H24TransitionTests.Leg("Ch1Rictusempra", Ch1Travel, 40, last, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [2850] = run =>
            {
                var h = (harry)run.Host.PawnOf(0);
                h.AddToSpellBook(typeof(spellRictusempra));
                res.Target = run.World.Actors.First(a => a != null && a.ObjectName == target);
                res.Start = res.Target.Location;
                H23WillowTests.Teleport(h, res.Target.Location.X + dx, res.Target.Location.Y + dy, res.Target.Location.Z + 40f, yaw);
            },
        }, (run, f) =>
        {
            foreach (var a in run.World.Actors)
                if (a is baseSpell s && !res.Spells.Any(x => x.StartsWith(s.ObjectName + " ")))
                    res.Spells.Add($"{s.ObjectName} {s.GetType().Name} f={f}");
            if (res.Target == null) return;
            var h = (harry)run.Host.PawnOf(0);
            var t = res.Target;
            if (f >= 2899 && f < 2950)
            {
                var d = (t.Location - h.Cam.Location).Rotation();
                int cy = h.Cam.rCurrRotation.Yaw;
                d.Yaw = cy + (short)(d.Yaw - cy);
                h.Cam.rDestRotation = d;
            }
            var cur = h.SpellCursor;
            if (cur?.aCurrentTarget == t && res.LockedSpell == null)
            {
                res.LockedSpell = (h.Weapon as baseWand)?.CurrentSpell?.Name;
                res.GestureTexture = cur.SpellGesture?.Texture.Path;
            }
            if (cur?.aCurrentTarget == t && cur.SpellGesture != null && !cur.SpellGesture.bHidden) res.GestureShown = true;
        }, f => new List<DeviceInput> { new DeviceInput {
            Buttons = (f >= 2900 && f < 2950) ? DeviceButtons.AltFire : 0,
            Pressed = f == 2900 ? DeviceButtons.AltFire : 0 } });
        foreach (var s in res.Spells) _o.WriteLine(s);
        _o.WriteLine($"locked {res.LockedSpell} gesture {res.GestureTexture} shown {res.GestureShown} moved {res.Target.Location - res.Start} state {res.Target.GetStateName()}");
        return res;
    }

    /// <summary>
    /// L24: the Flipendo push blocks (Engine.GridMover, MoveIncrement 320 in Ch1Rictusempra) move away from Harry along the
    /// dominant axis when Flipendo hits them (before: HP2 had no GridMover class, the blocks were plain Movers).
    /// </summary>
    [SkippableFact]
    public void L24FlipendoPushesTheGridMover()
    {
        var r = CastAt("GridMover1", 0f, 190f, 49152);
        Assert.IsType<HP.Game.HP2.Engine.GridMover>(r.Target);
        Assert.Equal("spellFlipendo", r.LockedSpell);
        Assert.Contains(r.Spells, s => s.Contains(" spellFlipendo "));
        var moved = r.Target.Location - r.Start;
        // GridMover1 sits in a groove running along -Y (BSP walls at its ±X and +Y sides); pushed from +Y it slides until the
        // groove's end stops it (272 of the 320 uu; a blocked interpolation ends the move: GridMover.Tick → DoneMoving).
        Assert.Equal(0f, moved.X, 1f);
        Assert.InRange(moved.Y, -321f, -250f);
        Assert.Equal("BumpMove", r.Target.GetStateName().ToString());
    }

    /// <summary>
    /// L17 (modern controls on HP2): with the modern bit the mouse turns the standard camera at once (10 rotator units per
    /// count, no lag) and Harry faces the view yaw; the pitch is clamped to ±ModernAim.MaxPitch; the flags say Active.
    /// </summary>
    [SkippableFact]
    public void L17ModernMouseTurnsCameraAndHarry()
    {
        int yaw0 = 0, yaw1 = 0, harryYaw = -1, pitch = 0;
        bool active = false;
        H24TransitionTests.Leg("Ch1Rictusempra", Ch1Travel, 40, 2911, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            if (f == 2899) yaw0 = h.Cam.rCurrRotation.Yaw;
            if (f == 2911) { yaw1 = h.Cam.rCurrRotation.Yaw; harryYaw = h.Rotation.Yaw; pitch = ModernAim.SignedPitch(h.Cam.rCurrRotation.Pitch); active = h.ModernActive; }
        }, f => new List<DeviceInput> { new DeviceInput {
            MouseX = f >= 2900 && f <= 2909 ? 50f : 0f,
            MouseY = f >= 2900 && f <= 2909 ? 400f : 0f,
            Buttons = DeviceButtons.ModernControls } });
        _o.WriteLine($"yaw {yaw0} -> {yaw1}, harry {harryYaw}, pitch {pitch}");
        Assert.True(active);
        Assert.InRange((yaw1 - yaw0) & 0xffff, 4900, 5100);   // 10 frames × 50 counts × 10
        Assert.InRange(((harryYaw - yaw1) & 0xffff) is var d && d > 32768 ? 65536 - d : d, 0, 600);
        Assert.Equal(ModernAim.MaxPitch, pitch);
    }

    /// <summary>L27: a local co-op partner (no mouse) turns its own camera with the turn keys / right stick.</summary>
    [SkippableFact]
    public void L27PartnerTurnsItsCameraWithTheStick()
    {
        int yaw0 = 0, yaw1 = 0, p1a = 0, p1b = 0;
        H23WillowTests.Willow(2400, players: 2, each: (run, f) =>
        {
            var h2 = (harry)run.Host.PawnOf(1);
            var h1 = (harry)run.Host.PawnOf(0);
            if (f == 2300) { yaw0 = h2.Cam.rCurrRotation.Yaw; p1a = h1.Cam.rCurrRotation.Yaw; }
            if (f == 2400) { yaw1 = h2.Cam.rCurrRotation.Yaw; p1b = h1.Cam.rCurrRotation.Yaw; }
        }, input: f => new List<DeviceInput> { new DeviceInput(), new DeviceInput { aTurn = f > 2300 && f <= 2330 ? 1f : 0f } });
        _o.WriteLine($"partner yaw {yaw0} -> {yaw1}; player 1 {p1a} -> {p1b}");
        Assert.NotEqual(yaw0, yaw1);
        Assert.Equal(p1a, p1b);
    }

    /// <summary>
    /// L23 + L17: an upright fire crab is locked with Rictusempra (the wand's spell) and the cursor's sign shows the
    /// Rictusempra wet texture (hgame.SpellCursor.TurnOnSpellGestureFX); the cast is spellRictusempra.
    /// </summary>
    [SkippableFact]
    public void L23CrabGetsRictusempraAndTheSign()
    {
        var r = CastAt("firecrabSmall0", 0f, 250f, 49152);
        Assert.Equal("spellRictusempra", r.LockedSpell);
        Assert.Equal("SpellShapes.SpellFX.RictusWet1", r.GestureTexture);
        Assert.True(r.GestureShown, "the gesture sprite is shown while locked on");
        Assert.Contains(r.Spells, s => s.Contains(" spellRictusempra "));
        Assert.DoesNotContain(r.Spells, s => s.Contains(" spellFlipendo "));
    }
}
