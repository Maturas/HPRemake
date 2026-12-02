using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Owner feedback FB1119 (docs/milestones/FB1119.md), the simulation side.</summary>
public class FB1119SimTests
{
    readonly ITestOutputHelper _o;
    public FB1119SimTests(ITestOutputHelper o) { _o = o; }

    static readonly Dictionary<string, object> GroundsTravel = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Entryhall_hub" };

    static Vector Normal(Vector v) { float l = (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z); return l > 0 ? new Vector(v.X / l, v.Y / l, v.Z / l) : v; }
    static float VSize(Vector v) => (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    /// <summary>
    /// L59: Harry stands in front of a garden-wall hole (Grounds_hub; Ch4Spongify's imp homes), a knocked-down gnome / imp
    /// is picked up the game's way (harry.statePickupItem) and thrown with the cast button (the anim notify →
    /// harry.ThrowCarryingActor → accurate lob onto the TargetPoint inside the hole). The hole takes it: through its box
    /// (original), or — from close by or off the hole's axis, where the lob strikes the wall above or beside the opening
    /// (the case the original's code alone leaves in front of the hole) — by the labelled suction (Despawner.SuckIn).
    /// <paramref name="viaBox"/>: the original box touch is expected (the lob passes the opening).
    /// </summary>
    [SkippableTheory]
    [InlineData("Grounds_hub", "Despawner0", "GNOME0", 200f, true)]
    [InlineData("Grounds_hub", "Despawner1", "GNOME0", 300f, false)]
    [InlineData("Grounds_hub", "Despawner0", "GNOME0", 150f, false)]
    [InlineData("Grounds_hub", "Despawner1", "GNOME0", 150f, false)]
    [InlineData("Ch4Spongify", "Despawner0", "Imp1", 250f, false)]
    [InlineData("Ch4Spongify", "Despawner1", "Imp1", 150f, false)]
    public void L59ThrownCreatureIsTakenByTheHole(string map, string holeName, string critter, float dist, bool viaBox)
    {
        HPawn g = null;
        Despawner holeA = null;
        bool despawned = false;
        string state = null;
        harry h = null;
        int yaw = 0;
        var travel = map == "Ch4Spongify" ? H27DiffindoTests.Ch4Travel : GroundsTravel;
        H24TransitionTests.Leg(map, travel, 40, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1100] = run =>
            {
                var hole = run.World.FindActor(holeName);
                holeA = (Despawner)hole;
                foreach (var v in run.World.Actors.OfType<DiffindoVines>().ToList()) v.Destroy();   // cut with Diffindo in the story
                h = run.World.Actors.OfType<harry>().First();
                // Harry in front of the hole (its home mesh's side), facing it.
                var home = run.World.Actors.Where(x => x is GnomeHome).OrderBy(x => VSize(x.Location - hole.Location)).First();
                var dir = Normal(new Vector(home.Location.X - hole.Location.X, home.Location.Y - hole.Location.Y, 0f));
                yaw = new Vector(-dir.X, -dir.Y, 0f).Rotation().Yaw & 0xffff;
                H23WillowTests.Teleport(h, hole.Location.X + dir.X * dist, hole.Location.Y + dir.Y * dist, hole.Location.Z + 14f, yaw);
                h.Cam.rCurrRotation.Yaw = yaw; h.Cam.rDestRotation.Yaw = yaw;
                g = (HPawn)run.World.FindActor(critter);
                g.XLevel.FarMoveActor(g, new Vector(h.Location.X - dir.X * 40f, h.Location.Y - dir.Y * 40f, h.Location.Z));
                g.Velocity = Vector.Zero;
                g.SetPhysics(EPhysics.PHYS_Falling);
                g.HandleSpellFlipendo(null, g.Location);   // knocked down: pick-up-able
            },
        }, (run, f) =>
        {
            if (h != null && f >= 1100 && f < 1200) { h.Cam.rDestRotation.Yaw = yaw; }
            if (f == 1170 && g.bObjectCanBePickedUp) { h.ActorToCarry = g; h.GotoState("statePickupItem"); }   // as harry.PickupActor
            if (g == null || f < 1100) return;
            despawned |= g.bDespawned;
            if (f >= 1240 && f < 1300 && f % 6 == 0) _o.WriteLine($"f {f} {g.ObjectName} {g.Location} v {g.Velocity} {g.GetStateName()} despawned {g.bDespawned} hole {g.ThrowHole?.ObjectName}");
            state = g.bDeleteMe ? "destroyed" : g.GetStateName().Text;
        }, f => new List<DeviceInput> { new DeviceInput {
            Buttons = f >= 1240 && f < 1250 ? DeviceButtons.AltFire : 0, Pressed = f == 1240 ? DeviceButtons.AltFire : 0 } });
        bool sucked = run_SuckedIn(holeA) > 0;
        _o.WriteLine($"{g?.ObjectName} despawned {despawned} (suction {sucked}) state {state}");
        Assert.True(despawned, "the hole takes the creature");
        Assert.Contains(state, new[] { "stateDied", "destroyed" });
        if (viaBox) Assert.False(sucked, "a lob through the opening is taken by the box itself (original)");
    }

    static int run_SuckedIn(Despawner d) => d?.SuckedIn ?? 0;

    /// <summary>L59: a throw that is not aimed at a hole (no TargetPoint in front) is never drawn into one.</summary>
    [SkippableFact]
    public void L59ThrowAwayFromAHoleIsNotSuckedIn()
    {
        GNOME g = null;
        bool despawned = false;
        harry h = null;
        int yaw = 0;
        H24TransitionTests.Leg("Grounds_hub", GroundsTravel, 40, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1100] = run =>
            {
                var hole = run.World.FindActor("Despawner0");
                h = run.World.Actors.OfType<harry>().First();
                var home = run.World.FindActor("GnomeHome0");
                var dir = Normal(new Vector(home.Location.X - hole.Location.X, home.Location.Y - hole.Location.Y, 0f));
                yaw = new Vector(dir.X, dir.Y, 0f).Rotation().Yaw & 0xffff;   // back to the hole
                H23WillowTests.Teleport(h, hole.Location.X + dir.X * 150f, hole.Location.Y + dir.Y * 150f, hole.Location.Z + 14f, yaw);
                h.Cam.rCurrRotation.Yaw = yaw; h.Cam.rDestRotation.Yaw = yaw;
                g = (GNOME)run.World.FindActor("GNOME0");
                g.XLevel.FarMoveActor(g, new Vector(h.Location.X + dir.X * 40f, h.Location.Y + dir.Y * 40f, h.Location.Z));
                g.Velocity = Vector.Zero;
                g.SetPhysics(EPhysics.PHYS_Falling);
                g.HandleSpellFlipendo(null, g.Location);
            },
        }, (run, f) =>
        {
            if (h != null && f >= 1100 && f < 1200) { h.Cam.rDestRotation.Yaw = yaw; }
            if (f == 1170 && g.bObjectCanBePickedUp) { h.ActorToCarry = g; h.GotoState("statePickupItem"); }
            if (g != null && f > 1100) despawned |= g.bDespawned;
        }, f => new List<DeviceInput> { new DeviceInput {
            Buttons = f >= 1240 && f < 1250 ? DeviceButtons.AltFire : 0, Pressed = f == 1240 ? DeviceButtons.AltFire : 0 } });
        _o.WriteLine($"gnome {g.Location} state {g.GetStateName()} despawned {despawned}");
        Assert.False(despawned);
    }
}
