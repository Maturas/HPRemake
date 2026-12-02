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
public class H213SlytherinTests
{
    readonly ITestOutputHelper _output;
    public H213SlytherinTests(ITestOutputHelper output) { _output = output; }

    [SkippableFact]
    public void GoyleCrossesTheSlytherinBridgeByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        run.Play("Adv7SlythComRoom", EntryTravel(), (_, _, _, _) => new()
        {
            Walk("cross the Slytherin bridge from the entrance", BridgeRoute()),
        }, maxLegs: 1, legBudget: 11400);

        _output.WriteLine(run.Log.ToString());
        AssertBridge(Assert.Single(run.Legs));
    }

    /// <summary>
    /// H2.13 §30: the whole of Adv7 by player input with damage on — the bridge, the ramp pixies (Rictusempra), the Lumos
    /// wall, the hall and the common room to Draco's scene, back to Harry, then sneaking past the students to the ending
    /// scene and the level change to Transition. No catch by a student, no death.
    /// </summary>
    [SkippableFact]
    public void HarryEscapesTheSlytherinCommonRoomByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        run.Play("Adv7SlythComRoom", EntryTravel(), (_, _, _, _) => new()
        {
            Walk("Adv7 from the entrance to the ending", BridgeRoute().Concat(CommonRoomRoute()).Concat(EscapeRoute()).ToArray()),
        }, maxLegs: 1, legBudget: 40000);

        _output.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        AssertBridge(leg);
        Assert.Contains(leg.Notes, line => line.Contains("reached meet Draco in the common room"));
        Assert.Contains(leg.Notes, line => line.Contains("reached Harry is himself again"));
        Assert.DoesNotContain(leg.Notes, line => line.Contains("cut CutScene17"));
        Assert.Equal("Transition.unr", leg.Travel);
    }

    static Dictionary<string, object> EntryTravel()
    {
        var harryAtEntry = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo) })
            harryAtEntry.AddToSpellBook(spell);
        return new Dictionary<string, object>
        {
            ["CurrentGameState"] = "GSTATE130",
            ["PreviousLevelName"] = "Entryhall_hub",
            [nameof(harry.SpellBook)] = harryAtEntry.SpellBook,
        };
    }

    /// <summary>From the passage beyond the bridge to Draco's scene in the common room (CutScene0, 12060DracoNotHeir).</summary>
    internal static Waypoint[] CommonRoomRoute() => new[]
    {
        P(32, -4600, radius: 22),
        P(-80, -4690, radius: 22),
        P(-450, -4760, radius: 22),
        P(-445, -4900, radius: 18),
        P(-420, -4995, radius: 18),
        P(-120, -5010, radius: 18),
        P(40, -5040, radius: 18),
        P(60, -5200, radius: 18),
        P(60, -5420, radius: 20),
        P(80, -5700, radius: 20),
        P(80, -5990, radius: 20, cast: 96, wait: 30, castTarget: "gargoyle6", name: "light the ramp gargoyle", strafe: true),
        P(-450, -6020, radius: 22),
    }.Concat(FightPixies(-450, -6020, "ramp pixies", new[] { "CornishPixie0", "CornishPixie1" }, rounds: 6))
    .Concat(new[]
    {
        P(-1000, -6020, radius: 22),
        P(-1700, -6020, radius: 22),
        new Waypoint
        {
            At = new Vector(-1760, -6040, 0), Radius = 24, Name = "the Lumos wall sinks",
            Until = (w, _) => w.FindActor("Mover31") is Mover { KeyNum: 1, bInterpolating: false },
        },
        P(-1840, -6150, radius: 20),
        P(-1835, -6250, radius: 18),
        P(-1700, -6330, radius: 20),
        P(-1450, -6365, radius: 20),
        P(-1330, -6430, radius: 18),
        P(-1330, -6700, radius: 20),
        P(-1330, -7000, radius: 22, name: "enter the dungeon hall"),
        P(-1330, -8000, radius: 22),
        // The two dragon statues block the middle of the hall; go round them on the east side.
        P(-1330, -8520, radius: 22),
        P(-640, -8520, radius: 22),
        P(-640, -9500, radius: 22),
        P(-1330, -9540, radius: 22),
        P(-1330, -9700, radius: 22),
        P(-1330, -10200, radius: 22),
        P(-1330, -10800, radius: 22, name: "enter the common room"),
        P(-700, -10800, radius: 22),
        P(-250, -10800, radius: 22),
        P(-200, -10500, radius: 22),
        // CutScene0 (12060DracoNotHeir) starts on touch and leaves Harry by the fireplace.
        new Waypoint
        {
            At = new Vector(-193, -10280, 0), Radius = 10, Name = "walk into Draco's scene",
            DoneWhen = (w, _) => !w.FindActor("CutScene0").IsInState("Idle"),
        },
        new Waypoint
        {
            At = new Vector(-700, -10600, 0), Radius = 1500, Name = "meet Draco in the common room",
            Until = (w, _) => w.FindActor("CutScene0").IsInState("Finished"),
        },
    }).ToArray();

    /// <summary>From Draco's scene back to Harry (CutScene10) and out past the students to the ending (CutScene11).</summary>
    internal static Waypoint[] EscapeRoute() => new[]
    {
        P(-1330, -10500, radius: 22),
        // CutScene10 (12060GoyleBackToHarry) starts on touch once Draco's scene has turned its bump start on; it runs
        // Harry north to HarryBackToGoyleLoc2 (-1329, -9602) and ends the Polyjuice.
        new Waypoint
        {
            At = new Vector(-1328, -10130, 0), Radius = 10, Name = "walk into the back-to-Harry scene",
            DoneWhen = (w, _) => !w.FindActor("CutScene10").IsInState("Idle"),
        },
        new Waypoint
        {
            At = new Vector(-1329, -9602, 0), Radius = 700, Name = "Harry is himself again",
            Until = (w, h) => !h.bIsGoyle && w.FindActor("CutScene10").IsInState("Finished"),
        },
        P(-1330, -9700, radius: 20, name: "hide in the passage to the common room"),
        WaitForPatrolPhase(),
    }.Concat(Environment.GetEnvironmentVariable("H213_ADV7_SIDE") == "west"
        ? new[] { P(-1330, -9540, radius: 22), P(-2000, -9500, radius: 22), P(-2000, -8520, radius: 22), P(-1650, -8450, radius: 22), P(-1330, -8400, radius: 22) }
        : new[] { P(-1330, -9540, radius: 22), P(-1000, -9520, radius: 22), P(-640, -9500, radius: 22), P(-640, -8520, radius: 22), P(-1000, -8450, radius: 22), P(-1330, -8400, radius: 22) })
    .Concat(new[]
    {
        P(-1330, -8150, radius: 22),
        P(-1330, -7000, radius: 22),
        P(-1330, -6700, radius: 22),
        new Waypoint
        {
            At = new Vector(-1327, -6630, 0), Radius = 10, Name = "reach the ending scene",
            DoneWhen = (w, _) => !w.FindActor("CutScene11").IsInState("Idle"),
        },
    }).ToArray();

    /// <summary>Wait in hiding until GFemSly13 reaches the south end of the east aisle, then a delay (sweep: H213_ADV7_WAIT).</summary>
    static Waypoint WaitForPatrolPhase()
    {
        int delay = int.TryParse(Environment.GetEnvironmentVariable("H213_ADV7_WAIT"), out var d) ? d : 75, since = -1;
        return new Waypoint
        {
            At = new Vector(-1330, -9700, 0), Radius = 30, Name = "wait for the east aisle patrol",
            Until = (w, _) =>
            {
                if (since < 0 && w.FindActor("GFemSly13") is { } g && g.Location.Y < -9280f) since = 0;
                return since >= 0 && since++ >= delay;
            },
        };
    }

    /// <summary>Adv7 from the GSTATE130 entry over the raised bridge to the passage beyond it (H2.13 §28–29).</summary>
    internal static Waypoint[] BridgeRoute() => new[]
            {
                P(32, -1482, radius: 18),
                P(32, -1690, radius: 19),
                P(32, -1875, radius: 19),
                new Waypoint
                {
                    At = new Vector(32, -1984, 0), Radius = 22, Name = "turn the entry room east",
                    Until = (w, h) => h.bIsGoyle && w.FindActor("ElevatorMover13") is Mover { KeyNum: 1, bInterpolating: false },
                },
                P(257, -1984, radius: 20),
                P(445, -1984, radius: 18),
                P(674, -1984, radius: 19),
                P(899, -1984, radius: 18, cast: 100, wait: 90, castTarget: "spellTrigger30", name: "lift the stone statue", strafe: true),
                new Waypoint
                {
                    At = new Vector(899, -1984, 0), Radius = 22, Name = "reveal the second Flipendo symbol",
                    Until = (w, _) => w.FindActor("Mover36") is Mover { KeyNum: 1, bInterpolating: false },
                },
                P(899, -1984, radius: 18, cast: 100, wait: 90, castTarget: "spellTrigger31", name: "open the floor lift", strafe: true),
                new Waypoint
                {
                    At = new Vector(805, -1984, 0), Radius = 19, Name = "descend to the dial",
                    Until = (w, h) => h.Location.Z < -270f && w.FindActor("Mover38") is Mover { KeyNum: 1, bInterpolating: false },
                },
                P(662, -1984, radius: 19),
                P(478, -1979, radius: 17),
                P(450, -1911, radius: 19, cast: 101, wait: 78, castTarget: "DiffindoRope4", name: "cut the high dial rope", strafe: true),
                P(451, -1790, radius: 15),
                P(326, -1789, radius: 7, cast: 103, wait: 89, castTarget: "DiffindoRope5", name: "cut the low dial rope", strafe: true),
                new Waypoint
                {
                    At = new Vector(326, -1789, 0), Radius = 22, Name = "open the dial gates",
                    Until = (w, _) => w.FindActor("ElevatorMover13") is Mover { KeyNum: 2, bInterpolating: false }
                        && w.FindActor("Mover47") is Mover { KeyNum: 1, bInterpolating: false }
                        && w.FindActor("Mover48") is Mover { KeyNum: 1, bInterpolating: false },
                },
                P(452, -1812, radius: 18),
                P(469, -1983, radius: 17),
                P(275, -1984, radius: 19),
                P(125, -1984, radius: 10),
                P(125, -1918, radius: 10),
                P(8, -1918, radius: 11),
                P(-105, -1918, radius: 12),
                P(-143, -1984, radius: 20),
                P(-371, -1984, radius: 20),
                P(-545, -1984, radius: 16),
                P(-684, -1984, radius: 17, cast: 101, wait: 73, castTarget: "spellTrigger6", strafe: true),
                P(-684, -1984, radius: 17, cast: 99, wait: 81, castTarget: "spellTrigger8", strafe: true),
                P(-771, -1984, radius: 15, cast: 108, wait: 86, castTarget: "spellTrigger33", strafe: true),
                new Waypoint
                {
                    At = new Vector(-771, -1984, 0), Radius = 21, Name = "ride the three-statue lift",
                    Until = (w, h) => h.Location.Z > -65f && w.FindActor("Mover63") is Mover { KeyNum: 1, bInterpolating: false },
                },
                P(-565, -1984, radius: 17),
                P(-435, -1984, radius: 17),
                P(-280, -1984, radius: 19),
                new Waypoint
                {
                    At = new Vector(32, -1984, 0), Radius = 24, Name = "turn the entry room toward the bridge",
                    Until = (w, h) => h.Location.Z > -65f && w.FindActor("ElevatorMover13") is Mover { KeyNum: 3, bInterpolating: false },
                },
                P(32, -2215, radius: 20),
                P(32, -2510, radius: 18),
                new Waypoint
                {
                    At = new Vector(32, -2954, 0), Radius = 22, Name = "reach the bridge save book",
                    Until = (w, _) =>
                    {
                        foreach (string name in new[] { "Ectoblob3", "Ectoblob4", "Ectoblob5" })
                        {
                            var blob = Assert.IsAssignableFrom<Ectoplasma>(w.FindActor(name));
                            Assert.True(blob.IsInState("stateHiding"), $"{name} is in {blob.GetStateName()}");
                        }
                        return true;
                    },
                },
                // Use the lift platforms to reach the bridge mechanism overhead.
                P(24, -3052, radius: 18),
                P(-150, -3081, radius: 18, cast: 101, wait: 88, castTarget: "spellTrigger25", strafe: true),
                P(-181, -3200, radius: 12),
                new Waypoint
                {
                    At = new Vector(-181, -3200, 0), Radius = 15, Name = "wait for the first platform",
                    Until = (w, _) => w.FindActor("LoopMover0").Location.X > -485f,
                },
                P(-240, -3200, radius: 7, jump: true, name: "jump to the first platform", strafe: true),
                new Waypoint
                {
                    Follow = "LoopMover0", At = new Vector(12, 0, 0), Radius = 23,
                    Name = "land on the first platform", UseStrafe = true,
                    Until = (w, h) => h.Base == w.FindActor("LoopMover0"),
                },
                new Waypoint
                {
                    Follow = "LoopMover0", At = new Vector(0, -12, 0), Radius = 20, UseStrafe = true,
                    Name = "wait at the far end for the platform lift",
                    Until = (w, _) => w.FindActor("LoopMover0").Location.X < -666f && w.FindActor("LoopMover1").Location.Z < -53f,
                },
                new Waypoint
                {
                    Follow = "LoopMover0", At = new Vector(0, -52, 0), Radius = 7, Jump = true, UseStrafe = true,
                    Name = "jump to the platform lift",
                },
                new Waypoint
                {
                    Follow = "LoopMover1", At = new Vector(0, 26, 0), Radius = 23, UseStrafe = true,
                    Name = "land on the platform lift",
                    Until = (w, h) => h.Base == w.FindActor("LoopMover1"),
                },
                new Waypoint
                {
                    Follow = "LoopMover1", At = new Vector(-8, -12, 0), Radius = 8, UseStrafe = true,
                    Name = "ride the platform lift to the upper room",
                    Until = (w, h) => h.Base == w.FindActor("LoopMover1") && h.Location.Z > 292f,
                },
                new Waypoint
                {
                    Follow = "LoopMover1", At = new Vector(47, -12, 0), Radius = 7, Jump = true,
                    UseStrafe = true, Name = "jump to the upper bridge room",
                },
                new Waypoint
                {
                    At = new Vector(-530, -3532, 0), Radius = 17, Name = "enter the upper bridge room",
                    Until = (_, h) => h.Location.Z > 330f,
                },
                P(-446, -3561, radius: 18),
                P(-331, -3590, radius: 18),
                P(-324, -3672, radius: 17, cast: 97, wait: 68, castTarget: "Ectoplasma24", strafe: true),
                P(-216, -3750, radius: 19),
                P(-85, -3780, radius: 18, cast: 97, wait: 70, castTarget: "EctoplasmaBIG4", strafe: true),
                P(126, -3790, radius: 18, cast: 95, wait: 70, castTarget: "EctoplasmaBIG0", strafe: true),
                P(31, -3800, radius: 17, cast: 97, wait: 100, castTarget: "spellTrigger19", name: "cast at the bridge switch", strafe: true),
                new Waypoint
                {
                    At = new Vector(31, -3800, 0), Radius = 23, Name = "release the ectoplasm stream",
                    Until = (w, _) => w.FindActor("Mover1") is Mover { KeyNum: 1, bInterpolating: false },
                },
                P(139, -3772, radius: 18, cast: 90, wait: 65, castTarget: "Ectoplasma20", strafe: true),
                P(353, -3728, radius: 18, cast: 96, wait: 80, castTarget: "gargoyle4", name: "light the bridge room gargoyle", strafe: true),
                P(160, -3701, radius: 18),
                P(30, -3648, radius: 17),
                // Clear the ectoplasm beside the trapdoor first: walking through it costs 12 health a touch.
                P(30, -3416, radius: 18, cast: 95, wait: 70, castTarget: "Ectoplasma23", strafe: true),
                new Waypoint
                {
                    At = new Vector(30, -3275, 0), Radius = 19, Name = "reveal the trapdoor to the bridge",
                    Until = (w, _) => w.FindActor("Mover22") is Mover { KeyNum: 1, bInterpolating: false },
                },
                new Waypoint
                {
                    At = new Vector(35, -3141, 0), Radius = 20, Name = "drop to the bridge pressure plate",
                    Until = (_, h) => h.Location.Z < 0f,
                },
                new Waypoint
                {
                    At = new Vector(32, -3168, 0), Radius = 21, Name = "raise the bridge",
                    Until = (w, _) => w.FindActor("ElevatorMover0") is Mover { KeyNum: 2, bInterpolating: false },
                },
                P(32, -3455, radius: 19),
                P(32, -3810, radius: 21, name: "cross the raised bridge"),
                P(32, -3827, radius: 17, cast: 99, wait: 80, castTarget: "Ectoblob0", name: "clear the bridge exit", strafe: true),
                P(32, -3959, radius: 17),
                P(32, -4180, radius: 22, name: "reach the passage beyond the bridge"),
            };

    static void AssertBridge(LegResult leg)
    {
        Assert.Contains(leg.Notes, line => line.Contains("reached turn the entry room east"));
        Assert.Contains(leg.Notes, line => line.Contains("reached descend to the dial"));
        Assert.Contains(leg.Notes, line => line.Contains("reached open the dial gates"));
        Assert.Contains(leg.Notes, line => line.Contains("reached ride the three-statue lift"));
        Assert.Contains(leg.Notes, line => line.Contains("reached turn the entry room toward the bridge"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the bridge save book"));
        Assert.Contains(leg.Notes, line => line.Contains("reached ride the platform lift to the upper room"));
        Assert.Contains(leg.Notes, line => line.Contains("reached release the ectoplasm stream"));
        Assert.Contains(leg.Notes, line => line.Contains("reached raise the bridge"));
        Assert.Contains(leg.Notes, line => line.Contains("reached cross the raised bridge"));
        Assert.Contains(leg.Notes, line => line.Contains("reached reach the passage beyond the bridge"));
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        // The scripts contain embedded headers and a bare camera name after CutScene7's release.
        // CutScene11 (the ending) has the same embedded header. Draco's scene ends with "PotterAsGoyle Think ...", a command
        // no CutCommand in the original source handles (grep of work\hp2\src: no Think), so the original errors and cues too.
        Assert.All(leg.CutErrors, error => Assert.True(error is
            "CutScene15.0: Failed to find [Main]. Actor not captured." or
            "CutScene15.0: Failed to Parse Command:[Main]. Can't find subject" or
            "CutScene16.0: Failed to find [Main]. Actor not captured." or
            "CutScene16.0: Failed to Parse Command:[Main]. Can't find subject" or
            "CutScene7.0: Failed to find [Main]. Actor not captured." or
            "CutScene7.0: Failed to Parse Command:[Main]. Can't find subject" or
            "CutScene7.0: Failed to find PlatformCam1. Actor not captured." or
            "CutScene7.0: Failed to Parse Command:PlatformCam1. Can't find subject" or
            "CutScene11.0: Failed to find [Main]. Actor not captured." or
            "CutScene11.0: Failed to Parse Command:[Main]. Can't find subject" or
            "<12060DracoNotHeir>.2: Command Error:Harry1->CutCommand not supported:Think PC_Hry_DracoNotHeir_24 From:Harry1", error));
        Assert.Empty(leg.NewUnported);
    }
}
