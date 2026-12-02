using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Meshes;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using MVec3 = Unreal.Formats.Meshes.Vec3;

namespace HP.Sim.Tests;

/// <summary>FB1126 T24 (hp3crates) manual probe (HP_PROBE=1): HProps.CratesFalling 'Tumble' end pose under key-convention
/// hypotheses, in world space next to the BlockingVolumes near FallBox1.</summary>
public class Hp3CratesProbe
{
    readonly ITestOutputHelper _o;
    public Hp3CratesProbe(ITestOutputHelper o) { _o = o; }

    static MVec3 RotUnreal(int pitch, int yaw, int roll, MVec3 v)
    {
        double k = Math.PI / 32768.0;
        double sp = Math.Sin(pitch * k), cp = Math.Cos(pitch * k), sy = Math.Sin(yaw * k), cy = Math.Cos(yaw * k), sr = Math.Sin(roll * k), cr = Math.Cos(roll * k);
        var X = (cp * cy, cp * sy, sp);
        var Y = (sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp);
        var Z = (-(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp);
        return new MVec3((float)(v.X * X.Item1 + v.Y * Y.Item1 + v.Z * Z.Item1), (float)(v.X * X.Item2 + v.Y * Y.Item2 + v.Z * Z.Item2), (float)(v.X * X.Item3 + v.Y * Y.Item3 + v.Z * Z.Item3));
    }

    [SkippableFact]
    public void CratesTumbleProbe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get("HProps");
        var mesh = Ue2SkeletalMeshReader.Read(pkg, pkg.FindExport("CratesFalling", "SkeletalMesh"), out _);
        var anim = Ue2MeshAnimationReader.Read(pkg, pkg.FindExport("CratesFalling", "MeshAnimation"));
        var ev = new PoseEvaluator(mesh, anim);
        int seq = anim.AnimSeqs.FindIndex(s => s.Name == "Tumble");
        var mv = anim.Moves[seq];
        var sb = new System.Text.StringBuilder();

        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out _);
        var box = w.AllActors<Actor>("FallBox1").Single();
        sb.AppendLine($"box loc {box.Location} rot {box.Rotation} ds {box.DrawScale} ds3 {box.DrawScale3D} prepivot {box.PrePivot} colH {box.CollisionHeight} colR {box.CollisionRadius}");
        foreach (var a in w.Actors)
        {
            if (a is not Brush b || a.BrushModel == null || (a.Location - box.Location).Size() > 700f || !(a.bBlockActors || a.bBlockPlayers)) continue;
            if (a.GetType().Name is "LevelInfo") continue;
            var cn0 = a.BrushToWorld(); if (cn0 == null) continue; var c = cn0.Value;
            var pts = a.BrushModel.Points.Select(p => HP.Sim.CoordsOps.TransformPointBy(p, c)).ToList();
            if (pts.Count == 0) continue;
            sb.AppendLine($"   brush rot {a.Rotation} loc {a.Location} prepivot {a.PrePivot} main {b.MainScale.Scale} post {b.PostScale.Scale} local pts {string.Join(" ", a.BrushModel.Points.Distinct().Take(12))}");
            sb.AppendLine($"vol {a.GetType().Name} {a.ObjectName} coll {a.bCollideActors} block {a.bBlockActors}/{a.bBlockPlayers}: x {pts.Min(p => p.X):0}..{pts.Max(p => p.X):0} y {pts.Min(p => p.Y):0}..{pts.Max(p => p.Y):0} z {pts.Min(p => p.Z):0}..{pts.Max(p => p.Z):0}");
        }

        sb.AppendLine("heightmap of the blocking volumes only (rows y 300..-240, cols x -720..-280 step 20): top z, '.' none");
        var vols = w.Actors.Where(a => a is BlockingVolume && a.BrushModel != null && (a.Location - box.Location).Size() < 700f).ToList();
        for (float y = 300; y >= -240; y -= 20)
        {
            var row = new System.Text.StringBuilder($"y{y,5}:");
            for (float x = -720; x <= -280; x += 20)
            {
                float top = float.NaN;
                foreach (var v in vols)
                {
                    var r = new HP.Sim.Collision.CheckResult { Time = 1f };
                    var cn = v.BrushToWorld(); if (cn == null) continue;
                    if (!v.BrushModel.LineCheck(ref r, v, new Vector(x, y, -300), new Vector(x, y, 400), Vector.Zero, 0, cn.Value) && (float.IsNaN(top) || r.Location.Z > top)) top = r.Location.Z;
                }
                row.Append(float.IsNaN(top) ? "    ." : $" {top,4:0}");
            }
            sb.AppendLine(row.ToString());
        }
        // crate boxes in bone space
        var boneBox = new (MVec3 Min, MVec3 Max)[mesh.RefSkeleton.Length];
        for (int b = 0; b < mesh.BoneWeightIdx.Length; b++)
        {
            var bi = mesh.BoneWeightIdx[b];
            if (bi.Number == 0) continue;
            var lp = Enumerable.Range(bi.WeightIndex, bi.Number).Select(k => mesh.LocalPoints[k]).ToList();
            boneBox[b] = (new MVec3(lp.Min(p => p.X), lp.Min(p => p.Y), lp.Min(p => p.Z)), new MVec3(lp.Max(p => p.X), lp.Max(p => p.Y), lp.Max(p => p.Z)));
            sb.AppendLine($"bone {b} {mesh.RefSkeleton[b].Name}: local box {boneBox[b].Min}..{boneBox[b].Max} n {bi.Number}");
        }
        for (int b = 0; b < mv.AnimTracks.Length; b++)
        {
            var t = mv.AnimTracks[b];
            sb.AppendLine($"track {b}: n {t.KeyTime.Length} key0 q{t.KeyQuat[0]} p{t.KeyPos[0]} ref q{mesh.RefSkeleton[b].Orientation} p{mesh.RefSkeleton[b].Position}; last t {t.KeyTime[^1] * anim.AnimSeqs[seq].Rate:0.##} q{t.KeyQuat[^1]} p{t.KeyPos[^1]}");
            float maxJump = 0; int at = 0;
            for (int k = 1; k < t.KeyQuat.Length; k++) { float d = 1 - Math.Abs(Quat.Dot(t.KeyQuat[k], t.KeyQuat[k - 1])); if (d > maxJump) { maxJump = d; at = k; } }
            sb.AppendLine($"   largest quat step 1-|dot| {maxJump:0.0000} at key {at} (t {t.KeyTime[at] * anim.AnimSeqs[seq].Rate:0.#})");
        }

        {
            var inf0 = mesh.InfluencesPerPoint();
            for (int b = 1; b < mesh.RefSkeleton.Length; b++)
            {
                var mine = Enumerable.Range(0, mesh.Points.Length).Where(i => inf0[i] != null && inf0[i].Count > 0 && inf0[i].OrderByDescending(f => f.Weight).First().Bone == b).Select(i => mesh.Points[i]).ToList();
                sb.AppendLine($"bind Points bone {b}: x {mine.Min(p => p.X):0.0}..{mine.Max(p => p.X):0.0} y {mine.Min(p => p.Y):0.0}..{mine.Max(p => p.Y):0.0} z {mine.Min(p => p.Z):0.0}..{mine.Max(p => p.Z):0.0}");
            }
        }
        var rest = mesh.RefSkeleton[0].Orientation;
        // hypotheses: (root rule, child rule)
        var hyps = new (string Name, Func<int, Quat, Quat> Real)[]
        {
            ("current: root conj(R)conj(R)q, child conj(q)", (b, q) => b == 0 ? rest.Conjugate * rest.Conjugate * q : q.Conjugate),
            ("all conj", (b, q) => q.Conjugate),
            ("root conj(R)conj(R)q, child q", (b, q) => b == 0 ? rest.Conjugate * rest.Conjugate * q : q),
            ("root q, child conj(q)", (b, q) => b == 0 ? q : q.Conjugate),
            ("all q", (b, q) => q),
        };
        float tEnd = (float)(anim.AnimSeqs[seq].NumFrames - 1) / anim.AnimSeqs[seq].NumFrames * mv.TrackTime;
        foreach (var frac in new[] { 0f, tEnd })
            foreach (var h in hyps)
            {
                var local = new BoneTransform[mesh.RefSkeleton.Length];
                for (int b = 0; b < local.Length; b++)
                {
                    SkeletalPose.SampleTrack(mv.AnimTracks[b], mv.TrackTime, frac, out var q, out var p);
                    local[b] = new BoneTransform(h.Real(b, q), p);
                }
                var g = SkeletalPose.ToGlobal(mesh, local);
                var gb = SkeletalPose.BindGlobal(mesh);
                var pts = SkeletalPose.Skin(mesh, g);
                var inf = mesh.InfluencesPerPoint();
                sb.AppendLine($"t {frac:0.000} {h.Name}");
                for (int b = 1; b < g.Length; b++)
                {
                    var mine = Enumerable.Range(0, pts.Length).Where(i => inf[i] != null && inf[i].Count > 0 && inf[i].OrderByDescending(f => f.Weight).First().Bone == b).ToList();
                    var world = mine.Select(i => ToWorld(mesh, box, pts[i])).ToList();
                    // crate rotation relative to its bind (Points are axis-aligned in raw space): G_t · G_bind⁻¹
                    var rel = g[b].Rotation * gb[b].Rotation.Conjugate;
                    var o = ToWorld(mesh, box, new MVec3(0, 0, 0));
                    var axes = new[] { new MVec3(1, 0, 0), new MVec3(0, 1, 0), new MVec3(0, 0, 1) }.Select(ax => ToWorld(mesh, box, rel.Rotate(ax)) - o).ToList();
                    string vert = string.Join(" ", axes.Select(a => $"{a.Z:0.00}"));
                    var cen = new MVec3(world.Average(p => p.X), world.Average(p => p.Y), world.Average(p => p.Z));
                    sb.AppendLine($"   {mesh.RefSkeleton[b].Name}: centre {cen.X:0},{cen.Y:0},{cen.Z:0} x {world.Min(p => p.X):0}..{world.Max(p => p.X):0} y {world.Min(p => p.Y):0}..{world.Max(p => p.Y):0} z {world.Min(p => p.Z):0}..{world.Max(p => p.Z):0} crate-axes world-z {vert}");
                }
            }
        // trajectory under the current rule, every 5 frames
        {
            var gb = SkeletalPose.BindGlobal(mesh);
            var inf = mesh.InfluencesPerPoint();
            float rate = anim.AnimSeqs[seq].Rate;
            for (int f = 0; f <= anim.AnimSeqs[seq].NumFrames - 1; f += 5)
            {
                var local = ev.SampleLocal(seq, f / rate);
                var g = SkeletalPose.ToGlobal(mesh, local);
                var pts = SkeletalPose.Skin(mesh, g);
                var line = new System.Text.StringBuilder($"frame {f}:");
                for (int b = 1; b < g.Length; b++)
                {
                    var world = Enumerable.Range(0, pts.Length).Where(i => inf[i].OrderByDescending(x => x.Weight).First().Bone == b).Select(i => ToWorld(mesh, box, pts[i])).ToList();
                    var rel = g[b].Rotation * gb[b].Rotation.Conjugate;
                    var o = ToWorld(mesh, box, new MVec3(0, 0, 0));
                    var up = ToWorld(mesh, box, rel.Conjugate.Rotate(new MVec3(0, -1, 0)));
                    line.Append($"  {mesh.RefSkeleton[b].Name} c {world.Average(p => p.X):0},{world.Average(p => p.Y):0},{world.Average(p => p.Z):0} zmin {world.Min(p => p.Z):0}");
                }
                sb.AppendLine(line.ToString());
            }
        }
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string V(MVec3 v) => string.Format(inv, "[{0},{1},{2}]", v.X, v.Y, v.Z);
            string Q(Quat q) => string.Format(inv, "[{0},{1},{2},{3}]", q.X, q.Y, q.Z, q.W);
            var js = new System.Text.StringBuilder("{");
            js.Append("\"points\":[" + string.Join(",", mesh.Points.Select(V)) + "],");
            var infl = mesh.InfluencesPerPoint();
            js.Append("\"pbone\":[" + string.Join(",", infl.Select(l => l.OrderByDescending(x => x.Weight).First().Bone)) + "],");
            js.Append("\"ref\":[" + string.Join(",", mesh.RefSkeleton.Select(b => "{\"q\":" + Q(b.Orientation) + ",\"p\":" + V(b.Position) + ",\"parent\":" + b.ParentIndex + "}")) + "],");
            js.Append("\"tracks\":[" + string.Join(",", mv.AnimTracks.Select(t => "{\"q\":[" + string.Join(",", t.KeyQuat.Select(Q)) + "],\"p\":[" + string.Join(",", t.KeyPos.Select(V)) + "],\"t\":[" + string.Join(",", t.KeyTime.Select(x => (x * anim.AnimSeqs[seq].Rate).ToString(inv))) + "]}")) + "],");
            js.Append(string.Format(inv, "\"box\":{{\"loc\":[{0},{1},{2}],\"yaw\":{3}}}", box.Location.X, box.Location.Y, box.Location.Z, box.Rotation.Yaw));
            js.Append("}");
            Directory.CreateDirectory(TestData.Work("hp3crates"));
            File.WriteAllText(Path.Combine(TestData.Work("hp3crates"), "crates.json"), js.ToString());
        }
        var dir = TestData.Work("hp3crates");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "crates_probe.txt"), sb.ToString());
        _o.WriteLine(sb.ToString());
    }

    static int RollSign => Environment.GetEnvironmentVariable("PROBE_ROLLSIGN") == "-1" ? -1 : 1;

    /// <summary>Raw UE2 mesh space â†’ world as the Unity presenter draws it: (p â’ Origin)Â·ScaleÂ·DrawScale, RotOrigin, actor
    /// rotation, + Location â’ (0,0,100) (the observed root offset, see the T24 Unity log).</summary>
    static MVec3 ToWorld(SkeletalMesh m, Actor a, MVec3 p)
    {
        var d = p - m.Origin;
        d = new MVec3(d.X * m.Scale.X * a.DrawScale, d.Y * m.Scale.Y * a.DrawScale, d.Z * m.Scale.Z * a.DrawScale);
        d = RotUnreal(m.RotOrigin.Pitch, m.RotOrigin.Yaw, RollSign * m.RotOrigin.Roll, d);
        d = RotUnreal(a.Rotation.Pitch, a.Rotation.Yaw, a.Rotation.Roll, d);
        return new MVec3(d.X + a.Location.X, d.Y + a.Location.Y, d.Z + a.Location.Z - 100f);
    }
}
