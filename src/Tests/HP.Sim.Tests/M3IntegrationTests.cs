using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M3 integration follow-ups (work/BRIEF_M3_INTEGRATE.md): the first-frame rule in World.BeginPlay, FarMoveActor touch
/// notification, PlayerPawn screen fade, Actor.Shadow, spell damage on damage-triggered movers.
/// </summary>
public class M3IntegrationTests
{
    readonly ITestOutputHelper _o;
    public M3IntegrationTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;

    static World Empty()
    {
        var w = new World { LevelId = "test" };
        w.CreateLevelInfo();
        return w;
    }

    static T Add<T>(World w, T a, Vector loc) where T : Actor
    {
        a.ObjectName = typeof(T).Name + w.Actors.Count;
        a.Location = loc;
        return w.AddLevelActor(a);
    }

    /// <summary>
    /// First-frame rule (docs/specs/hp1-cutscenes.md §6): no actor present after the load ticks in the first frame
    /// (the clock advances); from the second frame on everything ticks; an actor spawned after the load ticks at once.
    /// </summary>
    [Fact]
    public void FirstFrameAfterLoadTicksNoLoadedActor()
    {
        var w = Empty();
        var a = Add(w, new TestActor(), Vector.Zero);
        w.BeginPlay();
        w.Tick(Dt);
        Assert.Equal(0, a.Ticks);
        Assert.Equal(Dt, w.Level.TimeSeconds, 6);
        var s = (TestActor)w.SpawnActor(typeof(TestActor), null, default, new Vector(100f, 0f, 0f), default, null);
        w.Tick(Dt);
        Assert.Equal(1, a.Ticks);
        Assert.Equal(1, s.Ticks);
    }

    /// <summary>
    /// ULevel::FarMoveActor (Engine.dll!0xa9ac0) calls CheckEncroachment(..., bTouchNotify = 1) unless bTest/bNoCheck,
    /// so a teleport into a trigger touches it — HP.Sim does the same (the story agent's teleports used bNoCheck).
    /// </summary>
    [Fact]
    public void FarMoveActorTouchesUnlessNoCheck()
    {
        var w = Empty();
        var trig = Add(w, new TestActor(), Vector.Zero);
        var mover = Add(w, new TestActor(), new Vector(500f, 0f, 0f));
        w.BeginPlay();
        Assert.True(w.FarMoveActor(mover, new Vector(5f, 0f, 0f)));
        Assert.Equal(1, trig.Touches);
        Assert.Equal(1, mover.Touches);
        Assert.Contains(trig, mover.Touching);
        // Faithful quirk: CheckEncroachment's UnTouch test (IsOverlapping) runs before the actor is moved, so a
        // teleport away does not untouch at once (the next MoveActor does).
        Assert.True(w.FarMoveActor(mover, new Vector(500f, 0f, 0f)));
        Assert.Contains(trig, mover.Touching);
        Assert.True(w.FarMoveActor(mover, new Vector(500f, 0f, 0f)));
        Assert.DoesNotContain(trig, mover.Touching);
        Assert.True(w.FarMoveActor(mover, new Vector(5f, 0f, 0f), false, true));   // bNoCheck: no touch
        Assert.Equal(1, trig.Touches);
    }

    /// <summary>Engine.PlayerPawn.ClientFadeOut/ClientFadeIn + ViewFlash, now on HP.Sim's PlayerPawn.</summary>
    [Fact]
    public void PlayerPawnFadesOutAndIn()
    {
        var p = new PlayerPawn();
        p.ClientFadeOut(Vector.Zero, 0.5f);
        for (int i = 0; i < 60; i++) p.ViewFlash(Dt);
        Assert.Equal(-1f, p.ConstantGlowFog.W);
        Assert.InRange(p.FlashFog.W, 0f, 0.01f);
        p.ClientFadeIn(Vector.Zero, 0.5f);
        for (int i = 0; i < 90; i++) p.ViewFlash(Dt);
        Assert.Equal(0f, p.ConstantGlowFog.W);
        Assert.Equal(1f, p.FlashFog.W);
    }

    /// <summary>Lev_Tut1: Harry and the characters store their blob shadows in Actor.Shadow, owned by them.</summary>
    [SkippableFact]
    public void CharactersKeepTheirShadow()
    {
        var w = MagicHarness.LoadTut1(out var h);
        Assert.NotNull(h.Shadow);
        Assert.Equal("HarryShadow", h.Shadow.GetType().Name);
        Assert.Same(h, h.Shadow.Owner);
        var npc = w.AllActors<baseChar>().First();
        Assert.NotNull(npc.Shadow);
        Assert.Same(npc, npc.Shadow.Owner);
    }

    /// <summary>
    /// Engine.Projectile.HitWall → Engine.Mover.TakeDamage: a spell hitting a bDamageTriggered mover with Damage ≥
    /// DamageThreshold triggers it (Lev_Tut1 has none; Mover31 is made damage-triggered here); below the threshold
    /// nothing happens.
    /// </summary>
    [SkippableFact]
    public void SpellHittingADamageTriggeredMoverTriggersIt()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var d = (Mover)w.FindActor("Mover31");
        Assert.False(d.bInterpolating);
        d.bDamageTriggered = true;
        d.DamageThreshold = 10f;
        var weak = (spellFlip)h.Spawn(typeof(spellFlip), h, default, h.Location + new Vector(0f, 0f, 200f));
        Assert.Equal(5f, weak.Damage);                       // HPBase.baseSpell.default.Damage
        weak.HitWall(new Vector(1f, 0f, 0f), d);
        Assert.True(weak.bDeleteMe);
        MagicHarness.Run(w, 1);
        Assert.False(d.bInterpolating);
        d.DamageThreshold = 5f;
        var spell = (spellFlip)h.Spawn(typeof(spellFlip), h, default, h.Location + new Vector(0f, 0f, 200f));
        spell.HitWall(new Vector(1f, 0f, 0f), d);
        MagicHarness.Run(w, 1);
        Assert.True(d.bInterpolating);
        Assert.True(spell.IsRelevantToMover());
        Assert.False(((Projectile)h.Spawn(typeof(spellnone), h, default, h.Location + new Vector(0f, 0f, 200f))).IsRelevantToMover());
    }
}

/// <summary>Engine.Actor.TraceTexture (AActor::execTraceTexture !0x7ab60 + the coplanar polygon lookup !0xfe8b0).</summary>
public class M3TraceTextureTests
{
    readonly ITestOutputHelper _o;
    public M3TraceTextureTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Lev_Tut1: the beans run starts on a carpet (HP_Dungeon.Floor.Carp_D, FOOTSTEP_Rug — the original plays
    /// HAR_foot_rug*) laid coplanar over the wood floor whose node the line check reports; the knight hall is stone.
    /// </summary>
    [SkippableFact]
    public void TraceTextureFindsTheFloorPolygon()
    {
        var w = MagicHarness.LoadTut1(out var h);
        (Vector At, string Tex, EFootstepSound Step)[] cases =
        {
            (new Vector(3135, -4576.8f, 476.5f), "HP_Dungeon.Floor.Carp_D", EFootstepSound.FOOTSTEP_Rug),
            (new Vector(3135, -4900, 470), "HP_Dungeon.Floor.Carp_D", EFootstepSound.FOOTSTEP_Rug),
            (new Vector(-560, -1238, -290), "HP_Basic.Floor.Hogfloor_B", EFootstepSound.FOOTSTEP_Stone),
        };
        foreach (var c in cases)
        {
            w.FarMoveActor(h, c.At, false, true);
            var tex = h.TraceTexture(h.Location + new Vector(0f, 0f, -128f), h.Location, out int flags);
            _o.WriteLine($"{c.At}: {tex} flags={flags:x} {h.TextureFootstepSound(tex)}");
            Assert.Equal(c.Tex, tex.Path, ignoreCase: true);
            Assert.Equal(c.Step, h.TextureFootstepSound(tex));
        }
        // Nothing below within 128: None, Flags 0.
        w.FarMoveActor(h, new Vector(3135, -4576.8f, 476.5f), false, true);
        Assert.True(h.TraceTexture(h.Location + new Vector(0f, 0f, -1f), h.Location, out int f0).IsNone);
        Assert.Equal(0, f0);
    }
}

/// <summary>Lev_Tut1 classes ported in the integration round: HPBase.SpawnThingy, HPBase.WarnTrigger + baseWarning.</summary>
public class M3Tut1TriggerPortTests
{
    readonly ITestOutputHelper _o;
    public M3Tut1TriggerPortTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// The jumping help: event HelpWithJumping → Dispatcher6 → WarnTrigger3/4/2 (0 s, +3 s, +3 s) → baseWarning popups
    /// on Harry's HUD with ingame_help_02..04, 6 s each, drawn centred at the top on the leftPanel tile; the triggers
    /// fire once only.
    /// </summary>
    [SkippableFact]
    public void WarnTriggersShowTheJumpingHelpOnce()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var hud = (baseHud)h.myHUD;
        h.TriggerEvent("HelpWithJumping", h, h);
        MagicHarness.Run(w, 2);
        var p1 = Assert.IsType<baseWarning>(hud.curPopup);
        Assert.Equal("ingame_help_02", p1.DisplayKey);
        Assert.InRange(p1.LifeSpan, 5.9f, 6f);
        MagicHarness.Run(w, 180);
        Assert.Equal("ingame_help_03", Assert.IsType<baseWarning>(hud.curPopup).DisplayKey);
        MagicHarness.Run(w, 180);
        var p3 = Assert.IsType<baseWarning>(hud.curPopup);
        Assert.Equal("ingame_help_04", p3.DisplayKey);
        Assert.True(p1.bDeleteMe);                        // 6 s after it appeared

        var rec = new RecordingCanvas();
        p3.Draw(new HP.Game.HP1.Engine.Canvas(rec, 640, 480));
        var text = Assert.Single(rec.Texts);
        Assert.Equal("<ingame_help_04>", text.Text);
        Assert.Equal("HPBase.HugeInkFont", text.Font);   // INT: LocalBigFont fits
        var tile = Assert.Single(rec.Tiles);
        Assert.Equal("HPBase.Icons.leftPanel", tile.Tex);
        Assert.Equal(8f, tile.Y);
        Assert.Equal(320f - text.Text.Length * 8 / 2f, text.X, 3);

        // bTriggerOnceOnly: Touch is disabled, the event does nothing more.
        h.TriggerEvent("HelpWithJumping", h, h);
        MagicHarness.Run(w, 400);
        Assert.Same(p3, hud.curPopup);
        MagicHarness.Run(w, 60);
        Assert.True(p3.bDeleteMe);
    }

    /// <summary>
    /// WizardCardCut's TRIGGER SpawnWizardCard → SpawnThingy0 spawns its HProps.WCDumbldore at its location; a spawner
    /// of jellybeans with bDirectional shoots the bean out along its rotation ((64..127, 0, 40) × fVelocityModifier).
    /// </summary>
    [SkippableFact]
    public void SpawnThingySpawnsTheCardAndShootsBeans()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var st = (SpawnThingy)w.FindActor("SpawnThingy0");
        h.TriggerEvent("SpawnWizardCard", h, h);
        var card = w.AllActors<HP.Game.HP1.HProps.WCDumbldore>().Single();
        // At its location; ULevel::SpawnActor's FindSpot lifts the 30-high card out of the floor (M3 finish).
        Assert.Equal(st.Location.X, card.Location.X);
        Assert.Equal(st.Location.Y, card.Location.Y);
        Assert.InRange(card.Location.Z - st.Location.Z, 0f, 12f);

        st.SpawnClass = typeof(HP.Game.HP1.HProps.BlueJellyBean);
        st.SpawnTag = "ShotBean";
        st.bDirectional = true;
        st.fVelocityModifier = 2f;
        st.Rotation = new Rotator(0, 16384, 0);          // facing +Y
        st.Trigger(h, h);
        var bean = w.AllActors<HP.Game.HP1.HProps.Jellybean>("ShotBean").Single();
        _o.WriteLine($"bean velocity {bean.Velocity}");
        Assert.InRange(bean.Velocity.Y, 128f - 0.01f, 254f + 0.01f);
        Assert.InRange(Math.Abs(bean.Velocity.X), 0f, 0.05f);
        Assert.Equal(80f, bean.Velocity.Z, 3);
    }
}
