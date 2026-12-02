using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Collision;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Manual probes (HP_PROBE=1) for the owner's Hogwarts Express feedback N1–N13 (agent hp3playfix). Output
/// goes to the test log only.</summary>
public class Hp3PlayFixDiag
{
    readonly ITestOutputHelper _o;
    public Hp3PlayFixDiag(ITestOutputHelper o) { _o = o; }

    /// <summary>N7: the movers around the compartment at the end of the intro, and harry/Ron/Hermione walking out.</summary>
    [SkippableFact]
    public void IntroEndDoorProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        {
            var game = TestData.RequireHP3();
            var map = Unreal.Formats.Levels.LevelMap.Load(game.Packages, "HP3_Adv1Express");
            foreach (var nm in new[] { "Mover13", "Mover14" })
            {
                var pa = map.Actors.First(a => a.Name == nm);
                var typed = Hp3ScaffoldTests.Registry().Decode(map.Package, pa.Properties, Hp3ScaffoldTests.Registry().FindClass(pa.ClassName));
                _o.WriteLine($"{nm} props: " + string.Join("; ", typed.Items.Select(it => $"{it.Name}={it.Value}")));
            }
        }
        {
            var w0 = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_Adv1Express");
            var m0 = w0.Actors.First(a => a != null && a.ObjectName == "Mover13");
            _o.WriteLine($"before BeginPlay: Mover13 brush '{m0.Brush.Path}' model {m0.BrushModel != null}; movers with brush {w0.AllActors<Mover>().Count(m => !m.Brush.IsNone)}/{w0.AllActors<Mover>().Count()}");
        }
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var harry = w.Level.PlayerHeroActor;
        var movers = w.AllActors<Mover>().Where(m => (m.Location - harry.Location).Size() < 900f).ToList();
        foreach (var m in movers)
            _o.WriteLine($"mover {m.ObjectName} {m.GetType().Name} tag {m.Tag} ev {m.Event} state {m.GetStateName()} key {m.KeyNum} d {(m.Location - harry.Location).Size():0} at {m.Location} init {m.InitialState}");
        foreach (var a in w.Actors)
            if (a != null && (string.Equals(a.Tag.Text, "D1", StringComparison.OrdinalIgnoreCase) || string.Equals(a.Event.Text, "D1", StringComparison.OrdinalIgnoreCase)))
                _o.WriteLine($"D1 actor {a.ObjectName} {a.GetType().Name} tag {a.Tag} ev {a.Event} state {a.GetStateName()} at {a.Location} R {a.CollisionRadius}");
        var d1 = (Mover)w.Actors.First(a => a != null && a.ObjectName == "Mover13");
        _o.WriteLine($"D1 MoveTime {d1.MoveTime} Delay {d1.DelayTime} StayOpen {d1.StayOpenTime} keys {d1.NumKeys} key1 {d1.KeyPos[1]} rot1 {d1.KeyRot[1]} base {d1.BasePos}");
        {
            var p0 = d1.Location;
            bool ok = d1.XLevel.MoveActor(d1, new Vector(-5, 0, 0), d1.Rotation, out var hit);
            d1.GetCollisionBoundingBox(out var bmn, out var bmx);
            _o.WriteLine($"D1 box {bmn} .. {bmx}; brushref '{d1.Brush.Path}' none {d1.Brush.IsNone} models {w.BrushModels.Count} brush {d1.BrushModel?.GetType().Name} prepivot {d1.PrePivot} drawscale {d1.DrawScale} mainscale {d1.MainScale.Scale} postscale {d1.PostScale.Scale} bounds {(d1.BrushModel as HP.Sim.Collision.BspModel)?.HasBounds} {(d1.BrushModel as HP.Sim.Collision.BspModel)?.BoundsMin} {(d1.BrushModel as HP.Sim.Collision.BspModel)?.BoundsMax}");
            _o.WriteLine($"D1 collideWorld {d1.bCollideWorld} collideActors {d1.bCollideActors} blockA {d1.bBlockActors} glide {d1.MoverGlideType}; test move ok {ok} time {hit.Time} hit {hit.Actor?.ObjectName} {hit.Actor?.GetType().Name} normal {hit.Normal} moved {d1.Location - p0}");
            d1.XLevel.MoveActor(d1, p0 - d1.Location, d1.Rotation, out _);
        }
        int i = 0;
        string last = null;
        int lines = 0;
        for (; i < 60 * 150 && (i < 60 || KWCutScene.Playing(w) != null); i++)
        {
            host.Step(host.Tick, null);
            if (i % 600 == 0) _o.WriteLine($"t{i / 60f:0} cut {KWCutScene.Playing(w)?.ScriptFileName}");
            string st = $"{d1.GetStateName()}/{d1.KeyNum}/{d1.PrevKeyNum}/{d1.bInterpolating}";
            if (st != last)
            {
                var cl = CutLog.Lines(w);
                _o.WriteLine($"t{i / 60f:0.00} D1 {st} at {d1.Location} rot {d1.Rotation} phys {d1.Physics} alpha {d1.PhysAlpha}; cut: {string.Join(" / ", cl.Skip(Math.Max(lines, cl.Count - 4)))}");
                if (d1.KeyNum == 1 && last != null && last.Contains("/0/0/"))
                {
                    var mi = typeof(World).GetMethod("ActorEncroachmentCheck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var to = d1.BasePos + d1.KeyPos[1] * 0.2f;
                    var lst = (System.Collections.IList)mi.Invoke(w, new object[] { d1, to, d1.Rotation });
                    foreach (var o in lst) { var act = (Actor)o.GetType().GetField("Actor").GetValue(o); _o.WriteLine($"   overlap {act?.ObjectName} {act?.GetType().Name} at {act?.Location} R {act?.CollisionRadius} H {act?.CollisionHeight} blockA {act?.bBlockActors} encroachingOn {d1.EncroachingOn(act)}"); }
                    var p0 = d1.Location;
                    bool ok = d1.XLevel.MoveActor(d1, new Vector(-1, 0, 0), d1.Rotation, out var hit);
                    _o.WriteLine($"   test move ok {ok} time {hit.Time} hit {hit.Actor?.ObjectName} {hit.Actor?.GetType().Name} at {hit.Actor?.Location} moved {d1.Location - p0}");
                    foreach (var pw in w.AllActors<Pawn>()) if ((pw.Location - d1.Location).Size() < 250f) _o.WriteLine($"   pawn near {pw.ObjectName} at {pw.Location} R {pw.CollisionRadius} H {pw.CollisionHeight} collide {pw.bCollideActors} block {pw.bBlockActors}");
                    d1.XLevel.MoveActor(d1, p0 - d1.Location, d1.Rotation, out _);
                }
                last = st;
            }
            lines = CutLog.Lines(w).Count;
            if (i >= 60 * 77 && i % 30 == 0)
                _o.WriteLine($"  kids t{i / 60f:0.0}: " + string.Join(" | ", w.AllActors<KWPawn>().Where(p => p.Tag == "Ron" || p.Tag == "Hermione" || p == harry)
                    .Select(p => $"{p.ObjectName} {p.Location.X:0},{p.Location.Y:0} v{p.Velocity.Size():0} {p.Controller?.GetStateName()}")));
        }
        _o.WriteLine($"intro ended at {i / 60f:0.0} s");
        foreach (var l in CutLog.Lines(w).Where(l => l.IndexOf("D1", StringComparison.OrdinalIgnoreCase) >= 0 || l.Contains("RunTo") || l.Contains("_RON_38") || l.Contains("_LUPIN_33"))) _o.WriteLine("  cut: " + l);
        foreach (var m in movers)
            _o.WriteLine($"mover {m.ObjectName} state {m.GetStateName()} key {m.KeyNum} at {m.Location} coll {m.bCollideActors} block {m.bBlockActors}");
        foreach (var p in w.AllActors<KWPawn>())
            if (p.Tag == "Ron" || p.Tag == "Hermione" || p == harry)
                _o.WriteLine($"{p.ObjectName} at {p.Location} state {p.GetStateName()} ctrl {p.Controller?.GetType().Name}/{p.Controller?.GetStateName()}");
        for (int k = 0; k < 60 * 12; k++)
        {
            host.Step(host.Tick, new[] { new DeviceInput { aForward = k < 60 * 3 ? 0f : 1f, aTurn = k < 60 * 3 ? 0.5f : 0f } });
            if (k % 60 == 0)
            {
                var s = string.Join(" | ", w.AllActors<KWPawn>().Where(p => p.Tag == "Ron" || p.Tag == "Hermione" || p == harry)
                    .Select(p => $"{p.ObjectName} {p.Location.X:0},{p.Location.Y:0},{p.Location.Z:0} v{p.Velocity.Size():0} {p.Controller?.GetStateName()}"));
                _o.WriteLine($"walk t{k / 60}: {s}; movers {string.Join(",", movers.Select(m => $"{m.ObjectName}:{m.GetStateName()}/{m.KeyNum}"))}");
            }
        }
    }

    /// <summary>N2: what is seen through the corridor windows — rays from the corridor outward (BSP surfaces and actors).</summary>
    [SkippableFact]
    public void WindowProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var map = Unreal.Formats.Levels.LevelMap.Load(game.Packages, "HP3_Adv1Express");
        var mm = map.MainModel;
        var w = Hp3Classes.LoadLevel(game, Hp3ScaffoldTests.Registry(), "HP3_Adv1Express", cutScenes: false);
        w.BeginPlay();
        foreach (float dir in new[] { -1f, 1f })
            for (float x = -2400; x <= -1400; x += 100)
            {
                var start = new Vector(x, dir < 0 ? -130f : 0f, 0f);
                var end = new Vector(x, dir * 3000f, 0f);
                var hits = w.MultiLineCheck(end, start, Vector.Zero, true, w.Level);
                var sb = new System.Text.StringBuilder();
                foreach (var h in hits.Take(4))
                {
                    string what;
                    if (h.Actor == w.Level && h.Item >= 0 && h.Item < mm.Nodes.Length)
                    {
                        var nd = mm.Nodes[h.Item];
                        var sf = mm.Surfs[nd.iSurf];
                        what = $"BSP {Unreal.Formats.Levels.LevelMap.RefPathOf(map.Package, sf.Texture)} flags 0x{sf.PolyFlags:x}";
                    }
                    else what = $"{h.Actor?.ObjectName} {h.Actor?.GetType().Name} sm {h.Actor?.StaticMesh.Path}";
                    sb.Append($" | {(h.Location - start).Size():0}: {what}");
                }
                _o.WriteLine($"ray x {x} dir {dir}:{sb}");
            }
    }

    /// <summary>N1: the Grim (BlackDog) in the intro — its alignment flags and height above the floor over time.</summary>
    [SkippableFact]
    public void GrimProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var dogs = w.AllActors<Pawn>().Where(p => p.bAlignBottom && p.bCollideWorld && p.CollideType != ECollideType.CT_Shape && !p.Mesh.IsNone).ToList();
        foreach (var d in dogs)
            foreach (var a in w.Actors)
            {
                if (a == null || a.StaticMesh.IsNone) continue;
                float dx = a.Location.X - d.Location.X, dy = a.Location.Y - d.Location.Y;
                if (dx * dx + dy * dy > 600f * 600f) continue;
                a.GetCollisionBoundingBox(out var mn, out var mx);
                bool over = d.Location.X >= mn.X && d.Location.X <= mx.X && d.Location.Y >= mn.Y && d.Location.Y <= mx.Y;
                _o.WriteLine($"near {d.ObjectName}: {a.ObjectName} {a.StaticMesh.Path} box z {mn.Z:0}..{mx.Z:0} over {over} collide {a.bCollideActors} block {a.bBlockActors} prim {w.StaticMeshPrimitive(a) != null}");
            }
        for (int i = 0; i < 60 * 30; i++)
        {
            host.Step(host.Tick, null);
            if (i != 0 && i != 60 * 29) continue;
            foreach (var d in dogs)
            {
                if (d.bDeleteMe) continue;
                w.SingleLineCheck(out var hit, d, d.Location - new Vector(0, 0, 1000), d.Location, TraceFlags.Level | TraceFlags.Movers, Vector.Zero);
                _o.WriteLine($"t{i / 60f:0} {d.ObjectName} {d.GetType().Name} at {d.Location} hidden {d.bHidden} phys {d.Physics} collideWorld {d.bCollideWorld} alignBottom {d.bAlignBottom} ct {d.CollideType} H {d.CollisionHeight} R {d.CollisionRadius} prepivot {d.PrePivot} drawType {d.DrawType} anim {d.AnimSequence} floor {(hit.Time < 1f ? (d.Location.Z - hit.Location.Z).ToString("0.0") : "none")} hit {hit.Actor?.ObjectName}");
            }
        }
    }

    /// <summary>N3: the newspaper's material slots (RonScabbersPaper) and their reduction chains.</summary>
    [SkippableFact]
    public void NewspaperProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        const string path = "HPCharacters_32.RonScabbersPaper";
        Assert.True(game.Packages.Resolve(path, "SkeletalMesh", out var pkg, out var e));
        var m = (Unreal.Formats.Meshes.LodMesh)Unreal.Formats.Meshes.MeshReader.Read(pkg, e);
        for (int i = 0; i < m.Textures.Length; i++)
        {
            var info = Unreal.Formats.Levels.Ue2Materials.Resolve(game.Packages, m.Textures[i]);
            _o.WriteLine($"{path} tex[{i}] {m.Textures[i]} => {info?.Texture} {info?.Blend} [{info?.Chain}]");
        }
        for (int i = 0; i < m.Materials.Length; i++) _o.WriteLine($"  material {i} -> tex {m.Materials[i].TextureIndex} flags 0x{m.Materials[i].PolyFlags:x}");
    }
}
