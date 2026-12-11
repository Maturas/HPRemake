using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Collision;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.2: the HP3 hero controller (kwGame.KWHeroController / HGame.HPHeroController, HarryController), its BaseCam,
/// the hero pawn basics (KWPawn movement, jumps), party switching and co-op heroes (H3D1) — docs/milestones/H3.2.md.
/// Deterministic walks/jumps on several maps; no goldens exist for HP3 (no reference launcher yet, H3.md §4).
/// Skips without HP3\.
/// </summary>
public class Hp3HeroTests
{
    readonly ITestOutputHelper _o;
    public Hp3HeroTests(ITestOutputHelper o) { _o = o; }

    const float Dt = SimHost.TickSeconds;

    static World Load(string map, out SimHost host, int players = 1)
    {
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map, cutScenes: false);
        w.BeginPlay();
        host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s), $"{map}: slot {s} could not join");
        return w;
    }

    static DeviceInput[] In(params DeviceInput[] d) => d;
    static float Yaw(Rotator r) => (r.Yaw & 65535) * 360f / 65536f;
    static int YawDiff(int a, int b) { int d = (a - b) & 65535; return d > 32767 ? d - 65536 : d; }

    /// <summary>HP3's bindings (defuser.ini): W = aBaseY Speed 1200, A/D = aStrafe 1200, arrows = aArrowRight
    /// SpeedBase 0.9 — all × 20/dt by UInput::ReadInput.</summary>
    [Fact]
    public void Hp3InputBindings()
    {
        var f = InputMapping.ToKwUe2(new DeviceInput { aForward = 1f, aStrafe = -1f, aTurn = 1f, MouseX = 10f }, Dt);
        Assert.InRange(f.aBaseY, 23999f, 24001f);
        Assert.InRange(f.aStrafe, -24001f, -23999f);
        Assert.InRange(f.aArrowRight, 1079.9f, 1080.1f);
        Assert.Equal(0f, f.aBaseX);
        Assert.InRange(f.aMouseX, 719.9f, 720.1f);
        // HP1's mapping is unchanged.
        Assert.InRange(InputMapping.ToUE1(new DeviceInput { aForward = 1f }, Dt).aBaseY, 6000f, 6000.001f);
    }

    /// <summary>
    /// Login (KWGame.Login): player 1 gets the hero's DefaultPlayerControllerClass (HarryController) in PlayerWalking,
    /// possessing the bIsMainPlayer pawn (harry = Level.PlayerHeroActor); the controller's BaseCam (HPCam) starts in
    /// StateStandardCam behind harry at the hero camera set's distance (HPHeroPawn.CameraSetStandard: 170) and the
    /// look-at offset (−15, 0, 65).
    /// </summary>
    [SkippableTheory]
    [InlineData("HP3_Adv1Express")]
    [InlineData("HP3_InsideHub")]
    [InlineData("HP3_COMC")]
    [InlineData("HP3_GroundsDada")]
    public void Hp3HeroControllerAndCameraStart(string map)
    {
        var w = Load(map, out var host);
        var c = Assert.IsType<HarryController>(host.ControllerOf(0));
        var harry = Assert.IsType<harry>(c.Pawn);
        Assert.Same(harry, w.Level.PlayerHeroActor);
        Assert.Same(c, harry.Controller);
        Assert.Equal("PlayerWalking", c.GetStateName().ToString());
        var cam = c.Camera;
        Assert.NotNull(cam);
        Assert.Same(c, cam.Player);
        Assert.Equal("StateStandardCam", cam.GetStateName().ToString());
        Assert.Same(harry, cam.GetCurrentTargetActor());
        Assert.Equal(170f, cam.CurrentSet.fLookAtDistance);
        for (int i = 0; i < 60; i++) host.Step(host.Tick, null);
        float d = (cam.Location - cam.CamTarget.Location).Size();
        _o.WriteLine($"{map}: camera {d:0.0} from its target, yaw cam {Yaw(cam.Rotation):0.0} harry {Yaw(harry.Rotation):0.0}, pitch {cam.Rotation.Pitch}");
        Assert.InRange(d, 1f, 171f);   // pulled in by walls (CheckCollisionWithWorld may go below 30)/the view cone, never beyond the set
        Assert.InRange(harry.Physics, EPhysics.PHYS_Walking, EPhysics.PHYS_Walking);
    }

    /// <summary>
    /// Walking (KWHeroController.PlayerWalking: camera axes): forward moves harry along the camera's yaw at the hero's
    /// ground speed (HPCharacter GroundRunSpeed 320) after AccelRate 1348; the pawn turns to the camera yaw
    /// (APawn::physicsRotation, smooth turn); the camera's pitch snaps toward −1500 while walking
    /// (HPHeroController.bShouldSnapRotation). Strafing moves sideways; turning (arrow keys → aArrowRight → savedATurn)
    /// turns the camera and the hero. Two runs are identical tick by tick.
    /// </summary>
    [SkippableTheory]
    [InlineData("HP3_InsideHub")]
    [InlineData("HP3_Adv1Express")]
    [InlineData("HP3_GroundsDada")]
    public void Hp3HeroWalksAlongTheCameraDeterministically(string map)
    {
        string Run(out Vector moved, out float maxSpeed, out int pitch, out int yawErr, out float sideways, out int turned)
        {
            var w = Load(map, out var host);
            var c = (KWHeroController)host.ControllerOf(0);
            var harry = c.Pawn;
            for (int i = 0; i < 20; i++) host.Step(host.Tick, null);
            var start = harry.Location;
            var camYaw = c.Camera.Rotation.Yaw;
            maxSpeed = 0f;
            var trace = new System.Text.StringBuilder();
            for (int i = 0; i < 90; i++)
            {
                host.Step(host.Tick, In(new DeviceInput { aForward = 1f }));
                maxSpeed = Math.Max(maxSpeed, new Vector(harry.Velocity.X, harry.Velocity.Y, 0).Size());
                trace.Append(harry.Location).Append(harry.Rotation).Append(c.Camera.Rotation).Append(';');
            }
            moved = harry.Location - start;
            pitch = c.Camera.Rotation.Pitch;
            yawErr = Math.Abs(YawDiff(harry.Rotation.Yaw, c.Camera.Rotation.Yaw));
            // along the start camera yaw?
            var fwd = new Rotator(0, camYaw, 0).Vector();
            var p0 = harry.Location;
            for (int i = 0; i < 30; i++) host.Step(host.Tick, null);   // stop
            var right = new Rotator(0, c.Camera.Rotation.Yaw, 0);
            GetAxes(right, out _, out var Y);
            var s0 = harry.Location;
            for (int i = 0; i < 40; i++) host.Step(host.Tick, In(new DeviceInput { aStrafe = 1f }));
            sideways = Vector.Dot(harry.Location - s0, Y);
            int y0 = c.Camera.Rotation.Yaw;
            for (int i = 0; i < 60; i++) host.Step(host.Tick, In(new DeviceInput { aTurn = 1f }));
            turned = YawDiff(c.Camera.Rotation.Yaw, y0);
            trace.Append(harry.Location).Append(harry.Rotation);
            _o.WriteLine($"{map}: moved {moved.Size2D():0.0} (along camera {Vector.Dot(moved, fwd) / Math.Max(1f, moved.Size2D()):0.000}), max speed {maxSpeed:0.0}, cam pitch {pitch}, pawn-cam yaw {yawErr}, strafe {sideways:0.0}, turned {turned}, pawn yaw after turn {YawDiff(harry.Rotation.Yaw, c.Camera.Rotation.Yaw)}");
            Assert.True(Vector.Dot(moved, fwd) > 0.9f * moved.Size2D(), "not along the camera");
            return trace.ToString();
        }
        var a = Run(out var moved, out var maxSpeed, out var pitch, out var yawErr, out var side, out var turned);
        Assert.True(moved.Size2D() > 80f, moved.ToString());   // Ron/Hermione and walls stand in the way on some maps
        Assert.InRange(maxSpeed, 300f, 340f);
        Assert.InRange(pitch, -1600, -200);       // snapping toward rSnapRotation.Pitch −1500
        Assert.InRange(yawErr, 0, 600);
        Assert.True(side > 10f, side.ToString());   // the heroes and walls stand close on some maps
        Assert.True(turned > 4000, turned.ToString());
        var b = Run(out _, out _, out _, out _, out _, out _);
        Assert.Equal(a, b);
    }

    static void GetAxes(Rotator r, out Vector X, out Vector Y) { UScript.GetAxes(r, out X, out Y, out _); }

    /// <summary>
    /// Jumping (KWPawn.DoJump_Player → DoJump → Engine.Pawn.DoJump): JumpZ = sqrt(2·fJumpHeight·800) = 320 (SetJumpVars),
    /// the apex at about fJumpHeight 64 above the start, horizontal speed × fJumpDistScalar (fJumpDist 192 /
    /// (2·GroundSpeed·JumpZ/800) = 0.75); landing → walking, bJumped cleared; the apex notification (NotifyJumpApex)
    /// fires once per jump and is re-armed on landing (PlayLanded).
    /// </summary>
    [SkippableTheory]
    [InlineData("HP3_InsideHub")]
    [InlineData("HP3_Infirmary")]
    public void Hp3HeroJumpsAndLands(string map)
    {
        var w = Load(map, out var host);
        var c = (KWHeroController)host.ControllerOf(0);
        var harry = (KWPawn)c.Pawn;
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Assert.Equal(EPhysics.PHYS_Walking, harry.Physics);
        Assert.InRange(harry.JumpZ, 319.9f, 320.1f);
        Assert.InRange(harry.fJumpDistScalar, 0.749f, 0.751f);
        float z0 = harry.Location.Z, apex = z0;
        host.Step(host.Tick, In(new DeviceInput { Pressed = DeviceButtons.Jump, Buttons = DeviceButtons.Jump }));
        Assert.Equal(EPhysics.PHYS_Falling, harry.Physics);
        Assert.True(harry.bJumped);
        int ticks = 1;
        while (harry.Physics == EPhysics.PHYS_Falling && ticks < 200)
        {
            host.Step(host.Tick, null);
            apex = Math.Max(apex, harry.Location.Z);
            ticks++;
        }
        _o.WriteLine($"{map}: apex {apex - z0:0.00} above the start, landed after {ticks} ticks, apex flag {c.bNotifyApex}");
        Assert.Equal(EPhysics.PHYS_Walking, harry.Physics);
        Assert.InRange(apex - z0, 58f, 66f);
        Assert.InRange(ticks, 40, 56);            // 2·JumpZ/g = 0.8 s
        Assert.False(harry.bJumped);
        Assert.True(c.bNotifyApex);               // re-armed by PlayLanded
        // A running jump keeps 0.75 of the ground speed.
        for (int i = 0; i < 60; i++) host.Step(host.Tick, In(new DeviceInput { aForward = 1f }));
        float v0 = new Vector(harry.Velocity.X, harry.Velocity.Y, 0).Size();
        host.Step(host.Tick, In(new DeviceInput { aForward = 1f, Pressed = DeviceButtons.Jump, Buttons = DeviceButtons.Jump }));
        float v1 = new Vector(harry.Velocity.X, harry.Velocity.Y, 0).Size();
        _o.WriteLine($"running jump: {v0:0.0} → {v1:0.0}");
        if (v0 > 20f) Assert.InRange(v1 / v0, 0.70f, 0.80f);
    }

    /// <summary>
    /// Party switching (KWHeroController.SwitchControlToPawn → KWPawn.SwitchControlToPawn → SwitchToPawn): the player
    /// controller possesses Ron, Level.PlayerHeroActor and bIsMainPlayer move to him, harry is left without a player controller
    /// (H3.3: placed heroes have AI controllers now), the camera re-targets Ron; input now moves Ron only.
    /// </summary>
    [SkippableFact]
    public void Hp3PartySwitchHandsControlToRon()
    {
        var w = Load("HP3_InsideHub", out var host);
        var c = (KWHeroController)host.ControllerOf(0);
        var harry = (KWPawn)c.Pawn;
        for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
        var ron = w.Actors.OfType<Ron>().OrderBy(r => (r.Location - harry.Location).SizeSquared()).First();
        c.SCTP(ron.Tag);
        Assert.Same(ron, c.Pawn);
        Assert.Same(c, ron.Controller);
        Assert.False(harry.Controller is PlayerController);   // H3.3: Ron's AI controller (if the switch hands it over) or none
        Assert.Same(ron, w.Level.PlayerHeroActor);
        Assert.True(ron.bIsMainPlayer);
        Assert.False(harry.bIsMainPlayer);
        Assert.Same(ron, c.Camera.GetCurrentTargetActor());
        var h0 = harry.Location; var r0 = ron.Location;
        for (int i = 0; i < 60; i++) host.Step(host.Tick, In(new DeviceInput { aForward = 1f }));
        _o.WriteLine($"Ron moved {(ron.Location - r0).Size2D():0.0}, harry {(harry.Location - h0).Size2D():0.0}");
        Assert.True((ron.Location - r0).Size2D() > 30f);
        Assert.True((harry.Location - h0).Size2D() < 1f);
        // and back
        c.SCTP(harry.Tag);
        Assert.Same(harry, c.Pawn);
        Assert.Same(harry, w.Level.PlayerHeroActor);
        Assert.False(ron.Controller is PlayerController);
    }

    /// <summary>
    /// Co-op (H3D1, not the original): players 2 and 3 join as Ron and Hermione, each with an own HarryController and
    /// BaseCam that follows their hero; each player's input moves only their hero; a party switch to a hero another
    /// player plays only changes the leader; a player who leaves frees the hero and takes the camera along. The world
    /// with three players round-trips through a snapshot and steps identically afterwards.
    /// </summary>
    [Fact]
    public void Hp3JoiningHeroSpawnsOnThePlatformBesideTheLead()
    {
        var world = new World { EngineVersion = 129 };
        var level = world.CreateLevelInfo();
        var platform = world.AddLevelActor(new Actor
        {
            CollideType = ECollideType.CT_Box,
            bStatic = true, bWorldGeometry = true, bCollideActors = true, bBlockActors = true, bBlockPlayers = true,
            CollisionRadius = 40f, CollisionWidth = 40f, CollisionHeight = 10f,
        });
        var lead = world.AddLevelActor(new harry
        {
            Physics = EPhysics.PHYS_Walking, Location = new Vector(0f, -25f, 32f),
            CollisionRadius = 10f, CollisionHeight = 20f, Health = 100,
        });
        var guest = world.AddLevelActor(new Ron
        {
            bInCurrentGameState = true, Location = new Vector(30f, 0f, 32f),
            CollisionRadius = 10f, CollisionHeight = 20f, Health = 100,
        });
        level.PlayerHeroActor = lead;

        bool AbovePlatform(Pawn pawn, Vector position) =>
            !world.SingleLineCheck(out var floor, pawn, position - new Vector(0f, 0f, 20f),
                position, TraceFlags.World, pawn.GetCylinderExtent()) && floor.Actor == platform;

        Assert.True(AbovePlatform(lead, lead.Location));
        Assert.False(AbovePlatform(guest, new Vector(0f, -55f, 32f)));
        Assert.Same(guest, Hp3Coop.HeroFor(world, 1));
        Assert.True(AbovePlatform(guest, guest.Location), $"Guest spawn at {guest.Location} has no floor");
        Assert.NotEqual(lead.Location, guest.Location);
    }

    [SkippableTheory]
    [InlineData("HP3_Adv1Express")]
    [InlineData("HP3_InsideHub")]
    [InlineData("HP3_GroundsDada")]
    public void Hp3ThreePlayersJoinAsHarryRonAndHermione(string map)
    {
        var w = Load(map, out var host, players: 3);
        var c = Enumerable.Range(0, 3).Select(s => (KWHeroController)host.ControllerOf(s)).ToArray();
        Assert.IsType<harry>(c[0].Pawn);
        Assert.IsType<Ron>(c[1].Pawn);
        Assert.IsType<Hermione>(c[2].Pawn);
        Assert.Equal(3, c.Select(x => x.Camera).Distinct().Count());
        for (int s = 0; s < 3; s++)
        {
            Assert.Same(c[s], c[s].Camera.Player);
            Assert.Equal("PlayerWalking", c[s].GetStateName().ToString());
        }
        Assert.False(host.AddPlayer(1));   // taken
        for (int i = 0; i < 20; i++) host.Step(host.Tick, null);
        for (int s = 0; s < 3; s++) Assert.Same(c[s].Pawn, c[s].Camera.GetCurrentTargetActor());
        var p0 = c.Select(x => x.Pawn.Location).ToArray();
        // Player 2 alone walks.
        for (int i = 0; i < 60; i++) host.Step(host.Tick, In(default, new DeviceInput { aForward = 1f }, default));
        var d = c.Select((x, s) => (x.Pawn.Location - p0[s]).Size2D()).ToArray();
        _o.WriteLine($"{map}: moved harry {d[0]:0.0}, Ron {d[1]:0.0}, Hermione {d[2]:0.0}");
        Assert.True(d[1] > 30f);
        Assert.True(d[0] < 1f && d[2] < 1f);
        Assert.Same(c[1].Pawn, c[1].Camera.GetCurrentTargetActor());

        // Snapshot with three players: save → restore → save identical; both worlds step the same.
        var bytes = host.Snapshot();
        var w2 = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map, cutScenes: false);
        Snapshot.Restore(w2, bytes);
        Assert.True(bytes.AsSpan().SequenceEqual(Snapshot.Save(w2)));
        var host2 = HP.Coverage.MapSmoke.Host(w2, Unreal.Formats.Core.GameId.HP3);
        var input = In(new DeviceInput { aForward = 1f }, new DeviceInput { aStrafe = 1f }, new DeviceInput { aTurn = 1f, aForward = 1f });
        for (int i = 0; i < 30; i++) { host.Step(host.Tick, input); host2.Step(host2.Tick, input); }
        Assert.True(Snapshot.Save(w).AsSpan().SequenceEqual(Snapshot.Save(w2)), "restored 3-player world diverged");

        // Switching to Ron (player 2's hero) makes player 2 the leader; nobody changes pawns.
        var ron = c[1].Pawn;
        c[0].SCTP(ron.Tag);
        Assert.IsType<harry>(c[0].Pawn);
        Assert.Same(ron, c[1].Pawn);
        Assert.Same(ron, w.Level.PlayerHeroActor);
        Assert.True(ron.bIsMainPlayer);
        for (int i = 0; i < 5; i++) host.Step(host.Tick, null);
        Assert.Same(c[0].Pawn, c[0].Camera.GetCurrentTargetActor());   // player 1 keeps their own view
        // Player 3 leaves.
        var hermione = c[2].Pawn;
        var cam3 = c[2].Camera;
        host.RemovePlayer(2);
        Assert.Null(host.ControllerOf(2));
        Assert.Null(hermione.Controller);
        Assert.True(cam3.bDeleteMe);
        for (int i = 0; i < 5; i++) host.Step(host.Tick, null);
        Assert.True(host.AddPlayer(2));   // and joins again
        Assert.Same(hermione, host.ControllerOf(2).Pawn);
    }

    /// <summary>Co-op heroes on every map that places Ron and Hermione: players 2–3 can join (H3D1), and the world steps
    /// 120 ticks with three players walking without exceptions or lost pawns.</summary>
    [SkippableFact]
    public void Hp3CoopJoinsOnEveryMapWithTheHeroes()
    {
        int maps = 0, joined2 = 0, joined3 = 0;
        var lines = new List<string>();
        foreach (var map in HP.Coverage.Hp3Report.AllMaps(TestData.RequireHP3()))
        {
            var w = Load(map, out var host, players: 0);
            if (!host.AddPlayer(0)) { lines.Add($"{map}: no player 1"); continue; }
            maps++;
            bool p2 = host.AddPlayer(1), p3 = host.AddPlayer(2);
            if (p2) joined2++;
            if (p3) joined3++;
            var input = In(new DeviceInput { aForward = 1f }, new DeviceInput { aForward = 1f, aTurn = 0.5f }, new DeviceInput { aStrafe = 1f });
            for (int i = 0; i < 120; i++) host.Step(host.Tick, input);
            for (int s = 0; s < 3; s++)
                if (host.ControllerOf(s) is KWHeroController kc) Assert.True(kc.Pawn != null && !kc.Pawn.bDeleteMe || kc.Pawn == null && s == 0 && map == "HP3_FA2Hermione", $"{map} slot {s}");
            lines.Add($"{map}: Ron {(p2 ? "joined" : "-")}, Hermione {(p3 ? "joined" : "-")}");
        }
        foreach (var l in lines) _o.WriteLine(l);
        _o.WriteLine($"{maps} maps with player 1; Ron joined on {joined2}, Hermione on {joined3}");
        Assert.True(joined2 >= 18 && joined3 >= 20, $"{joined2}/{joined3}");
    }
}
