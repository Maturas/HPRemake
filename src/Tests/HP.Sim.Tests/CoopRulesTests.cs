using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Co-op rules after the owner's online test (2026-11-12, work/BRIEF_COOP_FIXES.md C1–C3, docs/specs/coop-rules.md),
/// with three players: players 2/3 hidden, non-colliding and without input while player 1 is in a cut scene, placed
/// beside him afterwards (also after a snapshot restore); cut-scene / level-change / closing-mover volumes wait for the
/// whole party.
/// </summary>
public partial class CoopRulesTests
{
    readonly ITestOutputHelper _o;
    public CoopRulesTests(ITestOutputHelper o) { _o = o; }

    const float Dt = 1f / 60f;

    [Fact]
    public void Hp2ExitWaitsForRotatedVolumeThenAcceptsGuestTouch()
    {
        var world = new World { EngineVersion = 79 };
        var level = world.CreateLevelInfo();
        var lead = new HP.Game.HP2.hgame.harry
        {
            XLevel = world, Level = level, PlayerIndex = 0, bIsPlayer = true, bCollideActors = true,
            Health = 100, Location = new Vector(180f, 0f, 0f), CollisionRadius = 20f
        };
        var guest = new HP.Game.HP2.hgame.harry
        {
            XLevel = world, Level = level, PlayerIndex = 1, bIsPlayer = true, bCollideActors = true,
            Health = 100, CollisionRadius = 20f
        };
        level.PlayerHarryActor = lead;
        var exit = new HP.Game.HP2.hgame.TriggerChangeLevel
        {
            XLevel = world, Level = level, NewMapName = "NextMap", bInitiallyActive = true, bCollideActors = true,
            CollideType = ECollideType.CT_Box, CollisionWidth = 16f, CollisionRadius = 250f, CollisionHeight = 40f,
            Rotation = new Rotator(0, 16384, 0)
        };
        world.Actors.AddRange(new Actor[] { lead, guest, exit });
        exit.GotoState("Waiting");

        exit.BeginTouch(guest);
        Assert.True(world.WaitingForParty(guest));
        Assert.Empty(level.NextURL);

        lead.Location = new Vector(0f, 290f, 0f);
        world.CoopSync();
        Assert.Equal("NextMap", level.NextURL);
        Assert.False(world.WaitingForParty(guest));
    }

    static SimHost Tut1Host(int players)
    {
        var w = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1");
        w.BeginPlay();
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s));
        return host;
    }

    [SkippableFact]
    public void GuestPickupsCreditThePartyCounters()
    {
        var host = Tut1Host(2);
        var lead = (baseHarry)host.PawnOf(0);
        var guest = (baseHarry)host.PawnOf(1);
        int beans = lead.numBeans;
        int stars = lead.numStars;
        guest.AddBeans(3);
        guest.AddStars(1);
        lead.AddBeans(-1);
        Assert.Equal(beans + 2, lead.numBeans);
        Assert.Equal(stars + 1, lead.numStars);
        Assert.Equal(lead.numBeans, new HP.Game.HP1.HPMenu.BeansHudItem { PlayerHarry = guest }.GetValue());
        Assert.Equal(lead.numStars, new HP.Game.HP1.HPMenu.StarHudItem { PlayerHarry = guest }.GetValue());
    }

    [SkippableFact]
    public void OnlineCameraPitchSurvivesMovement()
    {
        var host = Tut1AfterIntro(1);
        var player = (baseHarry)host.PawnOf(0);
        var camera = player.Cam;
        host.World.SetOption(BaseCam.KeepOnlinePitchOption, true);
        camera.campitch = 1024;
        camera.HarrysPreviousPosition = player.Location - new Vector(1f, 0f, 0f);
        player.SmoothMouseY = 0f;
        camera.GeneralStationaryModeCamera(Dt, true);
        Assert.False(player.bStationary);
        Assert.Equal(1024, camera.campitch);
    }

    /// <summary>One tick: slot 0 idle, slots 1/2 pushing forward (ignored while hidden).</summary>
    static void StepWorld(World w, bool partnersPush = true)
    {
        w.SetInput(0, InputFrame.Empty);
        var push = partnersPush ? InputMapping.ToUE1(new DeviceInput { aForward = 1f }, Dt) : InputFrame.Empty;
        w.SetInput(1, push);
        w.SetInput(2, push);
        w.Tick(Dt);
    }

    static bool CutMode(baseHarry h) => (h.myHUD as baseHud)?.bCutSceneMode == true;

    static void AssertBeside(baseHarry lead, baseHarry p, ITestOutputHelper o, string what)
    {
        float d = (p.Location - lead.Location).Size2D();
        o.WriteLine($"{what}: {p.ObjectName} at {p.Location}, {d:0.0} from {lead.Location}, yaw {p.Rotation.Yaw} (lead {lead.Rotation.Yaw}), state {p.GetStateName()}");
        Assert.InRange(d, 20f, 250f);
        Assert.Equal(lead.Rotation.Yaw & 0xffff, p.Rotation.Yaw & 0xffff);
        Assert.False(p.bHidden);
        Assert.True(p.bCollideActors);
        Assert.False(p.bCoopCutHidden);
        Assert.True(p.IsInState("PlayerWalking"));
    }

    // ------------------------------------------------------------------------------------------------ C1/C2

    /// <summary>
    /// Lev_Tut1's level-start cut scene (CutScene4, 57 s) with three players: from the capture on, players 2/3 are
    /// hidden, collide with nothing and do not move although they push forward; player 1's scripted intro is bit-identical
    /// to the one-player run on every tick; at the release both stand beside Harry facing his way, walking. A snapshot
    /// taken mid-scene and restored into a fresh world (a reload) ends the same way.
    /// </summary>
    [SkippableFact]
    public void LevelStartCutSceneHidesPartnersAndPlacesThemBesideHarry()
    {
        var solo = Tut1Host(1);
        var host = Tut1Host(3);
        var w = host.World;
        var h1 = (baseHarry)host.PawnOf(0);
        var h2 = (baseHarry)host.PawnOf(1);
        var h3 = (baseHarry)host.PawnOf(2);
        var s1 = (baseHarry)solo.PawnOf(0);
        var intro = (CutScene)w.FindActor("CutScene4");
        int hiddenTicks = 0, firstCut = -1, mismatch = 0;
        Vector p2At = default;
        byte[] mid = null;
        int t = 0;
        for (; t < 9000 && (firstCut < 0 || CutMode(h1)); t++)
        {
            StepWorld(w);
            StepWorld(solo.World);
            if (s1.Location != h1.Location || s1.Rotation != h1.Rotation) mismatch++;
            if (!CutMode(h1)) continue;
            if (firstCut < 0) { firstCut = t; p2At = h2.Location; }
            hiddenTicks++;
            foreach (var p in new[] { h2, h3 })
            {
                Assert.True(p.bHidden, $"tick {t}: {p.ObjectName} visible");
                Assert.False(p.bCollideActors || p.bBlockActors || p.bBlockPlayers, $"tick {t}: {p.ObjectName} collides");
                Assert.True(host.IsCutSceneHidden(p.PlayerIndex));
            }
            Assert.True(host.InCutScene);
            Assert.InRange((h2.Location - p2At).Size2D(), 0f, 0.01f);
            if (t == 1500) mid = host.Snapshot();
        }
        StepWorld(w, false);   // the release takes effect in this tick's sync at the latest
        _o.WriteLine($"intro: cut-scene mode from tick {firstCut}, {hiddenTicks} ticks, ended at {t}; player 1 differs from the solo run on {mismatch} ticks");
        Assert.InRange(firstCut, 0, 10);
        Assert.True(hiddenTicks > 3000);
        Assert.Equal(0, mismatch);
        Assert.False(host.InCutScene);
        AssertBeside(h1, h2, _o, "after the intro");
        AssertBeside(h1, h3, _o, "after the intro");
        Assert.True((h2.Location - h3.Location).Size2D() > h2.CollisionRadius + h3.CollisionRadius - 0.5f);
        var end2 = h2.Location;
        // They walk again: 30 ticks of forward input move them.
        for (int i = 0; i < 30; i++) StepWorld(w);
        Assert.True((h2.Location - end2).Size2D() > 10f, "player 2 walks after the intro");

        // Reload: the mid-scene snapshot restored into a fresh world finishes the scene the same way.
        Assert.NotNull(mid);
        var w2 = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1");
        w2.BeginPlay();
        var host2 = new SimHost(w2) { PlayerClass = typeof(Harry) };
        host2.Restore(mid);
        var r1 = (baseHarry)host2.PawnOf(0);
        var r2 = (baseHarry)host2.PawnOf(1);
        Assert.True(r2.bHidden && r2.bCoopCutHidden);
        for (int i = 0; i < 9000 && CutMode(r1); i++) StepWorld(w2);
        StepWorld(w2);
        AssertBeside(r1, r2, _o, "after the restored intro");
        AssertBeside(r1, (baseHarry)host2.PawnOf(2), _o, "after the restored intro");
    }

    /// <summary>
    /// A player who joins while a cut scene runs starts hidden and is placed beside Harry when it ends.
    /// </summary>
    [SkippableFact]
    public void PlayerJoiningDuringACutSceneStartsHidden()
    {
        var host = Tut1Host(1);
        var w = host.World;
        var h1 = (baseHarry)host.PawnOf(0);
        for (int t = 0; t < 600; t++) StepWorld(w);
        Assert.True(CutMode(h1));
        Assert.True(host.AddPlayer(1));
        var h2 = (baseHarry)host.PawnOf(1);
        Assert.True(h2.bHidden && h2.bCoopCutHidden && !h2.bCollideActors);
        for (int t = 0; t < 9000 && CutMode(h1); t++) StepWorld(w);
        StepWorld(w);
        AssertBeside(h1, h2, _o, "late joiner after the intro");
    }

    /// <summary>
    /// LanJoin (b) regression (lead, 2026-11-13): a partner hidden by a cut scene that then starts a player-1-only
    /// section (a lesson) becomes a spectator; when the section ends it must be shown beside player 1 and walk — it was
    /// left frozen in CutIdleing ("phys5 breath") for good.
    /// </summary>
    [SkippableFact]
    public void PartnerHiddenByACutSceneThenSpectatingWalksAfterTheSection()
    {
        var host = Tut1AfterIntro(2);
        var w = host.World;
        var h1 = (baseHarry)host.PawnOf(0);
        var h2 = (baseHarry)host.PawnOf(1);
        var hud = (baseHud)h1.myHUD;
        hud.bCutSceneMode = true;           // a cut scene captures Harry …
        StepWorld(w);
        Assert.True(h2.bCoopCutHidden && h2.IsInState("CutIdleing"));
        w.BeginSoloSection("SpellLesson");  // … and starts a lesson
        Assert.True(h2.bSoloSpectator && !h2.bCoopCutHidden);
        for (int t = 0; t < 30; t++) StepWorld(w);
        hud.bCutSceneMode = false;
        w.EndSoloSection();
        for (int t = 0; t < 2; t++) StepWorld(w, false);
        AssertBeside(h1, h2, _o, "after cut scene + lesson");
        var at = h2.Location;
        for (int t = 0; t < 30; t++) StepWorld(w);
        Assert.True((h2.Location - at).Size2D() > 10f, "player 2 walks after the section");
    }

    /// <summary>
    /// LanJoin (b) as a sim run: Lev_Tut3, player 1 alone, player 2 joins during the arrival cut scene (CutScene5);
    /// whenever no cut scene and no solo section runs afterwards, player 2 is visible, collides and walks (never frozen).
    /// </summary>
    [SkippableFact]
    public void LateJoinerAcrossTheTut3ArrivalIsReleased()
    {
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut3");
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        var h1 = (baseHarry)host.PawnOf(0);
        int joinAt = 0;
        while (joinAt < 600 && !CutMode(h1)) { StepWorld(w); joinAt++; }   // the arrival scene (CutScene5) captures Harry
        for (int t = 0; t < 10; t++, joinAt++) StepWorld(w);
        bool cutAtJoin = CutMode(h1);
        Assert.True(cutAtJoin);
        Assert.True(host.AddPlayer(1));
        var h2 = (baseHarry)host.PawnOf(1);
        _o.WriteLine($"join at {joinAt}: player 1 cut-scene mode {cutAtJoin}, solo '{host.SoloSection}', player 2 hidden {h2.bHidden}");
        if (cutAtJoin) Assert.True(h2.bCoopCutHidden);
        int free = 0, frozen = 0, streak = 0, worst = 0;
        string last = "";
        for (int t = 0; t < 60 * 60; t++)
        {
            StepWorld(w);
            string s = $"cut {CutMode(h1)} solo '{host.SoloSection}' p1 {h1.GetStateName()} p2 {h2.GetStateName()} hidden {h2.bHidden}";
            if (s != last) { _o.WriteLine($"{joinAt + t}: {s}"); last = s; }
            if (CutMode(h1) || host.SoloSection != "") { streak = 0; continue; }
            free++;
            if (h2.bHidden || !h2.bCollideActors || h2.IsInState("CutIdleing")) { frozen++; worst = Math.Max(worst, ++streak); }
            else streak = 0;
        }
        _o.WriteLine($"{free} ticks without cut scene/section after the join, player 2 frozen on {frozen}");
        Assert.True(free > 0);
        Assert.InRange(worst, 0, 1);   // a release happens in the next tick's sync at the latest
    }

    // ------------------------------------------------------------------------------------------------ helpers

    /// <summary>Lev_Tut1 with three players, stepped past the intro (players 2/3 beside Harry).</summary>
    static SimHost Tut1AfterIntro(int players)
    {
        var host = Tut1Host(players);
        var w = host.World;
        var intro = (CutScene)w.FindActor("CutScene4");
        for (int t = 0; t < 9000 && (t < 100 || intro.bPlaying || CutMode((baseHarry)host.PawnOf(0))); t++) StepWorld(w, false);
        for (int t = 0; t < 30; t++) StepWorld(w, false);
        return host;
    }

    /// <summary>Puts a Harry at <paramref name="loc"/> (fitted by FindSpot) with touch notification, still, walking.</summary>
    static void PlaceAt(World w, baseHarry h, Vector loc)
    {
        // Away first so that arriving is a fresh touch, then FarMoveActor with checks (touches what it overlaps).
        Assert.True(w.FarMoveActor(h, loc, false, false), $"{h.ObjectName} does not fit at {loc}");
        h.Velocity = h.Acceleration = Vector.Zero;
    }

    // ------------------------------------------------------------------------------------------------ C3

    /// <summary>The classification of Lev_Tut1's touch volumes (docs/specs/coop-rules.md §3).</summary>
    [SkippableFact]
    public void Tut1TouchVolumesAreClassified()
    {
        var w = Tut1Host(1).World;
        CoopPartyKind K(string name) => World.CoopPartyGateKind(w.FindActor(name));
        Assert.Equal(CoopPartyKind.ClosingMover, K("Trigger19"));  // one-shot → TriggerToggle movers
        Assert.Equal(CoopPartyKind.None, K("Trigger2"));           // SpecialEvent
        Assert.Equal(CoopPartyKind.None, K("Trigger24"));          // Peeves' corridor trigger
        int cut = 0, none = 0;
        foreach (var c in w.AllActors<CutScene>())
            if (World.CoopPartyGateKind(c) == CoopPartyKind.CutScene) cut++; else none++;
        _o.WriteLine($"Lev_Tut1 cut scenes: {cut} party volumes, {none} not touch-started (or already played)");
        Assert.True(cut > 5);
        foreach (var m in w.AllActors<MusicEvent>()) Assert.Equal(CoopPartyKind.None, World.CoopPartyGateKind(m));
    }

    /// <summary>
    /// Lev_Tut1 Trigger19 (one-shot, toggles Mover19/Mover42 shut): with three players it holds while player 1 stands in
    /// it alone and while player 2 joins him; the moment player 3 arrives within the party margin the doors move. With
    /// one player they move at once (as the original).
    /// </summary>
    [SkippableFact]
    public void DoorClosesOnlyBehindTheWholeParty()
    {
        foreach (int players in new[] { 1, 3 })
        {
            var host = Tut1AfterIntro(players);
            var w = host.World;
            var trig = (Trigger)w.FindActor("Trigger19");
            var door = (Mover)w.FindActor("Mover19");
            var h1 = (baseHarry)host.PawnOf(0);
            bool Moved() => door.bInterpolating || door.KeyNum != 0;
            Assert.False(Moved());
            float r = trig.CollisionRadius;
            var center = trig.Location;
            PlaceAt(w, h1, center);
            for (int t = 0; t < 20; t++) StepWorld(w, false);
            _o.WriteLine($"{players}p: player 1 in Trigger19 → door moved {Moved()}, trigger collides {trig.bCollideActors}");
            if (players == 1) { Assert.True(Moved()); continue; }
            Assert.True(w.WaitingForParty(h1));
            Assert.False(Moved());
            var h2 = (baseHarry)host.PawnOf(1);
            var h3 = (baseHarry)host.PawnOf(2);
            Assert.True((h3.Location - center).Size2D() > r + h3.CollisionRadius + World.CoopPartyMargin, "player 3 starts away from the trigger");
            PlaceAt(w, h2, h1.Location + new Vector(0f, 50f, 0f));
            for (int t = 0; t < 20; t++) StepWorld(w, false);
            Assert.False(Moved());
            Assert.Contains(trig, w.Level.CoopHeldGates);
            // Player 3 just outside the trigger, inside the party margin: the held touch fires on the next tick.
            var dir = (h3.Location - center); dir.Z = 0f;
            dir = dir * (1f / dir.Size2D());
            PlaceAt(w, h3, center + dir * (r + h3.CollisionRadius + World.CoopPartyMargin * 0.5f));
            Assert.False(Moved());
            for (int t = 0; t < 2; t++) StepWorld(w, false);
            _o.WriteLine($"3p: player 3 at {(h3.Location - center).Size2D():0} from the trigger (radius {r}) → door moved {Moved()}");
            Assert.True(Moved());
            Assert.False(trig.bCollideActors);   // one-shot
            Assert.DoesNotContain(trig, w.Level.CoopHeldGates);
        }
    }

    /// <summary>
    /// Lead repro (Unity Client_PadMovesItsHarryOnTheHost, 2026-11-13): the host plays Lev_Tut1 alone for 600 ticks
    /// (the intro holds Harry), player 2 joins (with its own camera, as the Unity host gives it) and the host skips the
    /// cut scene line by line (CutScene.CutSkip every tick) until it ends; player 2 must then be shown, collide and walk.
    /// </summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateJoinerWalksAfterTheHostSkipsTheCutScene(bool ownCamera)
    {
        var host = Tut1Host(1);
        var w = host.World;
        var h1 = (baseHarry)host.PawnOf(0);
        for (int t = 0; t < 600; t++) StepWorld(w, false);
        Assert.True(CutMode(h1));
        Assert.True(host.AddPlayer(1));
        var h2 = (baseHarry)host.PawnOf(1);
        if (ownCamera)
        {
            // HPSimulation.GiveOwnCamera: a BaseCam spawned behind the pawn, bound to it.
            var shared = (BaseCam)w.FindActor("PotCam0");
            var back = Coords.FromRotation(h2.Rotation).XAxis * -80f;
            var cam = (BaseCam)w.SpawnActor(shared.GetType(), h2, Name.None, h2.Location + back + new Vector(0f, 0f, 60f), h2.Rotation, null);
            Assert.NotNull(cam);
            cam.P = h2;
            h2.ViewTarget = cam;
            h2.Cam = cam;
        }
        int skips = 0;
        for (int r = 0; r < 6000 && CutMode(h1); r++)
        {
            foreach (var cs in w.AllActors<CutScene>()) if (cs.bPlaying) { cs.CutSkip(); skips++; }
            StepWorld(w, false);
        }
        Assert.False(CutMode(h1));
        for (int t = 0; t < 30; t++) StepWorld(w, false);
        _o.WriteLine($"after {skips} skips: p1 {h1.GetStateName()} at {h1.Location}; p2 {h2.GetStateName()} hidden {h2.bHidden} cutHidden {h2.bCoopCutHidden} collide {h2.bCollideActors} phys {h2.Physics} at {h2.Location}");
        var a = h2.Location;
        for (int t = 0; t < 180; t++) StepWorld(w);
        float d = (h2.Location - a).Size2D();
        _o.WriteLine($"player 2 walked {d:0} uu (state {h2.GetStateName()}, phys {h2.Physics}, hidden {h2.bHidden})");
        Assert.False(h2.bHidden);
        Assert.True(d > 100f);
    }
}
