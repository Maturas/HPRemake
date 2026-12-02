using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.7 (agent hp3fx, owner feedback FB1119 T2/T5) on the Hogwarts Express: a skipped cut scene's own song stops
/// (T2, not the original — labelled), and a cast speaks the spell's name, shows the spell symbol (SpellGesture) while
/// locked on and leaves the hero in his idle animation with no spell effect left behind (T5). Skips without HP3\.
/// </summary>
public class Hp3FxTests
{
    readonly ITestOutputHelper _o;
    public Hp3FxTests(ITestOutputHelper o) { _o = o; }

    /// <summary>T2: the intro starts hogwarts_intro with Loop=False; skipping it (KWCutScene.ForceFinish) fades every song
    /// out over 1 s and starts no non-looping song while the rest of the scene runs through.</summary>
    [SkippableFact]
    public void Hp3Skip_StopsTheSkippedScenesSong()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var music = new List<string>();
        for (int k = 0; k < 360; k++)
        {
            host.Step(host.Tick, null);
            foreach (var e in host.Events) if (e.Kind == SimEventKind.StreamMusic || e.Kind == SimEventKind.StopStreamMusic) music.Add($"t{k} {e.Kind} {e.Asset} fade {e.A} loop {e.C}");
        }
        foreach (var m in music) _o.WriteLine("before: " + m);
        Assert.Equal("hogwarts_intro", Hp3Game.CurrentSong(w), ignoreCase: true);
        Assert.True(Hp3CutSceneSkip.ForceFinish(w));
        var after = new List<SimEvent>();
        after.AddRange(host.Events.Where(e => e.Kind == SimEventKind.StreamMusic || e.Kind == SimEventKind.StopStreamMusic));
        // ForceFinish runs outside a tick here: its events are in the world's list until the next step.
        after.AddRange(w.Events.Where(e => e.Kind == SimEventKind.StreamMusic || e.Kind == SimEventKind.StopStreamMusic));
        int i = 0;
        for (; i < 60 * 30 && Hp3CutSceneSkip.SequenceRunning(w); i++)
        {
            Hp3CutSceneSkip.SkipLines(w);
            host.Step(host.Tick, null);
            after.AddRange(host.Events.Where(e => e.Kind == SimEventKind.StreamMusic || e.Kind == SimEventKind.StopStreamMusic));
        }
        foreach (var e in after) _o.WriteLine($"skip: {e.Kind} {e.Asset} fade {e.A} stab {e.B} loop {e.C}");
        foreach (var l in CutLog.Lines(w).Where(l => l.Contains("song") || l.Contains("not started"))) _o.WriteLine("  " + l);
        Assert.False(Hp3CutSceneSkip.SequenceRunning(w));
        Assert.Contains(after, e => e.Kind == SimEventKind.StopStreamMusic && Math.Abs(e.A - Hp3Game.SkippedMusicFade) < 1e-4);
        Assert.DoesNotContain(after, e => e.Kind == SimEventKind.StreamMusic && e.C == 0f);
        Assert.Null(Hp3Game.CurrentSong(w));
    }

    /// <summary>T2 control: the intro played to its end keeps its song (the original: hogwarts_intro runs out by itself).</summary>
    [SkippableFact]
    public void Hp3Intro_PlayedThrough_KeepsItsSong()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Hp3SpellTests.RunIntro(w, host);
        Assert.Equal("hogwarts_intro", Hp3Game.CurrentSong(w), ignoreCase: true);
    }

    /// <summary>
    /// T5 on the Alohomora padlock (0020): while locked on with fire held the SpellGesture shows the AlohomoraSpell symbol
    /// and floats toward the padlock; the release makes harry say his incantation (AllDialog.PC_hry_SpellCasting_43 on
    /// SLOT_Interact, no subtitle); after the cast harry's channel 0 is his idle again (not Cast1's last frame), the
    /// gesture is hidden and no charge/flight effect is left.
    /// </summary>
    [SkippableFact]
    public void Hp3Cast_SpeaksShowsTheSymbolAndEndsClean()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Hp3SpellTests.RunIntro(w, host);
        var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
        var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
        Assert.True(harry.SetLocation(t2.Location + new Vector(0, 0, 10)));
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Hp3SpellTests.WaitCut(w, host);
        var hc = Hp3Game.GetHeroController(w);
        var sc = Assert.IsType<SpellCursor>(hc.Cursor);
        var alo = (Trigger)w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
        Assert.Single(sc.SpellGestures);
        var g = sc.SpellGestures[0];
        Assert.True(g.bHidden, "the gesture is hidden before aiming");
        var before = new HashSet<HP.Game.HP3.Engine.Emitter>(w.AllActors<HP.Game.HP3.Engine.Emitter>());
        int lockedAt = -1, shown = 0;
        float firstDist = -1f, lastDist = -1f;
        var spoken = new List<SimEvent>();
        for (int t = 0; t < 60 * 6; t++)
        {
            var cam = hc.rCameraRot();
            var want = (alo.Location - hc.vCameraStart()).Rotation();
            int dy = (short)(want.Yaw - cam.Yaw), dp = (short)(want.Pitch - cam.Pitch);
            bool hold = t >= 20 && (lockedAt < 0 || t < lockedAt + 40);
            host.Step(host.Tick, new[] { new DeviceInput { aTurn = Math.Clamp(dy / 3000f, -1f, 1f), aLookUp = Math.Clamp(dp / 3000f, -1f, 1f), Buttons = hold ? DeviceButtons.Fire : DeviceButtons.None } });
            foreach (var e in host.Events) if (e.Kind == SimEventKind.PlaySound && e.Asset != null && e.Asset.StartsWith("AllDialog.", StringComparison.OrdinalIgnoreCase)) spoken.Add(e);
            if (lockedAt < 0 && sc.aCurrentTarget != null) lockedAt = t;
            if (lockedAt >= 0 && hold && !g.bHidden)
            {
                shown++;
                float d = (g.Location - alo.Location).Size();
                if (firstDist < 0) firstDist = d;
                lastDist = d;
                Assert.Equal(typeof(AlohomoraSpell), g.GestureSpellClass);
            }
            if (lockedAt >= 0 && t == lockedAt + 41) _o.WriteLine($"released at t{t}: harry anim {harry.AnimSequence} state {harry.GetStateName()}");
            if (lockedAt >= 0 && t > lockedAt + 41 + 60 * 3) break;
        }
        _o.WriteLine($"locked at t{lockedAt}; gesture shown {shown} ticks, distance to the padlock {firstDist:0} -> {lastDist:0}; radius {g.GestureRadius}");
        foreach (var e in spoken) _o.WriteLine($"spoken: {e.Asset} by {e.Source?.ObjectName} slot {e.Slot} vol {e.A} radius {e.C}");
        // Effects the cast spawned and still alive 3 s after it (a hit effect without respawning particles is drawn out by
        // the presentation; the simulation keeps the actor — AEmitter's AutoDestroy needs the particles, labelled in H3.4).
        var emitters = w.AllActors<HP.Game.HP3.Engine.Emitter>().Where(e => !(e is SpellGesture) && !before.Contains(e)).ToList();
        foreach (var e in emitters) _o.WriteLine($"emitter left: {e.GetType().Name} {e.ObjectName} state {e.GetStateName()} killed {e.bKilled} life {e.LifeSpan}");
        _o.WriteLine($"after: harry anim {harry.AnimSequence} state {harry.GetStateName()}; cursor {sc.GetStateName()}; gesture hidden {g.bHidden}");
        Assert.True(lockedAt >= 0, "locked on the padlock");
        Assert.True(shown > 20, $"the spell symbol showed while locked on ({shown} ticks)");
        Assert.True(lastDist <= firstDist + 1f && lastDist < 120f, "the symbol stays in front of the padlock");
        Assert.Contains(spoken, e => e.Asset.Equals("AllDialog.PC_hry_SpellCasting_43", StringComparison.OrdinalIgnoreCase) && e.Source == harry && e.Slot == 3);
        Assert.True(g.bHidden, "the symbol is hidden after the cast");
        Assert.NotEqual("Cast1", harry.AnimSequence.ToString());
        Assert.Equal(harry.GetIdleAnimName(), harry.AnimSequence);
        Assert.DoesNotContain(emitters, e => e is AllSpells && !e.bKilled && !(e is HitComboEmitter));
    }
}

public class Hp3FxDiag
{
    readonly ITestOutputHelper _o;
    public Hp3FxDiag(ITestOutputHelper o) { _o = o; }

    /// <summary>Manual (HP_PROBE=1): who the intro's dialogue lines play on.</summary>
    [SkippableFact]
    public void IntroSpeakers()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        for (int k = 0; k < 60 * 90; k++)
        {
            host.Step(host.Tick, null);
            foreach (var e in host.Events)
                if (e.Kind == SimEventKind.PlaySound && e.Asset != null && e.Asset.StartsWith("AllDialog.", StringComparison.OrdinalIgnoreCase))
                    _o.WriteLine($"t{k} {e.Asset} on {e.Source?.ObjectName} ({e.Source?.GetType().Name}, tag {e.Source?.Tag}, hidden {e.Source?.bHidden}, mesh {e.Source?.Mesh.Path})");
        }
    }
}
