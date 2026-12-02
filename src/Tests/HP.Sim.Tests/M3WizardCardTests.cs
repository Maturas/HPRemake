using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// The Famous Wizard card of Lev_Tut1 (M3 finish, item 2): HPBase.SpawnThingy spawns HProps.WCDumbldore
/// (WizardCardCut's TRIGGER SpawnWizardCard); HProps.WizzardCardIcon falls/bounces/settles, Harry collects it
/// (baseHarry.addcard, Harry.PickingUpWizardCard, BaseCam.RotateAroundHarry), the card rises and bursts.
/// No golden trace covers the card (hp1-tut1-traces.md §7: the middle of Lev_Tut1 is not traced): behaviour tests.
/// </summary>
public class M3WizardCardTests
{
    readonly ITestOutputHelper _o;
    public M3WizardCardTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void SpawnedCardBouncesSettlesAndIsCollected()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var cam = h.Cam;
        h.TriggerEvent("SpawnWizardCard", h, h);
        var card = w.AllActors<WCDumbldore>().Single();
        var sounds = w.Events.Where(e => e.Kind == SimEventKind.PlaySound && e.Source == card).ToList();
        Assert.Contains(sounds, e => e.Asset == "HPSounds.magic_sfx.pickup_wizardcard" && e.Slot == SoundSlot.Talk);
        Assert.Contains(sounds, e => e.Asset == "HPSounds.magic_sfx.pickups.wizardcard_rotate" && e.Slot == SoundSlot.Misc);
        // Spawned sends it to bouncing, but SetInitialState (after PostBeginPlay) puts it into its auto state wait;
        // wait.Tick sees bBouncingState and returns it to bouncing on its first tick (why the flag exists).
        Assert.True(card.IsInState("wait"), card.GetStateName().Text);
        Assert.True(card.bBouncingState);
        Assert.Equal(EPhysics.PHYS_Falling, card.Physics);
        Assert.Single(w.AllActors<HP.Game.HP1.HPParticle.WizCard_Explo>());
        Assert.Single(w.AllActors<HP.Game.HP1.HPParticle.Spawn_flash_1>());
        // SpawnThingy0 sits 20.5 above the card room floor; the card (30 high) does not fit there and ULevel::SpawnActor's
        // FindSpot lifts it out of the floor, so it rests on it: the first bounce settles it (bouncing → wait).
        var start = card.Location;
        Assert.True(start.Z > ((Actor)w.FindActor("SpawnThingy0")).Location.Z);   // lifted by FindSpot
        MagicHarness.Run(w, 1);
        Assert.False(card.bBouncingState);                  // wait.Tick sent it to bouncing; the bounce settled it
        Assert.True(card.IsInState("wait"), card.GetStateName().Text);
        Assert.Equal(start, card.Location);
        Assert.Equal(101, card.ID);                          // WCDumbldore.PostBeginPlay
        Assert.Equal("Albus Dumbledore", card.WizardName);

        // It spins (50000 yaw/s) and settles: a bounce that does not move it any more → wait.
        int yaw0 = card.Rotation.Yaw;
        int ticks = 0;
        while (!card.IsInState("wait") && ticks < 600) { MagicHarness.Run(w, 1); ticks++; }
        _o.WriteLine($"settled after {ticks} ticks at {card.Location}");
        Assert.True(card.IsInState("wait"), "card did not settle");
        MagicHarness.Run(w, 10);
        Assert.Equal((yaw0 + 10 * 833) & 0xffff, card.Rotation.Yaw & 0xffff);   // Int(Yaw + 50000·dt) = +833 per tick

        // Harry walks into it from 80 units away, from a side inside the room (−X is behind the wall).
        Vector spot = default;
        int yaw = 0;
        foreach (var (dx, dy, yw) in new[] { (80f, 0f, 32768), (0f, 80f, -16384), (0f, -80f, 16384), (-80f, 0f, 0) })
        {
            var p = new Vector(card.Location.X + dx, card.Location.Y + dy, card.Location.Z + 20f);
            if (w.Model.PointRegion(w.Level, p).ZoneNumber != 0 && card.FastTrace(card.Location, p)) { spot = p; yaw = yw; break; }
        }
        Assert.NotEqual(default, spot);
        MagicHarness.Place(w, h, spot, yaw);
        MagicHarness.Run(w, 30);   // land
        Assert.False(h.bDeleteMe);
        int before = h.getNumCards();
        float groundSpeed = h.GroundSpeed;
        var fwd = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, MagicHarness.Dt);
        int t = 0;
        while (!card.IsInState("Rising") && t < 120)
        {
            MagicHarness.Run(w, 1, fwd);
            t++;
            if (t % 10 == 0) _o.WriteLine($"{t} harry {h.Location} {h.GetStateName()} del={h.bDeleteMe} zone={h.Region.ZoneNumber} phys={h.Physics} aF={h.aForward} V={h.Velocity} card {card.Location} {card.GetStateName()} dist {(h.Location - card.Location).Size()}");
        }
        Assert.True(card.IsInState("Rising"), "Harry did not collect the card");
        Assert.Equal(before + 1, h.getNumCards());
        Assert.True(h.WizardCards[0].bHasCard);             // ID 101 is entry 0 of baseHarry.WizardCards
        Assert.True(h.IsInState("PickingUpWizardCard"));
        Assert.Equal((Name)"PlayerWalking", h.LastState);
        Assert.False(card.bCollideActors);
        Assert.Contains(w.Events, e => e.Kind == SimEventKind.PlaySound && e.Asset == "HPSounds.magic_sfx.pickups.pickup_wizardcard2");
        Assert.Contains(w.Events, e => e.Kind == SimEventKind.StopSound && e.Asset == "HPSounds.magic_sfx.pickups.wizardcard_rotate");

        // Next tick: Harry's state code stops him and plays the collect animation; the camera circles him.
        MagicHarness.Run(w, 1, fwd);
        Assert.Equal(0f, h.GroundSpeed);
        Assert.Equal(groundSpeed, h.fOldGroundSpeed);
        Assert.Equal((Name)"wizardcardcollect", h.AnimSequence);
        Assert.True(cam.IsInState("RotateAroundHarry"));
        var startZ = card.StartPoint.Z;

        // The card rises fHeight (50) in fTimeToTargetPoint (3.2 s), waits fTimeToWait (3 s), bursts.
        MagicHarness.Run(w, 200);
        Assert.InRange(card.Location.Z - startZ, 50f, 50.3f);   // the last rise step overshoots (fTimeToTargetPoint < 0): 50·(3.2+dt)/3.2
        int k = 0;
        while (!card.bDeleteMe && k < 400) { MagicHarness.Run(w, 1); k++; }
        Assert.True(card.bDeleteMe);
        // The burst was spawned (a short particle burst may already be gone again: count the spawned names).
        Assert.True(w.ClassUnique.TryGetValue("WizCard_Explo2", out var n2) && n2 >= 1);
        Assert.True(card.SpinFX == null || card.SpinFX.bDeleteMe || card.SpinFX.ParticlesMax == card.SpinFX.ParticlesEmitted);   // Shutdown

        // The collect animation ends (AnimEnd): speed, camera and Harry's state are back.
        int m = 0;
        while (h.IsInState("PickingUpWizardCard") && m < 1200) { MagicHarness.Run(w, 1); m++; }
        _o.WriteLine($"collect animation ended {m} ticks after the card; anim {h.AnimSequence} frame {h.AnimFrame} rate {h.AnimRate}");
        Assert.True(h.IsInState("PlayerWalking"), h.GetStateName().Text);
        Assert.Equal(groundSpeed, h.GroundSpeed);
        Assert.True(cam.IsInState("Standardstate"), cam.GetStateName().Text);
    }

    /// <summary>A card dropped from 150 above the card room floor bounces (halved, mirrored velocity) until a bounce no
    /// longer moves it, then waits.</summary>
    [SkippableFact]
    public void DroppedCardBouncesUntilItSettles()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var st = w.FindActor("SpawnThingy0");
        var card = (WCPotter)w.SpawnActor(typeof(WCPotter), null, default, st.Location + new Vector(0, 0, 150), default, null);
        Assert.Equal(100, card.ID);
        int bouncingTicks = 0, ticks = 0;
        float minVz = 0f;
        bool wentUp = false;
        while (ticks < 600 && (ticks < 2 || !card.IsInState("wait")))
        {
            MagicHarness.Run(w, 1);
            ticks++;
            if (card.IsInState("bouncing")) bouncingTicks++;
            minVz = Math.Min(minVz, card.Velocity.Z);
            if (card.Velocity.Z > 0f) wentUp = true;
        }
        _o.WriteLine($"bouncing {bouncingTicks} ticks, settled at {card.Location} after {ticks}");
        Assert.True(card.IsInState("wait"));
        Assert.True(bouncingTicks > 20, bouncingTicks.ToString());
        Assert.True(wentUp, "no bounce");
        MagicHarness.Run(w, 60);                            // still falling in wait (its HitWall is empty) onto the floor
        Assert.InRange(card.Location.Z, 462f, 466f);        // resting on the floor (432.5 + 30; its swept box stops up to 2.3 above)
    }

    /// <summary>
    /// The cards travel: baseHarry.WizardCards is a `travel` property (CPF_Travel; the level change copies it with
    /// the other travel variables, HPSimulation.CaptureTravel); the count is getNumCards.
    /// </summary>
    [SkippableFact]
    public void WizardCardsAreTravelVariables()
    {
        var reg = Tut1.Registry();
        var sc = reg.FindClass("baseHarry");
        var props = sc.Chain().SelectMany(c => c.Properties).ToList();
        foreach (var name in new[] { "WizardCards", "numBeans", "lifePotions" })
        {
            var p = props.First(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            Assert.True((p.Flags & Unreal.Formats.Script.PropertyFlagBits.Travel) != 0, name);
        }
    }
}
