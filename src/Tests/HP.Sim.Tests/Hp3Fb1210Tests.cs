using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// FB1210 (owner feedback on build hp_2026-12-10b), HP3 Dementors: D1 the Dementors' sounds (DementorBoss.PlaySound as
/// the script), D2 their overlay animation channels (12: arms up / ExitWardrobe, 13: BlownBack / Hit / HitRecover) and
/// the main channel per phase (approach → hit → death), D3 the modern aim in Lupin's cellar trap (HP3_Adv2ExpPatronum).
/// </summary>
public class Hp3Fb1210Tests
{
    readonly ITestOutputHelper _o;
    public Hp3Fb1210Tests(ITestOutputHelper o) { _o = o; }

    /// <summary>The sounds the Dementors played (tick, dementor, state, sound, volume, radius, duration), captured per step.</summary>
    sealed class Capture
    {
        public readonly List<(long Tick, DementorBoss D, string State, string Sound, float Vol, float Pitch, float Radius, float Duration)> Sounds = new();

        public void Take(World w)
        {
            foreach (var e in w.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Source is DementorBoss d)
                    Sounds.Add((w.FrameCount, d, d.GetStateName().ToString(), e.Asset, e.A, e.B, e.C, e.Duration));
        }

        public IEnumerable<string> Of(DementorBoss d, string state) => Sounds.Where(s => s.D == d && s.State == state).Select(s => s.Sound);
    }

    /// <summary>Aims at <paramref name="target"/> until the cursor locks it and charges Expecto Patronum to <paramref name="level"/>
    /// (as Hp3Adv2Tests.ChargeAt, every tick through <see cref="Run.Step"/> so the capture sees it).</summary>
    static bool ChargeAt(Run r, Actor target, int level = 2)
    {
        var c = r.controller;
        DeviceInput Aim(int i)
        {
            var cam = c.rCameraRot();
            var aim = (target.Location - c.vCameraStart()).Rotation();
            return new DeviceInput
            {
                aTurn = Math.Clamp((short)(aim.Yaw - cam.Yaw) / 3000f, -1f, 1f),
                aLookUp = Math.Clamp((short)(aim.Pitch - cam.Pitch) / 3000f, -1f, 1f),
                Buttons = i >= 25 ? DeviceButtons.Fire : DeviceButtons.None,
            };
        }
        bool locked = false;
        for (int i = 0; i < 240 && !locked; i++)
        {
            r.Step(new[] { Aim(i) });
            locked = (c.Cursor as SpellCursor)?.aCurrentTarget == target;
        }
        if (!locked) return false;
        var hero = r.Hero as HPCharacter;
        for (int i = 0; i < 180; i++)
        {
            var spell = hero?.Wand?.currentSpell as PatronumSpell;
            if (spell != null && spell.IsInState("StateCharge") && spell.currentCIndex >= level && spell.fTimeChargingSoFar >= spell.CInfos[level].fTimeWhenChargeEnds - 0.35f) break;
            r.Step(new[] { Aim(100) });
        }
        r.Step(null);
        return true;
    }

    /// <summary>The cellar of HP3_Adv2ExpPatronum with Lupin's trap running: the hero put on the cellar floor at
    /// Trigger11 (the fall from the trap doors lands next to it) and its event BoggartSurprise sent (Trigger11's touch,
    /// as the by-input route in Hp3Adv2Tests), the trap (DementorManager0) started, its three boggarts closing in.</summary>
    internal static (Run r, DementorManager dm) CellarTrap(ITestOutputHelper o)
    {
        var r = Hp3Adv2Tests.Start(o);
        var trig = r.w.FindActor("Trigger11");
        var dm = r.w.Actors.OfType<DementorManager>().First(d => d.Tag == "BoggartSurprise");
        r.w.FarMoveActor(r.Hero, trig.Location + new Vector(0f, 0f, 60f), false, true);
        r.Idle(30);
        if (!dm.bStarted) dm.Trigger(trig, r.Hero);
        r.Idle(60 * 10, () => dm.bStarted && KWCutScene.Playing(r.w) == null);
        r.Idle(60 * 4);
        return (r, dm);
    }

    /// <summary>Modern-controls aim at <paramref name="target"/> (mouse toward it, the modern bit set), fire held after
    /// 25 ticks; true when the cursor locks it within <paramref name="ticks"/>.</summary>
    internal static bool ModernAimAndLock(Run r, Actor target, Action<int> trace = null, int ticks = 240)
    {
        var c = r.controller;
        for (int i = 0; i < ticks; i++)
        {
            var cam = c.rCameraRot();
            var aim = (target.Location - (c.ModernActive ? c.ModernPivot() : c.vCameraStart())).Rotation();
            int dy = (short)(aim.Yaw - cam.Yaw), dp = (short)(aim.Pitch - cam.Pitch);
            var input = new DeviceInput
            {
                MouseX = Math.Clamp(dy / 40f, -60f, 60f),
                MouseY = Math.Clamp(dp / 40f, -60f, 60f),
                Buttons = DeviceButtons.ModernControls | (i >= 25 ? DeviceButtons.Fire : DeviceButtons.None),
            };
            r.Step(new[] { input });
            trace?.Invoke(i);
            if ((c.Cursor as SpellCursor)?.aCurrentTarget == target) return true;
        }
        return false;
    }

    /// <summary>
    /// D3: Lupin's trap at the end of the Patronus lesson (the cellar's three boggarts, DementorManager0 'BoggartSurprise',
    /// started by Trigger11 outside a cut scene): the manager holds the hero in StateNoPawnMoveCanTurn (it extends
    /// PlayerWalking: he cannot walk but turns, aims and casts). With modern controls on, the modern rules must apply there
    /// as in PlayerWalking (the view turned by the mouse, the aim line from the shoulder) and the cursor must lock a boggart.
    /// </summary>
    [SkippableFact]
    public void D3_ModernAimInLupinsCellarTrap()
    {
        var (r, dm) = CellarTrap(_o);
        var c = r.controller;
        var boggarts = r.w.Actors.OfType<DementorBoss>().Where(d => !d.bDeleteMe && d.dm == dm && d.IsActive()).ToList();
        _o.WriteLine($"trap: manager {dm.bStarted} controller {c.GetStateName()} pawn {r.Hero?.GetStateName()} cam {c.Camera?.GetStateName()} sync {c.Camera?.bSyncRotationWithTarget} trans {c.Camera?.bTransitioning} basecam {c.bUseBaseCam}; boggarts {string.Join(" ", boggarts.Select(b => $"{b.ObjectName}:{b.GetStateName()}"))}");
        Assert.True(dm.bStarted);
        Assert.Equal("StateNoPawnMoveCanTurn", c.GetStateName().ToString());
        Assert.NotEmpty(boggarts);
        var target = boggarts.OrderBy(b => (b.Location - r.Hero.Location).Size2D()).First();
        bool locked = ModernAimAndLock(r, target, i =>
        {
            if (i % 20 == 0) _o.WriteLine($"  {i}: modern {c.bModernControls} active {c.ModernActive} state {c.GetStateName()} cam {c.Camera?.GetStateName()} view {c.rCameraRot()} los {(c.Cursor as SpellCursor)?.vLOS_Start} locked {(c.Cursor as SpellCursor)?.aCurrentTarget?.ObjectName}");
        });
        Assert.True(c.ModernActive, "the modern rules apply in the trap (StateNoPawnMoveCanTurn)");
        Assert.True(locked, $"the modern aim locks {target.ObjectName}");
        var los = (c.Cursor as SpellCursor).vLOS_Start;
        Assert.True((los - c.ModernPivot()).Size() < 1f, $"the aim line starts at the shoulder pivot ({los} vs {c.ModernPivot()})");
        Assert.Equal("StateNoPawnMoveCanTurn", c.GetStateName().ToString());

        // A full charge by the modern aim freezes it (the trap is fought with the modern controls).
        var hero = r.Hero as HPCharacter;
        for (int i = 0; i < 180; i++)
        {
            var spell = hero?.Wand?.currentSpell as PatronumSpell;
            if (spell != null && spell.IsInState("StateCharge") && spell.currentCIndex >= 2 && spell.fTimeChargingSoFar >= spell.CInfos[2].fTimeWhenChargeEnds - 0.35f) break;
            r.Step(new[] { new DeviceInput { Buttons = DeviceButtons.ModernControls | DeviceButtons.Fire } });
        }
        r.Step(new[] { new DeviceInput { Buttons = DeviceButtons.ModernControls } });
        r.Idle(120, () => target.IsInState("stateFrozen"));
        Assert.True(target.IsInState("stateFrozen"), "the modern-aimed full Patronus freezes the boggart");
    }

    /// <summary>D3, classic controls unchanged: in the same trap without the modern bit the modern rules stay off and the
    /// original aim (the camera turned toward the boggart, fire held) still locks it.</summary>
    [SkippableFact]
    public void D3_ClassicAimInLupinsCellarTrapUnchanged()
    {
        var (r, dm) = CellarTrap(_o);
        var c = r.controller;
        var target = r.w.Actors.OfType<DementorBoss>().Where(d => !d.bDeleteMe && d.dm == dm && d.IsActive()).OrderBy(b => (b.Location - r.Hero.Location).Size2D()).First();
        var locked = Hp3Ch1Tests.AimAndLock(r.host, c, target);
        Assert.False(c.bModernControls);
        Assert.False(c.ModernActive);
        Assert.Equal(target, locked);
        Assert.Equal("StateNoPawnMoveCanTurn", c.GetStateName().ToString());
    }

    static float FrameSpan(List<float> frames) => frames.Count == 0 ? 0f : frames.Max() - frames.Min();

    /// <summary>
    /// D1 + D2 at the lake (HP3_DementorBattle, GState085): a Dementor of the first wave approaches (groan, snarl and
    /// move-towards sounds; 'patrol' then AttackApproachFly advancing on the main channel; the arms-up channel 12 blended
    /// in while the cursor is locked on it), is frozen by a full Patronus (breath04 + scream at volume 10, then
    /// obelisk_engage04 and screech08; Hit on the action channel 13 blended in, its end → HitSwat on the main channel and
    /// 13 blended out; the main rate eased toward HitAnim_TargetRate) and dies with its wave (scream, suck01,
    /// mbom_page_death01, dementor_explode01 at radius 800, a death puff; DementorDeathEffect). Every sound resolves (a
    /// duration from the sound package).
    /// </summary>
    [SkippableFact]
    public void D1D2_DementorBattle_SoundsAndAnimationsPerPhase()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_DementorBattle", "GSTATE085");
        var cap = new Capture();
        var mainSeqs = new Dictionary<DementorBoss, List<string>>();
        var frames = new Dictionary<(DementorBoss, string), List<float>>();
        var ch12 = new HashSet<string>();
        var ch13 = new List<(DementorBoss D, string Seq, float Frame, float Alpha, string Main)>();
        r.AfterStep = () =>
        {
            cap.Take(r.w);
            foreach (var d in r.w.Actors.OfType<DementorBoss>().Where(x => !x.bDeleteMe && x.bCreatureActivated))
            {
                if (!mainSeqs.TryGetValue(d, out var l)) mainSeqs[d] = l = new List<string>();
                string seq = d.AnimSequence.ToString();
                if (l.Count == 0 || l[^1] != seq) l.Add(seq);
                string st = d.GetStateName().ToString();
                if (!frames.TryGetValue((d, st), out var fl)) frames[(d, st)] = fl = new List<float>();
                fl.Add(d.AnimFrame);
                if (d.Ch12Alpha > 0f) ch12.Add($"{d.Ch12Seq}");
                if (!d.Ch13Seq.IsNone) ch13.Add((d, d.Ch13Seq.ToString(), d.Ch13Frame, d.Ch13Alpha, seq));
            }
        };
        var dm = (DementorManager)r.w.FindActor("DementorManager1");
        Assert.True(dm.bStarted);
        // Approach: wait until a Dementor of the wave is closing in.
        DementorBoss target = null;
        r.Idle(60 * 30, () => (target = r.w.Actors.OfType<DementorBoss>().FirstOrDefault(d => !d.bDeleteMe && d.Tag == "DementorBossBattleOne" && d.IsInState("stateMoveTowards2"))) != null);
        Assert.NotNull(target);
        r.Idle(60);
        var approachFrames = frames[(target, "stateMoveTowards2")];
        _o.WriteLine($"{target.ObjectName} approach: main {string.Join(" > ", mainSeqs[target])}; frames {approachFrames.Count} span {FrameSpan(approachFrames):0.00}; sounds {string.Join(", ", cap.Sounds.Where(s => s.D == target).Select(s => $"{s.State}:{s.Sound}"))}");
        Assert.Contains("patrol", mainSeqs[target]);
        Assert.Equal("AttackApproachFly", mainSeqs[target][^1]);
        Assert.True(FrameSpan(approachFrames) > 0.5f, "AttackApproachFly advances while it closes in");
        Assert.Contains(cap.Of(target, "stateGroan"), s => s.Contains("dementor_breath0") || s.Contains("dementor_screech05"));   // the snarl
        Assert.NotEmpty(cap.Of(target, "stateMoveTowards2"));   // PlayMoveTowardsSound at Begin

        // Hit: a full charge freezes it.
        Assert.True(ChargeAt(r, target), "the cursor locks the Dementor");
        r.Idle(60 * 3, () => target.IsInState("stateFrozen") && target.AnimSequence == "HitSwat" && target.Ch13Alpha == 0f);
        var frozen = cap.Of(target, "stateFrozen").ToList();
        var hits = ch13.Where(c => c.D == target).ToList();
        _o.WriteLine($"hit: sounds {string.Join(", ", frozen)}; ch12 drawn {string.Join(",", ch12)}; ch13 {string.Join(" ", hits.Where((c, i) => i % 15 == 0).Select(c => FormattableString.Invariant($"{c.Seq}@{c.Frame:0.00}a{c.Alpha:0.00}/{c.Main}")))}");
        Assert.Contains("AlertLeft", ch12);   // the arms raised while the cursor was locked on a Dementor
        Assert.Contains("SoundEffects.Creatures.dementor_breath04", frozen);
        Assert.Contains("SoundEffects.Creatures.dementor_scream", frozen);
        Assert.Contains("SoundEffects.Objects.obelisk_engage04", frozen);
        Assert.Contains("SoundEffects.Creatures.dementor_screech08", frozen);
        Assert.Contains(hits, c => c.Seq == "Hit" && c.Alpha >= 0.99f);
        Assert.True(hits.Where(c => c.Seq == "Hit").Select(c => c.Frame).Distinct().Count() > 20, "Hit advances on the action channel");
        Assert.Equal("HitSwat", target.AnimSequence.ToString());
        Assert.Contains(hits, c => c.Seq == "Hit" && c.Main == "HitSwat" && c.Alpha > 0f && c.Alpha < 1f);   // blended out over HitSwat

        // Death: the whole wave frozen at once.
        var others = r.w.Actors.OfType<DementorBoss>().Where(d => !d.bDeleteMe && d.Tag == target.Tag && d != target && d.IsActive()).ToList();
        foreach (var o in others) Assert.True(ChargeAt(r, o), $"the cursor locks {o.ObjectName}");
        int effects = 0;
        r.AfterStep += () => effects = Math.Max(effects, r.w.Actors.OfType<DementorDeathEffect>().Count(e => !e.bDeleteMe));
        r.Idle(60 * 6, () => target.bDeleteMe);
        var died = cap.Of(target, "stateDie").ToList();
        _o.WriteLine($"death: {string.Join(", ", died)}; death effects {effects}");
        Assert.True(target.bDeleteMe, "the frozen wave dies");
        Assert.Contains("SoundEffects.Creatures.dementor_scream", died);
        Assert.Contains("SoundEffects.Creatures.dementor_suck01", died);
        Assert.Contains("SoundEffects.Creatures.mbom_page_death01", died);
        Assert.Contains("SoundEffects.Creatures.dementor_explode01", died);
        Assert.Contains(cap.Sounds, s => s.D == target && s.Sound.EndsWith("dementor_explode01") && s.Radius == 800f && s.Vol == 9000f);
        Assert.True(effects > 0, "stateDie spawns a DementorDeathEffect");
        Assert.All(cap.Sounds, s => Assert.True(s.Duration > 0f, $"{s.Sound} resolves in the sound package"));
    }

    /// <summary>
    /// D1 + D2 for the boggarts (HP3_Adv2ExpPatronum, the first cabinet: DementorManager BoggartUno with
    /// bDementorsComeOutOfCabinet): the boggart comes out of its cabinet with ExitWardrobe on channel 12 (blended in, to its
    /// end — FinishAnim(12) — then out), a half-charged Patronus knocks it back (a breath sound at volume 10, BlownBack
    /// looped on channel 13 blended in and out again), a full one freezes it (the freeze sounds, Hit on 13) and it dies
    /// (FirstDementorDead: the death sounds).
    /// </summary>
    [SkippableFact]
    public void D1D2_Boggart_CabinetKnockBackFreezeAndDeath()
    {
        var r = Hp3Adv2Tests.Start(_o);
        // Neither boggart manager of the shipped level sets bDementorsComeOutOfCabinet (no DementorManager in HP3 does), so
        // StateActive's ExitWardrobe / FinishAnim(12) path is exercised here by turning it on for the first cabinet.
        foreach (var m in r.w.Actors.OfType<DementorManager>()) Assert.False(m.bDementorsComeOutOfCabinet);
        r.w.Actors.OfType<DementorManager>().First(m => m.Tag == "BoggartUno").bDementorsComeOutOfCabinet = true;
        Hp3Adv2Tests.Practice(r);
        r.WaitScenes();
        var cap = new Capture();
        var ch12 = new List<(string Seq, float Frame, float Alpha, string State)>();
        var ch13 = new List<(string Seq, float Frame, float Alpha, string State)>();
        DementorBoss boggart = null;
        r.AfterStep = () =>
        {
            cap.Take(r.w);
            boggart ??= r.w.Actors.OfType<DementorBoss>().FirstOrDefault(d => !d.bDeleteMe && d.Tag == "Boggart" && d.bCreatureActivated);
            if (boggart != null && !boggart.bDeleteMe)
            {
                ch12.Add((boggart.Ch12Seq.ToString(), boggart.Ch12Frame, boggart.Ch12Alpha, boggart.GetStateName().ToString()));
                ch13.Add((boggart.Ch13Seq.ToString(), boggart.Ch13Frame, boggart.Ch13Alpha, boggart.GetStateName().ToString()));
            }
        };
        Hp3Adv2Tests.WalkTo(r, new Vector(2592f, 3480f, -431f), "walk to the boggart room", () => r.Played("7036ADV2Bog1Intro"));
        r.WaitScenes();
        r.Idle(60 * 10, () => boggart != null && boggart.IsInState("stateMoveTowards2"));
        Assert.NotNull(boggart);
        var exit = ch12.Where(c => c.Seq == "ExitWardrobe").ToList();
        _o.WriteLine($"cabinet: ExitWardrobe {exit.Count} ticks, frames {exit.FirstOrDefault().Frame:0.00}..{exit.LastOrDefault().Frame:0.00}, alpha max {exit.Select(c => c.Alpha).DefaultIfEmpty().Max():0.00}");
        Assert.True(exit.Count > 60, "ExitWardrobe plays on channel 12");
        Assert.True(exit.Max(c => c.Alpha) > 0.99f, "blended in");
        Assert.True(exit.Where(c => c.State == "StateActive").Max(c => c.Frame) > 0.95f, "StateActive waits for its end (FinishAnim(12))");

        Assert.True(ChargeAt(r, boggart, level: 1), "the cursor locks the boggart");
        r.Idle(60 * 3, () => boggart.IsInState("stateKnockBack"));
        Assert.True(boggart.IsInState("stateKnockBack"), "a half charge knocks the boggart back");
        r.Idle(60 * 6, () => boggart.IsInState("stateMoveTowards2") && boggart.Ch13Alpha == 0f);
        var knock = ch13.Where(c => c.Seq == "BlownBack").ToList();
        _o.WriteLine($"knock-back: sounds {string.Join(", ", cap.Of(boggart, "stateKnockBack").Concat(cap.Sounds.Where(s => s.D == boggart && s.Sound.Contains("breath0")).Select(s => s.State + ":" + s.Sound)))}; BlownBack {knock.Count} ticks alpha max {knock.Select(c => c.Alpha).DefaultIfEmpty().Max():0.00}");
        Assert.Contains(cap.Sounds, s => s.D == boggart && s.Vol == 10f && (s.Sound.EndsWith("dementor_breath02") || s.Sound.EndsWith("dementor_breath03") || s.Sound.EndsWith("dementor_breath04")));
        Assert.True(knock.Count > 10 && knock.Max(c => c.Alpha) > 0.3f, "BlownBack on the action channel");
        Assert.True(knock.Select(c => c.Frame).Distinct().Count() > 10, "BlownBack advances");

        Assert.True(ChargeAt(r, boggart), "a full charge");
        r.Idle(60 * 10, () => boggart.bDeleteMe);
        _o.WriteLine($"freeze/death: {string.Join(", ", cap.Sounds.Where(s => s.D == boggart && (s.State == "stateFrozen" || s.State == "stateDie")).Select(s => s.State + ":" + s.Sound))}");
        Assert.Contains(ch13, c => c.Seq == "Hit" && c.Alpha > 0.99f);
        Assert.Contains("SoundEffects.Objects.obelisk_engage04", cap.Of(boggart, "stateFrozen"));
        Assert.Contains("SoundEffects.Creatures.dementor_explode01", cap.Of(boggart, "stateDie"));
        Assert.True(r.Played("70392ndbogbatt") || boggart.bDeleteMe);
        Assert.All(cap.Sounds, s => Assert.True(s.Duration > 0f, $"{s.Sound} resolves in the sound package"));
    }
}
