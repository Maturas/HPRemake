using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md): strafing + mouse look, casting
/// while moving on the upper-body channel, aim from the shoulder ray, determinism (the scheme travels as an input bit).
/// Each behaviour is checked against the original scheme on the same set-up (the control must show the original rule).
/// </summary>
public class ModernControlsTests
{
    readonly ITestOutputHelper _o;
    public ModernControlsTests(ITestOutputHelper o) { _o = o; }

    const float Dt = 1f / 60f;

    /// <summary>Maps tried in order for an open spot (the first one with a spot is used by every test).</summary>
    static readonly string[] Maps = { "Lev_Tut1", "Lev_Tut3", "Lev2_HogFront", "Lev3_Intro" };
    static string _map;
    static readonly object _mapLock = new object();

    static SimHost Host(int players)
    {
        lock (_mapLock)
        {
            if (_map != null) return Load(players, _map);
            string why = "";
            foreach (var m in Maps)
            {
                var host = Load(players, m);
                try { OpenSpot(host.World, (Harry)host.PawnOf(0)); _map = m; return host; }
                catch (SkipException e) { why += $" {m}: {e.Message};"; }
            }
            throw new SkipException("no open spot in any map:" + why);
        }
    }

    static SimHost Load(int players, string map)
    {
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        var w = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), map);
        w.BeginPlay();
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s));
        StoryEngine.StopCutScenes(w);
        // Test set-up: no trigger may start a cut scene or a level change while Harry runs about.
        foreach (var t in w.AllActors<Triggers>()) t.SetCollision(false, false, false);
        foreach (var cs in w.AllActors<CutScene>()) cs.bCanPlay = false;
        Step(host, default);
        for (int i = 0; i < 5; i++) Step(host, default);
        for (int s = 0; s < players; s++)
            if (host.PawnOf(s) is Harry h && !h.IsInState("PlayerWalking")) h.CutRelease();
        for (int i = 0; i < 5; i++) Step(host, default);
        return host;
    }

    static void Step(SimHost host, DeviceInput p1, DeviceInput p2 = default)
    {
        host.Step(host.Tick, new[] { p1, p2, default });
    }

    static DeviceInput Modern(float fwd = 0f, float strafe = 0f, float mouseX = 0f, float mouseY = 0f, DeviceButtons held = 0, DeviceButtons pressed = 0) =>
        new DeviceInput { aForward = fwd, aStrafe = strafe, MouseX = mouseX, MouseY = mouseY, Buttons = held | DeviceButtons.ModernControls, Pressed = pressed };

    static DeviceInput Original(float fwd = 0f, float strafe = 0f, DeviceButtons held = 0, DeviceButtons pressed = 0) =>
        new DeviceInput { aForward = fwd, aStrafe = strafe, Buttons = held, Pressed = pressed };

    /// <summary>
    /// A path node and a yaw (one of 8) with clear floor-level lines (450 uu ahead, 220 uu behind and to either side, a
    /// floor all along) and nothing to target or bump within 260 uu (players aside). Triggers are switched off by <see cref="Load"/>.
    /// </summary>
    static (Vector At, int Yaw) OpenSpot(World w, Harry h)
    {
        int nodes = 0, lines = 0, floors = 0, busyN = 0;
        foreach (var n in w.AllActors<NavigationPoint>())
        {
            nodes++;
            var p = n.Location;
            bool busy = false;
            foreach (var a in w.Actors)
                if (a != null && a != h && !a.bDeleteMe && a.bCollideActors && (a.bProjTarget || a.bBlockActors) && a.Owner != h && !(a is PlayerPawn) && (a.Location - p).Size() < 260f) { busy = true; break; }
            if (busy) { busyN++; continue; }
            for (int yaw = 0; yaw < 65536; yaw += 8192)
            {
                var fwd = new Rotator(0, yaw, 0).Vector();
                var right = new Rotator(0, yaw + 16384, 0).Vector();
                bool clear = true;
                foreach (var d in new[] { fwd * 450f, fwd * -220f, right * 220f, right * -220f })
                {
                    if (!n.FastTrace(p + d, p) || !n.FastTrace(p + d + new Vector(0f, 0f, -30f), p + new Vector(0f, 0f, -30f))) { clear = false; lines++; break; }
                    // A floor all along the line (no ledge to fall off).
                    for (int k = 1; k <= 6 && clear; k++)
                    {
                        var q = p + d * (k / 6f);
                        if (n.FastTrace(q + new Vector(0f, 0f, -160f), q)) { clear = false; floors++; }
                    }
                    if (!clear) break;
                }
                if (clear) return (p, yaw);
            }
        }
        throw new SkipException($"no open spot ({nodes} nodes: {lines} blocked lines, {floors} no floor, {busyN} busy)");
    }

    static Harry Ready(SimHost host, out Vector at, out int yaw)
    {
        var h = (Harry)host.PawnOf(0);
        (at, yaw) = OpenSpot(host.World, h);
        MagicHarness.Place(host.World, h, at, yaw);
        for (int i = 0; i < 60 && (i < 10 || h.Physics == EPhysics.PHYS_Falling); i++) Step(host, default);
        return h;
    }

    static Vector Fwd(int yaw) => new Rotator(0, yaw, 0).Vector();
    static Vector Right(int yaw) => new Rotator(0, yaw + 16384, 0).Vector();

    // ------------------------------------------------------------------------------------------------ movement

    /// <summary>
    /// Modern: D strafes Harry to his right without turning him. Original control: the same input does nothing on the
    /// ground (HarryPotter.Harry.PlayerWalking.PlayerMove zeroes aStrafe).
    /// </summary>
    [SkippableFact]
    public void StrafeMovesSidewaysWithoutTurning()
    {
        var host = Host(1);
        var h = Ready(host, out var at, out int yaw);
        var start = h.Location;
        for (int i = 0; i < 40; i++) Step(host, Modern(strafe: 1f));
        var moved = h.Location - start;
        float side = Vector.Dot(moved, Right(yaw)), ahead = Vector.Dot(moved, Fwd(yaw));
        _o.WriteLine($"modern strafe at yaw {yaw}: moved {moved} (right {side:0}, ahead {ahead:0}) yaw now {h.Rotation.Yaw} anim {h.AnimSequence} active {h.ModernActive}");
        Assert.True(h.ModernActive);
        Assert.True(side > 60f, "Harry should move to his right");
        Assert.True(Math.Abs(ahead) < 20f);
        Assert.Equal(yaw, h.Rotation.Yaw & 0xffff);
        Assert.Equal("StrafeRight", h.AnimSequence.Text);

        // Back with S keeps facing and plays runback.
        start = h.Location;
        for (int i = 0; i < 40; i++) Step(host, Modern(fwd: -1f));
        float back = Vector.Dot(h.Location - start, Fwd(yaw));
        _o.WriteLine($"modern back: moved {back:0} along the facing, anim {h.AnimSequence}");
        Assert.True(back < -50f);
        Assert.Equal("runback", h.AnimSequence.Text);

        // Original scheme: no strafing on the ground; leaving modern levels the view pitch.
        MagicHarness.Place(host.World, h, at, yaw);
        h.ViewRotation = new Rotator(3000, yaw, 0);
        Step(host, Original());
        Assert.False(h.ModernActive);
        Assert.Equal(0, h.ViewRotation.Pitch);
        start = h.Location;
        for (int i = 0; i < 60; i++) Step(host, Original(strafe: 1f));
        _o.WriteLine($"original strafe: moved {h.Location - start}");
        Assert.True((h.Location - start).Size2D() < 5f);
    }

    /// <summary>Modern: mouse X turns Harry by counts × MouseYawPerCount; mouse Y pitches the view only (clamped).</summary>
    [SkippableFact]
    public void MouseTurnsAndPitchesTheView()
    {
        var host = Host(1);
        var h = Ready(host, out _, out _);
        Step(host, Modern());
        int yaw0 = h.ViewRotation.Yaw;
        Step(host, Modern(mouseX: 100f));
        int dYaw = (short)(ushort)((h.ViewRotation.Yaw - yaw0) & 0xffff);
        _o.WriteLine($"yaw {yaw0} → {h.ViewRotation.Yaw} (Δ {dYaw}); rotation {h.Rotation}");
        Assert.InRange(dYaw, 990, 1000);   // 100 counts × 10, PlayerPawn's MouseSensitivity × FOV scale on top
        Assert.Equal(h.ViewRotation.Yaw & 0xffff, h.Rotation.Yaw & 0xffff);
        Assert.Equal(0, h.Rotation.Pitch);
        for (int i = 0; i < 20; i++) Step(host, Modern(mouseY: 200f));
        _o.WriteLine($"pitch after looking up: {ModernAim.SignedPitch(h.ViewRotation.Pitch)}; rotation pitch {h.Rotation.Pitch}");
        Assert.Equal(ModernAim.MaxPitch, ModernAim.SignedPitch(h.ViewRotation.Pitch));
        Assert.Equal(0, h.Rotation.Pitch);
        for (int i = 0; i < 40; i++) Step(host, Modern(mouseY: -200f));
        Assert.Equal(-ModernAim.MaxPitch, ModernAim.SignedPitch(h.ViewRotation.Pitch));
    }

    // ------------------------------------------------------------------------------------------------ casting

    /// <summary>
    /// Modern: holding the cast button while running keeps Harry running (legs: run loop; upper body: wave, then cast on
    /// the 'harry spine1' channel); the release casts a spell and Harry returns to PlayerWalking. Original control: Harry
    /// stops while aiming (HarryPotter.Harry.playeraiming.PlayerMove) and plays the full-body wave.
    /// </summary>
    [SkippableFact]
    public void CastsWhileRunning()
    {
        var host = Host(1);
        var h = Ready(host, out var at, out int yaw);
        var wand = (baseWand)h.Weapon;
        for (int i = 0; i < 24; i++) Step(host, Modern(fwd: 1f));
        float runSpeed = h.Velocity.Size2D();
        Step(host, Modern(fwd: 1f, held: DeviceButtons.AltFire, pressed: DeviceButtons.AltFire));
        Assert.True(h.IsInState("playeraiming"));
        float minSpeed = float.MaxValue;
        for (int i = 0; i < 20; i++)
        {
            Step(host, Modern(fwd: 1f, held: DeviceButtons.AltFire));
            minSpeed = Math.Min(minSpeed, h.Velocity.Size2D());
        }
        var ch = h.HarryAnimChannel;
        _o.WriteLine($"modern aiming: run speed {runSpeed:0}, min speed while aiming {minSpeed:0}; main anim {h.AnimSequence}; channel {ch.AnimSequence} type {h.HarryAnimType}; reticle hidden {h.rectarget?.bHidden}");
        Assert.True(runSpeed > 150f && minSpeed >= runSpeed * 0.95f, "Harry slowed down or stopped while aiming");
        Assert.Equal("run", h.AnimSequence.Text);
        Assert.Equal("wave", ch.AnimSequence.Text);
        Assert.Equal(EAnimType.AT_Combine, h.HarryAnimType);
        Assert.True(h.rectarget != null && !h.rectarget.bHidden, "K4: the floating charm shows at the aim point");
        var before = wand.LastCastedSpell;
        bool sawCast = false;
        int t = 0;
        for (; t < 120 && h.IsInState("playeraiming"); t++)
        {
            Step(host, Modern(fwd: 1f));
            if (ch.AnimSequence == "cast") sawCast = true;
        }
        _o.WriteLine($"released: {t} ticks to PlayerWalking; spell {wand.LastCastedSpell?.ObjectName} speed {h.Velocity.Size2D():0}; channel {ch.AnimSequence} type {h.HarryAnimType}");
        Assert.True(sawCast);
        Assert.True(h.IsInState("PlayerWalking"));
        Assert.NotNull(wand.LastCastedSpell);
        Assert.NotSame(before, wand.LastCastedSpell);
        Assert.True(ch.AnimSequence.IsNone, "the channel still overrides the upper body");
        Assert.Equal(EAnimType.AT_Replace, h.HarryAnimType);
        Assert.True(h.Velocity.Size2D() > 150f);

        // Original control: the same input stops Harry while he aims.
        MagicHarness.Place(host.World, h, at, yaw);
        for (int i = 0; i < 12; i++) Step(host, Original(fwd: 1f));
        Step(host, Original(fwd: 1f, held: DeviceButtons.AltFire, pressed: DeviceButtons.AltFire));
        for (int i = 0; i < 30; i++) Step(host, Original(fwd: 1f, held: DeviceButtons.AltFire));
        _o.WriteLine($"original aiming: speed {h.Velocity.Size2D():0} anim {h.AnimSequence} channel {ch.AnimSequence}");
        Assert.True(h.Velocity.Size2D() < 5f);
        Assert.Equal("wave", h.AnimSequence.Text);
        for (int i = 0; i < 120 && h.IsInState("playeraiming"); i++) Step(host, Original());
    }

    /// <summary>
    /// Modern: the crosshair ray picks the victim. A non-player Harry (a projectile target) straight down the ray is
    /// locked on and the spell is launched at it; looking 25° away no victim (the original's ±4000-unit auto-target would
    /// still find it), and the aim point is on the ray.
    /// </summary>
    [SkippableFact]
    public void CrosshairRayPicksTheVictim()
    {
        var host = Host(2);
        var w = host.World;
        var h = Ready(host, out var at, out int yaw);
        var h2 = (Harry)host.PawnOf(1);
        h2.PlayerIndex = -1;   // a non-player Harry: a target in single player (FB1113PlayTests control)
        MagicHarness.Place(w, h2, at + Fwd(yaw) * 260f, yaw + 32768);
        for (int i = 0; i < 30; i++) Step(host, Modern());
        // Aim the view from the shoulder pivot at h2's box centre.
        for (int k = 0; k < 3; k++)
        {
            var dir = (h2.GetWorldCollisionBox(true).Center - h.ModernPivot()).Rotation();
            h.ViewRotation = new Rotator(dir.Pitch, dir.Yaw, 0);
            Step(host, Modern());
        }
        Step(host, Modern(held: DeviceButtons.AltFire, pressed: DeviceButtons.AltFire));
        for (int i = 0; i < 10; i++) Step(host, Modern(held: DeviceButtons.AltFire));
        _o.WriteLine($"on target: victim {h.rectarget?.Victim?.ObjectName} aim point {h.rectarget?.ModernAimPoint} h2 {h2.Location}");
        Assert.Same(h2, h.rectarget?.Victim);
        var wand = (baseWand)h.Weapon;
        for (int i = 0; i < 120 && h.IsInState("playeraiming"); i++) Step(host, Modern());
        var spell = wand.LastCastedSpell;
        Assert.NotNull(spell);
        var toH2 = (h2.Location - spell.Location).SafeNormal();
        _o.WriteLine($"spell {spell.ObjectName} target {spell.Target?.ObjectName} velocity dir {spell.Velocity.SafeNormal()} to h2 {toH2}");
        Assert.Same(h2, spell.Target);

        // 25° off: no victim, the reticle sits on the ray.
        for (int i = 0; i < 30; i++) Step(host, Modern());
        h.ViewRotation = new Rotator(0, yaw + 4551, 0);
        Step(host, Modern());
        Step(host, Modern(held: DeviceButtons.AltFire, pressed: DeviceButtons.AltFire));
        for (int i = 0; i < 10; i++) Step(host, Modern(held: DeviceButtons.AltFire));
        var r = h.rectarget;
        Assert.NotNull(r);
        var off = r.ModernAimPoint - h.ModernPivot();
        float lateral = (off - h.ModernAimDir() * Vector.Dot(off, h.ModernAimDir())).Size();
        _o.WriteLine($"off target: victim {r.Victim?.ObjectName}; aim point {r.ModernAimPoint} lateral {lateral:0.0}; ExtendTarget {h.ExtendTarget()?.ObjectName}");
        Assert.Null(r.Victim);
        Assert.True(lateral < 2f);
        for (int i = 0; i < 120 && h.IsInState("playeraiming"); i++) Step(host, Modern());
    }

    // ------------------------------------------------------------------------------------------------ determinism

    /// <summary>
    /// The scheme is an input bit: two worlds fed the same modern frames stay bit-identical, and a snapshot taken mid-run
    /// (aiming, strafing) resumes identically.
    /// </summary>
    [SkippableFact]
    public void ModernInputIsDeterministicAndSnapshots()
    {
        var a = Host(1);
        var b = Host(1);
        Ready(a, out _, out _);
        Ready(b, out _, out _);
        DeviceInput F(int i) => Modern(fwd: (i / 30) % 2 == 0 ? 1f : 0f, strafe: (i / 45) % 3 - 1, mouseX: (i % 7) - 3, mouseY: (i % 5) - 2,
            held: i % 90 < 40 ? DeviceButtons.AltFire : 0, pressed: i % 90 == 0 ? DeviceButtons.AltFire : 0);
        for (int i = 0; i < 200; i++) { Step(a, F(i)); Step(b, F(i)); }
        Assert.Equal(Snapshot.Save(a.World), Snapshot.Save(b.World));
        var mid = Snapshot.Save(a.World);
        for (int i = 200; i < 320; i++) Step(a, F(i));
        var endA = Snapshot.Save(a.World);
        Snapshot.Restore(b.World, mid);
        for (int i = 200; i < 320; i++) Step(b, F(i));
        Assert.Equal(endA, Snapshot.Save(b.World));
        var h = (Harry)a.PawnOf(0);
        _o.WriteLine($"after 320 modern ticks: {h.GetStateName()} at {h.Location} yaw {h.Rotation.Yaw} pitch {ModernAim.SignedPitch(h.ViewRotation.Pitch)}");
    }

    /// <summary>The input bit reaches InputFrame.ExecModernControls; frames without it carry no ExecCustom bits.</summary>
    [Fact]
    public void InputBitMapping()
    {
        var on = InputMapping.ToUE1(new DeviceInput { Buttons = DeviceButtons.ModernControls }, Dt);
        Assert.Equal(InputFrame.ExecModernControls, on.ExecCustom);
        var off = InputMapping.ToUE1(new DeviceInput { aForward = 1f, Buttons = DeviceButtons.AltFire }, Dt);
        Assert.Equal(0u, off.ExecCustom);
        var pivot = ModernAim.Pivot(Vector.Zero, 0);
        Assert.Equal(ModernAim.ShoulderRight, pivot.Y, 3);
        Assert.Equal(ModernAim.PivotHeight, pivot.Z, 3);
    }

    /// <summary>
    /// K2 (owner feedback FB1119, HP2-models option): running, then aiming — the legs (main channel) keep running: while
    /// Harry moves, his main animation is a run loop that advances every tick (no frozen frame while he slides).
    /// </summary>
    [SkippableFact]
    public void K2LegsKeepRunningWhenAimingWhileRunning()
    {
        var host = Host(1);
        var h = Ready(host, out var at, out int yaw);
        int frozen = 0, moving = 0;
        string log = "";
        foreach (var (fwd, strafe) in new[] { (1f, 0f), (1f, 0.7f), (0f, 1f), (-1f, 0f), (0.5f, -1f) })
        {
            MagicHarness.Place(host.World, h, at, yaw);
            for (int i = 0; i < 30; i++) Step(host, Modern(fwd: fwd, strafe: strafe));
            Step(host, Modern(fwd: fwd, strafe: strafe, held: DeviceButtons.AltFire, pressed: DeviceButtons.AltFire));
            float last = h.AnimFrame; string lastSeq = h.AnimSequence.Text;
            for (int i = 0; i < 40; i++)
            {
                Step(host, Modern(fwd: fwd, strafe: strafe, held: DeviceButtons.AltFire));
                bool mv = h.Velocity.Size2D() > 50f;
                if (mv) moving++;
                bool same = h.AnimSequence.Text == lastSeq && Math.Abs(h.AnimFrame - last) < 1e-5f;
                if (mv && same) { frozen++; if (frozen < 20) log += $" [{fwd},{strafe}] t{i} {h.AnimSequence} {h.AnimFrame:0.000} rate {h.AnimRate:0.00} tween {h.TweenRate:0.00} loop {h.bAnimLoop} v {h.Velocity.Size2D():0} {h.GetStateName()};"; }
                last = h.AnimFrame; lastSeq = h.AnimSequence.Text;
            }
            for (int i = 0; i < 120 && h.IsInState("playeraiming"); i++) Step(host, Modern());
            for (int i = 0; i < 30; i++) Step(host, Modern());
        }
        _o.WriteLine($"moving ticks {moving}, frozen while moving {frozen}:{log}");
        Assert.True(moving > 100);
        Assert.Equal(0, frozen);
    }
}
