using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.CHK round 2 (docs/milestones/H3.CHK.md): the transformation meshes (UE2 VertMesh) and cut-scene animation gaps.
/// </summary>
public class Hp3Chk2Tests
{
    readonly ITestOutputHelper _o;
    public Hp3Chk2Tests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// 8180BuckExecuted: the dog drags Ron under the Whomping Willow — "PlayAnim Drag", "SetWalkAnims Drag", then
    /// "WalkTo WillowDogDrag02". KWAction_SetWalkAnims was unported: Ron walked with WalkAnims 'Walk' (not on the RonDog
    /// mesh), drawn in the frozen last frame of 'Drag'. Now his walk animation is 'Drag' and it advances while he moves;
    /// the override is reset to the class default when his thread leaves Scripting (not persistent).
    /// </summary>
    [SkippableFact]
    public void Chk2_1_SetWalkAnimsDragsRonWithTheDragAnimation()
    {
        var w = Hp3CutSceneTests.Load("HP3_BuckyExecuted", out var host);
        Pawn ron = null;
        int moving = 0, advancing = 0;
        float lastFrame = -1f;
        Name lastSeq = Name.None;
        bool sawOverride = false;
        for (int t = 0; t < 60 * 100; t++)
        {
            host.Step(host.Tick, null);
            ron ??= w.Actors.OfType<Pawn>().FirstOrDefault(p => p.GetType().Name == "RonDog" && !p.bDeleteMe);
            if (ron == null || ron.bDeleteMe) continue;
            if (ron is KWPawn kp && kp.WalkAnims[0] == "Drag") sawOverride = true;
            if (ron.Velocity.Size2D() < 20f || !(ron.Controller is KWCutController)) { lastFrame = -1f; continue; }
            moving++;
            ron.Ue2DrawnBasePose(out var seq, out var frame);
            Assert.Equal("Drag", seq.Text);
            if (seq == lastSeq && lastFrame >= 0f && frame != lastFrame) advancing++;
            lastSeq = seq; lastFrame = frame;
        }
        _o.WriteLine($"ticks moving {moving}, drawn frame advanced on {advancing}");
        Assert.True(sawOverride, "SetWalkAnims Drag reached Ron's WalkAnims");
        Assert.True(moving > 60, "Ron is dragged");
        Assert.True(advancing > moving / 2, "the Drag animation plays while Ron is dragged");
    }

    /// <summary>
    /// UModel::BoxLeaves (UE2 AActor::UpdateRenderData: an actor is drawn only in the BSP leaves its render box touches).
    /// Ch1's 21 Carpe Retractum targets are SpongifyTexture sprites; 20 are bHidden and sit in open space, RetractumTarget34
    /// leaves bHidden off but is placed inside a wall (Region: no leaf): even a 128-UU box around it touches no leaf, so
    /// the original never draws it (the remake drew its icon on the wall; Hp3Simulation now hides such sprites).
    /// </summary>
    [SkippableFact]
    public void Chk2_2_RetractumTarget34LiesInSolidAndTouchesNoLeaf()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out _);
        int open = 0;
        foreach (var a in w.Actors.Where(a => a.GetType().Name == "RetractumTarget"))
        {
            bool touches = w.Model.BoxLeaves(a.Location - new Vector(64, 64, 64), a.Location + new Vector(64, 64, 64), anyOnly: true);
            var leaves = new List<int>();
            w.Model.BoxLeaves(a.Location - new Vector(1, 1, 1), a.Location + new Vector(1, 1, 1), leaves);
            _o.WriteLine($"{a.ObjectName} hidden {a.bHidden} at {a.Location} region leaf {a.Region.iLeaf} box leaves [{string.Join(",", leaves)}] 128-box touches {touches}");
            if (a.ObjectName == "RetractumTarget34")
            {
                Assert.False(a.bHidden);
                Assert.Equal(-1, a.Region.iLeaf);
                Assert.False(touches, "RetractumTarget34's box must touch no BSP leaf");
            }
            else
            {
                Assert.True(touches);
                Assert.Contains(a.Region.iLeaf, leaves);   // the point's own leaf is among its box's leaves
                open++;
            }
        }
        Assert.Equal(20, open);
    }

    /// <summary>
    /// SecretAreaMarker.Activate was unported: finding a secret area was silent. Now the first activation plays its
    /// FoundSound (SoundEffects.Magic.found_secret_window), a second one nothing (bFound).
    /// </summary>
    [SkippableFact]
    public void Chk2_3_SecretAreaFoundPlaysTheSecretJingleOnce()
    {
        var w = Hp3CutSceneTests.Load("HP3_Ch1CarpeRetractum", out var host);
        host.Step(host.Tick, null);
        var marker = w.Actors.OfType<HP.Game.HP3.HGame.SecretAreaMarker>().First(m => !m.bDeleteMe);
        var hero = w.Level.PlayerHeroActor;
        w.Events.Clear();
        marker.Activate(hero, hero);
        marker.Activate(hero, hero);
        var s = w.Events.Where(e => e.Kind == SimEventKind.PlaySound && e.Source == marker).Select(e => e.Asset).ToList();
        _o.WriteLine($"{marker.ObjectName}: {string.Join(", ", s)}");
        Assert.Equal(new[] { "SoundEffects.Magic.found_secret_window" }, s);
        Assert.True(marker.bFound);
    }

    /// <summary>
    /// FB1210 V1 ("students ... not render fully (just hair)"): HP3_InsideHub's generic students out of the current game
    /// state are hidden (Actor.FilterForCurrentGameState) yet dress up in StateIdle (CustomizeGenericStudent spawns their
    /// hair on Body_Head), and the hair actor itself is not hidden. The original never draws a bone attachment of a
    /// skeletal base on its own (FLevelSceneNode::FilterActor): it is drawn with — and hidden with — the base. The remake
    /// drew the hair alone. Hp3Game.AttachedToHiddenSkeletalBase is the rule the presentation now applies.
    /// </summary>
    [SkippableFact]
    public void Chk2_4_HiddenStudentsHairIsNotDrawnAlone()
    {
        var w = Hp3CutSceneTests.Load("HP3_InsideHub", out var host);
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        int hiddenWithHair = 0, shownWithHair = 0;
        foreach (var st in w.Actors.OfType<HP.Game.HP3.HGame.HPGenericStudent>().Where(s => !s.bDeleteMe && s.HairActor != null && !s.HairActor.bDeleteMe))
        {
            var hair = st.HairActor;
            Assert.Equal(st, hair.Base);
            Assert.False(hair.bHidden);   // the hair actor itself is never hidden
            bool rule = HP.Game.HP3.kwGame.Hp3Game.AttachedToHiddenSkeletalBase(hair);
            Assert.Equal(st.bHidden, rule);
            if (st.bHidden) hiddenWithHair++; else shownWithHair++;
        }
        _o.WriteLine($"students with hair: hidden {hiddenWithHair}, shown {shownWithHair}");
        Assert.True(hiddenWithHair > 0, "out-of-state students still dress up (the case of the floating hair)");
        Assert.True(shownWithHair > 0);
    }
}