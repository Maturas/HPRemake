using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Collision;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content5: HP3_Ch2Draconifors (the transfiguration challenge, GState060 from 6180TransIntro) — Hermione's Lapifors
/// part: a cast at a LapiforsStatue turns her into the rabbit (LapiforPawn, HPHeroController.PlayerHopping), the rabbit
/// hops, jumps and digs (dirt mounds, grass walls); cut scenes hand control back to Hermione.
/// </summary>
public class Hp3Ch2Tests
{
    readonly ITestOutputHelper _o;
    public Hp3Ch2Tests(ITestOutputHelper o) { _o = o; }

    internal static Hp3InsideHubTests.Run Start(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_Ch2Draconifors", "GSTATE060");

    /// <summary>
    /// A local guest casts Lapifors at the first statue. FB1210 C11 (co-op, not the original): the caster controls the
    /// rabbit (before: the leading player's controller took it) and leads while it lives; the leader's own hero stays
    /// his and visible; when the rabbit is given back the caster plays his hero again and the leader leads again.
    /// </summary>
    [SkippableFact]
    public void LocalGuestCanCastAtTheFirstLapiforsStatue()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_Ch2Draconifors", "GSTATE060", players: 3);
        r.controller = Hp3Game.GetHeroController(r.w);
        var leadController = r.controller;
        int guestSlot = r.controller.PlayerIndex == 2 ? 1 : 2;
        var guest = Assert.IsAssignableFrom<KWHeroController>(r.host.ControllerOf(guestSlot));
        var caster = Assert.IsAssignableFrom<HPHeroPawn>(guest.Pawn);
        var statue = Assert.IsType<LapiforsStatue>(r.w.FindActor("LapiforsStatue1"));
        Hp3InsideHubTests.NavWalk(r, statue, 60 * 60, "reach the first Lapifors statue",
            () => r.Hero != null && (r.Hero.Location - statue.Location).Size2D() < 150f && KWCutScene.Playing(r.w) == null);
        var leadHero = Assert.IsAssignableFrom<HPHeroPawn>(r.Hero);
        var away = r.Hero.Location - statue.Location;
        var stand = r.Hero.Location + new Vector(away.X, away.Y, 0).SafeNormal() * 45f;
        Assert.True(r.w.FarMoveActor(caster, stand, false, false));
        Assert.Same(statue, Hp3Ch1Tests.AimAndLock(r.host, guest, statue));
        r.Step(null);
        r.Idle(60 * 4, () => guest.Pawn is LapiforPawn);

        Assert.IsType<LapiforsSpell>(caster.Wand.LastCastedSpell);
        var rabbit = Assert.IsType<LapiforPawn>(guest.Pawn);
        r.WaitScenes();
        _o.WriteLine($"slot {guestSlot} ({caster.GetType().Name}) cast Lapifors and controls the rabbit; slot {leadController.PlayerIndex} keeps {leadController.Pawn?.GetType().Name}");
        Assert.Same(rabbit, guest.Pawn);
        Assert.Same(leadHero, leadController.Pawn);
        Assert.Same(rabbit, r.w.Level.PlayerHeroActor);
        Assert.Same(caster, rabbit.aSavedActor);
        Assert.Equal("PlayerHopping", guest.GetStateName().ToString());
        Assert.False(leadHero.bHidden);
        int other = Enumerable.Range(0, 3).Single(slot => slot != guestSlot && slot != leadController.PlayerIndex);
        Assert.False(Assert.IsAssignableFrom<HPHeroPawn>(r.host.PlayerPawnOf(other)).bHidden);

        // The guest's own input hops the rabbit; the leader's input still moves his hero.
        var r0 = rabbit.Location;
        var l0 = leadHero.Location;
        var input = new DeviceInput[3];
        input[guestSlot] = new DeviceInput { aForward = 1f };
        input[leadController.PlayerIndex] = new DeviceInput { aStrafe = 1f };
        for (int i = 0; i < 60; i++) r.Step(input);
        _o.WriteLine($"rabbit moved {(rabbit.Location - r0).Size2D():0.0}, leader moved {(leadHero.Location - l0).Size2D():0.0}");
        Assert.True((rabbit.Location - r0).Size2D() > 20f);
        Assert.True((leadHero.Location - l0).Size2D() > 20f);

        // Given back: the caster plays his hero again, the leader leads again.
        rabbit.OnEvent("EndCreaturePossessNoFade");
        r.Idle(5);
        Assert.Same(caster, guest.Pawn);
        Assert.Same(leadHero, leadController.Pawn);
        Assert.Same(leadHero, r.w.Level.PlayerHeroActor);
        Assert.True(leadHero.bIsMainPlayer);
        Assert.False(caster.bIsMainPlayer);
    }

    /// <summary>Casts at <paramref name="target"/> by input: the camera turned onto it, fire held until the cast leaves
    /// (the cursor locks it), released.</summary>
    internal static void CastAt(Hp3InsideHubTests.Run r, Actor target, int holdTicks = 60)
    {
        var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, target);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} locked {locked?.ObjectName} aiming at {target.ObjectName}");
        Hp3InsideHubTests.HoldAim(r, target, holdTicks);
        r.Step(null);
    }

    /// <summary>Probe (HP_PROBE=1): every gameplay actor of PROBE_MAP (default HP3_Ch2Draconifors) in GState060 with its tag,
    /// events and links, sorted by X. Output: work\logs\sim\hp3_ch2_layout_{map}.txt.</summary>
    [SkippableFact]
    public void Layout()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch2Draconifors";
        HP.Game.HP3.Unported.Reset();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.Ue2GameStateOption = "GSTATE060";
        w.BeginPlay();
        var lines = new List<string>();
        foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState && !(a is NavigationPoint) && !a.GetType().Name.Contains("Light") && !a.GetType().Name.Contains("StaticMesh")
                     && !(a is HP.Game.HP3.Engine.Emitter) && (a.GetType().Namespace != "HP.Sim.Engine" || a is Mover || a is Trigger || a is Keypoint)).OrderBy(a => a.Location.X))
        {
            string extra = a switch
            {
                ChangeLevelTrigger cl => $" -> {cl.NewMapName}",
                LapiforDirtMound m => $" dug-> {m.EventToSendWhenDug}",
                CreatureStatue s => $" start {s.EventToSendOnStartCreaturePossess} end {s.EventToSendOnEndCreaturePossess}",
                CutSceneTrigger c => $" file {c.Event}",
                Mover mv => $" state {mv.GetStateName()} keys {mv.NumKeys}",
                Trigger t => $" ttype {t.TriggerType} initial {t.InitialState} state {t.GetStateName()}",
                _ => "",
            };
            lines.Add($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight}{extra}");
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, $"hp3_ch2_layout_{map}.txt"), lines);
    }

    /// <summary>Probe (HP_PROBE=1, PROBE_NAMES=comma list): every actor of PROBE_MAP (GState060 or not) with a Name/string
    /// field equal to one of the names (case-insensitive), with that field. Output: work\logs\sim\hp3_ch2_wiring.txt.</summary>
    [SkippableFact]
    public void Wiring()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch2Draconifors";
        var names = (Environment.GetEnvironmentVariable("PROBE_NAMES") ?? "fountaincovers,Dlapplat1,Dlapplat2").Split(',').Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        HP.Game.HP3.Unported.Reset();
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.Ue2GameStateOption = "GSTATE060";
        w.BeginPlay();
        var lines = new List<string>();
        foreach (var a in w.Actors.Where(a => a != null))
        {
            for (var t = a.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    object v;
                    try { v = f.GetValue(a); } catch { continue; }
                    IEnumerable<object> vals = v is System.Collections.IEnumerable e && !(v is string) ? e.Cast<object>() : new[] { v };
                    foreach (var x in vals)
                        if (x != null && (x is string || x.GetType().Name == "Name") && names.Contains(x.ToString().ToLowerInvariant()))
                            lines.Add($"{a.GetType().Name} {a.ObjectName} gs {a.bInCurrentGameState} {t.Name}.{f.Name}={x} tag {a.Tag} event {a.Event} at {a.Location}{(a is Mover m ? $" keys {m.NumKeys} state {m.GetStateName()} keynum {m.KeyNum}" : "")}");
                }
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "hp3_ch2_wiring.txt"), lines);
    }

    static int Wrap(int a) { a &= 65535; return a >= 32768 ? a - 65536 : a; }

    /// <summary>
    /// Hops the rabbit by input to each point in turn (within <paramref name="radius"/>, 2D): the camera is turned toward
    /// the point (the rabbit turns to the camera's yaw), forward is held once the camera faces within ~20°; jump when
    /// <paramref name="jumpAt"/> says so. Stops when <paramref name="until"/> holds.
    /// </summary>
    internal static void Hop(Hp3InsideHubTests.Run r, int ticks, Func<bool> until, float radius, params Vector[] points) => HopCore(r, ticks, until, radius, 0, points);

    /// <summary>As <see cref="Hop"/>, jumping (a running hop) every <c>45</c> ticks while going forward: up steps and ledges.</summary>
    internal static void HopUp(Hp3InsideHubTests.Run r, int ticks, Func<bool> until, float radius, params Vector[] points) => HopCore(r, ticks, until, radius, 45, points);

    static void HopCore(Hp3InsideHubTests.Run r, int ticks, Func<bool> until, float radius, int jumpEvery, Vector[] points)
    {
        int k = 0, stuck = 0;
        Vector last = r.Hero?.Location ?? default;
        for (int t = 0; t < ticks && !until(); t++)
        {
            var hero = r.Hero;
            if (hero == null || KWCutScene.Playing(r.w)?.bInCutScene == true && !(hero is LapiforPawn)) { r.Step(null); continue; }
            while (k < points.Length && (points[k] - hero.Location).Size2D() < radius) k++;
            if (k >= points.Length) { r.Step(null); continue; }
            var to = points[k] - hero.Location;
            int yaw = to.Rotation().Yaw;
            int camDiff = Wrap(yaw - r.controller.rCameraRot().Yaw);
            var input = new DeviceInput { aTurn = Math.Clamp(camDiff / 2500f, -1f, 1f) };
            if (Math.Abs(camDiff) < 3500) input.aForward = 1f;
            if (jumpEvery > 0 && input.aForward > 0f && t % jumpEvery == jumpEvery - 1) { input.Buttons = DeviceButtons.Jump; input.Pressed = DeviceButtons.Jump; }
            if (t % 30 == 0)
            {
                stuck = (hero.Location - last).Size() < 8f && input.aForward > 0f ? stuck + 1 : 0;
                last = hero.Location;
                if (stuck >= 3) { input.Buttons = DeviceButtons.Jump; input.Pressed = DeviceButtons.Jump; stuck = 0; }
            }
            r.Step(new[] { input });
        }
    }

    /// <summary>
    /// One leg of a rabbit climb: hop toward <paramref name="to"/>; with <paramref name="jumpWithin"/> &gt; 0, one running
    /// jump when the rabbit is within that 2D distance of the point (walking, the camera facing it); then hop on until within
    /// <paramref name="radius"/> and walking. Returns whether it got there (and, with <paramref name="minZ"/>, at least that high).
    /// </summary>
    internal static bool Verbose;
    internal static bool HopJump(Hp3InsideHubTests.Run r, Vector to, float jumpWithin, float radius = 12f, int ticks = 60 * 6, float minZ = float.NegativeInfinity)
    {
        bool jumped = jumpWithin <= 0f;
        int settled = 0, wedged = 0;
        var wedgeAt = default(Vector);
        for (int t = 0; t < ticks; t++)
        {
            var hero = r.Hero;
            if (hero == null || KWCutScene.Playing(r.w)?.bInCutScene == true && !(hero is LapiforPawn)) { r.Step(null); continue; }
            var d = to - hero.Location;
            float dist = d.Size2D();
            if (dist < radius && hero.Physics == EPhysics.PHYS_Walking && hero.Location.Z >= minZ) { if (++settled > 3) break; r.Step(null); continue; }
            // hp3content7: a rabbit wedged on a ledge's corner while falling (no movement for 20 ticks) backs off a little.
            if (hero.Physics == EPhysics.PHYS_Falling) { if ((hero.Location - wedgeAt).Size2D() < 4f) wedged++; else { wedged = 0; wedgeAt = hero.Location; } }
            else wedged = 0;
            if (wedged > 20) { for (int b = 0; b < 12; b++) r.Step(new[] { new DeviceInput { aForward = -1f } }); wedged = 0; continue; }
            settled = 0;
            int camDiff = Wrap(d.Rotation().Yaw - r.controller.rCameraRot().Yaw);
            var input = new DeviceInput { aTurn = Math.Clamp(camDiff / 2500f, -1f, 1f) };
            if (Math.Abs(camDiff) < 3500 && (dist > radius * 0.5f)) input.aForward = 1f;
            if (!jumped && dist < jumpWithin && hero.Physics == EPhysics.PHYS_Walking && input.aForward > 0f)
            { input.Buttons = DeviceButtons.Jump; input.Pressed = DeviceButtons.Jump; jumped = true; if (Verbose) r.o.WriteLine($"     jump at {hero.Location} dist {dist:0} v {hero.Velocity}"); }
            r.Step(new[] { input });
            if (Verbose && t % 20 == 0) r.o.WriteLine($"     t{t} {hero.Location} v {hero.Velocity} {hero.Physics} {hero.GetStateName()} cam {camDiff}");
        }
        var h = r.Hero;
        return h != null && (to - h.Location).Size2D() < radius && h.Physics == EPhysics.PHYS_Walking && h.Location.Z >= minZ;
    }

    /// <summary>Presses fire once (the rabbit digs or eats what is in front of it).</summary>
    internal static void Press(Hp3InsideHubTests.Run r, DeviceButtons b)
    {
        r.Step(new[] { new DeviceInput { Buttons = b, Pressed = b } });
        r.Step(null);
    }

    /// <summary>Hermione walks to the Lapifors statue and casts at it; the rabbit takes over (PlayerHopping).</summary>
    internal static LapiforPawn BecomeRabbit(Hp3InsideHubTests.Run r, string statueName, float within = 180f)
    {
        var statue = Assert.IsType<LapiforsStatue>(r.w.FindActor(statueName));
        Hp3InsideHubTests.NavWalk(r, statue, 60 * 60, $"walk to {statueName}", () => r.Hero != null && (r.Hero.Location - statue.Location).Size2D() < within && KWCutScene.Playing(r.w) == null);
        for (int tries = 0; tries < 3 && !(r.Hero is LapiforPawn); tries++)
        {
            CastAt(r, statue);
            r.Idle(60 * 3, () => r.Hero is LapiforPawn);
        }
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {statueName}: {r.Where}; ctrl {r.controller.GetStateName()}; statue hidden {statue.bHidden}");
        var rabbit = Assert.IsType<LapiforPawn>(r.Hero);
        Assert.Equal("PlayerHopping", r.controller.GetStateName().ToString());
        Assert.True(statue.bHidden, "the statue hides while the rabbit is out");
        return rabbit;
    }

    /// <summary>The rabbit hops to the dirt mound, faces it and digs (fire) until the mound is dug.</summary>
    internal static void Dig(Hp3InsideHubTests.Run r, string moundName, params Vector[] approach)
    {
        var mound = Assert.IsType<LapiforDirtMound>(r.w.FindActor(moundName));
        var rabbit = Assert.IsType<LapiforPawn>(r.Hero);
        var pts = approach.Concat(new[] { mound.Location }).ToArray();
        for (int tries = 0; tries < 4 && mound.IsInState("StateIdle"); tries++)
        {
            Hop(r, 60 * 40, () => mound.CanDigMe(rabbit) && rabbit.Physics == EPhysics.PHYS_Walking, 30f, pts);
            pts = new[] { mound.Location };
            Press(r, DeviceButtons.Fire);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} dig {moundName}: {r.Where} dist {(rabbit.Location - mound.Location).Size2D():0} rabbit {rabbit.GetStateName()} mound {mound.GetStateName()}");
        }
        Assert.False(mound.IsInState("StateIdle"), $"{moundName} is being dug");
        r.Idle(60 * 3, () => mound.IsInState("stateDug"));
        Assert.True(mound.IsInState("stateDug"), $"{moundName} dug");
    }

    /// <summary>The rabbit hops up to the grass wall (approaching along the points), and eats it.</summary>
    internal static void EatGrass(Hp3InsideHubTests.Run r, string grassName, params Vector[] approach)
    {
        var grass = Assert.IsType<LapiforGrassWall>(r.w.FindActor(grassName));
        var rabbit = Assert.IsType<LapiforPawn>(r.Hero);
        var pts = approach.Concat(new[] { grass.Location }).ToArray();
        for (int tries = 0; tries < 4 && !grass.bDeleteMe && grass.IsInState("StateIdle"); tries++)
        {
            Hop(r, 60 * 30, () => grass.CanDigMe(rabbit) && rabbit.Physics == EPhysics.PHYS_Walking, 20f, pts);
            pts = new[] { grass.Location };
            Press(r, DeviceButtons.Fire);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} eat {grassName}: {r.Where} rot {rabbit.Rotation.Yaw} cam {r.controller.rCameraRot().Yaw} to grass {(grass.Location - rabbit.Location).Rotation().Yaw} grass rot {grass.Rotation.Yaw} grass {grass.GetStateName()}");
        }
        r.Idle(60 * 3, () => grass.bDeleteMe);
        Assert.True(grass.bDeleteMe, $"{grassName} eaten");
    }

    /// <summary>Walks the hero by input through the points (no scene playing), asserting the last is reached.</summary>
    internal static void Walk(Hp3InsideHubTests.Run r, int ticks, string goal, params Hp3Autopilot.Waypoint[] pts)
    {
        var route = new Hp3Autopilot(r.w, pts);
        for (int i = 0; i < ticks && !route.Done; i++)
        {
            if (KWCutScene.Playing(r.w) != null || r.Hero == null) { r.Step(null); continue; }
            var input = new DeviceInput();
            route.Think(ref input);
            r.Step(new[] { input });
        }
        foreach (var l in route.Log) r.o.WriteLine(l);
        Assert.True(route.Done, $"Hermione should {goal}: {r.Where}");
    }

    /// <summary>After a dug mound turns on the trigger in its hole, the rabbit hops out a little and back in (a rabbit
    /// already inside the trigger's cylinder when it turns on does not touch it) until <paramref name="scene"/> plays;
    /// the scene hands control back to Hermione.</summary>
    internal static void HopIntoTheHole(Hp3InsideHubTests.Run r, string moundName, Vector outside, string scene)
    {
        var at = r.w.FindActor(moundName).Location;
        Hop(r, 60 * 5, () => false, 20f, outside);
        Hop(r, 60 * 15, () => r.Played(scene), 4f, at);
        Assert.True(r.Played(scene), $"{scene} after digging {moundName}: {r.Where}");
        r.WaitScenes();
        r.Idle(60 * 2, () => r.Hero is Hermione);
        r.WaitScenes();
        Assert.IsType<Hermione>(r.Hero);
        Assert.Equal("PlayerWalking", r.controller.GetStateName().ToString());
    }

    /// <summary>Lapifors part A: the first statue, the grass hole (6502SP2ChewGrass), the tunnel (6502SP2RabbitSwitch),
    /// the mound (QCDracon_DoorDig: back to Hermione), LapCongrats (the door to part B opens).</summary>
    internal static void SectionA(Hp3InsideHubTests.Run r)
    {
        var rabbit = BecomeRabbit(r, "LapiforsStatue1");
        Assert.True(r.Played("LapiforDirections"), "McGonagall's rabbit directions");
        // Her directions end with Rabbitalldone: the grass lesson's trigger at the hole (touched) is enabled.
        r.Idle(60 * 40, () => KWCutScene.Playing(r.w) == null);
        EatGrass(r, "LapiforGrassWall3", new Vector(-3285f, 1380f, -190f), new Vector(-3285f, 1495f, -190f));
        Assert.True(r.Played("6502SP2ChewGrass"), "the grass lesson at the hole");
        Hop(r, 60 * 40, () => r.Hero != null && (r.Hero.Location - new Vector(-2900f, 1330f, -200f)).Size2D() < 40f, 24f,
            new Vector(-3285f, 1600f, -200f), new Vector(-3280f, 1730f, -200f), new Vector(-2960f, 1730f, -200f), new Vector(-2960f, 1450f, -200f), new Vector(-2900f, 1330f, -200f));
        Assert.True(r.Played("6502SP2RabbitSwitch"), "out of the tunnel: the mound lesson");
        Dig(r, "LapiforDirtMound6");
        HopIntoTheHole(r, "LapiforDirtMound6", new Vector(-2900f, 1330f, -200f), "QCDracon_DoorDig");
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after A: {r.Where} ctrl {r.controller.GetStateName()}; scenes {string.Join(", ", r.Scenes)}");
        Assert.True(rabbit.bDeleteMe, "the rabbit is gone");
        Assert.True(r.Played("LapCongrats"));
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover1")).KeyNum);   // Bdoor open
    }

    /// <summary>Part B: Hermione walks through Bdoor past the first star (DLS01) and Bdoor2 to the second statue's room.</summary>
    internal static void SectionB(Hp3InsideHubTests.Run r)
    {
        var mgr = Hp3Game.ChallengeStarManagerOf(r.w);
        Walk(r, 60 * 40, "walk to the second statue", Hp3Autopilot.P(-3290f, 1100f, 30f), Hp3Autopilot.P(-3280f, 950f, 30f), Hp3Autopilot.P(-3285f, 700f, 30f),
            Hp3Autopilot.P(-3288f, 380f, 20f), Hp3Autopilot.P(-3280f, 250f, 20f), Hp3Autopilot.P(-3280f, 120f, 20f), Hp3Autopilot.P(-3285f, -80f, 30f),
            Hp3Autopilot.P(-3285f, -400f, 30f), Hp3Autopilot.P(-3280f, -500f, 20f));
        Assert.True(r.w.FindActor("ChallengeStar4") == null || r.w.FindActor("ChallengeStar4").bDeleteMe, "the first star (DLS01) picked up on the way");
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after B: {r.Where}; stars {Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound()}");
    }

    /// <summary>Part C: the second statue's rabbit runs the long way round (west, south, east), eats the grass under the
    /// mound room, digs the mound: 1stStarReverttoHermione (the platform with the second star rises, Cport opens).</summary>
    internal static void SectionC(Hp3InsideHubTests.Run r)
    {
        BecomeRabbit(r, "LapiforsStatue0", 260f);
        Hop(r, 60 * 60, () => r.Hero != null && (r.Hero.Location - new Vector(-2910f, -900f, 0f)).Size2D() < 40f, 30f,
            new Vector(-3280f, -450f, 0f), new Vector(-3280f, -390f, 0f), new Vector(-3600f, -390f, 0f), new Vector(-3600f, -1064f, 0f), new Vector(-2930f, -1064f, 0f), new Vector(-2910f, -900f, 0f));
        EatGrass(r, "LapiforGrassWall8", new Vector(-2909f, -760f, 0f), new Vector(-2909f, -640f, 0f));
        Dig(r, "LapiforDirtMound7", new Vector(-2902f, -560f, 0f), new Vector(-2905f, -470f, 0f));
        HopIntoTheHole(r, "LapiforDirtMound7", new Vector(-2905f, -470f, 0f), "1stStarReverttoHermione");
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after C: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover48")).KeyNum);   // Clapplat raised
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover16")).KeyNum);   // Cport open
    }

    /// <summary>Floor heights (a down trace from <paramref name="fromZ"/> per cell, the pawn's extent): letter = (z − base)/16
    /// from 'a'; '#' = solid at the top. Output work\logs\sim\{file}.</summary>
    internal static void HeightMap(Pawn p, float[] box, float fromZ, float baseZ, string file)
    {
        var ext = new Vector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        var lines = new List<string> { $"heights box {string.Join(",", box)} from {fromZ} base {baseZ}; letter = (z-base)/16 from a" };
        for (float y = box[1]; y <= box[3]; y += box[4])
        {
            var sb = new System.Text.StringBuilder($"{y,6} ");
            for (float x = box[0]; x <= box[2]; x += box[4])
            {
                p.XLevel.SingleLineCheck(out var down, p, new Vector(x, y, fromZ - 2000f), new Vector(x, y, fromZ), TraceFlags.World, ext);
                if (down.Time <= 0.0001f) { sb.Append('#'); continue; }
                if (down.Time >= 1f) { sb.Append('.'); continue; }
                int d = (int)MathF.Floor((down.Location.Z - baseZ) / 16f);
                sb.Append(d < 0 ? '-' : d > 25 ? '+' : (char)('a' + d));
            }
            lines.Add(sb.ToString());
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, file), lines);
    }

    /// <summary>A vertical cross-section of the world (probe): '#' where a 4-uu box starts in solid, from <paramref name="a"/>
    /// to <paramref name="b"/> (2D, <paramref name="step"/>), z from <paramref name="zTop"/> down to <paramref name="zBottom"/>.</summary>
    internal static void Section(Actor p, Vector a, Vector b, float step, float zTop, float zBottom, string file)
    {
        var lines = new List<string> { $"section {a} -> {b} step {step}; rows z from {zTop} down by {step}" };
        int n = (int)((b - a).Size2D() / step) + 1;
        var dir = (b - a) / MathF.Max((b - a).Size2D(), 1f);
        for (float z = zTop; z >= zBottom; z -= step)
        {
            var sb = new System.Text.StringBuilder($"{z,6} ");
            for (int i = 0; i < n; i++)
            {
                var pt = new Vector(a.X + dir.X * step * i, a.Y + dir.Y * step * i, z);
                p.XLevel.SingleLineCheck(out var down, p, pt - new Vector(0f, 0f, step), pt, TraceFlags.World, new Vector(0.5f, 0.5f, 0.5f));
                p.XLevel.SingleLineCheck(out var side, p, pt + new Vector(dir.X * step, dir.Y * step, 0f), pt, TraceFlags.World, new Vector(0.5f, 0.5f, 0.5f));
                sb.Append(down.Time < 1f ? (side.Time < 1f ? '#' : '_') : side.Time < 1f ? '|' : '.');
            }
            lines.Add(sb.ToString());
        }
        string d = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.File.WriteAllLines(System.IO.Path.Combine(d, file), lines);
    }

    /// <summary>Probe (HP_PROBE=1): the Draconifors part's wiring (x from −1000 to 1500): spell triggers with their
    /// vulnerable class, dispatchers' out-events, counters, cut-scene triggers, perches, pickups.</summary>
    [SkippableFact]
    public void DracLayout()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        HP.Game.HP3.Unported.Reset();
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch2Draconifors";
        float x0 = float.Parse(Environment.GetEnvironmentVariable("PROBE_X0") ?? "-1000", System.Globalization.CultureInfo.InvariantCulture);
        float x1 = float.Parse(Environment.GetEnvironmentVariable("PROBE_X1") ?? "1500", System.Globalization.CultureInfo.InvariantCulture);
        var w = HP.Game.HP3.Hp3Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map);
        w.Ue2GameStateOption = "GSTATE060";
        w.BeginPlay();
        var lines = new List<string>();
        foreach (var a in w.Actors.Where(a => a != null && a.bInCurrentGameState && a.Location.X > x0 && a.Location.X < x1
                     && (a is HP.Sim.Engine.Triggers || a is Mover || a is Keypoint || a is DraconisForsFirePowerup || a is CreatureStatue || a is ChallengeStar || a is Pawn || a is HP.Game.HP3.Engine.Pickup)).OrderBy(a => a.Location.X))
        {
            string extra = a switch
            {
                HP.Game.HP3.kwGame.Dispatcher d => " out " + string.Join(",", d.OutEvents.Where(e => !e.IsNone)) + " delays " + string.Join(",", d.OutDelays.Take(8)),
                HP.Game.HP3.GamePlay.Counter c => $" num {c.NumToCount}",
                Trigger t => $" vuln {t.vulnerableToClass?.Name} ttype {t.TriggerType} state {t.GetStateName()} once {t.bTriggerOnceOnly}",
                Mover m => $" keys {m.NumKeys} state {m.GetStateName()}",
                _ => "",
            };
            lines.Add($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight}{extra}");
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, map == "HP3_Ch2Draconifors" ? "hp3_ch2_draclayout.txt" : $"hp3_ch2_draclayout_{map}.txt"), lines);
    }

    /// <summary>
    /// Flies the Draconifors bird by input toward <paramref name="target"/>: the camera turned toward it (the bird turns
    /// with the camera), the flap (jump) held while the predicted height is below the target's, forward held/backward to
    /// brake near it (<paramref name="brake"/>: within that 2D distance the down-arrow slows it to MinFlySpeed2d).
    /// </summary>
    internal static bool FlyLog;
    internal static void FlyTo(Hp3InsideHubTests.Run r, Vector target, int ticks, Func<bool> until, float brake = 0f, float lead = 0.35f, float dropWithin = 0f)
    {
        for (int t = 0; t < ticks && !until(); t++)
        {
            var hc = r.controller;
            var p = hc.Pawn;
            var din = new DeviceInput();
            if (p is AviforPawn && KWCutScene.Playing(r.w) == null && hc.Camera != null)
            {
                var to = target - p.Location;
                int want = to.Rotation().Yaw;
                int err = Wrap(want - hc.Camera.Rotation.Yaw);
                din.aTurn = Math.Clamp(err / 2500f, -1f, 1f);
                // The Draconifors flaps per press (exec WingFlap): a press every 8 ticks while below the target.
                // dropWithin: over the perch, no more flaps (the bird drops onto it).
                if ((p.Location.Z + p.Velocity.Z * lead < target.Z && to.Size2D() >= dropWithin || p.Physics == EPhysics.PHYS_Walking && to.Size2D() > 60f) && t % 8 == 0) { din.Buttons |= DeviceButtons.Jump; din.Pressed |= DeviceButtons.Jump; }
                if (brake > 0f && to.Size2D() < brake) din.aForward = -1f;
                if (FlyLog && t % 15 == 0) r.o.WriteLine($"     fly t{t} {p.Location} v {p.Velocity} {p.Physics} to {target} d2 {to.Size2D():0} fwd {din.aForward} flap {din.Pressed}");
            }
            r.Step(new[] { din });
        }
    }

    /// <summary>
    /// Part E (the Draconifors lesson) by input from 6504SP2DracIntro: Hermione casts Draconifors at the dragon statue
    /// across the pit (the bird takes over: PlayerFlapping; 6504SP2DracDirections, MoreDracDirections), the bird flies up
    /// through the fire pickup above the statue (one flame), to the perch and lands (the down arrow brakes it), turns to
    /// the torch and breathes fire (DraconisForsFireSpell on the beak touches the torch's SpellTrigger: Dispatcher15 →
    /// QCDracon_BridgeTorch, the bridge lowers; the scene ends the spell: Hermione back at the pit's edge); Hermione crosses
    /// the bridge past the star DLS04 to the E door (it opens).
    /// </summary>
    internal static void SectionE(Hp3InsideHubTests.Run r)
    {
        Walk(r, 60 * 20, "reach the Draconifors intro", Hp3Autopilot.P(-870f, -388f, 10f));
        r.Idle(60 * 2);
        r.WaitScenes(120f);
        Assert.True(r.Played("6504SP2DracIntro"), "the Draconifors lesson");
        var statue = Assert.IsType<DraconisForsStatue>(r.w.FindActor("DraconisforsStatue1"));
        Walk(r, 60 * 20, "walk to the pit's edge before the dragon statue", Hp3Autopilot.P(-700f, -384f, 20f), Hp3Autopilot.P(-650f, -384f, 10f));
        for (int tries = 0; tries < 3 && !(r.Hero is AviforPawn); tries++)
        {
            CastAt(r, statue);
            r.Idle(60 * 2, () => r.Hero is AviforPawn);
        }
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        Assert.True(statue.bHidden, "the statue hides while the bird is out");
        r.WaitScenes(120f);
        Assert.True(r.Played("6504SP2DracDirections") && r.Played("MoreDracDirections"), "McGonagall's dragon directions");
        Assert.Equal("PlayerFlapping", r.controller.GetStateName().ToString());
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} bird: {r.Where} state {bird.GetStateName()} ctrl {r.controller.GetStateName()}");
        var pickup = r.w.FindActor("DraconisForsFirePowerup2");
        FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 15, () => bird.FlameAmmo > 0);
        Assert.Equal(1, bird.FlameAmmo);
        Assert.False(((DraconisForsFirePowerup)pickup).CanBeGrabbed(), "the pickup rests after being taken");
        var perch = r.w.FindActor("DraconisforsPerch4");
        FlyTo(r, perch.Location + new Vector(0f, 0f, 30f), 60 * 25, () => bird.Physics == EPhysics.PHYS_Walking && (bird.Location - perch.Location).Size2D() < 120f, 300f);
        // Over the perch (its volume slows the bird to 50 uu/s): no input until it settles.
        r.Idle(60 * 5, () => bird.Physics == EPhysics.PHYS_Walking);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} perch: {r.Where} state {bird.GetStateName()}");
        Assert.Equal(EPhysics.PHYS_Walking, bird.Physics);
        var torch = r.w.FindActor("SpellTrigger29");
        for (int i = 0; i < 90; i++)
        {
            int err = Wrap((torch.Location - bird.Location).Rotation().Yaw - r.controller.Camera.Rotation.Yaw);
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(err / 2500f, -1f, 1f) } });
        }
        Press(r, DeviceButtons.Fire);
        Assert.Equal(0, bird.FlameAmmo);
        r.Idle(60 * 3, () => r.Played("QCDracon_BridgeTorch"));
        Assert.True(r.Played("QCDracon_BridgeTorch"), $"the flame lights the torch: {r.Where}");
        r.WaitScenes(60f);
        r.Idle(60 * 2, () => r.Hero is Hermione);
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover4")).KeyNum);   // Ebridge lowered (Dispatcher15's second out-event)
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after E: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        Assert.IsType<Hermione>(r.Hero);
        Assert.True(bird.bDeleteMe, "the bird is gone");
        Assert.False(statue.bHidden, "the statue shows itself again");
        // Over the lowered bridge (round the statue in its middle), past the star DLS04, to the E door (Trigger41 → Edoor).
        int stars = Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound() ?? 0;
        Walk(r, 60 * 40, "cross the bridge to the E door", Hp3Autopilot.P(-400f, -384f, 20f), Hp3Autopilot.P(-230f, -432f, 16f), Hp3Autopilot.P(-40f, -432f, 16f),
            Hp3Autopilot.P(200f, -384f, 20f), Hp3Autopilot.P(493f, -385f, 20f), Hp3Autopilot.P(752f, -384f, 20f), Hp3Autopilot.P(900f, -384f, 20f));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} E door: {r.Where}; stars {Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound()}");
        Assert.Equal(stars + 1, Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound() ?? 0);   // DLS04
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover14")).KeyNum);   // Edoor open
    }

    /// <summary>The rabbit hops the legs in turn (<see cref="HopJump"/>: x, y, the least height it must reach there, the
    /// running jump's distance or 0), asserting each.</summary>
    internal static void Climb(Hp3InsideHubTests.Run r, string what, params (float x, float y, float minZ, float jump)[] legs)
    {
        // hp3content7: a missed leg (the rabbit's hops land differently when the run's timing shifts) is tried again from
        // the previous leg's point, as a player would.
        for (int i = 0; i < legs.Length; i++)
        {
            var (x, y, minZ, jump) = legs[i];
            bool ok = HopJump(r, new Vector(x, y, 0f), jump, 24f, 60 * 6, minZ);
            for (int retry = 0; retry < 3 && !ok && i > 0; retry++)
            {
                int back = Math.Max(0, i - 1 - retry);   // further back on each retry: the earlier legs again
                r.o.WriteLine($"     retry leg ({x},{y}) from ({legs[back].x},{legs[back].y}): {r.Where}");
                HopJump(r, new Vector(legs[back].x, legs[back].y, 0f), 0f, 24f, 60 * 4, float.NegativeInfinity);
                for (int k = back + 1; k < i; k++) HopJump(r, new Vector(legs[k].x, legs[k].y, 0f), legs[k].jump, 24f, 60 * 6, legs[k].minZ);
                ok = HopJump(r, new Vector(x, y, 0f), jump, 24f, 60 * 6, minZ);
            }
            Assert.True(ok, $"the rabbit should {what}: leg ({x},{y}) above {minZ} (jump {jump}): {r.Where}");
        }
    }

    /// <summary>
    /// Part D: Hermione walks through Cport and the C door to the third statue; its rabbit eats the grass into the fountain
    /// garden, eats the grass in the hedge's rabbit hole (LapiforGrassWall4), climbs the grass ramp (StaticMeshActor766
    /// plats.grassramp) and jumps up onto the west ledge, digs LapiforDirtMound4 on its pressure plate (Drabbitdig1:
    /// QCDracon_WellOpen, the fountain covers swing open, Dlapplat1); back through the hedge to the rabbit well
    /// (ExteriorArch.RabbitWell), up its steps and into the open well; down the tunnel (the jellybean trail: the chamber
    /// under the well, west, south, east and up) to the rabbit hole on the raised terrace, along it to LapiforDirtMound11
    /// (Drabbitdig2: QCDracon_PortStar ends the spell; Dportdis: Dport opens, Dstarmover lowers the star DLS03);
    /// Hermione walks through Dport past DLS03 toward the D door.
    /// </summary>
    internal static void SectionD(Hp3InsideHubTests.Run r)
    {
        // hp3content7: a running jump under the star DLS02 floating over the C plate (Clapplat): it is taken in the air.
        Walk(r, 60 * 30, "walk through Cport to the C door", Hp3Autopilot.P(-3280f, -384f, 30f), Hp3Autopilot.P(-3040f, -384f, 16f), Hp3Autopilot.P(-2975f, -384f, 10f, jump: true),
            Hp3Autopilot.P(-2860f, -384f, 24f), Hp3Autopilot.P(-2641f, -384f, 30f), Hp3Autopilot.P(-2560f, -384f, 30f));
        Assert.True(Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound("DLS02"), $"DLS02 taken in the jump: {r.Where}");
        r.Idle(60);
        Walk(r, 60 * 30, "walk to the third statue", Hp3Autopilot.P(-2200f, -384f, 30f), Hp3Autopilot.P(-1848f, -330f, 30f), Hp3Autopilot.P(-1848f, -240f, 20f));
        BecomeRabbit(r, "LapiforsStatue5", 260f);
        EatGrass(r, "LapiforGrassWall109", new Vector(-1859f, -420f, 0f), new Vector(-1859f, -560f, 0f));
        Hop(r, 60 * 3, () => false, 10f, new Vector(-1859f, -660f, 0f));
        Hop(r, 60 * 15, () => false, 24f, new Vector(-1800f, -850f, 0f), new Vector(-2050f, -1000f, 0f), new Vector(-2100f, -1250f, 0f), new Vector(-2043f, -1360f, 0f));
        EatGrass(r, "LapiforGrassWall4", new Vector(-2060f, -1250f, 0f));
        Climb(r, "go through the hedge and up the grass ramp to the west ledge", (-2126f, -1266f, -215f, 0f), (-2186f, -1284f, -215f, 0f), (-2215f, -1290f, -215f, 0f),
            (-2233f, -1220f, -215f, 0f), (-2269f, -1162f, -205f, 0f), (-2322f, -1109f, -175f, 0f), (-2383f, -1084f, -145f, 0f), (-2378f, -1016f, -95f, 60f),
            (-2425f, -1005f, -95f, 0f), (-2500f, -995f, -110f, 0f));
        Dig(r, "LapiforDirtMound4");
        var m4 = r.w.FindActor("LapiforDirtMound4");
        Hop(r, 60 * 5, () => false, 20f, new Vector(-2500f, -995f, 0f));
        Hop(r, 60 * 15, () => r.Played("QCDracon_WellOpen"), 4f, m4.Location);
        Assert.True(r.Played("QCDracon_WellOpen"), $"QCDracon_WellOpen after digging LapiforDirtMound4: {r.Where}");
        r.WaitScenes();
        Assert.IsType<LapiforPawn>(r.Hero);
        Assert.All(r.w.Actors.OfType<Mover>().Where(m => m.Tag == "fountaincovers"), m => Assert.Equal(1, m.KeyNum));
        Climb(r, "go back through the hedge to the well's steps", (-2425f, -1005f, -95f, 0f), (-2383f, -1084f, -150f, 0f), (-2269f, -1162f, -215f, 0f), (-2233f, -1220f, -215f, 0f),
            (-2215f, -1290f, -215f, 0f), (-2186f, -1284f, -215f, 0f), (-2126f, -1266f, -215f, 0f), (-2080f, -1300f, -215f, 0f), (-2043f, -1360f, -215f, 0f), (-2010f, -1380f, -215f, 0f),
            (-1950f, -1450f, -215f, 0f), (-1856f, -1500f, -215f, 0f), (-1856f, -1445f, -200f, 0f), (-1856f, -1405f, -182f, 0f));
        // A running jump over the rim into the open well.
        HopJump(r, new Vector(-1856f, -1320f, 0f), 200f, 40f, 60 * 6);
        Assert.True(r.Hero.Location.Z < -220f, $"the rabbit should drop into the well: {r.Where}");
        Climb(r, "follow the tunnel up to the terrace", (-1985f, -1427f, -420f, 0f), (-2034f, -1473f, -420f, 0f), (-2093f, -1529f, -420f, 0f), (-2164f, -1591f, -420f, 0f),
            (-2092f, -1673f, -350f, 75f), (-2036f, -1702f, -345f, 0f), (-1976f, -1724f, -330f, 0f), (-1876f, -1743f, -285f, 90f), (-1791f, -1733f, -235f, 0f),
            (-1712f, -1728f, -195f, 0f), (-1644f, -1720f, -160f, 0f), (-1579f, -1704f, -135f, 0f), (-1522f, -1681f, -115f, 0f), (-1472f, -1636f, -100f, 0f),
            (-1510f, -1562f, -75f, 30f), (-1518f, -1513f, -75f, 0f), (-1533f, -1463f, -75f, 0f), (-1519f, -1238f, -75f, 0f), (-1473f, -1151f, -75f, 0f),
            (-1407f, -1090f, -75f, 0f), (-1314f, -1050f, -75f, 0f), (-1220f, -1010f, -85f, 0f));
        Dig(r, "LapiforDirtMound11");
        HopIntoTheHole(r, "LapiforDirtMound11", new Vector(-1220f, -1010f, 0f), "QCDracon_PortStar");
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after D: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover55")).KeyNum);   // Dport open
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover19")).KeyNum);   // Dstarmover lowered the star DLS03
        int stars = Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound() ?? 0;
        Walk(r, 60 * 30, "walk through Dport past the star DLS03", Hp3Autopilot.P(-1848f, -384f, 30f), Hp3Autopilot.P(-1400f, -384f, 30f), Hp3Autopilot.P(-1164f, -384f, 20f), Hp3Autopilot.P(-1000f, -384f, 30f));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} D door: {r.Where}; stars {Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound()}");
        Assert.Equal(stars + 1, Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound() ?? 0);   // DLS03
    }

    /// <summary>The Draconifors bird flies (<see cref="FlyTo"/>) to the perch, settles, turns to the torch and breathes fire.</summary>
    internal static void PerchAndLight(Hp3InsideHubTests.Run r, AviforPawn bird, string perchName, string torchName, float brake, float dropWithin = 0f)
    {
        var perch = r.w.FindActor(perchName);
        FlyTo(r, perch.Location + new Vector(0f, 0f, 30f), 60 * 25, () => bird.Physics == EPhysics.PHYS_Walking && (bird.Location - perch.Location).Size2D() < 120f, brake, 0.35f, dropWithin);
        r.Idle(60 * 5, () => bird.Physics == EPhysics.PHYS_Walking);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {perchName}: {r.Where} state {bird.GetStateName()}");
        Assert.Equal(EPhysics.PHYS_Walking, bird.Physics);
        var torch = r.w.FindActor(torchName);
        for (int i = 0; i < 90; i++)
        {
            int err = Wrap((torch.Location - bird.Location).Rotation().Yaw - r.controller.Camera.Rotation.Yaw);
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(err / 2500f, -1f, 1f) } });
        }
        int ammo = bird.FlameAmmo;
        Press(r, DeviceButtons.Fire);
        Assert.Equal(ammo - 1, bird.FlameAmmo);
    }

    /// <summary>
    /// Part F: Hermione walks onto the rotating L bridge's arm (south over the pit) and casts Draconifors through the
    /// doorway at the dragon statue in the south room (DraconisForsStatue0); the bird flies low through the doorway, up
    /// through the fire pickup above the pit (DraconisForsFirePowerup4), north to the perch (DraconisforsPerch13) and lights
    /// the torch (SpellTrigger10: Dispatcher18 → QCDracon_BridgeDragon ends the spell, FLplat turns: the arm Hermione
    /// stands on swings east over the pit); Hermione walks past the star DLS05 through the F door (Trigger44), casts
    /// Depulso at the plate (SpellTrigger1: FFrictaplate, the FFspongyplate cover slides off the pad) and Spongify at the
    /// pad (SpongifyPad4), jumps onto it and is launched up to the ledge; the FF door opens (Trigger47).
    /// </summary>
    internal static void SectionF(Hp3InsideHubTests.Run r)
    {
        Walk(r, 60 * 20, "walk onto the bridge arm's south end", Hp3Autopilot.P(1340f, -384f, 20f), Hp3Autopilot.P(1340f, -600f, 20f), Hp3Autopilot.P(1340f, -760f, 16f));
        var statue = Assert.IsType<DraconisForsStatue>(r.w.FindActor("DraconisForsStatue0"));
        for (int tries = 0; tries < 3 && !(r.Hero is AviforPawn); tries++)
        {
            CastAt(r, statue);
            r.Idle(60 * 2, () => r.Hero is AviforPawn);
        }
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        r.WaitScenes(60f);
        foreach (var p in new[] { new Vector(1348f, -1080f, -120f), new Vector(1348f, -840f, -120f) })
        {
            FlyTo(r, p, 60 * 10, () => (bird.Location - p).Size2D() < 50f, 200f);
            Assert.True((bird.Location - p).Size2D() < 50f, $"the bird should fly through the doorway: {r.Where}");
        }
        var pickup = r.w.FindActor("DraconisForsFirePowerup4");
        FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 25, () => bird.FlameAmmo > 0);
        Assert.Equal(1, bird.FlameAmmo);
        var mid = new Vector(1344f, -150f, 10f);
        FlyTo(r, mid, 60 * 10, () => (bird.Location - mid).Size2D() < 60f);
        PerchAndLight(r, bird, "DraconisforsPerch13", "SpellTrigger10", 200f);
        r.Idle(60 * 3, () => r.Played("QCDracon_BridgeDragon"));
        Assert.True(r.Played("QCDracon_BridgeDragon"), $"the flame lights the torch: {r.Where}");
        r.WaitScenes(60f);
        r.Idle(60 * 2, () => r.Hero is Hermione);
        Assert.IsType<Hermione>(r.Hero);
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover2")).KeyNum);   // FLplat turned
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after the bridge: {r.Where}");
        int stars = Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound() ?? 0;
        Walk(r, 60 * 20, "walk past DLS05 to the F door", Hp3Autopilot.P(1817f, -387f, 20f), Hp3Autopilot.P(1905f, -384f, 20f));
        r.Idle(60);
        Assert.Equal(stars + 1, Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound() ?? 0);   // DLS05
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover15")).KeyNum);   // Fdoor open
        Walk(r, 60 * 20, "walk into the spongify room", Hp3Autopilot.P(2100f, -384f, 20f), Hp3Autopilot.P(2300f, -384f, 20f));
        CastAt(r, r.w.FindActor("SpellTrigger1"));
        r.Idle(60 * 3);
        Assert.Equal(2, ((Mover)r.w.FindActor("Mover57")).KeyNum);   // the pad's cover slid off
        var pad = Assert.IsType<SpongifyPad>(r.w.FindActor("SpongifyPad4"));
        CastAt(r, pad);
        r.Idle(60 * 2);
        Assert.Equal("stateEnabled", pad.GetStateName().ToString());
        var hero = r.Hero;
        for (int i = 0; i < 60 * 8 && hero.Location.Z < 0f; i++)
        {
            var din = new DeviceInput();
            var to = pad.Location - hero.Location;
            int err = Wrap(to.Rotation().Yaw - r.controller.rCameraRot().Yaw);
            din.aTurn = Math.Clamp(err / 2500f, -1f, 1f);
            if (Math.Abs(err) < 3000 && to.Size2D() > 8f && hero.Physics == EPhysics.PHYS_Walking) din.aForward = 1f;
            // On the pad: a jump (a hero landing on an enabled pad is launched toward its target).
            if (to.Size2D() < 24f && hero.Physics == EPhysics.PHYS_Walking && i % 20 == 0) { din.Buttons = DeviceButtons.Jump; din.Pressed = DeviceButtons.Jump; }
            r.Step(new[] { din });
        }
        r.Idle(60 * 3, () => hero.Physics == EPhysics.PHYS_Walking);
        Assert.True(hero.Location.Z > 50f, $"the pad should launch Hermione up to the ledge: {r.Where}");
        Walk(r, 60 * 20, "walk to the FF door", Hp3Autopilot.P(2752f, -384f, 20f), Hp3Autopilot.P(2900f, -384f, 20f));
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover22")).KeyNum);   // FFdoor open
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after F: {r.Where}; stars {Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound()}");
    }

    /// <summary>The bird flies through the waypoints (each within 48 uu, or <paramref name="until"/>).</summary>
    internal static void FlyThrough(Hp3InsideHubTests.Run r, AviforPawn bird, IEnumerable<Vector> pts, Func<bool> until = null)
    {
        foreach (var wp in pts)
        {
            var w2 = wp;
            FlyTo(r, w2, 60 * 6, () => (bird.Location - w2).Size() < 48f || until != null && until(), 120f);
        }
    }

    static readonly float[] HammerHall = { 3400f, -1500f, 100f, 4800f, -200f, 1100f };

    /// <summary>
    /// Part G (map A's last part) up to the hammers: Hermione walks to the statue turntable and casts Lapifors at its
    /// rabbit statue (LapiforsStatue2); the rabbit eats the grass under the south wall (LapiforGrassWall7), hops round the
    /// field's raised bed to the grass in the tunnel mouth (LapiforGrassWall9) and digs LapiforDirtMound5 (Grabbitdig:
    /// QCDracon_LaptoDrac ends the spell; Gdracport opens; EVRR turns the turntable a quarter: the dragon statue to the
    /// front). Hermione casts Draconifors at DraconisforsStatue2; the bird flies through the port and the tunnel behind it
    /// (the jellybean trail) up into the hammer hall, takes the fire (DraconisForsFirePowerup0), and lights the three
    /// torches from their perches (SpellTrigger8/11/4: Ghammerdis1-3 — QCDracon_Hammer1, the hammers swing, the blocks
    /// Gblock1-3 slide out, EVcounter; Ghammercounter after the third: HammerReverttoHermione ends the spell). The bird's
    /// legs between the waypoints the test names are planned with <see cref="FlightPath"/> (free-space search).
    /// </summary>
    internal static void SectionG(Hp3InsideHubTests.Run r)
    {
        Walk(r, 60 * 20, "walk to the turntable", Hp3Autopilot.P(3100f, -400f, 20f), Hp3Autopilot.P(3330f, -416f, 16f));
        BecomeRabbit(r, "LapiforsStatue2", 200f);
        r.WaitScenes(60f);
        Climb(r, "hop to the grass hole under the south wall", (3300f, -500f, 30f, 0f), (3180f, -1000f, 30f, 0f), (3180f, -1100f, 30f, 0f));
        EatGrass(r, "LapiforGrassWall7", new Vector(3180f, -1130f, 0f));
        Climb(r, "hop round the field's raised bed", (3180f, -1290f, 30f, 0f), (3100f, -1450f, 30f, 0f), (3150f, -1700f, 30f, 0f), (3600f, -1710f, 30f, 0f), (3618f, -1580f, 30f, 0f));
        EatGrass(r, "LapiforGrassWall9", new Vector(3618f, -1540f, 0f));
        Climb(r, "hop through the tunnel to mound 5", (3620f, -1440f, 0f, 0f), (3624f, -1370f, 0f, 0f));
        Dig(r, "LapiforDirtMound5");
        HopIntoTheHole(r, "LapiforDirtMound5", new Vector(3624f, -1370f, 0f), "QCDracon_LaptoDrac");
        Assert.Equal(1, ((Mover)r.w.FindActor("Mover13")).KeyNum);   // Gdracport open
        r.Idle(60 * 4);
        Assert.All(r.w.Actors.OfType<HP.Game.HP3.kwGame.ElevatorMover>().Where(e => e.Tag.ToString().StartsWith("EV")), e => Assert.Equal(1, e.KeyNum));   // a quarter turn
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after the rabbit: {r.Where}; dragon statue at {r.w.FindActor("DraconisforsStatue2").Location}");
        var statue = Assert.IsType<DraconisForsStatue>(r.w.FindActor("DraconisforsStatue2"));
        for (int tries = 0; tries < 3 && !(r.Hero is AviforPawn); tries++)
        {
            CastAt(r, statue);
            r.Idle(60 * 2, () => r.Hero is AviforPawn);
        }
        var bird = Assert.IsType<AviforPawn>(r.Hero);
        r.WaitScenes(60f);
        var pickup = Assert.IsType<DraconisForsFirePowerup>(r.w.FindActor("DraconisForsFirePowerup0"));
        // Up to the port (the jellybean trail), through it and the tunnel behind it into the hammer hall.
        var port = new Vector(3560f, -1100f, 380f);
        FlyTo(r, port, 60 * 15, () => (bird.Location - port).Size2D() < 60f);
        FlyThrough(r, bird, new[] { new Vector(3559f, -1098f, 343f) });
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} port: {r.Where}");
        FlyThrough(r, bird, FlightPath(bird, new[] { 3400f, -1500f, 200f, 4100f, -900f, 900f }, 16f, new Vector(3559f, -1098f, 343f), new Vector(3970f, -1201f, 608f)) ?? new List<Vector>());
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} hall: {r.Where}");
        FlyThrough(r, bird, FlightPath(bird, HammerHall, 32f, bird.Location, pickup.Location) ?? new List<Vector>(), () => bird.FlameAmmo > 0);
        FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 25, () => bird.FlameAmmo > 0);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} fire: {r.Where} ammo {bird.FlameAmmo}");
        Assert.Equal(1, bird.FlameAmmo);
        foreach (var (perchName, torchName, hammer) in new[] { ("DraconisforsPerch9", "SpellTrigger8", "Mover32"), ("DraconisforsPerch10", "SpellTrigger11", "Mover33"), ("DraconisforsPerch11", "SpellTrigger4", "Mover34") })
        {
            if (bird.FlameAmmo == 0)
            {
                r.Idle(60 * 10, () => pickup.CanBeGrabbed());
                FlyThrough(r, bird, FlightPath(bird, HammerHall, 32f, bird.Location, pickup.Location) ?? new List<Vector>(), () => bird.FlameAmmo > 0);
                FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 10, () => bird.FlameAmmo > 0);
                Assert.Equal(1, bird.FlameAmmo);
            }
            var perch = r.w.FindActor(perchName);
            // The jellybean line toward each perch starts near x 4150 at the perch's y.
            FlyThrough(r, bird, FlightPath(bird, HammerHall, 32f, bird.Location, new Vector(4150f, perch.Location.Y, perch.Location.Z + 60f)) ?? new List<Vector>());
            PerchAndLight(r, bird, perchName, torchName, 300f, 24f);
            r.Idle(60 * 3);
            r.WaitScenes(60f);
            Assert.Equal(1, ((Mover)r.w.FindActor(hammer)).KeyNum);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {torchName} lit: {r.Where}");
        }
        r.WaitScenes(60f);
        r.Idle(60 * 2, () => r.Hero is Hermione);
        Assert.True(r.Played("HammerReverttoHermione"), "the third hammer ends the spell");
        Assert.IsType<Hermione>(r.Hero);
        Assert.All(new[] { "Mover25", "Mover26", "Mover27" }, m => Assert.Equal(1, ((Mover)r.w.FindActor(m)).KeyNum));   // Gblock1-3 out
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after the hammers: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        // The blocks the hammers pushed out make a stair: Hermione jumps at each 128-uu face and climbs it (ledge mounting),
        // reaches the upper floor (z 544) and walks to the exit (ChangeLevelTrigger1 → HP3_Ch2DraconiforsB).
        var hero = r.Hero;
        var route = new Hp3Autopilot(r.w, new[] { Hp3Autopilot.P(3500f, -1070f, 20f), Hp3Autopilot.P(3640f, -1050f, 12f), Hp3Autopilot.P(3680f, -1044f, 8f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(3680f, -960f, 0f), Radius = 12f, Name = "block 1", DoneWhen = () => hero.Location.Z > 150f && hero.Physics == EPhysics.PHYS_Walking },
            Hp3Autopilot.P(3680f, -930f, 6f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(3680f, -830f, 0f), Radius = 12f, Name = "block 2", DoneWhen = () => hero.Location.Z > 280f && hero.Physics == EPhysics.PHYS_Walking },
            Hp3Autopilot.P(3680f, -800f, 6f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(3680f, -700f, 0f), Radius = 12f, Name = "block 3", DoneWhen = () => hero.Location.Z > 400f && hero.Physics == EPhysics.PHYS_Walking },
            Hp3Autopilot.P(3680f, -672f, 6f, jump: true),
            new Hp3Autopilot.Waypoint { At = new Vector(3680f, -560f, 0f), Radius = 12f, Name = "upper floor", DoneWhen = () => hero.Location.Z > 540f && hero.Physics == EPhysics.PHYS_Walking },
            // hp3content7: across the upper floor to the star DLS06 (above the turntable), then to the exit.
            Hp3Autopilot.P(3550f, -480f, 16f), Hp3Autopilot.P(3457f, -419f, 8f), Hp3Autopilot.P(3600f, -300f, 16f), Hp3Autopilot.P(3600f, -200f, 20f), Hp3Autopilot.P(3568f, -97f, 20f) });
        for (int i = 0; i < 60 * 60 && !route.Done && Hp3Game.PendingTravel(r.w) == null; i++)
        {
            if (KWCutScene.Playing(r.w) != null || r.Hero == null) { r.Step(null); continue; }
            var input = new DeviceInput();
            route.Think(ref input);
            r.Step(new[] { input });
        }
        foreach (var l in route.Log) r.o.WriteLine(l);
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} exit: {r.Where}; travel {Hp3Game.PendingTravel(r.w)}; stars {Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound()}");
        Assert.True(Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound("DLS06"), "DLS06 taken on the upper floor");
        Assert.StartsWith("HP3_Ch2DraconiforsB", Hp3Game.PendingTravel(r.w) ?? "", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// hp3content6: the challenge (map A) by input from its intro through the Lapifors parts A-D, the Draconifors lesson
    /// (part E), part F and part G up to the hammers (HammerReverttoHermione) — no staging (replaces hp3content5's
    /// Ch2_LapiforsPartsAToCByInput and the staged Ch2_DraconiforsLessonLightsTheTorchByInput).
    /// </summary>
    [SkippableFact]
    public void Ch2_ChallengeMapAByInput()
    {
        var r = Start(_o);
        Assert.True(r.Played("6500SP2LapIntro"), "the challenge opens with 6500SP2LapIntro");
        Assert.Equal("Hermione", r.Hero?.Tag.ToString(), ignoreCase: true);
        SectionA(r);
        SectionB(r);
        SectionC(r);
        SectionD(r);
        SectionE(r);
        SectionF(r);
        SectionG(r);
    }

    /// <summary>Probe helper: a breadth-first search for a free flight path for <paramref name="p"/>'s cylinder through a
    /// grid of <paramref name="cell"/>-uu cells in box (x0, y0, z0, x1, y1, z1) from <paramref name="from"/> to
    /// <paramref name="to"/>; returns the cell centres where the path turns (null: none).</summary>
    internal static List<Vector> FlightPath(Pawn p, float[] box, float cell, Vector from, Vector to)
    {
        int nx = (int)((box[3] - box[0]) / cell) + 1, ny = (int)((box[4] - box[1]) / cell) + 1, nz = (int)((box[5] - box[2]) / cell) + 1;
        Vector C(int x, int y, int z) => new Vector(box[0] + x * cell, box[1] + y * cell, box[2] + z * cell);
        (int, int, int) G(Vector v) => ((int)MathF.Round((v.X - box[0]) / cell), (int)MathF.Round((v.Y - box[1]) / cell), (int)MathF.Round((v.Z - box[2]) / cell));
        var ext = new Vector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        var prev = new Dictionary<(int, int, int), (int, int, int)>();
        var s = G(from); var goal = G(to);
        var q = new Queue<(int, int, int)>(); q.Enqueue(s); prev[s] = s;
        int[,] d = { { 1, 0, 0 }, { -1, 0, 0 }, { 0, 1, 0 }, { 0, -1, 0 }, { 0, 0, 1 }, { 0, 0, -1 } };
        bool found = false;
        while (q.Count > 0 && !found)
        {
            var c = q.Dequeue();
            for (int k = 0; k < 6; k++)
            {
                var n = (c.Item1 + d[k, 0], c.Item2 + d[k, 1], c.Item3 + d[k, 2]);
                if (n.Item1 < 0 || n.Item2 < 0 || n.Item3 < 0 || n.Item1 >= nx || n.Item2 >= ny || n.Item3 >= nz || prev.ContainsKey(n)) continue;
                p.XLevel.SingleLineCheck(out var hit, p, C(n.Item1, n.Item2, n.Item3), C(c.Item1, c.Item2, c.Item3), TraceFlags.World, ext);
                if (hit.Time < 1f) continue;
                prev[n] = c; q.Enqueue(n);
                if (n == goal) { found = true; break; }
            }
        }
        if (!found) return null;
        var path = new List<(int, int, int)>();
        for (var c = goal; ; c = prev[c]) { path.Add(c); if (c == s) break; }
        path.Reverse();
        var pts = new List<Vector>();
        for (int i = 1; i < path.Count - 1; i++)
        {
            var a = path[i - 1]; var b = path[i]; var c2 = path[i + 1];
            if ((b.Item1 - a.Item1, b.Item2 - a.Item2, b.Item3 - a.Item3) != (c2.Item1 - b.Item1, c2.Item2 - b.Item2, c2.Item3 - b.Item3)) pts.Add(C(b.Item1, b.Item2, b.Item3));
        }
        pts.Add(C(goal.Item1, goal.Item2, goal.Item3));
        return pts;
    }

    /// <summary>Probe helper: plays parts A-E by input and keeps a snapshot (work\logs\sim\hp3_ch2_afterE.snap) that later
    /// probe runs restore (PROBE_FRESH=1 plays again).</summary>
    internal static Hp3InsideHubTests.Run AfterE(ITestOutputHelper o)
    {
        var r = Start(o);
        var f = System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_afterE.snap");
        if (System.IO.File.Exists(f) && Environment.GetEnvironmentVariable("PROBE_FRESH") == null) { RestoreRun(r, System.IO.File.ReadAllBytes(f)); return r; }
        SectionA(r); SectionB(r); SectionC(r); SectionD(r); SectionE(r);
        System.IO.File.WriteAllBytes(f, r.host.Snapshot());
        return r;
    }

    /// <summary>Probe (HP_PROBE=1): after parts A-E, part F's wiring and layout (PROBE_ROUTE selects the experiments).</summary>
    [SkippableFact]
    public void Ch2_ExploreF()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var r = AfterE(_o);
        string which = Environment.GetEnvironmentVariable("PROBE_ROUTE") ?? "dump";
        r.o.WriteLine($"start F: {r.Where}; stars {Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound()}");
        if (which.Contains("fbird"))
        {
            Walk(r, 60 * 20, "walk to the strip's south end", Hp3Autopilot.P(1340f, -384f, 20f), Hp3Autopilot.P(1340f, -600f, 20f), Hp3Autopilot.P(1340f, -760f, 16f));
            var statue = r.w.FindActor("DraconisForsStatue0");
            var mover = (Mover)r.w.FindActor("Mover2");
            r.o.WriteLine($"FLplat keys {mover.KeyPos[0]} {mover.KeyPos[1]} rot {mover.KeyRot[0]} {mover.KeyRot[1]}");
            for (int tries = 0; tries < 3 && !(r.Hero is AviforPawn); tries++)
            {
                CastAt(r, statue);
                r.Idle(60 * 2, () => r.Hero is AviforPawn);
            }
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} cast: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
            r.WaitScenes(60f);
            if (r.Hero is AviforPawn bird)
            {
                var pickup = r.w.FindActor("DraconisForsFirePowerup4");
                // Through the doorway (z -216..-40) in the wall at y -964 between the statue room and the pit.
                var door1 = new Vector(1348f, -1080f, -120f);
                var door2 = new Vector(1348f, -840f, -120f);
                FlyTo(r, door1, 60 * 10, () => (bird.Location - door1).Size2D() < 50f, 200f);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} door1: {r.Where}");
                FlyTo(r, door2, 60 * 10, () => (bird.Location - door2).Size2D() < 50f);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} door2: {r.Where}");
                FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 25, () => bird.FlameAmmo > 0);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} pickup: {r.Where} ammo {bird.FlameAmmo}");
                var perch = r.w.FindActor("DraconisforsPerch13");
                var mid = new Vector(1344f, -150f, 10f);
                FlyTo(r, mid, 60 * 10, () => (bird.Location - mid).Size2D() < 60f);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} mid: {r.Where}");
                FlyTo(r, perch.Location + new Vector(0f, 0f, 30f), 60 * 25, () => bird.Physics == EPhysics.PHYS_Walking && (bird.Location - perch.Location).Size2D() < 120f, 200f);
                r.Idle(60 * 5, () => bird.Physics == EPhysics.PHYS_Walking);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} perch: {r.Where} state {bird.GetStateName()}");
                var torch = r.w.FindActor("SpellTrigger10");
                for (int i = 0; i < 90; i++)
                {
                    int err = Wrap((torch.Location - bird.Location).Rotation().Yaw - r.controller.Camera.Rotation.Yaw);
                    r.Step(new[] { new DeviceInput { aTurn = Math.Clamp(err / 2500f, -1f, 1f) } });
                }
                Press(r, DeviceButtons.Fire);
                r.Idle(60 * 3, () => r.Played("QCDracon_BridgeDragon"));
                r.WaitScenes(60f);
                r.Idle(60 * 2, () => r.Hero is Hermione);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after torch: {r.Where}; scenes {string.Join(", ", r.Scenes)}; FLplat {mover.KeyNum} at {mover.Location}");
                HeightMap(r.Hero, new float[] { 850f, -700f, 1990f, -100f, 16f }, 100f, -300f, "hp3_ch2_heightF2.txt");
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_afterFtorch.snap"), r.host.Snapshot());
            }
        }
        if (which.Contains("ff"))
        {
            RestoreRun(r, System.IO.File.ReadAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_afterFtorch.snap")));
            r.o.WriteLine($"ff start: {r.Where}; stars {Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound()}");
            Walk(r, 60 * 20, "walk to the F door", Hp3Autopilot.P(1817f, -387f, 20f), Hp3Autopilot.P(1905f, -384f, 20f));
            r.Idle(60);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} F door: {r.Where}; stars {Hp3Game.ChallengeStarManagerOf(r.w)?.NumFound()}; Fdoor {((Mover)r.w.FindActor("Mover15")).KeyNum}");
            Walk(r, 60 * 20, "walk into FF", Hp3Autopilot.P(2100f, -384f, 20f), Hp3Autopilot.P(2300f, -384f, 20f));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} FF: {r.Where}; Fdoor {((Mover)r.w.FindActor("Mover15")).KeyNum}; scenes {string.Join(", ", r.Scenes)}");
            var pad = (SpongifyPad)r.w.FindActor("SpongifyPad4");
            var st = r.w.FindActor("SpellTrigger1");
            foreach (var m in new[] { "Mover98", "Mover57", "Mover22" }) { var mv = (Mover)r.w.FindActor(m); r.o.WriteLine($"  {m} {mv.Tag} at {mv.Location} keys {mv.KeyPos[0]} {mv.KeyPos[1]} {mv.KeyPos[2]} keynum {mv.KeyNum}"); }
            CastAt(r, st);
            r.Idle(60 * 3);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} cast depulso: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
            foreach (var m in new[] { "Mover98", "Mover57" }) { var mv = (Mover)r.w.FindActor(m); r.o.WriteLine($"  {m} {mv.Tag} at {mv.Location} keynum {mv.KeyNum}"); }
            r.o.WriteLine($"  pad {pad.Location} state {pad.GetStateName()}");
            CastAt(r, pad);
            r.Idle(60 * 2);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} cast spongify: {r.Where}; pad state {pad.GetStateName()}");
            var hero = r.Hero;
            for (int i = 0; i < 60 * 8 && hero.Location.Z < 0f; i++)
            {
                var din = new DeviceInput();
                var to = pad.Location - hero.Location;
                int err = Wrap(to.Rotation().Yaw - r.controller.rCameraRot().Yaw);
                din.aTurn = Math.Clamp(err / 2500f, -1f, 1f);
                if (Math.Abs(err) < 3000 && to.Size2D() > 8f && hero.Physics == EPhysics.PHYS_Walking) din.aForward = 1f;
                // On the pad: a jump (a hero landing on an enabled pad is launched toward its target).
                if (to.Size2D() < 24f && hero.Physics == EPhysics.PHYS_Walking && i % 20 == 0) { din.Buttons = DeviceButtons.Jump; din.Pressed = DeviceButtons.Jump; }
                r.Step(new[] { din });
                if (i % 30 == 0) r.o.WriteLine($"   t{i} {hero.Location} {hero.Physics} v {hero.Velocity}");
            }
            r.Idle(60 * 3, () => hero.Physics == EPhysics.PHYS_Walking);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} bounced: {r.Where}");
            Walk(r, 60 * 20, "walk to the FF door", Hp3Autopilot.P(2752f, -384f, 20f), Hp3Autopilot.P(2900f, -384f, 20f));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} FF door: {r.Where}; FFdoor {((Mover)r.w.FindActor("Mover22")).KeyNum}; scenes {string.Join(", ", r.Scenes)}");
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_ffdoor.snap"), r.host.Snapshot());
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_ff.snap"), r.host.Snapshot());
        }
        if (which.Contains("grabbit"))
        {
            RestoreRun(r, System.IO.File.ReadAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_ffdoor.snap")));
            Walk(r, 60 * 20, "walk to the turntable", Hp3Autopilot.P(3100f, -400f, 20f), Hp3Autopilot.P(3330f, -416f, 16f));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} turntable: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
            BecomeRabbit(r, "LapiforsStatue2", 200f);
            r.WaitScenes(60f);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} rabbit: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
            Climb(r, "hop to the grass hole", (3300f, -500f, 30f, 0f), (3180f, -1000f, 30f, 0f), (3180f, -1100f, 30f, 0f));
            EatGrass(r, "LapiforGrassWall7", new Vector(3180f, -1130f, 0f));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} grass7: {r.Where}");
            Climb(r, "hop to the field", (3180f, -1290f, 30f, 0f), (3100f, -1450f, 30f, 0f), (3150f, -1700f, 30f, 0f), (3600f, -1710f, 30f, 0f), (3618f, -1580f, 30f, 0f));
            EatGrass(r, "LapiforGrassWall9", new Vector(3618f, -1540f, 0f));
            Climb(r, "hop to mound 5", (3620f, -1440f, 0f, 0f), (3624f, -1370f, 0f, 0f));
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} mound5: {r.Where}");
            Dig(r, "LapiforDirtMound5");
            var ev3 = (HP.Game.HP3.kwGame.ElevatorMover)r.w.Actors.First(a => a.Tag == "EV3");
            foreach (var e in r.w.Actors.OfType<HP.Game.HP3.kwGame.ElevatorMover>().Where(e => e.Tag == "EV3" || e.Tag == "EV4"))
                r.o.WriteLine($"  keys {e.Tag}: {string.Join(" ", Enumerable.Range(0, 8).Select(k => e.KeyPos[k] + "/" + e.KeyRot[k]))} numkeys {e.NumKeys} movetime {e.MoveTime} straight {e.bGoStraight} trigtime {e.bUseTriggerMoveTime}");
            int lastKey = -1;
            var watch = new Action(() => { ev3 = (HP.Game.HP3.kwGame.ElevatorMover)r.w.Actors.First(a => a.Tag == "EV3"); if (ev3.KeyNum != lastKey) { lastKey = ev3.KeyNum; r.o.WriteLine($"  t{r.w.Level.TimeSeconds:0.00} EV3 keynum {ev3.KeyNum} next {ev3.NextKeyNum} state {ev3.GetStateName()} at {ev3.Location} rot {ev3.Rotation}"); } });
            var at = r.w.FindActor("LapiforDirtMound5").Location;
            Hop(r, 60 * 5, () => { watch(); return false; }, 20f, new Vector(3624f, -1370f, 0f));
            Hop(r, 60 * 15, () => { watch(); return r.Played("QCDracon_LaptoDrac"); }, 4f, at);
            for (int i = 0; i < 60 * 15; i++) { r.Step(null); watch(); }
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after rabbit: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
            foreach (var e in r.w.Actors.OfType<HP.Game.HP3.kwGame.ElevatorMover>()) r.o.WriteLine($"  elevator {e.Tag} at {e.Location} keynum {e.KeyNum}");
            r.Idle(60 * 4);
            foreach (var e in r.w.Actors.OfType<HP.Game.HP3.kwGame.ElevatorMover>()) r.o.WriteLine($"  elevator {e.Tag} at {e.Location} keynum {e.KeyNum}");
            foreach (var s in new[] { "LapiforsStatue2", "DraconisforsStatue2", "KnightSpawner10" }) r.o.WriteLine($"  {s} at {r.w.FindActor(s).Location}");
            r.o.WriteLine($"  Gdracport {((Mover)r.w.FindActor("Mover13")).KeyNum}");
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_grabbit.snap"), r.host.Snapshot());
        }
        if (which.Contains("gdragon"))
        {
            RestoreRun(r, System.IO.File.ReadAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_grabbit.snap")));
            foreach (var e in r.w.Actors.OfType<HP.Game.HP3.kwGame.ElevatorMover>()) r.o.WriteLine($"elev {e.Tag} at {e.Location} keynum {e.KeyNum}");
            foreach (var s in new[] { "LapiforsStatue2", "DraconisforsStatue2", "KnightSpawner10" }) r.o.WriteLine($"stat {s} at {r.w.FindActor(s).Location} hidden {r.w.FindActor(s).bHidden}");
            r.o.WriteLine($"stat Gdracport {((Mover)r.w.FindActor("Mover13")).KeyNum}; hero {r.Where}");
            var statue = r.w.FindActor("DraconisforsStatue2");
            for (int tries = 0; tries < 3 && !(r.Hero is AviforPawn); tries++)
            {
                CastAt(r, statue);
                r.Idle(60 * 2, () => r.Hero is AviforPawn);
            }
            r.WaitScenes(60f);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} bird?: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
            if (r.Hero is AviforPawn bird)
            {
                var port = new Vector(3560f, -1100f, 380f);
                FlyTo(r, port, 60 * 15, () => (bird.Location - port).Size2D() < 60f);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} port: {r.Where}");
                var pickup = r.w.FindActor("DraconisForsFirePowerup0");
                var path = FlightPath(bird, new float[] { 3300f, -1500f, 40f, 4800f, -200f, 1100f }, 32f, new Vector(3420f, -420f, 140f), pickup.Location);
                r.o.WriteLine($"path perch12: {string.Join(" ", FlightPath(bird, new float[] { 3300f, -1500f, 40f, 4800f, -200f, 1100f }, 32f, new Vector(3420f, -420f, 140f), r.w.FindActor("DraconisforsPerch12").Location + new Vector(0f, 0f, 40f)) ?? new List<Vector>())}");
                r.o.WriteLine($"path to pickup: {(path == null ? "none" : string.Join(" ", path))}");
                var pj = FlightPath(bird, new float[] { 3400f, -1500f, 200f, 4100f, -900f, 900f }, 16f, new Vector(3559f, -1098f, 343f), new Vector(3970f, -1201f, 608f));
                r.o.WriteLine($"path pasty->jb422: {(pj == null ? "none" : string.Join(" ", pj))}");
                var pk = FlightPath(bird, new float[] { 3300f, -1200f, 100f, 3700f, -700f, 500f }, 16f, new Vector(3322f, -784f, 253f), new Vector(3559f, -1098f, 343f));
                r.o.WriteLine($"path jb577->pasty: {(pk == null ? "none" : string.Join(" ", pk))}");
                foreach (var pp in new[] { "DraconisforsPerch9", "DraconisforsPerch10", "DraconisforsPerch11" })
                {
                    var p2 = FlightPath(bird, new float[] { 3400f, -1500f, 100f, 4800f, -200f, 1100f }, 32f, pickup.Location, r.w.FindActor(pp).Location + new Vector(0f, 0f, 40f));
                    r.o.WriteLine($"path pickup->{pp}: {(p2 == null ? "none" : string.Join(" ", p2))}");
                }
                var route = new List<Vector> { new Vector(3559f, -1098f, 343f) };
                if (pj != null) route.AddRange(pj);
                foreach (var wp in route)
                {
                    var w2 = wp;
                    FlyTo(r, w2, 60 * 6, () => (bird.Location - w2).Size() < 40f || bird.FlameAmmo > 0, 120f);
                    r.o.WriteLine($"   wp {w2}: {r.Where}");
                }
                var pl = FlightPath(bird, new float[] { 3400f, -1500f, 100f, 4800f, -200f, 1100f }, 32f, bird.Location, pickup.Location);
                r.o.WriteLine($"path live->pickup: {(pl == null ? "none" : string.Join(" ", pl))}");
                if (pl != null)
                    foreach (var wp in pl)
                    {
                        var w2 = wp;
                        FlyTo(r, w2, 60 * 6, () => (bird.Location - w2).Size() < 40f || bird.FlameAmmo > 0, 120f);
                        r.o.WriteLine($"   wp {w2}: {r.Where}");
                    }
                FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 25, () => bird.FlameAmmo > 0);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} pickup: {r.Where} ammo {bird.FlameAmmo}");
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_gbird.snap"), r.host.Snapshot());
            }
        }
        if (which.Contains("ghammers"))
        {
            RestoreRun(r, System.IO.File.ReadAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_gbird.snap")));
            var bird = (AviforPawn)r.Hero;
            var pickup = (DraconisForsFirePowerup)r.w.FindActor("DraconisForsFirePowerup0");
            var legs = new[] { ("DraconisforsPerch9", "SpellTrigger8"), ("DraconisforsPerch10", "SpellTrigger11"), ("DraconisforsPerch11", "SpellTrigger4") };
            foreach (var (perchName, torchName) in legs)
            {
                if (bird.FlameAmmo == 0)
                {
                    r.Idle(60 * 10, () => pickup.CanBeGrabbed());
                    var back = FlightPath(bird, new float[] { 3400f, -1500f, 100f, 4800f, -200f, 1100f }, 32f, bird.Location, pickup.Location);
                    r.o.WriteLine($"path back: {(back == null ? "none" : string.Join(" ", back))}");
                    if (back != null) foreach (var wp in back) { var w2 = wp; FlyTo(r, w2, 60 * 6, () => (bird.Location - w2).Size() < 40f || bird.FlameAmmo > 0, 120f); }
                    FlyTo(r, pickup.Location + new Vector(0f, 0f, 40f), 60 * 10, () => bird.FlameAmmo > 0);
                    r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} refill: {r.Where} ammo {bird.FlameAmmo}");
                }
                var perch = r.w.FindActor(perchName);
                // The jellybean line toward each perch starts near x 4150 at the perch's y.
                var start = new Vector(4150f, perch.Location.Y, perch.Location.Z + 60f);
                var pth = FlightPath(bird, new float[] { 3400f, -1500f, 100f, 4800f, -200f, 1100f }, 32f, bird.Location, start);
                r.o.WriteLine($"path {perchName}: {(pth == null ? "none" : string.Join(" ", pth))}");
                if (pth != null) foreach (var wp in pth) { var w2 = wp; FlyTo(r, w2, 60 * 6, () => (bird.Location - w2).Size() < 48f, 120f); r.o.WriteLine($"   wp {w2}: {r.Where}"); }
                FlyLog = true;
                PerchAndLight(r, bird, perchName, torchName, 300f, 24f);
                FlyLog = false;
                r.Idle(60 * 3);
                r.WaitScenes(60f);
                r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} lit {torchName}: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
                foreach (var m in new[] { "Mover32", "Mover33", "Mover34", "Mover25", "Mover26", "Mover27" }) r.o.WriteLine($"   {m} {r.w.FindActor(m).Tag} keynum {((Mover)r.w.FindActor(m)).KeyNum}");
                if (!(r.Hero is AviforPawn)) break;
            }
            r.Idle(60 * 3);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} after hammers: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
            foreach (var e in r.w.Actors.OfType<HP.Game.HP3.kwGame.ElevatorMover>()) r.o.WriteLine($"elev {e.Tag} keynum {e.KeyNum}");
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_ghammers.snap"), r.host.Snapshot());
        }
        if (which.Contains("gexit"))
        {
            RestoreRun(r, System.IO.File.ReadAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_ghammers.snap")));
            r.WaitScenes(60f);
            r.Idle(60 * 2, () => r.Hero is Hermione);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} exit start: {r.Where}");
            Hp3ContentDiag.ReachMap(r.Hero, new float[] { 2900f, -1500f, 4800f, -60f, 24f }, r.Hero.Location, "hp3_ch2_reachG.txt", 40f);
            HeightMap(r.Hero, new float[] { 3560f, -1150f, 3820f, -560f, 16f }, 700f, 0f, "hp3_ch2_heightGblocks.txt");
            Section(r.Hero, new Vector(3680f, -1150f, 0f), new Vector(3680f, -0f, 0f), 8f, 760f, 0f, "hp3_sec_gx3680.txt");
            Section(r.Hero, new Vector(3400f, -1000f, 0f), new Vector(3850f, -1000f, 0f), 8f, 760f, 0f, "hp3_sec_gy1000.txt");
            var hero = r.Hero;
            var route = new Hp3Autopilot(r.w, new[] { Hp3Autopilot.P(3500f, -1070f, 20f), Hp3Autopilot.P(3640f, -1050f, 12f), Hp3Autopilot.P(3680f, -1044f, 8f, jump: true),
                new Hp3Autopilot.Waypoint { At = new Vector(3680f, -960f, 0f), Radius = 12f, Name = "block 1", DoneWhen = () => hero.Location.Z > 150f && hero.Physics == EPhysics.PHYS_Walking },
                Hp3Autopilot.P(3680f, -930f, 6f, jump: true),
                new Hp3Autopilot.Waypoint { At = new Vector(3680f, -830f, 0f), Radius = 12f, Name = "block 2", DoneWhen = () => hero.Location.Z > 280f && hero.Physics == EPhysics.PHYS_Walking },
                Hp3Autopilot.P(3680f, -800f, 6f, jump: true),
                new Hp3Autopilot.Waypoint { At = new Vector(3680f, -700f, 0f), Radius = 12f, Name = "block 3", DoneWhen = () => hero.Location.Z > 400f && hero.Physics == EPhysics.PHYS_Walking },
                Hp3Autopilot.P(3680f, -672f, 6f, jump: true),
                new Hp3Autopilot.Waypoint { At = new Vector(3680f, -560f, 0f), Radius = 12f, Name = "upper floor", DoneWhen = () => hero.Location.Z > 540f && hero.Physics == EPhysics.PHYS_Walking },
                Hp3Autopilot.P(3550f, -480f, 16f), Hp3Autopilot.P(3457f, -419f, 8f), Hp3Autopilot.P(3600f, -300f, 16f), Hp3Autopilot.P(3600f, -200f, 20f), Hp3Autopilot.P(3568f, -97f, 20f) });
            for (int i = 0; i < 60 * 60 && !route.Done && Hp3Game.PendingTravel(r.w) == null; i++)
            {
                if (KWCutScene.Playing(r.w) != null || r.Hero == null) { r.Step(null); continue; }
                var input = new DeviceInput();
                route.Think(ref input);
                r.Step(new[] { input });
            }
            foreach (var l in route.Log) r.o.WriteLine(l);
            r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} exit: {r.Where}; travel {Hp3Game.PendingTravel(r.w)}; scenes {string.Join(", ", r.Scenes)}");
            var clt = r.w.FindActor("ChangeLevelTrigger1");
            r.o.WriteLine($"change level trigger {clt.Location} r {clt.CollisionRadius} h {clt.CollisionHeight} collide {clt.bCollideActors}");
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_gexit.snap"), r.host.Snapshot());
        }
        if (which.Contains("gdump"))
        {
            RestoreRun(r, System.IO.File.ReadAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_ffdoor.snap")));
            r.o.WriteLine($"g start: {r.Where}");
            foreach (var d in r.w.Actors.OfType<HP.Game.HP3.kwGame.Dispatcher>().Where(a => a.Location.X > 2800f))
                r.o.WriteLine($"dispatcher {d.ObjectName} tag {d.Tag}: {string.Join(", ", Enumerable.Range(0, 32).Where(k => !d.OutEvents[k].IsNone).Select(k => $"{d.OutEvents[k]}+{d.OutDelays[k]}"))}");
            foreach (var c in r.w.Actors.OfType<Counter>().Where(a => a.Location.X > 2800f)) r.o.WriteLine($"counter {c.ObjectName} tag {c.Tag} event {c.Event} num {c.NumToCount}");
            foreach (var e in r.w.Actors.OfType<HP.Game.HP3.kwGame.ElevatorMover>())
                r.o.WriteLine($"elevator {e.ObjectName} tag {e.Tag} at {e.Location} keynum {e.KeyNum} keys {string.Join(" ", Enumerable.Range(0, e.NumKeys).Select(k => e.KeyPos[k].ToString()))} state {e.GetStateName()}");
            foreach (var e in r.w.Actors.OfType<HP.Game.HP3.kwGame.ElevatorTrigger>())
                r.o.WriteLine($"elevtrigger {e.ObjectName} tag {e.Tag} event {e.Event} goto {e.GotoKeyframe} time {e.MoveTime} type {e.TriggerType}");
            foreach (var m in r.w.Actors.OfType<Mover>().Where(a => a.Location.X > 2800f && !(a is HP.Game.HP3.kwGame.ElevatorMover)))
                r.o.WriteLine($"mover {m.ObjectName} tag {m.Tag} at {m.Location} keynum {m.KeyNum} keys {string.Join(" ", Enumerable.Range(0, m.NumKeys).Select(k => m.KeyPos[k] + "/" + m.KeyRot[k]))} state {m.GetStateName()}");
            HeightMap(r.Hero, new float[] { 2880f, -2100f, 3900f, 0f, 16f }, 260f, -60f, "hp3_ch2_heightG.txt");
        }
        if (which.Contains("gsec"))
        {
            Section(r.Hero, new Vector(3400f, -1100f, 0f), new Vector(4800f, -1100f, 0f), 8f, 1100f, 0f, "hp3_sec_gy1100.txt");
            Section(r.Hero, new Vector(3400f, -880f, 0f), new Vector(4800f, -880f, 0f), 8f, 1100f, 0f, "hp3_sec_gy880.txt");
            Section(r.Hero, new Vector(3700f, -1500f, 0f), new Vector(3700f, -300f, 0f), 8f, 1100f, 0f, "hp3_sec_gx3700.txt");
            HeightMap(r.Hero, new float[] { 3400f, -1500f, 4800f, -200f, 24f }, 1100f, 300f, "hp3_ch2_heightG2.txt");
        }
        else if (which.Contains("sec"))
        {
            Section(r.Hero, new Vector(1348f, -1500f, 0f), new Vector(1348f, 400f, 0f), 8f, 600f, -800f, "hp3_sec_fx1348.txt");
            Section(r.Hero, new Vector(1100f, -1500f, 0f), new Vector(1100f, 400f, 0f), 8f, 600f, -800f, "hp3_sec_fx1100.txt");
            Section(r.Hero, new Vector(1600f, -1500f, 0f), new Vector(1600f, 400f, 0f), 8f, 600f, -800f, "hp3_sec_fx1600.txt");
            Section(r.Hero, new Vector(850f, -1000f, 0f), new Vector(2000f, -1000f, 0f), 8f, 600f, -800f, "hp3_sec_fy1000.txt");
            Section(r.Hero, new Vector(850f, -384f, 0f), new Vector(2000f, -384f, 0f), 8f, 600f, -800f, "hp3_sec_fy384.txt");
        }
        if (which.Contains("dump"))
        {
            foreach (var t in r.w.Actors.OfType<Trigger>().Where(t => t.Location.X > 800f && t.bInCurrentGameState).OrderBy(t => t.Location.X))
                r.o.WriteLine($"trigger {t.GetType().Name} {t.ObjectName} tag {t.Tag} event {t.Event} vuln {t.vulnerableToClass?.Name} class {t.ClassProximityType?.Name} ttype {t.TriggerType} at {t.Location}");
            foreach (var sq in r.w.Actors.OfType<HP.Game.HP3.GamePlay.ScriptedSequence>().Where(q => q.Location.X > 800f))
            {
                r.o.WriteLine($"sequence {sq.ObjectName} tag {sq.Tag} at {sq.Location}");
                foreach (var a in sq.Actions)
                {
                    var fields = a?.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly)
                        .Select(fi => $"{fi.Name}={fi.GetValue(a)}");
                    r.o.WriteLine($"   {a?.GetType().Name} {string.Join(" ", fields ?? Enumerable.Empty<string>())}");
                }
            }
            HeightMap(r.Hero, new float[] { 850f, -1500f, 1990f, 400f, 16f }, 400f, -300f, "hp3_ch2_heightF.txt");
            HeightMap(r.Hero, new float[] { 1990f, -1000f, 3000f, 200f, 16f }, 400f, -300f, "hp3_ch2_heightFF.txt");
        }
    }

    /// <summary>Probe (HP_PROBE=1, staging): Hermione placed before the third statue; the rabbit in the garden; height and
    /// jump-reach maps of the garden (work\logs\sim\hp3_ch2_gardenH.txt, hp3_ch2_gardenR.txt).</summary>
    [SkippableFact]
    public void Ch2_ExploreD()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var r = Start(_o);
        Assert.True(Hp3Game.FancySetLocation(r.Hero, new Vector(-1848f, -330f, -180f)));
        r.Idle(20);
        BecomeRabbit(r, "LapiforsStatue5", 260f);
        EatGrass(r, "LapiforGrassWall109", new Vector(-1859f, -420f, 0f), new Vector(-1859f, -560f, 0f));
        Hop(r, 60 * 3, () => false, 10f, new Vector(-1859f, -660f, 0f));
        Hop(r, 60 * 10, () => false, 24f, new Vector(-1800f, -850f, 0f));
        r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} garden: {r.Where}");
        HeightMap(r.Hero, new float[] { -2700f, -1460f, -1000f, -600f, 16f }, 100f, -260f, "hp3_ch2_gardenH.txt");
        Hp3ContentDiag.ReachMap(r.Hero, new float[] { -2700f, -1460f, -1000f, -600f, 16f }, r.Hero.Location, "hp3_ch2_gardenR.txt", 60f);
        HeightMap(r.Hero, new float[] { -1240f, -1020f, -1000f, -560f, 8f }, 100f, -260f, "hp3_ch2_gardenE.txt");
        HeightMap(r.Hero, new float[] { -2700f, -1200f, -2300f, -860f, 8f }, 100f, -260f, "hp3_ch2_gardenW.txt");
        foreach (var m in r.w.Actors.OfType<Mover>().Where(m => m.Tag == "fountaincovers"))
            r.o.WriteLine($"cover {m.ObjectName} rot {m.Rotation} keyrot {m.KeyRot[0]} {m.KeyRot[1]} dt {m.DrawType} movetime {m.MoveTime}");
        foreach (var m in r.w.Actors.OfType<Mover>().Where(m => m.Tag == "fountaincovers").ToList()) m.Trigger(r.Hero, r.Hero as Pawn);
        r.Idle(60 * 6);
        foreach (var m in r.w.Actors.OfType<Mover>().Where(m => m.Tag == "fountaincovers"))
            r.o.WriteLine($"cover {m.ObjectName} now rot {m.Rotation} at {m.Location} keynum {m.KeyNum}");
        HeightMap(r.Hero, new float[] { -2100f, -1500f, -1600f, -1150f, 8f }, 100f, -260f, "hp3_ch2_gardenF.txt");
        Hp3ContentDiag.ReachMap(r.Hero, new float[] { -2700f, -1460f, -1000f, -600f, 16f }, r.Hero.Location, "hp3_ch2_gardenR2.txt", 60f);
        HeightMap(r.Hero, new float[] { -2100f, -1500f, -1600f, -1150f, 8f }, -150f, -500f, "hp3_ch2_gardenF2.txt");
        // Jump measurements: standing, then running.
        var rb = r.Hero;
        r.o.WriteLine($"gravity {rb.PhysicsVolume?.Gravity} jumpz {rb.JumpZ}");
        for (int mode = 0; mode < 3; mode++)
        {
            r.Idle(60);
            float z0 = rb.Location.Z, zmax = z0; var p0 = rb.Location;
            for (int i = 0; i < 90; i++)
            {
                var din = new DeviceInput { aForward = mode > 0 && i < 80 ? 1f : 0f };
                if (i == (mode == 0 ? 0 : 30)) { din.Buttons = DeviceButtons.Jump; din.Pressed = DeviceButtons.Jump; }
                if (mode == 2 && i > 30 && i < 50 && i % 4 == 0) { din.Buttons = DeviceButtons.Jump; din.Pressed = DeviceButtons.Jump; }
                r.Step(new[] { din });
                zmax = Math.Max(zmax, rb.Location.Z);
                if (i % 6 == 0) r.o.WriteLine($"  jump{mode} {i}: {rb.Location} v {rb.Velocity} {rb.Physics} {rb.GetStateName()}");
            }
            r.o.WriteLine($"jump mode {mode}: rise {zmax - z0:0.0} dist {(rb.Location - p0).Size2D():0}");
            Hop(r, 60 * 4, () => false, 20f, new Vector(-1800f, -850f, 0f));
        }
        foreach (var m in r.w.Actors.OfType<Mover>().Where(m => m.Location.X < -1000f && m.Location.X > -2700f && m.Location.Y < -500f))
            r.o.WriteLine($"mover {m.ObjectName} {m.Tag} at {m.Location} base {m.BasePos} keys {m.KeyPos[0]} {m.KeyPos[1]} keynum {m.KeyNum} state {m.GetStateName()} blockplayers {m.bBlockPlayers}");
    }

    /// <summary>Probe search: for each leg (x, y, minZ) tries jump distances (snapshots) and keeps the first that gets the
    /// rabbit there at least that high; logs the result.</summary>
    internal static bool SearchClimb(Hp3InsideHubTests.Run r, params (float x, float y, float minZ)[] legs)
    {
        float[] tries = { 0f, 30f, 45f, 60f, 75f, 90f, 110f, 130f, 160f };
        foreach (var leg in legs)
        {
            var snap = r.host.Snapshot();
            bool ok = false;
            foreach (var jw in tries)
            {
                RestoreRun(r, snap);
                if (HopJump(r, new Vector(leg.x, leg.y, 0f), jw, 24f, 60 * 6, leg.minZ)) { ok = true; r.o.WriteLine($"leg ({leg.x},{leg.y}) ok with jump {jw}: {r.Where}"); break; }
                r.o.WriteLine($"   leg ({leg.x},{leg.y}) jump {jw} failed: {r.Where}");
            }
            if (!ok) { r.o.WriteLine($"leg ({leg.x},{leg.y}) FAILED"); return false; }
        }
        return true;
    }

    /// <summary>Restores a snapshot into the run (the restored world has new actor objects: the player controller is
    /// found again).</summary>
    internal static void RestoreRun(Hp3InsideHubTests.Run r, byte[] snap)
    {
        r.host.Restore(snap);
        r.controller = Hp3Game.GetHeroController(r.w);
    }

    [SkippableFact]
    public void Ch2_ExploreD2()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var r = Start(_o);
        Assert.True(Hp3Game.FancySetLocation(r.Hero, new Vector(-1848f, -330f, -180f)));
        r.Idle(20);
        BecomeRabbit(r, "LapiforsStatue5", 260f);
        EatGrass(r, "LapiforGrassWall109", new Vector(-1859f, -420f, 0f), new Vector(-1859f, -560f, 0f));
        Hop(r, 60 * 3, () => false, 10f, new Vector(-1859f, -660f, 0f));
        string which = Environment.GetEnvironmentVariable("PROBE_ROUTE") ?? "east";
        Verbose = which.Contains("v");
        Hp3ContentDiag.ReachMap(r.Hero, new float[] { -2700f, -1460f, -1000f, -600f, 16f }, r.Hero.Location, "hp3_ch2_gardenR78.txt", 78f);
        Hp3ContentDiag.ReachMap(r.Hero, new float[] { -2700f, -1460f, -1000f, -600f, 16f }, r.Hero.Location, "hp3_ch2_gardenR24.txt", 24f);
        var garden = r.host.Snapshot();
        if (which.Contains("mesh"))
        {
            foreach (var a in r.w.Actors.Where(a => a != null && !a.StaticMesh.IsNone && a.Location.X > -2750f && a.Location.X < -950f && a.Location.Y > -1500f && a.Location.Y < -560f).OrderBy(a => a.Location.X))
            {
                var sm = r.w.StaticMeshPrimitive(a);
                r.o.WriteLine($"mesh {a.GetType().Name} {a.ObjectName} {a.StaticMesh} at {a.Location} rot {a.Rotation} scale {a.DrawScale} {a.DrawScale3D} box {(sm != null && sm.HasBox ? $"{sm.BoxMin}..{sm.BoxMax}" : "-")} collide {a.bCollideActors} block {a.bBlockActors}/{a.bBlockPlayers}");
            }
        }
        if (which.Contains("sec"))
        {
            Section(r.Hero, new Vector(-2050f, -1320f, 0f), new Vector(-1660f, -1320f, 0f), 4f, 60f, -420f, "hp3_sec_well.txt");
            Section(r.Hero, new Vector(-1856f, -1520f, 0f), new Vector(-1856f, -1120f, 0f), 4f, 60f, -420f, "hp3_sec_wellns.txt");
            Section(r.Hero, new Vector(-2050f, -1400f, 0f), new Vector(-1450f, -1400f, 0f), 4f, 60f, -420f, "hp3_sec_tunnel1400.txt");
            Section(r.Hero, new Vector(-2500f, -1136f, 0f), new Vector(-2200f, -1136f, 0f), 4f, 0f, -240f, "hp3_sec_ramp.txt");
            Section(r.Hero, new Vector(-2360f, -1250f, 0f), new Vector(-2360f, -1000f, 0f), 4f, 0f, -240f, "hp3_sec_rampns.txt");
            Section(r.Hero, new Vector(-1240f, -672f, 0f), new Vector(-1000f, -672f, 0f), 4f, 0f, -220f, "hp3_sec_e672.txt");
            Section(r.Hero, new Vector(-1240f, -700f, 0f), new Vector(-1000f, -700f, 0f), 4f, 0f, -220f, "hp3_sec_e700.txt");
            Section(r.Hero, new Vector(-1240f, -800f, 0f), new Vector(-1000f, -800f, 0f), 4f, 0f, -220f, "hp3_sec_e800.txt");
            Section(r.Hero, new Vector(-1060f, -1000f, 0f), new Vector(-1060f, -580f, 0f), 4f, 0f, -220f, "hp3_sec_ex1060.txt");
            Section(r.Hero, new Vector(-1100f, -1000f, 0f), new Vector(-1100f, -580f, 0f), 4f, 0f, -220f, "hp3_sec_ex1100.txt");
            Section(r.Hero, new Vector(-2700f, -1100f, 0f), new Vector(-2250f, -1100f, 0f), 4f, 0f, -220f, "hp3_sec_w1100.txt");
            Section(r.Hero, new Vector(-2420f, -1320f, 0f), new Vector(-2420f, -900f, 0f), 4f, 0f, -220f, "hp3_sec_wx2420.txt");
            Section(r.Hero, new Vector(-2350f, -1320f, 0f), new Vector(-2350f, -900f, 0f), 4f, 0f, -220f, "hp3_sec_wx2350.txt");
        }
        if (which.Contains("east"))
        {
            Hop(r, 60 * 10, () => false, 24f, new Vector(-1800f, -850f, 0f), new Vector(-1350f, -850f, 0f), new Vector(-1350f, -660f, 0f), new Vector(-1210f, -660f, 0f));
            r.o.WriteLine($"east start: {r.Where}");
            SearchClimb(r, (-1200f, -672f, -215f), (-1165f, -672f, -215f), (-1121f, -672f, -140f), (-1092f, -672f, -90f), (-1080f, -680f, -85f), (-1058f, -706f, -65f), (-1058f, -730f, -85f),
                (-1058f, -760f, -85f), (-1058f, -860f, -85f), (-1060f, -896f, -85f), (-1100f, -940f, -85f), (-1130f, -960f, -85f));
            var m11 = (LapiforDirtMound)r.w.FindActor("LapiforDirtMound11");
            r.o.WriteLine($"east end: {r.Where}; mound 11 can dig {m11.CanDigMe(r.Hero)} dist {(r.Hero.Location - m11.Location).Size2D():0}");
        }
        if (which.Contains("west"))
        {
            RestoreRun(r, garden);
            Hop(r, 60 * 15, () => false, 24f, new Vector(-1800f, -850f, 0f), new Vector(-2050f, -1000f, 0f), new Vector(-2100f, -1250f, 0f), new Vector(-2043f, -1360f, 0f));
            r.o.WriteLine($"west start: {r.Where}");
            EatGrass(r, "LapiforGrassWall4", new Vector(-2060f, -1250f, 0f));
            bool ok = SearchClimb(r, (-2126f, -1266f, -215f), (-2186f, -1284f, -215f), (-2215f, -1290f, -215f), (-2233f, -1220f, -215f), (-2269f, -1162f, -205f), (-2322f, -1109f, -175f), (-2383f, -1084f, -145f),
                (-2378f, -1016f, -95f), (-2425f, -1005f, -95f), (-2500f, -995f, -110f));
            var m4 = (LapiforDirtMound)r.w.FindActor("LapiforDirtMound4");
            r.o.WriteLine($"west end: {r.Where}; mound 4 can dig {m4.CanDigMe(r.Hero)} dist {(r.Hero.Location - m4.Location).Size2D():0}");
            if (ok)
            {
                Dig(r, "LapiforDirtMound4");
                Hop(r, 60 * 5, () => false, 20f, new Vector(-2500f, -995f, 0f));
                Hop(r, 60 * 15, () => r.Played("QCDracon_WellOpen"), 4f, m4.Location);
                r.WaitScenes();
                r.o.WriteLine($"well: {r.Where}; scenes {string.Join(", ", r.Scenes)}; covers {string.Join(",", r.w.Actors.OfType<Mover>().Where(m => m.Tag == "fountaincovers").Select(m => m.KeyNum))}");
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_wellopen.snap"), r.host.Snapshot());
            }
        }
        if (which.Contains("well"))
        {
            var f = System.IO.Path.Combine(Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim")), "hp3_ch2_wellopen.snap");
            RestoreRun(r, System.IO.File.ReadAllBytes(f));
            r.o.WriteLine($"well start: {r.Where}");
            bool ok = SearchClimb(r, (-2425f, -1005f, -95f), (-2383f, -1084f, -150f), (-2269f, -1162f, -215f), (-2233f, -1220f, -215f), (-2215f, -1290f, -215f), (-2186f, -1284f, -215f), (-2126f, -1266f, -215f), (-2080f, -1300f, -215f), (-2043f, -1360f, -215f), (-2010f, -1380f, -215f),
                (-1950f, -1450f, -215f), (-1856f, -1500f, -215f), (-1856f, -1445f, -200f), (-1856f, -1405f, -182f));
            if (ok)
            {
                HopJump(r, new Vector(-1856f, -1320f, 0f), 200f, 40f, 60 * 6);
                r.o.WriteLine($"in the well: {r.Where}");
                ok = SearchClimb(r, (-1985f, -1427f, -420f), (-2034f, -1473f, -420f), (-2093f, -1529f, -420f), (-2164f, -1591f, -420f), (-2092f, -1673f, -350f), (-2036f, -1702f, -345f),
                    (-1976f, -1724f, -330f), (-1876f, -1743f, -285f), (-1791f, -1733f, -235f), (-1712f, -1728f, -195f), (-1644f, -1720f, -160f), (-1579f, -1704f, -135f),
                    (-1522f, -1681f, -115f), (-1472f, -1636f, -100f), (-1510f, -1562f, -75f), (-1518f, -1513f, -75f), (-1533f, -1463f, -75f), (-1519f, -1238f, -75f),
                    (-1473f, -1151f, -75f), (-1407f, -1090f, -75f), (-1314f, -1050f, -75f), (-1220f, -1010f, -85f));
            }
            var m11 = (LapiforDirtMound)r.w.FindActor("LapiforDirtMound11");
            r.o.WriteLine($"well end: {r.Where}; mound 11 can dig {m11.CanDigMe(r.Hero)} dist {(r.Hero.Location - m11.Location).Size2D():0}");
        }
    }

    [SkippableFact]
    public void Ch2_LapiforsStatueTurnsHermioneIntoTheRabbitByInput()
    {
        var r = Start(_o);
        Assert.True(r.Played("6500SP2LapIntro"), "the challenge opens with 6500SP2LapIntro");
        Assert.Equal("Hermione", r.Hero?.Tag.ToString(), ignoreCase: true);
        var statue = Assert.IsType<LapiforsStatue>(r.w.FindActor("LapiforsStatue1"));
        Hp3InsideHubTests.NavWalk(r, statue, 60 * 30, "walk to the first Lapifors statue", () => r.Hero != null && (r.Hero.Location - statue.Location).Size2D() < 180f);
        CastAt(r, statue);
        r.Idle(60 * 3, () => r.Hero is LapiforPawn);
        r.o.WriteLine($"after the cast: {r.Where}; ctrl {r.controller.GetStateName()}; statue hidden {statue.bHidden}; unported {string.Join(", ", HP.Game.HP3.Unported.Calls().Where(kv => kv.Key.Contains("Lapifor") || kv.Key.Contains("Creature")).Select(kv => kv.Key + "x" + kv.Value))}");
        var rabbit = Assert.IsType<LapiforPawn>(r.Hero);
        Assert.Equal("PlayerHopping", r.controller.GetStateName().ToString());
        r.Idle(60 * 2);
        r.o.WriteLine($"rabbit {rabbit.GetStateName()} at {rabbit.Location} {rabbit.Physics}; scenes {string.Join(", ", r.Scenes)}");
        // Hop forward for two seconds.
        var start = rabbit.Location;
        for (int i = 0; i < 120; i++)
        {
            r.Step(new[] { new DeviceInput { aForward = 1f } });
            if (i % 20 == 0) r.o.WriteLine($"  hop {i}: {rabbit.GetStateName()} {rabbit.Location} v {rabbit.Velocity} frame {rabbit.Ue2GetAnimFrame():0.0} {rabbit.AnimSequence} acc {rabbit.Acceleration}");
        }
        r.o.WriteLine($"hopped {(rabbit.Location - start).Size2D():0} uu: {r.Where}");
        Assert.True((rabbit.Location - start).Size2D() > 100f, "the rabbit hops forward");
    }
}
