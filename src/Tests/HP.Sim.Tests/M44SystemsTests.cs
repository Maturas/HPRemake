using HP.Game.HP1;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hub4;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>
/// M4.4 sneaking (docs/milestones/M4.4.md) on the real maps Lev4_Sneak and Lev4_Sneak2: the invisibility cloak, Filch's
/// and Mrs Norris' detection (sight, casting, hearing, bump), the caught sequence (also for a co-op party), stations,
/// Norris' jumps, the weights room, the beans trigger and the Norbert exit. Scripted scenarios (no golden data yet:
/// the beats are listed in M4.4 §1).
/// </summary>
public class M44SystemsTests
{
    readonly ITestOutputHelper _o;
    public M44SystemsTests(ITestOutputHelper o) { _o = o; }

    static World Load(string map, out InvisibleHarry h)
    {
        var w = LoadTut3(out var harry, map);
        h = (InvisibleHarry)harry;
        return w;
    }

    static T Find<T>(World w, string name) where T : Actor => (T)w.FindActor(name);

    /// <summary>Puts <paramref name="h"/> at <paramref name="spot"/> facing <paramref name="face"/>, landed.</summary>
    static void Place(World w, Harry h, Vector spot, Vector face)
    {
        Assert.True(w.FarMoveActor(h, spot, false, false), "spot " + spot);
        int yaw = (face - spot).Rotation().Yaw;
        h.Rotation = h.ViewRotation = h.DesiredRotation = new Rotator(0, yaw, 0);
        h.Velocity = h.Acceleration = Vector.Zero;
        if (!h.IsInState("PlayerWalking")) h.GotoState("PlayerWalking");
        h.SetPhysics(EPhysics.PHYS_Falling);
    }

    /// <summary>A sneak actor's state sequence while the world runs (until <paramref name="until"/> or the tick limit).</summary>
    static List<string> Watch(World w, Actor a, int ticks, Func<bool> until = null, InputFrame f = default)
    {
        var s = new List<string> { a.GetStateName().Text };
        for (int i = 0; i < ticks; i++)
        {
            Run(w, 1, f);
            var n = a.GetStateName().Text;
            if (s[^1] != n) s.Add(n);
            if (until != null && until()) break;
        }
        return s;
    }

    static void Activate(World w, BaseSneakActor s)
    {
        s.Trigger(null, null);
        Run(w, 2);
        Assert.True(s.bSneakActive);
    }

    // ------------------------------------------------------------------------------------------------ maps

    /// <summary>Both sneak maps load, begin and tick 600 frames; no Hub4 / elevator / harryfrozen function is unported any more.</summary>
    [SkippableTheory]
    [InlineData("Lev4_Sneak")]
    [InlineData("Lev4_Sneak2")]
    public void SneakMapsTickWithoutUnportedSneakFunctions(string map)
    {
        Unported.Reset();
        var w = Load(map, out var h);
        foreach (var s in w.AllActors<BaseSneakActor>()) s.Trigger(null, null);   // all active: patrol, hunt
        Run(w, 600);
        var left = Unported.Calls().Where(kv => kv.Key.StartsWith("Hub4.") || kv.Key.Contains("ElevatorTrigger")
                                                || kv.Key.Contains("harryfrozen") || kv.Key.StartsWith("HarryPotter.george")).ToList();
        foreach (var kv in Unported.Calls()) _o.WriteLine($"{kv.Key} {kv.Value}");
        Assert.Empty(left);
        foreach (var m in w.AllActors<Mover>().Where(m => m.ClassName.Equals("ElevatorMover", StringComparison.OrdinalIgnoreCase)))
            Assert.IsType<HP.Game.HP1.Engine.ElevatorMover>(m);
    }

    // ------------------------------------------------------------------------------------------------ cloak

    /// <summary>
    /// The cloak: toggled off (TriggerToggleHasCloak) Harry fades from InvisibleValue 0.5 to 1 at 3·(1−0.5)/s (20 ticks)
    /// with HAR_visible at the midpoint (0.75); toggled on again he fades back with HAR_invisible; the wand follows.
    /// </summary>
    [SkippableFact]
    public void CloakFadesHarryInAndOutWithItsSounds()
    {
        var w = Load("Lev4_Sneak", out var h);
        Assert.Equal(0.5f, h.InvisibleValue);
        Assert.True(h.bHasCloak);
        Run(w, 5);
        Assert.Equal(0.5f, h.Opacity);
        var toggle = Find<TriggerToggleHasCloak>(w, "TriggerToggleHasCloak0");
        toggle.Trigger(null, null);
        Assert.False(h.bHasCloak);
        var sounds = new List<string>();
        var op = new List<float>();
        for (int i = 0; i < 30; i++) { Run(w, 1, default, sounds); op.Add(h.Opacity); }
        Assert.Equal(1f, h.Opacity);
        int full = op.FindIndex(o => o >= 1f);
        Assert.InRange(full, 18, 21);
        Assert.Contains("HPSounds.magic_sfx.HAR_visible", sounds);
        Assert.True(h.bVisible);
        if (h.Weapon != null) Assert.Equal(1f, h.Weapon.Opacity);
        sounds.Clear();
        toggle.Trigger(null, null);
        Run(w, 30, default, sounds);
        Assert.Equal(0.5f, h.Opacity);
        Assert.Contains("HPSounds.magic_sfx.HAR_invisible", sounds);
        Assert.False(h.bVisible);
    }

    /// <summary>Aiming (casting) makes Harry visible even with the cloak; IsMoving follows his movement.</summary>
    [SkippableFact]
    public void AimingShowsHarryAndMovingIsFlagged()
    {
        var w = Load("Lev4_Sneak", out var h);
        Run(w, 3);
        Assert.False(h.IsMoving);
        var fwd = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, 1f / 60f);
        var p0 = h.Location;
        Run(w, 30, fwd);
        _o.WriteLine($"state {h.GetStateName()} moved {(h.Location - p0).Size():0.0} vel {h.Velocity.Size():0.0} phys {h.Physics} accel {h.Acceleration.Size():0.0}");
        Assert.True(h.IsMoving);
        Run(w, 30);
        Assert.False(h.IsMoving);
        Run(w, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 });
        Run(w, 40, new InputFrame { bAltFire = 1 });
        Assert.True(h.IsInState("playeraiming"), h.GetStateName().Text);
        Assert.Equal(1f, h.Opacity);
    }

    // ------------------------------------------------------------------------------------------------ Filch

    /// <summary>Dormant until triggered; then he walks his PatrolPoint chain.</summary>
    [SkippableFact]
    public void FilchIsDormantUntilTriggeredThenPatrols()
    {
        var w = Load("Lev4_Sneak", out var h);
        var f = Find<SneakFilch>(w, "SneakFilch0");
        Assert.True(f.IsInState("Dormant"));
        Assert.NotNull(f.LightPointer);
        Assert.Equal(EPhysics.PHYS_Trailer, f.LightPointer.Physics);
        Run(w, 60);
        Assert.True(f.IsInState("Dormant"));
        var start = f.Location;
        Activate(w, f);
        var states = Watch(w, f, 600);
        _o.WriteLine(string.Join(" > ", states));
        Assert.Contains("patrol", states);
        Assert.True((f.Location - start).Size() > 50f, "Filch did not walk");
        f.Trigger(null, null);
        Run(w, 2);
        Assert.True(f.IsInState("Dormant"));
    }

    static void PlaceInFront(World w, Harry h, Actor a, float dist)
    {
        var dir = a.Rotation.Vector(); dir.Z = 0; dir = dir.SafeNormal();
        for (int k = 0; k < 8; k++)
        {
            var d = new Rotator(0, a.Rotation.Yaw + (k % 2 == 0 ? 1 : -1) * (k / 2) * 2048, 0).Vector();
            var spot = a.Location + d * dist + new Vector(0, 0, 10f);
            if (!w.FarMoveActor(h, spot, false, false) || h.Region.ZoneNumber == 0) continue;
            if (!h.FastTrace(a.Location, h.Location)) continue;
            Place(w, h, spot, a.Location);
            return;
        }
        Assert.Fail("no free spot in front of " + a.ObjectName.Text);
    }

    /// <summary>
    /// A visible Harry (cloak off, opacity 1) in front of an active Filch is seen (RunLocation), Filch runs into him
    /// and catches him: Harry frozen ('caughtbyfilch'), revealed, then killed (stateDead) and the slot reload is asked
    /// for (LoadSelectedSlot).
    /// </summary>
    [SkippableFact]
    public void FilchSeesAVisibleHarryRunsAtHimAndCatchesHim()
    {
        var w = Load("Lev4_Sneak", out var h);
        var f = Find<SneakFilch>(w, "SneakFilch0");
        Activate(w, f);
        Run(w, 30);
        h.bHasCloak = false;
        h.Opacity = 1f;
        PlaceInFront(w, h, f, 250f);
        bool reload = false, frozen = false;
        var states = new List<string> { f.GetStateName().Text };
        for (int i = 0; i < 900 && !reload; i++)
        {
            Run(w, 1);
            var n = f.GetStateName().Text;
            if (states[^1] != n) states.Add(n);
            frozen |= h.IsInState("harryfrozen");
            reload |= w.Events.Any(e => e.Kind == SimEventKind.Custom && e.Asset == baseHarry.LoadSelectedSlotEvent);
        }
        _o.WriteLine(string.Join(" > ", states));
        Assert.Contains("RunLocation", states);
        Assert.Contains("Caught", states);
        Assert.True(frozen, "Harry was not frozen");
        Assert.True(h.IsInState("stateDead"), h.GetStateName().Text);
        Assert.Equal("caughtbyfilch", h.AnimSequence.Text, ignoreCase: true);
        Assert.False(h.bHasCloak);
        Assert.True(reload, "no LoadSelectedSlot");
    }

    /// <summary>An invisible Harry standing still in front of Filch (beyond hearing) is not noticed.</summary>
    [SkippableFact]
    public void FilchDoesNotNoticeAnInvisibleStillHarry()
    {
        var w = Load("Lev4_Sneak", out var h);
        var f = Find<SneakFilch>(w, "SneakFilch0");
        f.GotoState("Idle");
        f.bSneakActive = true;
        Run(w, 2);
        PlaceInFront(w, h, f, 300f);
        Run(w, 30);
        Assert.Equal(0.5f, h.Opacity);
        var states = Watch(w, f, 120);
        Assert.Equal(new[] { "Idle" }, states);
    }

    /// <summary>
    /// Hearing: an invisible Harry walking on stone within fOnStoneDistance (192) is heard (RunLocation); casting in
    /// Filch's sight is caught at once.
    /// </summary>
    [SkippableFact]
    public void FilchHearsHarryWalkingCloseAndCatchesHimCasting()
    {
        var w = Load("Lev4_Sneak", out var h);
        var f = Find<SneakFilch>(w, "SneakFilch0");
        f.GotoState("Idle");
        f.bSneakActive = true;
        Run(w, 2);
        PlaceInFront(w, h, f, 240f);
        Run(w, 20);                       // landing after the teleport counts as moving: settle, then reset Filch
        f.GotoState("Idle");
        Run(w, 10);
        Assert.True(f.IsInState("Idle"), f.GetStateName().Text);
        // walk toward him: once moving (> 2 uu per tick) within fOnStoneDistance (192) he hears it before the bump
        var fwd = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, 1f / 60f);
        var heard = Watch(w, f, 90, () => !f.IsInState("Idle"), fwd);
        _o.WriteLine(string.Join(" > ", heard) + " surface " + f.TextureFootstepSound(h.HitTexture) + " moving " + h.IsMoving
                     + $" dist {(f.Location - h.Location).Size():0} target {f.SneakTarget?.ObjectName}");
        Assert.Contains("RunLocation", heard);

        var w2 = Load("Lev4_Sneak", out var h2);
        var f2 = Find<SneakFilch>(w2, "SneakFilch0");
        f2.GotoState("Idle");
        f2.bSneakActive = true;
        Run(w2, 2);
        PlaceInFront(w2, h2, f2, 300f);
        Run(w2, 40);                      // landed (no casting while falling)
        f2.GotoState("Idle");
        Run(w2, 2);
        Run(w2, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 });
        var s2 = Watch(w2, f2, 60, () => f2.IsInState("Caught"), new InputFrame { bAltFire = 1 });
        _o.WriteLine(string.Join(" > ", s2) + $" harry {h2.GetStateName()} sight {f2.SightRadius} periph {f2.PeripheralVision} vis {h2.Visibility} dist {(f2.Location - h2.Location).Size():0} cansee {f2.CanSee(h2)} eye {f2.BaseEyeHeight} fyaw {f2.Rotation.Yaw} dir {(h2.Location - f2.Location).Rotation().Yaw}");
        Assert.Contains("Caught", s2);
    }

    /// <summary>
    /// A SneakBaseStation calls Filch over: RuningToStation along the SneakToStationNavPoints (nearest one in sight
    /// with a path), a D line on the way, at the station LookAround, then patrol on the station's NextPatrolPoint.
    /// </summary>
    [SkippableFact]
    public void BaseStationRunsFilchOverItsNavPointsThenNewPatrol()
    {
        var w = Load("Lev4_Sneak", out var h);
        Place(w, h, new Vector(-512f, 128f, -40f), new Vector(0, 128, -40));   // his start, out of the way
        var f = Find<SneakFilch>(w, "SneakFilch0");
        var st = Find<SneakBaseStation>(w, "SneakBaseStation0");
        Activate(w, f);
        Run(w, 30);
        st.Trigger(null, null);
        Assert.True(f.IsInState("RuningToStation"), f.GetStateName().Text);
        Assert.NotNull(f.NearestPathNode);
        Assert.Equal(f.RunningSpeed, (int)f.GroundSpeed);
        var nodes = new List<string> { f.NearestPathNode.ObjectName.Text };
        var states = new List<string> { "RuningToStation" };
        for (int i = 0; i < 1800 && !(states.Contains("LookAround") && f.IsInState("patrol")); i++)
        {
            Run(w, 1);
            var n = f.GetStateName().Text;
            if (states[^1] != n) states.Add(n);
            var nn = f.NearestPathNode?.ObjectName.Text;
            if (nn != null && nodes[^1] != nn) nodes.Add(nn);
        }
        _o.WriteLine(string.Join(" > ", states) + " | nodes " + string.Join(",", nodes));
        Assert.Contains("LookAround", states);
        Assert.True(f.IsInState("patrol"), f.GetStateName().Text);
        Assert.True((f.Location - st.Location).Size2D() < 200f, "Filch did not reach the station: " + (f.Location - st.Location).Size2D());
        Assert.Equal((Name)"room1_PatrolPoint9", f.firstPatrolPointTag);
        Assert.True(f.bFollowPatrolPoints);
    }

    // ------------------------------------------------------------------------------------------------ Norris

    /// <summary>Mrs Norris on a 'jump' PatrolPoint jumps to the next one (stateJump: ballistic MoveSmooth) and patrols on.</summary>
    [SkippableFact]
    public void NorrisJumpsToTheNextPatrolPoint()
    {
        var w = Load("Lev4_Sneak2", out var h);
        var n = Find<SneakNorris>(w, "SneakNorris1");
        Activate(w, n);
        var states = new List<string> { n.GetStateName().Text };
        PatrolPoint dest = null;
        for (int i = 0; i < 1200; i++)
        {
            Run(w, 1);
            var s = n.GetStateName().Text;
            if (states[^1] != s) states.Add(s);
            if (n.IsInState("stateJump")) dest = n.JumpDest;
            if (dest != null && n.IsInState("patrol")) break;
        }
        _o.WriteLine(string.Join(" > ", states) + $" dest {dest?.ObjectName} at {(dest == null ? 0 : (n.Location - dest.Location).Size()):0.0}");
        Assert.Contains("stateJump", states);
        Assert.NotNull(dest);
        Assert.True(n.IsInState("patrol"), n.GetStateName().Text);
        Assert.Equal(EPhysics.PHYS_Walking, n.Physics);
        Assert.True((n.Location - dest.Location).Size() < 80f, "landed " + (n.Location - dest.Location).Size());
    }

    /// <summary>Bumping into Mrs Norris: Caught — hiss, sit, Harry frozen and killed (reload asked).</summary>
    [SkippableFact]
    public void NorrisCatchesHarryOnBump()
    {
        var w = Load("Lev4_Sneak2", out var h);
        var n = Find<SneakNorris>(w, "SneakNorris1");
        n.bSneakActive = true;
        n.GotoState("Idle");
        Run(w, 2);
        n.Bump(h);
        Assert.True(n.IsInState("Caught"));
        var sounds = new List<string>();
        bool reload = false;
        for (int i = 0; i < 600 && !reload; i++)
        {
            Run(w, 1, default, sounds);
            reload |= w.Events.Any(e => e.Kind == SimEventKind.Custom && e.Asset == baseHarry.LoadSelectedSlotEvent);
        }
        Assert.Contains("HPSounds.critters2_sfx.msnorris_hiss", sounds);
        Assert.Equal("sit", n.AnimSequence.Text, ignoreCase: true);
        Assert.True(h.IsInState("stateDead"), h.GetStateName().Text);
        Assert.True(reload);
    }

    // ------------------------------------------------------------------------------------------------ weights, beans

    /// <summary>An ElevatorTrigger moves its weights one key at a time (MoveTime each) to GotoKeyframe and back.</summary>
    [SkippableFact]
    public void ElevatorTriggersMoveTheWeightsKeyByKey()
    {
        var w = Load("Lev4_Sneak2", out var h);
        var em = Find<HP.Game.HP1.Engine.ElevatorMover>(w, "ElevatorMover1");
        Assert.True(em.IsInState("ElevatorTriggerGradual"));
        Assert.Equal(0, em.KeyNum);
        var z0 = em.Location;
        Find<ElevatorTrigger>(w, "ElevatorTrigger0").Trigger(null, null);   // GotoKeyframe 2, MoveTime 3
        Assert.True(em.IsInState("ElevatorTriggerGradual"));
        Run(w, 1);
        Assert.False(em.bMoveKey);
        var keys = new List<int> { em.KeyNum };
        int t = 0;
        for (; t < 600 && !em.bMoveKey; t++) { Run(w, 1); if (keys[^1] != em.KeyNum) keys.Add(em.KeyNum); }
        _o.WriteLine($"keys {string.Join(",", keys)} ticks {t} moved {(em.Location - z0).Size():0.0}");
        Assert.Equal(2, em.KeyNum);
        Assert.InRange(t, 350, 380);   // two keys × MoveTime 3 s
        Assert.True((em.Location - z0).Size() > 1f);
        Find<ElevatorTrigger>(w, "ElevatorTrigger1").Trigger(null, null);   // back to key 1
        for (t = 0; t < 400 && !(em.bMoveKey && em.KeyNum == 1); t++) Run(w, 1);
        Assert.Equal(1, em.KeyNum);
    }

    /// <summary>TakeAllBeansTrigger takes 25 beans from every Harry, never below 0.</summary>
    [SkippableFact]
    public void TakeAllBeansTakesTwentyFive()
    {
        var w = Load("Lev4_Sneak2", out var h);
        var t = Find<TakeAllBeansTrigger>(w, "TakeAllBeansTrigger0");
        h.numBeans = 40;
        t.Trigger(null, null);
        Assert.Equal(15, h.numBeans);
        t.Trigger(null, null);
        Assert.Equal(0, h.numBeans);
    }

    // ------------------------------------------------------------------------------------------------ co-op

    /// <summary>A co-op player joining a sneak map is an InvisibleHarry with player 1's cloak.</summary>
    [SkippableFact]
    public void CoopPlayersOnSneakMapsAreInvisibleHarrysWithTheCloak()
    {
        var w = Load("Lev4_Sneak", out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        Assert.True(host.AddPlayer(1));
        var h2 = Assert.IsType<InvisibleHarry>(host.PawnOf(1));
        Assert.True(h2.bHasCloak);
        Assert.Equal(h.InvisibleValue, h2.InvisibleValue);
        Run(w, 30);
        Assert.Equal(0.5f, h2.Opacity);
    }

    /// <summary>
    /// Co-op caught sequence: Filch bumping player 2's Harry catches the whole party — both Harrys frozen, revealed and
    /// killed (each asks for the slot reload); Filch turns to the Harry he caught.
    /// </summary>
    [SkippableFact]
    public void CoopCatchingOneHarrySendsTheWholePartyBack()
    {
        var w = Load("Lev4_Sneak", out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        Assert.True(host.AddPlayer(1));
        var h2 = (InvisibleHarry)host.PawnOf(1);
        var f = Find<SneakFilch>(w, "SneakFilch0");
        f.bSneakActive = true;
        f.GotoState("Idle");
        Run(w, 2);
        f.Bump(h2);
        Assert.True(f.IsInState("Caught"));
        Assert.Same(h2, f.SneakTarget);
        bool frozen1 = false, frozen2 = false;
        int reloads = 0;
        for (int i = 0; i < 900 && !(h.IsInState("stateDead") && h2.IsInState("stateDead")); i++)
        {
            Run(w, 1);
            frozen1 |= h.IsInState("harryfrozen");
            frozen2 |= h2.IsInState("harryfrozen");
        }
        for (int i = 0; i < 60; i++) { Run(w, 1); reloads += w.Events.Count(e => e.Kind == SimEventKind.Custom && e.Asset == baseHarry.LoadSelectedSlotEvent); }
        Assert.True(frozen1 && frozen2, $"frozen {frozen1} {frozen2}");
        Assert.True(h.IsInState("stateDead") && h2.IsInState("stateDead"));
        Assert.False(h.bHasCloak);
        Assert.False(h2.bHasCloak);
        Assert.True(reloads >= 2, "reloads " + reloads);
    }

    /// <summary>With two players Filch hears player 2 walking near him (not only player 1).</summary>
    [SkippableFact]
    public void CoopFilchHearsTheSecondHarry()
    {
        var w = Load("Lev4_Sneak", out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        Assert.True(host.AddPlayer(1));
        var h2 = (InvisibleHarry)host.PawnOf(1);
        var f = Find<SneakFilch>(w, "SneakFilch0");
        f.GotoState("Idle");
        f.bSneakActive = true;
        Run(w, 2);
        Place(w, h, new Vector(-512f, 128f, -40f), new Vector(0, 128, -40));
        PlaceInFront(w, h2, f, 240f);
        Run(w, 20);
        f.GotoState("Idle");
        Run(w, 10);
        Assert.True(f.IsInState("Idle"), f.GetStateName().Text);
        var fwd = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, 1f / 60f);
        for (int i = 0; i < 90 && f.IsInState("Idle"); i++)
        {
            w.SetInput(0, default);
            w.SetInput(1, fwd);
            w.Tick(1f / 60f);
        }
        _o.WriteLine($"{f.GetStateName()} dist {(f.Location - h2.Location).Size():0}");
        Assert.True(f.IsInState("RunLocation"), f.GetStateName().Text);
        Assert.Same(h2, f.SneakTarget);
    }

    // ------------------------------------------------------------------------------------------------ Peeves, Norbert

    /// <summary>Peeves on Lev4_Sneak waits facing Harry; triggered he flies his HPath station route.</summary>
    [SkippableFact]
    public void PeevesWaitsThenFliesHisRoute()
    {
        var w = Load("Lev4_Sneak", out var h);
        var p = Find<hub4Peeves>(w, "hub4Peeves0");
        Assert.True(p.IsInState("waitforTrigger"));
        Assert.NotNull(p.Weapon);
        var start = p.Location;
        p.Trigger(null, null);
        var states = Watch(w, p, 600);
        _o.WriteLine(string.Join(" > ", states) + $" moved {(p.Location - start).Size():0}");
        Assert.Contains("patrol", states);
        Assert.True((p.Location - start).Size() > 50f);
    }

    /// <summary>
    /// The Norbert beat (freeNorbert, CutScene17) on the existing cut-scene interpreter: Harry's cloak is toggled off
    /// (visible to Percy/Charlie's friends) and the scene ends with the change to Lev4_Sneak2.
    /// </summary>
    [SkippableFact]
    public void FreeNorbertCutSceneRevealsHarryAndGoesToSneak2()
    {
        var w = Load("Lev4_Sneak", out var h);
        var cs = Find<CutScene>(w, "CutScene17");
        cs.Trigger(h, h);
        string change = null;
        for (int i = 0; i < 60 * 90 && change == null; i++)
        {
            Run(w, 1);
            var e = w.Events.FirstOrDefault(ev => ev.Kind == SimEventKind.Custom && ev.Asset != null && ev.Asset.StartsWith("ChangeLevel:"));
            if (e.Asset != null) change = e.Asset;
        }
        Assert.False(h.bHasCloak);
        Assert.NotNull(change);
        Assert.StartsWith("ChangeLevel:Lev4_Sneak2", change, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------------------------------------ flow

    /// <summary>
    /// Lev4_Sneak's level-load cut scene (CutScene2: door, Filch, storybook talk) ends with Trigger room1_filch: the
    /// room 1 Filch wakes from Dormant and patrols; Harry is handed back with the cloak on.
    /// </summary>
    [SkippableFact]
    public void ArrivalCutSceneWakesTheRoomOneFilch()
    {
        var game = Unreal.Formats.Tests.TestData.RequireHP1();
        var w = Hp1Classes.LoadLevel(game, Tut1.Registry(), "Lev4_Sneak");
        w.BeginPlay();
        var h = w.AllActors<InvisibleHarry>().First();
        h.PlayerIndex = 0;
        var f = Find<SneakFilch>(w, "SneakFilch0");
        Assert.False(f.bSneakActive);
        int t = 0;
        for (; t < 60 * 90 && !f.bSneakActive; t++) Run(w, 1);
        _o.WriteLine($"room1_filch at tick {t}, Filch {f.GetStateName()}, Harry {h.GetStateName()}");
        Assert.True(f.bSneakActive, "room1_filch never triggered");
        Run(w, 120);
        Assert.False(f.IsInState("Dormant"), f.GetStateName().Text);
        Assert.True(h.bHasCloak);
    }

    /// <summary>Lev4_Sneak2's exit cut scene (CutScene0) changes to Lev5_Fluffy.</summary>
    [SkippableFact]
    public void SneakTwoExitGoesToFluffy()
    {
        var w = Load("Lev4_Sneak2", out var h);
        Find<CutScene>(w, "CutScene0").Trigger(h, h);
        string change = null;
        for (int i = 0; i < 60 * 40 && change == null; i++)
        {
            Run(w, 1);
            var e = w.Events.FirstOrDefault(ev => ev.Kind == SimEventKind.Custom && ev.Asset != null && ev.Asset.StartsWith("ChangeLevel:"));
            if (e.Asset != null) change = e.Asset;
        }
        Assert.NotNull(change);
        Assert.StartsWith("ChangeLevel:Lev5_Fluffy", change, StringComparison.OrdinalIgnoreCase);
    }
}
