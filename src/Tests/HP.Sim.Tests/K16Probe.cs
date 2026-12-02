using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Manual probes for the K fixes (HP_PROBE=1): visible actors per class, solid-space sample points of props.</summary>
public class K16Probe
{
    readonly ITestOutputHelper _o;
    public K16Probe(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void MountChains()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        Pawn.MountDebug = s => _o.WriteLine(s);
        try
        {
            foreach (var name in new[] { "mount32", "mount64", "mount96_32", "jump_mount96", "fall_mount160", "jump_wall160_nomount" })
            {
                _o.WriteLine("== " + name);
                var r = TraceReplay.Run(Path.Combine(TraceReplay.M2Dir, name + ".csv"));
                _o.WriteLine($"ref {r.RefMountFrame} sim {r.SimMountFrame}");
            }
        }
        finally { Pawn.MountDebug = null; }
    }

    [SkippableFact]
    public void VisibleTargets()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = Unreal.Formats.Tests.TestData.RequireHP1();
        var reg = Unreal.Formats.Script.ClassRegistry.Load(game);
        foreach (var map in new[] { "Lev_Tut1b", "Lev3_Troll" })
        {
            var w = HP.Coverage.MapSmoke.Load(game, reg, map);
            w.BeginPlay();
            foreach (var a in w.Actors.Where(a => a != null && (a.ClassName.Contains("cauldron", StringComparison.OrdinalIgnoreCase) || a.ClassName.Contains("Toilet", StringComparison.OrdinalIgnoreCase))))
            {
                var pts = new List<string>();
                foreach (var d in new[] { new Vector(0, 0, 0), new Vector(0, 0, a.CollisionHeight), new Vector(0, 0, -a.CollisionHeight), new Vector(a.CollisionRadius, 0, 0), new Vector(-a.CollisionRadius, 0, 0), new Vector(0, a.CollisionRadius, 0), new Vector(0, -a.CollisionRadius, 0) })
                    pts.Add(w.Model.PointRegion(null, a.Location + d).ZoneNumber == 0 ? "S" : "o");
                _o.WriteLine($"{map} {a.ObjectName} loc={a.Location} R={a.CollisionRadius} H={a.CollisionHeight} draw={a.DrawType} hidden={a.bHidden} pts={string.Join("", pts)}");
            }
        }
    }
}
