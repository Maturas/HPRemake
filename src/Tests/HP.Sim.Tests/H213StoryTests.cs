using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp2StoryRunner;
using static HP.Sim.Tests.Hp2Autopilot;

namespace HP.Sim.Tests;

/// <summary>
/// H2.13 (hp2story): HP2's story played through in the simulation from a new game (PrivetDr) to the end credits, map by
/// map in the story's order (docs/milestones/H2.13.md). <see cref="Hints"/> says what the player does in each map and
/// GState; everything else is the game's own flow (arrival scenes, cut scenes, level changes, GState changes). The log
/// (work\hp2story\playthrough.txt) lists per leg: arrival, the level change, GState in/out, the unported functions first
/// reached, cut errors.
/// </summary>
[Collection(nameof(H213StoryAlone))]
public class H213StoryTests
{
    readonly ITestOutputHelper _o;
    public H213StoryTests(ITestOutputHelper o) { _o = o; }

    static Waypoint[] DungeonAfterLowerStaircase() => new[]
    {
        P(-128, -1697, radius: 13, strafe: true),
        P(-147, -1656, radius: 9, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-301, -1351, 0), Radius = 36, Name = "land on the lower staircase", UseStrafe = true,
            Until = (_, h) => h.Location.Z < -1110f && h.Location.Z > -1215f,
        },
        P(-485, -1385, radius: 22, strafe: true),
        P(-689, -1408, radius: 23, wait: 1, name: "reach the gate room approach", strafe: true),
        P(-918, -1408, radius: 22, strafe: true),
        P(-992, -1408, radius: 17, cast: 100, wait: 35, castTarget: "orangesnail0", name: "stun the gate-room snail", strafe: true),
        P(-1068, -1408, radius: 17, cast: 83, wait: 54, castTarget: "orangesnail0", name: "push the gate-room snail away from the switches", strafe: true),
        P(-1138, -1408, radius: 24, wait: 1, name: "reach the first row of gates", strafe: true),
        P(-1150, -1284, radius: 20, cast: 102, wait: 90, castTarget: "spellTrigger4", name: "turn the second row gates", strafe: true),
        new Waypoint
        {
            At = new Vector(-1150, -1284, 0), Radius = 30, Name = "open the second gate row",
            Until = (w, _) => w.FindActor("Mover22") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(-1150, -1220, radius: 17, cast: 102, wait: 90, castTarget: "spellTrigger5", name: "turn the first row gates", strafe: true),
        new Waypoint
        {
            At = new Vector(-1150, -1220, 0), Radius = 28, Name = "open the first gate row",
            Until = (w, _) => w.FindActor("Mover83") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(-1150, -1392, radius: 15, strafe: true),
        P(-960, -1408, radius: 16, strafe: true),
        P(-960, -1142, radius: 11, name: "line up with the descending lift", strafe: true),
        new Waypoint
        {
            At = new Vector(-961, -1024, 0), Radius = 24, Name = "ride the descending lift", UseStrafe = true,
            Until = (_, h) => h.Location.Z < -1960f,
        },
        P(-960, -1240, radius: 15, strafe: true),
        P(-1200, -1240, radius: 14, strafe: true),
        P(-1202, -1116, radius: 10, wait: 20, strafe: true),
        P(-1390, -1113, radius: 1.5f, jump: true, name: "jump from the lower ledge into the maze", strafe: true),
        new Waypoint
        {
            At = new Vector(-1670, -1113, 0), Radius = 30, Name = "land inside the gate maze", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -2030f && h.Location.Z < -1960f,
        },
        P(-1920, -1113, radius: 16, wait: 18, strafe: true),
        P(-1920, -1352, radius: 16, wait: 18, strafe: true),
        P(-2168, -1352, radius: 16, wait: 18, strafe: true),
        P(-2168, -1880, radius: 16, wait: 18, strafe: true),
        P(-2192, -2120, radius: 17, wait: 18, strafe: true),
        P(-2288, -2120, radius: 18, wait: 18, name: "reach the storage corridor", strafe: true),
        P(-2255, -2120, radius: 14, wait: 18, strafe: true),
        P(-2255, -2347, radius: 17, wait: 18, strafe: true),
        P(-2464, -2347, radius: 18, strafe: true),
        P(-2691, -2350, radius: 20, strafe: true),
        P(-2816, -2392, radius: 20, strafe: true),
        P(-2816, -2577, radius: 16, cast: 105, wait: 90, castTarget: "spellTrigger6", name: "cast at the storeroom exit switch", strafe: true),
        new Waypoint
        {
            At = new Vector(-2816, -2577, 0), Radius = 25, Name = "open the storeroom exit",
            Until = (w, _) => w.FindActor("Mover30") is Mover { KeyNum: 1, bInterpolating: false }
                && w.FindActor("Mover85") is Mover { KeyNum: 1, bInterpolating: false }
                && w.FindActor("Mover48") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(-2500, -2620, radius: 17, strafe: true),
        P(-2460, -2640, radius: 12, strafe: true),
        P(-2270, -2640, radius: 18, wait: 18, strafe: true),
        P(-2260, -2744, radius: 20, cast: 102, wait: 22, castTarget: "firecrabSmall6", strafe: true),
        P(-2250, -2946, radius: 18, strafe: true),
        P(-2268, -3070, radius: 18, strafe: true),
        P(-2310, -3156, radius: 17, strafe: true),
        P(-2430, -3185, radius: 18, strafe: true),
        P(-2528, -3185, radius: 20, wait: 18, name: "climb to the first storeroom exit", strafe: true),
        P(-2700, -3185, radius: 20, cast: 102, wait: 24, castTarget: "EctoplasmaBIG2", strafe: true),
        P(-2830, -3185, radius: 17, cast: 102, wait: 22, castTarget: "EctoplasmaBIG4", strafe: true),
        P(-3035, -3185, radius: 19, wait: 18, name: "reach the cauldron room approach", strafe: true),
    };

    static Waypoint[] DungeonFirstMixer() => new[]
    {
        P(-3058, -3248, radius: 20, cast: 105, wait: 40, castTarget: "Ectoblob4", name: "cast Skurge at the mixer gears", strafe: true),
        new Waypoint
        {
            At = new Vector(-3058, -3152, 0), Radius = 15, Name = "line up with the first mixer arm", UseStrafe = true,
            Until = (w, _) => w.FindActor("LoopMover7") is Mover { bInterpolating: true, Rotation: { Yaw: < 4750 } },
        },
        P(-3104, -3152, radius: 4, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-3333, -3152, 0), Radius = 19, UseStrafe = true, Name = "board the first mixer",
            Until = (w, h) => h.Base == w.FindActor("LoopMover7"),
        },
        P(-3344, -3114, radius: 6, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-3344, -2974, 0), Radius = 18, WaitAfter = 18, Name = "leave the first mixer", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1920f,
        },
    };

    static Waypoint[] DungeonSecondMixer() => new[]
    {
        P(-3344, -2914, radius: 20, cast: 102, wait: 25, castTarget: "CornishPixie0", strafe: true),
        // Turn toward the west opening from the ledge before the short cast from the moving arm.
        P(-3350, -2888, radius: 11, cast: 100, wait: 46, castTarget: "Ectoblob20", strafe: true),
        new Waypoint
        {
            At = new Vector(-3344, -2897, 0), Radius = 13, Name = "line up with the second mixer arm", UseStrafe = true,
            Until = (w, _) => w.FindActor("LoopMover8") is Mover { KeyNum: 1, Rotation: { Yaw: > 29500 } },
        },
        P(-3344, -2850, radius: 4, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-3344, -2650, 0), Radius = 14, Name = "board the second mixer", UseStrafe = true,
            Until = (w, h) => h.Base == w.FindActor("LoopMover8"),
        },
        P(-3344, -2650, radius: 22, cast: 51, castTarget: "Ectoblob20", strafe: true),
        new Waypoint
        {
            At = new Vector(-3344, -2650, 0), Radius = 22, Name = "wait for the second mixer to turn west", UseStrafe = true,
            Until = (w, h) => h.Base == w.FindActor("LoopMover8") && w.FindActor("LoopMover8") is Mover { KeyNum: 0, Rotation: { Yaw: < 31600 } },
        },
        P(-3358, -2695, radius: 8, wait: 8, strafe: true),
        P(-3414, -2678, radius: 6, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-3600, -2651, 0), Radius = 18, WaitAfter = 16, Name = "leave the second mixer", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1920f,
        },
    };

    static Waypoint[] DungeonThirdMixer() => new[]
    {
        P(-3600, -2651, radius: 18, cast: 102, wait: 65, castTarget: "Ectoblob19", strafe: true),
        new Waypoint
        {
            At = new Vector(-3692, -2630, 0), Radius = 13, Name = "line up with the third mixer arm", UseStrafe = true,
            Until = (w, _) => w.FindActor("LoopMover9") is Mover { KeyNum: 1, Rotation: { Yaw: < -12400 and > -12900 } },
        },
        P(-3743, -2630, radius: 4, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-3940, -2630, 0), Radius = 13, Name = "board the third mixer", UseStrafe = true,
            Until = (w, h) => h.Base == w.FindActor("LoopMover9"),
        },
        P(-3900, -2638, radius: 10, strafe: true),
        P(-3900, -2675, radius: 11, strafe: true),
        new Waypoint
        {
            At = new Vector(-3918, -2710, 0), Radius = 10, Jump = true, UseStrafe = true, Name = "jump south off the third mixer",
            JumpWhen = (w, h) => h.Base == w.FindActor("LoopMover9"),
        },
        new Waypoint
        {
            At = new Vector(-3984, -2920, 0), Radius = 23, WaitAfter = 15, Name = "leave the third mixer", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1930f,
        },
    };

    static Waypoint[] DungeonFourthMixer() => new[]
    {
        P(-3984, -2960, radius: 18, cast: 100, wait: 45, castTarget: "Ectoblob14", strafe: true),
        P(-3984, -2960, radius: 18, cast: 107, wait: 55, castTarget: "Ectoblob13", strafe: true),
        new Waypoint
        {
            At = new Vector(-4017, -2960, 0), Radius = 13, Name = "line up with the fourth mixer arm", UseStrafe = true,
            Until = (w, _) => w.FindActor("LoopMover10") is Mover { KeyNum: 1, Rotation: { Yaw: > 63700 and < 64400 } },
        },
        P(-4023, -2966, radius: 5, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-4034, -3158, 0), Radius = 17, Name = "board the fourth mixer", UseStrafe = true,
            Until = (w, h) => h.Base == w.FindActor("LoopMover10") && h.Location.Z > -1910f,
        },
        new Waypoint
        {
            At = new Vector(-4074, -3156, 0), Radius = 10, Jump = true, UseStrafe = true, Name = "jump west off the fourth mixer",
            JumpWhen = (w, h) => h.Base == w.FindActor("LoopMover10"),
        },
        new Waypoint
        {
            At = new Vector(-4239, -3244, 0), Radius = 18, WaitAfter = 15, Name = "leave the fourth mixer", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1930f,
        },
        P(-4248, -3225, radius: 20, cast: 102, wait: 48, castTarget: "Ectoblob13", strafe: true),
        P(-4310, -3248, radius: 18, strafe: true),
        P(-4538, -3270, radius: 19, wait: 18, name: "reach the cauldron-room save book", strafe: true),
    };

    static Waypoint[] DungeonClimbingRoom() => new[]
    {
        P(-4589, -3247, radius: 16, cast: 105, wait: 110, castTarget: "Padlock1", name: "unlock the climbing room", strafe: true),
        P(-4790, -3248, radius: 22, strafe: true),
        P(-4949, -3248, radius: 16, wait: 18, strafe: true),
        P(-4949, -3509, radius: 18, strafe: true),
        P(-4948, -3655, radius: 18, strafe: true),
        P(-4918, -3740, radius: 18, cast: 102, wait: 32, castTarget: "firecrabSmall0", strafe: true),
        P(-4879, -3792, radius: 8, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-4804, -3792, 0), Radius = 23, Name = "climb the fire crab ledge", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1780f,
        },
        P(-4830, -3801, radius: 23, cast: 51, wait: 22, castTarget: "firecrabSmall0", name: "push the stunned crab away from the climb", strafe: true),
        P(-4770, -3953, radius: 15, cast: 102, wait: 22, castTarget: "Ectoblob11", strafe: true),
        P(-4763, -3990, radius: 9, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-4776, -4035, 0), Radius = 21, Name = "climb the next ledge", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1670f,
        },
        P(-4728, -4010, radius: 10),
        P(-4703, -4010, radius: 7, jump: true),
        new Waypoint
        {
            At = new Vector(-4660, -4010, 0), Radius = 20, Name = "climb the east side of the upper ledge",
            Until = (_, h) => h.Location.Z > -1540f,
        },
        P(-4644, -4026, radius: 10, wait: 18, strafe: true),
        P(-4682, -4026, radius: 4, jump: true),
        new Waypoint
        {
            At = new Vector(-4805, -4026, 0), Radius = 26, Name = "cross onto the upper ledge", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1500f,
        },
        P(-4902, -4026, radius: 17, wait: 18, strafe: true),
        P(-4979, -3988, radius: 12, strafe: true),
        P(-4980, -3892, radius: 14, cast: 92, wait: 42, castTarget: "Ectoblob7", strafe: true),
        P(-5009, -3890, radius: 6, jump: true),
        new Waypoint
        {
            At = new Vector(-5042, -3890, 0), Radius = 19, Name = "climb the west intermediate ledge",
            Until = (_, h) => h.Location.Z is > -1410f and < -1330f,
        },
        P(-5043, -3920, radius: 8, jump: true),
        new Waypoint
        {
            At = new Vector(-5035, -4009, 0), Radius = 18, Name = "reach the high west ledge",
            Until = (_, h) => h.Location.Z > -1330f,
        },
        P(-5056, -4016, radius: 7, jump: true),
        new Waypoint
        {
            At = new Vector(-5125, -4026, 0), Radius = 23, Name = "climb to the upper gallery",
            Until = (_, h) => h.Location.Z > -1160f,
        },
        P(-5214, -4024, radius: 19, strafe: true),
        P(-5247, -3835, radius: 20, cast: 104, wait: 48, castTarget: "EctoplasmaBIG3", strafe: true),
        P(-5296, -3830, radius: 18, cast: 102, wait: 35, castTarget: "EctoplasmaBIG1", strafe: true),
        new Waypoint
        {
            At = new Vector(-5386, -3830, 0), Radius = 24, Name = "enter the wandering bridge room", UseStrafe = true,
            Until = (w, _) => w.FindActor("LoopMover2") is Mover { bInterpolating: true },
        },
    };

    static Waypoint[] DungeonFinalStoreroom() => new[]
    {
        P(-6070, -3952, radius: 20, cast: 105, wait: 100, castTarget: "Padlock2", name: "unlock the final storeroom", strafe: true),
        P(-6260, -3952, radius: 19, strafe: true),
        P(-6384, -4156, radius: 16, strafe: true),
        P(-6565, -4156, radius: 15, strafe: true),
        P(-6609, -4031, radius: 15, strafe: true),
        new Waypoint
        {
            At = new Vector(-6620, -3971, 0), Radius = 16, Name = "land below the storeroom trapdoor", UseStrafe = true,
            Until = (w, h) => h.Location.Z is < -1300f and > -1540f && w.FindActor("Mover72") is Mover { KeyNum: 1 },
        },
        P(-6653, -3956, radius: 17, cast: 102, wait: 30, castTarget: "firecrabSmall2", strafe: true),
        P(-6674, -4088, radius: 19, strafe: true),
        P(-6711, -4145, radius: 13, cast: 100, wait: 42, castTarget: "Ectoblob8", strafe: true),
        P(-6732, -4145, radius: 7, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-6924, -4158, 0), Radius = 19, Name = "cross to the first trapdoor platform", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1550f,
        },
        P(-6924, -4158, radius: 20, cast: 97, wait: 18, castTarget: "firecrabSmall2", strafe: true),
        P(-6926, -4150, radius: 8, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-6925, -4068, 0), Radius = 22, Name = "land on the fire-crab platform", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1550f,
        },
        P(-6925, -4068, radius: 19, cast: 104, wait: 36, castTarget: "Ectoblob6", strafe: true),
        P(-6939, -4048, radius: 7, jump: true, strafe: true),
        P(-6956, -3910, radius: 20, wait: 1, strafe: true),
        P(-6940, -3878, radius: 7, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(-6916, -3688, 0), Radius = 21, Name = "climb out of the trapdoor cavern",
            Until = (_, h) => h.Location.Z > -1460f,
        },
        P(-6860, -3650, radius: 18, strafe: true),
        P(-6800, -3590, radius: 18, strafe: true),
        P(-6788, -3557, radius: 5, jump: true),
        new Waypoint
        {
            At = new Vector(-6786, -3500, 0), Radius = 20, Name = "climb into the Bicorn Horn storeroom",
            Until = (_, h) => h.Location.Z > -1255f,
        },
        P(-6780, -3422, radius: 19, wait: 18, strafe: true),
        P(-6626, -3422, radius: 16, strafe: true),
        P(-6610, -3322, radius: 16, strafe: true),
        P(-6573, -3275, radius: 9, wait: 30, name: "pick up the Bicorn Horn", strafe: true),
    };

    static Waypoint[] DungeonWanderingBridge() => new[]
    {
        P(-5425, -3832, radius: 18, cast: 104, wait: 30, castTarget: "CornishPixie4", strafe: true, castIfPresent: true),
        P(-5444, -3900, radius: 18, cast: 103, wait: 30, castTarget: "CornishPixie5", strafe: true, castIfPresent: true),
        P(-5460, -3920, radius: 20, cast: 103, wait: 30, castTarget: "CornishPixie3", strafe: true, castIfPresent: true),
        P(-5460, -3920, radius: 21, cast: 103, wait: 30, castTarget: "CornishPixie2", strafe: true, castIfPresent: true),
        new Waypoint
        {
            At = new Vector(-5559, -3920, 0), Radius = 18, Name = "wait for the first wandering platform", UseStrafe = true,
            Until = (w, _) => MathF.Abs(w.FindActor("LoopMover2").Location.Y + 3920f) < 28f,
        },
        P(-5564, -3920, radius: 6, jump: true, strafe: true),
        new Waypoint
        {
            Follow = "LoopMover2", Radius = 29, Name = "board the first wandering platform", UseStrafe = true,
            Until = (w, h) => h.Base == w.FindActor("LoopMover2"),
        },
        new Waypoint
        {
            Follow = "LoopMover2", Radius = 38, Name = "wait for the two wandering platforms to align", UseStrafe = true,
            Until = (w, h) => MathF.Abs(w.FindActor("LoopMover3").Location.Y - h.Location.Y) < 25f,
        },
        new Waypoint { Follow = "LoopMover2", At = new Vector(-18, 0, 0), Radius = 12, Jump = true, UseStrafe = true },
        new Waypoint
        {
            Follow = "LoopMover3", Radius = 34, Name = "board the second wandering platform", UseStrafe = true,
            Until = (w, h) => h.Base == w.FindActor("LoopMover3"),
        },
        new Waypoint
        {
            Follow = "LoopMover3", At = new Vector(13, 0, 0), Radius = 18, UseStrafe = true,
            Name = "line up with the west doorway",
            Until = (_, h) => MathF.Abs(h.Location.Y + 3920f) < 18f,
        },
        new Waypoint { Follow = "LoopMover3", At = new Vector(-27, 0, 0), Radius = 8, Jump = true, UseStrafe = true },
        new Waypoint
        {
            At = new Vector(-5975, -3920, 0), Radius = 24, Name = "cross the wandering bridge", UseStrafe = true,
            Until = (_, h) => h.Location.Z > -1190f && h.Base is LevelInfo,
        },
    };

    static Waypoint[] GreenhouseGarden(bool firstVisit) => new[]
    {
        // Circle the bridge foundation and take the two flights to the south landing.
        P(2180, -1536, radius: 25),
        P(2160, -1300, radius: 26),
        P(2035, -1200, radius: 26),
        P(1920, -1065, radius: 28),
        P(1860, -1021, radius: 16, cast: 66, wait: 33, castTarget: "Tentacula1", name: "stun the Tentacula guarding the garden bend", strafe: true),
        P(1780, -1008, radius: 22),
        P(1600, -1008, radius: 22),
        P(1480, -995, radius: 22),
        P(1425, -1090, radius: 22),
        P(1310, -1220, radius: 24),
        P(1255, -1350, radius: 22),
        P(1232, -1430, radius: 18, cast: 50, wait: 10, castTarget: "Tentacula3", name: "stun the Tentacula beside the bridge", strafe: true),
        P(1150, -1510, radius: 24),
        P(1200, -1650, radius: 24),
        P(1420, -1770, radius: 20),
        P(1540, -1900, radius: 24),
        P(1645, -2015, radius: 24),
        P(1664, -2060, radius: 25, cast: firstVisit ? 80 : 0, wait: 32, castTarget: "DiffindoVines1", name: "pass the vines over the stairwell", strafe: true),
        P(1664, -2340, radius: 27),
        P(1664, -2550, radius: 25),
        P(2150, -2550, radius: 25, name: "climb the first garden stairs"),
        P(2170, -2820, radius: 25),
        P(1664, -2820, radius: 25, name: "climb the second garden stairs"),
        P(1664, -2520, radius: 24),
        P(1664, -2260, radius: 25),
    };

    static Waypoint[] GreenhouseRoute() => new[]
    {
        P(2520, -1536, radius: 24),
        P(2400, -1536, radius: 21, cast: 96, wait: 35, castTarget: "DiffindoVines0", name: "cut the vines under the bridge", strafe: true),
    }.Concat(GreenhouseGarden(true)).Concat(new[]
    {
        // The east winch turns the bridge away from this landing, so return through the garden.
        P(1664, -1940, radius: 25),
        P(1664, -1536, radius: 24),
        P(2370, -1536, radius: 24),
        P(2752, -1536, radius: 24),
        P(2752, -1280, radius: 24),
        P(3120, -1280, radius: 22, cast: 105, wait: 70, castTarget: "DiffindoRope0", name: "cut the lower winch rope", strafe: true),
        P(3120, -1280, radius: 22, cast: 105, wait: 30, castTarget: "DiffindoRope1", name: "cut the upper winch rope", strafe: true),
        new Waypoint
        {
            At = new Vector(3120, -1280, 0), Radius = 24, Name = "turn the greenhouse bridge",
            Until = (w, _) => w.FindActor("Counter0") is Counter { NumToCount: 0 }
                && w.FindActor("ElevatorMover2") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(2752, -1280, radius: 25),
        P(2752, -1536, radius: 24),
        new Waypoint
        {
            At = new Vector(2200, -1536, 0), Radius = 32, Name = "drop into the garden after turning the bridge",
            Until = (_, h) => h.Location.Z < -300f && h.Physics == EPhysics.PHYS_Walking,
        },
    }).Concat(GreenhouseGarden(false)).Concat(new[]
    {
        // The west arm stays in place as the second winch connects the north hall.
        P(1664, -2219, radius: 9, jump: true),
        P(1664, -1920, radius: 23),
        P(1664, -1536, radius: 24),
        P(950, -1536, radius: 24),
        P(664, -1536, radius: 25),
        P(655, -1792, radius: 25),
        P(210, -1792, radius: 22, cast: 105, wait: 70, castTarget: "DiffindoRope3", name: "cut the lower west winch rope", strafe: true),
        P(210, -1792, radius: 22, cast: 105, wait: 30, castTarget: "DiffindoRope2", name: "cut the upper west winch rope", strafe: true),
        new Waypoint
        {
            At = new Vector(210, -1792, 0), Radius = 24, Name = "turn the bridge toward the greenhouse",
            Until = (w, _) => w.FindActor("Counter1") is Counter { NumToCount: 0 }
                && w.FindActor("ElevatorMover2") is Mover { KeyNum: 2, bInterpolating: false },
        },
        P(650, -1792, radius: 24),
        P(650, -1536, radius: 24),
        P(1664, -1536, radius: 24),
        P(1664, -920, radius: 24),
        P(1664, -700, radius: 25),
        P(1664, -496, radius: 24),
        // Circle the greenhouse at ground level and reach its roof through the spider wing.
        P(1480, -485, radius: 24),
        P(1435, -220, radius: 24),
        P(1425, 17, radius: 21, cast: 96, wait: 35, castTarget: "DiffindoVines3", name: "clear the greenhouse doorway", strafe: true),
        P(1425, 264, radius: 24),
        P(1400, 411, radius: 24),
        P(1240, 470, radius: 24),
        P(1230, 720, radius: 24),
        P(1113, 746, radius: 13, name: "collect the courtyard chocolate frog"),
        P(1220, 783, radius: 24),
        P(1240, 935, radius: 24),
        P(1100, 980, radius: 23, cast: 70, wait: 34, castTarget: "Tentacula5", name: "stun the east courtyard Tentacula", strafe: true),
        P(1001, 1060, radius: 22),
        P(885, 1096, radius: 21),
        P(680, 1096, radius: 22),
        P(512, 1088, radius: 22),
        P(435, 1094, radius: 23, cast: 70, wait: 34, castTarget: "Tentacula4", name: "stun the west courtyard Tentacula", strafe: true),
        P(270, 1110, radius: 22),
        P(55, 1100, radius: 22),
        P(-148, 1060, radius: 23),
        P(-195, 945, radius: 22),
        P(-173, 748, radius: 23),
        P(-235, 485, radius: 24),
        P(-390, 297, radius: 24),
        P(-383, 248, radius: 19, cast: 90, wait: 60, castTarget: "DiffindoVines4", name: "clear the spider wing entrance", strafe: true),
        P(-383, 8, radius: 17, cast: 100, wait: 50, castTarget: "DiffindoWeb0", name: "cut the first spider web", strafe: true),
        P(-383, -207, radius: 22, cast: 90, wait: 58, castTarget: "SpiderLarge0", name: "stun the first giant spider", strafe: true),
        P(-383, -550, radius: 25),
        P(-383, -777, radius: 23, cast: 85, wait: 45, castTarget: "DiffindoWeb1", name: "cut the second spider web", strafe: true),
        P(-383, -999, radius: 23),
        P(-460, -1023, radius: 22, cast: 85, wait: 56, castTarget: "SpiderLarge2", name: "stun the second giant spider", strafe: true),
        P(-640, -1018, radius: 23),
        P(-640, -772, radius: 23, cast: 90, wait: 44, castTarget: "DiffindoWeb2", name: "cut the third spider web", strafe: true),
        P(-640, -728, radius: 22, cast: 85, wait: 56, castTarget: "SpiderLarge1", name: "stun the third giant spider", strafe: true),
        P(-640, -315, radius: 22),
        P(-639, -68, radius: 23),
        P(-578, 0, radius: 24),
        P(-384, 0, radius: 14, name: "collect the spider wing chocolate frog"),
        P(-630, 0, radius: 22),
        P(-639, 84, radius: 22),
        P(-639, 790, radius: 21, cast: 70, wait: 51, castTarget: "Bowtruckle0", name: "clear the near Bowtruckle from the balcony", strafe: true),
        P(-645, 1070, radius: 21, cast: 80, wait: 55, castTarget: "Bowtruckle1", name: "clear the far Bowtruckle from the balcony", strafe: true),
        P(-620, 1300, radius: 24),
        P(-175, 1330, radius: 24),
        P(70, 1385, radius: 24),
        P(127, 1360, radius: 10, jump: true),
        new Waypoint
        {
            At = new Vector(127, 1280, 0), Radius = 22, Name = "press the plank button",
            Until = (w, _) => w.FindActor("Mover1") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(512, 1216, radius: 22),
        P(512, 969, radius: 22),
        P(512, 835, radius: 20),
        P(512, 640, radius: 20),
        P(512, 496, radius: 15, wait: 100, name: "take the Boomslang skin"),
    }).ToArray();

    /// <summary>A duel from a duel vendor (Hp2StoryRunner.DuelVendor).</summary>
    // H2.13 hp2story2: the duels as the original starts them, from the duel vendors (the board only shows the ranking)
    static Beat Duel(Hp2StoryRunner run) => DuelVendor(run);
    /// <summary>The Quidditch board when the Quidditch page has a match to offer.</summary>
    static Beat Quid(Hp2StoryRunner run) => Kiosk("QuidditchKiosk0", h => run.NextMatch(h) >= 0);

    /// <summary>The player's beats per map, GState (as the travel carries it, upper case) and visit number.</summary>
    internal static List<Beat> Hints(string map, string gs, int visit, Hp2StoryRunner run)
    {
        string k = map.ToLowerInvariant() + "@" + gs.Replace("GSTATE", "");
        // side trips: a match or a duel plays itself out (the test players); the level returns to the hub
        if (k.StartsWith("quidditch@") || (k.StartsWith("duel") && char.IsDigit(k[4]))) return new() { Wait(30000, "the match / duel") };
        switch (k)
        {
            // ---- the opening: PrivetDr → Flying Ford → Whomping Willow → Grounds at night ----
            case "adv1willow@000":
                return new() { Walk("Whomping Willow from the crash site to the castle gate", new[] {
                    // Pass the wreck on the north bank and cross the first root.
                    P(850, 575, radius: 30), P(820, 720, radius: 26), P(650, 755, radius: 26), P(465, 650, radius: 28),
                    P(205, 818), P(-130, 818), P(-318, 1350),

                    // Open the chest, reveal the garden passage and pass the save book.
                    P(-318, 1460, radius: 24), P(-317, 1728, radius: 26),
                    P(-319, 1770, radius: 27, cast: 110, wait: 72, castTarget: "ChestWood4"),
                    P(-665, 1790, radius: 32), P(-805, 1792, radius: 30, jump: true),
                    P(-938, 1790, radius: 24, cast: 110, wait: 110, castTarget: "gargoyle4"),
                    P(-918, 1620, radius: 27), P(-918, 1460, radius: 25), P(-1240, 1445, radius: 34),
                    P(-1550, 1450, radius: 34),

                    // Follow the corridor to the luggage and go around the west side of the tree.
                    P(-1808, 1340, radius: 28), P(-1808, 920, radius: 27), P(-1235, 928, radius: 28),
                    P(-1140, 824, radius: 25), P(-1040, 715, radius: 25),
                    P(-973, 684, radius: 28, cast: 100, wait: 95, castTarget: "spellTrigger4"),
                    P(-979, 520, radius: 26), P(-980, 260, radius: 28), P(-954, -160, radius: 30),

                    // Cross the second root and cast Flipendo to free Ron.
                    P(-785, -285), P(-510, -535), P(-300, -760), P(-145, -1020),
                    P(132, -1094), P(430, -840), P(667, -650), P(742, -475),
                    P(715, -355, radius: 45, cast: 140, wait: 150, castTarget: "spellTrigger2"),

                    // Follow Ron through the gate and climb the Lumos ledge.
                    P(1195, -319, radius: 29), P(1450, -318, radius: 28),
                    P(1529, -340, radius: 26, cast: 130, wait: 100, castTarget: "gargoyle3"),
                    P(1535, -562, radius: 22, jump: true), P(1535, -652, radius: 25),
                    P(1535, -686, radius: 25, jump: true), P(1535, -816, radius: 25), P(1535, -931, radius: 30),

                    // Push the courtyard block toward the upper gallery and jump across.
                    P(1535, -1290, radius: 35), P(1320, -1490, radius: 34),
                    P(1320, -1536, radius: 28, cast: 110, wait: 135, castTarget: "GridMover1"),
                    P(1520, -1536, radius: 28, cast: 110, wait: 135, castTarget: "GridMover1"),
                    P(1865, -1536, radius: 24, jump: true), P(1958, -1536, radius: 25),
                    P(1985, -1536, radius: 24, jump: true), P(2080, -1536, radius: 28),

                    // Reveal the final door, raise the staircase and walk through the castle gate.
                    P(2460, -1536, radius: 32), P(2730, -1536, radius: 30),
                    P(2715, -1793, radius: 28, cast: 125, wait: 120, castTarget: "gargoyle2"),
                    P(2751, -2380, radius: 29),
                    P(2752, -2580, radius: 29, cast: 110, wait: 150, castTarget: "spellTrigger5"),
                    P(2750, -2690, radius: 26), P(2028, -2691, radius: 29), P(1416, -2688, radius: 23),
                    P(930, -2690, radius: 25), P(768, -2934, radius: 23), P(400, -2948, radius: 24),
                    P(211, -2950, radius: 22),
                }) };
            case "grounds_night@010":
                return new() { Touch("CutScene0"), Touch("CutScene79"), Trig("TriggerChangeLevel1") };
            case "entryhall_hub@010":
                // follow Ron's lead (RonLeadsToGryRoom: LeadActor Harry RonToDormStart RonToDormEnd) to its end, then the Fat Lady
                return new() { Touch("RonToDormEnd"), Touch("CutScene3"), Trig("TriggerChangeLevel14") };
            case "grandstaircase_hub@010":
                return new() { Trig("TriggerChangeLevel15") };
            // ---- day A: Lockhart's DADA lesson (Rictusempra), Ch1Rictusempra ----
            case "entryhall_hub@020":
                return new() { Trig("TriggerChangeLevel1") };
            case "grandstaircase_hub@020":
                return new() { Touch("CutScene3"), Touch("CutScene4") };
            case "ch1rictusempra@030":
                return new() { Script("ch1_challenge", 40) };
            case "entryhall_hub@030":
                return new() { Touch("CutScene78"), Touch("CutScene8") };
            case "entryhall_hub@035":
                return new() { Trig("TriggerChangeLevel2") };
            case "grounds_hub@035":
                return new() { Trig("TriggerChangeLevel3") };
            case "beanrewardroom@035":
                return new() { Wait(30000, "BeanRoomTimerManager0 → EndLevel"), Trig("TriggerChangeLevel2") };
            case "quidditch_intro@035":
                return new() { Script("quid_lesson", 0) };
            // ---- day B: Snape's potion lesson, the voice; day C: Flitwick's Skurge lesson, Ch2Skurge ----
            case "entryhall_hub@040":
                // the chest's ingredients bounce to random-dependent spots: at the script's pickup teleport (6950) and 10
                // frames later Harry is put onto whichever still lies there (as H29DuelTests.SimRun)
                return new() { Script("hub_potionlesson", 1394, each: (run, h, sf) =>
                {
                    if (sf != 6950 && sf != 6960) return;
                    var p = run.World.Actors.OfType<PotionIngredients>().FirstOrDefault(i => !i.bDeleteMe && i.GetStateName().ToString() == "BounceIntoPlace");
                    if (p != null) H23WillowTests.Teleport(h, p.Location.X, p.Location.Y, h.Location.Z, h.Rotation.Yaw);
                }), Trig("TriggerChangeLevel1") };
            case "grandstaircase_hub@045":
                return new() { Trig("TriggerChangeLevel15") };
            case "entryhall_hub@050":
                return new() { Trig("TriggerChangeLevel1") };
            case "grandstaircase_hub@050":
                return new() { Script("lesson_skurge", 40) };
            case "ch2skurge@060":
                return new() { Script("ch2_challenge", 40) };
            // ---- the dungeon (Adv3), the duelling club ----
            case "entryhall_hub@060":
                return new() { Trig("TriggerChangeLevel9") };
            case "adv3dungeonquest@060":
                return new() { Walk("Dungeon Quest to the rotating gates", new[] {
                    P(-2730, -4256, radius: 27, cast: 100, wait: 110, castTarget: "Padlock0"),
                    P(-2370, -4256, radius: 26),
                    P(-1492, -4256, radius: 24, cast: 115, wait: 100, castTarget: "spellTrigger8"),
                    P(-1492, -4256, radius: 26, cast: 115, wait: 120, castTarget: "spellTrigger10"),
                    new Waypoint
                    {
                        At = new Vector(-1492, -4256, 0), Radius = 26, Name = "wait for the platform at the entrance level",
                        Until = (w, _) => w.FindActor("LoopMover1").Location.Z <= -540f,
                    },
                    P(-1464, -4256, radius: 10, jump: true),
                    new Waypoint
                    {
                        At = new Vector(-1169, -4256, 0), Radius = 33, Name = "ride the platform to the gargoyle jump",
                        Until = (w, h) => h.Base == w.FindActor("LoopMover1") && h.Location.Z >= 180f,
                    },
                    P(-1196, -4349, radius: 13, jump: true, strafe: true, name: "jump through the gargoyle doorway"),
                    P(-1169, -4627, radius: 25, cast: 86, wait: 80, castTarget: "gargoyle3", strafe: true, name: "cast Lumos from the ledge"),
                    new Waypoint
                    {
                        At = new Vector(-1168, -4575, 0), Radius = 16, Name = "wait for the platform to descend below the ledge",
                        UseStrafe = true,
                        Until = (w, _) => w.FindActor("LoopMover1").Location.Z <= -265f,
                    },
                    P(-1168, -4539, radius: 11, jump: true, strafe: true, name: "jump back onto the platform"),
                    new Waypoint
                    {
                        At = new Vector(-1168, -4256, 0), Radius = 36, Name = "ride the platform back to the staircase",
                        UseStrafe = true,
                        Until = (w, h) => h.Base == w.FindActor("LoopMover1") && h.Location.Z >= 345f,
                    },
                    P(-1170, -4015, radius: 28, name: "head toward the Lumos staircase"),
                    P(-1180, -3740, radius: 27),
                    P(-1173, -3495, radius: 27),
                    P(-1170, -3240, radius: 32),
                    new Waypoint
                    {
                        At = new Vector(-1170, -2975, 0), Radius = 38, Name = "descend the Lumos staircase",
                        Until = (_, h) => h.bLumosOn,
                    },
                    P(-1170, -2830, radius: 30, name: "walk beyond the stairs"),
                    P(-1180, -2600, radius: 31, name: "approach the ectoplasm falls"),
                    P(-1168, -2515, radius: 21, cast: 116, wait: 100, castTarget: "spellTrigger11", name: "raise the falls platform"),
                    new Waypoint
                    {
                        At = new Vector(-1168, -2515, 0), Radius = 35, Name = "wait for the falls platform",
                        Until = (w, _) => w.FindActor("Mover35").Location.Z >= -547f,
                    },
                    P(-1168, -2482, radius: 12, jump: true, strafe: true),
                    P(-1148, -2300, radius: 34, strafe: true),
                    P(-895, -2250, radius: 28, wait: 1, name: "cross the ectoplasm falls"),
                    P(-660, -2250, radius: 30),
                    P(-360, -2250, radius: 27),
                    P(-127, -2250, radius: 20),
                    P(-127, -2500, radius: 20),
                    // Keep left of the central drop shaft when entering the upper cages.
                    P(-266, -2550, radius: 17),
                    P(-295, -2700, radius: 24, wait: 1, name: "enter the creature cages"),
                    // Stun each snail, then approach before each push to keep it in wand range.
                    P(-465, -2675, radius: 24),
                    P(-490, -2750, radius: 16, cast: 64, wait: 65, castTarget: "orangesnail6", name: "aim at the left snail"),
                    new Waypoint
                    {
                        At = new Vector(-490, -2750, 0), Radius = 30, Name = "stun the left snail",
                        Until = (w, _) => w.FindActor("orangesnail6").IsInState("Stunned"),
                    },
                    P(-420, -2655, radius: 17, cast: 64, wait: 35, castTarget: "orangesnail6", name: "push the left snail toward the shaft"),
                    P(-332, -2675, radius: 15, cast: 64, wait: 52, castTarget: "orangesnail6", name: "push the left snail into the shaft"),
                    new Waypoint
                    {
                        At = new Vector(-332, -2675, 0), Radius = 30, Name = "drop the left snail into the shaft",
                        Until = (w, _) => w.FindActor("Counter1") is Counter { NumToCount: 1 },
                    },
                    P(-292, -2570, radius: 17),
                    P(38, -2570, radius: 18, strafe: true),
                    P(211, -2637, radius: 19, cast: 84, wait: 60, castTarget: "orangesnail3", name: "aim at the right snail"),
                    new Waypoint
                    {
                        At = new Vector(211, -2637, 0), Radius = 33, Name = "stun the right snail",
                        Until = (w, _) => w.FindActor("orangesnail3").IsInState("Stunned"),
                    },
                    P(240, -2935, radius: 18, cast: 64, wait: 40, castTarget: "orangesnail3", name: "push the right snail toward the shaft"),
                    P(151, -2885, radius: 15, cast: 64, wait: 45, castTarget: "orangesnail3", name: "push the right snail over the rim"),
                    P(96, -2872, radius: 16, cast: 64, wait: 52, castTarget: "orangesnail3"),
                    // From the south, the last push clears the shaft's rim.
                    P(-86, -2892, radius: 16, cast: 64, wait: 52, castTarget: "orangesnail3", name: "push the right snail from the south"),
                    new Waypoint
                    {
                        At = new Vector(-86, -2892, 0), Radius = 30, Name = "drop the right snail into the shaft",
                        Until = (w, _) => w.FindActor("Counter1") is Counter { NumToCount: 0 },
                    },
                    new Waypoint
                    {
                        At = new Vector(-86, -2892, 0), Radius = 30, Name = "raise both fire crabs",
                        Until = (w, _) => w.FindActor("Mover3").Location.Z >= 47f
                            && w.FindActor("firecrabSmall1").Location.Z >= -505f
                            && w.FindActor("firecrabSmall3").Location.Z >= -505f,
                    },
                    // Use short casts across the lift railing, then line up with the cage entrance at Y -2800.
                    P(-140, -2903, radius: 10, cast: 70, wait: 48, castTarget: "firecrabSmall1", name: "flip the right fire crab"),
                    P(-140, -2903, radius: 16, cast: 64, wait: 65, castTarget: "firecrabSmall1", name: "push the right fire crab off the lift"),
                    P(109, -2895, radius: 20),
                    P(114, -3184, radius: 21),
                    P(10, -3168, radius: 11, cast: 70, wait: 65, castTarget: "firecrabSmall1", name: "push the right fire crab north"),
                    P(14, -3041, radius: 13, cast: 64, wait: 65, castTarget: "firecrabSmall1"),
                    P(8, -2910, radius: 17),
                    P(-66, -2872, radius: 13, cast: 64, wait: 65, castTarget: "firecrabSmall1", name: "push the right fire crab along the cage aisle"),
                    P(43, -2853, radius: 14, cast: 64, wait: 62, castTarget: "firecrabSmall1"),
                    P(148, -2893, radius: 12, cast: 64, wait: 62, castTarget: "firecrabSmall1"),
                    P(238, -2800, radius: 13, cast: 64, wait: 65, castTarget: "firecrabSmall1"),
                    new Waypoint
                    {
                        At = new Vector(238, -2800, 0), Radius = 30, Name = "cage the right fire crab",
                        Until = (w, _) => w.FindActor("Counter0") is Counter { NumToCount: 1 },
                    },
                    P(107, -2890, radius: 22),
                    P(111, -3184, radius: 22),
                    // Face the left crab from the south until it strafes into reach.
                    P(9, -3168, radius: 11, cast: 78, wait: 52, castTarget: "firecrabSmall3"),
                    P(9, -3168, radius: 16, cast: 70, wait: 78, castTarget: "firecrabSmall3", name: "flip the left fire crab"),
                    P(9, -3168, radius: 16, cast: 64, wait: 67, castTarget: "firecrabSmall3"),
                    P(14, -2913, radius: 17),
                    P(-48, -2905, radius: 10, cast: 66, wait: 74, castTarget: "firecrabSmall3", name: "push the left fire crab across the lift"),
                    P(-304, -2896, radius: 21),
                    P(-307, -3243, radius: 18),
                    P(-143, -3240, radius: 18),
                    P(-143, -3172, radius: 11, cast: 66, wait: 70, castTarget: "firecrabSmall3", name: "push the left fire crab toward the west aisle"),
                    P(-146, -3228, radius: 16),
                    P(-280, -3229, radius: 17),
                    P(-269, -3084, radius: 11, cast: 64, wait: 67, castTarget: "firecrabSmall3"),
                    // The crab now blocks the narrow west corner. Circle the lift to get behind it.
                    P(-279, -3235, radius: 18, strafe: true),
                    P(115, -3232, radius: 19, strafe: true),
                    P(117, -2894, radius: 19, strafe: true),
                    P(-153, -2873, radius: 13, cast: 64, wait: 67, castTarget: "firecrabSmall3", strafe: true, name: "push the left fire crab along the cage aisle"),
                    P(-257, -2913, radius: 12, cast: 64, wait: 64, castTarget: "firecrabSmall3"),
                    P(-350, -2863, radius: 12, cast: 64, wait: 64, castTarget: "firecrabSmall3"),
                    P(-451, -2800, radius: 13, cast: 64, wait: 68, castTarget: "firecrabSmall3"),
                    new Waypoint
                    {
                        At = new Vector(-451, -2800, 0), Radius = 30, Name = "open the upper creature gate",
                        Until = (w, _) => w.FindActor("Counter0") is Counter { NumToCount: 0 }
                            && w.FindActor("Mover42") is Mover { KeyNum: 1, bInterpolating: false }
                            && w.FindActor("Mover86") is Mover { KeyNum: 1, bInterpolating: false },
                    },
                    P(-305, -2896, radius: 23),
                    P(-308, -3243, radius: 21),
                    P(-127, -3292, radius: 18),
                    P(-127, -3392, radius: 21, wait: 1, name: "pass the upper creature gate"),
                    // Clear each ectoplasm blob before moving on to the step it extends.
                    P(-127, -3453, radius: 18),
                    P(55, -3453, radius: 16, cast: 110, wait: 70, castTarget: "Ectoblob12", name: "cast Skurge at the first descent step"),
                    new Waypoint
                    {
                        At = new Vector(55, -3453, 0), Radius = 28, Name = "extend the first descent step",
                        Until = (w, _) => w.FindActor("Mover76").Location.X <= 65f,
                    },
                    new Waypoint
                    {
                        At = new Vector(55, -3675, 0), Radius = 23, Name = "land on the first descent step",
                        Until = (w, h) => h.Base == w.FindActor("Mover76"),
                    },
                    P(55, -3930, radius: 22),
                    P(55, -4088, radius: 18, cast: 105, wait: 75, castTarget: "Ectoblob17", name: "cast Skurge at the second descent step"),
                    new Waypoint
                    {
                        At = new Vector(55, -4088, 0), Radius = 30, Name = "extend the second descent step",
                        Until = (w, _) => w.FindActor("Mover91").Location.Y >= -4225f,
                    },
                    P(55, -4114, radius: 12),
                    P(54, -4129, radius: 9, jump: true, strafe: true),
                    new Waypoint
                    {
                        At = new Vector(-114, -4208, 0), Radius = 25, Name = "land on the second descent step", UseStrafe = true,
                        Until = (w, h) => h.Base == w.FindActor("Mover91"),
                    },
                    P(-315, -4218, radius: 22),
                    P(-517, -4215, radius: 18, cast: 105, wait: 78, castTarget: "Ectoblob18", name: "cast Skurge at the third descent step"),
                    new Waypoint
                    {
                        At = new Vector(-517, -4215, 0), Radius = 28, Name = "extend the third descent step",
                        Until = (w, _) => w.FindActor("Mover78").Location.X >= -705f,
                    },
                    P(-550, -4194, radius: 13, strafe: true),
                    P(-561, -4184, radius: 9, jump: true, strafe: true),
                    new Waypoint
                    {
                        At = new Vector(-696, -4016, 0), Radius = 25, Name = "land on the third descent step", UseStrafe = true,
                        Until = (w, h) => h.Base == w.FindActor("Mover78"),
                    },
                    P(-704, -3652, radius: 22),
                    P(-704, -3471, radius: 20, wait: 1),
                    P(-511, -3452, radius: 22),
                    P(-330, -3456, radius: 22),
                    new Waypoint
                    {
                        At = new Vector(-127, -3441, 0), Radius = 22, Name = "reach the lower floor",
                        Until = (_, h) => h.Location.Z < -960f,
                    },
                    P(-127, -3128, radius: 24, wait: 1, name: "enter the lower creature cages"),
                    // The second snail charges to the west, so cage it first and then guide the first snail east.
                    P(-350, -3088, radius: 18, cast: 84, wait: 75, castTarget: "orangesnail6", name: "stun the first lower snail"),
                    P(-121, -3191, radius: 18, cast: 76, wait: 56, castTarget: "orangesnail3", name: "stun the second lower snail"),
                    P(-136, -3153, radius: 15, cast: 62, wait: 55, castTarget: "orangesnail6"),
                    P(-199, -3160, radius: 12, cast: 62, wait: 55, castTarget: "orangesnail3", name: "push the west snail away from the lift"),
                    P(-292, -3084, radius: 13, cast: 62, wait: 55, castTarget: "orangesnail3"),
                    P(-397, -3010, radius: 13, cast: 62, wait: 55, castTarget: "orangesnail3"),
                    P(-479, -3055, radius: 13, cast: 62, wait: 55, castTarget: "orangesnail3"),
                    P(-560, -2987, radius: 13, cast: 62, wait: 55, castTarget: "orangesnail3"),
                    P(-479, -2804, radius: 16, cast: 62, wait: 75, castTarget: "orangesnail3", name: "push the west snail into its cage"),
                    new Waypoint
                    {
                        At = new Vector(-479, -2804, 0), Radius = 28, Name = "close the west snail cage",
                        Until = (w, _) => w.FindActor("Counter2") is Counter { NumToCount: 1 },
                    },
                    P(-475, -3063, radius: 17, cast: 70, wait: 60, castTarget: "orangesnail6", name: "stun the remaining lower snail"),
                    P(-579, -3008, radius: 16),
                    P(-577, -2834, radius: 10, cast: 60, wait: 50, castTarget: "orangesnail6", name: "push the remaining snail east"),
                    P(-495, -2834, radius: 11, cast: 58, wait: 50, castTarget: "orangesnail6"),
                    P(-406, -2834, radius: 11, cast: 58, wait: 50, castTarget: "orangesnail6"),
                    P(-318, -2834, radius: 11, cast: 58, wait: 50, castTarget: "orangesnail6"),
                    P(-231, -2834, radius: 11, cast: 58, wait: 50, castTarget: "orangesnail6"),
                    P(-139, -2930, radius: 11, cast: 55, wait: 47, castTarget: "orangesnail6"),
                    P(-60, -2877, radius: 11, cast: 55, wait: 47, castTarget: "orangesnail6"),
                    // The stun expires near the middle of this aisle. Stun the snail again before the final pushes.
                    P(39, -2919, radius: 11, cast: 69, wait: 60, castTarget: "orangesnail6", name: "stun the east snail again"),
                    P(-24, -2827, radius: 11, cast: 58, wait: 50, castTarget: "orangesnail6"),
                    P(63, -2821, radius: 11, cast: 58, wait: 50, castTarget: "orangesnail6"),
                    P(150, -2815, radius: 11, cast: 58, wait: 50, castTarget: "orangesnail6"),
                    P(238, -2809, radius: 11, cast: 58, wait: 66, castTarget: "orangesnail6", name: "push the east snail into its cage"),
                    new Waypoint
                    {
                        At = new Vector(238, -2809, 0), Radius = 28, Name = "open the lower creature gate",
                        Until = (w, _) => w.FindActor("Counter2") is Counter { NumToCount: 0 }
                            && w.FindActor("Mover26") is Mover { KeyNum: 1, bInterpolating: false }
                            && w.FindActor("Mover27") is Mover { KeyNum: 1, bInterpolating: false },
                    },
                    P(85, -2708, radius: 22),
                    P(-127, -2598, radius: 22),
                    P(-127, -2308, radius: 22, wait: 1, name: "pass the lower creature gate"),
                    P(-129, -1995, radius: 19),
                    P(-127, -1835, radius: 19),
                    P(-141, -1768, radius: 16, cast: 94, wait: 75, castTarget: "Ectoblob1", name: "cast Skurge at the lower staircase"),
                    new Waypoint
                    {
                        At = new Vector(-141, -1768, 0), Radius = 33, Name = "raise the lower staircase",
                        Until = (w, _) => w.FindActor("Mover54") is Mover { KeyNum: 1, bInterpolating: false },
                    },
                }.Concat(DungeonAfterLowerStaircase()).Concat(DungeonFirstMixer()).Concat(DungeonSecondMixer())
                    .Concat(DungeonThirdMixer()).Concat(DungeonFourthMixer()).Concat(DungeonClimbingRoom())
                    .Concat(DungeonWanderingBridge()).Concat(DungeonFinalStoreroom())),
                };
            case "entryhall_hub@070":
                return new() { Touch("CutScene28"), Trig("TriggerChangeLevel6") };
            // ---- Sprout's Diffindo lesson, Ch3Diffindo, the greenhouse (Adv4) ----
            case "entryhall_hub@080":
                return new() { Duel(run), Trig("TriggerChangeLevel2") };
            case "grounds_hub@080":   // matches 0–2 (unlocked from GState 40/50/80) at the board first, then Sprout's lesson
                return new() { Quid(run), Script("lesson_diffindo", 40) };
            case "ch3diffindo@090":
                return new() { Script("ch3_challenge", 40) };
            case "grounds_hub@090":
                return new() { Touch("CutScene7"), Trig("TriggerChangeLevel2") };
            case "adv4greenhouse@090":
                return new() { Walk("Greenhouse from the entry gate to the Boomslang skin", GreenhouseRoute()) };
            // ---- the house point ceremony, the bean room, Nick petrified, Dumbledore's office, the bit of Goyle ----
            case "entryhall_hub@095":
                return new() { Touch("CutScene10") };
            case "beanrewardroom@100":
                return new() { Wait(30000, "BeanRoomTimerManager0 → EndLevel"), Trig("TriggerChangeLevel17") };
            case "entryhall_hub@100":
                return new() { Duel(run), Trig("TriggerChangeLevel1") };
            case "grandstaircase_hub@100":
                return new() { Touch("CutScene16"), Touch("CutScene18"), Touch("CutScene20"), Touch("CutScene25") };
            case "entryhall_hub@110":
                return new() { Duel(run), Touch("CutScene48"), Trig("TriggerChangeLevel7") };
            case "adv6goyle@110":
                return new() { Script("adv6_goyle", 40) };
            case "adv6goyle@115":
                return new() { H213GoyleTests.GoyleRoute() };
            case "grandstaircase_hub@110":
            case "grandstaircase_hub@115":
                return new() { Touch("CutScene41"), Trig("TriggerChangeLevel0") };
            // ---- Polyjuice: the Slytherin common room (Adv7), Lockhart's Spongify lesson, Ch4Spongify ----
            case "entryhall_hub@120":
                return new() { Touch("CutScene45"), Touch("CutScene49"), Trig("TriggerChangeLevel8") };
            case "adv7slythcomroom@120":
                return new() { Script("adv7_path", 40) };
            case "adv7slythcomroom@130":   // Entryhall_hub CutScene49: Harry ChangeGameState GState130, trigger ChangeLevelAdv7SCR
                // H2.13 §30: the whole level by player input (bridge, common room, Draco, back to Harry, sneaking out)
                return new() { Walk("Adv7 from the entrance to the ending", H213SlytherinTests.BridgeRoute()
                    .Concat(H213SlytherinTests.CommonRoomRoute()).Concat(H213SlytherinTests.EscapeRoute()).ToArray()) };
            case "entryhall_hub@130":   // duel 7; matches 3 and 4 on the grounds' board (unlocked from 100/130)
                return new() { Duel(run), When(h => run.NextMatch(h) >= 0, Trig("TriggerChangeLevel2")), Trig("TriggerChangeLevel1") };
            case "grounds_hub@130":
            case "grounds_hub@150":
                return new() { Quid(run), Trig("TriggerChangeLevel1") };
            case "grandstaircase_hub@130":
                return new() { Script("lesson_spongify", 40) };
            case "ch4spongify@140":
                return new() { Script("ch4_challenge", 40) };
            // ---- the ceremony, Moaning Myrtle, Riddle's diary (Sepia_Hallway) ----
            case "entryhall_hub@140":
                return new() { Duel(run), Touch("CutScene10") };
            case "beanrewardroom@140":
            case "beanrewardroom@145":
                return new() { Wait(30000, "BeanRoomTimerManager0 → EndLevel") };
            case "entryhall_hub@145":
                return new() { Duel(run), Touch("CutScene59"), Trig("TriggerChangeLevel1") };   // the last duel (unlocked from 145)
            case "grandstaircase_hub@145":
                return new() { Touch("CutScene5"), Touch("CutScene33") };
            case "sepia_hallway@150":
                return new() { Script("sepia", 40) };
            // ---- the diary stolen, Hagrid arrested, the Forbidden Forest (Adv8), Aragog (Adv9) ----
            case "entryhall_hub@150":
                // the last duel, the final (all five won), the Gryffindor challenge (Ch7), then the night: CutScene82 triggers
                // GroundsNight (81 beside it: GroundsHub)
                return new() { Duel(run), When(h => run.NextMatch(h) >= 0, Trig("TriggerChangeLevel2")), When(h => run.Once("ch7"), Trig("TriggerChangeLevel11")),
                    Bump("CutScene82"), Trig("TriggerChangeLevel12") };
            case "ch7gryffindor@150":
                return Stars();
            case "ch6wizardcard@170":
                // H2.13 hp2story2: Ch6 is now entered (the arrival travel is dropped as in the original). Shortened (labelled):
                // the course (Spongify pads, Lumos gargoyles, cards) is not played; Harry leaves the way he came in
                // (TriggerChangeLevel0 → Grandstaircase_hub). TriggerChangeLevel4 at the course's end leads to Ch6Wizardcard
                // itself (story run 2026-11-19: an endless reload loop), so it is not the way out used here.
                return new() { Trig("TriggerChangeLevel0") };
            case "grounds_night@150":
                return new() { Touch("CutScene64"), Trig("TriggerChangeLevel0") };
            case "adv8forest@150":
                // H2.13 §38: the whole forest walked by the test player (no touch shortcut)
                return H213ForestTests.Beats();
            case "adv9aragog@150":
                // H2.13 §34: both phases fought by the Aragog test player (no console callstate)
                return H213AragogTests.Beats(new H213AragogTests.AragogBot());
            // ---- the mystery solved, the Chamber of Secrets (Adv11a/b, Adv12), the house cup, the credits ----
            case "grandstaircase_hub@160":
                return new() { Touch("CutScene34"), Trig("TriggerChangeLevel15") };
            case "entryhall_hub@170":
                return new() { Trig("TriggerChangeLevel1") };
            case "grandstaircase_hub@170":
                // the wizard card challenge (Ch6) once, then Myrtle's bathroom → the Chamber
                return new() { When(h => run.Once("ch6"), Trig("TriggerChangeLevel3")), Touch("CutScene36"), Touch("CutScene24"), Trig("TriggerChangeLevel6") };
            case "adv11acorridor@170":
                // H2.13 §35: the pipes by the walking test player (no touch shortcuts)
                return H213CorridorTests.Beats();
            case "adv11bsecrets@170":
                // H2.13 §42: the upper rooms (crab room, grate pads, cage, basement) by the test players to the shaft corridor;
                // the shafts and beams shortened (labelled: Harry is put on the chase's start scene, CutScene9); the boulder
                // chase (§7/§39) and, after the crash, the room below and the pendulum room (§36) walked
                return H213SecretsTests.Beats();
            case "adv12chamber@170":
                // H2.13 §32: the corridor walked and both battles fought by the Basilisk test player (no console BeatBoss)
                return H213BasiliskTests.Beats(new H213BasiliskTests.BasiliskBot());
            case "grandstaircase_hub@180":
                return new() { Trig("TriggerChangeLevel1") };
            case "entryhall_hub@180":
                return new() { Touch("CutScene18"), Trig("TriggerChangeLevel16") };
        }
        return null;
    }

    /// <summary>Diagnostics (env H213_DIAG=Map@GSTATE@Prev[@ticks]): the cut threads' pending cues and last commands every
    /// 300 ticks with no input.</summary>
    [SkippableFact]
    public void DiagCutThreads()
    {
        var spec = Environment.GetEnvironmentVariable("H213_DIAG");
        Skip.If(string.IsNullOrEmpty(spec), "H213_DIAG not set");
        var p = spec.Split('@');
        var travel = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["CurrentGameState"] = p[1], ["PreviousLevelName"] = p[2] };
        int to = p.Length > 3 ? int.Parse(p[3]) : 1200;
        if (Environment.GetEnvironmentVariable("H213_PRE") == "1")
        {
            // the scripts before BeginPlay (a level that travels on at once)
            var game = TestData.RequireHP2();
            var w0 = Hp2Classes.LoadLevel(game, H22FlowTests.Registry(game), p[0]);
            foreach (var cs in w0.AllActors<CutScene>())
                for (int i = 0; i < cs.aThreadScripts.Length; i++)
                    if (!string.IsNullOrEmpty(cs.aThreadScripts[i])) _o.WriteLine($"  {cs.ObjectName} load {cs.bLevelLoadStarts} thread {i}: {cs.aThreadScripts[i].Replace("\r", "").Replace("\n", " | ")}");
            return;
        }
        H24TransitionTests.Leg(p[0], travel, 0, to, null, null, (run, f) =>
        {
            if (f == 1 || f == 2 || f == 10 || f == 20 || f == 40 || f == 60 || f == 90)
                foreach (var name in (Environment.GetEnvironmentVariable("H213_FIND") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    foreach (var a in run.World.Actors.Where(a => a != null && (a.ObjectName.ToString().StartsWith(name, StringComparison.OrdinalIgnoreCase) || string.Equals(a.CutName.ToString(), name, StringComparison.OrdinalIgnoreCase))))
                    {
                        if (f == 1)
                        {
                            var l = a.Location;
                            a.XLevel.SingleLineCheck(out var z0, a, new Vector(l.X, l.Y, l.Z - 200), new Vector(l.X, l.Y, l.Z + 50), HP.Sim.Collision.TraceFlags.AllColliding, Vector.Zero);
                            a.XLevel.SingleLineCheck(out var z1, a, new Vector(l.X, l.Y, l.Z - 27), l, HP.Sim.Collision.TraceFlags.AllColliding, new Vector(a.CollisionRadius, a.CollisionRadius, a.CollisionHeight));
                            a.GetCollisionBoundingBox(out var bb0, out var bb1);
                            _o.WriteLine($"  collision box {bb0} .. {bb1} type {a.CollideType} mesh {a.Mesh}");
                            if (a.XLevel.Anims is HP.Sim.IMeshCollisionData md && md.TryGetMeshBounds(a.Mesh, out var mb)) _o.WriteLine($"  mesh bounds {mb.Min}..{mb.Max} origin {mb.Origin} scale {mb.Scale} rot {mb.RotOrigin} skel {mb.Skeletal} prepivot {a.PrePivot} align {a.MeshAlignOffsetZ()} rot {a.Rotation} draw {a.DrawScale}");
                            _o.WriteLine($"  floor zero-extent {z0.Location} {z0.Actor?.ObjectName} t {z0.Time}; with extent t {z1.Time} n {z1.Normal} {z1.Actor?.ObjectName}");
                        }
                        _o.WriteLine($"  find {name}: {a.ObjectName} {a.GetType().FullName} cut '{a.CutName}' del {a.bDeleteMe} inGS {a.bInCurrentGameState} state {a.GetStateName()} hidden {a.bHidden} at {a.Location} phys {a.Physics} base {a.Base?.ObjectName} zone {a.Region.ZoneNumber} leaf {a.Region.iLeaf}");
                    }
            if (f == 1)
                foreach (var name in (Environment.GetEnvironmentVariable("H213_SCRIPT") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    if (run.World.FindActor(name) is CutScene cs)
                        for (int i = 0; i < cs.aThreadScripts.Length; i++)
                            if (!string.IsNullOrEmpty(cs.aThreadScripts[i])) _o.WriteLine($"  {name} file '{cs.FileName}' thread {i}: {cs.aThreadScripts[i].Replace("\r", "").Replace("\n", " | ")}");
            if (f % (Environment.GetEnvironmentVariable("H213_EVERY") is string ev ? int.Parse(ev) : 300) != 0) return;
            _o.WriteLine($"--- {f} harry {run.Host.PawnOf(0).GetStateName()} travel {Hp2LevelFlow.PendingTravel(run.World)}");
            foreach (var cs in run.World.AllActors<CutScript>().Where(c => c.bPlaying))
                _o.WriteLine($"  {cs.parentCutScene?.ObjectName}:{cs.parentCutScene?.FileName} {cs.ObjectName} {cs.GetStateName()} ff {cs.bFastForward} last '{cs.lastCommand}' pending [{string.Join(",", cs.aPendingCues.Take(cs.nPendingCues))}] timer '{cs.pendingTimerCue}'");
        }, Environment.GetEnvironmentVariable("H213_SKIP") is string sk ? f => f >= int.Parse(sk) && f % 8 == 0
            ? new List<DeviceInput> { new DeviceInput { Buttons = DeviceButtons.SkipCutScene, Pressed = DeviceButtons.SkipCutScene } }
            : new List<DeviceInput> { new DeviceInput { Buttons = f >= int.Parse(sk) ? DeviceButtons.SkipCutScene : 0 } } : null);
    }

    /// <summary>Diagnostics (env H213_DUEL=Map[@GSTATE]): the duel test player in a duel map, health and spells every 20 ticks.</summary>
    [SkippableFact]
    public void DiagDuel()
    {
        var spec = Environment.GetEnvironmentVariable("H213_DUEL");
        Skip.If(string.IsNullOrEmpty(spec), "H213_DUEL not set");
        var p = spec.Split('@');
        var travel = p.Length > 1 ? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["CurrentGameState"] = p[1], ["PreviousLevelName"] = "Entryhall_hub" } : null;
        var bot = new Hp2StoryRunner.DuelBot();
        DeviceInput din = default;
        var leg = H24TransitionTests.Leg(p[0], travel, 0, 4000, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var d = h.DuelOpponent as Duellist;
            if (f % 100 == 0)
                _o.WriteLine($"{f} snake {string.Join(",", run.World.Actors.Where(a => a != null && a.CutName == "Snake").Select(a => $"{a.ObjectName} del {a.bDeleteMe} {a.GetStateName()}"))} cuts {string.Join(",", run.World.AllActors<CutScene>().Where(c => c.bPlaying).Select(c => c.ObjectName))}");
            if (f % 20 == 0 && h.bInDuelingMode)
                _o.WriteLine($"{f} harry hp {h.GetHealthCount()} {h.HarryAnimChannel?.GetStateName()} rebound {h.bReboundingSpells} | opp {d?.ObjectName} {d?.GetStateName()} hp {d?.Health} | spells {string.Join(",", run.World.AllActors<baseSpell>().Where(s => !s.bDeleteMe).Select(s => $"{s.GetType().Name}:{(s.Owner == h ? "H" : "O")}:{HP.Sim.UScript.VSize(s.Location - h.Location):0}"))} def {bot.Defences} casts {bot.Casts}");
        }, f => new List<DeviceInput> { din }, (run, f) =>
        {
            din = new DeviceInput();
            var h = (harry)run.Host.PawnOf(0);
            if (h.CutNotifyActor != null && f % 8 == 0) { din.Buttons = DeviceButtons.SkipCutScene; din.Pressed = DeviceButtons.SkipCutScene; }
            bot.Think(run.World, h, f, ref din);
        });
        _o.WriteLine($"travel {leg.Travel} at {leg.Ticks}");
    }

    /// <summary>
    /// hp2net2's single-player report: after a won match, Grounds_hub left Harry in a cut idle with no scene playing. Match 0
    /// won by the broom test player (GState 080, entered from Grounds_hub), then Grounds_hub with the match's travel and no
    /// input: Harry must get control back (PlayerWalking, not captured) once the arrival scenes end.
    /// </summary>
    [SkippableFact]
    public void GroundsAfterWonMatchGivesControlBack()
    {
        var game = TestData.RequireHP2();
        var bot = new H212QuidditchTests.BroomBot();
        var start = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["CurrentGameState"] = Environment.GetEnvironmentVariable("H213_GS") ?? "GSTATE080", ["PreviousLevelName"] = "Grounds_hub", ["curQuidMatchNum"] = 0 };
        if (Environment.GetEnvironmentVariable("H213_GS") == "none") start = null;   // Quidditch loaded directly (hp2net2's run)
        var q = H24TransitionTests.Leg("Quidditch", start, 0, 12000, null, null, (run, f) =>
            bot.Think(run.World.Actors.OfType<QuidditchDirector>().First(), (BroomHarry)run.Host.PawnOf(0), f), f => bot.Input());
        Assert.Equal("Grounds_Hub.unr", q.Travel);
        Assert.True(((harry)q.Host.PawnOf(0)).quidGameResults[0].bWon);
        var travel = Hp2LevelFlow.CaptureTravel((PlayerPawn)q.Host.PawnOf(0), H22FlowTests.Registry(game));
        _o.WriteLine($"travel: {string.Join(", ", travel.Where(kv => kv.Value is string || kv.Value is int || kv.Value is bool).Select(kv => kv.Key + "=" + kv.Value))}");
        int control = -1;
        string last = null;
        H24TransitionTests.Leg("Grounds_hub", travel, 0, 3000, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            string s = $"{h.GetStateName()} cutNotify {h.CutNotifyActor?.ObjectName} cuts [{string.Join(",", run.World.AllActors<CutScene>().Where(c => c.bPlaying).Select(c => c.ObjectName + ":" + c.FileName))}]";
            if (s != last) _o.WriteLine($"{f} {s}");
            last = s;
            if (control < 0 && h.GetStateName() == "PlayerWalking" && h.CutNotifyActor == null) control = f;
        });
        foreach (var e in CutDiagnostics.Errors(q.World).Take(5)) _o.WriteLine("CutError(match) " + e);
        Assert.True(control > 0, "Harry never got control back on Grounds_hub");
    }

    [SkippableFact]
    public void WillowCompletesWithNormalMovementAndCasts()
    {
        var run = new Hp2StoryRunner { PreventDamage = false };
        var travel = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["CurrentGameState"] = "GSTATE000",
            ["PreviousLevelName"] = "FlyingFordCutScene",
        };
        run.Play("Adv1Willow", travel, Hints, maxLegs: 1, legBudget: 18000);

        _o.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        Assert.True(leg.Travel == "Grounds_Night.unr", run.Log.ToString());
        Assert.Equal("GSTATE010", leg.GsOut);
    }

    [SkippableFact]
    public void DungeonQuestCompletesByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        // Bring the spells taught before Dungeon Quest, as the continuous campaign does.
        var harryAtEntry = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge) })
            harryAtEntry.AddToSpellBook(spell);
        var travel = new Dictionary<string, object>(H28AdventureTests.Adv3Travel) { [nameof(harry.SpellBook)] = harryAtEntry.SpellBook };
        run.Play("Adv3DungeonQuest", travel, Hints, maxLegs: 1, legBudget: 40000);

        _o.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        Assert.Contains(leg.Notes, line => line.Contains("reached ride the platform to the gargoyle jump"));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene2"));
        Assert.Contains(leg.Notes, line => line.Contains("reached descend the Lumos staircase"));
        Assert.Contains(leg.Notes, line => line.Contains("reached approach the ectoplasm falls"));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene5"));
        Assert.Contains(leg.Notes, line => line.Contains("reached cross the ectoplasm falls"));
        Assert.Contains(leg.Notes, line => line.Contains("reached enter the creature cages"));
        Assert.Contains(leg.Notes, line => line.Contains("reached stun the left snail"));
        Assert.Contains(leg.Notes, line => line.Contains("reached drop the left snail into the shaft"));
        Assert.Contains(leg.Notes, line => line.Contains("reached stun the right snail"));
        Assert.Contains(leg.Notes, line => line.Contains("reached drop the right snail into the shaft"));
        Assert.Contains(leg.Notes, line => line.Contains("reached raise both fire crabs"));
        Assert.Contains(leg.Notes, line => line.Contains("reached cage the right fire crab"));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene0"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the upper creature gate"));
        Assert.Contains(leg.Notes, line => line.Contains("reached pass the upper creature gate"));
        Assert.Contains(leg.Notes, line => line.Contains("reached extend the first descent step"));
        Assert.Contains(leg.Notes, line => line.Contains("reached land on the first descent step"));
        Assert.Contains(leg.Notes, line => line.Contains("reached extend the second descent step"));
        Assert.Contains(leg.Notes, line => line.Contains("reached land on the second descent step"));
        Assert.Contains(leg.Notes, line => line.Contains("reached extend the third descent step"));
        Assert.Contains(leg.Notes, line => line.Contains("reached land on the third descent step"));
        Assert.Contains(leg.Notes, line => line.Contains("reached enter the lower creature cages"));
        Assert.Contains(leg.Notes, line => line.Contains("reached close the west snail cage"));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene1"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the lower creature gate"));
        Assert.Contains(leg.Notes, line => line.Contains("reached pass the lower creature gate"));
        Assert.Contains(leg.Notes, line => line.Contains("reached raise the lower staircase"));
        Assert.Contains(leg.Notes, line => line.Contains("reached land on the lower staircase"));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene8"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the second gate row"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the first gate row"));
        Assert.Contains(leg.Notes, line => line.Contains("reached ride the descending lift"));
        Assert.Contains(leg.Notes, line => line.Contains("reached land inside the gate maze"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the storage corridor"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the storeroom exit"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the cauldron room approach"));
        Assert.Contains(leg.Notes, line => line.Contains("reached leave the first mixer"));
        Assert.Contains(leg.Notes, line => line.Contains("reached leave the second mixer"));
        Assert.Contains(leg.Notes, line => line.Contains("reached leave the third mixer"));
        Assert.Contains(leg.Notes, line => line.Contains("reached leave the fourth mixer"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the cauldron-room save book"));
        Assert.Contains(leg.Notes, line => line.Contains("reached enter the wandering bridge room"));
        Assert.Contains(leg.Notes, line => line.Contains("reached cross the wandering bridge"));
        Assert.Contains(leg.Notes, line => line.Contains("reached land below the storeroom trapdoor"));
        Assert.Contains(leg.Notes, line => line.Contains("reached climb into the Bicorn Horn storeroom"));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene3 Adv3DungeonQuestEnd"));
        Assert.Equal("GSTATE070", leg.GsOut);
        Assert.Empty(leg.NewUnported);
        Assert.Equal("Entryhall_hub", Hp2LevelFlow.MapOfUrl(leg.Travel), ignoreCase: true);
    }

    [SkippableFact]
    public void GreenhouseCompletesByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        var harryAtEntry = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo) })
            harryAtEntry.AddToSpellBook(spell);
        var travel = new Dictionary<string, object>(H28AdventureTests.Adv4Travel) { [nameof(harry.SpellBook)] = harryAtEntry.SpellBook };
        run.Play("Adv4Greenhouse", travel, Hints, maxLegs: 1, legBudget: 22000);

        _o.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        Assert.Contains(leg.Notes, line => line.Contains("reached climb the second garden stairs"));
        Assert.Contains(leg.Notes, line => line.Contains("reached turn the greenhouse bridge"));
        Assert.Contains(leg.Notes, line => line.Contains("reached turn the bridge toward the greenhouse"));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene2"));
        Assert.Contains(leg.Notes, line => line.Contains("reached cut the third spider web"));
        Assert.Contains(leg.Notes, line => line.Contains("reached press the plank button"));
        Assert.Contains(leg.Notes, line => line.Contains("cut CutScene1"));
        Assert.Equal("GSTATE095", leg.GsOut);
        Assert.Equal("Entryhall_hub", Hp2LevelFlow.MapOfUrl(leg.Travel), ignoreCase: true);
        Assert.Empty(leg.CutErrors);
        Assert.Empty(leg.NewUnported);
    }

    [SkippableFact]
    public void StoryPlaythrough()
    {
        int maxLegs = int.TryParse(Environment.GetEnvironmentVariable("H213_LEGS"), out var n) ? n : 200;
        Unported.Reset();
        var run = new Hp2StoryRunner();
        // H213_START=Map@GSTATEnnn@PreviousLevel: start mid-story (iteration only; the counters and spells are not carried)
        var start = Environment.GetEnvironmentVariable("H213_START");
        if (string.IsNullOrEmpty(start)) run.Play("PrivetDr", null, Hints, maxLegs, legBudget: 40000);
        else
        {
            var p = start.Split('@');
            run.Play(p[0], new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["CurrentGameState"] = p[1], ["PreviousLevelName"] = p.Length > 2 ? p[2] : "Entryhall_hub" }, Hints, maxLegs, legBudget: 40000);
        }
        var dir = TestData.Work("hp2story");
        Directory.CreateDirectory(dir);
        var unported = Unported.Calls();
        run.Log.AppendLine($"legs {run.Legs.Count}, ticks {run.Global}, credits {run.CreditsShown}, duels won [{string.Join(",", run.DuelsWon.OrderBy(d => d))}], unported {unported.Count}");
        foreach (var kv in unported) run.Log.AppendLine($"  unported {kv.Key} x{kv.Value}");
        File.WriteAllText(Path.Combine(dir, string.IsNullOrEmpty(start) ? "playthrough.txt" : "playthrough_part.txt"), run.Log.ToString());
        _o.WriteLine(run.Log.ToString());
        if (!string.IsNullOrEmpty(start) || maxLegs < 200) return;   // iteration runs: log only
        Assert.True(run.CreditsShown, "the story reaches the end credits");
        Assert.Empty(run.Legs.Where(l => l.Travel == null && l.Stop != "credits").Select(l => $"{l.No} {l.Map}: {l.Stop}"));
        var dungeon = Assert.Single(run.Legs, leg => leg.Map.Equals("Adv3DungeonQuest", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached descend the Lumos staircase"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached open the second gate row"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached reach the cauldron room approach"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached leave the first mixer"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached leave the second mixer"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached leave the third mixer"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached reach the cauldron-room save book"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached enter the wandering bridge room"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached cross the wandering bridge"));
        Assert.Contains(dungeon.Notes, line => line.Contains("reached climb into the Bicorn Horn storeroom"));
        Assert.Contains(dungeon.Notes, line => line.Contains("cut CutScene3 Adv3DungeonQuestEnd"));
        Assert.Equal("GSTATE070", dungeon.GsOut);
        var greenhouse = Assert.Single(run.Legs, leg => leg.Map.Equals("Adv4Greenhouse", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(greenhouse.Notes, line => line.Contains("reached press the plank button"));
        Assert.Contains(greenhouse.Notes, line => line.Contains("cut CutScene1"));
        Assert.Equal("GSTATE095", greenhouse.GsOut);
        var goyle = Assert.Single(run.Legs, leg => leg.Map.Equals("Adv6Goyle", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(goyle.Notes, line => line.Contains("reached open the main barn doors"));
        Assert.Equal("Grandstaircase_hub", Hp2LevelFlow.MapOfUrl(goyle.Travel), ignoreCase: true);
        Assert.Empty(unported);
    }
}

/// <summary>The story playthrough asserts on HP.Game.HP2.Unported, a process-wide record: it runs alone, after the
/// parallel tests (their stubs would otherwise show up in its count).</summary>
[CollectionDefinition(nameof(H213StoryAlone), DisableParallelization = true)]
public class H213StoryAlone { }
