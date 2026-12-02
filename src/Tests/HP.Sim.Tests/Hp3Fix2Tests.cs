using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.9 (agent hp3fix2, owner feedback FB1119 round 2) on the Hogwarts Express. T8: the cast channels (HGame.HPCharacter
/// castChannel 14 'Body_rClav' and castChannel2 12 'body_root') — the wand is readied ('castaim' looped, alpha 1) while
/// fire is held, 'Cast1' is released on both channels, its finalizeSpell notify casts, and both channels blend out
/// (alpha 0) after it; channel 0 keeps the movement animation throughout. Skips without HP3\.
/// </summary>
public class Hp3Fix2Tests
{
    readonly ITestOutputHelper _o;
    public Hp3Fix2Tests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Hp3Cast_ReadiesTheWandOnTheCastChannels_AndBlendsOut()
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
        var before = new HashSet<HP.Game.HP3.Engine.Emitter>(w.AllActors<HP.Game.HP3.Engine.Emitter>());
        int lockedAt = -1, readyTick = -1, releaseTick = -1, castTick = -1, outTick = -1, holdStart = 20;
        var ch0WhileCasting = new HashSet<string>();
        for (int t = 0; t < 60 * 8; t++)
        {
            var cam = hc.rCameraRot();
            var want = (alo.Location - hc.vCameraStart()).Rotation();
            int dy = (short)(want.Yaw - cam.Yaw), dp = (short)(want.Pitch - cam.Pitch);
            bool hold = t >= holdStart && (lockedAt < 0 || t < lockedAt + 40);
            host.Step(host.Tick, new[] { new DeviceInput { aTurn = Math.Clamp(dy / 3000f, -1f, 1f), aLookUp = Math.Clamp(dp / 3000f, -1f, 1f), Buttons = hold ? DeviceButtons.Fire : DeviceButtons.None } });
            if (lockedAt < 0 && sc.aCurrentTarget != null) lockedAt = t;
            if (t % 10 == 0 || (releaseTick >= 0 && t < releaseTick + 60))
                _o.WriteLine($"t{t} state {harry.GetStateName()} ch0 {harry.AnimSequence}@{harry.AnimFrame:0.00} ch14 {harry.CastChSeq0}@{harry.CastChFrame0:0.00} a{harry.CastChAlpha0:0.00} ch12 {harry.CastChSeq1}@{harry.CastChFrame1:0.00} a{harry.CastChAlpha1:0.00} justCast {harry.bJustCast}");
            if (harry.IsInState("StateCasting") || harry.IsInState("StateCast")) ch0WhileCasting.Add(harry.AnimSequence.ToString());
            if (readyTick < 0 && harry.CastChSeq0 == harry.castHoldAnim && harry.CastChAlpha0 >= 0.999f) readyTick = t;
            if (releaseTick < 0 && harry.CastChSeq0 == harry.castReleaseAnim && harry.CastChSeq1 == harry.castReleaseAnim) releaseTick = t;
            if (castTick < 0 && harry.bJustCast) castTick = t;
            if (releaseTick >= 0 && outTick < 0 && harry.CastChAlpha0 <= 0f && harry.CastChAlpha1 <= 0f) outTick = t;
            if (outTick >= 0 && t > outTick + 120) break;
        }
        var emitters = w.AllActors<HP.Game.HP3.Engine.Emitter>().Where(e => !(e is SpellGesture) && !before.Contains(e)).ToList();
        foreach (var e in emitters) _o.WriteLine($"emitter left: {e.GetType().Name} {e.ObjectName} owner {e.Owner?.ObjectName} physics {e.Physics} state {e.GetStateName()} killed {e.bKilled} life {e.LifeSpan} at {e.Location}");
        _o.WriteLine($"locked t{lockedAt}, readied t{readyTick} (fire from t{holdStart}), released t{releaseTick}, cast t{castTick}, blended out t{outTick}; channel 0 while casting: {string.Join(",", ch0WhileCasting)}");
        Assert.True(lockedAt >= 0, "locked on the padlock");
        Assert.True(readyTick >= holdStart && readyTick <= holdStart + 30, $"the wand is readied ('castaim' on channel 14 at alpha 1) within 0.5 s of the press (t{readyTick})");
        Assert.True(releaseTick > lockedAt, "Cast1 released on both cast channels");
        Assert.True(castTick >= releaseTick, "the release's notify cast the spell");
        Assert.True(outTick > releaseTick && outTick <= releaseTick + 120, $"both cast channels blended out after the release (t{outTick})");
        Assert.DoesNotContain("Cast1", ch0WhileCasting);
        Assert.DoesNotContain("castaim", ch0WhileCasting);
        Assert.Equal(Name.None, harry.GetStateName());
        Assert.DoesNotContain(emitters, e => e is AllSpells && !e.bKilled && !(e is HitComboEmitter));
    }

    /// <summary>T8: aiming with nothing to lock on (walking, then standing) and releasing: no cast, the channels blend out,
    /// the wand's charge effect fades and no spell effect stays.</summary>
    [SkippableFact]
    public void Hp3Cast_ReleasedWithoutTarget_LeavesNoEffect()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Hp3SpellTests.RunIntro(w, host);
        var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        var before = new HashSet<HP.Game.HP3.Engine.Emitter>(w.AllActors<HP.Game.HP3.Engine.Emitter>());
        var seen = new Dictionary<string, string>();
        for (int t = 0; t < 60 * 6; t++)
        {
            bool hold = t >= 10 && t < 130;
            float fwd = t >= 10 && t < 70 ? 1f : 0f;
            host.Step(host.Tick, new[] { new DeviceInput { aForward = fwd, Buttons = hold ? DeviceButtons.Fire : DeviceButtons.None } });
            foreach (var e in w.AllActors<HP.Game.HP3.Engine.Emitter>())
                if (!before.Contains(e) && !(e is SpellGesture)) seen[$"{e.GetType().Name} {e.ObjectName}"] = $"owner {e.Owner?.GetType().Name} physics {e.Physics} at t{t}";
            if (t % 20 == 0) _o.WriteLine($"t{t} {harry.GetStateName()} ch14 {harry.CastChSeq0} a{harry.CastChAlpha0:0.00} ch12 {harry.CastChSeq1} a{harry.CastChAlpha1:0.00} vel {VSize2D(harry.Velocity):0}");
        }
        foreach (var kv in seen) _o.WriteLine($"emitter seen: {kv.Key} ({kv.Value})");
        var left = w.AllActors<HP.Game.HP3.Engine.Emitter>().Where(e => !(e is SpellGesture) && !before.Contains(e)).ToList();
        foreach (var e in left) _o.WriteLine($"emitter left: {e.GetType().Name} {e.ObjectName} state {e.GetStateName()} killed {e.bKilled} opacity {e.FxOpacity}");
        Assert.Equal(Name.None, harry.GetStateName());
        Assert.True(harry.CastChAlpha0 <= 0f && harry.CastChAlpha1 <= 0f, "the cast channels blended out");
        Assert.Empty(left.Where(e => e is AllSpells && !e.bKilled));
    }

    static float VSize2D(Vector v) => (float)Math.Sqrt(v.X * v.X + v.Y * v.Y);

    /// <summary>
    /// T10 (not the original, modern controls on HP3): with the modern bit, the mouse turns the view at once by
    /// ModernAim.MouseYawPerCount per count (no camera lag), harry faces the view yaw, the cursor's line starts at the
    /// shoulder pivot along the view, and aiming with the mouse at the Alohomora padlock locks on and casts. Without the
    /// bit the same mouse input turns the original camera with its lag (rCurrRotation trails rDestRotation).
    /// </summary>
    [SkippableFact]
    public void Hp3Modern_MouseTurnsTheViewAtOnce_AimFromTheShoulder()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Hp3SpellTests.RunIntro(w, host);
        var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
        var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
        Assert.True(harry.SetLocation(t2.Location + new Vector(0, 0, 10)));
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Hp3SpellTests.WaitCut(w, host);
        var hc = Hp3Game.GetHeroController(w);
        var cam = hc.Camera;
        var sc = Assert.IsType<SpellCursor>(hc.Cursor);
        var alo = (Trigger)w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
        DeviceInput Modern(float mx = 0f, float my = 0f, bool fire = false) => new DeviceInput
        {
            MouseX = mx, MouseY = my,
            Buttons = DeviceButtons.ModernControls | (fire ? DeviceButtons.Fire : DeviceButtons.None),
        };
        for (int i = 0; i < 10; i++) host.Step(host.Tick, new[] { Modern() });
        Assert.True(hc.bModernControls, "the bit reached the controller");
        Assert.True(hc.ModernActive, $"modern rules active (controller {hc.GetStateName()}, camera {cam.GetStateName()})");
        int yaw0 = hc.rCameraRot().Yaw;
        host.Step(host.Tick, new[] { Modern(100f) });
        int yaw1 = hc.rCameraRot().Yaw;
        int turned = (short)(yaw1 - yaw0);
        _o.WriteLine($"one tick of 100 counts: view yaw {yaw0} → {yaw1} ({turned}); harry yaw {harry.Rotation.Yaw & 65535}; pivot {hc.ModernPivot()} shoulder {hc.ModernShoulder} clear {hc.ModernCamClear}");
        Assert.InRange(Math.Abs(turned), 950, 1050);
        host.Step(host.Tick, new[] { Modern() });
        Assert.Equal(hc.rCameraRot().Yaw & 65535, harry.Rotation.Yaw & 65535);
        // Aim at the padlock with the mouse (counts = angle / MouseYawPerCount), hold fire; release 40 ticks after the lock.
        int lockedAt = -1, castAt = -1;
        float lineFromPivot = float.MaxValue;
        for (int t = 0; t < 60 * 6; t++)
        {
            var dir = (alo.Location - hc.ModernPivot()).Rotation();
            var view = hc.rCameraRot();
            float mx = Math.Clamp((short)(dir.Yaw - view.Yaw) / ModernAim.MouseYawPerCount * 0.5f, -60f, 60f);
            float my = Math.Clamp((ModernAim.SignedPitch(dir.Pitch) - ModernAim.SignedPitch(view.Pitch)) / ModernAim.MouseYawPerCount * 0.5f, -60f, 60f);
            bool hold = t >= 10 && (lockedAt < 0 || t < lockedAt + 40);
            host.Step(host.Tick, new[] { Modern(mx, my, hold) });
            if (hold) lineFromPivot = Math.Min(lineFromPivot, (sc.vLOS_Start - hc.ModernPivot()).Size());
            if (lockedAt < 0 && sc.aCurrentTarget != null) lockedAt = t;
            if (castAt < 0 && harry.bJustCast) castAt = t;
            if (castAt >= 0 && t > castAt + 60) break;
        }
        _o.WriteLine($"locked t{lockedAt}, cast t{castAt}; cursor line start − pivot {lineFromPivot:0.0}");
        Assert.True(lockedAt >= 0, "locked on the padlock with the modern aim");
        Assert.True(castAt > lockedAt, "cast after the release");
        Assert.True(lineFromPivot < 1f, "the cursor's line starts at the shoulder pivot");

        // Original scheme: the same mouse turns the destination; the current rotation trails (fRotTightness).
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Assert.False(hc.bModernControls);
        int d0 = cam.rDestRotation.Yaw;
        host.Step(host.Tick, new[] { new DeviceInput { MouseX = 100f } });
        _o.WriteLine($"original: dest yaw {d0} → {cam.rDestRotation.Yaw}, current {cam.rCurrRotation.Yaw}");
        Assert.NotEqual(cam.rDestRotation.Yaw & 65535, cam.rCurrRotation.Yaw & 65535);
    }
}
