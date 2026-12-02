using HP.Game.HP3;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H3.3 part 5 probes (HP_PROBE=1): actor dump of HP3_Adv1Express (work\hp3dev2\actors.tsv).</summary>
public class Hp3Dev2Diag
{
    readonly ITestOutputHelper _o;
    public Hp3Dev2Diag(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void MountProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var spots = (Environment.GetEnvironmentVariable("HP_SPOTS") ?? "-520,-112,-55,0;-416,-200,-55,16384;-416,0,-55,-16384;-330,-112,-55,32768").Split(';');
        foreach (var sp in spots)
        {
            var v = sp.Split(',').Select(float.Parse).ToArray();
            HP.Game.HP3.Unported.Reset();
            var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), "HP3_Adv1Express", cutScenes: false);
            w.BeginPlay();
            var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
            host.AddPlayer(0);
            for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
            var harry = (KWPawn)w.Level.PlayerHeroActor;
            var hc = Hp3Game.GetHeroController(w);
            bool ok = harry.SetLocation(new Vector(v[0], v[1], v[2]));
            var r = new Rotator(0, (int)v[3], 0);
            harry.SetRotation(r); hc.SetRotation(r);
            _o.WriteLine($"spot {sp}: placed {ok} at {harry.Location}");
            float z0 = harry.Location.Z;
            string last = null;
            for (int t = 0; t < 240; t++)
            {
                host.Step(host.Tick, new[] { new DeviceInput { aForward = t < 90 ? 1f : 0f } });
                var st = harry.GetStateName().ToString() + "/" + harry.AnimSequence;
                if (st != last || t % 30 == 0) { _o.WriteLine($"  t{t}: {st} loc {harry.Location} phys {harry.Physics} frame {harry.AnimFrame:0.00} helper {harry.aHiddenMountActor?.AnimSequence} {harry.aHiddenMountActor?.AnimFrame:0.00}"); last = st; }
            }
            _o.WriteLine($"  rise {harry.Location.Z - z0:0.0}");
        }
    }

    [SkippableFact]
    public void ClimbAnims()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var harry = w.Level.PlayerHeroActor;
        var anims = w.Anims;
        var rm = (IRootMotionData)anims;
        _o.WriteLine($"mesh {harry.Mesh} drawscale {harry.DrawScale} prepivot {harry.PrePivot} col {harry.CollisionRadius}/{harry.CollisionHeight}");
        foreach (var s in new[] { "climb96start", "climb96startNoTrans", "climb96end", "climb96endNoTrans", "climb32", "climb32NoTrans", "climb64", "climb64NoTrans", "run", "Idle", "jumptohang", "hangidle" })
        {
            bool ok = anims.TryGetSequence(harry.Mesh, new Name(s), out var info);
            var line = $"{s}: {ok} frames {(ok ? info.NumFrames : 0)} rate {(ok ? info.Rate : 0)}";
            foreach (var f in new[] { 0f, 0.2f, 0.5f, 0.85f, 0.95f, 0.999f })
                if (((IUe2RootBoneData)anims).TryGetUe2RootLocal(harry.Mesh, new Name(s), f, harry.DrawScale, out var p)) line += $" | {f}:{p}";
            _o.WriteLine(line);
        }
        int n = 0;
        foreach (var a in w.Actors) if (a != null && a.bIsMountable) { n++; if (n < 40) _o.WriteLine($"mountable {a.GetType().Name} {a.ObjectName} at {a.Location} action {a.MountAction} sm {a.StaticMesh}"); }
        _o.WriteLine($"{n} mountable");
    }

    [SkippableFact]
    public void BookProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var pm = w.Actors.First(a => a != null && a.ObjectName == "PoxieManager0");
        Hp3GameplayTests.Place(w, new Vector(2937f, 200f, -47f), 0);
        pm.Trigger(null, null);
        for (int i = 0; i < 240; i++) host.Step(host.Tick, null);
        foreach (var b in w.AllActors<HP.Game.HP3.HGame.FlyingBook>())
            _o.WriteLine($"{b.ObjectName} {b.GetStateName()} col {b.bCollideActors}/{b.bBlockActors} proj {b.bProjTarget} R {b.CollisionRadius}/{b.CollisionHeight} at {b.Location} react {b.fMaxDistanceForReaction} hidden {b.bHidden}");
        var t = w.AllActors<HP.Game.HP3.HGame.FlyingBook>().First();
        var locked = Hp3SpellTests.AimAndCast(w, host, t, _o, 4f);
        _o.WriteLine($"locked {locked?.ObjectName}");
    }

    /// <summary>HP_ACTORS=a,b,c: every public field of those actors that differs from the class default.</summary>
    [SkippableFact]
    public void DumpProps()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var names = (Environment.GetEnvironmentVariable("HP_ACTORS") ?? "CompanionSpellTrigger0,gargoyle0,LumosTrigger0,Mover23").Split(',');
        var sb = new System.Text.StringBuilder();
        foreach (var n in names)
        {
            var a = w.Actors.FirstOrDefault(x => x != null && string.Equals(x.ObjectName.Text, n, StringComparison.OrdinalIgnoreCase));
            if (a == null) { sb.AppendLine($"{n}: none"); continue; }
            var d = Activator.CreateInstance(a.GetType());
            sb.AppendLine($"== {n} ({a.GetType().FullName}) state {a.GetStateName()} at {a.Location}");
            foreach (var f in a.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                object v = f.GetValue(a), dv = f.GetValue(d);
                string Str(object o) => o is System.Collections.IEnumerable e && !(o is string) ? "[" + string.Join(",", e.Cast<object>()) + "]" : o?.ToString() ?? "null";
                if (Str(v) != Str(dv)) sb.AppendLine($"  {f.Name} = {Str(v)}");
            }
        }
        _o.WriteLine(sb.ToString());
        File.WriteAllText(Path.Combine(TestData.Work("hp3dev2"), "props.txt"), sb.ToString());
    }

    [SkippableFact]
    public void DumpActors()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        var skip = new HashSet<string> { "StaticMeshActor", "Light", "PathNode", "Spotlight", "Brush", "BlockingVolume", "SunLight" };
        var sb = new System.Text.StringBuilder();
        foreach (var a in w.Actors.Where(a => a != null).OrderBy(a => a.Location.X))
        {
            var cn = a.GetType().Name;
            if (skip.Contains(cn)) continue;
            sb.AppendLine($"{a.Location.X:0}\t{a.Location.Y:0}\t{a.Location.Z:0}\t{cn}\t{a.ObjectName}\tTag={a.Tag}\tEv={a.Event}\tSt={a.GetStateName()}\tHid={a.bHidden}\tCol={a.bCollideActors}/{a.bBlockActors}\tR={a.CollisionRadius:0}/{a.CollisionHeight:0}\tPhys={a.Physics}");
        }
        var dir = TestData.Work("hp3dev2");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "actors.tsv"), sb.ToString());
    }
}
