using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.14 Â§6 (docs/milestones/H2.14.md): the spell challenges Ch3Diffindo, Ch4Spongify and Ch7Gryffindor played by input
/// with damage on (the course player <see cref="CoursePlayer"/>, test tool). Not parallel with other tests: they assert
/// on the process-wide Unported record.
/// </summary>
[Collection(nameof(H213StoryAlone))]
public class H214ChallengesBTests
{
    readonly ITestOutputHelper _o;
    public H214ChallengesBTests(ITestOutputHelper o) { _o = o; }

    internal static readonly Type[] Ch4Spells = { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo), typeof(spellSpongify) };

    /// <summary>
    /// H2.14 §6: the Spongify challenge (Ch4Spongify, GState140 from the Grand Staircase; the story's spells to Spongify)
    /// from its arrival by input with damage on (route <see cref="Ch4Route"/>): Spongify pads — Harry jumps on a pad
    /// he has enabled and is thrown toward its target, steering in the air — star 0 over the pit, star 1 on the 515 ledge;
    /// the round room (its scene raises the star platform with star 3 and sets the three imps on Harry): the imps knocked
    /// down, carried and thrown into their home (Counter4 opens gargoyle5's niche), the Flipendo block pushed beside the
    /// pad 20 pillar, pad 3 throws Harry onto it, up the pillar, pad 20 onto the raised platform, whose trigger brings it
    /// down with the star (star 3); a running jump west onto the walkway into the west area; Flipendo on the two switches slides the beams in, pad 4 throws Harry onto the cube, beam to beam onto the star platform, whose trigger lowers it with star 4; north through the gate (Skurge on the big ectoplasm), pad 5 onto the block; the Flipendo block GridMover1 pushed off it into the pit and on (from the pit's north, under the block) to the neck's wall, a climb onto it and up onto the neck (star 6, Trigger34 opens the hub's pad 12 cover); back north into the pit, Lumos on gargoyle0 uncovers pad 15, which throws Harry (steered, after the pixies have flown on) to the ledge by the secret door; Alohomora opens it onto star 5's lift; back to the pit, onto the block and the neck, pad 6 throws Harry south over the hub; Rictusempra flips the fire crab, Skurge clears the ectoplasm of the west steps, up them to pad 7, which throws Harry over the barred window to star 7; Trigger15 raises the star 8 platform (StarPlat03); pad 8, Rictusempra on the pixie CornishPixie7, pad 9, pad 10 onto the platform: star 8. Checked: the stars so far,
    /// the challenge running, Harry alive, no unported function.
    /// </summary>
    [SkippableFact]
    public void Ch4ByInput()
    {
        TestData.RequireHP2();
        var run = H214WizardCardTests.PlayCourse(_o, Ch4Route, 28200, damage: true, H214WizardCardTests.From("GSTATE140", "Grandstaircase_hub"), null, "Ch4Spongify", Ch4Spells);
        var h = (harry)run.Host.PawnOf(0);
        var stars = h.managerStatus.GetStatusGroup(typeof(StatusGroupStars)).GetStatusItem(typeof(StatusItemStars));
        var cm = run.World.AllActors<ChallengeScoreManager>().First();
        _o.WriteLine($"stars {stars.nCount}/{stars.nMaxCount}, score {cm.nCurrScore} {cm.GetStateName()}, health {h.GetHealthCount()}, at {h.Location}");
        Assert.Equal(8, stars.nCount);
        Assert.Equal(10, stars.nMaxCount);
        Assert.Equal("ChallengeInProgress", cm.GetStateName().ToString());
        foreach (var t in new[] { "ChallengeStar0", "ChallengeStar1", "ChallengeStar3", "ChallengeStar4", "ChallengeStar5", "ChallengeStar6", "ChallengeStar7", "ChallengeStar8" }) Assert.True(run.World.FindActor(t) is null or { bDeleteMe: true }, t);
        Assert.Equal(0, ((Counter)run.World.FindActor("Counter4")).NumToCount);
        Assert.True(h.GetHealthCount() > 0);
        Assert.Equal(1, ((Mover)run.World.FindActor("ElevatorMover2")).KeyNum);
        Assert.True(run.World.FindActor("Mover40").Location.Y > 300); // Floor06 (Trigger34 on the neck) slid off the hub's pad 12
        Assert.Empty(Unported.Calls());
    }

    internal static readonly Type[] Ch3Spells = { typeof(spellFlipendo), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo) };

    /// <summary>
    /// H2.14 §6: the Diffindo challenge (Ch3Diffindo, GState090 from the grounds; the story's spells to Diffindo) from its
    /// arrival by input with damage on (route <see cref="Ch3Route"/>): Diffindo on the vines south of the start; the
    /// courtyard's two floor buttons answer only to a snail (Trigger25-28, ClassProximity orangesnail): the vines before
    /// them cut, a snail stunned (Rictusempra) and pushed (Flipendo, Harry stepping behind it, <c>@near</c>) onto each —
    /// the round robin raises the bar (Bar01), then opens the gate (Gate01): star 13 beyond. Checked: the stars so far,
    /// the challenge running, Harry alive, no unported function.
    /// </summary>
    [SkippableFact]
    public void Ch3ByInput()
    {
        TestData.RequireHP2();
        var run = H214WizardCardTests.PlayCourse(_o, Ch3Route, 7400, damage: true, H214WizardCardTests.From("GSTATE090", "Grounds_hub"), null, "Ch3Diffindo", Ch3Spells);
        var h = (harry)run.Host.PawnOf(0);
        var stars = h.managerStatus.GetStatusGroup(typeof(StatusGroupStars)).GetStatusItem(typeof(StatusItemStars));
        var cm = run.World.AllActors<ChallengeScoreManager>().First();
        _o.WriteLine($"stars {stars.nCount}/{stars.nMaxCount}, score {cm.nCurrScore} {cm.GetStateName()}, health {h.GetHealthCount()}, at {h.Location}");
        Assert.Equal(1, stars.nCount);
        Assert.Equal(14, stars.nMaxCount);
        Assert.Equal("ChallengeInProgress", cm.GetStateName().ToString());
        Assert.True(run.World.FindActor("ChallengeStar13") is null or { bDeleteMe: true });
        Assert.Equal(1, ((Mover)run.World.FindActor("Mover88")).KeyNum); // Gate01
        Assert.True(h.GetHealthCount() > 0);
        Assert.Empty(Unported.Calls());
    }

    // ROUTE-C3-BEGIN (generated from work\hp2ch4\scripts\c3.route.txt)
    internal const string Ch3Route =
        // the vines south of the start cut (Diffindo)
        "|@goto 300,2050|@cast t=DiffindoVines0 tries=3 skip=none gone=end|@wait 30" +
        // the south-east floor button (OSButton02; a snail presses it): the two vines cut; orangesnail7 stunned (Rictusempra) and pushed south (Flipendo) onto it
        "|@goto 655,-440|655,-440 r=8|@cast t=DiffindoVines4 tries=3 skip=none gone=end|@cast t=DiffindoVines11 tries=3 skip=none gone=end|@cast t=orangesnail7 tries=3 skip=Stunned,Pushed,RecoverFromPush|@near orangesnail7 100,0|@near orangesnail7 100,110|@near orangesnail7 0,110|@cast t=orangesnail7 tries=1 skip=none done=key:Mover82:1|@wait 50|@near orangesnail7 0,110|@cast t=orangesnail7 tries=1 skip=none done=key:Mover82:1|@wait 50|@near orangesnail7 0,110|@cast t=orangesnail7 tries=1 skip=none done=key:Mover82:1|@wait 50|@near orangesnail7 0,110|@cast t=orangesnail7 tries=1 skip=none done=key:Mover82:1|@wait 50|@near orangesnail7 0,110|@cast t=orangesnail7 tries=1 skip=none done=key:Mover82:1|@wait 50|@near orangesnail7 0,110|@cast t=orangesnail7 tries=1 skip=none done=key:Mover82:1|@wait 50|@near orangesnail7 0,110|@cast t=orangesnail7 tries=1 skip=none done=key:Mover82:1|@wait 50|@wait 30" +
        // the north-west floor button (OSButton01): the vine cut; orangesnail8 stunned and pushed west onto it
        "|@goto -330,620|-330,640 r=8|@cast t=DiffindoVines1 tries=3 skip=none gone=end|@waitfor orangesnail8 x<100|@cast t=orangesnail8 tries=3 skip=Stunned,Pushed,RecoverFromPush|@near orangesnail8 60,-90|@near orangesnail8 110,0|@cast t=orangesnail8 tries=1 skip=none done=key:Mover59:1|@wait 50|@near orangesnail8 110,0|@cast t=orangesnail8 tries=1 skip=none done=key:Mover59:1|@wait 50|@near orangesnail8 110,0|@cast t=orangesnail8 tries=1 skip=none done=key:Mover59:1|@wait 50|@near orangesnail8 110,0|@cast t=orangesnail8 tries=1 skip=none done=key:Mover59:1|@wait 50|@wait 20" +
        // star 13: east through the gate (Gate01, opened by the second button) and the raised bar (Bar01)
        "|@goto 700,0|760,0 r=10;1012,6 r=8|@wait 60";
    // ROUTE-C3-END

    // ROUTE-C4-BEGIN (generated from work\hp2ch4\scripts\c4.route.txt)
    internal const string Ch4Route =
        // star 0: down into the pit, Spongify pad 0, bounce, steer onto the platform
        "|-1700,0 r=20;-1180,0 r=15|@cast t=SpongifyPad0 tries=3 skip=stateEnabled,stateGoingToEnabled|-1024,0 r=8|@wait 20|-1024,0 r=40 j;-1023,0 r=30|@wait 45|-817,0 r=10|@wait 40|-817,0 r=4|@wait 30" +
        // pad 1 to the 260 ledge, pad 2 to the 388 ledge
        "|-150,0 r=10|0,0 r=8|@wait 20|@cast t=SpongifyPad1 tries=3 skip=stateEnabled,stateGoingToEnabled|0,0 r=40 j;1,0 r=30|@wait 45|300,0 r=10|@wait 30" +
        "|480,0 r=10|572,3 r=8|@wait 20|@cast t=SpongifyPad2 tries=3 skip=stateEnabled,stateGoingToEnabled|572,3 r=40 j;573,3 r=30|@wait 45|1000,0 r=10|@wait 40" +
        // star 1: pad 16
        "|1088,-1 r=8|@wait 20|@cast t=SpongifyPad16 tries=3 skip=stateEnabled,stateGoingToEnabled|1088,-1 r=40 j;1089,-1 r=30|@wait 45|1600,0 r=10|@wait 40|1600,0 r=4|@wait 30" +
        // north into the round room (the scene raises the star platform; the imps come)
        "|@goto 1900,700|1900,750 r=10|@wait 30" +
        // the three imps knocked down, carried and thrown into their home (Counter4 opens Mover44)
        "|@throw t=Imp2,Imp3,Imp4 face=1662,1028 done=count:Counter4:0 tries=150|@wait 60" +
        // up onto pad 3's ledge
        // GridMover2 pushed south three times (Flipendo) and west once beside the pad 20 pillar; up onto pad 3's ledge, pad 3 throws Harry onto the block (940)
        "|@goto 1920,1520|1920,1520 r=6|@cast t=GridMover2 tries=1 skip=none|@wait 120|@cast t=GridMover2 tries=1 skip=none|@wait 120|@cast t=GridMover2 tries=1 skip=none|@wait 120|@goto 2090,1024|2090,1024 r=6|@cast t=GridMover2 tries=1 skip=none|@wait 120|2040,1023 r=8|@wait 15|2085,1023 r=8 j;2210,1023 r=10|@wait 30|2210,1023 r=8|@wait 20|@cast t=SpongifyPad3 tries=3 skip=stateEnabled,stateGoingToEnabled|2210,1023 r=40 j;2211,1023 r=30|@wait 160" +
        // star 3: on the block, up onto the pad 20 pillar; pad 20 throws Harry up, steered onto the raised platform; Trigger32 brings it down with the star
        "|1750,1021 r=8|@wait 10|1700,1021 r=8 j;1640,1024 r=10|@wait 40|1632,1024 r=8|@wait 20|@cast t=SpongifyPad20 tries=3 skip=stateEnabled,stateGoingToEnabled|1632,1024 r=40 j;1633,1024 r=30|@wait 60|1900,1024 r=10|@wait 30|1918,1024 r=6|@wait 200" +
        // from the pillar a running jump west onto the walkway (the bars open), into the west area
        "|1700,1024 r=8|1650,1024 r=8|@wait 10|1590,1024 r=8 j;1380,1024 r=10|@wait 30|@goto 1216,1500|@wait 20" +
        // star 4: Flipendo on the north switch (spellTrigger7: beam Mover51 slides in); pad 4 throws Harry onto the cube Mover52; a jump onto the beam; Flipendo on the south switch (spellTrigger6: beam Mover53); jumps onto it and onto the star platform, whose trigger (Trigger22) lowers it with the star; the gate (ElevatorMover1) rises
        "|@goto 1216,1800|@cast t=spellTrigger7 tries=3 done=key:Mover50:1 skip=none|@wait 30|@goto 1216,1560|1216,1609 r=8|@wait 20|@cast t=SpongifyPad4 tries=3 skip=stateEnabled,stateGoingToEnabled|1216,1609 r=40 j;1217,1609 r=30|@wait 100|1216,1830 r=10|@wait 60|1216,1820 r=6|@wait 10|1216,1850 r=6 j;1216,1984 r=10|@wait 40|1216,1984 r=6|@cast t=spellTrigger6 tries=4 done=key:Mover49:1 skip=none|@wait 90|1216,1960 r=6|@wait 10|1216,2000 r=6 j;1216,2140 r=10|@wait 40|1216,2120 r=6|@wait 10|1216,2160 r=6 j;1216,2320 r=10|@wait 250|1216,2361 r=4|@wait 30" +
        // north through the raised gate, Skurge on the big ectoplasm (its platform Mover21 lowers), down into the north-centre region
        "|1216,2450 r=15;1216,2620 r=15;1100,2650 r=15|@cast t=EctoplasmaBIG0 tries=4 skip=stateHiding,stateHidden|@wait 90|900,2650 r=15|@wait 200|@goto 540,2550|@goto 540,2250|@goto 200,2150|@goto -7,2100|@wait 20" +
        // pad 5 onto the 770 block (pad 15 under the Lumos cover Mover1)
        "|@goto -7,2150|-7,2174 r=8|@wait 20|@cast t=SpongifyPad5 tries=3 skip=stateEnabled,stateGoingToEnabled|-7,2174 r=40 j;-6,2174 r=30|@wait 160" +
        // star 6: GridMover1 pushed off the 770 block into the pit, down after it, pushed south from the cavity under the block toward the neck
        "|0,1700 r=8|@cast t=GridMover1 tries=1 skip=none|@wait 150|0,1530 r=8;0,1440 r=8|@wait 90|0,1580 r=8|@wait 30|0,1500 r=6|@wait 20|@cast t=GridMover1 tries=1 skip=none|@wait 150|0,1420 r=6|@cast t=GridMover1 tries=1 skip=none|@wait 150|0,1290 r=6|@cast t=GridMover1 tries=1 skip=none|@wait 150|0,1160 r=6|@cast t=GridMover1 tries=1 skip=none|@wait 150" +
        "|0,1100 r=8|@wait 10|0,1060 r=8 j;0,990 r=10|@wait 60|0,980 r=8|@wait 10|0,940 r=8 j;0,860 r=10|@wait 60|0,816 r=6|@wait 30|0,600 r=10;0,330 r=10|@wait 30" +
        // star 5: from the neck back north (waits on pad 15 for the pixies to fly on), down into the pit, Lumos on gargoyle0 (its light uncovers pad 15: Mover1, LumosPad01), back up the west side to pad 5 and onto the block; pad 15 throws Harry north, steered west onto the ledge by the secret door; Alohomora on its spell trigger (Mover23 opens), through onto the lift ledge (Mover66, Trigger17 lowers it) with the star
        "|0,600 r=10;-80,860 r=10;-80,1000 r=10|@wait 60|@goto 0,1640|@cast t=gargoyle0 tries=3 skip=Green|@wait 20|@goto -230,1460|@goto -230,1800|@goto -230,2150|@goto -7,2150|-7,2174 r=8|@wait 20|@cast t=SpongifyPad5 tries=3 skip=stateEnabled,stateGoingToEnabled|-7,2174 r=40 j;-6,2174 r=30|@wait 160|0,1792 r=8|@wait 10|@cast t=SpongifyPad15 tries=3 skip=stateEnabled,stateGoingToEnabled|@wait 100|0,1792 r=40 j;1,1792 r=30|@wait 40|-355,2000 r=10|@wait 30|-355,1900 r=8|@cast t=spellTrigger4 tries=3 done=key:Mover23:1 skip=none hold=25 wait=20|-355,1792 r=8|@wait 50|-430,1792 r=6;-520,1792 r=6|@wait 30|-576,1792 r=6|@wait 200" +
        // back from star 5's lift to the pit, onto GridMover1 and the neck; pad 6 throws Harry south over the hub
        "|@goto -230,1800|@goto -230,1560|-230,1440 r=10|@wait 30|@goto -80,1150|0,1100 r=8|@wait 10|0,1060 r=8 j;0,990 r=10|@wait 60|0,980 r=8|@wait 10|0,940 r=8 j;0,860 r=10|@wait 60|@goto 0,360|-5,322 r=8|@wait 20|@cast t=SpongifyPad6 tries=3 skip=stateEnabled,stateGoingToEnabled|-5,322 r=40 j;-4,322 r=30|@wait 160" +
        // star 7: the fire crab flipped (Rictusempra); Skurge on the ectoplasm of the west steps (their goo movers clear), up the steps (770, 833, 930, the pad 7 ledge 1026), Skurge on Ectoplasma1 over pad 7; pad 7 throws Harry over the barred window (Mover68) down beside star 7
        "|@wait 60|0,-300 r=10;5,-480 r=10|@cast t=firecrabLarge1 tries=4 skip=stayFlipped,DoFlip,stateHitBySpell|-60,-560 r=10|@cast t=EctoplasmaBIG3 tries=4 skip=stateHiding,stateHidden|@wait 30|@cast t=EctoplasmaBIG2 tries=4 skip=stateHiding,stateHidden|@wait 30|@cast t=Ectoplasma1 tries=4 skip=stateHiding,stateHidden|@wait 30|@cast t=EctoplasmaBIG5 tries=4 skip=stateHiding,stateHidden|@wait 30|@cast t=EctoplasmaBIG4 tries=4 skip=stateHiding,stateHidden|@wait 30|@cast t=EctoplasmaBIG1 tries=4 skip=stateHiding,stateHidden|@wait 60" +
        "|@goto -60,-850|-60,-850 r=8|@cast t=EctoplasmaBIG2 tries=4 skip=stateHiding,stateHidden|@wait 30|@cast t=EctoplasmaBIG5 tries=4 skip=stateHiding,stateHidden|@wait 30|-110,-880 r=8|@wait 10|-140,-880 r=8 j;-300,-880 r=10|@wait 60|-300,-830 r=8|@wait 10|-300,-795 r=8 j;-300,-690 r=10|@wait 40|@cast t=Ectoplasma1 tries=4 skip=stateHiding,stateHidden|@wait 30|-301,-575 r=6|@wait 20|@cast t=SpongifyPad7 tries=3 skip=stateEnabled,stateGoingToEnabled|-301,-575 r=6|@wait 10|-301,-575 r=40 j;-300,-575 r=30|@wait 60|500,-576 r=10;577,-576 r=6|@wait 60" +
        // toward star 8: Trigger15 (StarPlat03ET)
        "|577,-700 r=10;577,-875 r=10|@wait 200" +
        // star 8: pad 8 onto the pad 9 floor, pad 9 to the pad 10 floor, pad 10 onto the raised star platform (StarPlat03)
        "|577,-960 r=10;574,-1022 r=8|@wait 30|574,-1022 r=8|@wait 20|@cast t=SpongifyPad8 tries=3 skip=stateEnabled,stateGoingToEnabled|574,-1022 r=6|@wait 10|574,-1022 r=40 j;575,-1022 r=30|@wait 200|@cast t=CornishPixie7 tries=3 skip=stateHitByRictusempra,HitGround,BlowUpAndDie|589,-1300 r=10;589,-1402 r=6|@wait 20|@cast t=SpongifyPad9 tries=3 skip=stateEnabled,stateGoingToEnabled|589,-1402 r=6|@wait 10|589,-1402 r=40 j;590,-1402 r=30|@wait 200|575,-1792 r=6|@wait 20|@cast t=SpongifyPad10 tries=3 skip=stateEnabled,stateGoingToEnabled|575,-1792 r=6|@wait 10|575,-1792 r=40 j;574,-1792 r=30|@wait 60|-63,-1792 r=10|@wait 60";
    // ROUTE-C4-END

    /// <summary>Diagnostics (env H214_FIELDS=Actor:field,field;Actor2:...; H214_MAPSPEC): the named fields (public fields or
    /// properties, any value) of those actors after the arrival, to work\(H214_OUT)\fields.txt.</summary>
    [SkippableFact]
    public void DiagFields()
    {
        var spec = Environment.GetEnvironmentVariable("H214_FIELDS");
        Skip.If(string.IsNullOrEmpty(spec), "H214_FIELDS not set");
        var ms = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch4Spongify@GSTATE140@Grandstaircase_hub").Split('@');
        var r = H24TransitionTests.Leg(ms[0], H214WizardCardTests.From(ms[1], ms[2]), 0, 40, null);
        var sb = new System.Text.StringBuilder();
        foreach (var part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split(':');
            var a = r.World.FindActor(kv[0]);
            if (a == null) { sb.AppendLine($"{kv[0]}: not found"); continue; }
            foreach (var f in kv[1].Split(','))
            {
                var t = a.GetType();
                var fi = t.GetField(f, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.FlattenHierarchy);
                var pi = fi == null ? t.GetProperty(f) : null;
                object v = fi != null ? fi.GetValue(a) : pi?.GetValue(a);
                sb.AppendLine($"{kv[0]}.{f} = {(v is Array arr ? string.Join(", ", arr.Cast<object>()) : v)}");
            }
        }
        Directory.CreateDirectory(H214WizardCardTests.OutDir);
        File.WriteAllText(Path.Combine(H214WizardCardTests.OutDir, "fields.txt"), sb.ToString());
    }

    /// <summary>
    /// Diagnostics (route planning aid, test tool): env H214_REACH=x,y,z@x0,y0,x1,y1@zLo,zHi[@cell][@frames] â€” every
    /// floor (world and movers as they are after the arrival, or after H214_FRAMES ticks) on a grid of cells, and the
    /// floors reachable from the start by walking (steps up to 34, drops up to 400), jumping up (to 110 above, the next
    /// cell) and running jumps over gaps (up to 3 cells, not higher), with a clear line at knee and head height; Spongify
    /// pads add an edge to the floors within 160 uu around and below their target. Written to work\(H214_OUT)\reach.txt:
    /// per floor "x y z reached", the stars/pads/triggers with whether a reached floor is under them.
    /// </summary>
    [SkippableFact]
    public void DiagReach()
    {
        var spec = Environment.GetEnvironmentVariable("H214_REACH");
        Skip.If(string.IsNullOrEmpty(spec), "H214_REACH not set");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var p = spec.Split('@');
        float[] s = p[0].Split(',').Select(v => float.Parse(v, ci)).ToArray(), b = p[1].Split(',').Select(v => float.Parse(v, ci)).ToArray(), zr = p[2].Split(',').Select(v => float.Parse(v, ci)).ToArray();
        float cell = p.Length > 3 ? float.Parse(p[3], ci) : 32f;
        int frames = p.Length > 4 ? int.Parse(p[4]) : 40;
        var ms = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch4Spongify@GSTATE140@Grandstaircase_hub").Split('@');
        // with H214_ROUTE: the world after that route is played (course player, H214_SPELLS) for the given frames, the
        // start where Harry ends
        var route = Environment.GetEnvironmentVariable("H214_ROUTE");
        var spellEnv = Environment.GetEnvironmentVariable("H214_SPELLS");
        var r = route == null
            ? H24TransitionTests.Leg(ms[0], H214WizardCardTests.From(ms[1], ms[2]), 0, frames, null)
            : H214WizardCardTests.PlayCourse(null, route, frames, true, H214WizardCardTests.From(ms[1], ms[2]), null, ms[0],
                spellEnv?.Split(',').Select(n => typeof(harry).Assembly.GetTypes().First(t => t.Name == n)).ToArray());
        var w = r.World;
        if (route != null) { var hl = r.Host.PawnOf(0).Location; s = new[] { hl.X, hl.Y, hl.Z }; }
        var lv = w.Actors.First(x => x != null).XLevel;
        var fl = HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers;
        bool Clear(Vector a, Vector c) { lv.SingleLineCheck(out var h, null, c, a, fl, Vector.Zero); return !(h.Time < 1f); }
        int nx = (int)((b[2] - b[0]) / cell) + 1, ny = (int)((b[3] - b[1]) / cell) + 1;
        var floors = new List<float>[nx, ny];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
            {
                float x = b[0] + i * cell, y = b[1] + j * cell;
                var l = new List<float>();
                float top = zr[1];
                while (top > zr[0])
                {
                    lv.SingleLineCheck(out var hit, null, new Vector(x, y, zr[0]), new Vector(x, y, top), fl, new Vector(6, 6, 1));
                    if (!(hit.Time < 1f)) break;
                    float z = hit.Location.Z;
                    if (hit.Time > 0.0005f && hit.Normal.Z > 0.7f && Clear(new Vector(x, y, z + 4), new Vector(x, y, z + 84))) l.Add(z);
                    // continue below this surface: step down out of the solid
                    float nt = z - 4f;
                    while (nt > zr[0])
                    {
                        lv.SingleLineCheck(out var h2, null, new Vector(x, y, nt - 4f), new Vector(x, y, nt), fl, Vector.Zero);
                        if (!(h2.Time < 0.001f)) break;
                        nt -= 8f;
                    }
                    top = nt;
                }
                floors[i, j] = l;
            }
        var seen = new HashSet<(int, int, int)>();
        var q = new Queue<(int, int, int)>();
        (int, int, int)? Find(float x, float y, float z, float tol)
        {
            int i = (int)MathF.Round((x - b[0]) / cell), j = (int)MathF.Round((y - b[1]) / cell);
            if (i < 0 || j < 0 || i >= nx || j >= ny) return null;
            var l = floors[i, j];
            int best = -1; float bd = tol;
            for (int k = 0; k < l.Count; k++) { float d = MathF.Abs(l[k] - z); if (d <= bd) { bd = d; best = k; } }
            return best < 0 ? null : (i, j, best);
        }
        var st = Find(s[0], s[1], s[2] - 42f, 80f);
        Skip.If(st == null, "no floor at the start");
        seen.Add(st.Value); q.Enqueue(st.Value);
        var pads = w.Actors.OfType<SpongifyPad>().ToList();
        while (q.Count > 0)
        {
            var (i, j, k) = q.Dequeue();
            float x = b[0] + i * cell, y = b[1] + j * cell, z = floors[i, j][k];
            void Try(int ni, int nj, int nk)
            {
                if (seen.Add((ni, nj, nk))) q.Enqueue((ni, nj, nk));
            }
            for (int di = -3; di <= 3; di++)
                for (int dj = -3; dj <= 3; dj++)
                {
                    if (di == 0 && dj == 0) continue;
                    int ni = i + di, nj = j + dj, far = Math.Max(Math.Abs(di), Math.Abs(dj));
                    if (ni < 0 || nj < 0 || ni >= nx || nj >= ny) continue;
                    float x2 = b[0] + ni * cell, y2 = b[1] + nj * cell;
                    var l = floors[ni, nj];
                    for (int nk = 0; nk < l.Count; nk++)
                    {
                        float dz = l[nk] - z;
                        bool ok;
                        if (far == 1) ok = dz <= 130f && dz >= -400f && Clear(new Vector(x, y, MathF.Max(z, l[nk]) + 20), new Vector(x2, y2, MathF.Max(z, l[nk]) + 20)) && Clear(new Vector(x, y, MathF.Max(z, l[nk]) + 70), new Vector(x2, y2, MathF.Max(z, l[nk]) + 70));
                        else ok = dz <= 0f && dz >= -400f && Clear(new Vector(x, y, z + 50), new Vector(x2, y2, z + 50)) && Clear(new Vector(x, y, z + 80), new Vector(x2, y2, z + 80));
                        if (ok) Try(ni, nj, nk);
                    }
                }
            foreach (var pad in pads)
            {
                if (MathF.Abs(pad.Location.X - x) > cell * 0.75f || MathF.Abs(pad.Location.Y - y) > cell * 0.75f || MathF.Abs(pad.Location.Z - z) > 30f) continue;
                var tgt = w.Actors.FirstOrDefault(a => a is SpongifyTarget && a.Tag == pad.Event);
                if (tgt == null) continue;
                for (int ti = 0; ti < nx; ti++)
                    for (int tj = 0; tj < ny; tj++)
                    {
                        float x2 = b[0] + ti * cell, y2 = b[1] + tj * cell;
                        if ((x2 - tgt.Location.X) * (x2 - tgt.Location.X) + (y2 - tgt.Location.Y) * (y2 - tgt.Location.Y) > 220f * 220f) continue;
                        var l = floors[ti, tj];
                        for (int nk = 0; nk < l.Count; nk++) if (l[nk] <= tgt.Location.Z + 80f && l[nk] >= tgt.Location.Z - 400f) Try(ti, tj, nk);
                    }
            }
        }
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"reach {spec}: {seen.Count} floors reached of {floors.Cast<List<float>>().Sum(l => l.Count)}");
        foreach (var a in w.Actors.Where(a => a != null && !a.bDeleteMe && (a is ChallengeStar || a is FinalStar || a is SpongifyPad || a.GetType().Name is "spellTrigger" or "Trigger" or "LumosTrigger" or "Padlock" or "ElevatorTrigger")))
        {
            bool under = false;
            for (int k = 0; k < 4 && !under; k++)
            {
                var f = Find(a.Location.X, a.Location.Y, a.Location.Z - 50f, 70f);
                under = f != null && seen.Contains(f.Value);
            }
            sb.AppendLine(FormattableString.Invariant($"actor {a.ObjectName} {a.GetType().Name} ({a.Location.X:0},{a.Location.Y:0},{a.Location.Z:0}) ev {a.Event} {(under ? "REACHED" : "-")}"));
        }
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
                for (int k = 0; k < floors[i, j].Count; k++)
                    sb.AppendLine(FormattableString.Invariant($"f {b[0] + i * cell:0} {b[1] + j * cell:0} {floors[i, j][k]:0} {(seen.Contains((i, j, k)) ? 1 : 0)}"));
        Directory.CreateDirectory(H214WizardCardTests.OutDir);
        File.WriteAllText(Path.Combine(H214WizardCardTests.OutDir, "reach.txt"), sb.ToString());
    }

    /// <summary>Diagnostics: <see cref="H214WizardCardTests.DiagRoute"/> with the collider grid off (the plain list scan).</summary>
    [SkippableFact]
    public void DiagRouteNoGrid()
    {
        Skip.If(Environment.GetEnvironmentVariable("H214_ROUTE") == null, "H214_ROUTE not set");
        World.ColliderGridEnabled = false;
        try { new H214WizardCardTests(_o).DiagRoute(); }
        finally { World.ColliderGridEnabled = true; }
    }

    /// <summary>Diagnostics (env H214_MOVE=x,y,z@dx,dy,dz[;...]): Harry put at a point (SetLocation) and moved by MoveActor,
    /// the hit and where he ends, to work\(H214_OUT)\move.txt.</summary>
    [SkippableFact]
    public void DiagMove()
    {
        var spec = Environment.GetEnvironmentVariable("H214_MOVE");
        Skip.If(string.IsNullOrEmpty(spec), "H214_MOVE not set");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var ms = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch4Spongify@GSTATE140@Grandstaircase_hub").Split('@');
        var r = H24TransitionTests.Leg(ms[0], H214WizardCardTests.From(ms[1], ms[2]), 0, 40, null);
        var h = (harry)r.Host.PawnOf(0);
        var sb = new System.Text.StringBuilder();
        foreach (var t in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var v = t.Split('@').Select(p => p.Split(',').Select(s => float.Parse(s, ci)).ToArray()).ToArray();
            h.SetLocation(new Vector(v[0][0], v[0][1], v[0][2]));
            var at = h.Location;
            bool ok = h.XLevel.MoveActor(h, new Vector(v[1][0], v[1][1], v[1][2]), h.Rotation, out var hit);
            sb.AppendLine(FormattableString.Invariant($"{t}: from {at} ok {ok} to {h.Location} hit {hit.Time:0.000} {hit.Actor?.ObjectName} n {hit.Normal}; base {h.Base?.ObjectName}"));
        }
        Directory.CreateDirectory(H214WizardCardTests.OutDir);
        File.WriteAllText(Path.Combine(H214WizardCardTests.OutDir, "move.txt"), sb.ToString());
    }

    /// <summary>Diagnostics (env H214_TRACE=x0,y0,z0@x1,y1,z1@ex,ey,ez[;...more]; H214_MAPSPEC): extent traces (world and
    /// movers) from the first point to the second, to work\(H214_OUT)\trace.txt.</summary>
    [SkippableFact]
    public void DiagTrace()
    {
        var spec = Environment.GetEnvironmentVariable("H214_TRACE");
        Skip.If(string.IsNullOrEmpty(spec), "H214_TRACE not set");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var ms = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch4Spongify@GSTATE140@Grandstaircase_hub").Split('@');
        var r = H24TransitionTests.Leg(ms[0], H214WizardCardTests.From(ms[1], ms[2]), 0, 40, null);
        var lv = r.World.Actors.First(x => x != null).XLevel;
        var sb = new System.Text.StringBuilder();
        foreach (var t in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var v = t.Split('@').Select(p => p.Split(',').Select(s => float.Parse(s, ci)).ToArray()).ToArray();
            Vector a = new(v[0][0], v[0][1], v[0][2]), b = new(v[1][0], v[1][1], v[1][2]), e = new(v[2][0], v[2][1], v[2][2]);
            foreach (var (name, fl) in new[] { ("level", HP.Sim.Collision.TraceFlags.Level), ("movers", HP.Sim.Collision.TraceFlags.Movers), ("both", HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers) })
            {
                lv.SingleLineCheck(out var hit, null, b, a, fl, e);
                sb.AppendLine(FormattableString.Invariant($"{t} {name}: time {hit.Time:0.000} at {hit.Location} n {hit.Normal} actor {hit.Actor?.ObjectName}"));
            }
        }
        Directory.CreateDirectory(H214WizardCardTests.OutDir);
        File.WriteAllText(Path.Combine(H214WizardCardTests.OutDir, "trace.txt"), sb.ToString());
    }

    /// <summary>
    /// Diagnostics (env H214_SLICE=x0,y0@x1,y1@zTop@zBottom@step, H214_MAPSPEC=Map@GSTATE@Prev): a vertical slice of the
    /// level (world and movers) along a line â€” per cell '#' inside solid, '=' a surface in the cell, ' ' open â€” and the
    /// actors within 96 uu of the plane, to work\(H214_OUT)\slice.txt.
    /// </summary>
    [SkippableFact]
    public void DiagSlice()
    {
        var spec = Environment.GetEnvironmentVariable("H214_SLICE");
        Skip.If(string.IsNullOrEmpty(spec), "H214_SLICE not set");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var ms = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch4Spongify@GSTATE140@Grandstaircase_hub").Split('@');
        var r = H24TransitionTests.Leg(ms[0], H214WizardCardTests.From(ms[1], ms[2]), 0, 40, null);
        var p = spec.Split('@');
        float[] a = p[0].Split(',').Select(s => float.Parse(s, ci)).ToArray(), b = p[1].Split(',').Select(s => float.Parse(s, ci)).ToArray();
        float zt = float.Parse(p[2], ci), zb = float.Parse(p[3], ci), st = float.Parse(p[4], ci);
        var lv = r.World.Actors.First(x => x != null).XLevel;
        var flags = HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers;
        float len = MathF.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1]));
        int n = (int)(len / st);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(FormattableString.Invariant($"slice {spec} n {n}"));
        for (float z = zt; z >= zb; z -= st)
        {
            sb.Append(FormattableString.Invariant($"{z,6:0} "));
            for (int i = 0; i <= n; i++)
            {
                float x = a[0] + (b[0] - a[0]) * i / n, y = a[1] + (b[1] - a[1]) * i / n;
                lv.SingleLineCheck(out var hit, null, new Vector(x, y, z - st / 2), new Vector(x, y, z + st / 2), flags, Vector.Zero);
                sb.Append(hit.Time < 1f ? (hit.Time <= 0.001f ? '#' : '=') : ' ');
            }
            sb.AppendLine();
        }
        foreach (var act in r.World.Actors.Where(x => x != null && !x.bDeleteMe && x is not Brush or Mover))
        {
            float dx = b[0] - a[0], dy = b[1] - a[1];
            float t = ((act.Location.X - a[0]) * dx + (act.Location.Y - a[1]) * dy) / (len * len);
            float px = a[0] + dx * t, py = a[1] + dy * t;
            float d = MathF.Sqrt((act.Location.X - px) * (act.Location.X - px) + (act.Location.Y - py) * (act.Location.Y - py));
            if (t < 0 || t > 1 || d > 96f || act.Location.Z > zt || act.Location.Z < zb) continue;
            string cls = act.GetType().Name;
            if (cls.StartsWith("Candle") || cls.StartsWith("Light") || cls is "Jellybean" or "PatrolPoint" or "ActorShadow" or "CutCameraPos" or "InterpolationPoint") continue;
            sb.AppendLine(FormattableString.Invariant($"actor {act.ObjectName} {cls} col {(int)(t * n)} z {act.Location.Z:0} ({act.Location.X:0},{act.Location.Y:0}) tag {act.Tag} ev {act.Event} st {act.GetStateName()}"));
        }
        var dir = H214WizardCardTests.OutDir;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "slice.txt"), sb.ToString());
    }
}


