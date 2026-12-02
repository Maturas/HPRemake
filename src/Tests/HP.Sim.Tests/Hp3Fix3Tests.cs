using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.10 (agent hp3fix3, HP3 owner feedback T11–T13) on the Hogwarts Express. T11: the heroes' wands stay attached to
/// their hand bone (also across teleports and cut scenes) and are placed at the evaluated bone; the charge spell and its
/// effect sit on the wand's 'tip' bone. T12: FallBox1 (the luggage) plays its OnTrig_AnimToPlay 'Tumble' when triggered.
/// T13: a ledge climb blends the run cycle out (TweenOutAnimChannels), so the climb animation is the drawn pose.
/// Skips without HP3\.
/// </summary>
public class Hp3Fix3Tests
{
    readonly ITestOutputHelper _o;
    public Hp3Fix3Tests(ITestOutputHelper o) { _o = o; }

    static float Dist(Vector a, Vector b) => (a - b).Size();

    /// <summary>T11: the AttachmentWand is at harry's evaluated hand bone (+ RelativeLocation), not at his cylinder
    /// centre; after a teleport (FarMoveActor) it is still attached and at the new hand.</summary>
    [SkippableFact]
    public void Hp3Wand_StaysAtTheHandBone_AcrossTeleports()
    {
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
        var att = harry.Wand?.ThirdPersonActor;
        Assert.NotNull(att);
        for (int i = 0; i < 5; i++) host.Step(host.Tick, null);
        Assert.True(harry.Ue2GetBoneCoords(harry.HandBone, out var hand), "the hand bone is evaluated");
        _o.WriteLine($"harry {harry.Location} hand {hand.Origin} wand {att.Location} rot {att.Rotation} rel {att.RelativeLocation}");
        Assert.Same(harry, att.Base);
        Assert.InRange(Dist(att.Location, hand.Origin), 0f, 12f);
        Assert.InRange(Dist(hand.Origin, harry.Location), 10f, 60f);
        Assert.True(Dist(att.Location, harry.Location) > 5f, "the wand is not at the cylinder centre");
        // Teleport (cut scenes and the run-through move the hero with SetLocation → FarMoveActor).
        var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
        Assert.True(harry.SetLocation(t2.Location + new Vector(0, 0, 10)), "teleported");
        for (int i = 0; i < 3; i++) host.Step(host.Tick, null);
        Assert.True(harry.Ue2GetBoneCoords(harry.HandBone, out hand));
        _o.WriteLine($"after teleport: harry {harry.Location} hand {hand.Origin} wand {att.Location} base {att.Base?.ObjectName}");
        Assert.Same(harry, att.Base);
        Assert.InRange(Dist(att.Location, hand.Origin), 0f, 12f);
    }

    /// <summary>T11: aiming (StateCasting) charges a spell on the wand's 'tip' bone; it and its charge effect (a
    /// PHYS_Trailer emitter owned by the spell) are at the evaluated tip, a wand's length from the hand.</summary>
    [SkippableFact]
    public void Hp3Wand_ChargeEffectAtTheWandTip()
    {
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var harry = (HPHeroPawn)w.Level.PlayerHeroActor;
        var att = harry.Wand.ThirdPersonActor;
        for (int i = 0; i < 5; i++) host.Step(host.Tick, null);
        harry.StartCasting(typeof(AlohomoraSpell));
        for (int i = 0; i < 30; i++) host.Step(host.Tick, null);
        Assert.True(harry.IsInState("StateCasting"), "aiming");
        var spell = harry.Wand.currentSpell;
        Assert.NotNull(spell);
        Assert.True(att.Ue2GetBoneCoords(harry.Wand.WandTipBoneName, out var tip), "the wand's tip bone is evaluated");
        Assert.True(harry.Ue2GetBoneCoords(harry.HandBone, out var hand));
        var fx = spell.fxChargeParticleEffect;
        _o.WriteLine($"hand {hand.Origin} wand {att.Location} tip {tip.Origin} spell {spell.Location} owner {spell.Owner?.ObjectName} bone {spell.AttachmentBone} base {spell.Base?.ObjectName} phys {spell.Physics}; fx {fx?.GetType().Name} at {fx?.Location} phys {fx?.Physics}; wand tip fn {harry.Wand.GetAttachedWandTipLocation()}");
        Assert.Same(att, spell.Base);
        Assert.Equal("tip", spell.AttachmentBone.Text, ignoreCase: true);
        Assert.InRange(Dist(spell.Location, tip.Origin), 0f, 1f);
        Assert.InRange(Dist(tip.Origin, hand.Origin), 8f, 40f);
        Assert.InRange(Dist(harry.Wand.GetAttachedWandTipLocation(), tip.Origin), 0f, 1f);
        Assert.NotNull(fx);
        Assert.InRange(Dist(fx.Location, spell.Location), 0f, 1f);
    }

    /// <summary>T12: FallBox1 (KWPawn, HProps.CratesFalling, OnTrig_AnimToPlay 'Tumble') plays Tumble once when its tag is
    /// triggered (as the 0030 climb tutorial's rat does) and stays on the last frame.</summary>
    [SkippableFact]
    public void Hp3FallBox_TriggerPlaysTumble()
    {
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var box = w.AllActors<KWPawn>("FallBox1").Single();
        Assert.Equal("Tumble", box.OnTrig_AnimToPlay.Text);
        Assert.NotEqual("Tumble", box.AnimSequence.Text);
        var harry = w.Level.PlayerHeroActor;
        harry.TriggerEvent("FallBox1", harry, harry as Pawn);
        Assert.Equal("Tumble", box.AnimSequence.Text);
        float f0 = box.AnimFrame;
        for (int i = 0; i < 60 * 6; i++) host.Step(host.Tick, null);
        _o.WriteLine($"Tumble {f0:0.00} -> {box.AnimFrame:0.00} (last {box.AnimLast:0.00}), rate {box.AnimRate}, state {box.GetStateName()}");
        Assert.Equal("Tumble", box.AnimSequence.Text);
        Assert.True(box.AnimFrame >= box.AnimLast - 1e-3f, "played to the end");
        Assert.Equal(0f, box.AnimRate);
    }

    /// <summary>T13: running into the crate stack and climbing: from the climb's start the run cycle blends out
    /// (KWPawn.TweenOutAnimChannels(0.1) in Mounting), so the drawn base pose is the climb (climb64NoTrans), not 'run'.</summary>
    [SkippableFact]
    public void Hp3Mount_ClimbIsTheDrawnPose()
    {
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var harry = (KWPawn)w.Level.PlayerHeroActor;
        Hp3GameplayTests.Place(w, new Vector(-416f, 0f, -55f), -16384);
        int finish = 0, climbDrawn = 0;
        float maxMoveAlphaLate = 0f;
        for (int t = 0; t < 240; t++)
        {
            host.Step(host.Tick, new[] { new DeviceInput { aForward = t < 90 ? 1f : 0f } });
            if (!harry.IsInState("MountFinish")) continue;
            finish++;
            harry.Ue2DrawnBasePose(out var seq, out _);
            if (seq.Text.StartsWith("climb", StringComparison.OrdinalIgnoreCase)) climbDrawn++;
            if (finish > 6) maxMoveAlphaLate = Math.Max(maxMoveAlphaLate, harry.MoveAnimAlpha);
            if (finish == 1) _o.WriteLine($"mount base {harry.MountBase?.GetType().Name} {harry.MountBase?.ObjectName} sm {harry.MountBase?.StaticMesh.Path} at {harry.MountBase?.Location}; destination {harry.MountDestination}; harry {harry.Location} rot {harry.Rotation}");
            if (finish % 10 == 1) _o.WriteLine($"finish {finish}: main {harry.AnimSequence}@{harry.AnimFrame:0.00} move {harry.MoveAnimSequence} a{harry.MoveAnimAlpha:0.00} ch1 {harry.Chan1Sequence} a{harry.Chan1Alpha:0.00} drawn {seq}");
        }
        _o.WriteLine($"MountFinish ticks {finish}, climb drawn {climbDrawn}, movement alpha after 0.1 s ≤ {maxMoveAlphaLate:0.00}");
        Assert.True(finish > 30, "climbed");
        Assert.True(climbDrawn >= finish - 6, "the climb is the drawn pose (after the 0.1 s tween)");
        Assert.True(maxMoveAlphaLate < 0.01f, "the run cycle is blended out");
    }
}
