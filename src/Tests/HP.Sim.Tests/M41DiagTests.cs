using System.Globalization;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Diagnostics (M41_DIAG=name[:actorPrefix]): per-actor max location/rotation error against the trace.</summary>
public class M41DiagTests
{
    readonly ITestOutputHelper _o;
    public M41DiagTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void ActorDiff()
    {
        var spec = Environment.GetEnvironmentVariable("M41_DIAG");
        Skip.If(string.IsNullOrEmpty(spec), "set M41_DIAG");
        var parts = spec.Split(':');
        string name = parts[0], prefix = parts.Length > 1 ? parts[1] : "";
        int from = parts.Length > 2 ? int.Parse(parts[2]) : 0, to = parts.Length > 3 ? int.Parse(parts[3]) : int.MaxValue;
        var tr = new Dictionary<int, Dictionary<string, (Vector l, Rotator r, string st)>>();
        using (var fs = new FileStream(M41Script.PathOf(name, ".csv"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var rd = new StreamReader(fs))
        {
            var head = TraceFile.SplitCsv(rd.ReadLine());
            int iF = head.IndexOf("frame"), iA = head.IndexOf("actor"), iX = head.IndexOf("Location.X"), iP = head.IndexOf("Rotation.Pitch"), iS = head.IndexOf("@State");
            string line;
            while ((line = rd.ReadLine()) != null)
            {
                var c = TraceFile.SplitCsv(line);
                if (c.Count <= iS) continue;
                if (!c[iA].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                int f = int.Parse(c[iF], CultureInfo.InvariantCulture);
                if (f < from || f > to) continue;
                float P(int i) => float.Parse(c[i], CultureInfo.InvariantCulture);
                if (!tr.TryGetValue(f, out var m)) tr[f] = m = new(StringComparer.OrdinalIgnoreCase);
                m[c[iA]] = (new Vector(P(iX), P(iX + 1), P(iX + 2)), new Rotator((int)P(iP), (int)P(iP + 1), (int)P(iP + 2)), c[iS]);
            }
        }
        var p = new M41Player(name);
        var ev = M41Events.Load(name);
        var anchors = new M41Anchors(p, ev);
        var stats = new Dictionary<string, (float l, int lf, int r, int rf, int n)>();
        bool verbose = Environment.GetEnvironmentVariable("M41_DIAG_V") == "1";
        var port = new Dictionary<int, Dictionary<string, (Vector, Rotator, string)>>();
        while (p.Step())
        {
            anchors.Track();
            var m = new Dictionary<string, (Vector, Rotator, string)>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in p.World.Actors)
                if (a != null && !a.bDeleteMe && a.ObjectName.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    m[a.ObjectName.Text] = (a.Location, a.Rotation, a.GetStateName().Text);
            port[p.Tick] = m;
        }
        foreach (var (f, m) in tr.OrderBy(k => k.Key))
        {
            int? sh = p.ShiftAt(f);
            if (sh == null || !port.TryGetValue(f + sh.Value, out var pm)) continue;
            foreach (var (a, o) in m)
            {
                if (!pm.TryGetValue(a, out var q)) continue;
                float e = (q.Item1 - o.l).Size();
                int re = Math.Max(Math.Abs(((q.Item2.Yaw - o.r.Yaw) % 65536 + 98304) % 65536 - 32768), Math.Max(Math.Abs(((q.Item2.Pitch - o.r.Pitch) % 65536 + 98304) % 65536 - 32768), Math.Abs(((q.Item2.Roll - o.r.Roll) % 65536 + 98304) % 65536 - 32768)));
                stats.TryGetValue(a, out var s);
                s.n++;
                if (e > s.l) { s.l = e; s.lf = f; }
                if (re > s.r) { s.r = re; s.rf = f; }
                stats[a] = s;
                if (verbose && (e > 0.5f || re > 16))
                    _o.WriteLine($"  {f}(+{sh}) {a}: orig {o.l} {o.r.Pitch},{o.r.Yaw},{o.r.Roll} {o.st} | port {q.Item1} {q.Item2.Pitch},{q.Item2.Yaw},{q.Item2.Roll} {q.Item3}");
            }
        }
        foreach (var (a, s) in stats.OrderBy(k => k.Key))
            if (s.l > 0.5f || s.r > 16) _o.WriteLine($"{a}: n={s.n} loc max {s.l:0.##} @{s.lf}, rot max {s.r} @{s.rf}");
        _o.WriteLine($"{stats.Count} actors compared");
    }
}

/// <summary>
/// Lev_Tut3b's Peeves gates (Mover14 "Pdoor2", Mover17 "Pdoor1": PostScale Z 2/3) drop all the way, as in the original
/// (tut3b_peeves: both at Z 504 from 1589). Before the M4.1 fix they stopped on the students beside them (brushes swept
/// their cylinder box) or under them (scaled planes), see docs/specs/hp1-tut3-sim.md §4h.
/// </summary>
public class M41PeevesGateTests
{
    readonly ITestOutputHelper _o;
    public M41PeevesGateTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void PeevesGatesCloseLikeTheOriginal()
    {
        Skip.IfNot(M41Script.Exists("tut3b_peeves"), "no tut3b_peeves recording (work/ref/hp1/traces/m4_1)");
        var p = new M41Player("tut3b_peeves");
        while (p.Step() && p.Tick < 1600) { }
        var m14 = p.World.FindActor("Mover14");
        var m17 = p.World.FindActor("Mover17");
        _o.WriteLine($"Mover14 {m14.Location} Mover17 {m17.Location}");
        Assert.Equal(504f, m14.Location.Z, 1);
        Assert.Equal(504f, m17.Location.Z, 1);
        // a student walked under the closing gate (original 1527..1600): not stuck at her start x 214.5
        Assert.True(p.World.FindActor("gen_fem_3").Location.X > 400f);
    }

    [Fact]
    public void ScaledCoordsTransformPlanesExactly()
    {
        // ToWorld of a brush with PostScale Z 2/3 at Z 896 (PrePivot (0,128,-308)): local z = -320 is world 888
        var c = CoordsOps.Translate(CoordsOps.Unit, new Vector(224, -4512, 896));
        c = CoordsOps.MulScale(c, new FScale { Scale = new Vector(1f, 1f, 2f / 3f) });
        c = CoordsOps.Translate(c, new Vector(0, -128, 308));
        var bottom = CoordsOps.TransformPlaneByOrtho(new Plane(0, 0, -1, 320), c);
        Assert.Equal(-1f, bottom.Z, 4);
        Assert.Equal(-888f, bottom.W, 2);
        var w = CoordsOps.TransformPointBy(new Vector(0, 0, -320), c);
        Assert.Equal(888f, w.Z, 2);
        // orthonormal coords: the original formula
        var r = CoordsOps.Translate(CoordsOps.Unit, new Vector(10, 20, 30));
        var pl = CoordsOps.TransformPlaneByOrtho(new Plane(1, 0, 0, 5), r);
        Assert.Equal(new Plane(1, 0, 0, 15), pl);
    }
}
