using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Manual probe (HP_PROBE=1): projectile targets in Lev_Tut1 (K12 lock-on capture: what can the crosshair lock onto).</summary>
public class K12TargetProbe
{
    readonly ITestOutputHelper _o;
    public K12TargetProbe(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Tut1ProjTargets()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = Unreal.Formats.Tests.TestData.RequireHP1();
        var reg = Unreal.Formats.Script.ClassRegistry.Load(game);
        var w = HP.Coverage.MapSmoke.Load(game, reg, "Lev_Tut1");
        w.BeginPlay();
        foreach (var a in w.Actors.Where(a => a != null && !a.bDeleteMe && a.bProjTarget))
        {
            string spell = a.GetType().GetField("eVulnerableToSpell")?.GetValue(a)?.ToString() ?? "-";
            _o.WriteLine(FormattableString.Invariant($"PT {a.ObjectName} {a.GetType().Name} hidden {a.bHidden} spell {spell} at {a.Location.X:0} {a.Location.Y:0} {a.Location.Z:0} coll {a.bCollideActors}"));
            if (a is PlayerPawn || a.bHidden) continue;
            var host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP1);
            var h = w.Actors.OfType<PlayerPawn>().FirstOrDefault() as Pawn;
            if (h == null) { host.AddPlayer(0); h = host.PawnOf(0) as Pawn; }
            var c = a.GetWorldCollisionBox(true).Center;
            _o.WriteLine(FormattableString.Invariant($"   box centre {c.X:0} {c.Y:0} {c.Z:0}, zone {a.Region.Zone?.ObjectName}"));
            foreach (float r in new[] { 120f, 170f, 240f, 320f })
                for (int k = 0; k < 8; k++)
                {
                    var dir = new Rotator(0, k * 8192, 0).Vector();
                    var p = new Vector(c.X + dir.X * r, c.Y + dir.Y * r, c.Z + 60f);
                    bool hitFloor = !w.SingleLineCheck(out var fl, h, p + new Vector(0f, 0f, -200f), p, HP.Sim.Collision.TraceFlags.World, h.GetCylinderExtent());
                    bool vis = hitFloor && a.FastTrace(c, fl.Location + new Vector(0f, 0f, 21f));
                    bool fits = hitFloor && w.FarMoveActor(h, fl.Location + new Vector(0f, 0f, 1f), true);
                    _o.WriteLine(FormattableString.Invariant($"   r{r} k{k}: floor {hitFloor} N.z {fl.Normal.Z:0.00} t {fl.Time:0.00} z {fl.Location.Z:0} vis {vis} fits {fits}"));
                }
        }
    }
}
