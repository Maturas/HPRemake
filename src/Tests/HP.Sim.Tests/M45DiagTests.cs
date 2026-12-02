using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.Hub5;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>M4.5 diagnostics (printouts while porting; no assertions beyond loading).</summary>
public class M45DiagTests
{
    readonly ITestOutputHelper _o;
    public M45DiagTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void FluffyAttackDiag()
    {
        var w = LoadTut3(out var harry, "Lev5_fluffy");
        var h = (HarryL502)harry;
        var f = w.AllActors<Fluffy>().Single();
        for (int i = 0; i < 600 && !f.IsInState("awake"); i++) Run(w, 1);
        var head = f.Heads[1];
        var dir = f.Rotation.Vector(); dir.Z = 0f; dir = dir.SafeNormal();
        var proj = head.Location - dir * Vector.Dot(head.Location - f.Location, dir);
        var spot = new Vector(proj.X + dir.X * 150f, proj.Y + dir.Y * 150f, f.Location.Z + 20f);
        w.FarMoveActor(h, spot, false, false);
        h.Rotation = h.ViewRotation = h.DesiredRotation = (proj - spot).Rotation();
        Run(w, 20);
        _o.WriteLine($"fluffy {f.Location} rot {f.Rotation} harry {h.Location} {h.GetStateName()} attackable {f.PlayerAttackable()} byhead {head.PlayerAttackableByHead()} closest {f.FindClosestHead().ObjectName}");
        for (int i = 0; i < 3; i++) _o.WriteLine($"fluffy head {i} {f.Heads[i].ObjectName} at {f.Heads[i].Location} anim {f.AnimSequence}");
        if (w.Anims.TryGetSequence(f.Mesh, "fullatttackmid", out var sq)) _o.WriteLine("fluffy notifies " + string.Join(",", sq.Notifys.Select(n => n.Function + "@" + n.Time)) + " frames " + sq.NumFrames + " rate " + sq.Rate);
        foreach (var a in w.AllActors<Actor>().Where(a => a.Tag == "BlockPlayerFluffyTag")) _o.WriteLine($"fluffy block {a.ObjectName} {a.GetType().Name} static {a.bStatic} nodelete {a.bNoDelete}");
        foreach (var b in new[] { "Dummy18", "Dummy09", "Dummy22", "bone_headL01", "bone_headM01", "bone_headR01" }) _o.WriteLine($"fluffy bone {b} {f.BonePos(b)}");
        f.fAttackTimer = 0.1f;
        for (int i = 0; i < 300; i++)
        {
            Run(w, 1);
            if (i % 10 == 0 || head.IsInState("stateAttack"))
                _o.WriteLine($"{i} F {f.GetStateName()} {f.AnimSequence}@{f.AnimFrame:0.000} r{f.AnimRate:0.000} L{f.AnimLast:0.000} loop{f.bAnimLoop} | H1 {head.GetStateName()} {head.AnimSequence}@{head.AnimFrame:0.000} r{head.AnimRate:0.000} | harry {h.GetStateName()} hp {h.Health}");
            if (i > 40 && f.IsInState("awake") && head.IsInState("awake")) break;
        }
    }

    [SkippableFact]
    public void FluffySleepCutDiag()
    {
        var w = LoadTut3(out var harry, "Lev5_fluffy");
        var h = (HarryL502)harry;
        var f = w.AllActors<Fluffy>().Single();
        for (int i = 0; i < 600 && !f.IsInState("awake"); i++) Run(w, 1);
        var c2 = (HP.Game.HP1.HPBase.CutScene)w.FindActor("CutScene2");
        if (c2.bTriggerStarts) c2.Trigger(h, h); else c2.Touch(h);
        for (int i = 0; i < 60 * 120 && (c2.bPlaying || !h.IsInState("PlayerWalking")); i++) Run(w, 1);
        _o.WriteLine($"cut2 playing {c2.bPlaying} harry {h.GetStateName()} {h.Location} flute {h.Flute}");
        foreach (var hd in f.Heads) hd.GotoState("fall_asleep");
        var cut = (HP.Game.HP1.HPBase.CutScene)w.FindActor("CutScene3");
        _o.WriteLine($"cut3 canplay {cut.bCanPlay} playing {cut.bPlaying} once {cut.bPlayOnce} trig {cut.bTriggerStarts}");
        string last = "";
        for (int i = 0; i < 60 * 40 && Hp1LevelFlow.PendingTravel(w) == null; i++)
        {
            Run(w, 1);
            var st = $"harry {h.GetStateName()} phys {h.Physics} zone {h.Region.Zone?.ObjectName} hidden {h.bHidden} anim {h.AnimSequence}";
            if (st != last || i % 120 == 0) _o.WriteLine($"{i} F {f.GetStateName()} cut3 playing {cut.bPlaying} {st} {h.Location} evs {string.Join(",", w.Events.Where(e => e.Kind == SimEventKind.Custom).Select(e => e.Asset))}");
            last = st;
            if (i % 300 == 0) { var cam = w.AllActors<HP.Game.HP1.HPBase.BaseCam>().First(); _o.WriteLine($"   cam {cam.Location} state {cam.GetStateName()} pos {cam.PositionActor?.ObjectName} {cam.PositionActor?.Location} d {(cam.PositionActor != null ? (cam.Location - cam.PositionActor.Location).Size() : -1)} prox {cam.CutCameraProx} cw {cam.bCollideWorld} speed {cam.CameraSpeed} phys {cam.Physics}"); }
            if (i % 300 == 0) for (int k = 0; k < 5; k++) _o.WriteLine($"   cast{k} {cut.Cast[k].alias} act {cut.Cast[k].nCurAction} wait {cut.Cast[k].bWaiting} '{cut.Cast[k].strWaitingFor}' fin {cut.Cast[k].bFinished}");
        }
        _o.WriteLine("travel " + Hp1LevelFlow.PendingTravel(w));
    }

    [SkippableFact]
    public void ChessChunkDiag()
    {
        var w = LoadTut3(out var harry, "Lev5_Chess");
        var p = w.AllActors<ChessPiece>().First();
        var c = p.Spawn(typeof(HP.Game.HP1.HProps.ChessWhiteChunk1), null, default, p.Location + new Vector(0, 0, 50));
        _o.WriteLine($"chunk {c} cw {c?.bCollideWorld} ca {c?.bCollideActors} r {c?.CollisionRadius} h {c?.CollisionHeight} life {c?.LifeSpan}");
        if (c != null) { c.SetPhysics(EPhysics.PHYS_Falling); c.Velocity = new Vector(100, 0, 100); }
        for (int i = 0; i < 120; i++) { Run(w, 1); if (i % 20 == 0) _o.WriteLine($"{i} {c?.Location} del {c?.bDeleteMe} phys {c?.Physics} state {c?.GetStateName()}"); }
    }
}
