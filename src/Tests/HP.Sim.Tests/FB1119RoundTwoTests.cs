using HP.Coverage;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Owner feedback FB1119 round 2 (docs/milestones/FB1119.md, L67–L70), the simulation side (agent fbplay).</summary>
public class FB1119RoundTwoTests
{
    readonly ITestOutputHelper _o;
    public FB1119RoundTwoTests(ITestOutputHelper o) { _o = o; }

    // ------------------------------------------------------------------------------------------------ L67 climb height

    /// <summary>
    /// Height of the root bone as drawn: mesh origin (Location + PrePivot + bAlignBottom drop, as the presenter places it)
    /// plus the root bone's mesh-space Z — at its reference position (<paramref name="pinned"/>, ApplyAnim under bAnimMove)
    /// or at the sequence's sampled position (what the presenter drew before L67).
    /// </summary>
    static float DrawnRootZ(Actor a, bool pinned)
    {
        if (!(a.XLevel.Anims is IBoneCoordsData bd)) return float.NaN;
        var seq = pinned ? default : a.AnimSequence;
        if (!bd.TryGetBoneCoordsLocal(a.Mesh, seq, a.AnimFrame, default, 0f, default, 0, a.DrawScale, out var o, out _, out _, out _)) return float.NaN;
        return a.Location.Z + a.PrePivot.Z + a.MeshAlignOffsetZ() + o.Z;
    }

    static bool Climbing(Actor a) => a.IsInState("FallingMount") || a.IsInState("Mounting") || a.IsInState("MountFinish");

    sealed class ClimbLog
    {
        public readonly List<(string Seq, float Frame, bool Move, float LocZ, float Drawn, float Old)> Climb = new();
        public float Rest = float.NaN, RestLoc = float.NaN, Start = float.NaN;
        public int After;
        public void Tick(Actor a)
        {
            bool c = Climbing(a);
            if (c && float.IsNaN(Rest))
            {
                bool move = a.bAnimMove;
                float drawn = DrawnRootZ(a, move), old = DrawnRootZ(a, false);
                Climb.Add((a.AnimSequence.Text, a.AnimFrame, move, a.Location.Z, drawn, old));
            }
            else if (!c && Climb.Count == 0) Start = DrawnRootZ(a, a.bAnimMove);
            else if (!c && Climb.Count > 0 && ++After == 3) { Rest = DrawnRootZ(a, a.bAnimMove); RestLoc = a.Location.Z; }
        }
        /// <summary>How far the drawn root rises above where it comes to rest (pinned as the original / as drawn before).</summary>
        public float Overshoot => Climb.Where(c => c.Move).Select(c => c.Drawn).DefaultIfEmpty(float.NaN).Max() - Rest;
        public float OldOvershoot => Climb.Where(c => c.Move).Select(c => c.Old).DefaultIfEmpty(float.NaN).Max() - Rest;
        /// <summary>The drop from the last climb tick to the rest (the "snap").</summary>
        public float Snap => Climb.Count == 0 ? float.NaN : Climb[^1].Drawn - Rest;
        public float OldSnap => Climb.Count == 0 ? float.NaN : Climb[^1].Old - Rest;
        public override string ToString() => FormattableString.Invariant(
            $"climb ticks {Climb.Count} (move {Climb.Count(c => c.Move)}), drawn root start {Start:0.0} rest {Rest:0.0} (loc {RestLoc:0.0}); pinned: overshoot {Overshoot:0.0} snap {Snap:0.0}; animated root (before L67): overshoot {OldOvershoot:0.0} snap {OldSnap:0.0}");
    }

    /// <summary>
    /// L67 (HP1): Harry's climbs replayed from the original's golden traces (Lev_Tut1: walking into 32/64-unit ledges, a
    /// jump onto a 96-unit one, a falling catch) — the simulation's position matches the original (HarryGoldenTests), so
    /// the float was the drawing: the root bone was drawn at its animated position while the actor had already been moved
    /// by the same root motion. Drawn as ApplyAnim does (root at its RefSkeleton position under bAnimMove), the root rises
    /// steadily to where it rests: no overshoot, no snap at the end. The animated root overshot by most of the climb.
    /// </summary>
    [SkippableTheory]
    [InlineData("mount32")]
    [InlineData("mount64")]
    [InlineData("jump_mount96")]
    [InlineData("fall_mount160")]
    public void L67Hp1ClimbIsDrawnWithoutFloating(string trace)
    {
        Tut1.Registry();
        var p = Path.Combine(TraceReplay.M2Dir, trace + ".csv");
        Skip.IfNot(File.Exists(p), $"trace {trace} not recorded");
        var log = new ClimbLog();
        var r = HarryReplay.Run(p, null, (_, h) => log.Tick(h));
        _o.WriteLine(r.ToString());
        _o.WriteLine(log.ToString());
        foreach (var c in log.Climb.Where((_, i) => i % 6 == 0))
            _o.WriteLine(FormattableString.Invariant($"  {c.Seq,-13} {c.Frame:0.000} move {c.Move} loc {c.LocZ:0.0} drawn {c.Drawn:0.0} old {c.Old:0.0}"));
        AssertClimb(log);
    }

    void AssertClimb(ClimbLog log)
    {
        Assert.True(log.Climb.Count(c => c.Move) > 10, "climbed with RootBone 'move': " + log);
        Assert.False(float.IsNaN(log.Rest), "came to rest after the climb: " + log);
        Assert.True(log.Overshoot <= 3f, "pinned root does not rise above its rest: " + log);
        Assert.True(Math.Abs(log.Snap) <= 3f, "no snap at the end: " + log);
        Assert.True(log.OldOvershoot >= 15f, "the animated root (before L67) floated: " + log);
    }

    static readonly Dictionary<string, object> GroundsTravel = new() { ["CurrentGameState"] = "GSTATE030", ["PreviousLevelName"] = "Entryhall_hub" };

    /// <summary>
    /// L67 (HP2): hgame.harry climbs a mountable ledge of the hub (walking into it; Mounting/MountFinish play climb32/64/96
    /// with RootBone 'Move', as HP1). Same drawing rule, same result.
    /// </summary>
    [SkippableTheory]
    [InlineData("Grounds_hub", 32f, 47f)]
    [InlineData("Grounds_hub", 80f, 96f)]
    [InlineData("Grounds_hub", 48f, 79f)]
    public void L67Hp2ClimbIsDrawnWithoutFloating(string map, float minH, float maxH)
    {
        var log = new ClimbLog();
        LedgeSample pick = null;
        harry h = null;
        int start = 0;
        H24TransitionTests.Leg(map, GroundsTravel, 40, 1400, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1100] = run =>
            {
                h = run.World.Actors.OfType<harry>().First();
                var all = LedgeAudit.Reachable(run.World, h, map);
                _o.WriteLine($"{map}: {all.Count} reachable ledge samples");
                pick = all.Where(s => s.Height >= minH && s.Height <= maxH).OrderBy(s => Math.Abs(s.Height - (minH + maxH) / 2f)).FirstOrDefault();
                Skip.If(pick == null, $"no ledge {minH}..{maxH} in {map}");
                var back = pick.Stand + pick.Normal * 24f;
                int yaw = new Vector(-pick.Normal.X, -pick.Normal.Y, 0f).Rotation().Yaw & 0xffff;
                H23WillowTests.Teleport(h, back.X, back.Y, back.Z, yaw);
                h.Cam.rCurrRotation.Yaw = yaw; h.Cam.rDestRotation.Yaw = yaw;   // input is camera-relative
                start = run.Ticks;
            },
        }, each: (run, f) =>
        {
            if (h == null || start <= 0) return;
            log.Tick(h);
        },
        input: f => h != null && start > 0 && f - start < 60 && log.Climb.Count == 0 ? new List<DeviceInput> { new DeviceInput { aForward = 1f } } : null);
        _o.WriteLine(FormattableString.Invariant($"ledge surf {pick?.Surf} height {pick?.Height:0.0} stand {pick?.Stand} normal {pick?.Normal} start {(pick != null ? pick.Stand + pick.Normal * 24f : default)} yaw {(pick != null ? new Vector(-pick.Normal.X, -pick.Normal.Y, 0f).Rotation().Yaw & 0xffff : 0)}: {log}"));
        foreach (var c in log.Climb.Where((_, i) => i % 6 == 0))
            _o.WriteLine(FormattableString.Invariant($"  {c.Seq,-13} {c.Frame:0.000} move {c.Move} loc {c.LocZ:0.0} drawn {c.Drawn:0.0} old {c.Old:0.0}"));
        AssertClimb(log);
    }

    // ------------------------------------------------------------------------------------------------ L69 / L70 Peeves

    sealed class PeevesRun
    {
        public BossRailMove P;
        public int EncounterF = -1, DefeatF = -1, BarEndF = -1, GoneF = -1, Cut17StartF = -1, Cut17EndF = -1, MusicStopF = -1, Hits;
        public bool BossCam, StandardCam, ModernActive, BarShown;
        public string PeevesStateAtCut17End;
        public readonly List<string> Music = new();
        public readonly List<string> States = new();
        public readonly List<string> Spells = new();
    }

    /// <summary>
    /// Ch2Skurge: Harry walks into CutScene11 (Peeves' entrance), the scene ends with BossPeevesTrigger → the encounter.
    /// <paramref name="beforeTick"/> runs before each tick of the fight. Once CutScene17 has ended, Harry is taken to
    /// NewMusicTrigger1 (behind the bars Peeves' defeat opens).
    /// </summary>
    PeevesRun FightPeeves(Action<H22FlowTests.Run, int, harry, BossRailMove, PeevesRun> beforeTick, Func<int, PeevesRun, DeviceInput> input, int last = 6400)
    {
        var pr = new PeevesRun();
        CutScene cut17 = null;
        var r = H24TransitionTests.Leg("Ch2Skurge", H26SkurgeTests.Ch2Travel, 40, last, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [3000] = run =>
            {
                var cs = run.World.FindActor("CutScene11");
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, cs.Location.X, cs.Location.Y, cs.Location.Z, h.Rotation.Yaw);
                h.AddToSpellBook(typeof(spellSkurge));   // learnt in the Skurge lesson (the story)
            },
        }, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            pr.P ??= run.World.Actors.OfType<BossRailMove>().FirstOrDefault();
            cut17 ??= run.World.FindActor("CutScene17") as CutScene;
            var p = pr.P;
            if (p != null && !p.bDeleteMe)
            {
                var st = p.GetStateName().Text;
                if (pr.States.Count == 0 || pr.States[^1].Split(' ')[0] != st) pr.States.Add($"{st} f={f}");
            }
            if (p != null && p.bDeleteMe && pr.GoneF < 0) pr.GoneF = f;
            foreach (var e in run.World.Events)
            {
                if (e.Kind == SimEventKind.StreamMusic) pr.Music.Add($"f={f} play {e.Asset}");
                if (e.Kind == SimEventKind.StopStreamMusic)
                {
                    pr.Music.Add($"f={f} stop {(e.Id == 0 ? "all" : "#" + e.Id)} by {e.Source?.ObjectName}");
                    if (pr.DefeatF > 0 && pr.MusicStopF < 0) pr.MusicStopF = f;
                }
            }
            foreach (var sp in run.World.Actors.OfType<baseSpell>())
                if (sp.Owner == h && !pr.Spells.Contains(sp.ObjectName.Text)) pr.Spells.Add(sp.ObjectName.Text);
            if (p == null) return;
            if (h.BossTarget == p && pr.EncounterF < 0) pr.EncounterF = f;
            if (h.BossTarget == p)
            {
                if (h.Cam.IsInState("StateBossCam")) pr.BossCam = true;
                if (h.Cam.IsInState("StateStandardCam")) pr.StandardCam = true;
                if (h.ModernActive) pr.ModernActive = true;
                if ((h.myHUD as HPHud)?.managerEnemyHealth?.Enemy == p) pr.BarShown = true;
            }
            if (pr.DefeatF < 0 && p.iNumHits >= p.iNumHitsToBeat) pr.DefeatF = f;
            if (pr.DefeatF > 0 && pr.BarEndF < 0 && (h.myHUD as HPHud)?.managerEnemyHealth == null) pr.BarEndF = f;
            if (cut17 != null && cut17.bPlaying && pr.Cut17StartF < 0) pr.Cut17StartF = f;
            if (cut17 != null && pr.Cut17StartF > 0 && !cut17.bPlaying && pr.Cut17EndF < 0)
            {
                pr.Cut17EndF = f;
                pr.PeevesStateAtCut17End = p.bDeleteMe ? "destroyed" : p.GetStateName().Text;
            }
        }, f => input == null ? null : new List<DeviceInput> { input(f, pr) },
        beforeEach: (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var p = pr.P;
            if (p != null && !p.bDeleteMe && pr.EncounterF > 0 && pr.DefeatF < 0) beforeTick(run, f, h, p, pr);
            // Once CutScene17 is over, Harry walks out past the open bars (NewMusicTrigger1, FadeOutAllSongs).
            var nmt = run.World.FindActor("NewMusicTrigger1");
            if (pr.Cut17EndF > 0 && f == pr.Cut17EndF + 60)
                H23WillowTests.Teleport(h, nmt.Location.X, nmt.Location.Y - 200f, nmt.Location.Z + 10f, 16384);
            if (pr.Cut17EndF > 0 && f > pr.Cut17EndF + 60 && f <= pr.Cut17EndF + 120)
            {
                h.Move(new Vector(0f, 4f, 0f));   // the touch runs here, outside the tick: its events are read now
                foreach (var e in run.World.Events)
                    if (e.Kind == SimEventKind.StopStreamMusic)
                    {
                        pr.Music.Add($"f={f} stop {(e.Id == 0 ? "all" : "#" + e.Id)} by {e.Source?.ObjectName}");
                        if (pr.MusicStopF < 0) pr.MusicStopF = f;
                    }
            }
            if (pr.Cut17EndF > 0 && f == pr.Cut17EndF + 121)
            {
                var t = (Trigger)nmt;
                _o.WriteLine(FormattableString.Invariant($"harry {h.Location} {h.GetStateName()} trigger {nmt.Location} r {nmt.CollisionRadius} h {nmt.CollisionHeight} coll {nmt.bCollideActors}; touching {string.Join(",", h.Touching.Where(x => x != null).Select(x => x.ObjectName.Text))}; relevant {t.IsRelevant(h)} type {t.TriggerType} active {t.bInitiallyActive} state {t.GetStateName()} class {t.GetType().FullName}"));
            }
        });
        _o.WriteLine(FormattableString.Invariant($"encounter {pr.EncounterF} defeat {pr.DefeatF} (hits {pr.Hits}) bar end {pr.BarEndF} CutScene17 {pr.Cut17StartF}..{pr.Cut17EndF} peeves at its end: {pr.PeevesStateAtCut17End}, gone {pr.GoneF}; music stop after the defeat {pr.MusicStopF}"));
        _o.WriteLine($"cams: boss {pr.BossCam} standard {pr.StandardCam}; modern active {pr.ModernActive}; bar shown {pr.BarShown}");
        foreach (var m in pr.Music) _o.WriteLine("music " + m);
        foreach (var s in pr.States.Take(60)) _o.WriteLine("peeves " + s);
        _o.WriteLine("spells " + string.Join(",", pr.Spells.Take(30)));
        foreach (var e in CutDiagnostics.Errors(r.World).Take(10)) _o.WriteLine("CutError " + e);
        return pr;
    }

    /// <summary>
    /// L70: Peeves beaten (five Skurge hits, HandleSpellSkurge as the spell does). As the original: his bar ends at zero
    /// health (EnemyHealthManager.RenderHudItemManager → End), CutScene17 flies him to ExitPoint02 and sends him to
    /// HPawn.stateDestroy (destroyed three ticks later), and his song (MusicTrigger3 'MusicPeeves', started by CutScene11)
    /// fades out where the original fades it — NewMusicTrigger1 (FadeOutAllSongs) behind the bars his defeat opens.
    /// </summary>
    [SkippableFact]
    public void L70BeatenPeevesBarMusicAndExit()
    {
        var pr = FightPeeves((run, f, h, p, x) =>
        {
            if (f > x.EncounterF + 60 && (f - x.EncounterF) % 180 == 0 && p.iNumHits < p.iNumHitsToBeat) { p.HandleSpellSkurge(null, p.Location); x.Hits++; }
        }, null);
        Assert.True(pr.EncounterF > 0, "the encounter starts");
        Assert.True(pr.BarShown, "his bar is shown during the fight");
        Assert.True(pr.BossCam && !pr.ModernActive, "classic camera: the original boss camera (L69 leaves it)");
        Assert.True(pr.DefeatF > 0, "beaten");
        Assert.InRange(pr.BarEndF - pr.DefeatF, 0, 3);
        Assert.Contains(pr.Music, m => m.Contains("Peeves_chase"));
        Assert.True(pr.Cut17EndF > 0, "CutScene17 (his exit) played");
        Assert.True(pr.GoneF > 0 && pr.GoneF <= pr.Cut17EndF, "destroyed by stateDestroy before the scene released Harry");
        Assert.True(pr.MusicStopF > 0, "his song stops at NewMusicTrigger1");
    }

    /// <summary>
    /// L69: the same fight with the modern scheme: the boss camera is replaced by the standard (modern) camera, Harry is
    /// not turned to Peeves, and Skurge goes where the crosshair is — aimed at Peeves it hits him (five casts beat him),
    /// aimed away from him it misses (no auto-aim).
    /// </summary>
    [SkippableFact]
    public void L69ModernBossFightAimsByHand()
    {
        int hitsBeforeMiss = -1, hitsAfterMiss = -1;
        var pr = FightPeeves((run, f, h, p, x) =>
        {
            // Aim: the view at Peeves (or 90° away for one cast), as the mouse would.
            int k = f - x.EncounterF;
            bool away = k >= 330 && k < 460;
            var target = p.Location + new Vector(0f, 0f, p.CollisionHeight * 0.3f);
            var rot = (target - ModernAim.Pivot(h.Location, h.ViewRotation.Yaw, h.ModernShoulder)).Rotation();
            if (away) rot.Yaw += 16384;
            rot.Roll = 0;
            h.Cam.rCurrRotation = rot; h.Cam.rDestRotation = rot;
            h.ViewRotation = rot;
            if (k == 330) hitsBeforeMiss = p.iNumHits;
            if (k == 460) hitsAfterMiss = p.iNumHits;
            x.Hits = p.iNumHits;
            if (k < 500 && (k % 120 == 10 || k % 120 == 39 || k % 120 == 42 || k % 120 == 70))
                _o.WriteLine($"k {k} aiming {h.bIsAiming} alt {h.bAltFire} chan {h.HarryAnimChannel?.GetStateName()} cursor {h.SpellCursor?.GetStateName()} locked {h.SpellCursor?.aCurrentTarget?.ObjectName} poss {h.SpellCursor?.aPossibleTarget?.ObjectName} canCast {h.bCanCast} auto {(h.Weapon as baseWand)?.bAutoSelectSpell} spell {(h.Weapon as baseWand)?.CurrentSpell?.Name} state {h.GetStateName()} modern {h.ModernActive} dist {(p.Location - h.Location).Size():0} vul {p.eVulnerableToSpell} los {h.SpellCursor?.fLOS_Distance} end {h.SpellCursor?.vLOS_End} hit {h.SpellCursor?.bHitSomething} cursorLoc {h.SpellCursor?.Location} peeves {p.Location} r {p.CollisionRadius} ch {p.CollisionHeight} coll {p.bCollideActors} proj {p.bProjTarget}");
        }, (f, x) =>
        {
            var d = new DeviceInput { Buttons = DeviceButtons.ModernControls };
            if (x.EncounterF > 0 && x.DefeatF < 0)
            {
                int k = f - x.EncounterF;
                // Hold the cast button 40 ticks every 120 (released → cast), from 1 s into the fight.
                if (k > 60 && (k % 120) < 40) { d.Buttons |= DeviceButtons.AltFire; if (k % 120 == 0) d.Pressed = DeviceButtons.AltFire; }
            }
            return d;
        }, 7600);
        _o.WriteLine($"hits before the aimed-away cast {hitsBeforeMiss}, after {hitsAfterMiss}");
        Assert.True(pr.EncounterF > 0, "the encounter starts");
        Assert.True(pr.ModernActive, "modern aim during the fight");
        Assert.True(pr.StandardCam, "the standard (modern) camera");
        Assert.True(pr.DefeatF > 0, "aimed Skurge casts beat Peeves");
        Assert.Equal(hitsBeforeMiss, hitsAfterMiss);
        Assert.True(pr.BarEndF > 0 && pr.GoneF > 0, "then as L70");
    }
}
