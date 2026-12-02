using HP.Game.HP1;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.HProps;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// The magic agent's ports on the real Lev_Tut1 through the real input path (docs/specs/hp1-magic.md): pickups and
/// counters, the HUD through the Canvas port, casting at a knight, the Flipendo lesson. Skip without HP1 data.
/// </summary>
public class MagicTests
{
    readonly ITestOutputHelper _out;
    public MagicTests(ITestOutputHelper o) { _out = o; }

    [SkippableFact]
    public void HarryGetsWandHudAndDudSpellAtBeginPlay()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var wand = Assert.IsType<baseWand>(h.Weapon);
        Assert.Same(h, wand.Owner);
        Assert.False(wand.bHidden);
        Assert.Equal(typeof(spelldud), wand.curSpell);
        var hud = Assert.IsType<HPHud>(h.myHUD);
        Assert.Same(h, hud.Owner);
        MagicHarness.Run(w, 1);
        Assert.NotNull(hud.BeanItem);
        Assert.NotNull(hud.PointItem);
        Assert.NotNull(hud.StarItem);
        Assert.NotNull(hud.SeedItem);
    }

    [SkippableFact]
    public void HousePointsKeepSlytherinAheadWithTheOriginalDraws()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var rng = new SimRandom { State = w.Random.State };
        h.AddHousePoints(5);
        int sly = 5 + rng.RandMax(5) + 1;
        int huf = (int)(5f * (0.5f + rng.FRand() * 0.2f));
        int rav = (int)(5f * (0.7f + rng.FRand() * 0.2f));
        Assert.Equal(5, h.getNumHousePointsHarry());
        Assert.Equal(5, h.getNumHousePointsGryffindor());
        Assert.Equal(sly, h.getNumHousePointsSlytherin());
        Assert.Equal(huf, h.getNumHousePointsHufflePuff());
        Assert.Equal(rav, h.getNumHousePointsRavenclaw());
        Assert.Equal(rng.State, w.Random.State);
    }

    [SkippableFact]
    public void BeanIsCollectedFliesToTheHudAndCounts()
    {
        var w = MagicHarness.LoadTut1(out var h);
        MagicHarness.Run(w, 2);
        var bean = (Jellybean)w.FindActor("BlueJellyBean3");
        Assert.True(bean.IsInState("beano"));
        var hud = (HPHud)h.myHUD;
        MagicHarness.Place(w, h, bean.Location + new Vector(40f, 0f, 30f), 32768);
        w.Events.Clear();
        int collectedAt = -1;
        var sounds = new List<string>();
        for (int i = 0; i < 60 && !bean.bDeleteMe; i++)
        {
            MagicHarness.Run(w, 1);
            sounds.AddRange(w.Events.Where(e => e.Kind == SimEventKind.PlaySound).Select(e => e.Asset));
            if (collectedAt < 0 && h.numBeans > 0) collectedAt = i;
        }
        _out.WriteLine($"collected at tick {collectedAt}, bean deleted {bean.bDeleteMe}, sounds: {string.Join(", ", sounds)}");
        Assert.Equal(1, h.numBeans);
        Assert.True(bean.bDeleteMe);
        Assert.Contains("HPSounds.magic_sfx.pickups.pickup11", sounds);
        Assert.True(hud.BeanItem.duration > 4f);

        // The HUD slides the bean counter in and draws it with its value through the Canvas port.
        MagicHarness.Run(w, 30);
        var rec = new RecordingCanvas();
        var canvas = new Canvas(rec, 640, 480);
        hud.PostRender(canvas);
        Assert.Contains(rec.Tiles, t => t.Tex == "HPMenu.Icons.beancounter" && t.X == 640 - 160);
        Assert.Contains(rec.Texts, t => t.Text == "1");
        Assert.Contains(rec.Tiles, t => t.Tex == "HPBase.Icons.HarryBarFull");
    }

    [SkippableFact]
    public void HudSubtitleIsCentredInTheCutSceneBorder()
    {
        var w = MagicHarness.LoadTut1(out var h);
        h.ReceiveIconMessage(ObjRef.None, "Hello Harry", 2f);
        var hud = (HPHud)h.myHUD;
        var rec = new RecordingCanvas();
        var canvas = new Canvas(rec, 640, 480);
        for (int i = 0; i < 40; i++) { MagicHarness.Run(w, 1); rec.Texts.Clear(); hud.PostRender(canvas); }
        var t = Assert.Single(rec.Texts, x => x.Text == "Hello Harry");
        Assert.Equal("HPBase.MedInkFont", t.Font);               // LocalIconMessageFont for INT
        Assert.Equal((640 - 11 * 8) / 2, (int)t.X);            // centred: (SizeX - w) / 2
        Assert.True(hud.Render.CutSceneBoarderOffset > 55f);     // slides towards SizeY/8 = 60
        MagicHarness.Run(w, 120);
        Assert.False(hud.curIconMessage.valid);
    }

    /// <summary>Harry 150 units from Knight0, facing it, camera 200 behind and 60 above (as the trace harness places it).</summary>
    static (World w, Harry h, Knight k) AtKnight()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var knight = (Knight)w.FindActor("Knight0");
        var toStart = Tut1.StartLocation - knight.Location; toStart.Z = 0f;
        var dir = toStart.SafeNormal();
        var spot = new Vector(knight.Location.X + dir.X * 150f, knight.Location.Y + dir.Y * 150f, Tut1.StartLocation.Z);
        int yaw = MagicHarness.YawTo(spot, knight.Location);
        MagicHarness.Place(w, h, spot, yaw);
        var cam = h.Cam;
        w.FarMoveActor(cam, new Vector(spot.X + dir.X * 200f, spot.Y + dir.Y * 200f, spot.Z + 60f), false, true);
        cam.Rotation = new Rotator(0, yaw, 0);
        MagicHarness.Run(w, 5);
        return (w, h, knight);
    }

    /// <summary>Hold the cast button for <paramref name="hold"/> ticks, release, run <paramref name="after"/> ticks.</summary>
    static List<baseSpell> Cast(World w, Harry h, int hold, int after, List<string> sounds)
    {
        var spells = new List<baseSpell>();
        Step(w, new InputFrame { ExecAltFire = true, bAltFire = 1 }, spells, sounds);
        for (int i = 1; i < hold; i++) Step(w, new InputFrame { bAltFire = 1 }, spells, sounds);
        for (int i = 0; i < after; i++) Step(w, default, spells, sounds);
        return spells;
    }

    static void Step(World w, InputFrame f, List<baseSpell> spells, List<string> sounds)
    {
        MagicHarness.Run(w, 1, f);
        foreach (var s in w.Actors.OfType<baseSpell>()) if (!spells.Contains(s)) spells.Add(s);
        sounds.AddRange(w.Events.Where(e => e.Kind == SimEventKind.PlaySound).Select(e => e.Asset));
    }

    [SkippableFact]
    public void CastingAtALevTut1KnightFizzles()
    {
        // Lev_Tut1's knights are placed with bProjTarget = False: the reticle cannot lock on, the wand picks the spell
        // of the reticle itself (SPELL_None → spellnone, bUseNoSpell), which lives 0.3 s (spellnone.default.LifeSpan).
        var (w, h, knight) = AtKnight();
        Assert.False(knight.bProjTarget);
        var sounds = new List<string>();
        var spells = Cast(w, h, 30, 90, sounds);
        var spell = Assert.Single(spells);
        Assert.IsType<spellnone>(spell);
        Assert.True(spell.bDeleteMe);
        Assert.Contains("HPSounds.magic_sfx.spell_dud", sounds);            // spellnone.CastSound
        Assert.Contains("HPSounds.magic_sfx.pickups.spell_build_nl2", sounds);
        Assert.True(knight.IsInState("idle"));
        Assert.True(h.IsInState("PlayerWalking"));
        Assert.Null(h.rectarget?.bDeleteMe == false ? h.rectarget : null);
    }

    [SkippableFact]
    public void FlipendoLocksOnATargetableKnightAndKnocksIt()
    {
        // With the class default bProjTarget (True) the reticle locks on: Knight.eVulnerableToSpell = SPELL_Flipendo.
        var (w, h, knight) = AtKnight();
        knight.bProjTarget = true;
        Unported.Reset();
        var sounds = new List<string>();
        var spells = Cast(w, h, 30, 0, sounds);
        Assert.True(h.IsInState("playeraiming"));
        Assert.Same(knight, h.rectarget.Victim);
        Assert.Equal(typeof(spellFlip), ((baseWand)h.Weapon).curSpell);
        Assert.Contains("HPSounds.magic_sfx.pickups.spell_target_nl3", sounds);  // Target.StartSound on lock
        bool wobbled = false;
        for (int i = 0; i < 120 && !wobbled; i++)
        {
            Step(w, default, spells, sounds);
            wobbled = knight.IsInState("stateWobble");
        }
        for (int i = 0; i < 5; i++) Step(w, default, spells, sounds);   // the wobble's state code runs on the knight's next tick
        var flip = Assert.Single(spells.OfType<spellFlip>());
        Assert.True(wobbled, "the knight did not wobble");
        Assert.True(flip.bDeleteMe);
        Assert.Contains(sounds, s => s.StartsWith("HPSounds.Hub1_sfx.Armour_Clinks_0"));
        Assert.Contains(sounds, s => s.StartsWith("HPSounds.Har_inc."));      // spellFlip.PlayIncantateSound
    }

    [SkippableFact]
    public void SavePointRequestsASaveAndTopsUpHealth()
    {
        // The savepoint port waits in work/scratch/magic/pending/savepoint.cs until the scaffolding is regenerated.
        Skip.If(typeof(savepoint).GetField("SaveGameEvent") == null, "savepoint port pending (regeneration)");
        var w = MagicHarness.LoadTut1(out var h);
        var book = (savepoint)h.Spawn(typeof(savepoint), null, default, h.Location + new Vector(200f, 0f, 0f));
        Assert.NotNull(book);
        MagicHarness.Run(w, 70);                                  // the 1 s timer: Harry is far → active
        h.lifePotions = 1f;
        w.Events.Clear();
        var events = new List<SimEvent>();
        w.FarMoveActor(h, book.Location, false, true);
        for (int i = 0; i < 5 && !book.bDeleteMe; i++) { MagicHarness.Run(w, 1); events.AddRange(w.Events); }
        if (!book.bDeleteMe) book.Touch(h);                        // the book may be off the walkable floor: touch directly
        events.AddRange(w.Events);
        Assert.True(book.bDeleteMe);
        Assert.Contains(events, e => e.Kind == SimEventKind.Custom && e.Asset == "SaveGame");
        Assert.Equal(h.MaxLifePotions / 2f, h.lifePotions);
    }

    [SkippableFact]
    public void LessonJudgesAPerfectStrokeAsFullMarks()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        slt.Trigger(h, h);
        Assert.True(h.IsInState("SpellLearning"));
        Assert.True(slt.IsInState("Template"));
        Assert.Contains(typeof(spellFlip), ((baseWand)h.Weapon).spellList);
        int t = 0;
        while (!slt.IsInState("Draw") && t++ < 60 * 30) MagicHarness.Run(w, 1);
        Assert.True(slt.IsInState("Draw"), "never reached Draw");
        _out.WriteLine($"Draw after {t} ticks; popup {((baseHud)h.myHUD).curPopup?.GetType().Name}");
        // A perfect stroke: the expanded pattern itself, written where Draw.Tick would record it.
        var pts = new List<(float X, float Y)>();
        HP.Fx.Gestures.GestureMatch.ExpandPattern(GestureLibrary.Get(slt.SpellGesture), pts);
        for (int i = 0; i < pts.Count; i++) slt.DrawnPoints[i] = new Vector(pts[i].X, pts[i].Y, 0f);
        slt.bStartedDrawing = true;
        slt.TimeDrawn = 1f;
        MagicHarness.Run(w, 1);       // release (not holding the cast button) → Judge
        Assert.True(slt.IsInState("Judge"));
        Assert.Equal(1f, slt.Success);
        Assert.Equal(1f, h.LessonScore);
        int before = h.getNumHousePointsHarry();
        t = 0;
        while (!slt.IsInState("Template") && t++ < 60 * 40) MagicHarness.Run(w, 1);
        Assert.True(slt.IsInState("Template"), "did not go on to the next level");
        Assert.Equal(1, slt.LessonLevel);
        Assert.Equal(before + 5, h.getNumHousePointsHarry());   // iNumHousePoints[0] = 5
    }

    [SkippableFact]
    public void LessonRecordsAMouseStrokeAndScoresIt()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        slt.Trigger(h, h);
        int t = 0;
        while (!slt.IsInState("Draw") && t++ < 60 * 30) MagicHarness.Run(w, 1);
        // Hold the cast button and move the mouse right, then down, for one second each, then release.
        MagicHarness.Run(w, 60, new InputFrame { bAltFire = 1, aMouseX = 600f });
        MagicHarness.Run(w, 60, new InputFrame { bAltFire = 1, aMouseY = -600f });
        MagicHarness.Run(w, 1);
        Assert.True(slt.IsInState("Judge"));
        int recorded = slt.DrawnPoints.Count(p => p.Z != -1f);
        _out.WriteLine($"recorded {recorded} points, score {slt.Success}, wand ({slt.WandX}, {slt.WandY})");
        Assert.InRange(recorded, 50, 500);
        Assert.InRange(slt.Success, 0f, 0.99f);
        Assert.Equal(slt.Success, h.LessonScore);
        // Level 0 failed → Quirrell repeats the lesson (back to Template, still level 0).
        t = 0;
        while (!slt.IsInState("Template") && t++ < 60 * 40) MagicHarness.Run(w, 1);
        if (slt.Success < slt.PassMark[0]) Assert.Equal(0, slt.LessonLevel);
    }
}
