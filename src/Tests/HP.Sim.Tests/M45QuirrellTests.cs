using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hub5;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>M4.5 Quirrell (Lev5_Final): the block room, the mirror fight, columns, gargoyles, the end of the fight.</summary>
public partial class M45SystemsTests
{
    static T Spell<T>(World w, Vector at, Vector velocity, Pawn instigator = null) where T : baseSpell
    {
        var s = (T)w.SpawnActor(typeof(T), null, default, at, velocity.Rotation(), instigator);
        Assert.NotNull(s);
        s.Velocity = velocity;
        s.Instigator = instigator;
        return s;
    }

    /// <summary>Harry in the mirror room, outside the column ring, in sight of the mirror.</summary>
    static void PlaceInMirrorRoom(World w, Harry h)
    {
        var m = w.AllActors<Mirror>().Single();
        foreach (float rad in new[] { 520f, 480f, 560f, 600f })
            for (int k = 0; k < 16; k++)
            {
                var d = new Rotator(0, 16384 + k * 4096, 0).Vector();
                var spot = new Vector(m.Location.X + d.X * rad, m.Location.Y + d.Y * rad, m.Location.Z - 40f);
                if (!w.FarMoveActor(h, spot, false, false) || h.Region.ZoneNumber == 0) continue;
                if (!h.FastTrace(m.Location, h.Location)) continue;
                h.Velocity = Vector.Zero;
                h.SetPhysics(EPhysics.PHYS_Falling);
                return;
            }
        Assert.Fail("no spot in the mirror room");
    }

    /// <summary>Lev5_Final ticks 1200 frames with both Quirrells active and no Chapter 5 function unported.</summary>
    [SkippableFact]
    public void FinalMapTicksWithoutUnportedFunctions()
    {
        Unported.Reset();
        var w = LoadFinal(out var h);
        w.AllActors<BossQuirrel>().Single().Trigger(null, null);
        w.AllActors<BossQuirrelFlip>().Single().Trigger(null, null);
        w.AllActors<HP.Game.HP1.Hub4.PotionPuzzleControler>().Single().Trigger(null, null);
        Run(w, 1200);
        foreach (var kv in Unported.Calls()) _o.WriteLine($"{kv.Key} {kv.Value}");
        Assert.Empty(Unported.Calls().Where(kv => kv.Key.StartsWith("Hub5.") || kv.Key.StartsWith("Hub4.") || kv.Key.Contains("Vold")
                                                 || kv.Key.Contains("TriggerShakeCamera")));
    }

    /// <summary>
    /// BossQuirrel.PostBeginPlay: the run radius from the mirror to the middleofbattle point, 12 yaw slots (6 columns,
    /// 1 point between), Quirrell put on the circle, his wand with the straight spell.
    /// </summary>
    [SkippableFact]
    public void QuirrellStandsOnHisCircleRoundTheMirror()
    {
        var w = LoadFinal(out _);
        var q = w.AllActors<BossQuirrel>().Single();
        var m = w.AllActors<Mirror>().Single();
        Assert.Equal(12, q.NumYawDestinations);
        Assert.Equal(6, q.NumColumnsLeft);
        var d = q.Location - m.Location; d.Z = 0f;
        _o.WriteLine($"radius {q.RunRadius} actual {d.Size()} yaw {q.CurrentYaw} first column {q.YawToFirstColumn}");
        Assert.InRange(d.Size(), q.RunRadius - 1f, q.RunRadius + 1f);
        Assert.Same(q, m.boss);
        Assert.NotNull(q.Weapon);
        Assert.True(q.IsInState("stateIdle"));
    }

    /// <summary>
    /// The fight loop: triggered, Quirrell pauses, runs to a slot (staying on his circle), pauses, shoots a volley of
    /// straight spells (3–5 in phase one) and pauses 2 s, alternately.
    /// </summary>
    [SkippableFact]
    public void QuirrellRunsAndShootsVolleys()
    {
        var w = LoadFinal(out var h);
        var q = w.AllActors<BossQuirrel>().Single();
        var m = w.AllActors<Mirror>().Single();
        PlaceInMirrorRoom(w, h);
        q.Trigger(null, null);
        var states = new List<string> { q.GetStateName().Text };
        var spells = new HashSet<Actor>();
        float maxOff = 0f;
        for (int i = 0; i < 60 * 25; i++)
        {
            Run(w, 1);
            var n = q.GetStateName().Text;
            if (states[^1] != n) states.Add(n);
            foreach (var s in w.AllActors<spellVoldemortStraight>()) spells.Add(s);
            var d = q.Location - m.Location; d.Z = 0f;
            maxOff = System.Math.Max(maxOff, System.Math.Abs(d.Size() - q.RunRadius));
        }
        _o.WriteLine(string.Join(" > ", states) + $"; spells {spells.Count}; off circle {maxOff:0.0}");
        Assert.Contains("stateRunToDestinationYaw", states);
        Assert.Contains("stateAttack", states);
        Assert.True(spells.Count >= 3, "spells " + spells.Count);
        Assert.All(spells, s => Assert.Same(q, ((baseSpell)s).Instigator ?? q));
        Assert.True(maxOff < 20f, "Quirrell left his circle by " + maxOff);
    }

    /// <summary>
    /// The mirror: Flipendo (any spell but Voldemort's) turns it toward Quirrell over 2·sqrt(d/2a) s; a straight spell
    /// flying against its face is mirrored and loses its instigator; that spell hitting Quirrell costs him 10 health.
    /// </summary>
    [SkippableFact]
    public void MirrorTurnsToQuirrellAndReflectsHisSpell()
    {
        var w = LoadFinal(out var h);
        var q = w.AllActors<BossQuirrel>().Single();
        var m = w.AllActors<Mirror>().Single();
        var box = w.AllActors<MirrorInnerBoxObj>().Single();
        Assert.Same(m, box._Mirror);
        // Quirrell somewhere else on his circle, then Flipendo on the mirror's inner box
        var flip = Spell<spellFlip>(w, box.Location + new Vector(0, 300, 0), new Vector(0, -500, 0), h);
        Assert.True(box.TakeSpellEffect(flip));
        flip.Destroy();
        Assert.True(m.IsInState("Rotating"));
        int target = m.targetDirection;
        for (int i = 0; i < 60 * 10 && m.IsInState("Rotating"); i++) Run(w, 1);
        Assert.False(m.IsInState("Rotating"));
        _o.WriteLine($"mirror yaw {m.Rotation.Yaw & 65535} target {target} switch {m.switchTime}");
        Assert.True(System.Math.Abs((m.Rotation.Yaw & 65535) - target) < 200 || System.Math.Abs((m.Rotation.Yaw & 65535) - target) > 65336);

        var face = m.Rotation.Vector();
        var straight = Spell<spellVoldemortStraight>(w, m.Location + face * 100f, face * -575f, q);
        Assert.False(m.TakeSpellEffect(straight));
        Assert.True(Vector.Dot(straight.Velocity, face) > 0f, "not reflected");
        Assert.Null(straight.Instigator);
        Assert.Equal(80, q.Health);
        Assert.True(q.TakeSpellEffect(straight));
        Run(w, 1);
        Assert.True(q.IsInState("stateHitByColumn"));
        Assert.Equal(70, q.Health);
    }

    /// <summary>
    /// A column: Voldemort's straight spell makes it wobble (Harry's first-wobble line); Flipendo on the wobbling column
    /// topples it; with Quirrell in its fall it breaks on him (−10) — the column is gone in shards and his column count
    /// drops. A gargoyle breaks in three Voldemort hits.
    /// </summary>
    [SkippableFact]
    public void ColumnFallsOnQuirrellAndGargoylesBreak()
    {
        var w = LoadFinal(out var h);
        var q = w.AllActors<BossQuirrel>().Single();
        var c = (Hub5Column)w.FindActor("Hub5Column0");
        var vs = Spell<spellVoldemortStraight>(w, c.Location + new Vector(0, 200, 0), new Vector(0, -575, 0), q);
        c.TakeSpellEffect(vs);
        vs.Destroy();
        Assert.True(c.IsInState("Wobbling"));
        Assert.True(((Harry)h).bPlayedFirstColumnWobbleSpeech);
        // Quirrell where the column falls (its yaw + 16384), within 250
        var r = c.Rotation; r.Yaw += 16384;
        var spot = c.Location + r.Vector() * 150f; spot.Z = q.Location.Z;
        Assert.True(w.FarMoveActor(q, spot, false, false), "Quirrell into the fall");
        var flip = Spell<spellFlip>(w, c.Location + new Vector(0, 200, 0), new Vector(0, -500, 0), h);
        c.TakeSpellEffect(flip);
        flip.Destroy();
        Assert.True(c.IsInState("isFalling"));
        Assert.Equal(ESpellType.SPELL_None, c.eVulnerableToSpell);
        for (int i = 0; i < 120 && !c.bDeleteMe; i++) Run(w, 1);
        Assert.True(c.bDeleteMe);
        Run(w, 2);
        Assert.Equal(70, q.Health);
        Assert.Equal(5, q.NumColumnsLeft);
        Assert.True(w.AllActors<ColumnShard>().Any());

        var g = (Hub5Gargoyle)w.FindActor("Hub5Gargoyle0");
        for (int k = 1; k <= 3; k++)
        {
            var s = Spell<spellVoldemortStraight>(w, g.Location + new Vector(0, 200, 0), new Vector(0, -575, 0), q);
            g.TakeSpellEffect(s);
            s.Destroy();
            if (k < 3) Assert.Equal(k == 1 ? "HProps.voldChallengeBrokeGargoyle2Mesh" : "HProps.voldChallengeBrokeGargoyle3Mesh", g.Mesh.Path);
        }
        Assert.True(g.bDeleteMe);
    }

    /// <summary>
    /// Phase two at 40 health: the mid-game event, every Hub5Column disintegrates; the volleys alternate with a
    /// tracking spell.
    /// </summary>
    [SkippableFact]
    public void QuirrellPhaseTwoBringsTheColumnsDownAndTracks()
    {
        var w = LoadFinal(out var h);
        var q = w.AllActors<BossQuirrel>().Single();
        PlaceInMirrorRoom(w, h);
        q.Trigger(null, null);
        q.Health = 50;
        q.HandleHitByColumn();
        bool tracking = false;
        for (int i = 0; i < 60 * 40; i++)
        {
            Run(w, 1);
            tracking |= w.AllActors<spellVoldemortTracking>().Any();
        }
        Assert.False(q.bBattlePhaseOne);
        Assert.Empty(w.AllActors<Hub5Column>().Where(c => !c.bDeleteMe));
        Assert.True(tracking, "no tracking spell in phase two");
    }

    /// <summary>
    /// The end: at 0 health Quirrell dies (+60 house points), his defeated event starts the GotoStoryBook cut scene,
    /// which triggers storybook 6 and then the change to snapes_office.
    /// </summary>
    [SkippableFact]
    public void QuirrellDefeatedEndsTheLevelIntoSnapesOffice()
    {
        var w = LoadFinal(out var h);
        var q = w.AllActors<BossQuirrel>().Single();
        PlaceInMirrorRoom(w, h);
        q.Trigger(null, null);
        int points = h.numHousePointsGryffindor;
        q.Health = 10;
        q.HandleHitByColumn();
        var events = new List<string>();
        for (int i = 0; i < 60 * 120 && Hp1LevelFlow.PendingTravel(w) == null; i++)
        {
            Run(w, 1);
            events.AddRange(Customs(w));
        }
        _o.WriteLine(string.Join(" | ", events.Where(e => e.StartsWith("StoryBook") || e.StartsWith("ChangeLevel"))));
        Assert.Equal(points + 60, h.numHousePointsGryffindor);
        Assert.Contains(events, e => e.StartsWith(Hp1LevelFlow.StoryBookEvent + ":6"));
        Assert.Equal("snapes_office", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The block room: triggered, Quirrell (Flip) pauses, shoots straight spells at a visible Harry off his line, and
    /// Flipendos a block that has been pushed out of its start row.
    /// </summary>
    [SkippableFact]
    public void QuirrellFlipShootsHarryAndPushesBlocksBack()
    {
        var w = LoadFinal(out var h);
        var q = w.AllActors<BossQuirrelFlip>().Single();
        Assert.Equal(4, q.aFlipBlock.Count(b => b != null));
        Assert.NotNull(q.aBlockEndPos);
        // Harry in view across the block room, a block pushed toward Quirrell's end
        Assert.True(w.FarMoveActor(h, new Vector(-1536f, -900f, 60f), false, false), "Harry into the block room");
        var block = (Mover)q.aFlipBlock[1];
        block.SetLocation(block.Location + new Vector(0f, -192f, 0f));
        q.Trigger(null, null);
        var states = new List<string> { q.GetStateName().Text };
        bool flipCast = false, straightCast = false;
        for (int i = 0; i < 60 * 40; i++)
        {
            Run(w, 1);
            var n = q.GetStateName().Text;
            if (states[^1] != n) states.Add(n);
            flipCast |= w.AllActors<spellFlip>().Any(s => s.Instigator == q);
            straightCast |= w.AllActors<spellVoldemortStraight>().Any(s => s.Instigator == q);
        }
        _o.WriteLine(string.Join(" > ", states.Take(20)) + $" flip {flipCast} straight {straightCast} visible {q.bHarryVisible}");
        Assert.Contains("statePause", states);
        Assert.True(flipCast || straightCast);
        Assert.True(states.Contains("stateShootBlock") || states.Contains("stateShootHarry"));
    }

    /// <summary>
    /// The mirror's warp zones (Engine.WarpZoneInfo): the three load as WarpZoneInfo, link by ThisTag/OtherSideURL
    /// (TheRealMirrorWarpZone ↔ MirroredRoomForStoner, its destination list), and carry their WarpCoords from the map;
    /// Warp after UnWarp with the same coords returns the point. The shake trigger shakes Harry's view.
    /// </summary>
    [SkippableFact]
    public void MirrorWarpZonesLinkUp()
    {
        var w = LoadFinal(out var h);
        var zones = w.AllActors<WarpZoneInfo>().ToList();
        Assert.Equal(3, zones.Count);
        var real = zones.Single(z => z.ThisTag == "TheRealMirrorWarpZone");
        var mirrored = zones.Single(z => z.ThisTag == "MirroredRoomForStoner");
        Assert.Same(mirrored, real.OtherSideActor);
        _o.WriteLine("dest: " + string.Join(",", real.Destinations.Select(d => d == null ? "null" : "[" + d + "]")));
        Assert.Equal(8, real.numDestinations);   // the original loop sets 8 on the first empty slot (as written)
        foreach (var z in zones) _o.WriteLine($"{z.ObjectName} {z.ThisTag} → {z.OtherSideURL} ({z.OtherSideActor?.ObjectName}) X {z.WarpCoords.XAxis} O {z.WarpCoords.Origin}");
        Assert.True(real.WarpCoords.XAxis.Size() > 0.5f, "WarpCoords not loaded");
        var p = new Vector(100f, 200f, 30f); var v = new Vector(1f, 0f, 0f); var r = new Rotator(0, 1000, 0);
        real.UnWarp(ref p, ref v, ref r);
        real.Warp(ref p, ref v, ref r);
        Assert.True((p - new Vector(100f, 200f, 30f)).Size() < 0.1f, "Warp∘UnWarp " + p);
        real.Trigger(null, null);
        Assert.Equal("TheRealHarryPotter", real.OtherSideURL);

        var shake = w.AllActors<TriggerShakeCamera>().Single();
        shake.Trigger(null, null);
        Assert.True(h.shaketimer > 0f);
    }
}
