using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP2;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Net;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Co-op gather triggers (owner decision 2026-11-19, docs/specs/coop-rules.md §8; not the original): a player standing
/// in a party volume held for the rest of the party is frozen in place (turns and looks, does not move or jump); every
/// other player may teleport to him with the dedicated teleport button (DeviceButtons.CoopTeleport →
/// InputFrame.ExecCoopTeleport), after which the held volume fires as soon as the party is complete. HP1 Lev_Tut1
/// Trigger19 (the door that closes behind the party) and HP2 Entryhall_hub's level exits.
/// </summary>
public class CoopGatherTests
{
    readonly ITestOutputHelper _o;
    public CoopGatherTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    static DeviceInput Fwd => new DeviceInput { aForward = 1f };
    static DeviceInput Teleport => new DeviceInput { Buttons = DeviceButtons.CoopTeleport, Pressed = DeviceButtons.CoopTeleport };

    // ------------------------------------------------------------------------------------------------ HP1

    static SimHost Party(int players)
    {
        var w = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1");
        w.BeginPlay();
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s));
        var intro = (CutScene)w.FindActor("CutScene4");
        for (int t = 0; t < 9000 && (t < 100 || intro.bPlaying || ((baseHarry)host.PawnOf(0)).myHUD is baseHud hud && hud.bCutSceneMode); t++) Step(host);
        for (int t = 0; t < 30; t++) Step(host);
        return host;
    }

    /// <summary>One tick; slot s gets <paramref name="d"/>[s] (missing: nothing pressed).</summary>
    static void Step(SimHost host, params DeviceInput[] d)
    {
        var list = new List<DeviceInput>();
        for (int s = 0; s < 3; s++) list.Add(s < d.Length ? d[s] : default);
        host.Step(host.Tick, list);
    }

    static void Steps(SimHost host, int n, params DeviceInput[] d) { for (int i = 0; i < n; i++) Step(host, d); }

    static void PlaceAt(World w, Actor h, Vector loc)
    {
        Assert.True(w.FarMoveActor(h, loc, false, false), $"{h.ObjectName} does not fit at {loc}");
        h.Velocity = h.Acceleration = Vector.Zero;
    }

    /// <summary>
    /// Player 1 in Trigger19 (2 players): held and frozen — forward and jump do not move him, turning still turns him;
    /// player 2 keeps walking. Alone, the same trigger fires at once and nobody is ever frozen.
    /// </summary>
    [SkippableFact]
    public void PlayerAtAHeldGateIsFrozenButTurns()
    {
        var host = Party(2);
        var w = host.World;
        var trig = (Trigger)w.FindActor("Trigger19");
        var h1 = (baseHarry)host.PawnOf(0);
        var h2 = (baseHarry)host.PawnOf(1);
        PlaceAt(w, h1, trig.Location);
        Steps(host, 20);
        Assert.True(w.WaitingForParty(h1));
        Assert.True(h1.bCoopGatherFrozen, "frozen at the held gate");
        Assert.False(h2.bCoopGatherFrozen);
        var at = h1.Location;
        int yaw0 = h1.Rotation.Yaw;
        var at2 = h2.Location;
        Steps(host, 60, Fwd, Fwd);
        _o.WriteLine($"frozen player moved {(h1.Location - at).Size():0.00}, partner moved {(h2.Location - at2).Size():0}");
        Assert.True((h1.Location - at).Size2D() < 1f, "forward does not move a frozen player");
        Assert.True((h2.Location - at2).Size2D() > 60f, "the partner walks");
        Steps(host, 1, new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump });
        Steps(host, 20);
        Assert.True(Math.Abs(h1.Location.Z - at.Z) < 2f, "no jump");
        Steps(host, 30, new DeviceInput { aTurn = 1f });
        Assert.NotEqual(yaw0, h1.Rotation.Yaw);
        Assert.True((h1.Location - at).Size2D() < 1f, "turning in place");
        Assert.True(w.WaitingForParty(h1) && h1.bCoopGatherFrozen, "still held and frozen");

        var solo = Party(1);
        var s1 = (baseHarry)solo.PawnOf(0);
        PlaceAt(solo.World, s1, solo.World.FindActor("Trigger19").Location);
        Steps(solo, 20, Fwd);
        Assert.False(s1.bCoopGatherFrozen, "one player: never frozen (the original)");
        Assert.False(solo.World.FindActor("Trigger19").bCollideActors, "one player: the one-shot trigger fired at once");
    }

    /// <summary>
    /// 3 players: player 1 frozen in Trigger19; player 2's teleport puts him beside player 1 (the door still waits for
    /// player 3); player 3's teleport completes the party — the door moves, nobody is frozen, everybody walks.
    /// A teleport with nobody waiting does nothing; a frozen player's own teleport does nothing.
    /// </summary>
    [SkippableFact]
    public void TeleportBringsThePartyAndTheGateFires()
    {
        var host = Party(3);
        var w = host.World;
        var trig = (Trigger)w.FindActor("Trigger19");
        var door = (Mover)w.FindActor("Mover19");
        bool Moved() => door.bInterpolating || door.KeyNum != 0;
        var p = new[] { (baseHarry)host.PawnOf(0), (baseHarry)host.PawnOf(1), (baseHarry)host.PawnOf(2) };
        // nobody waits: a teleport changes nothing
        var at2 = p[1].Location;
        Steps(host, 1, default, Teleport);
        Steps(host, 2);
        Assert.True((p[1].Location - at2).Size() < 1f, "no teleport target");

        PlaceAt(w, p[0], trig.Location);
        Steps(host, 20);
        Assert.True(p[0].bCoopGatherFrozen);
        Assert.Equal(0, w.CoopTeleportTargetSlot(p[1]));
        Assert.Equal(0, w.CoopTeleportTargetSlot(p[2]));
        Assert.Equal(-1, w.CoopTeleportTargetSlot(p[0]));
        float far3 = (p[2].Location - trig.Location).Size2D();
        Assert.True(far3 > trig.CollisionRadius + World.CoopPartyMargin + 40f, "player 3 starts away");
        Steps(host, 1, Teleport);   // the frozen player's own teleport: nothing
        Assert.True((p[0].Location - trig.Location).Size2D() < trig.CollisionRadius + 1f);

        Steps(host, 1, default, Teleport);
        _o.WriteLine($"player 2 after teleport: {(p[1].Location - p[0].Location).Size2D():0} from player 1");
        Assert.True((p[1].Location - p[0].Location).Size2D() < 100f, "player 2 beside player 1");
        Assert.Equal(p[0].Rotation.Yaw, p[1].Rotation.Yaw);
        Steps(host, 5);
        Assert.False(Moved(), "player 3 is still away");
        Assert.True(p[0].bCoopGatherFrozen);

        Steps(host, 1, default, default, Teleport);
        Steps(host, 2);
        _o.WriteLine($"player 3 after teleport: {(p[2].Location - p[0].Location).Size2D():0} from player 1; door moved {Moved()}");
        Assert.True(Moved(), "the whole party is there: the door closes behind it");
        Assert.False(trig.bCollideActors);
        Steps(host, 2);
        foreach (var h in p) Assert.False(h.bCoopGatherFrozen, $"{h.ObjectName} free");
        var at1 = p[0].Location;
        Steps(host, 40, Fwd);
        Assert.True((p[0].Location - at1).Size2D() > 40f, "player 1 walks again");
    }

    /// <summary>Lockstep: a snapshot taken while player 1 is frozen resumes byte-identically through a teleport.</summary>
    [SkippableFact]
    public void SnapshotWhileFrozenResumesIdentically()
    {
        var host = Party(2);
        var w = host.World;
        PlaceAt(w, host.PawnOf(0), w.FindActor("Trigger19").Location);
        Steps(host, 20, Fwd, Fwd);
        var bytes = Snapshot.Save(w);
        var host2 = Party(2);
        Snapshot.Restore(host2.World, bytes);
        Assert.True(((baseHarry)host2.PawnOf(0)).bCoopGatherFrozen);
        for (int i = 0; i < 40; i++)
        {
            var d = new[] { Fwd, i == 10 ? Teleport : Fwd };
            Step(host, d); Step(host2, d);
        }
        Assert.Equal(Snapshot.Save(w), Snapshot.Save(host2.World));
    }

    [SkippableFact]
    public void PredictedGuestObeysHostGatherFreezeUntilRelease()
    {
        var host = Party(2);
        var world = host.World;
        var guest = (baseHarry)host.PawnOf(1);
        PlaceAt(world, guest, world.FindActor("Trigger19").Location);
        Steps(host, 20);
        Assert.True(guest.bCoopGatherFrozen);

        var mirror = Party(2).World;
        var slots = new[] { 1 };
        var predictor = new ClientPredictor(mirror, slots) { Exclude = PredictionTests.Hp1Exclude(slots) };
        predictor.Seed(Snapshot.Save(world));
        var predictedGuest = predictor.Set.OfType<baseHarry>().Single();
        var initialLocation = predictedGuest.Location;
        int initialYaw = predictedGuest.Rotation.Yaw;
        var walkingAndTurning = new DeviceInput { aForward = 1f, aTurn = 1f };
        var jump = DeviceButtons.Jump;
        predictor.PredictTick(new[] { new DeviceInput { aForward = 1f, Buttons = jump, Pressed = jump } });
        for (int t = 0; t < 20; t++) predictor.PredictTick(new[] { walkingAndTurning });
        Assert.True((predictedGuest.Location - initialLocation).Size() < 2f, "the predicted guest stays at the gate");
        Assert.NotEqual(initialYaw, predictedGuest.Rotation.Yaw);

        Step(host, Teleport);
        Assert.False(guest.bCoopGatherFrozen);
        var hostSet = new List<Actor>();
        PredictedSet.Build(world, slots, hostSet, predictor.Exclude);
        predictor.Reconcile((int)world.FrameCount, Snapshot.SaveActorSet(world, hostSet));
        Assert.False(predictedGuest.bCoopGatherFrozen);
        Assert.True(mirror.GetInput(1).aBaseY > 0f, "the released gate no longer suppresses the guest's input");
    }

    // ------------------------------------------------------------------------------------------------ HP2

    /// <summary>
    /// HP2 Entryhall_hub, 2 players (the hub-exit scenario of Hp2CoopRulesTests): player 1 in an open level exit is held
    /// and frozen (forward does not move him); the partner's teleport brings him there and the travel starts.
    /// </summary>
    [SkippableFact]
    public void Hp2HubExitFreezesThenTheTeleportedPartnerCompletesTheParty()
    {
        var game = TestData.RequireHP2();
        var t = H24TransitionTests.Leg("Transition", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE010", ["PreviousLevelName"] = "Grandstaircase_hub" }, 40, 1300, null);
        var travel = Hp2LevelFlow.CaptureTravel((PlayerPawn)t.Host.PawnOf(0), H22FlowTests.Registry(game));
        PlayerPawn guest = null;
        string exitName = null;
        Vector frozenAt = default;
        int frozenTicks = 0, travelTick = 0;
        float frozenDrift = 0f;
        var eh = H24TransitionTests.Leg("Entryhall_hub", travel, 1196, 2700, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1197] = r => { Assert.True(r.Host.AddPlayer(1)); guest = r.Host.PawnOf(1); },
            [2300] = r =>
            {
                var lead = r.Host.PawnOf(0);
                foreach (var x in r.World.AllActors<HP.Game.HP2.hgame.TriggerChangeLevel>())
                    if (x.IsInState("Waiting") && x.bCollideActors && (guest.Location - x.Location).Size2D() > x.CollisionRadius + World.CoopPartyMargin + 100f
                        && Hp2CoopRulesTests.PutInside(r.World, lead, x)) { exitName = x.ObjectName.ToString(); break; }
                Assert.NotNull(exitName);
            },
        }, (r, f) =>
        {
            var lead = r.Host.PawnOf(0);
            if (f == 2320) frozenAt = lead.Location;
            if (f > 2320 && f < 2420 && lead.bCoopGatherFrozen)
            {
                frozenTicks++;
                frozenDrift = Math.Max(frozenDrift, (lead.Location - frozenAt).Size2D());
            }
            if (travelTick == 0 && Hp2LevelFlow.PendingTravel(r.World) != null) travelTick = f;
        }, input: f => f > 2320 && f < 2420 ? new List<DeviceInput> { Fwd, Fwd } : f == 2420 ? new List<DeviceInput> { Fwd, Teleport } : null);
        _o.WriteLine($"exit {exitName}: frozen {frozenTicks} ticks (drift {frozenDrift:0.00} uu) under forward input; travel at {travelTick} ({eh.Travel})");
        Assert.True(frozenTicks >= 90, $"frozen {frozenTicks}");
        Assert.True(frozenDrift < 1f, $"drift {frozenDrift}");
        Assert.InRange(travelTick, 2420, 2432);
    }
}
