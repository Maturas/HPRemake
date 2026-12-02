using System.Diagnostics;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Owner feedback 2026-11-13 (work/BRIEF_FEEDBACK_1113.md), play agent: #4 co-op Harrys are not spell targets
/// (CoopTargets.IsCoopPartner in HPBase.Target.setTarget, baseHarry.ExtendTarget, Harry.AdjustAim, baseSpell.Touch);
/// #6 the cut-scene skip (HP.Game.HP1.CutSceneSkip): a press skips the line, a long hold runs the sequence to its end.
/// </summary>
public class FB1113PlayTests
{
    readonly ITestOutputHelper _o;
    public FB1113PlayTests(ITestOutputHelper o) { _o = o; }

    const float Dt = 1f / 60f;

    static SimHost Tut1Host(int players, string map = "Lev_Tut1")
    {
        var w = Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), map);
        w.BeginPlay();
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s));
        return host;
    }

    static void Step(World w, InputFrame p1 = default)
    {
        w.SetInput(0, p1);
        w.SetInput(1, InputFrame.Empty);
        w.SetInput(2, InputFrame.Empty);
        w.Tick(Dt);
    }

    static bool CutMode(baseHarry h) => (h.myHUD as baseHud)?.bCutSceneMode == true;

    /// <summary>Lev_Tut3 with two players, the cut scenes stopped, both Harrys walking; player 2 120 uu in front of player 1.</summary>
    static SimHost TwoHarrysFacing(out Harry h1, out Harry h2)
    {
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        var host = Tut1Host(2, "Lev_Tut3");
        var w = host.World;
        h1 = (Harry)host.PawnOf(0);
        h2 = (Harry)host.PawnOf(1);
        StoryEngine.StopCutScenes(w);
        Step(w);
        for (int i = 0; i < 5; i++) Step(w);
        foreach (var h in new[] { h1, h2 }) if (!h.IsInState("PlayerWalking")) h.CutRelease();
        for (int i = 0; i < 5; i++) Step(w);
        Assert.False(h2.bHidden);
        Assert.True(h2.bCollideActors);
        var at = OpenSpot(w, h1, h2);
        MagicHarness.Place(w, h1, at, 0);
        MagicHarness.Place(w, h2, at + new Vector(120f, 0f, 0f), 32768);
        ((baseWand)h1.Weapon).addSpell(typeof(spellFlip));
        for (int i = 0; i < 180 && (i < 10 || h1.Physics == EPhysics.PHYS_Falling || h2.Physics == EPhysics.PHYS_Falling); i++) Step(w);
        return host;
    }

    /// <summary>A path node with 600 uu of clear line along +X and no other projectile target / blocking actor near it.</summary>
    static Vector OpenSpot(World w, Harry h1, Harry h2)
    {
        foreach (var n in w.AllActors<NavigationPoint>())
        {
            var p = n.Location;
            if (!n.FastTrace(p + new Vector(600f, 0f, 0f), p) || !n.FastTrace(p + new Vector(600f, 0f, -30f), p + new Vector(0f, 0f, -30f))) continue;
            bool busy = false;
            foreach (var a in w.Actors)
                if (a != h1 && a != h2 && !a.bDeleteMe && (a.bProjTarget || a.bBlockActors) && !(a.Owner == h1 || a.Owner == h2)
                    && (a.Location - (p + new Vector(250f, 0f, 0f))).Size() < 400f) { busy = true; break; }
            if (!busy) return p;
        }
        throw new SkipException("no open spot");
    }

    /// <summary>Player 1 holds the cast button for <paramref name="ticks"/> ticks; the reticle's victims seen.</summary>
    static List<Actor> Aim(World w, Harry h1, int ticks, out int aimingTicks)
    {
        var seen = new List<Actor>();
        aimingTicks = 0;
        Step(w, new InputFrame { ExecAltFire = true, bAltFire = 1 });
        for (int i = 0; i < ticks; i++)
        {
            Step(w, new InputFrame { bAltFire = 1 });
            if (h1.rectarget != null && !h1.rectarget.bDeleteMe) aimingTicks++;
            if (h1.rectarget?.Victim is Actor v && !seen.Contains(v)) seen.Add(v);
        }
        return seen;
    }

    // ------------------------------------------------------------------------------------------------ #4

    /// <summary>
    /// Player 2's Harry right in front of player 1's: the reticle never locks on it, ExtendTarget and AdjustAim skip it.
    /// Control: the same Harry unpossessed (PlayerIndex -1, as no co-op partner exists in single player) is locked on —
    /// the original's targeting, unchanged.
    /// </summary>
    [SkippableFact]
    public void CoopPartnerIsNotASpellTarget()
    {
        var host = TwoHarrysFacing(out var h1, out var h2);
        var w = host.World;
        _o.WriteLine($"h1 {h1.Location} yaw {h1.Rotation.Yaw}; h2 {h2.Location} projTarget {h2.bProjTarget} blockActors {h2.bBlockActors}; h1 phys {h1.Physics} cut {CutMode(h1)} justAltFired {h1.bJustAltFired} weapon {h1.Weapon?.ObjectName}");
        Assert.True(CoopTargets.IsCoopPartner(h1, h2));
        Assert.True(CoopTargets.IsCoopPartner(h2, h1));
        Assert.False(CoopTargets.IsCoopPartner(h1, h1));

        var seen = Aim(w, h1, 30, out int aimed);
        _o.WriteLine($"aiming {aimed} ticks: state {h1.GetStateName()} reticle {h1.rectarget?.ObjectName} at {h1.rectarget?.Location} spell {((baseWand)h1.Weapon).curSpell?.Name}");
        Assert.True(aimed > 20, "player 1 did not aim");
        _o.WriteLine($"co-op: victims {string.Join(",", seen.Select(a => a.ObjectName))}; ExtendTarget {h1.ExtendTarget()?.ObjectName}");
        Assert.DoesNotContain(h2, seen);
        Assert.NotSame(h2, h1.ExtendTarget());
        // Release: the spell goes out (Harry.playeraiming EndState) and must not lock on player 2 either.
        for (int i = 0; i < 30; i++) Step(w);

        // Control: the same Harry as a non-player (single-player rule) is a target.
        h2.PlayerIndex = -1;
        Assert.False(CoopTargets.IsCoopPartner(h1, h2));
        MagicHarness.Place(w, h1, h1.Location, 0);
        MagicHarness.Place(w, h2, h1.Location + new Vector(120f, 0f, 0f), 32768);
        Step(w);
        var seenSolo = Aim(w, h1, 30, out int aimedSolo);
        Assert.True(aimedSolo > 20);
        _o.WriteLine($"control (PlayerIndex -1): victims {string.Join(",", seenSolo.Select(a => a.ObjectName))}");
        Assert.Contains(h2, seenSolo);
        h2.PlayerIndex = 1;
    }

    /// <summary>A Flipendo cast by player 1 flies through player 2's Harry (control: an unpossessed Harry stops it).</summary>
    [SkippableFact]
    public void PlayerSpellFliesThroughCoopPartner()
    {
        var host = TwoHarrysFacing(out var h1, out var h2);
        var w = host.World;

        float Fly(out bool destroyed)
        {
            var start = h1.Location + new Vector(40f, 0f, 0f);
            var flip = (spellFlip)w.SpawnActor(typeof(spellFlip), h1.Weapon, Name.None, start, new Rotator(0, 0, 0), h1);
            Assert.NotNull(flip);
            float maxX = flip.Location.X;
            for (int i = 0; i < 40 && !flip.bDeleteMe; i++) { Step(w); if (!flip.bDeleteMe) maxX = Math.Max(maxX, flip.Location.X); }
            destroyed = flip.bDeleteMe;
            if (!flip.bDeleteMe) flip.Destroy();
            return maxX - h2.Location.X;
        }

        float past = Fly(out bool gone);
        _o.WriteLine($"co-op: spell got {past:0} uu past player 2 (destroyed {gone}); h2 at {h2.Location} state {h2.GetStateName()}");
        Assert.True(past > h2.CollisionRadius, $"the spell stopped at player 2 ({past:0} uu past)");

        h2.PlayerIndex = -1;
        MagicHarness.Place(w, h2, h1.Location + new Vector(120f, 0f, 0f), 32768);
        Step(w);
        float pastSolo = Fly(out bool goneSolo);
        _o.WriteLine($"control (PlayerIndex -1): spell got {pastSolo:0} uu past the Harry (destroyed {goneSolo})");
        Assert.True(goneSolo && pastSolo < h2.CollisionRadius, "control: the spell should stop at a non-player Harry");
        h2.PlayerIndex = 1;
    }

    // ------------------------------------------------------------------------------------------------ #6

    /// <summary>Lev_Tut1 until the intro cut scene (CutScene4, bLevelLoadStarts) holds player 1.</summary>
    static SimHost Tut1InIntro(int players, out int ticks)
    {
        var host = Tut1Host(players);
        ticks = 0;
        while (!CutSceneSkip.SequenceRunning(host.World) && ticks < 600) { Step(host.World); ticks++; }
        Assert.True(CutSceneSkip.SequenceRunning(host.World));
        for (int i = 0; i < 60; i++) { Step(host.World); ticks++; }   // a second into the scene
        return host;
    }

    /// <summary>
    /// Hold-to-skip without line skips is the cut scene played to its end: the same ticks with neutral input, so the
    /// end state is bit-identical to watching it (snapshot bytes); then player 1 walks.
    /// </summary>
    [SkippableFact]
    public void RunToEndIsTheCutScenePlayedOut()
    {
        var watch = Tut1InIntro(1, out int t0);
        var skip = Tut1InIntro(1, out int t1);
        Assert.Equal(t0, t1);
        var hw = (baseHarry)watch.PawnOf(0);
        int watched = 0;
        while (CutMode(hw) && watched < CutSceneSkip.DefaultMaxTicks) { Step(watch.World); watched++; }
        var sw = Stopwatch.StartNew();
        int ran = CutSceneSkip.RunToEnd(skip.World, () => Step(skip.World), null, CutSceneSkip.DefaultMaxTicks, skipLines: false, settleCamera: false);
        sw.Stop();
        var hs = (baseHarry)skip.PawnOf(0);
        _o.WriteLine($"watched {watched} ticks; RunToEnd {ran} ticks in {sw.ElapsedMilliseconds} ms ({sw.Elapsed.TotalMilliseconds / Math.Max(1, ran):0.000} ms/tick); harry {hs.GetStateName()} at {hs.Location}");
        Assert.Equal(watched, ran);
        Assert.False(CutMode(hs));
        Assert.False(CutSceneSkip.SequenceRunning(skip.World));
        Assert.Equal(watch.Snapshot(), skip.Snapshot());
        var a = hs.Location;
        for (int i = 0; i < 120; i++) Step(skip.World, InputMapping.ToUE1(new DeviceInput { aForward = 1f }, Dt));
        _o.WriteLine($"then walked {(hs.Location - a).Size2D():0} uu");
        Assert.True((hs.Location - a).Size2D() > 100f);
    }

    /// <summary>
    /// The default hold skip (lines skipped on the way): far fewer ticks, deterministic (two runs end in the same
    /// snapshot), player 1 released and walking, Harry where the played-out scene leaves him; with three players the
    /// partners stand beside him again.
    /// </summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(3)]
    public void RunToEndWithLineSkipsIsDeterministic(int players)
    {
        var watch = Tut1InIntro(players, out _);
        var hw = (baseHarry)watch.PawnOf(0);
        int watched = 0;
        while (CutMode(hw) && watched < CutSceneSkip.DefaultMaxTicks) { Step(watch.World); watched++; }

        byte[] end = null;
        int ranFirst = -1;
        for (int run = 0; run < 2; run++)
        {
            var skip = Tut1InIntro(players, out _);
            var sw = Stopwatch.StartNew();
            int ran = CutSceneSkip.RunToEnd(skip.World, () => Step(skip.World));
            sw.Stop();
            var hs = (baseHarry)skip.PawnOf(0);
            float off = (hs.Location - hw.Location).Size();
            _o.WriteLine($"{players}p run {run}: {ran} ticks in {sw.ElapsedMilliseconds} ms (watched {watched}); harry {hs.GetStateName()} at {hs.Location}, {off:0.0} uu from the watched end {hw.Location}");
            Assert.False(CutMode(hs));
            Assert.True(ran < watched);
            Assert.True(hs.IsInState("PlayerWalking"));
            Assert.True(off < 64f, $"{off:0.0} uu from the watched end position");
            for (int s = 1; s < players; s++)
            {
                var p = (baseHarry)skip.PawnOf(s);
                for (int i = 0; i < 2; i++) Step(skip.World);
                float d = (p.Location - hs.Location).Size2D();
                _o.WriteLine($"  player {s + 1}: hidden {p.bHidden} cutHidden {p.bCoopCutHidden} {d:0} uu from Harry, state {p.GetStateName()}");
                Assert.False(p.bCoopCutHidden);
                Assert.False(p.bHidden);
                Assert.InRange(d, 20f, 250f);
            }
            var snap = skip.Snapshot();
            if (end == null) { end = snap; ranFirst = ran; }
            else { Assert.Equal(ranFirst, ran); Assert.Equal(end, snap); }
        }
    }

    /// <summary>A press: the original's CutSkip on the playing cut scene (every member's wait to 0).</summary>
    [SkippableFact]
    public void PressSkipsTheCurrentLine()
    {
        var host = Tut1InIntro(1, out _);
        var cs = host.World.AllActors<CutScene>().First(c => c.bPlaying);
        bool waiting = false;
        for (int i = 0; i < 600 && !waiting; i++) { Step(host.World); for (int k = 0; k < 7; k++) waiting |= cs.Cast[k].fNextActionTime > 0.5f; }
        Assert.True(waiting);
        Assert.Equal(1, CutSceneSkip.SkipLines(host.World));
        for (int k = 0; k < 7; k++) Assert.Equal(0f, cs.Cast[k].fNextActionTime);
    }
}
