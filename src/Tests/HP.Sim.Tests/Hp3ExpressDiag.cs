using HP.Game.HP3;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Manual probe (HP_PROBE=1): dumps the HP3_Adv1Express actor list (class, name, tag, event, label) to
/// work\hp3play\adv1express_actors.txt. Derived data stays under work\.</summary>
public class Hp3ExpressDiag
{
    readonly ITestOutputHelper _o;
    public Hp3ExpressDiag(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void TeleportProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_Adv1Express");
        w.BeginPlay();
        var ron = w.AllActors<Pawn>("Ron").First();
        { var t0 = w.AllActors<Actor>("IntroRonRun01").First(); var l0 = t0.Location; _o.WriteLine($"static {ron.bStatic} movable {ron.bMovable} findspot {w.FindSpot(ron.GetCylinderExtent(), ref l0)} encroach {w.CheckEncroachment(ron, t0.Location, ron.Rotation, true)}"); }
        { var t0 = w.AllActors<Actor>("IntroRonRun01").First(); foreach (var a in w.Actors) if (a != null && a != ron && a.bCollideActors && ((a.Location - t0.Location).Size() < 150f || a.CollisionRadius > 500f)) _o.WriteLine($"  enc {a} {a.GetType().Name} d {(a.Location - t0.Location).Size():0} R {a.CollisionRadius} H {a.CollisionHeight} blockA {a.bBlockActors} blockP {a.bBlockPlayers} brush {a.IsBrush()} static {a.bStatic} on {ron.EncroachingOn(a)}"); }
        { var pp = w.AllActors<Pawn>("RonScabbersPaper").First(); var hh = w.AllActors<Actor>("RonScabbersPaperHideyHole").First(); _o.WriteLine($"paper move {pp.SetLocation(hh.Location)} fancy {HP.Game.HP3.kwGame.Hp3Game.FancySetLocation(pp, hh.Location, true)}"); foreach (var a in w.Actors) if (a != null && a != pp && a.bCollideActors && (a.Location - hh.Location).Size() < 120f) _o.WriteLine($"  near hole {a} {a.GetType().Name} d {(a.Location - hh.Location).Size():0}"); }
        { var t1 = w.AllActors<Actor>("IntroRonRun01").First(); var mi = typeof(World).GetMethod("ActorEncroachmentCheck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); var lst = (System.Collections.IList)mi.Invoke(w, new object[] { ron, t1.Location, ron.Rotation }); foreach (var o in lst) { var act = (Actor)o.GetType().GetField("Actor").GetValue(o); _o.WriteLine($"  overlap {act} {act?.GetType().Name} on {ron.EncroachingOn(act)}"); } }
        _o.WriteLine($"ron at {ron.Location} R {ron.CollisionRadius} H {ron.CollisionHeight} collideWorld {ron.bCollideWorld} blockA {ron.bBlockActors} phys {ron.Physics} zone {ron.Region.ZoneNumber}");
        foreach (var tag in new[] { "IntroRonRun01", "IntroRonRun02", "RonPoint1", "IntroHermRun01" })
        {
            var t = w.AllActors<Actor>(tag).First();
            bool ok = ron.SetLocation(t.Location);
            _o.WriteLine($"{tag} {t.Location} -> {ok} now {ron.Location}");
            for (float dz = 0; dz < 80; dz += 10)
            {
                bool ok2 = ron.SetLocation(t.Location + new Vector(0, 0, dz));
                _o.WriteLine($"   +{dz}: {ok2}");
                if (ok2) break;
            }
        }
    }

    /// <summary>H3.3 probe: after the intro harry runs and turns; every tick, is the camera behind world geometry seen
    /// from its target (the camera outside the train)?</summary>
    [SkippableFact]
    public void CameraProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        for (int i = 0; i < 60 * 120 && (i < 60 || HP.Game.HP3.kwGame.KWCutScene.Playing(w) != null); i++) host.Step(host.Tick, null);
        var hc = HP.Game.HP3.kwGame.Hp3Game.GetHeroController(w);
        var cam = hc.Camera;
        foreach (var fd in w.AllActors<HP.Game.HP3.kwGame.FlyToDelegate>())
            _o.WriteLine($"flyto {fd.ObjectName} controlled {fd.Controlled?.ObjectName} state {fd.GetStateName()} locked {fd.bFlyToStayLockedToActor} actor {fd.aFlyToActor?.ObjectName} isCamDel {ReferenceEquals(fd, cam.FlyToDel)} isTgtDel {ReferenceEquals(fd, cam.CamTarget?.FlyToDel)} deleted {fd.bDeleteMe}");
        int bad = 0;
        for (int i = 0; i < 60 * 30; i++)
        {
            var inp = new DeviceInput { aForward = (i / 90) % 3 == 0 ? 0f : 1f, aTurn = (i / 120) % 2 == 0 ? 0.6f : -0.4f };
            host.Step(host.Tick, new[] { inp });
            var tgt = cam.CamTarget;
            if (tgt == null) continue;
            foreach (var h in cam.TraceActors(cam.Location, tgt.Location))
            {
                if (h.Actor is HP.Game.HP3.kwGame.BaseCam || h.Actor is HP.Game.HP3.kwGame.BaseCamTarget || h.Actor == hc.Pawn) continue;
                if (!(h.Actor.bWorldGeometry || h.Actor is LevelInfo)) continue;
                if (bad++ < 10) _o.WriteLine($"t{i}: cam {cam.Location} target {tgt.Location} blocked by {h.Actor.GetType().Name} {h.Actor.ObjectName} at {h.Location} (dist cam {(cam.Location - tgt.Location).Size():0}, hit {(h.Location - tgt.Location).Size():0}) state {cam.GetStateName()} worldcheck {cam.bDoWorldCollisionCheck} opac {h.Actor.bChangeOpacityForCamera}");
                break;
            }
        }
        _o.WriteLine($"camera behind geometry on {bad} of 1800 ticks");
    }

    [SkippableFact]
    public void DumpActors()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), Environment.GetEnvironmentVariable("HP_MAP") ?? "HP3_Adv1Express");
        var sb = new System.Text.StringBuilder();
        foreach (var a in w.Actors)
        {
            if (a == null) continue;
            var t = a.GetType().Name;
            if (t is "StaticMeshActor" or "PathNode" or "Light" or "ReachSpec") continue;
            sb.Append(t).Append(' ').Append(a.ObjectName).Append(" tag=").Append(a.Tag).Append(" ev=").Append(a.Event);
            if (a is Pawn p) sb.Append(" label=").Append(p.Label);
            sb.Append(" loc=").Append(a.Location).Append(" state=").Append(a.InitialState);
            sb.AppendLine();
        }
        var dir = TestData.Work("hp3play");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, (Environment.GetEnvironmentVariable("HP_MAP") ?? "adv1express") + "_actors.txt"), sb.ToString());
    }
}
