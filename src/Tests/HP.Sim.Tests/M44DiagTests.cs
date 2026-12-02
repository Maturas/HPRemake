using HP.Sim.Collision;
using HP.Game.HP1.HarryPotter;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Manual diagnostics for the M4.4 / M4.5 recordings (skipped unless HP_DIAG is set).</summary>
public class M44DiagTests
{
    readonly ITestOutputHelper _o;
    readonly Dictionary<string, string> _last = new();
    bool _bossDone;
    public M44DiagTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// HP_DIAG=&lt;recording&gt;:&lt;from&gt;:&lt;to&gt;:&lt;actor,actor..&gt; prints the actors' location/state per tick of the replay.
    /// </summary>
    [SkippableFact]
    public void DiagActors()
    {
        var spec = Environment.GetEnvironmentVariable("HP_DIAG");
        Skip.If(spec == null || spec.Split(':').Length < 4, "manual diagnostic (HP_DIAG=rec:from:to:actors)");
        var p = spec.Split(':');
        int from = int.Parse(p[1]), to = int.Parse(p[2]);
        var names = p[3].Split(',');
        var pl = new M41Player(p[0]);
        var anc = new M41Anchors(pl, M41Events.Load(p[0]));
        while (pl.Tick < to && pl.Step())
        {
            anc.Track();
            if (Environment.GetEnvironmentVariable("HP_DIAG_BOSS") == "1" && !_bossDone
                && pl.World.FindActor("BossEncounterTrigger0") is HP.Game.HP1.HPBase.BossEncounterTrigger bt && bt.bDisabled
                && pl.World.AllActors<HP.Game.HP1.HPBase.baseBoss>().FirstOrDefault() is HP.Game.HP1.HPBase.baseBoss boss)
            {
                _bossDone = true;
                pl.Harry.StartBossEncounter(boss, bt.bHarryShouldLockOntoBoss, bt.bReverseInput, bt.bKeepHarryFixed, bt.bCanCast,
                    bt.bFixedFaceDirection ? bt.Rotation.Vector() : Vector.Zero, bt.ForceSpellType, bt.bExtendedTargetting);
                _o.WriteLine($"{pl.Tick} diag: StartBossEncounter({boss})");
            }
            if (pl.Tick < from) continue;
            foreach (var n in names)
            {
                var a = pl.World.FindActor(n);
                if (a == null) { _o.WriteLine($"{pl.Tick} {n} none"); continue; }
                if (a is HP.Game.HP1.HPBase.CutScene cs)
                {
                    var line = string.Join(" | ", cs.Cast.Select((c, i) => (c, i)).Where(x => x.c.nCurAction != 0 || !string.IsNullOrEmpty(x.c.strWaitingFor)).Select(x => $"{x.i}:{x.c.nCurAction} {x.c.strWaitingFor}"));
                    if (line != _last.GetValueOrDefault(n)) _o.WriteLine($"{pl.Tick} {n} {a.GetStateName()} {line}");
                    _last[n] = line;
                    continue;
                }
                _o.WriteLine($"{pl.Tick} {n} {a.Location.X:R} {a.Location.Y:R} {a.Location.Z:R} yaw {a.Rotation.Yaw} {a.GetStateName()} {a.Physics} r {a.CollisionRadius} h {a.CollisionHeight} col {a.bCollideActors}/{a.bBlockActors}/{a.bBlockPlayers}" + (a.GetType().GetField("CutWalkDest")?.GetValue(a) is Actor d ? $" dest {d} {d.Location}" : "")
                    + string.Concat((Environment.GetEnvironmentVariable("HP_DIAG_FIELDS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(fn => $" {fn}={a.GetType().GetField(fn)?.GetValue(a)}")));
            }
        }
    }

    /// <summary>HP_DIAG=qmirror: Harry's floor traces on q_mirror's knock-back over the Mover4 edge (port ticks 850–862).</summary>
    [SkippableFact]
    public void DiagQMirrorFloor()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_DIAG") != "qmirror", "manual diagnostic (HP_DIAG=qmirror)");
        var pl = new M41Player("m4_5/q_mirror");
        var anc = new M41Anchors(pl, M41Events.Load("m4_5/q_mirror"));
        var mv = (Mover)pl.World.FindActor("Mover4");
        _o.WriteLine($"Mover4 loc {mv.Location} rot {mv.Rotation} prepivot {mv.PrePivot} state {mv.GetStateName()} main {((Brush)mv).MainScale.Scale} post {((Brush)mv).PostScale.Scale} harry CH {pl.Harry.CollisionHeight} R {pl.Harry.CollisionRadius} step {pl.Harry.MaxStepHeight}");
        {
            var C = mv.BrushToWorld().Value;
            var bm = mv.BrushModel;
            for (int k = 0; k < bm.Nodes.Length; k++)
            {
                var wp = CoordsOps.TransformPlaneByOrtho(bm.Nodes[k].Plane, C);
                if (wp.Z > 0.3f) _o.WriteLine($"node {k} world ({wp.X:0.#####},{wp.Y:0.#####},{wp.Z:0.#####},{wp.W:0.###}) z@(768,-3567) {(wp.W - wp.X * 768f - wp.Y * -3567f) / wp.Z:0.###} nv {bm.Nodes[k].NumVertices}");
            }
            float zmax = bm.Points.Max(q => q.Z), zmin = bm.Points.Min(q => q.Z);
            _o.WriteLine($"points z {zmin}..{zmax} (local), n {bm.Points.Length}");
            _o.WriteLine($"keys {mv.NumKeys} pos {string.Join(" ", mv.KeyPos.Take(mv.NumKeys))} rot {string.Join(" ", mv.KeyRot.Take(mv.NumKeys))} movetime {mv.MoveTime} bump {mv.BumpType} tag {mv.Tag} event {mv.Event}");
        }
        while (pl.Tick < 900 && pl.Step())
        {
            anc.Track();
            if (pl.Tick < 848) { if (pl.Tick % 50 == 0 || mv.Location.Z != -32f) _o.WriteLine($"{pl.Tick} Mover4 {mv.Location:R} {mv.GetStateName()} key {mv.KeyNum} Harry {pl.Harry.Location} base {pl.Harry.Base?.ObjectName}"); continue; }
            var h = pl.Harry;
            var ext = h.GetCylinderExtent();
            var down = new Vector(0f, 0f, -(h.MaxStepHeight + 2f));
            pl.World.SingleLineCheck(out var hit, h, h.Location + down, h.Location, TraceFlags.AllColliding, ext);
            pl.World.SingleLineCheck(out var hit2, h, h.Location + new Vector(0, 0, -60f), h.Location, TraceFlags.AllColliding, Vector.Zero);
            _o.WriteLine($"{pl.Tick} H {h.Location:R} base {h.Base?.ObjectName} phys {h.Physics} st {h.GetStateName()} vel {h.Velocity} | floor t {hit.Time:R} n {hit.Normal} {hit.Actor?.ObjectName} at {hit.Location} | line t {hit2.Time} {hit2.Actor?.ObjectName} at {hit2.Location} | Mover4 {mv.Location:R} {mv.Rotation}");
        }
    }

    /// <summary>HP_DIAG=findspot: the AdjustSpot steps of f2_exit's teleport onto Lev2_Fire2's gate Mover8.</summary>
    [SkippableFact]
    public void DiagFindSpotF2Exit()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_DIAG") != "findspot", "manual diagnostic (HP_DIAG=findspot)");
        var w = HP.Game.HP1.Hp1Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP1(), Tut1.Registry(), "Lev2_Fire2");
        var h = w.AllActors<Harry>().First();
        var m = w.FindActor("Mover8");
        _o.WriteLine($"Mover8 loc {m.Location} rot {m.Rotation} prepivot {m.PrePivot} main {((Brush)m).MainScale.Scale} {((Brush)m).MainScale.SheerRate} post {((Brush)m).PostScale.Scale} {((Brush)m).PostScale.SheerRate} harry ext {h.GetCylinderExtent()}");
        var ext = h.GetCylinderExtent();
        var loc = new Vector(-2731f, -1109f, 200f);
        for (int i = -1; i < 2; i += 2)
            for (int ax = 0; ax < 3; ax++)
            {
                var d = ax == 0 ? new Vector(loc.X + i * ext.X, loc.Y, loc.Z) : ax == 1 ? new Vector(loc.X, loc.Y + i * ext.Y, loc.Z) : new Vector(loc.X, loc.Y, loc.Z + i * ext.Z);
                float len = ax == 0 ? ext.X : ax == 1 ? ext.Y : ext.Z;
                w.SingleLineCheck(out var hit, null, d, loc, TraceFlags.Movers | TraceFlags.Level, Vector.Zero);
                _o.WriteLine($"i {i} ax {ax} from {loc:R} t {hit.Time:R} n {hit.Normal} actor {hit.Actor} at {hit.Location}");
                if (hit.Time < 1f) { float f = 1.05f - hit.Time; loc = loc + hit.Normal * (f * len); }
            }
        _o.WriteLine($"after: {loc}");
        var start = new Vector(-2731f, -1109f, 200f);
        var C = m.BrushToWorld().Value;
        _o.WriteLine($"coords O {C.Origin:R} X {C.XAxis:R} Y {C.YAxis:R} Z {C.ZAxis:R}");
        var bm = m.BrushModel;
        for (int k = 0; k < bm.Nodes.Length; k++)
        {
            var lp = bm.Nodes[k].Plane;
            var wp = CoordsOps.TransformPlaneByOrtho(lp, C);
            float dist = start.X * wp.X + start.Y * wp.Y + start.Z * wp.Z - wp.W;
            _o.WriteLine($"node {k} local ({lp.X:R},{lp.Y:R},{lp.Z:R},{lp.W:R}) world ({wp.X:0.#####},{wp.Y:0.#####},{wp.Z:0.#####},{wp.W:0.###}) dist {dist:0.###} nv {bm.Nodes[k].NumVertices} fl {bm.Nodes[k].NodeFlags}");
        }
        foreach (var pt in bm.Points) _o.WriteLine($"pt {pt:R}");
    }

    /// <summary>
    /// HP_DIAG=bones:&lt;recording&gt;: Actor.BonePos parity — every logged "@Bone:&lt;name&gt;" value of the recording's event
    /// log against the port's BonePos of the same actor on the same tick (max / mean error per actor and bone).
    /// </summary>
    [SkippableFact]
    public void DiagBonePos()
    {
        var spec = Environment.GetEnvironmentVariable("HP_DIAG");
        Skip.If(spec == null || !spec.StartsWith("bones:"), "manual diagnostic (HP_DIAG=bones:<recording>)");
        var rec = spec.Substring(6);
        var ev = M41Events.Load(rec);
        var want = ev.Rows.Where(r => r.Key.StartsWith("@Bone:")).GroupBy(r => r.Frame).ToDictionary(g => g.Key, g => g.ToList());
        // The original's pose per (frame, actor) from the trace CSV: bones are compared only on ticks where the port's
        // actor plays the same sequence at the same frame (RNG-driven animation choices otherwise differ).
        var pose = new Dictionary<(int, string), (string Seq, float Frame)>();
        var actorsWithBones = new HashSet<string>(ev.Rows.Where(r => r.Key.StartsWith("@Bone:")).Select(r => r.Actor), StringComparer.OrdinalIgnoreCase);
        using (var rd = new StreamReader(M41Script.PathOf(rec, ".csv")))
        {
            var head = TraceFile.SplitCsv(rd.ReadLine());
            int iF = head.IndexOf("frame"), iA = head.IndexOf("actor"), iS = head.IndexOf("AnimSequence"), iFr = head.IndexOf("AnimFrame");
            string line;
            while ((line = rd.ReadLine()) != null)
            {
                bool any = false;
                foreach (var n in actorsWithBones) if (line.Contains(n, StringComparison.Ordinal)) { any = true; break; }
                if (!any) continue;
                var c = TraceFile.SplitCsv(line);
                if (!actorsWithBones.Contains(c[iA])) continue;
                pose[(int.Parse(c[iF]), c[iA])] = (c[iS], float.Parse(c[iFr], System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        var pl = new M41Player(rec);
        var anc = new M41Anchors(pl, ev);
        var st = new Dictionary<string, (int n, double sum, float max, int maxF)>();
        while (pl.Step())
        {
            anc.Track();
            if (!want.TryGetValue(pl.Tick, out var rows)) continue;
            foreach (var r in rows)
            {
                var a = pl.World.FindActor(r.Actor);
                if (a == null) continue;
                if (!pose.TryGetValue((pl.Tick, r.Actor), out var op) || !a.AnimSequence.Text.Equals(op.Seq, StringComparison.OrdinalIgnoreCase) || Math.Abs(a.AnimFrame - op.Frame) > 0.002f) continue;
                var v = r.Value.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var o = new Vector(v[0], v[1], v[2]);
                var bp = a.BonePos(r.Key.Substring(6));
                float e = (bp - o).Size();
                var k = r.Actor + "." + r.Key.Substring(6);
                st.TryGetValue(k, out var s);
                s.n++; s.sum += e;
                if (e > s.max) { s.max = e; s.maxF = pl.Tick; }
                st[k] = s;
            }
        }
        foreach (var (k, s) in st.OrderBy(x => x.Key)) _o.WriteLine($"{k}: {s.n} ticks, mean {s.sum / s.n:0.###} max {s.max:0.###} @{s.maxF}");
    }
}
