using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.14 (docs/milestones/H2.14.md): the Wizard Card challenge course (Ch6WizardCard) and the card gallery (the book's
/// folio, FEFolioPage) played by input in the sim. Not parallel with other tests: they assert on the process-wide
/// Unported record (as H213StoryTests).
/// </summary>
[Collection(nameof(H213StoryAlone))]
public class H214WizardCardTests
{
    readonly ITestOutputHelper _o;
    public H214WizardCardTests(ITestOutputHelper o) { _o = o; }

    internal static Dictionary<string, object> From(string gs, string prev) =>
        new(StringComparer.OrdinalIgnoreCase) { ["CurrentGameState"] = gs, ["PreviousLevelName"] = prev };

    /// <summary>The eleven gold cards of the course in the order the course gives them, and their gallery events (WCn).</summary>
    internal static readonly string[] CourseCards = { "WCBott0", "WCDumbledore0", "WCGriffindor0", "WCHerpo0", "WCSlytherin0", "WCHufflepuff0", "WCKnightley0", "WCParacelsus0", "WCPinkstone0", "WCRavenclaw0", "WCPotter0" };

    /// <summary>
    /// Ch6WizardCard as the story enters it (GState170 from the Grand Staircase), played by input from the arrival: the card
    /// gallery hall, the corridor (the gold-card timer starts), the fall-away room â€” its floor drops and Harry, on the middle
    /// island, flips each fire crab with Rictusempra and pushes it off its pedestal with Flipendo until the counter brings
    /// the bridge back — the first card (Bott), Alohomora on the padlock of the first door, and the tower's pier (the
    /// spiral platforms start). The rest of the course is played by input too (2026-11-26, hp2ch6: the last four
    /// teleported connecting walks replaced; see <see cref="CourseRoute"/>): every puzzle and every walk between them
    /// (Diffindo on the drawbridge ropes, the Port1, wheel, rope-door and hall ropes, Alohomora on the secret-door spell
    /// trigger and the padlocks, Lumos on both gargoyles, the spiral steps, the grid steps, the vats' elevators, Spongify on
    /// the pads, Rictusempra on the large crabs), every card touched, then the exit trigger and the course's end
    /// (TriggerChangeLevel4 → Ch6Wizardcard) inside the course's 420 s. Checked: all eleven gold cards, each card's gallery
    /// display moved (Mover76–86, events WC1–WC11), the timer still running, no shortcut used, no unported function.
    /// Damage is on except from the tower to card 6 and on the grid steps (labelled, @nodamage: the test player does not
    /// dodge the fire crabs' fireballs there).
    /// </summary>
    [SkippableFact]
    public void CourseByInput()
    {
        var game = TestData.RequireHP2();
        var run = PlayCourse(_o, CourseRoute, 27000, damage: true);
        var h = (harry)run.Host.PawnOf(0);
        var gold = h.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemGoldCards));
        _o.WriteLine($"gold {gold.nCount}, travel {run.Travel} at {run.Ticks}, health {h.GetHealthCount()}");
        Assert.Equal(11, gold.nCount);
        Assert.Empty(LastShortcuts);
        foreach (var c in CourseCards) Assert.True(run.World.FindActor(c) is not Actor a || a.bDeleteMe || a.GetStateName().ToString() != "Wait", c + " taken");
        for (int i = 76; i <= 86; i++) Assert.Equal(0, ((Mover)run.World.FindActor("Mover" + i)).KeyNum);
        // the puzzles' results: crab counter and drawbridge counter done, the padlocked doors open (Door1, FDoor, Door3,
        // Door4, door5), the secret door (Alohomora spell trigger), both gargoyles lit
        Assert.Equal(0, ((Counter)run.World.FindActor("Counter0")).NumToCount);
        Assert.Equal(0, ((Counter)run.World.FindActor("Counter1")).NumToCount);
        foreach (var m in new[] { "Mover12", "Mover22", "Mover29", "Mover35", "Mover11" })
            Assert.True(((Mover)run.World.FindActor(m)).KeyNum == 1, m + " opened");
        foreach (var g in new[] { "gargoyle0", "gargoyle3" }) Assert.Equal("Green", run.World.FindActor(g).GetStateName().ToString());
        Assert.Equal("CountingDown", run.World.FindActor("GoldCardTimerManager0").GetStateName().ToString());
        Assert.Equal("Ch6Wizardcard", Hp2LevelFlow.MapOfUrl(run.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Empty(Unported.Calls());
    }

    /// <summary>
    /// The card gallery after the course: the course's end trigger reloads Ch6WizardCard with the travel the course left.
    /// Checked on the new arrival: the eleven gold cards travel, the course's cards are gone from the level (the original's
    /// StatusGroupWizardCards.RemoveHarryOwnedCardsFromLevel), and every gallery display (Mover76â€“86) â€” then Harry walks
    /// out by input through the gallery hall to TriggerChangeLevel0 (Grandstaircase_hub). The book's folio (FEFolioPage,
    /// Hp2FolioPage) then shows the gold page with 11/11, Harry's own card, and every card when clicked (large card and
    /// description).
    /// </summary>
    [SkippableFact]
    public void GalleryAndFolioAfterTheCourse()
    {
        var game = TestData.RequireHP2();
        var reg = H22FlowTests.Registry(game);
        var course = PlayCourse(null, CourseRoute, 27000, damage: true);
        Assert.Equal("Ch6Wizardcard", Hp2LevelFlow.MapOfUrl(course.Travel), StringComparer.OrdinalIgnoreCase);
        var travel = Hp2LevelFlow.CaptureTravel((PlayerPawn)course.Host.PawnOf(0), reg);
        string arrival = null;
        int[] galleryAtArrival = null;
        // back out: from the arrival (SmartStart0, beside the gallery hall's door) west to TriggerChangeLevel0
        var back = PlayCourse(_o, "@wait 30|-1300,2570;-1420,2560 r=20", 900, damage: true, travel, (run, f) =>
        {
            if (f != 45) return;
            var h = (harry)run.Host.PawnOf(0);
            arrival = $"{h.Location}";
            galleryAtArrival = Enumerable.Range(76, 11).Select(i => (int)((Mover)run.World.FindActor("Mover" + i)).KeyNum).ToArray();
            _o.WriteLine($"arrival {arrival}; gallery keys {string.Join(",", galleryAtArrival)}; cards in the level {string.Join(",", CourseCards.Where(c => run.World.FindActor(c) is Actor a && !a.bDeleteMe))}");
        });
        var hb = (harry)back.Host.PawnOf(0);
        var gold = hb.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemGoldCards));
        _o.WriteLine($"gold {gold.nCount}; travel {back.Travel} at {back.Ticks}");
        Assert.Equal(11, gold.nCount);
        Assert.All(CourseCards, c => Assert.True(back.World.FindActor(c) is not Actor a || a.bDeleteMe || a.bHidden, c + " removed"));
        Assert.All(galleryAtArrival, k => Assert.Equal(0, k));
        Assert.Equal("Grandstaircase_hub", Hp2LevelFlow.MapOfUrl(back.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Empty(Unported.Calls());

        // the folio (the book's card gallery)
        var folio = new HP.Game.HP2.FrontEnd.Hp2FolioPage();
        folio.Open(hb);
        _o.WriteLine($"folio {folio.CurrCardGroup} {folio.strCardCountGold} harry {folio.HarryCardShown} {folio.HarryCardTexture}; small {string.Join(" ", folio.SmallCard)}");
        Assert.Equal(HP.Game.HP2.FrontEnd.Hp2FolioPage.ECardGroup.CardGroup_Gold, folio.CurrCardGroup);
        Assert.Equal("11/11", folio.strCardCountGold);
        Assert.True(folio.HarryCardShown);
        for (int i = 0; i < 10; i++)
        {
            Assert.True(folio.Click("card" + i) || folio.nCurrItemOnPage == i);
            Assert.NotEqual(HP.Game.HP2.FrontEnd.Hp2FolioPage.MissingBig, folio.LargeCard);
            Assert.False(string.IsNullOrEmpty(folio.DescriptionId), "card" + i);
        }
        Assert.True(folio.Click("harry"));
        Assert.NotEqual(HP.Game.HP2.FrontEnd.Hp2FolioPage.MissingBig, folio.LargeCard);
    }

    /// <summary>
    /// The gold-card timer: walked from the arrival into the corridor (Trigger52 "timerstarts"), GoldCardTimerManager counts
    /// down its fDuration (420 s) and then sends its event changelevel1 â€” TriggerChangeLevel4, the course's start again.
    /// </summary>
    [SkippableFact]
    public void TimerRunsOutRestartsTheCourse()
    {
        TestData.RequireHP2();
        int started = -1, ended = -1;
        var run = PlayCourse(null, "-512,2992;-320,3152;-16,3296;416,3088;576,2896;656,2688;656,2400;528,2144;32,1600;0,1312;0,1040 r=10", 27500, damage: true, null, (r, f) =>
        {
            var t = (GoldCardTimerManager)r.World.FindActor("GoldCardTimerManager0");
            if (started < 0 && t.GetStateName().ToString() == "CountingDown") started = f;
            if (started > 0 && ended < 0 && t.GetStateName().ToString() != "CountingDown") ended = f;
        });
        _o.WriteLine($"timer from {started} to {ended}; travel {run.Travel} at {run.Ticks}");
        Assert.True(started > 0);
        Assert.InRange(run.Ticks - started, 420 * 60 - 120, 420 * 60 + 120);
        Assert.Equal("Ch6Wizardcard", Hp2LevelFlow.MapOfUrl(run.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Empty(Unported.Calls());
    }

    /// <summary>
    /// H2.14 Â§5: the Rictusempra challenge (Ch1Rictusempra, GState030 from the Grand Staircase, Flipendo and Rictusempra)
    /// from its arrival by input with damage on, through the snail room (stars 1â€“3 of 10). The first door opens when a fire
    /// crab, flipped with Rictusempra and knocked with Flipendo, lands on its plate; the challenge's first star
    /// (ChallengeStar4) past it; a second crab knocked onto the lift's plate raises the lift with Harry on it; over the ramp
    /// into the snail room. There each orange snail, stunned (Rictusempra) and pushed (Flipendo) onto the button in a pit,
    /// lowers a star plate to 190 above the floor (out of a jump's reach) and counts down the room's exit counter. The
    /// Flipendo blocks reach the plates: the low block east of the first plate is pushed south to its rail stop beside it
    /// (climb it, a running jump mounts the plate: star 2); the tall block is pushed south to its stop beside the second
    /// plate, the low block in the south lane is pushed west to the lane end and north to the tall block (climb low, mount
    /// tall, jump across: star 3). Out of the snail room west (its exit opened by both pits), the gnome room (its bars open
    /// with the intro cut scene) and the stairs behind the gnome home up to the crab pit room: crossing its line trigger
    /// drops the floor in front of the south bars and lowers the low walls to the crab pens; each crab, flipped and knocked
    /// from the corridor over the low wall into its side pit (TT_ClassProximity firecrabSmall), counts the room's counter
    /// down; at 0 the floor comes back up and the bars open: star 4. In the climbing room each crab knocked against a
    /// pillar pair's trigger lowers the pair into steps; up them to the column room's walkway, Lumos on its gargoyle
    /// opens the secret door: star 5. Back down and up the north pillars to the walkway into the pillar room, a drop
    /// onto the Flipendo block's rim under its star: star 6. The block, knocked into the channel's gap, opens the way
    /// down to the picture puzzle room; its rings turned by their buttons open the right then the left door, whose
    /// plates bring the star lift down: star 7. The middle door and the exit lift to the upper floor; down the ledge
    /// pit's slabs and up its east wall into the east room, whose crab on Mover70 drops the stairs to star 8; the cage
    /// room (two crabs on the plates open the cage): star 9; the crab bucket (four crabs into the pit lower the final
    /// star's platform); down into the pit, Alohomora on its spell trigger opens the escape door, the passage and the
    /// corridor beyond it lead to the last door's trigger and star 10, and through that door back onto the ring; the
    /// spiral ramp past its push bars to the final star. Checked: all ten stars, the tally (high score = score left, house points awarded), the puzzle results, the travel to
    /// the Entrance Hall, no unported function.
    /// </summary>
    [SkippableFact]
    public void Ch1ByInput()
    {
        TestData.RequireHP2();
        int gryffBefore = -1, starsAtEnd = -1;
        string scoreAtEnd = null;
        var run = PlayCourse(_o, Ch1Route, 47500, damage: true, From("GSTATE030", "Grandstaircase_hub"), (r, f) =>
        {
            var hh = (harry)r.Host.PawnOf(0);
            if (f == 100) gryffBefore = hh.managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)).nCount;
            var cmm = r.World.AllActors<ChallengeScoreManager>().FirstOrDefault();
            if (cmm != null && scoreAtEnd == null && cmm.GetStateName().ToString() == "Idle" && cmm.nAwardGryffPoints > 0)
            {
                starsAtEnd = hh.managerStatus.GetStatusGroup(typeof(StatusGroupStars)).GetStatusItem(typeof(StatusItemStars)).nCount;
                scoreAtEnd = $"{cmm.nCurrScore} {cmm.nHighScore} {cmm.nAwardGryffPoints} {hh.managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)).nCount} {cmm.nMaxScore}";
            }
        }, "Ch1Rictusempra", new[] { typeof(spellFlipendo), typeof(spellRictusempra) });
        var h = (harry)run.Host.PawnOf(0);
        _o.WriteLine($"stars {starsAtEnd}, score/high/award/gryffindor/max {scoreAtEnd} (gryffindor before {gryffBefore}), health {h.GetHealthCount()}, travel {run.Travel}");
        // all ten stars: the tenth (ChallengeStar1) is behind the last door (Mover12, Trigger25), reached through the
        // Alohomora escape door from the bucket's pit (spellTrigger11; Alohomora is in harry's default spell book)
        Assert.Equal(10, starsAtEnd);
        // the final star ends the challenge; the tally records the high score (the score left) and awards the house points
        var p = scoreAtEnd.Split(' ').Select(int.Parse).ToArray();
        Assert.Equal(p[0], p[1]);
        Assert.True(p[2] > 0);
        Assert.Equal(gryffBefore + p[2], p[3]);
        foreach (var m in new[] { "Mover0", "Mover16", "Mover74", "Mover77", "Mover7", "Mover17", "Mover21", "Mover57", "Mover32", "Mover55", "Mover68", "Mover19", "Mover15", "Mover23" })   // the left door (Mover11) closes again when the rings leave its combination
            Assert.True(((Mover)run.World.FindActor(m)).KeyNum >= 1, m);
        Assert.Equal("Entryhall_hub", Hp2LevelFlow.MapOfUrl(run.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.True(h.GetHealthCount() > 0);
        Assert.Empty(Unported.Calls());
    }

    /// <summary>Ch1Rictusempra from the arrival by input (<see cref="Ch1ByInput"/>).</summary>
    internal const string Ch1Route =
        "3800,-32 r=20|@push t=firecrabSmall25 to=3488,-32 done=key:Mover0:1 dist=120|@wait 60|@goto 2736,-35,-708|2736,-35 r=6" +
        "|2700,30 r=20|@push t=firecrabSmall6 to=2176,80 done=key:Mover16:1 dist=300|@wait 120" +
        "|2650,-250 r=20;2300,-250 r=20;2150,-150 r=20;1700,0 r=20;1300,0 r=20" +
        // first snail onto its button; the low block (GridMover1) south beside the lowered plate, up and across: star 2
        "|@push t=orangesnail1 to=864,0 done=key:Mover35:1 dist=110|@wait 200" +
        "|@goto 1056,350|1056,350 r=6|@cast t=GridMover1 tries=1 skip=none|@wait 150" +
        "|@goto 1056,-200|1056,-200 r=8;1056,-115 r=8 j;1056,-48 r=10|@wait 20|1060,-15 r=6;1040,-15 r=6 j;880,-10 r=10|@wait 60" +
        // second snail; the tall block (GridMover0) south beside its plate, the low block (GridMover4) west then north
        // to it; low block, tall block, plate: star 3
        "|@push t=orangesnail2 to=160,0 done=key:Mover30:1 dist=110 tries=20|@wait 120" +
        "|@goto -32,360|-32,360 r=6|@cast t=GridMover0 tries=1 skip=none|@wait 150" +
        "|@goto 300,-352|300,-352 r=6|@cast t=GridMover4 tries=1 skip=none hold=70|@wait 150" +
        "|-60,-300 r=8;-32,-420 r=6|@cast t=GridMover4 tries=1 skip=none hold=70|@wait 300" +
        "|@goto -160,-72|-160,-72 r=8;-100,-72 r=6 j;-32,-72 r=8|@wait 20|-32,-90 r=6;-32,-60 r=6 j;-32,10 r=8|@wait 20" +
        "|-50,0 r=6;-10,0 r=6 j;160,0 r=8|@wait 60" +
        // out of the snail room, the gnome room (intro cut scene), the stairs up behind the gnome home
        "|@goto -600,192|@goto -1250,300|-1276,312 r=6|@wait 60" +
        "|-1210,780 r=12;-1210,1120 r=12;-1260,1150 r=12;-1350,1130 r=12;-1350,880 r=12;-1280,700 r=12;-1280,450 r=12;-1280,300 r=12|@wait 120" +
        // the crab pit room: both crabs knocked from the corridor into their side pits; the floor returns: star 4
        "|-1200,300 r=12|@push t=firecrabSmall22 to=-674,238 done=count:Counter0:1 dist=150 box=-1185,220,-1180,520 tries=30|@wait 60" +
        "|@push t=firecrabSmall1 to=-1887,238 done=count:Counter0:0 dist=150 box=-1380,220,-1375,520 tries=30|@wait 60" +
        "|-1280,200 r=12;-1280,-300 r=12;-1279,-502 r=6|@wait 60" +
        // through the snail drop room to the climbing room; each crab knocked against its pillar pair's trigger lowers the
        // pair (TT_PawnProximity); up the south pair (jump and mount, twice) to the walkway, west round the column room to
        // the gargoyle; Lumos on it lights the secret door's trigger and opens the door: star 5
        "|@goto -700,-1280|@wait 30|@push t=firecrabSmall10 to=-336,-941 done=key:Mover21:1 dist=150 tries=30|@wait 60" +
        "|@push t=firecrabSmall13 to=-112,-1617 done=key:Mover32:1 dist=150 tries=30|@wait 60" +
        "|@goto -112,-1470|-112,-1470 r=8;-112,-1515 r=6 j;-112,-1575 r=8|@wait 20|-150,-1570 r=6;-200,-1565 r=6 j;-336,-1562 r=8|@wait 20" +
        "|-336,-1555 r=6;-336,-1585 r=6 j;-336,-1660 r=8|@wait 20|@goto -1150,-1280|@cast t=gargoyle0 tries=3 skip=Green|@wait 30" +
        "|@goto -800,-940|-800,-900 r=8|@wait 120|-799,-771 r=6|@wait 60" +
        // down into the climbing room's pit, up the north pillar pair to the north walkway, east into the pillar room;
        // a drop onto the Flipendo block's rim under the star: star 6
        "|@goto -600,-1280|@goto -340,-1080|-340,-1080 r=8;-340,-1040 r=6 j;-340,-990 r=8|@wait 20|-300,-990 r=6;-260,-990 r=6 j;-120,-990 r=8|@wait 20" +
        "|-110,-1000 r=6;-110,-970 r=6 j;-110,-880 r=8|@wait 20|@goto 300,-830|@wait 20|@goto 400,-1282|@wait 100" +
        // Flipendo on the block's spell trigger: it slides east and sinks into the channel's gap; east along the channel,
        // down the ramp into the ledge pit, west and down the stairs to the picture puzzle room
        "|@cast t=spellTrigger0 tries=3 done=key:Mover19:2 skip=none|@wait 200" +
        "|600,-1280 r=10;660,-1280 r=8;770,-1280 r=10;850,-1300 r=12;850,-1420 r=12;850,-1520 r=12;800,-1600 r=12;720,-1680 r=12;600,-1720 r=12" +
        ";400,-1720 r=12;150,-1720 r=12;30,-1800 r=12;-25,-1900 r=12;-25,-2100 r=12;-50,-2250 r=12;-50,-2420 r=12" +
        // the picture puzzle: Flipendo on a ring's button turns that ring one key on. Top 1, middle 0, bottom 2 opens
        // the right door (its plate: the star lift to key 1); then middle 3 opens the left door (its plate: key 2, the
        // lift down with the star): star 7
        "|-35,-2550 r=10|@cast t=spellTrigger2 tries=1 skip=none|@wait 150|@cast t=spellTrigger5 tries=1 skip=none|@wait 150" +
        "|@cast t=spellTrigger5 tries=1 skip=none|@wait 210|@goto 546,-2848|546,-2848 r=6|@wait 60|@goto -35,-2550|-35,-2550 r=10" +
        "|@cast t=spellTrigger4 tries=1 skip=none|@wait 150|@cast t=spellTrigger4 tries=1 skip=none|@wait 150|@cast t=spellTrigger4 tries=1 skip=none|@wait 210" +
        "|@goto -576,-2849|-576,-2849 r=6|@wait 300|@goto -32,-2848|-32,-2848 r=8|@wait 100" +
        // the middle door (PuzzleTrigger1: top 3, middle 1, bottom 2): the top ring turned on twice, the middle twice;
        // south through it to the exit lift (Trigger40 on its plate raises Mover23 528 uu to the upper floor)
        "|@goto -35,-2550|-35,-2550 r=10|@cast t=spellTrigger2 tries=1 skip=none|@wait 150|@cast t=spellTrigger2 tries=1 skip=none|@wait 150" +
        "|@cast t=spellTrigger4 tries=1 skip=none|@wait 150|@cast t=spellTrigger4 tries=1 skip=none|@wait 210" +
        "|@goto -20,-3140|-20,-3140 r=12;-10,-3260 r=10;0,-3400 r=12;150,-3400 r=10;256,-3392 r=6|@wait 400" +
        // the upper floor: north past the snail room into the north room (the backtrack blockers Mover36/39 close
        // behind); off its south-east corner onto the ledge pit's −320 slab, a running jump east down onto the −700 slab
        "|420,-3380 r=12;530,-3100 r=15;545,-2700 r=15;545,-2560 r=15;545,-2400 r=15;545,-2260 r=15;700,-2050 r=15;1300,-2050 r=15;1500,-2150 r=12;1510,-2300 r=12;1500,-2450 r=8" +
        "|1500,-2450 r=8;1560,-2450 r=8 j;1945,-2450 r=10|@wait 30" +
        // up the east wall's slabs (−770, −670, −540, −420, −300, −180: jumps, each mounted) onto the east room's floor
        "|1968,-2470 r=6;1968,-2376 r=4 j;1968,-2060 r=10|@wait 30|1968,-2000 r=8;1968,-1985 r=6 j;1968,-1760 r=10|@wait 30" +
        "|1968,-1690 r=8;1968,-1660 r=6 j;1968,-1560 r=10|@wait 30|1968,-1590 r=8;1968,-1612 r=6 j;1968,-1760 r=6|@wait 30" +
        "|1968,-1747 r=4;1968,-1770 r=6 j;1968,-1890 r=6|@wait 40|1968,-1875 r=4;1968,-1898 r=6 j;1968,-2010 r=6|@wait 30" +
        "|1950,-2040 r=6|@wait 10|1985,-2040 r=30 j;2080,-2040 r=10" +
        // the east room's crab knocked onto Mover70 (Trigger21, TT_ClassProximity firecrabSmall): the stairs (Mover25)
        // drop and the gate bars (Mover71/72) open; out through the gate, west along the hall, up the ramp and the
        // stairs: star 8 (ChallengeStar6)
        "|2120,-1900 r=10|@push t=firecrabSmall8 to=2176,-1616 done=key:Mover25:1 dist=150 tries=30|@wait 300" +
        "|2240,-2300 r=12;2240,-2700 r=12;2200,-2900 r=12;1500,-2900 r=15;1030,-2880 r=12;1024,-2600 r=12;1024,-2420 r=12;1200,-2400 r=10;1420,-2400 r=8;1450,-2400 r=6 j;1560,-2400 r=10;1980,-2400 r=10;2050,-2404 r=10|@wait 60" +
        // over the mezzanine and down the column into the cage room (Trigger30 drops the cage); each crab knocked onto
        // its plate counts Counter2 down; at 0 the cage opens: star 9 (ChallengeStar11) south of it
        "|2080,-2100 r=12;2272,-1900 r=12;2272,-1500 r=12;2000,-1300 r=12;1950,-1000 r=12;1950,-700 r=12|@wait 200" +
        "|@push t=firecrabSmall23 to=1360,-672 done=count:Counter2:1 dist=150 tries=40|@wait 100|@push t=firecrabSmall14 to=2544,-672 done=count:Counter2:0 dist=150 tries=40|@wait 300" +
        "|1960,-500 r=12;1957,-320 r=10|@wait 30" +
        // east into the crab bucket room: four crabs knocked into the central pit (Trigger5 → RoundRobin0) lower the
        // final star's platform (ElevatorMover3) key by key to the top ring's height; the walks keep out of the pit
        "|1957,-100 r=12;2400,-32 r=15;2900,-32 r=15;3100,-32 r=12" +
        "|@push t=firecrabSmall3 to=3504,-32 done=key:ElevatorMover3:1 dist=90 tries=30|@wait 100|3517,300 r=15;3300,250 r=15" +
        "|3250,-250 r=15;3584,-420 r=12;3700,-330 r=12|@push t=firecrabSmall19 to=3504,-32 done=key:ElevatorMover3:2 dist=90 tries=30 box=3660,-420,3900,100|@wait 100" +
        "|3800,-100 r=15;3820,200 r=15;3700,400 r=15|@push t=firecrabSmall20 to=3504,-32 done=key:ElevatorMover3:3 dist=90 tries=30 box=3150,100,3700,470|@wait 100" +
        "|3300,380 r=15;3150,250 r=15;3060,-100 r=15|@push t=firecrabSmall18 to=3504,-32 done=key:ElevatorMover3:4 dist=90 tries=30 box=2980,-400,3400,100|@wait 100" +
        // crab 4 knocked off the spiral ramp
        "|3550,-420 r=15;3700,-380 r=15|@push t=firecrabSmall4 to=3504,-32 done=below:firecrabSmall4:400 dist=90 tries=20 box=3650,-450,3950,450|@wait 60" +
        // down into the pit: Alohomora (harry's default spell book) on its spell trigger opens the escape door (Mover14);
        // the passage under the ring, the z 0 room, up the ramp and the corridor: Trigger25 opens the last door (Mover12),
        // star 10 (ChallengeStar1) in front of it, through it back onto the ring
        "|3460,-140 r=40|@wait 30|3505,-145 r=40|@cast t=spellTrigger11 tries=4 skip=none done=key:Mover14:1" +
        "|3504,-200 r=8;3504,-300 r=10;3504,-500 r=10;3504,-700 r=10;3536,-1056 r=12;3552,-1200 r=12;3552,-1424 r=12;3440,-1450 r=12" +
        ";3440,-1150 r=12;3440,-950 r=12;3490,-850 r=10;3505,-783 r=10;3505,-707 r=10|@wait 60|3504,-600 r=10;3504,-420 r=12" +
        // up the spiral's first loop again to where crab 4 was knocked off
        "|3584,-420 r=15;3700,-330 r=15;3800,-100 r=15;3820,200 r=15;3700,400 r=15;3300,380 r=15;3150,250 r=15;3060,-100 r=15;3250,-300 r=15;3550,-420 r=15;3700,-380 r=15" +
        // the spiral ramp: at each gap the player waits until its push bar (LoopMover0–4, started
        // by Trigger43–47 as he nears it) has swept out of the way, then jumps the gap; from the top ring a jump onto the
        // platform: the final star
        "|3800,-300 r=15;3820,0 r=15;3800,250 r=15;3700,400 r=15;3500,420 r=15;3300,380 r=15;3150,250 r=15;3240,100 r=10;3240,20 r=8" +
        "|@waitfor LoopMover0 x<2900|3240,0 r=6 j;3240,-200 r=10;3300,-380 r=15;3430,-440 r=12" +
        "|3440,-320 r=10;3470,-310 r=6|@waitfor LoopMover1 y<-640|3490,-305 r=6 j;3680,-300 r=10;3800,-100 r=15" +
        "|3775,-100 r=8;3775,-70 r=6|@waitfor LoopMover2 x>4100|3775,-55 r=6 j;3755,130 r=10;3700,300 r=15" +
        "|3640,240 r=10;3610,240 r=6|@waitfor LoopMover3 y>600|3530,238 r=8 j;3390,215 r=10;3300,200 r=12;3150,120 r=12" +
        "|3255,60 r=8;3258,20 r=6|@waitfor LoopMover4 x<2900|3262,-15 r=6 j;3295,-175 r=10;3400,-300 r=12;3504,-305 r=8;3504,-280 r=6 j;3504,-40 r=10|@wait 60";

    /// <summary>The course route of <see cref="CourseByInput"/> (CoursePlayer steps).</summary>
    internal const string CourseRoute =
        // the gallery hall and the corridor to the fall-away room (walked)
        "-512,2992;-320,3152;-16,3296;416,3088;576,2896;656,2688;656,2400;528,2144;32,1600;0,1312;0,912" +
        // the crabs from the middle island (the floor drops under the rest of the room)
        "|@cast at=0,740 t=firecrabSmall0,firecrabSmall3 done=gone tries=12 hold=25 wait=35|@cast at=0,630 t=firecrabSmall2,firecrabSmall1 done=Counter0 tries=12 hold=25 wait=35" +
        // over the returned bridge to the first card, Alohomora on the padlock, through the door to the tower's pier
        "|0,-200;0,-470 r=10|@cast at=0,-520 t=Padlock1 done=key:Mover15:1 skip=none|0,-700" +
        // the tower: the pier trigger starts the four turning spiral platforms; Harry keeps his place on each (A up, then
        // D where they meet, a running jump to B, then C where they meet) to C's top, crosses to the north walkway and the
        // pillar's top (card 2), cuts both drawbridge ropes and walks over the bridge through door2
        "|@nodamage|0,-930 r=12|@ride m=LoopMover0 at=80,-1020 ticks=215|@ride m=LoopMover1 at=323,-1318 ticks=222|@ride m=LoopMover3 at=-10,-1600 ticks=215 jump=18" +
        "|@ride m=LoopMover1 at=-245,-1300 ticks=230|-115,-1015 r=15;-10,-1010 r=15;0,-1150 r=15;0,-1264 r=10" +
        "|@cast t=DiffindoRope0,DiffindoRope1 done=Counter1 skip=none|@wait 90|0,-1500;-30,-1800;-60,-1950;-50,-2080 r=20" +
        // two Diffindo webs, the risers room: up the left ledge (its row triggers raise the riser with card 3 to the top),
        // a running jump onto the riser (its top trigger lowers it again)
        "|@cast at=0,-2115 t=DiffindoWeb9 done=gone skip=none tries=4|300,-2125|@cast at=330,-2125 t=DiffindoWeb8 done=gone skip=none tries=4" +
        "|560,-2130;640,-2160;640,-2290|500,-2420;330,-2520;330,-2620;330,-2760;330,-2880;330,-2990 r=20|310,-3005 r=12;410,-3006 r=8 j;650,-3008 r=15" +
        // Port1 (Diffindo on its rope), the secret door (Alohomora on the spell trigger), the wheel rope, up on the wheel
        // platform, Lumos on the gargoyle and past the Lumos trigger (the hidden bridge), card 4
        "|@wait 200|@goto 1150,-3250|@cast t=DiffindoRope4 tries=3 skip=stateHitByDiffindo|@wait 60|1265,-3700 r=20;1265,-3763 r=15" +
        "|@cast t=spellTrigger0 tries=3 done=key:Mover11:1 skip=none hold=30 wait=30|@wait 40|@goto 1720,-4000|@cast t=DiffindoRope2 tries=3 skip=stateHitByDiffindo" +
        "|@ride m=LoopMover4 at=1728,-4096 untilz=2060 ticks=600|@goto 1808,-4420,2093|@cast t=gargoyle3 tries=3 skip=Green hold=30 wait=30|@goto 1050,-4224,2093|@wait 60|@goto 541,-4224,2133" +
        // through port2 and the large crabs' corridor to card 5, Alohomora on padlock 0, west to padlock 3 and card 6
        "|@goto 150,-4224,2093|@goto -300,-4300,2222|@goto -250,-4420,2150|@cast t=firecrabLarge1 skip=DoFlip,stayFlipped tries=4 hold=25 wait=30|@cast t=firecrabLarge0 skip=DoFlip,stayFlipped tries=4 hold=25 wait=30|@goto -275,-5000,2150|@goto -125,-5529,2222" +
        "|@goto -350,-5500,2222|@cast t=Padlock0 tries=3 done=key:Mover12:1 skip=none|@wait 30|@goto -2600,-5600,2222" +
        "|@goto -2779,-5668,2222|@cast t=Padlock3 tries=3 done=key:Mover22:1 skip=none|@wait 30|@goto -2934,-5505,2222|-2934,-5505 r=4" +
        // card 6's room to the round hall (hp2ch6): south through door 3 (padlock 3 opened it) into the stair hall, up its
        // four blocks (2180 → 2240 → 2300 → 2370 → 2430, each a jump and a mount) to the corridor under which card 6
        // lies, north to door 4 (Alohomora on padlock 4) and the round hall
        "|@damage|-2780,-5660 r=10;-2740,-5700 r=8;-2740,-5860 r=8;-2675,-5860 r=12 j;-2635,-5860 r=12|-2635,-5880 r=8;-2635,-5925 r=10 j;-2635,-5985 r=10" +
        "|-2950,-5980 r=10;-2960,-5900 r=8;-2990,-5900 r=30 j;-3060,-5900 r=10|-3060,-5860 r=8;-3060,-5830 r=30 j;-3060,-5780 r=10|-3010,-5600 r=12;-3011,-5315 r=10" +
        "|@cast t=Padlock4 tries=3 done=key:Mover29:1 skip=none|@wait 60" +
        // Lumos on gargoyle0 from its alcove (the gargoyle is seen only from there): the hall's floor drops away and
        // Harry's wand is lit. A running jump from the alcove's rim toward the sparkles over the shaft: within 512 uu of
        // the Lumos trigger (LumosTrigger1, mid-shaft at 2088) the spiral steps rise (SpiralLumos) and catch him. Down
        // the steps (W 2336, N 2208, E 2080), across to the east ledge and card 7; off the ledge into the pit (416 uu, no
        // fall damage), west onto its ring (1729) and up into the lower passage under the alcove (1825)
        "|-3000,-5150 r=12;-3100,-4900 r=12;-3300,-4730 r=12;-3600,-4730 r=12;-3722,-4905 r=10|@cast t=gargoyle0 tries=3 skip=Green hold=30 wait=30|@wait 30" +
        "|-3600,-4737 r=8;-3520,-4737 r=8;-3400,-4737 r=30 j;-3120,-4737 r=20|@wait 20" +
        "|-3150,-4760 r=10;-3090,-4680 r=20 j;-3008,-4440 r=15|@wait 10|-3030,-4400 r=10;-2975,-4520 r=20 j;-2896,-4736 r=15|@wait 10" +
        "|-2915,-4736 r=10;-2830,-4736 r=20 j;-2600,-4736 r=15;-2538,-4733 r=8|-2700,-4880 r=15;-3200,-4860 r=12;-3310,-4850 r=12|-3360,-4850 r=10 j;-3460,-4800 r=15" +
        // the rope door (hp2ch6): Diffindo on its rope (DiffindoRope5, Ropedoor1) opens it; down the ramp north to the
        // grid steps hall's floor (Trigger76 closes it behind)
        "|-3680,-4737 r=12|@cast t=DiffindoRope5 tries=3 skip=stateHitByDiffindo|@wait 40|-3725,-4650 r=12;-3725,-4560 r=12;-3725,-4300 r=12;-3871,-4094 r=12;-3950,-4250 r=10" +
        // the grid steps by input: Flipendo pushes each step's block onto its trigger
        // (the next steps rise), Harry climbs the block and jumps to the next step; the last block is pushed against the
        // balcony and climbed to card 8
        "|@nodamage|-4208,-4250 r=12|@cast t=GridMover7 tries=2 skip=none done=key:Mover37:1 hold=30 wait=30|@wait 30|-4120,-3895 r=12;-4210,-3895 r=12;-4255,-3895 r=8 j;-4370,-3895 r=12" +
        "|-4370,-4250 r=12|@cast t=GridMover8 tries=2 skip=none done=key:Mover39:1 hold=30 wait=30|@wait 30|-4290,-3895 r=12;-4355,-3895 r=12;-4400,-3895 r=8 j;-4515,-3895 r=12" +
        "|-4515,-4250 r=12|@cast t=GridMover9 tries=2 skip=none done=key:Mover41:1 hold=30 wait=30|@wait 30|-4435,-3895 r=12;-4500,-3895 r=12;-4545,-3895 r=8 j;-4660,-3895 r=12|@wait 60" +
        "|-4663,-3930 r=10|@cast t=GridMover10 tries=1 skip=none hold=30 wait=30|@wait 30|-4663,-4150 r=12;-4663,-4280 r=12;-4800,-4285 r=12;-4780,-4237 r=8" +
        // hall 3 (Diffindo on its rope: the wheel, the doors, the pad's platform slides out, the pad can be enabled),
        // Spongify on the pad and a running jump onto it — it throws Harry to card 9; Alohomora on padlock 5
        "|@damage|@goto -5300,-4350,2410|@cast t=DiffindoRope3 tries=3 skip=stateHitByDiffindo|@wait 80|-5246,-4330 r=12|@cast t=SpongifyPad3 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30" +
        "|-5246,-4400 r=12;-5246,-4285 r=8 j;-5246,-4092 r=10|@wait 30|-5256,-1824 r=6|-5221,-1756 r=10|@cast t=Padlock5 tries=3 done=key:Mover35:1 skip=none|@wait 30" +
        // card 9's room to the vats room (hp2ch6): through door 5 (padlock 5), west up the ramp and north (walked). The
        // vats by input: Flipendo pushes each vat's block north row by row, and its elevator (E3 GridMover6, E2 GridMover5,
        // E1 GridMover4) rises one key (64 uu) per row. E1 and E3 to key 3, E2 to key 1: the floor → E2 (a jump) → E1
        // (a jump and a mount, 128) → the west ledge and card 10; then back over E1 down to E2 and up E3 (128) onto the
        // east landing (96), whose stairs (y −150) rise west to the final hall
        "|@goto -5900,-1250,2255" +
        "|-5744,-1220 r=10|@cast t=GridMover6 tries=4 skip=none hold=30 wait=20 done=key:ElevatorMover5:1|@cast t=GridMover6 tries=4 skip=none hold=30 wait=20 done=key:ElevatorMover5:2|@cast t=GridMover6 tries=4 skip=none hold=30 wait=20 done=key:ElevatorMover5:3" +
        "|-5888,-1220 r=10|@cast t=GridMover5 tries=4 skip=none hold=30 wait=20 done=key:ElevatorMover6:1|-6032,-1220 r=10|@cast t=GridMover4 tries=4 skip=none hold=30 wait=20 done=key:ElevatorMover7:1|@cast t=GridMover4 tries=4 skip=none hold=30 wait=20 done=key:ElevatorMover7:2|@cast t=GridMover4 tries=4 skip=none hold=30 wait=20 done=key:ElevatorMover7:3" +
        "|@goto -5888,-520|-5888,-500 r=12;-5888,-450 r=20 j;-5888,-384 r=12|-5935,-384 r=10 j;-6016,-384 r=12" +
        "|-6060,-384 r=10 j;-6150,-395 r=12;-6270,-400 r=10;-6263,-515 r=8|-6270,-400 r=10;-6100,-390 r=10|-6040,-384 r=12;-5888,-384 r=12" +
        "|-5930,-384 r=8;-5850,-384 r=8 j;-5760,-384 r=12|-5780,-384 r=8;-5720,-384 r=8 j;-5650,-384 r=12" +
        "|-5590,-380 r=12;-5590,-200 r=12;-5700,-150 r=12;-6050,-150 r=12;-6350,-150 r=12;-6450,-125 r=10" +
        // the final hall by input: Diffindo on the wheel's rope, the Spongify climb (enable each pad, jump onto it: it
        // throws Harry to the next), card 11, the exit trigger opens the door, the end trigger
        "|@cast t=DiffindoRope6 tries=3 skip=stateHitByDiffindo|@wait 80|-6600,-225 r=15|@cast t=SpongifyPad4 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30" +
        "|-6450,-225 r=10;-6518,-225 r=8 j;-6708,-224 r=10|@wait 40|-6704,308 r=8|@cast t=SpongifyPad8 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30|-6704,308 r=40 j;-6704,310 r=30|@wait 40" +
        "|-6704,1168 r=8|@cast t=SpongifyPad9 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30|-6704,1168 r=40 j;-6704,1170 r=30|@wait 40" +
        "|-6704,2033 r=8|@cast t=SpongifyPad10 tries=3 skip=stateEnabled,stateGoingToEnabled hold=30 wait=30|-6704,2033 r=40 j;-6704,2035 r=30|@wait 40" +
"|-6702,2879 r=8;-6701,2950 r=20|@wait 60|-6699,3213 r=20|@wait 30";

    /// <summary>The labelled shortcuts (teleports) the last <see cref="PlayCourse"/> used.</summary>
    internal static List<string> LastShortcuts = new();

    /// <summary>Plays Ch6WizardCard (GState170 from the Grand Staircase) with <paramref name="route"/>; the story's spells
    /// (<see cref="StorySpells"/>); a log of the course changes to the test output.</summary>
    internal static H22FlowTests.Run PlayCourse(ITestOutputHelper o, string route, int frames, bool damage, Dictionary<string, object> travel = null, Action<H22FlowTests.Run, int> each = null, string map = "Ch6WizardCard", Type[] spells = null)
    {
        var pilot = new CoursePlayer(route);
        spells ??= StorySpells;
        var din = new DeviceInput();
        var last = new Dictionary<string, string>();
        Unported.Reset();
        var r = H24TransitionTests.Leg(map, travel ?? From("GSTATE170", "Grandstaircase_hub"), 0, frames, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            each?.Invoke(run, f);
            foreach (var (k, v) in CourseState(run.World, h))
            {
                if (k.StartsWith("spell") || k.StartsWith("Fireball") || k.StartsWith("Ectoplasma") || k.StartsWith("LoopMover")) continue;
                if (last.TryGetValue(k, out var old) && old == v) continue;
                if (old != null) o?.WriteLine($"{f}: {k} {old} -> {v}");
                last[k] = v;
            }
        }, f => new List<DeviceInput> { din }, (run, f) =>
        {
            din = new DeviceInput();
            var h = (harry)run.Host.PawnOf(0);
            if (f == 1) { if (!damage) h.bFraserMode = true; foreach (var sp in spells) h.AddToSpellBook(sp); }
            if (h.CutNotifyActor != null && f % 8 == 0) { din.Buttons = DeviceButtons.SkipCutScene; din.Pressed = DeviceButtons.SkipCutScene; }
            pilot.Think(run.World, h, f, ref din);
            // the shortcut part (labelled, not play) runs without damage: standing still where a teleport put him, Harry is
            // a sitting target for the large crabs a player would dodge on the way
            if (pilot.Shortcuts.Count > 0) h.bFraserMode = true;
        });
        LastShortcuts = pilot.Shortcuts;
        foreach (var s in pilot.Shortcuts) o?.WriteLine("shortcut " + s);
        foreach (var l in pilot.Log.Where(l => l.Contains("stuck") || l.Contains("no stand") || l.Contains("step done"))) o?.WriteLine("player " + l);
        o?.WriteLine($"steps done {pilot.Done} ({pilot.Index}); unported: {string.Join(", ", Unported.Calls().Select(kv => kv.Key))}");
        return r;
    }

    /// <summary>Diagnostics (env H214_MAP=Map@GSTATE@Prev[@frames]): every actor of the map after the arrival â€” class,
    /// place, tag/event, state â€” to work\hp2extras\layout_Map.txt.</summary>
    [SkippableFact]
    public void DiagLayout()
    {
        var spec = Environment.GetEnvironmentVariable("H214_MAP");
        Skip.If(string.IsNullOrEmpty(spec), "H214_MAP not set");
        var p = spec.Split('@');
        int frames = p.Length > 3 ? int.Parse(p[3]) : 2;
        var r = H24TransitionTests.Leg(p[0], From(p[1], p[2]), 0, frames, null);
        var h = (harry)r.Host.PawnOf(0);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"== {spec}: harry {h.Location} yaw {h.Rotation.Yaw} state {h.GetStateName()} travel {r.Travel}");
        foreach (var a in r.World.Actors.Where(a => a != null && !a.bDeleteMe && (a is not Brush || a is Mover) && a.GetType().Name != "Light"))
            sb.AppendLine($"  {a.ObjectName,-30} {a.GetType().Name,-26} {a.Location} r {a.CollisionRadius:0} h {a.CollisionHeight:0} tag {a.Tag} ev {a.Event} hid {a.bHidden} st {a.GetStateName()}");
        // H214_DUMP=name1,name2: every field of those actors that differs from a fresh instance of its class
        DumpActors(r.World, Environment.GetEnvironmentVariable("H214_DUMP"), sb);
        var dir = OutDir;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"layout_{p[0]}.txt"), sb.ToString());
    }

    /// <summary>Diagnostics (env H214_NAV=Map@GSTATE@Prev@x,y,z@x,y,z[@...]): the level designers' path network (the
    /// map's ReachSpecs between NavigationPoints, as built in the editor) searched breadth-first from the point nearest
    /// the first place to the point nearest each next place; the nodes on the way (name, place, reach flags) to
    /// work\hp2extras\H214_OUT (nav.txt). A plan for a route, not a route.</summary>
    [SkippableFact]
    public void DiagNav()
    {
        var spec = Environment.GetEnvironmentVariable("H214_NAV");
        Skip.If(string.IsNullOrEmpty(spec), "H214_NAV not set");
        var game = TestData.RequireHP2();
        var p = spec.Split('@');
        var map = Unreal.Formats.Levels.LevelMap.Load(game.Packages, p[0]);
        var r = H24TransitionTests.Leg(p[0], From(p[1], p[2]), 0, 2, null);
        var pkg = map.Package;
        string NameOf(int o) => o > 0 && o <= pkg.Exports.Count ? pkg.Exports[o - 1].Name : null;
        var edges = new Dictionary<string, List<(string to, int flags, int dist)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var rs in map.Level.ReachSpecs ?? Array.Empty<Unreal.Formats.Levels.ReachSpec>())
        {
            var a = NameOf(rs.Start); var b = NameOf(rs.End);
            if (a == null || b == null) continue;
            if (!edges.TryGetValue(a, out var l)) edges[a] = l = new();
            l.Add((b, rs.ReachFlags, rs.Distance));
        }
        var nodes = r.World.Actors.Where(a => a is NavigationPoint && (Environment.GetEnvironmentVariable("H214_NAVCLASS") is not string nc || a.GetType().Name == nc) && !a.bDeleteMe && edges.ContainsKey(a.ObjectName.ToString())).ToList();
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        Vector V(string s) { var c = s.Split(',').Select(x => float.Parse(x, ci)).ToArray(); return new Vector(c[0], c[1], c[2]); }
        Actor Near(Vector v) => nodes.OrderBy(n => (n.Location - v).Size()).First();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{map.Level.ReachSpecs?.Length ?? 0} reach specs, {nodes.Count} connected points");
        var from = Near(V(p[3]));
        for (int k = 4; k < p.Length; k++)
        {
            var to = Near(V(p[k]));
            var prev = new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase) { [from.ObjectName.ToString()] = (null, 0) };
            var q = new Queue<string>(); q.Enqueue(from.ObjectName.ToString());
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                if (string.Equals(c, to.ObjectName.ToString(), StringComparison.OrdinalIgnoreCase)) break;
                if (!edges.TryGetValue(c, out var l)) continue;
                foreach (var (n, fl, _) in l) if (!prev.ContainsKey(n)) { prev[n] = (c, fl); q.Enqueue(n); }
            }
            sb.AppendLine($"== {from.ObjectName} {from.Location} -> {to.ObjectName} {to.Location} (reached {prev.Count} points)");
            if (!prev.ContainsKey(to.ObjectName.ToString())) { sb.AppendLine("  no path"); from = to; continue; }
            var path = new List<(string, int)>();
            for (var c = to.ObjectName.ToString(); c != null; c = prev[c].Item1) path.Add((c, prev[c].Item2));
            path.Reverse();
            foreach (var (n, fl) in path)
            {
                var a = r.World.FindActor(n);
                sb.AppendLine(FormattableString.Invariant($"  {n,-22} ({a.Location.X:0},{a.Location.Y:0},{a.Location.Z:0}) {a.GetType().Name} flags {fl}"));
            }
            from = to;
        }
        File.WriteAllText(OutFile("nav.txt"), sb.ToString());
    }

    /// <summary>Every field of the named actors (comma list) that differs from a fresh instance of its class.</summary>
    static void DumpActors(World w, string names, System.Text.StringBuilder sb)
    {
        foreach (var name in (names ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var a = w.FindActor(name);
            if (a == null) { sb.AppendLine($"## {name}: not found"); continue; }
            sb.AppendLine($"## {name} {a.GetType().FullName} state {a.GetStateName()}");
            // a brush's model in the world now: bounding box of its points
            if (a is Brush br && a.BrushModel?.Points is { Length: > 0 } pts)
            {
                var c = br.ToWorld();
                var wp = pts.Select(p => HP.Sim.CoordsOps.TransformPointBy(p, c)).ToList();
                sb.AppendLine(FormattableString.Invariant($"   (brush box) x {wp.Min(p => p.X):0}..{wp.Max(p => p.X):0} y {wp.Min(p => p.Y):0}..{wp.Max(p => p.Y):0} z {wp.Min(p => p.Z):0}..{wp.Max(p => p.Z):0} ({pts.Length} points)"));
                if (Environment.GetEnvironmentVariable("H214_POINTS") == name)
                    sb.AppendLine("   points " + string.Join(" ", wp.Select(p => FormattableString.Invariant($"({p.X:0},{p.Y:0},{p.Z:0})"))));
            }
            object fresh = null;
            try { fresh = Activator.CreateInstance(a.GetType()); } catch { }
            foreach (var fi in a.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                object v = fi.GetValue(a), d = fresh != null ? fi.GetValue(fresh) : null;
                string s = v is Array arr ? string.Join(", ", arr.Cast<object>().Select(x => x?.ToString() ?? "")) : v?.ToString();
                string ds = d is Array darr ? string.Join(", ", darr.Cast<object>().Select(x => x?.ToString() ?? "")) : d?.ToString();
                if (s != ds && s != null && s.Length < 600) sb.AppendLine($"   {fi.Name} = {s}");
            }
        }
    }

    /// <summary>Diagnostics (env H214_GRID=x0,y0@x1,y1@step@zTop@zBottom[@near x,y,z,r]): Ch6's first floor heights (/10,
    /// '.' none) on a grid, traced down from zTop, world and movers; with "near" the actors within r of a point.</summary>
    [SkippableFact]
    public void DiagGrid()
    {
        var spec = Environment.GetEnvironmentVariable("H214_GRID");
        Skip.If(string.IsNullOrEmpty(spec), "H214_GRID not set");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var ms = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch6WizardCard@GSTATE170@Grandstaircase_hub").Split('@');
        var r = H24TransitionTests.Leg(ms[0], From(ms[1], ms[2]), 0, 40, null);
        File.WriteAllText(OutFile("grid.txt"), GridText(r.World, spec));
    }

    internal static string GridText(World w, string spec)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var p = spec.Split('@');
        var lv = w.Actors.First(x => x != null).XLevel;
        var sb = new System.Text.StringBuilder();
        float[] g0 = p[0].Split(',').Select(s => float.Parse(s, ci)).ToArray(), g1 = p[1].Split(',').Select(s => float.Parse(s, ci)).ToArray();
        float gs = float.Parse(p[2], ci), gt = float.Parse(p[3], ci), gb = float.Parse(p[4], ci);
        sb.Append("      ");
        for (float x = g0[0]; x <= g1[0]; x += gs) sb.Append(FormattableString.Invariant($"{x / 10,5:0}"));
        sb.AppendLine();
        for (float y = g1[1]; y >= g0[1]; y -= gs)
        {
            sb.Append(FormattableString.Invariant($"{y,6:0}"));
            for (float x = g0[0]; x <= g1[0]; x += gs)
            {
                // a trace that starts inside solid hits at once: step the start down until it is in the open (the floor
                // under a lower ceiling)
                HP.Sim.Collision.CheckResult hit = default;
                for (float st = gt; st > gb; st -= 8f)
                {
                    lv.SingleLineCheck(out hit, null, new Vector(x, y, gb), new Vector(x, y, st), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, Vector.Zero);
                    if (!(hit.Time < 1f) || hit.Location.Z < st - 1f) break;
                }
                sb.Append(hit.Time < 1f ? FormattableString.Invariant($"{hit.Location.Z / 10f,5:0}") : "    .");
            }
            sb.AppendLine();
        }
        if (p.Length > 5)
        {
            var n = p[5].Split(',').Select(s => float.Parse(s, ci)).ToArray();
            var at = new Vector(n[0], n[1], n[2]);
            foreach (var a in w.Actors.Where(a => a != null && !a.bDeleteMe && (a.Location - at).Size() < n[3]))
                sb.AppendLine($"near {a.ObjectName} {a.GetType().Name} {a.Location} r {a.CollisionRadius:0} h {a.CollisionHeight:0} col {a.bCollideActors}/{a.bBlockPlayers} tag {a.Tag} ev {a.Event} st {a.GetStateName()}");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Route helper for the walking test player (test tool, not the original): an A* search over floor cells of
    /// <paramref name="cell"/> uu found by downward traces (world and movers as they are now), from the floor under
    /// <paramref name="from"/> to the floor under <paramref name="to"/>. A cell is walkable when its centre and four points
    /// 18 uu around it have a floor within 30 uu of each other (Harry's radius 15) and no step to a neighbour is over 24 uu
    /// up (drops up to 60). The result is string-pulled (straight runs between visible cells) to waypoints.
    /// </summary>
    /// <summary>
    /// A floor point from which Harry sees <paramref name="a"/> (test tool for the labelled shortcuts): rings of 160â€“420 uu
    /// around it, floors from 60 uu above to 600 below its height, the first with room for Harry (four points 20 uu around
    /// at the same height, headroom) and a clear line from his eyes to the actor.
    /// </summary>
    internal static Vector? StandNear(World w, Actor a, float? towardDeg = null)
    {
        var lv = w.Actors.First(x => x != null).XLevel;
        var flags = HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers;
        float? FloorAt(float x, float y, float top)
        {
            lv.SingleLineCheck(out var hit, null, new Vector(x, y, top - 700f), new Vector(x, y, top), flags, new Vector(6f, 6f, 2f));
            return hit.Time < 1f && hit.Time > 0.001f && hit.Normal.Z > 0.7f ? hit.Location.Z : null;
        }
        foreach (float r in new[] { 100f, 160f, 220f, 280f, 340f, 420f })
            for (int k = 0; k < 24; k++) if (towardDeg == null || MathF.Abs(((k * 15f - towardDeg.Value) % 360f + 540f) % 360f - 180f) <= 45f)
            {
                float ang = k * MathF.PI / 12f, x = a.Location.X + r * MathF.Cos(ang), y = a.Location.Y + r * MathF.Sin(ang);
                foreach (float top in new[] { a.Location.Z + 60f, a.Location.Z - 150f, a.Location.Z - 350f })
                {
                    var f = FloorAt(x, y, top);
                    if (f == null) continue;
                    bool room = new[] { (20f, 0f), (-20f, 0f), (0f, 20f), (0f, -20f) }.All(d => FloorAt(x + d.Item1, y + d.Item2, f.Value + 60f) is float o && MathF.Abs(o - f.Value) < 12f);
                    if (!room) continue;
                    var eye = new Vector(x, y, f.Value + 70f);
                    lv.SingleLineCheck(out var los, null, a.Location, eye, flags, Vector.Zero);
                    if (los.Time < 1f && los.Actor != a) continue;
                    lv.SingleLineCheck(out var head, null, new Vector(x, y, f.Value + 90f), new Vector(x, y, f.Value + 2f), flags, new Vector(12f, 12f, 1f));
                    if (head.Time < 1f) continue;
                    return new Vector(x, y, f.Value);
                }
            }
        return null;
    }

    /// <summary>Where the diagnostics write (env H214_OUT under work, default hp2extras; parallel agents keep their own).</summary>
    internal static string OutDir
    {
        get
        {
            var o = Environment.GetEnvironmentVariable("H214_OUT");
            return TestData.Work(string.IsNullOrEmpty(o) || Path.HasExtension(o) ? "hp2extras" : o);
        }
    }

    /// <summary>A diagnostic's output file. H214_OUT is either a folder under work (hp2chalB use) or, with an
    /// extension, a file name under work\hp2extras (hp2chalA use).</summary>
    internal static string OutFile(string def)
    {
        var o = Environment.GetEnvironmentVariable("H214_OUT");
        Directory.CreateDirectory(OutDir);
        return Path.Combine(OutDir, !string.IsNullOrEmpty(o) && Path.HasExtension(o) ? o : def);
    }

    internal static List<string> PathDebug;

    /// <summary>The spells the story has taught by GState170 (Ch6 is entered from the Grand Staircase after the Spongify
    /// lesson): harry.PreBeginPlay adds Flipendo, Lumos and Alohomora, the lessons Rictusempra, Skurge, Diffindo and Spongify
    /// (as Hp2Simulation.StorySpellsFor for the later maps; test values, the story travel carries them).</summary>
    internal static readonly Type[] StorySpells = { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo), typeof(spellSpongify) };

    internal static List<Vector> FindPath(World w, Vector from, Vector to, float cell = 16f, int maxNodes = 300000)
    {
        var lv = w.Actors.First(x => x != null).XLevel;
        var cache = new Dictionary<(int, int, int), float>();
        float Floor(float x, float y, float zRef)
        {
            var key = ((int)MathF.Round(x), (int)MathF.Round(y), (int)MathF.Floor(zRef / 8f));
            if (cache.TryGetValue(key, out var z)) return z;
            lv.SingleLineCheck(out var hit, null, new Vector(x, y, zRef - 200f), new Vector(x, y, zRef + 70f), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, new Vector(6f, 6f, 2f));
            z = hit.Time < 1f && hit.Time > 0.001f && hit.Normal.Z > 0.7f ? hit.Location.Z : float.NaN;
            cache[key] = z;
            return z;
        }
        float Walk(float x, float y, float zRef)
        {
            float c = Floor(x, y, zRef);
            if (float.IsNaN(c)) return float.NaN;
            foreach (var (dx, dy) in new[] { (18f, 0f), (-18f, 0f), (0f, 18f), (0f, -18f) })
            {
                float o = Floor(x + dx, y + dy, c);
                if (float.IsNaN(o) || MathF.Abs(o - c) > 40f) return float.NaN;
            }
            return c;
        }
        int Ix(float v) => (int)MathF.Round(v / cell);
        float startZ = Floor(from.X, from.Y, from.Z - 30f), goalZ = Floor(to.X, to.Y, to.Z == 0f ? from.Z - 30f : to.Z);
        if (float.IsNaN(startZ)) throw new InvalidOperationException($"no floor under the start {from}");
        var start = (Ix(from.X), Ix(from.Y));
        var goal = (Ix(to.X), Ix(to.Y));
        var open = new PriorityQueue<(int x, int y), float>();
        var g = new Dictionary<(int, int), float> { [start] = 0f };
        var zOf = new Dictionary<(int, int), float> { [start] = startZ };
        var prev = new Dictionary<(int, int), (int, int)>();
        float H((int x, int y) a) => MathF.Sqrt((a.x - goal.Item1) * (a.x - goal.Item1) + (a.y - goal.Item2) * (a.y - goal.Item2));
        open.Enqueue(start, H(start));
        var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };
        int n = 0;
        (int, int)? found = null;
        while (open.Count > 0 && n++ < maxNodes)
        {
            var cur = open.Dequeue();
            if (cur == goal || (Math.Abs(cur.x - goal.Item1) <= 2 && Math.Abs(cur.y - goal.Item2) <= 2 && (float.IsNaN(goalZ) || MathF.Abs(zOf[cur] - goalZ) < 60f))) { found = cur; break; }
            float cz = zOf[cur];
            foreach (var (dx, dy) in dirs)
            {
                var nb = (cur.x + dx, cur.y + dy);
                float nz = Walk(nb.Item1 * cell, nb.Item2 * cell, cz);
                if (PathDebug != null && n < 40) PathDebug.Add(FormattableString.Invariant($"{cur} z {cz:0.0} -> {nb}: {nz:0.0} [{string.Join(" ", new[] { (0f, 0f), (18f, 0f), (-18f, 0f), (0f, 18f), (0f, -18f) }.Select(d => Floor(nb.Item1 * cell + d.Item1, nb.Item2 * cell + d.Item2, cz).ToString("0.0")))}]"));
                if (float.IsNaN(nz) || nz - cz > 34f || cz - nz > 60f) continue;
                if (dx != 0 && dy != 0 && (float.IsNaN(Walk((cur.x + dx) * cell, cur.y * cell, cz)) || float.IsNaN(Walk(cur.x * cell, (cur.y + dy) * cell, cz)))) continue;
                float ng = g[cur] + ((dx != 0 && dy != 0) ? 1.414f : 1f);
                if (g.TryGetValue(nb, out var old) && old <= ng) continue;
                g[nb] = ng; zOf[nb] = nz; prev[nb] = cur;
                open.Enqueue(nb, ng + H(nb));
            }
        }
        if (found == null)
        {
            if (PathDebug != null && g.Count > 0)
            {
                var best = g.Keys.OrderBy(k => H(k)).First();
                PathDebug.Insert(0, FormattableString.Invariant($"explored {g.Count} cells ({n} expanded); closest ({best.Item1 * cell:0},{best.Item2 * cell:0},{zOf[best]:0})"));
            }
            return null;
        }
        var cells = new List<(int x, int y)>();
        for (var c = found.Value; ; c = prev[c]) { cells.Add(c); if (c == start) break; }
        cells.Reverse();
        // string pulling: from each kept cell, the farthest later cell whose straight line stays on walkable cells
        bool Clear((int x, int y) a, (int x, int y) b)
        {
            int steps = Math.Max(Math.Abs(b.x - a.x), Math.Abs(b.y - a.y)) * 2;
            float z = zOf[a];
            for (int i = 1; i <= steps; i++)
            {
                float x = (a.x + (b.x - a.x) * (float)i / steps) * cell, y = (a.y + (b.y - a.y) * (float)i / steps) * cell;
                float nz = Walk(x, y, z);
                if (float.IsNaN(nz) || nz - z > 34f || z - nz > 60f) return false;
                z = nz;
            }
            return true;
        }
        var res = new List<Vector>();
        int k = 0;
        while (k < cells.Count - 1)
        {
            int best = k + 1;
            for (int j = cells.Count - 1; j > k + 1; j--) if (Clear(cells[k], cells[j])) { best = j; break; }
            k = best;
            res.Add(new Vector(cells[k].x * cell, cells[k].y * cell, zOf[cells[k]]));
        }
        return res;
    }

    /// <summary>Diagnostics (env H214_PATH=x0,y0,z0@x1,y1[,z1][@...more points]): <see cref="FindPath"/> on Ch6 after the
    /// arrival, printed as a route string for H214_ROUTE.</summary>
    [SkippableFact]
    public void DiagPath()
    {
        var spec = Environment.GetEnvironmentVariable("H214_PATH");
        Skip.If(string.IsNullOrEmpty(spec), "H214_PATH not set");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var pts = spec.Split('@').Select(p => p.Split(',').Select(s => float.Parse(s, ci)).ToArray()).Select(c => new Vector(c[0], c[1], c.Length > 2 ? c[2] : 0f)).ToList();
        var ms = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch6WizardCard@GSTATE170@Grandstaircase_hub").Split('@');
        var r = H24TransitionTests.Leg(ms[0], From(ms[1], ms[2]), 0, 40, null);
        var sb = new System.Text.StringBuilder();
        var all = new List<string>();
        var at = pts[0];
        for (int i = 1; i < pts.Count; i++)
        {
            PathDebug = new List<string>();
            var p = FindPath(r.World, at, pts[i]);
            if (p == null)
            {
                sb.AppendLine($"no path {at} -> {pts[i]}");
                foreach (var l in PathDebug) sb.AppendLine("  " + l);
                var lv = r.World.Actors.First(x => x != null).XLevel;
                for (int k = 0; k <= 20; k++)
                {
                    var q = at + (pts[i] - at) * (k / 20f);
                    var probes = new[] { (0f, 0f), (18f, 0f), (-18f, 0f), (0f, 18f), (0f, -18f) }.Select(d =>
                    {
                        lv.SingleLineCheck(out var hit, null, new Vector(q.X + d.Item1, q.Y + d.Item2, at.Z - 242f), new Vector(q.X + d.Item1, q.Y + d.Item2, at.Z + 28f), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, Vector.Zero);
                        return FormattableString.Invariant($"{hit.Time:0.000}/{hit.Location.Z:0}/{hit.Normal.Z:0.00}");
                    });
                    sb.AppendLine(FormattableString.Invariant($"  ({q.X:0},{q.Y:0}): {string.Join(" ", probes)}"));
                }
                break;
            }
            all.AddRange(p.Select(v => FormattableString.Invariant($"{v.X:0},{v.Y:0}")));
            at = p.Count > 0 ? p[^1] + new Vector(0, 0, 42) : at;
        }
        sb.AppendLine(string.Join(";", all));
        File.WriteAllText(Path.Combine(OutDir, "path.txt"), sb.ToString());
    }

    /// <summary>
    /// A waypoint list as text: "x,y[,z] [r=R] [j] [c=N] [t=Target] [w=N] [s] [n=name]" joined by ';' (j: running jump at it,
    /// c: cast N ticks on reaching it, t: the cast's target actor, w: wait N ticks, s: strafe steering).
    /// </summary>
    internal static List<Hp2Autopilot.Waypoint> ParseRoute(string text)
    {
        var l = new List<Hp2Autopilot.Waypoint>();
        if (string.IsNullOrWhiteSpace(text)) return l;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var tok = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var c = tok[0].Split(',').Select(s => float.Parse(s, ci)).ToArray();
            var wp = new Hp2Autopilot.Waypoint { At = new Vector(c[0], c[1], c.Length > 2 ? c[2] : 0f), Radius = 40f };
            foreach (var t in tok.Skip(1))
            {
                if (t == "j") wp.Jump = true;
                else if (t == "s") wp.UseStrafe = true;
                else if (t.StartsWith("r=")) wp.Radius = float.Parse(t[2..], ci);
                else if (t.StartsWith("c=")) wp.Cast = int.Parse(t[2..]);
                else if (t.StartsWith("t=")) wp.CastTarget = t[2..];
                else if (t.StartsWith("w=")) wp.WaitAfter = int.Parse(t[2..]);
                else if (t.StartsWith("n=")) wp.Name = t[2..];
            }
            l.Add(wp);
        }
        return l;
    }

    /// <summary>Card / course state worth logging when it changes: gold cards, the timer, movers, crabs, pads, locks.</summary>
    internal static IEnumerable<(string k, string v)> CourseState(World w, harry h)
    {
        var gold = h.managerStatus?.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemGoldCards));
        yield return ("gold", gold?.nCount.ToString() ?? "-");
        yield return ("health", h.GetHealthCount().ToString());
        var stars = h.managerStatus?.GetStatusGroup(typeof(StatusGroupStars))?.GetStatusItem(typeof(StatusItemStars));
        if (stars != null) yield return ("stars", $"{stars.nCount}/{stars.nMaxCount}");
        foreach (var a in w.Actors)
        {
            if (a == null) continue;
            string n = a.ObjectName.ToString();
            switch (a)
            {
                case ChallengeScoreManager cm: yield return (n, $"{cm.GetStateName()} score {cm.nCurrScore / 100 * 100} high {cm.nHighScore} award {cm.nAwardGryffPoints}"); break;
                case ChallengeStar cs: yield return (n, cs.bDeleteMe ? "taken" : cs.GetStateName().ToString()); break;
                case ChallengeStarFinal fs: yield return (n, fs.bDeleteMe ? "taken" : fs.GetStateName().ToString()); break;
                case GoldCardTimerManager t: yield return (n, $"{t.GetStateName()} {(int)(t.fCountdownTime / 10) * 10}/{t.fDuration:0}"); break;
                case HP.Game.HP2.Engine.GridMover g when !g.bInterpolating: yield return (n, FormattableString.Invariant($"at {g.Location.X:0},{g.Location.Y:0}")); break;
                case HP.Game.HP2.Engine.GridMover: break;
                case Mover m: yield return (n, $"key {m.KeyNum}{(m.bDeleteMe ? " del" : "")}"); break;
                case WizardCardIcon c: yield return (n, c.bDeleteMe ? "taken" : c.GetStateName().ToString()); break;
                case CutScene cs: yield return (n, cs.GetStateName().ToString()); break;
                case TriggerChangeLevel: break;
                case Counter cn: yield return (n, $"count {cn.NumToCount}"); break;
                case baseSpell sp: yield return (n, sp.bDeleteMe ? "gone" : $"{sp.GetType().Name} {sp.GetStateName()}"); break;
                case Pawn p when p is not harry: yield return (n, p.bDeleteMe ? "gone" : p.GetStateName().ToString()); break;
                case HProp hp when hp.GetType().Name is "Padlock" or "SpongifyPad" or "LumosTrigger" or "DiffindoRope64" or "DiffindoRope128" or "DiffindoRope256" or "DiffindoWeb1" or "DiffindoWeb3":
                    yield return (n, hp.bDeleteMe ? "gone" : hp.GetStateName().ToString()); break;
            }
        }
    }

    /// <summary>
    /// Route iteration (env H214_ROUTE, see <see cref="ParseRoute"/>; H214_START=x,y,z,yaw: a teleport at frame 2 to start
    /// a later segment â€” iteration only; H214_FRAMES; H214_GS (GSTATE170); H214_FRASER=1: no damage): Ch6WizardCard from
    /// its Grand Staircase arrival with the walking test player, every course change and a trace line every 30 ticks to
    /// work\hp2extras\route.txt.
    /// </summary>
    [SkippableFact]
    public void DiagRoute()
    {
        var route = Environment.GetEnvironmentVariable("H214_ROUTE");
        Skip.If(route == null, "H214_ROUTE not set");
        int frames = int.Parse(Environment.GetEnvironmentVariable("H214_FRAMES") ?? "3000");
        string gs = Environment.GetEnvironmentVariable("H214_GS") ?? "GSTATE170";
        var start = Environment.GetEnvironmentVariable("H214_START");
        bool fraser = Environment.GetEnvironmentVariable("H214_FRASER") == "1";
        int every = int.Parse(Environment.GetEnvironmentVariable("H214_EVERY") ?? "30");   // trace line interval in ticks
        var pilot = new CoursePlayer(route) { Trace = true };
        var ringEnv = Environment.GetEnvironmentVariable("H214_RING");
        var ring = string.IsNullOrEmpty(ringEnv) ? null : ringEnv.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var sb = new System.Text.StringBuilder();
        var last = new Dictionary<string, string>();
        var din = new DeviceInput();
        Unported.Reset();
        var mapSpec = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch6WizardCard@" + gs + "@Grandstaircase_hub").Split('@');
        var spellEnv = Environment.GetEnvironmentVariable("H214_SPELLS");
        var spells = spellEnv == null ? StorySpells : spellEnv.Split(',').Select(n => typeof(harry).Assembly.GetTypes().First(t => t.Name == n)).ToArray();
        var r = H24TransitionTests.Leg(mapSpec[0], From(mapSpec[1], mapSpec[2]), 0, frames, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            foreach (var (k, v) in CourseState(run.World, h))
            {
                if (last.TryGetValue(k, out var o) && o == v) continue;
                if (o != null || f > 1) sb.AppendLine($"{f}: {k} {o} -> {v}");
                last[k] = v;
            }
            if (f % every == 0) sb.AppendLine(FormattableString.Invariant($"{f}: harry ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}) {h.Physics} {h.GetStateName()} hp {h.GetHealthCount()} wp {pilot.Index}"));
            // H214_NEAR=r: the pawns and movers within r of Harry on each trace line
            if (f % every == 0 && float.TryParse(Environment.GetEnvironmentVariable("H214_NEAR"), out var nearR))
                foreach (var na in run.World.Actors.Where(a => a != null && !a.bDeleteMe && a != h && (a is Pawn || a is Mover) && (a.Location - h.Location).Size() < nearR))
                    sb.AppendLine(FormattableString.Invariant($"{f}:   near {na.ObjectName} ({na.Location.X:0},{na.Location.Y:0},{na.Location.Z:0}) {na.GetStateName()}"));
            // H214_TRACK=name1,name2: those actors' places on each trace line
            if (f % every == 0 && Environment.GetEnvironmentVariable("H214_TRACK") is string track)
                foreach (var tn in track.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    if (run.World.FindActor(tn) is Actor ta && !ta.bDeleteMe)
                        sb.AppendLine(FormattableString.Invariant($"{f}:   {tn} ({ta.Location.X:0},{ta.Location.Y:0},{ta.Location.Z:0}) {ta.GetStateName()}"));
            if (pilot.Done && f % 300 == 0) sb.AppendLine($"{f}: route done");
            if (f == 40) sb.AppendLine($"spells: {string.Join(" ", h.SpellBook.Where(s => s != null).Select(s => s.Name))}");
            // H214_RING=cx,cy,radius,zTop,every,from: floor heights (/10) at 16 angles on a circle (moving platforms)
            if (ring != null && f >= ring[5] && f % (int)ring[4] == 0)
            {
                var lv = run.World.Actors.First(x => x != null).XLevel;
                var cells = new List<string>();
                for (int k = 0; k < 16; k++)
                {
                    float a = k * MathF.PI / 8f, x = ring[0] + ring[2] * MathF.Cos(a), y = ring[1] + ring[2] * MathF.Sin(a);
                    lv.SingleLineCheck(out var hit, null, new Vector(x, y, ring[3] - 1500f), new Vector(x, y, ring[3]), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, new Vector(4, 4, 1));
                    cells.Add(hit.Time < 1f ? (hit.Location.Z / 10f).ToString("0") + (hit.Actor is Mover mv ? mv.ObjectName.ToString()[^1..] : "") : ".");
                }
                sb.AppendLine($"{f}: ring {string.Join(" ", cells)}");
            }
        }, f => new List<DeviceInput> { din }, (run, f) =>
        {
            din = new DeviceInput();
            var h = (harry)run.Host.PawnOf(0);
            if (f == 1) { if (fraser) h.bFraserMode = true; foreach (var sp in spells) h.AddToSpellBook(sp); }
            if (start != null && f == (start.Split(',').Length > 4 ? int.Parse(start.Split(',')[4]) : 60))
            {
                var s = start.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                H23WillowTests.Teleport(h, s[0], s[1], s[2], (int)s[3]);
            }
            if (h.CutNotifyActor != null && f % 8 == 0) { din.Buttons = DeviceButtons.SkipCutScene; din.Pressed = DeviceButtons.SkipCutScene; }
            pilot.Think(run.World, h, f, ref din);
        });
        sb.AppendLine($"end {r.Ticks} travel {r.Travel}; unported: {string.Join(", ", Unported.Calls())}");
        var endGrid = Environment.GetEnvironmentVariable("H214_ENDGRID");
        if (!string.IsNullOrEmpty(endGrid)) sb.AppendLine(GridText(r.World, endGrid));
        DumpActors(r.World, Environment.GetEnvironmentVariable("H214_ENDDUMP"), sb);   // the named actors at the end
        // H214_XRAY=x0,x1,y,zTop,zBottom,step: a side view â€” the first wall (level or mover) hit by a horizontal trace
        // from x0 toward x1 at each height
        // (H214_YRAY=y0,y1,x,zTop,zBottom,step: the same along y)
        foreach (var (env, alongY) in new[] { ("H214_XRAY", false), ("H214_YRAY", true) })
        {
            var xray = Environment.GetEnvironmentVariable(env);
            if (string.IsNullOrEmpty(xray)) continue;
            var v = xray.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var lv = r.World.Actors.First(x => x != null).XLevel;
            Vector P(float a, float z) => alongY ? new Vector(v[2], a, z) : new Vector(a, v[2], z);
            for (float z = v[3]; z >= v[4]; z -= v[5])
            {
                lv.SingleLineCheck(out var hit, null, P(v[1], z), P(v[0], z), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, new Vector(1, 1, 1));
                lv.SingleLineCheck(out var back, null, P(v[0], z), P(v[1], z), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, new Vector(1, 1, 1));
                string At(HP.Sim.Collision.CheckResult c) => c.Time < 1f ? (alongY ? c.Location.Y : c.Location.X).ToString("0") + " " + c.Actor?.ObjectName : "-";
                sb.AppendLine(FormattableString.Invariant($"{(alongY ? "yray" : "xray")} z {z}: from {v[0]} {At(hit)}; from {v[1]} {At(back)}"));
            }
        }
        sb.Insert(0, string.Join("\n", pilot.Log) + "\n----\n");
        var dir = OutDir;
        Directory.CreateDirectory(dir);
        File.WriteAllText(OutFile("route.txt"), sb.ToString());
    }
}

/// <summary>
/// H2.14 test player for the Wizard Card course (test tool, not the original): a sequence of steps separated by '|'.
/// * a walk: <see cref="H214WizardCardTests.ParseRoute"/> with the walking test player <see cref="Hp2Autopilot"/>;
/// * "@cast [at=x,y] t=name1,name2 [done=Counter0|gone|key:Mover:n|gold:n|state:Actor:State] [skip=States] [hold=40]
///   [wait=70] [tries=8]": stand at a point (or where Harry is) and cast at the first target that exists and is not in a
///   skip state (default stayFlipped) â€” aimed and held as the walking player casts â€” until the condition holds or the
///   tries run out;
/// * "@wait n": stand n ticks; "@nodamage" / "@damage": Harry's damage off (labelled test help) / on again;
/// * labelled shortcuts (not play): "@tp x,y,z,yaw" puts Harry there; "@tpnear Name" puts him on a floor point from which
///   he sees the actor, facing it (<see cref="H214WizardCardTests.StandNear"/>); "@touch Name" puts him on the actor.
/// </summary>
internal sealed class CoursePlayer
{
    readonly List<string> _steps;
    int _i;
    Hp2Autopilot _walk;
    string[] _castTargets;
    Vector _castAt;
    bool _castHere, _castFollow;
    Func<World, harry, bool> _done;
    HashSet<string> _skip;
    int _hold = 40, _wait = 70, _tries, _maxTries = 8, _waitTicks;
    string _special;
    readonly Dictionary<string, int> _pushTries = new();
    Dictionary<string, string> _ride;
    Vector _rideLocal;
    int _rideYaw0, _rideTick;
    public bool Trace;

    /// <summary>One tick of a ride step; false when it is over.</summary>
    bool Ride(World w, harry h, int t, ref DeviceInput din)
    {
        var m = w.FindActor(_ride["m"]);
        _rideTick++;
        int ticks = _ride.TryGetValue("ticks", out var ts) ? int.Parse(ts) : 600;
        if (_ride.TryGetValue("untilz", out var uz) && h.Location.Z > float.Parse(uz, System.Globalization.CultureInfo.InvariantCulture)) { Log.Add($"{t}: ride done at z {h.Location.Z:0}"); return false; }
        if (_rideTick > ticks) { Log.Add(FormattableString.Invariant($"{t}: ride over at ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0})")); return false; }
        float a = (m.Rotation.Yaw - _rideYaw0) * MathF.PI / 32768f;
        float x = m.Location.X + _rideLocal.X * MathF.Cos(a) - _rideLocal.Y * MathF.Sin(a);
        float y = m.Location.Y + _rideLocal.X * MathF.Sin(a) + _rideLocal.Y * MathF.Cos(a);
        var pilot = new Hp2Autopilot(new[] { Hp2Autopilot.P(x, y, radius: _ride.TryGetValue("r", out var rs) ? float.Parse(rs) : 10f) });
        pilot.Think(w, h, t, ref din);
        if (_ride.TryGetValue("jump", out var js) && _rideTick == int.Parse(js))
        {
            din.Buttons |= DeviceButtons.Jump; din.Pressed |= DeviceButtons.Jump;
            Log.Add(FormattableString.Invariant($"{t}: ride jump at ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}) toward ({x:0},{y:0})"));
        }
        return true;
    }
    public int StartTick = 40;
    public readonly List<string> Log = new();
    public readonly List<string> Shortcuts = new();
    public int Index => _i;
    public bool Done => _i >= _steps.Count;

    public CoursePlayer(string text) { _steps = text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(); }

    static Func<World, harry, bool> Condition(string c)
    {
        var p = c.Split(':');
        switch (p[0])
        {
            case "gone": return null;
            case "key": return (w, h) => w.FindActor(p[1]) is Mover m && m.KeyNum == int.Parse(p[2]);
            case "gold": return (w, h) => h.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemGoldCards)).nCount >= int.Parse(p[1]);
            case "state": return (w, h) => w.FindActor(p[1]) is Actor a && a.GetStateName().ToString() == p[2];
            case "count": return (w, h) => w.FindActor(p[1]) is Counter cn && cn.NumToCount <= int.Parse(p[2]);
            case "below": return (w, h) => w.FindActor(p[1]) is not Actor a || a.bDeleteMe || a.Location.Z < float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture);
            case "int":   // int:Actor:field:n — a public int field of the actor at least n (a boss's hit count)
                return (w, h) => w.FindActor(p[1]) is not Actor a || a.bDeleteMe || a.GetType().GetField(p[2])?.GetValue(a) is int v && v >= int.Parse(p[3]);
            case "pos":   // pos:Actor:y<-1530 (x/y/z, < or >): a moved block where it should be
                return (w, h) =>
                {
                    if (w.FindActor(p[1]) is not Actor a) return false;
                    float v = p[2][0] == 'x' ? a.Location.X : p[2][0] == 'y' ? a.Location.Y : a.Location.Z, lim = float.Parse(p[2][2..], System.Globalization.CultureInfo.InvariantCulture);
                    return p[2][1] == '<' ? v < lim : v > lim;
                };
            // "at:Actor:x,y" (hp2ch7): the actor (a Flipendo block) rests within 8 uu of the point
            case "at": return (w, h) => w.FindActor(p[1]) is Actor a && p[2].Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is var c && MathF.Abs(a.Location.X - c[0]) < 8f && MathF.Abs(a.Location.Y - c[1]) < 8f;
            default: return (w, h) => w.FindActor(p[0]) is Counter cn && cn.NumToCount <= 0;
        }
    }

    void Begin(World w, harry h)
    {
        _walk = null; _castTargets = null; _special = null; _waitTicks = 0; _ride = null;
        if (Done) return;
        var s = _steps[_i];
        Log.Add($"step {_i}: {s}");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        if (s.StartsWith("@tp ") || s.StartsWith("@tpnear ") || s.StartsWith("@touch ") || s.StartsWith("@wait ") || s.StartsWith("@waitfor ") || s == "@nodamage" || s == "@damage")
        {
            _special = s;
            return;
        }
        if (s.StartsWith("@ride "))
        {
            // "@ride m=Mover at=x,y [ticks=n] [jump=k] [untilz=z]": keep to a point fixed on a (rotating) mover, as a player
            // keeps his place on a turning platform; optionally a running jump toward it on tick k
            _ride = new Dictionary<string, string>();
            foreach (var kv in s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)) { var eq = kv.IndexOf('='); _ride[kv[..eq]] = kv[(eq + 1)..]; }
            var m = w.FindActor(_ride["m"]);
            var c = _ride["at"] == "here" ? new[] { h.Location.X, h.Location.Y } : _ride["at"].Split(',').Select(x => float.Parse(x, ci)).ToArray();
            _rideLocal = new Vector(c[0] - m.Location.X, c[1] - m.Location.Y, 0);
            _rideYaw0 = m.Rotation.Yaw;
            _rideTick = 0;
            return;
        }
        if (s.StartsWith("@push "))
        {
            // "@push t=Name to=x,y done=cond [dist=150] [tries=12]": flip a crab (Rictusempra) and knock it toward a point
            // (Flipendo from behind it), as a player does to get a crab onto a plate or into a pit
            var kv = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]);
            var target = w.FindActor(kv["t"]);
            var cond = Condition(kv["done"]);
            _pushTries.TryGetValue(s, out int n);
            if (target == null || target.bDeleteMe || (cond != null && cond(w, h)) || n >= (kv.TryGetValue("tries", out var ts) ? int.Parse(ts) : 12))
            {
                Log.Add($"push {kv["t"]} done after {n} ({(cond != null && cond(w, h) ? "condition" : "given up")})");
                _i++; Begin(w, h);
                return;
            }
            _pushTries[s] = n + 1;
            var to = kv["to"].Split(',').Select(x => float.Parse(x, ci)).ToArray();
            string st = target.GetStateName().ToString();
            if (st == "DoFlip" || st == "stayFlipped" || st == "Stunned")
            {
                float dist = kv.TryGetValue("dist", out var ds) ? float.Parse(ds, ci) : 150f;
                float dx = target.Location.X - to[0], dy = target.Location.Y - to[1], l = MathF.Max(1f, MathF.Sqrt(dx * dx + dy * dy));
                float sx = target.Location.X + dx / l * dist, sy = target.Location.Y + dy / l * dist;
                // box=x0,y0,x1,y1: where Harry can stand (a crab behind a low wall is knocked from the near side)
                if (kv.TryGetValue("box", out var bs))
                {
                    var b = bs.Split(',').Select(x => float.Parse(x, ci)).ToArray();
                    sx = Math.Clamp(sx, b[0], b[2]); sy = Math.Clamp(sy, b[1], b[3]);
                }
                _steps.Insert(_i, $"@cast t={kv["t"]} tries=1 skip=none hold=20 wait=40");
                _steps.Insert(_i, FormattableString.Invariant($"{sx:0},{sy:0} r=20"));
            }
            else
            {
                _steps.Insert(_i, $"@cast t={kv["t"]} tries=1 skip=none hold=25 wait=45");
                // too far for the spell cursor: walk up to 250 uu from it first
                float ax = target.Location.X - h.Location.X, ay = target.Location.Y - h.Location.Y, al = MathF.Sqrt(ax * ax + ay * ay);
                if (al > 350f && !kv.ContainsKey("box")) _steps.Insert(_i,FormattableString.Invariant($"{target.Location.X - ax / al * 250f:0},{target.Location.Y - ay / al * 250f:0} r=40"));
            }
            Begin(w, h);
            return;
        }
        if (s.StartsWith("@throw "))
        {
            // "@throw t=Name face=x,y done=cond [tries=12]" (hp2chalB): knock an imp or gnome down (Flipendo) until it can
            // be picked up, walk into it (harry.Bump picks it up), then throw it facing a point (@altfire) â€” the
            // accurate throw lobs it onto the nearest target point in front, as a player throws it into its home
            var kv = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]);
            // t=A,B,C: the nearest one still about (the one coming at Harry)
            var target = kv["t"].Split(",").Select(nm => w.FindActor(nm) as HPawn).Where(a => a != null && !a.bDeleteMe && a.GetStateName() != "stateDied")
                .OrderBy(a => h.CarryingActor == a ? -1f : (a.Location - h.Location).Size()).FirstOrDefault();
            var cond = Condition(kv["done"]);
            _pushTries.TryGetValue(s, out int n);
            if (target == null || target.bDeleteMe || (cond != null && cond(w, h)) || n >= (kv.TryGetValue("tries", out var ts) ? int.Parse(ts) : 12))
            {
                Log.Add($"throw {kv["t"]} done after {n} ({(cond != null && cond(w, h) ? "condition" : "given up")})");
                _i++; Begin(w, h);
                return;
            }
            _pushTries[s] = n + 1;
            if (h.CarryingActor != null) _steps.Insert(_i, "@altfire " + kv["face"]);
            else if (target.bObjectCanBePickedUp && target.Physics == EPhysics.PHYS_Walking)
                _steps.Insert(_i, "@pickup " + target.ObjectName);
            else
            {
                _steps.Insert(_i, $"@cast t={target.ObjectName} tries=1 skip=none hold=20 wait=20 gone=end");
                float ax = target.Location.X - h.Location.X, ay = target.Location.Y - h.Location.Y, al = MathF.Sqrt(ax * ax + ay * ay);
                if (al > 450f) _steps.Insert(_i, "@wait 15");   // out of reach: wait for it to come (it runs at Harry)
            }
            Begin(w, h);
            return;
        }
        if (s.StartsWith("@altfire ") || s.StartsWith("@pickup "))
        {
            _special = s;
            return;
        }
        if (s.StartsWith("@near "))
        {
            // "@near Actor dx,dy [r=n]" (hp2ch4, additive): walk straight to where the actor is now plus (dx,dy), as a player
            // steps behind a stunned creature to push it the way he wants
            var tk = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var na = w.FindActor(tk[1]);
            var d = tk[2].Split(',').Select(x => float.Parse(x, ci)).ToArray();
            float rr = tk.Length > 3 && tk[3].StartsWith("r=") ? float.Parse(tk[3][2..], ci) : 8f;
            var to = na == null ? h.Location : na.Location + new Vector(d[0], d[1], 0f);
            Log.Add(FormattableString.Invariant($"near {tk[1]}: to ({to.X:0},{to.Y:0})"));
            _walk = new Hp2Autopilot(new[] { Hp2Autopilot.P(to.X, to.Y, radius: rr) }) { Trace = Trace, StuckTicks = 300 };
            return;
        }
        if (s.StartsWith("@goto "))
        {
            // "@goto x,y[,z]": a route found on the live world (H214WizardCardTests.FindPath), walked
            var c = s.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1].Split(',').Select(x => float.Parse(x, ci)).ToArray();
            var path = H214WizardCardTests.FindPath(w, h.Location, new Vector(c[0], c[1], c.Length > 2 ? c[2] : 0f));
            bool direct = path == null;
            if (direct) { Log.Add($"no path to {s}"); path = new List<Vector> { new Vector(c[0], c[1], 0) }; }
            Log.Add("path " + string.Join(";", path.Select(v => FormattableString.Invariant($"{v.X:0},{v.Y:0}"))));
            _walk = new Hp2Autopilot(path.Select((v, k) => Hp2Autopilot.P(v.X, v.Y, radius: k == path.Count - 1 && !direct ? 8f : 24f))) { Trace = Trace, StuckTicks = 300 };
            return;
        }
        if (!s.StartsWith("@cast"))
        {
            _walk = new Hp2Autopilot(H214WizardCardTests.ParseRoute(s)) { Trace = Trace, StuckTicks = 600 };
            return;
        }
        _skip = new HashSet<string> { "stayFlipped" };
        _hold = 40; _wait = 70; _done = null; _tries = 0; _maxTries = 8; _castHere = true; _castFollow = false; _goneEnds = false;
        foreach (var kv in s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var eq = kv.IndexOf('=');
            string k = kv[..eq], v = kv[(eq + 1)..];
            switch (k)
            {
                case "at": var c = v.Split(',').Select(x => float.Parse(x, ci)).ToArray(); _castAt = new Vector(c[0], c[1], 0); _castHere = false; break;
                case "t": _castTargets = v.Split(','); break;
                case "done": _done = Condition(v); break;
                case "skip": _skip = new HashSet<string>(v.Split(',')); break;
                case "hold": _hold = int.Parse(v); break;
                case "wait": _wait = int.Parse(v); break;
                case "tries": _maxTries = int.Parse(v); break;
                case "here": _castFollow = v == "1"; break;   // each try from where Harry is now (riding a pushed block)
                case "gone": _goneEnds = v == "end"; break;
            }
        }
        if (_castHere) _castAt = h.Location;
        else _walk = new Hp2Autopilot(new[] { Hp2Autopilot.P(_castAt.X, _castAt.Y, radius: 24f) }) { Trace = Trace, StuckTicks = 600 };
    }

    /// <summary>The cast step's gone=end: a target gone meanwhile ends the step (hp2chalB's imps).</summary>
    bool _goneEnds;

    /// <summary>A shortcut or wait step; true while it runs.</summary>
    bool Special(World w, harry h, int t, ref DeviceInput din)
    {
        var tok = _special.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        switch (tok[0])
        {
            case "@altfire":
            {
                // "@altfire x,y": turn toward the point (a few steps toward it), then press AltFire once (the throw
                // when carrying), and stand 40 ticks
                if (_waitTicks == 0) _waitTicks = 120;
                _waitTicks--;
                var c = tok[1].Split(',').Select(x => float.Parse(x, ci)).ToArray();
                // the throw goes where the camera looks (harry.InFrontOfHarry): turn until it faces the point
                var cf = h.Cam != null ? h.Cam.vForward : h.Rotation.Vector();
                float dx = c[0] - h.Location.X, dy = c[1] - h.Location.Y, dl = MathF.Sqrt(dx * dx + dy * dy), cl = MathF.Sqrt(cf.X * cf.X + cf.Y * cf.Y);
                bool facing = dl < 1f || (cf.X * dx + cf.Y * dy) / (dl * MathF.Max(cl, 0.001f)) > 0.95f;
                if (_waitTicks > 41 && (!facing || _waitTicks > 105)) new Hp2Autopilot(new[] { Hp2Autopilot.P(c[0], c[1], radius: 1f) }).Think(w, h, t, ref din);
                else if (_waitTicks > 41) _waitTicks = 41;
                if (_waitTicks == 41) { din.Buttons |= DeviceButtons.AltFire; din.Pressed |= DeviceButtons.AltFire; Log.Add($"{t}: altfire toward {tok[1]} (carrying {h.CarryingActor?.ObjectName})"); }
                return _waitTicks > 0;
            }
            case "@pickup":
            {
                // "@pickup Name": walk into the actor (harry.Bump picks it up) until carrying it, at most 120 ticks
                if (_waitTicks == 0) _waitTicks = 120;
                var a = w.FindActor(tok[1]);
                if (h.CarryingActor != null || a == null || --_waitTicks <= 0) { _waitTicks = 0; return false; }
                new Hp2Autopilot(new[] { Hp2Autopilot.P(a.Location.X, a.Location.Y, radius: 1f) }).Think(w, h, t, ref din);
                return true;
            }
            case "@nodamage":
                // test help (labelled): the test player does not dodge fire crab fireballs, and the course has no health
                h.bFraserMode = true;
                Log.Add($"{t}: no damage from here");
                return false;
            case "@damage":
                // damage back on after a @nodamage stretch (a part without fireballs)
                h.bFraserMode = false;
                Log.Add($"{t}: damage on from here");
                return false;
            case "@wait":
                if (_waitTicks == 0) _waitTicks = int.Parse(tok[1]);
                return --_waitTicks > 0;
            case "@waitfor":
            {
                // "@waitfor Actor x<3000" (or x>, y<, y>, z<, z>): stand until a moving obstacle is where a player waits
                // for it to be (a sweeping push bar out of the way); at most 600 ticks
                var a = w.FindActor(tok[1]);
                if (a == null || ++_waitTicks > 600) return false;
                char ax = tok[2][0], op = tok[2][1];
                float lim = float.Parse(tok[2][2..], ci), v = ax == 'x' ? a.Location.X : ax == 'y' ? a.Location.Y : a.Location.Z;
                return op == '<' ? !(v < lim) : !(v > lim);
            }
            case "@tp":
            {
                var c = tok[1].Split(',').Select(x => float.Parse(x, ci)).ToArray();
                H23WillowTests.Teleport(h, c[0], c[1], c[2], (int)c[3]);
                Shortcuts.Add(FormattableString.Invariant($"{t}: teleport to ({c[0]:0},{c[1]:0},{c[2]:0})"));
                return false;
            }
            case "@touch":
            {
                var a = w.FindActor(tok[1]);
                if (a == null || a.bDeleteMe) { Log.Add($"{t}: touch {tok[1]}: gone"); return false; }
                H23WillowTests.Teleport(h, a.Location.X, a.Location.Y, a.Location.Z + 10f, h.Rotation.Yaw);
                Shortcuts.Add($"{t}: put on {tok[1]}");
                return false;
            }
            case "@tpnear":
            {
                var a = w.FindActor(tok[1]);
                var p = a == null ? null : H214WizardCardTests.StandNear(w, a, tok.Length > 2 && tok[2].StartsWith("ang=") ? float.Parse(tok[2][4..], ci) : null);
                if (p == null) { Log.Add($"{t}: no stand point near {tok[1]}"); return false; }
                var v = p.Value;
                int yaw = (a.Location - v).Rotation().Yaw;
                H23WillowTests.Teleport(h, v.X, v.Y, v.Z + 43f, yaw);
                Shortcuts.Add(FormattableString.Invariant($"{t}: teleport near {tok[1]} ({v.X:0},{v.Y:0},{v.Z:0})"));
                return false;
            }
        }
        return false;
    }

    bool _begun;

    public bool Think(World w, harry h, int t, ref DeviceInput din)
    {
        if (t < StartTick) return false;   // the arrival scene places Harry
        if (!_begun) { _begun = true; Begin(w, h); }
        while (!Done)
        {
            if (_ride != null)
            {
                if (Ride(w, h, t, ref din)) return true;
                _i++; Begin(w, h);
                return true;
            }
            if (_special != null)
            {
                // shortcuts and waits only while Harry is free (not in a cut scene, not falling or being launched)
                if (h.GetStateName().ToString() != "PlayerWalking" || h.CutNotifyActor != null) return false;
                if (Special(w, h, t, ref din)) return true;
                _i++; Begin(w, h);
                return true;
            }
            if (_castTargets == null)
            {
                // a walk blocked by a Diffindo web: cut it (as a player would), then walk the step again
                if (_walk.Stuck && w.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && a.GetType().Name.StartsWith("DiffindoWeb") && a.GetStateName().ToString() == "stateIdle" && (a.Location - h.Location).Size() < 260f) is Actor web)
                {
                    Log.AddRange(_walk.Log); _walk.Log.Clear();
                    Log.Add($"{t}: blocked by {web.ObjectName}");
                    _steps.Insert(_i, $"@cast t={web.ObjectName} done=gone skip=stateHitByDiffindo tries=4");
                    Begin(w, h);
                    continue;
                }
                if (_walk.Think(w, h, t, ref din) || !_walk.Done) return true;
                Log.AddRange(_walk.Log); _walk.Log.Clear();
                _i++; Begin(w, h);
                continue;
            }
            // a cast step: walk to the stand point, then cast at the next eligible target
            // (with gone=end: a target that is gone meanwhile, e.g. an imp that went into its home, ends the cast; without
            // it the walk with its cast hold/wait runs to its end, as before — the Ch6 course's timing depends on that)
            bool targetGone = _goneEnds && _castTargets.All(n => w.FindActor(n) is not Actor ta || ta.bDeleteMe);
            if (_walk != null && !_walk.Done && !targetGone) { _walk.Think(w, h, t, ref din); Log.AddRange(_walk.Log); _walk.Log.Clear(); return true; }
            var target = _castTargets.Select(n => w.FindActor(n)).FirstOrDefault(a => a != null && !a.bDeleteMe && !_skip.Contains(a.GetStateName().ToString()));
            bool finished = _done != null ? _done(w, h) : target == null;
            if (finished || target == null || _tries >= _maxTries)
            {
                Log.Add($"{t}: cast step done ({(finished ? "condition" : target == null ? "no target" : "tries used")})");
                _i++; Begin(w, h);
                continue;
            }
            _tries++;
            if (_castFollow) _castAt = h.Location;
            var wp = Hp2Autopilot.P(_castAt.X, _castAt.Y, radius: _castFollow ? 400f : 60f, cast: _hold, castTarget: target.ObjectName.ToString(), wait: _wait);
            _walk = new Hp2Autopilot(new[] { wp }) { Trace = Trace, StuckTicks = 600 };
            Log.Add($"{t}: cast at {target.ObjectName} ({target.GetStateName()})");
            _walk.Think(w, h, t, ref din);
            return true;
        }
        return false;
    }
}




