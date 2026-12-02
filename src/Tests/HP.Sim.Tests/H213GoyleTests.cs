using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp2Autopilot;
using static HP.Sim.Tests.Hp2StoryRunner;

namespace HP.Sim.Tests;

[Collection(nameof(H213StoryAlone))]
public class H213GoyleTests
{
    readonly ITestOutputHelper _output;
    public H213GoyleTests(ITestOutputHelper output) { _output = output; }

    static Waypoint Lever(int index) =>
        P(-2560, -1935, radius: 14, cast: 106, wait: 108, castTarget: $"spellTrigger{index}", strafe: true);

    internal static Beat GoyleRoute() => Walk("Goyle from the entrance through the barn", new[]
    {
        // Climb the stair tower and walk outside the left arch to the hanging beam.
        P(-892, -2080, radius: 23),
        P(-883, -2190, radius: 23),
        P(-832, -2280, radius: 25),
        P(-761, -2345, radius: 22),
        P(-584, -2352, radius: 25, name: "climb from the entry passage"),
        P(-284, -2338, radius: 25),
        P(180, -2270, radius: 20),
        P(169, -2196, radius: 14),
        P(-28, -2191, radius: 15),
        P(-144, -2206, radius: 15),
        P(-185, -2260, radius: 15),
        P(-185, -2336, radius: 15),
        P(-185, -2440, radius: 15),
        P(-142, -2505, radius: 15),
        P(-59, -2530, radius: 15),
        P(81, -2530, radius: 15),
        P(141, -2490, radius: 15),
        P(190, -2400, radius: 15),
        P(208, -2312, radius: 15),
        P(180, -2228, radius: 15),
        P(141, -2190, radius: 15, name: "reach the tower's upper landing"),
        P(-63, -2150, radius: 15),
        P(-61, -2030, radius: 15),
        P(-26, -1924, radius: 15),
        P(414, -1924, radius: 18),
        P(636, -1960, radius: 16, cast: 90, wait: 55, castTarget: "DiffindoVines0", name: "clear the left arch", strafe: true),
        P(635, -2100, radius: 16),
        P(511, -2100, radius: 15),
        P(404, -2100, radius: 14),
        P(398, -2190, radius: 14, cast: 90, wait: 54, castTarget: "DiffindoVines2", name: "lower the wooden beam", strafe: true),
        new Waypoint
        {
            At = new Vector(398, -2190, 0), Radius = 18, Name = "wait for the beam to fall",
            Until = (w, _) => w.FindActor("Mover2") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(405, -2326, radius: 7, jump: true, strafe: true),
        P(405, -2440, radius: 11, strafe: true),
        P(405, -2545, radius: 11, strafe: true),
        P(405, -2598, radius: 8, jump: true, strafe: true),
        P(405, -2630, radius: 12, strafe: true),
        P(600, -2630, radius: 18, strafe: true),
        P(1000, -2631, radius: 18, strafe: true),
        P(1393, -2620, radius: 18, strafe: true),
        P(1394, -2543, radius: 18),
        P(1400, -2530, radius: 17, cast: 90, wait: 55, castTarget: "DiffindoWeb2", name: "open the far living-room window", strafe: true),
        P(1530, -2454, radius: 18),
        // Cross the roof beam and descend through the chimney.
        P(1645, -2460, radius: 13),
        P(1685, -2460, radius: 7, jump: true),
        new Waypoint
        {
            At = new Vector(1952, -2460, 0), Radius = 17, Name = "land on the roof beam", UseStrafe = true,
            Until = (_, h) => h.Location.Z is > 590f and < 662f,
        },
        P(1952, -2330, radius: 16, strafe: true),
        P(1969, -2330, radius: 7, jump: true, strafe: true),
        P(2260, -2330, radius: 18, name: "land inside the chimney", strafe: true),
        P(2247, -2320, radius: 15, cast: 88, wait: 56, castTarget: "DiffindoWeb10", name: "open the chimney window", strafe: true),
        P(2265, -2253, radius: 12),
        P(2312, -2246, radius: 10),
        P(2389, -2247, radius: 16, cast: 87, wait: 90, castTarget: "GridMover0", name: "push the chimney block", strafe: true),
        P(2392, -2308, radius: 17),
        P(2380, -2433, radius: 18),
        P(2429, -2430, radius: 16),
        P(2445, -2388, radius: 16),
        P(2400, -2415, radius: 17),
        P(2170, -2415, radius: 19, name: "leave the chimney through the fireplace"),
        P(2060, -2410, radius: 21),
        // Climb to the courtyard and open its exit with the pressure plate.
        P(2060, -1790, radius: 23),
        P(2064, -1580, radius: 20),
        P(2030, -1428, radius: 18),
        P(1966, -1400, radius: 17),
        P(1844, -1382, radius: 19),
        P(1696, -1380, radius: 20, name: "reach the courtyard save book"),
        P(1440, -1384, radius: 20),
        P(1098, -1410, radius: 22),
        P(897, -1410, radius: 18),
        P(897, -1125, radius: 20, cast: 83, wait: 58, castTarget: "firecrabLarge5", name: "stun the courtyard fire crab", strafe: true),
        P(897, -1125, radius: 20, cast: 83, wait: 48, castTarget: "firecrabLarge5", name: "flip the courtyard fire crab", strafe: true),
        P(760, -1054, radius: 21),
        P(696, -907, radius: 18, cast: 82, wait: 52, castTarget: "firecrabLarge5", name: "push the fire crab away from the plate", strafe: true),
        P(784, -896, radius: 18, cast: 82, wait: 56, castTarget: "firecrabLarge5", strafe: true),
        P(850, -895, radius: 8, jump: true),
        new Waypoint
        {
            At = new Vector(896, -896, 0), Radius = 21, Name = "press the fire crab courtyard plate",
            Until = (w, _) => w.FindActor("Mover0") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(897, -495, radius: 19),
        P(896, -340, radius: 19, name: "leave the fire crab courtyard"),
        // Climb above the lawn, then use the gargoyle to lower the rooftop step.
        P(895, -210, radius: 16),
        P(896, 160, radius: 20),
        P(905, 518, radius: 22),
        P(894, 890, radius: 20, cast: 88, wait: 65, castTarget: "DiffindoWeb1", name: "open the stair room behind the lawn", strafe: true),
        P(892, 1195, radius: 19),
        P(800, 1230, radius: 19),
        P(654, 1220, radius: 16),
        P(650, 1151, radius: 17),
        P(650, 1090, radius: 16),
        P(659, 989, radius: 16),
        P(898, 966, radius: 17, cast: 86, wait: 76, castTarget: "GridMover2", name: "push the block above the lawn", strafe: true),
        P(898, 966, radius: 17, cast: 86, wait: 70, castTarget: "GridMover2", strafe: true),
        P(788, 927, radius: 15),
        P(777, 757, radius: 15),
        P(829, 713, radius: 16),
        P(885, 666, radius: 17, name: "reach the upper landing"),
        P(895, 658, radius: 10),
        P(909, 642, radius: 7, jump: true, strafe: true),
        new Waypoint
        {
            At = new Vector(1100, 607, 0), Radius = 19, Name = "jump from the window to the high lawn", UseStrafe = true,
            Until = (_, h) => h.Location.Z > 400f,
        },
        P(1178, 579, radius: 15, cast: 75, wait: 47, castTarget: "SpikyPlant1", name: "clear the higher lawn", strafe: true),
        P(1214, 485, radius: 18),
        P(1222, 310, radius: 16),
        P(1220, 165, radius: 18),
        P(1282, 161, radius: 14),
        P(1345, 160, radius: 14),
        P(1409, 164, radius: 14),
        P(1510, 164, radius: 15),
        P(1572, 166, radius: 8, jump: true),
        new Waypoint
        {
            At = new Vector(1620, 165, 0), Radius = 18, Name = "mount the penultimate stair",
            Until = (_, h) => h.Location.Z > 805f,
        },
        P(1623, 215, radius: 10, cast: 105, wait: 65, castTarget: "gargoyle1", name: "light the upper gargoyle", strafe: true),
        P(1627, 312, radius: 16, strafe: true),
        P(1627, 525, radius: 16, strafe: true),
        new Waypoint
        {
            At = new Vector(1620, 620, 0), Radius = 16, Name = "reveal the rooftop step", UseStrafe = true,
            Until = (w, _) => w.FindActor("Mover44") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(1618, 589, radius: 12, cast: 68, wait: 8, castTarget: "Mover44", strafe: true),
        P(1617, 607, radius: 8, jump: true),
        new Waypoint
        {
            At = new Vector(1612, 673, 0), Radius = 18, Name = "mount the lowered rooftop step",
            Until = (_, h) => h.Location.Z > 875f,
        },
        P(1610, 737, radius: 14, name: "reach the rooftop passage"),
        // Return along the ledge below the windows and jump through the open one.
        P(1620, 605, radius: 14),
        P(1620, 384, radius: 14),
        P(1635, 384, radius: 7),
        P(1644, 384, radius: 5, jump: true),
        new Waypoint
        {
            At = new Vector(1730, 384, 0), Radius = 15, Name = "climb through the potion room window",
            Until = (_, h) => h.Location.Z > 945f,
        },
        P(1940, 379, radius: 20),
        P(2008, 396, radius: 20),
        P(2006, 696, radius: 16, name: "reach the potion room chocolate frog"),
        P(2008, 418, radius: 19),
        P(2008, 90, radius: 19),
        P(1990, -192, radius: 19),
        P(1840, -210, radius: 20),
        P(1740, -211, radius: 19),
        P(1648, -210, radius: 12, name: "leave the potion room through the north opening"),
        P(1638, -332, radius: 17),
        P(1600, -444, radius: 19, name: "reach the rooftop gardens"),
        // Cross the gardens and climb the window into the library entrance hall.
        P(1568, -511, radius: 18),
        P(1420, -516, radius: 18),
        P(1250, -512, radius: 19, cast: 78, wait: 51, castTarget: "SpikyPlant9", name: "clear the east garden path", strafe: true),
        P(1240, -372, radius: 18),
        P(1240, -219, radius: 18),
        P(1095, -216, radius: 18),
        P(896, -204, radius: 18),
        P(710, -200, radius: 18, cast: 80, wait: 55, castTarget: "SpikyPlant11", name: "clear the west garden path", strafe: true),
        P(492, -196, radius: 18, name: "cross the rooftop gardens"),
        P(480, -252, radius: 14),
        P(408, -252, radius: 6, jump: true),
        P(290, -252, radius: 17),
        P(100, -203, radius: 16),
        P(-24, -207, radius: 8, jump: true),
        P(-160, -207, radius: 16),
        P(-218, -137, radius: 16),
        P(-218, 160, radius: 17),
        new Waypoint
        {
            At = new Vector(-218, 330, 0), Radius = 20, Name = "reach the library entrance hall",
            Until = (_, h) => h.Location.Z > 940f,
        },
        P(-231, 382, radius: 15, cast: 95, wait: 75, castTarget: "DiffindoWeb0", name: "cut the library window web", strafe: true),
        new Waypoint
        {
            At = new Vector(-231, 382, 0), Radius = 19, Name = "open the library window and lower the step",
            Until = (w, _) => w.FindActor("Mover9") is Mover { KeyNum: 1, bInterpolating: false }
                && w.FindActor("Mover41") is Mover { KeyNum: 1, bInterpolating: false },
        },
        // Follow the outer sill to the library door without dropping into the lower courtyard.
        new Waypoint
        {
            At = new Vector(-423, 382, 0), Radius = 9, Name = "step onto the library ledge",
            Until = (_, h) => h.Location.Z > 940f,
        },
        P(-428, 284, radius: 11),
        P(-428, 175, radius: 11),
        P(-428, 117, radius: 9),
        P(-428, 99, radius: 7, jump: true),
        P(-525, 67, radius: 18),
        P(-718, 46, radius: 20),
        P(-720, -68, radius: 18),
        new Waypoint
        {
            At = new Vector(-754, -234, 0), Radius = 21, Name = "reach the library save book",
            Until = (_, h) => h.Location.Z > 930f,
        },
        P(-747, -254, radius: 16, cast: 75, wait: 39, castTarget: "CornishPixie6", name: "clear the library entrance pixie", strafe: true, castIfPresent: true),
        P(-750, -418, radius: 19),
        P(-862, -453, radius: 18),
        P(-1038, -452, radius: 20),
        P(-1260, -510, radius: 19),
        P(-1365, -740, radius: 20),
        P(-1308, -870, radius: 18, cast: 94, wait: 66, castTarget: "DiffindoWeb5", name: "cut the sliding bookshelf web", strafe: true),
        new Waypoint
        {
            At = new Vector(-1308, -870, 0), Radius = 23, Name = "open the sliding bookshelf",
            Until = (w, _) => w.FindActor("Mover28") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(-1320, -1020, radius: 17),
        P(-1332, -1265, radius: 18),
        P(-1390, -1455, radius: 18),
        P(-1423, -1567, radius: 17),
        P(-1504, -1567, radius: 14),
        new Waypoint
        {
            At = new Vector(-1667, -1567, 0), Radius = 23, Name = "ride the library trapdoor down",
            Until = (w, h) => w.FindActor("Mover31") is Mover { KeyNum: 1, bInterpolating: false } && h.Location.Z < 755f,
        },
        P(-1661, -1567, radius: 22, cast: 80, wait: 58, castTarget: "firecrabLarge0", name: "stun the library fire crab", strafe: true),
        P(-1661, -1567, radius: 22, cast: 78, wait: 54, castTarget: "firecrabLarge0", name: "flip the library fire crab", strafe: true),
        P(-1661, -1567, radius: 22, cast: 74, wait: 55, castTarget: "firecrabLarge0", name: "push the library fire crab toward the switch", strafe: true),
        P(-1661, -1567, radius: 22, cast: 75, wait: 55, castTarget: "firecrabLarge0", strafe: true),
        P(-1661, -1567, radius: 22, cast: 75, wait: 60, castTarget: "firecrabLarge0", strafe: true),
        new Waypoint
        {
            At = new Vector(-1662, -1567, 0), Radius = 26, Name = "ride the library trapdoor back up",
            Until = (w, h) => w.FindActor("Mover31") is Mover { KeyNum: 0, bInterpolating: false } && h.Location.Z > 930f,
        },
        P(-1790, -1568, radius: 20),
        P(-1942, -1570, radius: 20),
        P(-2180, -1575, radius: 20),
        P(-2410, -1592, radius: 19),
        P(-2560, -1626, radius: 19),
        new Waypoint
        {
            At = new Vector(-2560, -1710, 0), Radius = 21, Name = "reach the octagonal shaft entrance",
            Until = (_, h) => h.Location.Z > 930f,
        },
        P(-2561, -1880, radius: 19),
        P(-2561, -1980, radius: 15, cast: 76, wait: 53, castTarget: "CornishPixie4", name: "clear the shaft pixie", strafe: true, castIfPresent: true),
        P(-2560, -2078, radius: 15),
        P(-2560, -2309, radius: 17, cast: 97, wait: 70, castTarget: "gargoyle8", name: "light the shaft gargoyle", strafe: true),
        P(-2560, -1945, radius: 20),
        new Waypoint
        {
            At = new Vector(-2560, -1840, 0), Radius = 24, Name = "reveal the shaft staircase",
            Until = (w, _) => w.FindActor("Mover3") is Mover { KeyNum: 1, bInterpolating: false },
        },
        // Operate the levers from the lower landing, then return to the beam by the stairs.
        new Waypoint { At = new Vector(-2554, -1730, 0), Radius = 18, Until = (_, player) => player.Location.Z < 800f, Name = "descend the shaft staircase" },
        P(-2553, -1800, radius: 17, strafe: true),
        P(-2560, -1865, radius: 17, strafe: true),
        Lever(3),
        Lever(4),
        Lever(4),
        new Waypoint { At = new Vector(-2560, -1935, 0), Radius = 18, Until = (w, _) => w.FindActor("Mover19") is Mover { KeyNum: 1 }, Name = "open the right puzzle door" },
        Lever(3),
        Lever(3),
        Lever(4),
        Lever(4),
        Lever(5),
        Lever(5),
        new Waypoint { At = new Vector(-2560, -1935, 0), Radius = 18, Until = (w, _) => w.FindActor("Mover17") is Mover { KeyNum: 1 }, Name = "open the left puzzle door" },
        P(-2558, -1835, radius: 13, strafe: true),
        P(-2553, -1781, radius: 12, strafe: true),
        P(-2538, -1746, radius: 12, strafe: true),
        P(-2512, -1719, radius: 11, strafe: true),
        P(-2484, -1688, radius: 12, strafe: true),
        P(-2450, -1654, radius: 11, strafe: true),
        P(-2411, -1628, radius: 12, strafe: true),
        P(-2375, -1612, radius: 12, strafe: true),
        P(-2323, -1608, radius: 11, strafe: true),
        new Waypoint { At = new Vector(-2280, -1608, 0), Radius = 18, Until = (_, player) => player.Location.Z > 930f, Name = "climb back to the upper landing" },
        P(-2323, -1667, radius: 15),
        P(-2362, -1692, radius: 15),
        P(-2392, -1705, radius: 12),
        P(-2426, -1732, radius: 12),
        P(-2453, -1770, radius: 12),
        P(-2455, -1814, radius: 12),
        P(-2483, -1850, radius: 14),
        P(-2560, -1863, radius: 15),
        P(-2560, -2080, radius: 15),
        P(-2560, -2355, radius: 12),
        P(-2560, -2630, radius: 12),
        P(-2560, -2808, radius: 18, name: "cross to the far side of the shaft"),
        P(-2556, -2892, radius: 17),
        P(-2508, -2948, radius: 16),
        P(-2430, -3003, radius: 18),
        P(-2387, -3030, radius: 18, cast: 89, wait: 65, castTarget: "gargoyle3", strafe: true),
        P(-2310, -3054, radius: 21),
        P(-2190, -3051, radius: 16, cast: 89, wait: 66, castTarget: "Ectoblob2", strafe: true),
        P(-2030, -3051, radius: 16),
        P(-2021, -3165, radius: 16, cast: 87, wait: 62, castTarget: "Ectoblob1", strafe: true),
        P(-2016, -3230, radius: 18, cast: 87, wait: 62, castTarget: "CornishPixie0", strafe: true, castIfPresent: true),
        P(-1992, -3307, radius: 17, name: "reach the ectoplasm hallway"),
        // Clear the ectoplasm ahead before jumping between the stone platforms.
        P(-1984, -3318, radius: 14, cast: 95, wait: 72, castTarget: "Ectoblob0", strafe: true),
        P(-1984, -3369, radius: 5, jump: true, name: "jump to the first ectoplasm platform"),
        P(-1984, -3595, radius: 18, cast: 95, wait: 70, castTarget: "Ectoblob4", strafe: true),
        P(-1984, -3661, radius: 7, jump: true, name: "jump to the second ectoplasm platform"),
        P(-1984, -3839, radius: 18, cast: 95, wait: 70, castTarget: "Ectoblob6", strafe: true),
        P(-1984, -3875, radius: 7, jump: true, name: "jump onto the long ectoplasm walkway"),
        P(-1984, -4074, radius: 16, cast: 94, wait: 63, castTarget: "Ectoblob9", strafe: true),
        P(-1984, -4160, radius: 16, cast: 93, wait: 68, castTarget: "Ectoblob7", strafe: true),
        P(-1984, -4226, radius: 7, jump: true, name: "jump to the last ectoplasm platform"),
        new Waypoint
        {
            At = new Vector(-1984, -4513, 0), Radius = 19, Name = "reach the save book before the barn",
            Until = (_, player) => player.Location.Z is > 660f and < 700f,
        },
        // Through the attic, workshop, and courtyard to the main barn doors.
        P(-1984, -4598, radius: 18),
        P(-1952, -4680, radius: 17),
        P(-1927, -4740, radius: 17),
        P(-1870, -4805, radius: 19),
        P(-1810, -4842, radius: 19),
        P(-1710, -4848, radius: 19),
        P(-1530, -4848, radius: 20),
        P(-1309, -4848, radius: 16, cast: 94, wait: 67, castTarget: "DiffindoWeb11", strafe: true),
        P(-1228, -4848, radius: 12),
        P(-1213, -4848, radius: 7, jump: true),
        P(-1070, -4848, radius: 20, cast: 94, wait: 67, castTarget: "DiffindoWeb12", strafe: true),
        P(-844, -4848, radius: 18),
        P(-748, -4848, radius: 10),
        P(-722, -4848, radius: 7, jump: true),
        P(-672, -4848, radius: 9),
        P(-627, -4848, radius: 10),
        new Waypoint { At = new Vector(-544, -4848, 0), Radius = 20, Until = (_, player) => player.Location.Z > 673f, Name = "climb into the barn attic" },
        P(-303, -4848, radius: 18, cast: 91, wait: 76, castTarget: "CornishPixie3", strafe: true, castIfPresent: true),
        P(-303, -4998, radius: 17),
        P(-303, -5180, radius: 18),
        P(-152, -5180, radius: 18, cast: 93, wait: 72, castTarget: "DiffindoWeb9", name: "cut the hatch passage web", strafe: true),
        P(139, -5198, radius: 15, cast: 100, wait: 90, castTarget: "Padlock0", name: "unlock the barn hatch", strafe: true),
        new Waypoint { At = new Vector(139, -5198, 0), Radius = 22, Until = (w, _) => w.FindActor("Mover11") is Mover { KeyNum: 1, bInterpolating: false }, Name = "open the barn hatch" },
        new Waypoint { At = new Vector(295, -5250, 0), Radius = 16, Until = (_, player) => player.Location.Z < 600f, Name = "descend through the barn hatch" },
        P(245, -5321, radius: 15, cast: 95, wait: 100, castTarget: "DiffindoRope0", name: "cut the hay bale rope", strafe: true),
        new Waypoint { At = new Vector(245, -5321, 0), Radius = 20, Until = (w, _) => w.FindActor("Mover13") is Mover { KeyNum: 1, bInterpolating: false }, Name = "lower the hay bale" },
        P(240, -5340, radius: 8),
        new Waypoint
        {
            At = new Vector(111, -5536, 0), Radius = 22, Name = "land on the courtyard stack",
            Until = (_, player) => player.Location.Z is > 150f and < 190f,
        },
        P(420, -5475, radius: 22),
        P(691, -5520, radius: 26, name: "reach the barn grounds"),
        P(430, -5810, radius: 25),
        P(180, -6009, radius: 22),
        P(47, -6098, radius: 16),
        P(5, -6098, radius: 6, jump: true),
        new Waypoint { At = new Vector(-52, -6098, 0), Radius = 13, Until = (_, player) => player.Location.Z > 40f, Name = "climb the courtyard corner block" },
        P(-52, -6110, radius: 7, jump: true),
        new Waypoint { At = new Vector(-48, -6180, 0), Radius = 15, Until = (_, player) => player.Location.Z > 164f, Name = "climb onto the courtyard walkway" },
        P(302, -6195, radius: 24),
        P(739, -6195, radius: 25),
        P(1150, -6195, radius: 25),
        P(1680, -6195, radius: 20),
        P(2007, -6184, radius: 17),
        P(2006, -6022, radius: 15),
        P(2003, -5873, radius: 14, cast: 117, wait: 107, castTarget: "DiffindoRope2", name: "cut the drawbridge rope from the low ledge", strafe: true),
        new Waypoint { At = new Vector(2003, -5873, 0), Radius = 20, Until = (w, _) => w.FindActor("Mover32") is Mover { KeyNum: 1, bInterpolating: false }, Name = "lower the courtyard drawbridge" },
        P(2003, -5928, radius: 7, jump: true),
        new Waypoint { At = new Vector(2005, -6073, 0), Radius = 18, Until = (_, player) => player.Location.Z > 164f, Name = "return to the courtyard walkway" },
        P(2007, -6184, radius: 18),
        P(1437, -6185, radius: 23),
        P(1423, -5990, radius: 22),
        P(1453, -5700, radius: 22),
        P(1464, -5390, radius: 20, cast: 94, wait: 65, castTarget: "orangesnail4", strafe: true, castIfPresent: true),
        P(1475, -5160, radius: 22, cast: 96, wait: 90, castTarget: "SpikyPlant27", strafe: true, castIfPresent: true),
        P(1452, -4927, radius: 22, cast: 98, wait: 91, castTarget: "SpikyPlant18", strafe: true, castIfPresent: true),
        P(1305, -4848, radius: 18, cast: 100, wait: 90, castTarget: "SpikyPlant13", strafe: true, castIfPresent: true),
        P(1305, -4848, radius: 18, cast: 100, wait: 90, castTarget: "SpikyPlant15", strafe: true, castIfPresent: true),
        P(1134, -4848, radius: 19, cast: 104, wait: 90, castTarget: "Padlock1", name: "unlock the main barn doors", strafe: true),
        new Waypoint
        {
            At = new Vector(1134, -4848, 0), Radius = 24, Name = "open the main barn doors",
            Until = (w, _) => w.FindActor("Mover15") is Mover { KeyNum: 1, bInterpolating: false }
                && w.FindActor("Mover16") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(943, -4848, radius: 18),
        P(777, -4848, radius: 18),
        P(470, -4848, radius: 22),
        P(69, -4848, radius: 22),
        P(-370, -4848, radius: 22),
        P(-508, -4853, radius: 9, jump: true),
        P(-563, -4852, radius: 15, name: "reach sleeping Goyle"),
    });

    [SkippableFact]
    public void GoyleReachesGrandstaircaseByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        var harryAtEntry = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo) })
            harryAtEntry.AddToSpellBook(spell);
        var travel = new Dictionary<string, object>
        {
            ["CurrentGameState"] = "GSTATE115",
            ["PreviousLevelName"] = "Entryhall_hub",
            [nameof(harry.SpellBook)] = harryAtEntry.SpellBook,
        };
        run.Play("Adv6Goyle", travel, (_, _, _, _) => new()
        {
            GoyleRoute(),
        }, maxLegs: 1, legBudget: 35000);

        _output.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        Assert.Contains(leg.Notes, line => line.Contains("reached wait for the beam to fall"));
        Assert.Contains(leg.Notes, line => line.Contains("reached land on the roof beam"));
        Assert.Contains(leg.Notes, line => line.Contains("reached leave the chimney through the fireplace"));
        Assert.Contains(leg.Notes, line => line.Contains("reached press the fire crab courtyard plate"));
        Assert.Contains(leg.Notes, line => line.Contains("reached jump from the window to the high lawn"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reveal the rooftop step"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the rooftop passage"));
        Assert.Contains(leg.Notes, line => line.Contains("reached climb through the potion room window"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the potion room chocolate frog"));
        Assert.Contains(leg.Notes, line => line.Contains("reached leave the potion room through the north opening"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the rooftop gardens"));
        Assert.Contains(leg.Notes, line => line.Contains("reached cross the rooftop gardens"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the library entrance hall"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the library window and lower the step"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the library save book"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the sliding bookshelf"));
        Assert.Contains(leg.Notes, line => line.Contains("reached ride the library trapdoor down"));
        Assert.Contains(leg.Notes, line => line.Contains("reached ride the library trapdoor back up"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the octagonal shaft entrance"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reveal the shaft staircase"));
        Assert.Contains(leg.Notes, line => line.Contains("reached descend the shaft staircase"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the right puzzle door"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the left puzzle door"));
        Assert.Contains(leg.Notes, line => line.Contains("reached climb back to the upper landing"));
        Assert.Contains(leg.Notes, line => line.Contains("reached cross to the far side of the shaft"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the ectoplasm hallway"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the save book before the barn"));
        Assert.Contains(leg.Notes, line => line.Contains("reached descend through the barn hatch"));
        Assert.Contains(leg.Notes, line => line.Contains("reached land on the courtyard stack"));
        Assert.Contains(leg.Notes, line => line.Contains("reached lower the courtyard drawbridge"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the main barn doors"));
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        Assert.Equal("Grandstaircase_hub", Hp2LevelFlow.MapOfUrl(leg.Travel), ignoreCase: true);
        // This cutscene's embedded [Main] header is treated as an actor command.
        Assert.All(leg.CutErrors, error => Assert.True(error is
            "CutScene3.0: Failed to find [Main]. Actor not captured." or
            "CutScene3.0: Failed to Parse Command:[Main]. Can't find subject", error));
        Assert.Empty(leg.NewUnported);
    }
}
