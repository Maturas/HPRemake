using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Co-op Wingardium Leviosa (owner decision 2026-11-19, docs/specs/coop-rules.md §7; not the original — HP1 has one
/// player): any player levitates and steers his own block with his own input and camera, the first caster owns a block
/// while it is up, nobody spectates, and a levitated block neither blocks nor touches the players who did not cast it.
/// HP1 PC's Wingardium room: Lev_Tut3 (WingardiumBlocks). HP2 PC has no Wingardium Leviosa at all
/// (<see cref="Hp2HasNoWingardiumLeviosa"/>). Single player is covered by M41SystemsTests and the HP1 goldens.
/// </summary>
public class CoopWingardiumTests
{
    readonly ITestOutputHelper _o;
    public CoopWingardiumTests(ITestOutputHelper o) { _o = o; }
    const float Dt = 1f / 60f;
    static readonly InputFrame Forward = new InputFrame { aBaseY = 6000f };
    static readonly InputFrame Back = new InputFrame { aBaseY = -6000f };

    /// <summary>The Unity host's co-op camera (HPSimulation.GiveOwnCamera): a BaseCam of the same class per co-op Harry.</summary>
    static void GiveOwnCamera(World w, Harry pawn, BaseCam shared)
    {
        var cam = (BaseCam)w.SpawnActor(shared.GetType(), pawn, Name.None, pawn.Location + new Vector(-80f, 0f, 60f), pawn.Rotation, null)
                  ?? (BaseCam)w.SpawnActor(shared.GetType(), pawn, Name.None, pawn.Location + new Vector(0f, 0f, 60f), pawn.Rotation, null);
        Assert.NotNull(cam);
        cam.P = pawn;
        pawn.ViewTarget = cam;
        pawn.Cam = cam;
    }

    /// <summary>Lev_Tut3 with <paramref name="n"/> players, cut scenes stopped, everyone walking and visible.</summary>
    static Harry[] Party(int n, out World w, bool ownCameras = true)
    {
        var game = TestData.RequireHP1();
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        w = Hp1Classes.LoadLevel(game, Tut1.Registry(), "Lev_Tut3");
        w.BeginPlay();
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        for (int s = 0; s < n; s++) Assert.True(host.AddPlayer(s));
        StoryEngine.StopCutScenes(w);
        var p = Enumerable.Range(0, n).Select(s => (Harry)host.PawnOf(s)).ToArray();
        Step(w, n, 1);
        foreach (var h in p) if (!h.IsInState("PlayerWalking")) h.CutRelease();
        Step(w, n, 30);
        if (ownCameras) for (int s = 1; s < n; s++) GiveOwnCamera(w, p[s], p[0].Cam);
        Step(w, n, 10);
        foreach (var h in p)
        {
            Assert.True(h.IsInState("PlayerWalking"), $"{h.ObjectName} {h.GetStateName()}");
            Assert.False(h.bHidden);
        }
        return p;
    }

    /// <summary><paramref name="ticks"/> ticks; slot s gets <paramref name="f"/>[s] (missing: no input).</summary>
    static void Step(World w, int n, int ticks, params InputFrame[] f)
    {
        for (int t = 0; t < ticks; t++)
        {
            for (int s = 0; s < n; s++) w.SetInput(s, s < f.Length ? f[s] : InputFrame.Empty);
            w.Tick(Dt);
        }
    }

    /// <summary>A Wingardium hit by <paramref name="caster"/> on <paramref name="block"/> (as SPELLLEV.Touch delivers it).</summary>
    static bool Lev(World w, Harry caster, baseProps block)
    {
        var spell = (SPELLLEV)w.SpawnActor(typeof(SPELLLEV), caster, Name.None, block.Location + new Vector(0, 0, 300), default, caster);
        Assert.NotNull(spell);
        bool hit = block.TakeSpellEffect(spell);
        spell.Destroy();
        return hit;
    }

    /// <summary>
    /// The caster 160 uu from the block, facing it, his camera behind him (as a player stands to levitate;
    /// M41SystemsTests.Face, which runs 150 idle ticks for every slot). A far camera keeps the original's Dist at 400.
    /// </summary>
    static void Near(World w, Harry caster, Actor block, float side = -300f)
        => M41SystemsTests.Face(w, caster, block, block.Location + new Vector(0f, side, 0f), 160f);

    static InputFrame[] Slot(int n, int slot, InputFrame f)
    {
        var a = new InputFrame[n];
        a[slot] = f;
        return a;
    }

    static WingardiumBlock[] Blocks(World w) => w.AllActors<WingardiumBlock>().OrderBy(b => b.ObjectName.Text).ToArray();

    /// <summary>
    /// Player 2 levitates (3 players): his block, his camera, his input; player 1 and player 3 keep walking and are
    /// never hidden or spectating; player 1's input does not steer the block, player 2's does; the cast button ends it.
    /// </summary>
    [SkippableFact]
    public void PartnerLevitatesAndSteersWhileTheOthersKeepPlaying()
    {
        var p = Party(3, out var w);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        var cam1 = p[0].Cam;
        // Walk inside the Wingardium room, away from the intro's gather trigger (Trigger0).
        Near(w, p[0], block, 300f);
        Near(w, p[1], block);
        Assert.True(Lev(w, p[1], block));
        Assert.True(block.bIsLevitating);
        Assert.Same(p[1], block.LevCaster);
        Assert.Same(p[1].Cam, block.Cam);
        Assert.NotSame(cam1, block.Cam);
        Assert.False(w.InSoloSection);
        Step(w, 3, 5);
        Assert.True(p[1].IsInState("wingspell"), p[1].GetStateName().Text);
        Assert.True(p[1].Cam.IsInState("CutState"), p[1].Cam.GetStateName().Text);
        Assert.False(cam1.IsInState("CutState"), "player 1's camera is not taken");
        Step(w, 3, 70);
        Assert.True(block.Location.Z - block.orgloc.Z > 90f, $"rise {block.Location.Z - block.orgloc.Z}");

        // Player 1 and player 3 walk while the block is up; player 1's keys do not steer it.
        var at1 = p[0].Location; var at3 = p[2].Location;
        float d0 = block.Dist;
        Step(w, 3, 30, Forward, default, Forward);
        _o.WriteLine($"p1 moved {(p[0].Location - at1).Size():0} p3 moved {(p[2].Location - at3).Size():0} dist {d0:0.0} → {block.Dist:0.0}");
        Assert.True((p[0].Location - at1).Size() > 40f,
            $"player 1 walks: {at1} → {p[0].Location}, frozen {p[0].bCoopGatherFrozen}, held {string.Join(", ", w.Level.CoopHeldGates.Where(g => g != null).Select(g => g.ObjectName))}");
        Assert.True((p[2].Location - at3).Size() > 40f, "player 3 walks");
        Assert.Equal(d0, block.Dist);
        foreach (var h in p) { Assert.False(h.bHidden); Assert.False(h.bSoloSpectator); }

        // Player 2's back key brings it closer (BaseCam-centred circle, 60..400, as in the original).
        Step(w, 3, 30, default, Back);
        Assert.True(block.Dist < d0, $"dist {block.Dist} vs {d0}");

        // Player 2's cast button ends it; he walks again, his camera returns, the block comes down.
        Step(w, 3, 1, default, new InputFrame { ExecAltFire = true, bAltFire = 1 });
        Step(w, 3, 200);
        Assert.False(block.bIsLevitating);
        Assert.Null(block.LevCaster);
        Assert.True(p[1].IsInState("PlayerWalking"), p[1].GetStateName().Text);
        Assert.True(p[1].Cam.IsInState("Standardstate"), p[1].Cam.GetStateName().Text);
        Assert.True(block.Location.Z - block.orgloc.Z < 5f, "the block came down");
    }

    /// <summary>
    /// The whole cast through player 2's own input (aim, reticle lock, cast), with player 1 walking meanwhile.
    /// </summary>
    [SkippableFact]
    public void PartnerCastsWingardiumWithHisOwnInput()
    {
        var p = Party(2, out var w);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        Near(w, p[0], block, 300f);
        ((baseWand)p[1].Weapon).addSpell(typeof(SPELLLEV));
        // Player 2 in front of the block, facing it (M41SystemsTests.Face drives slot 0 only: slot 1 idles).
        M41SystemsTests.Face(w, p[1], block, block.Location + new Vector(0f, -300f, 0f), 160f);
        var at1 = p[0].Location;
        Step(w, 2, 1, Forward, new InputFrame { ExecAltFire = true, bAltFire = 1 });
        Step(w, 2, 2, Forward, new InputFrame { bAltFire = 1 });
        bool locked = false;
        for (int i = 0; i < 120 && !locked; i++)
        {
            var rt = p[1].rectarget;
            locked = rt?.Victim == block;
            if (locked) break;
            float want = (block.Location - p[1].Location).Rotation().Pitch;
            int pitch = rt != null ? (short)rt.TargetPitch : 0;
            Step(w, 2, 1, Forward, new InputFrame { bAltFire = 1, aBaseY = (pitch > want ? -1f : 1f) * 6000f });
        }
        Assert.True(locked, "player 2's reticle locks on the block");
        Assert.Equal(typeof(SPELLLEV), ((baseWand)p[1].Weapon).curSpell);
        Step(w, 2, 5, Forward, new InputFrame { bAltFire = 1 });
        bool lev = false;
        for (int i = 0; i < 300 && !lev; i++) { Step(w, 2, 1, Forward); lev = block.bIsLevitating; }
        Assert.True(lev, "player 2's cast levitates the block");
        Assert.Same(p[1], block.LevCaster);
        Step(w, 2, 5, Forward);
        Assert.True(p[1].IsInState("wingspell"));
        Assert.True(p[0].IsInState("PlayerWalking"), p[0].GetStateName().Text);
        Assert.True((p[0].Location - at1).Size() > 40f,
            $"player 1 kept walking: {at1} → {p[0].Location}, frozen {p[0].bCoopGatherFrozen}, held {string.Join(", ", w.Level.CoopHeldGates.Where(g => g != null).Select(g => g.ObjectName))}");
        Assert.False(w.InSoloSection);
    }

    /// <summary>
    /// First caster owns: another Harry's Wingardium on a levitating block does not take (either way round); two players
    /// levitate two blocks at once, each with his own camera, while player 3 walks.
    /// </summary>
    [SkippableFact]
    public void FirstCasterOwnsTheBlockAndTwoPlayersLevitateTwoBlocks()
    {
        var p = Party(3, out var w);
        var bs = Blocks(w);
        Assert.True(bs.Length >= 2, "Lev_Tut3 has " + bs.Length + " blocks");
        var a = bs[0]; var b = bs[1];
        Near(w, p[1], a);
        Near(w, p[0], b);
        Assert.True(Lev(w, p[1], a));
        Assert.False(Lev(w, p[0], a), "player 1 cannot take player 2's block");
        Assert.False(Lev(w, p[2], a), "player 3 cannot take player 2's block");
        Assert.Same(p[1], a.LevCaster);
        Assert.True(Lev(w, p[0], b));
        Assert.Same(p[0], b.LevCaster);
        Assert.False(Lev(w, p[1], b), "player 2 cannot take player 1's block");
        Assert.True(Lev(w, p[1], a), "the owner's own repeat hit still takes (original)");
        Step(w, 3, 80);
        Assert.True(a.bIsLevitating && b.bIsLevitating);
        Assert.True(p[0].IsInState("wingspell") && p[1].IsInState("wingspell"));
        Assert.Same(p[1].Cam, a.Cam);
        Assert.Same(p[0].Cam, b.Cam);
        Assert.True(p[0].Cam.IsInState("CutState") && p[1].Cam.IsInState("CutState"));
        Assert.False(p[2].Cam.IsInState("CutState"));
        var at3 = p[2].Location;
        float da = a.Dist, db = b.Dist;
        Step(w, 3, 30, Back, default, Forward);   // player 1 steers b, player 3 walks
        Assert.True(b.Dist < db, $"{b.Dist} vs {db}");
        Assert.Equal(da, a.Dist);
        Assert.True((p[2].Location - at3).Size() > 40f);
        Assert.False(w.InSoloSection);
        // Player 1 ends his; player 2's stays up.
        Step(w, 3, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 });
        Step(w, 3, 200);
        Assert.False(b.bIsLevitating);
        Assert.True(p[0].IsInState("PlayerWalking"));
        Assert.True(a.bIsLevitating || a.bStopLevitating == false && a.curlevTime <= 0f, "player 2's block is not affected");
        // Once down, player 2's block can be levitated by another player.
        for (int i = 0; i < 2000 && a.bIsLevitating; i++) Step(w, 3, 1);
        Assert.False(a.bIsLevitating);
        Assert.True(Lev(w, p[2], a));
        Assert.Same(p[2], a.LevCaster);
    }

    /// <summary>
    /// A levitated block and the players who did not cast it pass through each other (no block, no touch, no trace
    /// hit): player 3 walks through the rising block; player 2, parked inside it, does not stop its rise. The caster's
    /// own collision with it is the original's. Down again, it blocks everyone as before.
    /// </summary>
    [SkippableFact]
    public void NonCastersPassThroughTheLevitatedBlock()
    {
        var p = Party(3, out var w);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        bool before13 = p[2].IsBlockedBy(block), beforeB3 = block.IsBlockedBy(p[2]), beforeB1 = block.IsBlockedBy(p[0]);
        _o.WriteLine($"not levitating: p3 blocked by block {before13}, block by p3 {beforeB3}, block by p1 {beforeB1}");
        Assert.True(before13 || beforeB3, "a resting block blocks a player (original)");

        Assert.True(Lev(w, p[0], block));
        Assert.False(p[2].IsBlockedBy(block));
        Assert.False(block.IsBlockedBy(p[2]));
        Assert.False(p[1].IsBlockedBy(block));
        Assert.Equal(beforeB1, block.IsBlockedBy(p[0]));   // the caster: unchanged
        // A trace from the block through player 3 does not stop at him.
        w.FarMoveActor(p[2], block.Location + new Vector(80f, 0f, 0f), false, true);
        var hit = block.Trace(out _, out _, block.Location + new Vector(160f, 0f, 0f), block.Location, true);
        Assert.NotSame(p[2], hit);

        // Player 3 walks into the block from 70 uu away, straight at it.
        var from = block.Location + new Vector(-70f, 0f, 0f);
        Assert.True(w.FarMoveActor(p[2], from, false, true));
        p[2].SetPhysics(EPhysics.PHYS_Falling);
        var yaw = new Rotator(0, 0, 0);
        p[2].Rotation = p[2].ViewRotation = p[2].DesiredRotation = yaw;
        Step(w, 3, 1);
        float startX = p[2].Location.X;
        Step(w, 3, 40, default, default, Forward);
        _o.WriteLine($"p3 x {startX:0} → {p[2].Location.X:0} (block x {block.Location.X:0}), block rise {block.Location.Z - block.orgloc.Z:0.0}");
        Assert.True(p[2].Location.X > block.Location.X + 10f, "player 3 walked through the block");
        foreach (var t in block.Touching) Assert.False(t is PlayerPawn pp && pp != p[0], "no touch with a non-caster");
    }

    /// <summary>
    /// A non-caster parked inside a block when it starts to rise does not stop the rise (the original's "stuck → this is
    /// the top" would end it under him) and is not pushed; once the block is down it blocks him again.
    /// </summary>
    [SkippableFact]
    public void BlockRisesThroughANonCasterAndBlocksAgainWhenDown()
    {
        var p = Party(2, out var w);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        var spot = block.Location + new Vector(0f, 0f, block.CollisionHeight + 5f);
        Assert.True(w.FarMoveActor(p[1], spot, false, true));
        p[1].SetPhysics(EPhysics.PHYS_None);
        var parked = p[1].Location;
        Assert.True(Lev(w, p[0], block));
        Step(w, 2, 80);
        _o.WriteLine($"rise {block.Location.Z - block.orgloc.Z:0.0}, p2 moved {(p[1].Location - parked).Size():0.0}");
        Assert.True(block.Location.Z - block.orgloc.Z > 90f, $"rise through player 2: {block.Location.Z - block.orgloc.Z}");
        Assert.True((p[1].Location - parked).Size() < 0.01f, "player 2 was not pushed");
        Step(w, 2, 1, new InputFrame { ExecAltFire = true, bAltFire = 1 });
        for (int i = 0; i < 2000 && block.bIsLevitating; i++) Step(w, 2, 1);
        Assert.False(block.bIsLevitating);
        Assert.True(block.IsBlockedBy(p[1]) || p[1].IsBlockedBy(block), "down again: it blocks player 2 (original)");
    }

    /// <summary>
    /// A partner without a camera of his own (the Unity host's per-player cameras off) still levitates: player 1's
    /// camera is left alone and the block is steered around the partner.
    /// </summary>
    [SkippableFact]
    public void PartnerWithoutOwnCameraLeavesPlayerOnesCameraAlone()
    {
        var p = Party(2, out var w, ownCameras: false);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        var shared = p[0].Cam;
        Near(w, p[1], block);
        Assert.True(Lev(w, p[1], block));
        Assert.Null(block.Cam);
        Step(w, 2, 80);
        Assert.False(shared.IsInState("CutState"), shared.GetStateName().Text);
        float d0 = block.Dist;
        float Flat() { var v = block.Location - p[1].Location; v.Z = 0f; return v.Size(); }
        float f0 = Flat();
        Step(w, 2, 60, default, Back);
        _o.WriteLine($"dist {d0:0.0} -> {block.Dist:0.0}, block-partner {f0:0.0} -> {Flat():0.0}");
        Assert.True(block.Dist < d0, $"{block.Dist} vs {d0}");
        Assert.True(Flat() < f0, "steered towards the partner (the pivot)");
        Assert.False(shared.IsInState("CutState"));
    }

    /// <summary>
    /// Lockstep/sync: a snapshot taken while player 2 steers his block and player 1 walks, restored into a fresh world,
    /// steps byte-identically under the same inputs (the online host's checkpoints and the guests' seeds).
    /// </summary>
    [SkippableFact]
    public void SnapshotMidPartnerLevitationResumesIdentically()
    {
        var p = Party(2, out var w);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        Assert.True(Lev(w, p[1], block));
        Step(w, 2, 90, Forward, new InputFrame { aBaseX = 6000f });
        var bytes = Snapshot.Save(w);
        Party(2, out var w2);
        Snapshot.Restore(w2, bytes);
        Assert.Same(w2.FindActor(p[1].ObjectName), ((WingardiumBlock)w2.FindActor("WingardiumBlock3")).LevCaster);
        for (int i = 0; i < 90; i++)
        {
            var f = new[] { Forward, new InputFrame { aBaseX = 6000f, aBaseY = i < 45 ? 6000f : 0f } };
            Step(w, 2, 1, f); Step(w2, 2, 1, f);
        }
        Assert.Equal(Snapshot.Save(w), Snapshot.Save(w2));
    }

    /// <summary>A caster who leaves mid-levitation: the block comes down on its own, nobody else is affected.</summary>
    [SkippableFact]
    public void CasterLeavingDropsTheBlock()
    {
        var p = Party(2, out var w);
        var block = (WingardiumBlock)w.FindActor("WingardiumBlock3");
        Assert.True(Lev(w, p[1], block));
        Step(w, 2, 80);
        w.DestroyActor(p[1].Cam);
        w.DestroyActor(p[1]);
        for (int i = 0; i < 600 && block.bIsLevitating; i++) Step(w, 1, 1);
        Assert.False(block.bIsLevitating);
        Assert.True(p[0].IsInState("PlayerWalking"));
        Assert.False(p[0].Cam.IsInState("CutState"));
    }

    /// <summary>
    /// HP2 PC has no Wingardium Leviosa: no spell class casts it, no HP2 class reacts to it, and no placed actor of the
    /// HP2 story maps is a levitation target (bCanLevitate / SPELL_WingardiumLeviosa / SPELL_WingSustain). HP2's
    /// Engine.Actor.ESpellType and hgame.HPawn keep the HP1 entries/fields unused. So the co-op rule has nothing to
    /// change there (docs/specs/coop-rules.md §7).
    /// </summary>
    [SkippableFact]
    public void Hp2HasNoWingardiumLeviosa()
    {
        var game = TestData.RequireHP2();
        var asm = typeof(HP.Game.HP2.hgame.harry).Assembly;
        var spells = asm.GetTypes().Where(t => typeof(HP.Game.HP2.hgame.baseSpell).IsAssignableFrom(t)).Select(t => t.Name).ToList();
        _o.WriteLine("HP2 spells: " + string.Join(", ", spells));
        Assert.DoesNotContain(spells, s => s.Contains("Lev", StringComparison.OrdinalIgnoreCase) || s.Contains("Wing", StringComparison.OrdinalIgnoreCase));
        var reg = H22FlowTests.Registry(game);
        int maps = 0, actors = 0;
        foreach (var map in Hp2CoopDiagTests.StoryMaps)
        {
            World w;
            try { w = HP.Game.HP2.Hp2LevelFlow.LoadWithTravel(game, reg, map, null); }
            catch (Exception e) { _o.WriteLine($"{map}: load failed {e.Message}"); continue; }
            maps++;
            foreach (var a in w.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                actors++;
                Assert.False(a.eVulnerableToSpell == ESpellType.SPELL_WingardiumLeviosa || a.eVulnerableToSpell == ESpellType.SPELL_WingSustain,
                    $"{map} {a.ObjectName} is a Wingardium target");
                if (a is HP.Game.HP2.hgame.HPawn hp) Assert.False(hp.bCanLevitate, $"{map} {a.ObjectName} bCanLevitate");
            }
        }
        _o.WriteLine($"{maps} HP2 maps, {actors} actors: no Wingardium target");
        Assert.True(maps >= 20);
    }
}
