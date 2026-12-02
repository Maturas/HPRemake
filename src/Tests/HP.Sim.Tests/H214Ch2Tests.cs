using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.14 §5: the Skurge challenge (Ch2Skurge, GState060 from the Grand Staircase; Flipendo, Lumos, Rictusempra, Skurge)
/// played by input with damage on, with the course player of <see cref="H214WizardCardTests"/> (CoursePlayer). Not
/// parallel with other tests: they assert on the process-wide Unported record.
/// </summary>
[Collection(nameof(H213StoryAlone))]
public class H214Ch2Tests
{
    readonly ITestOutputHelper _o;
    public H214Ch2Tests(ITestOutputHelper o) { _o = o; }

    internal static readonly Type[] Ch2Spells = { typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge) };

    /// <summary>
    /// Ch2Skurge from its arrival by input with damage on. South from the arrival room: Skurge on the big ectoplasm in the
    /// corridor opens its door; the stairs down to the 380 floor; Skurge on the second big ectoplasm raises the bridge over
    /// the trench. On the south part of the 380 floor the beam (GridMover0, a Flipendo block) is held back by two small
    /// ectoplasm puddles: Harry climbs the beam, Skurges both from its south side, goes back over it and knocks it south
    /// with Flipendo; off the floor's edge it drops onto the pit's 320 side ledges (the original's FBeam sounds mark the
    /// fall) and slides along them to their end; a running jump from the floor's edge onto the beam, another from the beam
    /// onto the platform across the pit: star 0. Down its ramp to the 190 floor (Skurge clears its puddles), south through
    /// the passage (its backtrack bars close), past the fire crabs (each flipped with Rictusempra as Harry nears it) west
    /// through the south room (its bars close too) and north into the first star room: star 1. North into Peeves' room:
    /// his cut scene shuts the bars and he patrols his rail, throwing ectoplasm; five Skurge hits beat him (the bars open,
    /// his exit cut scene). Out through the north bars, Alohomora on the spell trigger in the corridor (the secret: Peeves'
    /// wall sinks and the second star room's door opens), back through the room's opened corner, Skurge on the three
    /// puddles behind Peeves' wall, south along the pit's ledge into the second star room: star 2.
    /// Then (H2.14 §5, hp2ch2b) the swing bar, the gargoyle's Lumos to the Lumos door, the bar's return trigger from the
    /// pit ramp below, Skurge in the tunnel for the gate, the secret exit back to the south room and through the gate:
    /// star 4; the hall's trap doors, the pit pads' round robin (bars, door) and the climb out from under the hall: star 6.
    /// Checked: the stars, the puzzle results, health left, no unported function.
    /// </summary>
    [SkippableFact]
    public void Ch2ByInput()
    {
        TestData.RequireHP2();
        var run = H214WizardCardTests.PlayCourse(_o, Ch2Route, 25500, damage: true, H214WizardCardTests.From("GSTATE060", "Grandstaircase_hub"), null, "Ch2Skurge", Ch2Spells);
        var h = (harry)run.Host.PawnOf(0);
        int stars = h.managerStatus.GetStatusGroup(typeof(StatusGroupStars)).GetStatusItem(typeof(StatusItemStars)).nCount;
        _o.WriteLine($"stars {stars}, health {h.GetHealthCount()}, travel {run.Travel}");
        foreach (var st in new[] { "ChallengeStar0", "ChallengeStar1", "ChallengeStar2", "ChallengeStar4", "ChallengeStar6" })
            Assert.True(run.World.FindActor(st) is not Actor a || a.bDeleteMe || a.GetStateName().ToString() != "stateIdle", st + " taken");
        Assert.Equal(5, stars);
        // the puzzles: both corridor doors (Skurge), the beam at the ledges' end, Peeves beaten, his secret open, the
        // Lumos door, the gate (Skurge in the tunnel), the secret exit, the swing bar back across the doorway
        foreach (var m in new[] { "Mover65", "Mover69", "Mover3", "Mover72", "Mover2", "Mover63", "Mover68", "Mover60", "Mover40", "ElevatorMover10", "Mover56" })
            Assert.True(((Mover)run.World.FindActor(m)).KeyNum >= 1, m);
        Assert.True(run.World.FindActor("GridMover0").Location.Y < -1430f);
        Assert.Equal(0, ((Mover)run.World.FindActor("ElevatorMover9")).KeyNum);
        Assert.True(run.World.FindActor("BossRailMove0") is not BossRailMove p || p.bDeleteMe || p.iNumHits >= p.iNumHitsToBeat);
        Assert.True(h.GetHealthCount() > 0);
        Assert.Empty(Unported.Calls());
    }

    /// <summary>Ch2Skurge from the arrival by input (<see cref="Ch2ByInput"/>; CoursePlayer steps).</summary>
    internal const string Ch2Route =
        // south: Skurge on the big ectoplasm (its door, Mover65), the stairs down to the 380 floor, Skurge on the second
        // (the bridge over the trench, Mover69)
        "0,1100 r=20;0,760 r=20|@cast t=EctoplasmaBIG8 done=key:Mover65:1 tries=8 skip=none|@wait 60" +
        "|20,500 r=15;300,350 r=15;310,150 r=12;310,-40 r=12;310,-300 r=12;310,-560 r=12|@wait 30" +
        "|320,-640 r=10|@cast t=EctoplasmaBIG5 done=key:Mover69:1 tries=8 skip=none|@wait 90|320,-760 r=10;320,-900 r=10" +
        // over the beam, Skurge on the two puddles in its way, back over it; Flipendo knocks it off the edge onto the pit's
        // side ledges and along them; jumps floor → beam → platform: star 0
        "|320,-960 r=8|320,-985 r=6 j;320,-1100 r=10|@wait 20|320,-1140 r=8|@cast t=Ectoplasma4 done=gone tries=6 skip=stateHiding" +
        "|@cast t=Ectoplasma5 done=gone tries=6 skip=stateHiding|@wait 30|320,-1110 r=6;320,-1080 r=6 j;320,-960 r=10;320,-920 r=8|@wait 20" +
        "|@cast t=GridMover0 tries=8 skip=none hold=50 done=pos:GridMover0:y<-1270|@wait 90" +
        "|320,-1236 r=5|@cast t=GridMover0 tries=8 skip=none hold=50 done=pos:GridMover0:y<-1430|@wait 90" +
        "|320,-1180 r=6;320,-1205 r=4 j;320,-1440 r=8|@wait 20|320,-1415 r=4;320,-1430 r=4 j;320,-1650 r=8|@wait 30" +
        // down the ramp to the 190 floor; Skurge on its puddles; south through the passage and west through the south room,
        // each fire crab flipped (Rictusempra) on the way; north into the first star room: star 1
        "|320,-1700 r=12;320,-1900 r=12;320,-2050 r=12;-100,-2048 r=12;-250,-2048 r=10|@cast t=EctoplasmaBIG2 skip=stateHiding tries=4" +
        "|@cast t=Ectoplasma11 skip=stateHiding tries=4|-560,-2048 r=10|@cast t=EctoplasmaBIG3 skip=stateHiding tries=4|@cast t=Ectoplasma10 skip=stateHiding tries=4" +
        "|-570,-2330 r=10|@cast t=firecrabSmall1 skip=DoFlip,stayFlipped tries=3 hold=25 wait=20|-545,-2450 r=10;-560,-2620 r=12;-950,-2620 r=12" +
        "|@cast t=firecrabSmall9,firecrabSmall8 skip=DoFlip,stayFlipped tries=4 hold=25 wait=20|-1250,-2620 r=12" +
        "|@cast t=firecrabSmall0 skip=DoFlip,stayFlipped tries=3 hold=25 wait=20|-1400,-2580 r=12;-1420,-2400 r=12;-1472,-2048 r=10|@wait 30" +
        // Peeves: five Skurge hits
        "|-1460,-1800 r=12;-1460,-1650 r=10;-1460,-1500 r=12|@wait 30|@cast t=BossRailMove0 tries=20 skip=none hold=30 wait=20 done=int:BossRailMove0:iNumHits:5|@wait 200" +
        // the north bars, Alohomora on the corridor's spell trigger (Peeves' secret), through the opened corner, Skurge on
        // the puddles behind his wall, south along the pit's ledge into the second star room: star 2
        "|-1460,-1000 r=12;-1796,-920 r=12;-1796,-650 r=12|@cast t=spellTrigger20 tries=4 skip=none done=key:Mover3:1|@wait 120" +
        "|-1796,-920 r=12;-1400,-950 r=12;-1312,-900 r=10;-1100,-900 r=10;-1050,-950 r=10|@cast t=Ectoplasma2 skip=stateHiding tries=4" +
        "|-1050,-1150 r=10|@cast t=Ectoplasma3 skip=stateHiding tries=4|-1050,-1300 r=10|@cast t=EctoplasmaBIG4 skip=stateHiding tries=4" +
        "|-1052,-1400 r=10;-1052,-1540 r=10;-1150,-1570 r=10;-1150,-1750 r=10;-1152,-2048 r=10|@wait 30" +
        // back north to the corridor east of Peeves' room; Flipendo on the swing bar's trigger swings it (the doorway
        // opens; the corridor's backtrack bars close behind); through the doorway into the south part of the west 60
        // floor, up its ramp to the platform north of the gate: Lumos on the gargoyle lights Harry's wand for 30 s, back
        // through the doorway to the Lumos door (LumosTrigger1 within 512 uu opens Mover2), down into the -30 room
        "|-1150,-1750 r=10;-1150,-1580 r=10;-1052,-1520 r=10;-1052,-1000 r=10;-1100,-900 r=10;-1312,-900 r=10;-1500,-950 r=12;-1796,-920 r=12" +
        ";-1796,-700 r=12;-1300,-640 r=15;-956,-640 r=12;-836,-700 r=10" +
        "|-836,-690 r=10|@cast t=spellTrigger1 tries=3 skip=none done=key:ElevatorMover9:1|@wait 300" +
        "|-836,-816 r=8;-836,-920 r=10;-580,-1000 r=12;-580,-1300 r=10;-580,-1450 r=10;-680,-1480 r=10|@cast t=gargoyle0 tries=3 skip=none done=state:gargoyle0:Green" +
        "|-580,-1450 r=10;-580,-1300 r=10;-836,-950 r=12;-836,-816 r=8;-836,-650 r=10;-836,-560 r=10|@wait 120|-836,-420 r=10;-820,-300 r=10;-820,-220 r=10" +
        // down the ramp into the pit, south up its ramp under the star-4 corridor: Flipendo on the swing bar's return
        // trigger (carried round with the bar to just above this ramp) swings it back (the corridor clears); on south
        // into the -80 room and the tunnel under the gate ramp: Skurge on the ectoplasm on the tunnel's wall opens the
        // gate (Mover63 sinks, Mover75 slides away); south along the tunnel, east, up its ramp into the room east of the
        // south room (crab flipped), whose trigger opens the secret door into the south room (its crab flipped)
        "|-600,-220 r=10;-580,-300 r=10;-580,-480 r=10;-560,-620 r=12;-330,-660 r=12;-320,-720 r=10|@cast t=spellTrigger2 tries=4 skip=none done=key:ElevatorMover9:0|@wait 30" +
        "|-320,-860 r=10;-560,-1000 r=12;-570,-1200 r=10;-570,-1350 r=10;-570,-1480 r=10|@cast t=Ectoplasma13 tries=6 skip=none done=key:Mover63:1|@wait 60" +
        "|-570,-1700 r=10;-570,-2240 r=10;60,-2240 r=10;60,-2600 r=10;60,-2940 r=10;-150,-2940 r=10|@cast t=firecrabSmall2 skip=DoFlip,stayFlipped tries=3 hold=25 wait=20" +
        "|-250,-2800 r=10;-200,-2700 r=10;-200,-2624 r=10;-380,-2624 r=10|@cast t=firecrabSmall1 skip=DoFlip,stayFlipped tries=3 hold=25 wait=20" +
        // north through the passage onto the 190 floor (Skurge on the puddle in the way), through the open gate and down
        // its ramp into the south part, north along the cleared corridor: star 4 (its backtrack bars close)
        "|-480,-2600 r=10;-530,-2540 r=10;-565,-2450 r=10;-570,-2330 r=10;-576,-2000 r=10|@cast t=Ectoplasma14 skip=stateHiding tries=4" +
        "|-576,-1800 r=10;-576,-1700 r=10;-578,-1560 r=10;-580,-1340 r=10;-580,-1000 r=12;-320,-930 r=10;-320,-800 r=10;-318,-700 r=10;-318,-639 r=8|@wait 60" +
        // north down the ramp to the -260 hall (its snail stunned); Skurge on the two trap doors' puddles (Mover60/40 slide
        // open over two pits); the snail's patrol takes it into the first pit, whose pad sinks (Trigger34, pawn proximity;
        // the pad touches Trigger23 → RoundRobin: the bars before star 6 open); Harry steps onto the second pad (the
        // second robin event: the locked door sinks), walks out north under the hall through the gate (CSGate01) into the
        // room below the hall, climbs its west steps and ledge back up (the other snail stunned first), round to star 6
        "|-320,-300 r=10;-320,0 r=10;-320,300 r=10;-300,550 r=12;-50,700 r=12;0,900 r=12" +
        "|0,930 r=10|@cast t=orangesnail2 skip=Stunned tries=2 hold=25 wait=20|-50,1000 r=10;-50,1225 r=10;200,1225 r=10;250,1390 r=10;382,1390 r=10" +
        "|@cast t=EctoplasmaBIG0,EctoplasmaBIG6 skip=stateHiding tries=8|@waitfor Mover24 z<-500|@waitfor Mover24 z<-500" +
        "|766,1390 r=10|@cast t=EctoplasmaBIG1,EctoplasmaBIG7 skip=stateHiding tries=8|@wait 60|766,1230 r=8|@wait 200" +
        "|766,1400 r=10;766,1560 r=10;766,1700 r=10;400,1700 r=10;360,1663 r=10;340,1663 r=4 j;285,1663 r=6 j;240,1675 r=8" +
        "|@cast t=orangesnail2 skip=Stunned tries=3 hold=25 wait=20|235,1663 r=6 j;120,1663 r=8|@cast t=orangesnail2 skip=Stunned tries=3 hold=25 wait=20" +
        "|-70,1663 r=10;-70,1225 r=10;200,1225 r=10;250,1390 r=10;900,1450 r=10;900,1216 r=10;1152,1215 r=8|@wait 30";
}
