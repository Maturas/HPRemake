using HP.Sim;
using HP.Sim.Collision;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

public class DebugProbe
{
    readonly ITestOutputHelper _o;
    public DebugProbe(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void NearActors()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Tut1.Load();
        var c = new Vector(-830f, -1485f, -213f);
        foreach (var a in w.Actors)
        {
            var d = a.Location - c;
            if (d.Size() < 250f)
                _o.WriteLine($"{a.ObjectName} {a.GetType().Name} loc={a.Location} R={a.CollisionRadius} H={a.CollisionHeight} coll={a.bCollideActors} blockP={a.bBlockPlayers} blockA={a.bBlockActors} brush={a.Brush} ct={a.CollideType} phys={a.Physics} W={a.CollisionWidth} rot={a.Rotation}");
        }
        // BSP probe: Harry-sized trace along the run direction at the divergence point
        var start = new Vector(-829.101562f, -1482.58325f, -214.608353f);
        var dir = new Vector(-93.9916916f, -163.286118f, 0) * (1f/60f);
        var r = HP.Sim.Collision.CheckResult.NoHit;
        bool free = w.Model.LineCheck(ref r, null, start + dir + dir.SafeNormal()*2f, start, new Vector(15,15,42), 0);
        _o.WriteLine($"bsp free={free} {r}");
    }

    [SkippableFact]
    public void Probe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Tut1.Load();
        var p = Tut1.StartLocation;
        for (float dz = 0; dz <= 120; dz += 10)
        {
            var q = p - new Vector(0, 0, dz);
            var r = CheckResult.NoHit;
            bool f0 = w.Model.PointCheck(ref r, null, q, Vector.Zero, 0);
            var r2 = CheckResult.NoHit;
            bool f1 = w.Model.PointCheck(ref r2, null, q, new Vector(15, 15, 42), 0);
            _o.WriteLine($"dz={dz} zero={f0} ext={f1} {r2}");
        }
    }
}

public class SnapshotDiffProbe
{
    readonly ITestOutputHelper _o;
    public SnapshotDiffProbe(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void FirstDivergence()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var a = Tut1.Load(); Tut1.Possess(a, Tut1.StartLocation, Tut1.StartYaw);
        for (int t = 0; t < 600; t++) { a.SetInput(0, new InputFrame { aBaseY = 6000f }); a.Tick(1f / 60f); }
        var b = Tut1.Load();
        Snapshot.Restore(b, Snapshot.Save(a));
        for (int t = 0; t < 600; t++)
        {
            var f = new InputFrame { aBaseY = t % 200 < 100 ? 6000f : 0f, aBaseX = 300f };
            a.SetInput(0, f); b.SetInput(0, f); a.Tick(1f / 60f); b.Tick(1f / 60f);
            for (int i = 0; i < a.Actors.Count; i++)
            {
                var x = a.Actors[i]; var y = b.Actors[i];
                foreach (var fi in Snapshot.Layout.For(x.GetType()).Fields)
                {
                    var vx = fi.GetValue(x); var vy = fi.GetValue(y);
                    if (vx is HP.Sim.Engine.Actor ax) { if (((HP.Sim.Engine.Actor)vy)?.ObjectName != ax.ObjectName) { _o.WriteLine($"t={t} {x.ObjectName}.{fi.Name} {vx} vs {vy}"); return; } continue; }
                    if (vx is Array || vx is System.Collections.IList) continue;
                    if (vx is HP.Sim.Engine.PointRegion px) { var py = (HP.Sim.Engine.PointRegion)vy; if (px.Zone?.ObjectName != py.Zone?.ObjectName || px.iLeaf != py.iLeaf) { _o.WriteLine($"t={t} {x.ObjectName}.{fi.Name} {px.Zone}/{px.iLeaf} vs {py.Zone}/{py.iLeaf}"); return; } continue; }
                    if (!Equals(vx, vy)) { _o.WriteLine($"t={t} {x.ObjectName}.{fi.Name} {vx} vs {vy}"); return; }
                }
            }
        }
        _o.WriteLine("no divergence");
    }
}
