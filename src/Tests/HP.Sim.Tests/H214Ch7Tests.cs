using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.14 §7 (docs/milestones/H2.14.md): the Gryffindor challenge (Ch7Gryffindor, GState150 from the Entrance Hall) played
/// by input with damage on (the H2.14 course player, <see cref="CoursePlayer"/>). Ch7 has no ChallengeScoreManager: there is
/// no tally. Its stars are counted by StatusItemStars as each ChallengeStar is touched; the FinalStar (no Event) sits on
/// TriggerChangeLevel0 (NewMapName Entryhall_hub), so touching it ends the level with the travel to the Entrance Hall.
/// </summary>
[Collection(nameof(H213StoryAlone))]
public class H214Ch7Tests
{
    readonly ITestOutputHelper _o;
    public H214Ch7Tests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Ch7Gryffindor from its arrival by input with damage on (route: <see cref="Ch7Route"/>). The start platform: a running
    /// jump onto the pit's island (star 3); a running jump east into the room under the east ledge; Diffindo on its rope
    /// opens DoorA; Spongify on pad 2 throws Harry onto the west ledge; Diffindo on rope 1 closes the two drawbridges over
    /// the pit; over them onto the east ledge (star 4, its trigger slides Mover3 away in the sponge room); the doorway web,
    /// Alohomora on padlock 0, the balcony; Diffindo on rope 0 (Mover3 back under pad 0, pad 0 enabled); pads 0, 1 and 3
    /// up to the top floor (star 5). Padlock 2 (Mover6) into the block room: Diffindo on the portcullis ropes from the floor
    /// (ElevatorMover0 to key 2); the two Flipendo blocks (GridMover0/1, steps of 2800 and 2896) run in the floor's grooves:
    /// set west, they are the climb to a running jump onto the balcony, through the portcullis to the closet (star 8);
    /// set into the north-south groove's south end, the climb to a running jump onto the 2940 corridor; the secret door
    /// (spellTrigger0, Mover9), the stairs to the 3230 room, Diffindo on rope 5 (Mover7 folds and opens the beam north),
    /// the beam to the bridges' crossing (star 10); down to the floor, the blocks into the lower east-west groove's east
    /// end, a running jump onto the east platform (star 6); through the portcullis (it closes behind) onto the library's
    /// walkway (star 0); Diffindo on rope 8 (Mover18 slides off the north stairs) and up to the 3200 room (star 9); the
    /// column's secret doors (spellTrigger5/6) show ropes 1 and 7, cut: the bookcase (ElevatorMover1) moves aside; down
    /// into the hall, through into the south room (star 11) and west under the walkway (star 2): ten stars of ten.
    /// Not reached yet: the FinalStar on its 220 uu pedestal (H2.14 §7).
    /// </summary>
    [SkippableFact]
    public void Ch7ByInput()
    {
        TestData.RequireHP2();
        int starsMax = 0;
        var run = H214WizardCardTests.PlayCourse(_o, Ch7Route, 26700, damage: true, H214WizardCardTests.From("GSTATE150", "Entryhall_hub"), (r, f) =>
        {
            var hh = (harry)r.Host.PawnOf(0);
            var st = hh.managerStatus?.GetStatusGroup(typeof(StatusGroupStars))?.GetStatusItem(typeof(StatusItemStars));
            if (st != null) starsMax = Math.Max(starsMax, st.nCount);
        }, "Ch7Gryffindor", H214WizardCardTests.StorySpells);
        var h = (harry)run.Host.PawnOf(0);
        _o.WriteLine($"stars {starsMax}, health {h.GetHealthCount()}, travel {run.Travel}");
        Assert.Empty(H214WizardCardTests.LastShortcuts);
        foreach (var s in new[] { "ChallengeStar3", "ChallengeStar4", "ChallengeStar5", "ChallengeStar8", "ChallengeStar10", "ChallengeStar6", "ChallengeStar0", "ChallengeStar9", "ChallengeStar11", "ChallengeStar2" })
            Assert.True(run.World.FindActor(s) is not Actor a || a.bDeleteMe, s);
        Assert.Equal(10, starsMax);
        // (keydoor1, Mover6, opened by padlock 2, is closed again behind Harry by Trigger1 in the block room)
        foreach (var m in new[] { "Mover12", "Mover0", "Mover1", "Mover11", "ElevatorMover0", "Mover9", "Mover7", "Mover18", "ElevatorMover1" })
            Assert.True(((Mover)run.World.FindActor(m)).KeyNum >= 1, m);
        Assert.True(h.GetHealthCount() > 0);
        Assert.Empty(Unported.Calls());
    }

    /// <summary>Ch7Gryffindor from the arrival by input (<see cref="Ch7ByInput"/>; CoursePlayer steps).</summary>
    internal const string Ch7Route =
        // ROUTE-BEGIN
        // start: running jump onto the island: star 3
        "-30,1000 r=10;-30,880 r=8 j;-30,580 r=10|@wait 10" +
        // a running jump east from the island into the room under the east ledge
        "|-42,570 r=6;25,570 r=8 j;340,570 r=10" +
        // Diffindo on the rope opens DoorA (Mover12)
        "|@cast t=DiffindoRope6 tries=2 skip=stateHitByDiffindo|@wait 150|@goto 285,250" +
        // Spongify on pad 2 (stood on), a jump in place: thrown to the west ledge (SpongifyTarget2)
        "|285,190 r=6|@cast t=SpongifyPad2 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30|285,190 r=40 j;286,190 r=30|@wait 60" +
        // Diffindo on rope 1 from the west ledge: the two drawbridges (Mover0/1) close over the pit
        "|-300,450 r=15|@cast t=DiffindoRope4 tries=3 skip=stateHitByDiffindo|@wait 200" +
        // over the bridges east onto the east ledge: star 4 (Trigger0 slides Mover3 out in the sponge room)
        "|-250,580 r=15;300,580 r=15;398,574 r=10|@wait 30" +
        // the web in the doorway (Diffindo), padlock 0 (Alohomora: Mover11), south to the balcony over the sponge room;
        // Diffindo on rope 0 (Dispatcher0: the wheel, Mover3 back under pad 0, pad 0 enabled for Spongify)
        "|470,570 r=12|@cast t=DiffindoWeb1 done=gone skip=stateHitByDiffindo tries=4|@wait 30|620,560 r=12|@cast t=Padlock0 tries=3 done=key:Mover11:1 skip=none|@wait 60|@goto 700,-40|@cast t=DiffindoRope0 tries=3 skip=stateHitByDiffindo|@wait 120" +
        // pad 0 (Spongify, stood on, a jump in place) throws Harry onto pad 1
        "|701,-190 r=6|@cast t=SpongifyPad0 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30|701,-190 r=40 j;702,-190 r=30|@wait 60" +
        // pad 1 throws Harry onto pad 3's ledge, pad 3 up to the top floor (SpongifyTarget3)
        "|547,-654 r=6|@cast t=SpongifyPad1 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30|547,-654 r=40 j;548,-654 r=30|@wait 60|356,-113 r=6|@cast t=SpongifyPad3 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30|356,-113 r=40 j;357,-113 r=30|@wait 90" +
        // star 5 on the top floor
        "|734,-606 r=8|@wait 30" +
        // Alohomora on padlock 2 (keydoor1: Mover6), down the ramp into the flip-block room
        "|760,-720 r=12|@cast t=Padlock2 tries=3 done=key:Mover6:1 skip=none|@wait 60|@goto 690,-1580,2700" +
        // the portcullis ropes (Diffindo from the floor, over the balcony's edge): RoundRobin0 raises ElevatorMover0 to key 2
        "|950,-1700 r=10|@cast t=DiffindoRope2 tries=3 skip=stateHitByDiffindo|@wait 40|950,-1470 r=10|@cast t=DiffindoRope3 tries=3 skip=stateHitByDiffindo|@wait 40" +
        // the Flipendo blocks run in the floor's grooves (a cross of two east-west grooves and a north-south one): GridMover1
        // (top 2896) east, north to the upper groove and west to its west end; GridMover0 (top 2800) west against it
        "|840,-1872 r=10|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1872 wait=150|@wait 60|1072,-2010 r=10|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1776 wait=150|@wait 60|1072,-1910 r=10|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1680 wait=150|@wait 60" +
        "|1072,-1814 r=10|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1584 wait=150|@wait 60|1150,-1530 r=12|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:976,-1584 wait=150|@wait 60|1300,-1584 r=10|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1584 wait=150|@wait 60" +
        // up the two blocks (a jump and a mount each), a running jump west from the tall one onto the balcony; through the raised
        // portcullis into the closet: star 8
        "|1170,-1584 r=6;1140,-1584 r=6 j;1080,-1584 r=8|@wait 20|1050,-1584 r=6 j;985,-1584 r=8|@wait 20|1012,-1584 r=4;940,-1584 r=6 j;680,-1584 r=10|@wait 30|600,-1584 r=10;422,-1587 r=8|@wait 30" +
        // back out over the balcony's edge down to the floor; the blocks into the north-south groove: GridMover0 north out of the
        // way, GridMover1 east and south to the groove's south end, GridMover0 south against it
        "|600,-1584 r=10;700,-1584 r=10;820,-1584 r=10|@wait 30|1072,-1720 r=10|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1488 wait=150|@wait 60|860,-1584 r=10|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1584 wait=150|@wait 60" +
        "|1145,-1460 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1680 wait=150|@wait 60|1072,-1560 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1776 wait=150|@wait 60|1072,-1650 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1872 wait=150|@wait 60|1072,-1745 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1968 wait=150|@wait 60" +
        "|1072,-1400 r=8|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1584 wait=150|@wait 60|1072,-1450 r=8|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1680 wait=150|@wait 60|1072,-1545 r=8|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1776 wait=150|@wait 60|1072,-1640 r=8|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1872 wait=150|@wait 60" +
        // up the two blocks, a running jump south from the tall one onto the 2940 corridor's landing
        "|1072,-1740 r=6;1072,-1775 r=6 j;1072,-1860 r=8|@wait 20|1072,-1890 r=6 j;1072,-1960 r=8|@wait 20|1072,-1928 r=4;1072,-2000 r=6 j;1072,-2270 r=10|@wait 30" +
        // the secret door Mover9 (spellTrigger0, Secret2) from the landing; south through it into the 2940 room, up onto the
        // 3010 platform and the stairs (3100, 3170) into the 3230 room
        "|1072,-2260 r=8|@cast t=spellTrigger0 tries=3 skip=none done=key:Mover9:1|@wait 150|1072,-2400 r=10;1072,-2600 r=10;1072,-2640 r=8;1072,-2660 r=6 j;1072,-2710 r=10|@wait 20" +
        "|912,-2710 r=10;912,-2690 r=8;912,-2670 r=6 j;912,-2610 r=10|@wait 20|912,-2595 r=6;912,-2575 r=6 j;912,-2520 r=10|@wait 20|912,-2510 r=6;912,-2485 r=6 j;912,-2420 r=10|@wait 20" +
        // Diffindo on rope 5 (Secret1): Mover7, the middle of the room's sloped north wall, folds up into a shelf and opens the
        // beam at x 1072 north to the bridges (3230) over the block room: star 10 on the bridges' crossing
        "|1100,-2380 r=10|@cast t=DiffindoRope5 tries=3 skip=stateHitByDiffindo|@wait 150|1072,-2360 r=6;1072,-2300 r=4;1072,-2130 r=4;1072,-1727 r=4|@wait 20" +
        // off the bridge down to the floor; the blocks into the lower east-west groove (GridMover0 east out of the way, GridMover1
        // north past the crossing, GridMover0 back west and down the groove's south end, GridMover1 back and east to its east end,
        // GridMover0 north against it); up the two blocks and a running jump east onto the east platform: star 6
        "|1200,-1725 r=4;1200,-1800 r=10|@wait 40|930,-1872 r=8|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1168,-1872 wait=150|@wait 30|1072,-2080 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1872 wait=150|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1776 wait=150" +
        "|1072,-1990 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1680 wait=150|1300,-1872 r=8|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1872 wait=150|1072,-1780 r=8|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1968 wait=150" +
        "|1180,-1780 r=10;1180,-1580 r=10;1072,-1560 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1776 wait=150|1072,-1650 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1072,-1872 wait=150" +
        "|1180,-1750 r=10;1180,-1600 r=10;960,-1600 r=10;930,-1872 r=8|@cast t=GridMover1 tries=3 skip=none done=at:GridMover1:1168,-1872 wait=150|@goto 1072,-2080|@cast t=GridMover0 tries=3 skip=none done=at:GridMover0:1072,-1872 wait=150" +
        "|@goto 1072,-1740|1072,-1740 r=6;1072,-1775 r=6 j;1072,-1860 r=8|@wait 20|1110,-1872 r=6 j;1160,-1872 r=8|@wait 20|1128,-1872 r=4;1205,-1872 r=6 j;1470,-1872 r=10|@wait 30|1464,-1920 r=8|@wait 30" +
        // east through the portcullis (ElevatorTrigger4 closes it behind) along the walkway: star 0
        "|@goto 2048,-1920,2950|@wait 20" +
        // Diffindo on rope 8 (Sec5Dispatch: Quickcut2, Secret5): the wall Mover18 slides away from the foot of the north stairs;
        // up the stairs into the 3200 room: star 9
        "|2095,-1920 r=12|@cast t=DiffindoRope8 tries=3 skip=stateHitByDiffindo|@wait 150|@goto 2200,-1500,2950|@goto 2200,-800,3200|@goto 2195,-598,3220|@wait 30" +
        // down the stairs and along the walkway onto the east column; the secret doors on its west face (spellTrigger5/6:
        // Mover23/24, open 6 s) show the ropes behind them: Diffindo on rope 1 and rope 7 (RoundRobin2: the bookcase ElevatorMover1
        // to key 1, then key 2, opening the way into the south room)
        "|@goto 2200,-1500,2950|@goto 2600,-1552,2950|2660,-1400 r=10;2660,-1324 r=8|@cast t=spellTrigger5 tries=3 skip=none done=key:Mover23:1 hold=25 wait=20|@cast t=DiffindoRope1 tries=3 skip=stateHitByDiffindo hold=25 wait=40|@wait 60" +
        "|@goto 2660,-2480,2950|@cast t=spellTrigger6 tries=3 skip=none done=key:Mover24:1 hold=25 wait=20|@cast t=DiffindoRope7 tries=3 skip=stateHitByDiffindo hold=25 wait=40|@wait 120" +
        // off the column through the gap in its railing down to the hall floor; through the bookcase's place into the south
        // room: star 11; back and west into the floor under the walkway: star 2
        "|2740,-2484 r=8;2860,-2484 r=10|@wait 20|2736,-2640 r=10;2736,-2850 r=10|@goto 2638,-3127,2700|2638,-3127 r=3|@wait 20|@goto 2736,-2850,2700|2736,-2640 r=10" +
        "|@goto 2600,-1880,2700|@goto 2400,-1530,2700|@goto 1989,-1532,2700|1989,-1532 r=3|@wait 20" +
        // ROUTE-END
        "";
}
