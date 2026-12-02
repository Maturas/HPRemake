using System.Text;
using System.Text.Json;
using Unreal.Formats.Core;
using Unreal.Formats.Meshes;
using Unreal.Formats.Meshes.Gltf;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>
/// Golden tests for SkeletalMesh / Animation / LodMesh (docs/analysis/HP1.md §3.1,
/// work/hp1/meshes/FORMAT_SkeletalMesh.txt, reference tools/hp1/skelmesh.py).
/// </summary>
public class MeshTests
{
    readonly ITestOutputHelper _out;
    public MeshTests(ITestOutputHelper output) { _out = output; }

    static (Package Pkg, SkeletalMesh Mesh, Animation Anim) LoadHarry(GameData game)
    {
        var pkg = game.Packages.Get("HarryPotter");
        var e = pkg.FindExport("skharryMesh", "SkeletalMesh");
        Assert.NotNull(e);
        var mesh = MeshReader.ReadSkeletal(pkg, e);
        var anim = MeshAssets.FindAnimation(game.Packages, pkg, mesh, out var how, out var path);
        Assert.Equal(AnimationLink.DefaultAnimation, how);
        Assert.Equal("HarryPotter.skharryAnims", path);
        return (pkg, mesh, anim);
    }

    /// <summary>Full pass over every package: 381 SkeletalMesh + 381 Animation + 4 LodMesh, 0 leftover, bind ≤ 0.02, 72 notifies.</summary>
    [SkippableFact]
    public void HP1_every_mesh_and_animation_parses_exactly()
    {
        var game = TestData.RequireHP1();
        var counts = new Dictionary<string, int>();
        var notifies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int seqs = 0, frames = 0, maxRawInfluences = 0;
        float worstBind = 0, worstComponent = 0, worstInfluence = 0;
        int maxDistinct = 0;
        string worstName = null;
        foreach (var name in game.Packages.PackageNames)
        {
            var p = game.Packages.Get(name);
            foreach (var e in MeshAssets.MeshAndAnimationExports(p))
            {
                counts[e.ClassName] = counts.GetValueOrDefault(e.ClassName) + 1;
                if (e.ClassName == "Animation")
                {
                    var a = Animation.Read(p, e);
                    Assert.Equal(0, a.LeftoverBytes);
                    Assert.True(a.PoolsExactlyUsed, $"{p.Name}.{e.Name} pools");
                    Assert.Equal(a.AnimSeqs.Count, a.Moves.Length);
                    for (int s = 0; s < a.AnimSeqs.Count; s++)
                    {
                        var sq = a.AnimSeqs[s];
                        seqs++;
                        frames += sq.NumFrames;
                        Assert.Equal(30f, sq.Rate);
                        Assert.Equal(sq.NumFrames / 30f, a.Moves[s].TrackTime, 3);
                        foreach (var n in sq.Notifys)
                        {
                            Assert.InRange(n.Time, 0f, 1f);
                            notifies[n.Function] = notifies.GetValueOrDefault(n.Function) + 1;
                        }
                        foreach (var t in a.Moves[s].AnimTracks)
                        {
                            Assert.Equal(t.KeyQuat.Length, t.NumKeys);
                            Assert.True(t.KeyPos.Length == 1 || t.KeyPos.Length == t.NumKeys);
                            Assert.Equal(1f / 30f, t.TimeScale, 5);
                            // FORMAT §3.2: delta sum of every multi-key track == NumFrames-1
                            if (t.NumKeys > 1) Assert.Equal(sq.NumFrames - 1, t.KeyTimeDeltas.Skip(1).Sum(b => b));
                        }
                    }
                }
                else
                {
                    var m = MeshReader.Read(p, e);
                    Assert.Equal(0, m.LeftoverBytes);
                    if (m is SkeletalMesh sk)
                    {
                        Assert.Empty(sk.ExtWedges);
                        Assert.Equal(sk.RefSkeleton.Length, sk.BoneWeightIdx.Length);
                        Assert.Equal(sk.BoneWeights.Length, sk.LocalPoints.Length);
                        float err = SkeletalPose.BindPoseError(sk, out int wp);
                        float comp = ComponentError(sk);
                        if (err > worstBind) { worstBind = err; worstName = $"{p.Name}.{sk.Name}"; }
                        worstComponent = Math.Max(worstComponent, comp);
                        Assert.True(err <= 0.02f, $"{p.Name}.{sk.Name} bind error {err}");
                        // Linear-blend skinning in glTF uses ONE bind position per vertex; it equals the engine's per-influence
                        // LocalPoints form only if every G_b·LocalPoints[k] == Points[p]. Measure that.
                        var bg = SkeletalPose.BindGlobal(sk);
                        for (int b = 0; b < sk.BoneWeightIdx.Length; b++)
                            for (int k = sk.BoneWeightIdx[b].WeightIndex; k < sk.BoneWeightIdx[b].WeightIndex + sk.BoneWeightIdx[b].Number; k++)
                                if (sk.BoneWeightIdx.Length > 1 && sk.BoneWeights[k].BoneWeight > 0)
                                    worstInfluence = Math.Max(worstInfluence, (bg[b].TransformPoint(sk.LocalPoints[k]) - sk.Points[sk.BoneWeights[k].PointIndex]).Length);
                        foreach (var l in sk.InfluencesPerPoint()) maxDistinct = Math.Max(maxDistinct, l.Select(x => x.Bone).Distinct().Count());
                        var raw = new int[sk.Points.Length];
                        foreach (var w in sk.BoneWeights) raw[w.PointIndex]++;
                        maxRawInfluences = Math.Max(maxRawInfluences, raw.Max());
                    }
                }
            }
        }
        _out.WriteLine($"worst bind {worstBind} at {worstName}; per-component {worstComponent}; raw influences max {maxRawInfluences}, distinct bones max {maxDistinct}; per-influence bind mismatch max {worstInfluence}");
        Assert.Equal(381, counts["SkeletalMesh"]);
        Assert.Equal(381, counts["Animation"]);
        Assert.Equal(4, counts["LodMesh"]);
        Assert.False(counts.ContainsKey("Mesh"));
        Assert.Equal(1188, seqs);
        Assert.Equal(43419, frames);
        Assert.Equal(72, notifies.Values.Sum());
        Assert.Equal(56, notifies["PlayFootStep"]);
        Assert.Equal(5, notifies["AttackDamage"]);
        Assert.Equal(5, notifies["AttackRearFinish"]);
        Assert.Equal(3, notifies["Cast"]); // 'Cast' ×2 + 'cast' ×1 (FName compare ignores case)
        Assert.Equal(2, notifies["SoundBark"]);
        Assert.Equal(1, notifies["SoundGrowl"]);
        // Reference: skHagridNorbertMesh is the worst mesh; 0.0195 Euclidean = 0.0162 per component (FORMAT §6 quotes 0.016).
        Assert.InRange(worstBind, 0.015f, 0.02f);
        Assert.Equal("HPModels.skHagridNorbertMesh", worstName);
        Assert.InRange(worstComponent, 0.0160f, 0.0165f);
        Assert.Equal(14, maxRawInfluences); // FORMAT §2.4 "max 14"
    }

    static float ComponentError(SkeletalMesh m)
    {
        var p = SkeletalPose.Skin(m, SkeletalPose.BindGlobal(m));
        float max = 0;
        for (int i = 0; i < p.Length; i++)
            for (int c = 0; c < 3; c++) max = Math.Max(max, Math.Abs(p[i][c] - m.Points[i][c]));
        return max;
    }

    [SkippableFact]
    public void HP1_Harry_matches_reference()
    {
        var game = TestData.RequireHP1();
        var (_, mesh, anim) = LoadHarry(game);
        Assert.Equal(0, mesh.LeftoverBytes);
        Assert.Equal(92, mesh.RefSkeleton.Length);
        Assert.Equal(509, mesh.Points.Length);
        Assert.Equal(988, mesh.Faces.Length);
        Assert.Equal(738, mesh.Wedges.Length);
        Assert.Equal(732, mesh.BoneWeights.Length);
        Assert.Equal(13, mesh.SkeletalDepth);
        Assert.Equal(new Vec3(0, 0, 40), mesh.Origin);
        Assert.Equal(new Vec3(1, 1, 1), mesh.Scale);
        // The skins are exports of HarryPotter.u itself (group Skins), so the full path includes the package.
        Assert.Equal(new[] { "HarryPotter.Skins.skharryTex0", "HarryPotter.Skins.skharryTex1", "HarryPotter.Skins.skharryTex2", "HarryPotter.Skins.skharryTex3", null }, mesh.Textures);
        Assert.Equal(0x100u, mesh.Materials[1].PolyFlags);
        Assert.Equal(48, mesh.WeaponBoneIndex);
        Assert.Equal("RightHand", mesh.RefSkeleton[48].Name);
        Assert.Equal("Harry", mesh.RefSkeleton[0].Name);
        Assert.Equal(0, mesh.RefSkeleton[0].ParentIndex);
        Assert.Equal(91, mesh.RefSkeleton[0].NumChildren);
        Assert.Equal(40.207f, mesh.RefSkeleton[0].Position.Z, 3);
        Assert.InRange(SkeletalPose.BindPoseError(mesh), 0f, 0.002f);
        // UPrimitive BoundingBox == exact bbox of Points (FORMAT §2.1)
        Assert.Equal(mesh.BoundingBox.Min.Z, mesh.Points.Min(p => p.Z), 4);
        Assert.Equal(mesh.BoundingBox.Max.Y, mesh.Points.Max(p => p.Y), 4);

        Assert.Equal(0, anim.LeftoverBytes);
        Assert.Equal(92, anim.RefBones.Length);
        Assert.Equal(59, anim.AnimSeqs.Count);
        Assert.All(anim.AnimSeqs, s => Assert.Equal(30f, s.Rate));
        Assert.Equal((80937, 17551, 80937), (anim.QuatPoolCount, anim.PosPoolCount, anim.TimePoolCount));
        var cast = anim.Sequence("Cast");
        Assert.NotNull(cast);
        var n = Assert.Single(cast.Notifys);
        Assert.Equal("Cast", n.Function);
        Assert.Equal(0.1f, n.Time, 5);
        var run = anim.Sequence("run");
        Assert.Contains(run.Notifys, x => x.Function == "PlayFootStep" && Math.Abs(x.Time - 0.5f) < 1e-5);
        var ev = new PoseEvaluator(mesh, anim);
        Assert.Empty(ev.UnmatchedBones);
        Assert.Equal(0, ev.RootChainLength(0));
    }

    /// <summary>Key codec (FAnimVec::Quat !0x119dd0, FAnimVec::Vector !0x103c20) on Harry 'throw' (FORMAT §3, §3.1).</summary>
    [SkippableFact]
    public void HP1_Harry_throw_keys_decode()
    {
        var game = TestData.RequireHP1();
        var (_, _, anim) = LoadHarry(game);
        int si = anim.SequenceIndex("throw");
        Assert.Equal(0, si);
        var seq = anim.AnimSeqs[si];
        Assert.Equal("Waiting", seq.Group);
        Assert.Equal(22, seq.NumFrames);
        var mv = anim.Moves[si];
        Assert.Equal(22f / 30f, mv.TrackTime, 4);
        var t0 = mv.AnimTracks[0];
        Assert.Equal((19, 19, 19), (t0.KeyQuat.Length, t0.KeyPos.Length, t0.NumKeys));
        Assert.Equal(39.891f, t0.PosScale, 3);
        Assert.Equal(1f / 30f, t0.TimeScale, 6);
        Assert.Equal(new short[] { 0, 0, 0 }, t0.RawQuat.Take(3));
        Assert.Equal(Quat.Identity.W, t0.KeyQuat[0].W);
        Assert.Equal(new short[] { 0, 0, 32767 }, t0.RawPos.Take(3));
        Assert.Equal(39.891f, t0.KeyPos[0].Z, 3);
        Assert.Equal(21f / 30f, t0.KeyTime[^1], 5);
        // decode formula with an arbitrary value
        var q = Animation.DecodeQuat(16384, -8000, 1000);
        Assert.Equal(Math.Sin(16384 * Math.PI / 2 / 32767), q.X, 5);
        Assert.Equal(1.0, q.LengthSquared, 4);
    }

    /// <summary>ApplyAnim sampling rule (Engine.dll!0x11b710): exact at keys, slerp/lerp between, wrap to key 0 at TrackTime.</summary>
    [SkippableFact]
    public void HP1_track_sampling_follows_engine_rule()
    {
        var game = TestData.RequireHP1();
        var (_, mesh, anim) = LoadHarry(game);
        int si = anim.SequenceIndex("run");
        var mv = anim.Moves[si];
        var t = mv.AnimTracks.First(x => x.NumKeys >= 3 && x.KeyPos.Length == x.NumKeys);
        for (int k = 0; k < t.NumKeys; k++)
        {
            SkeletalPose.SampleTrack(t, mv.TrackTime, t.KeyTime[k], out var q, out var p);
            Assert.Equal(t.KeyQuat[k], q);
            Assert.Equal(t.KeyPos[k], p);
        }
        float mid = (t.KeyTime[0] + t.KeyTime[1]) / 2;
        SkeletalPose.SampleTrack(t, mv.TrackTime, mid, out var qm, out var pm);
        var expectP = (t.KeyPos[0] + t.KeyPos[1]) * 0.5f;
        Assert.True((pm - expectP).Length < 1e-4f);
        // independent double-precision slerp at alpha 0.5
        var e = DSlerpHalf(t.KeyQuat[0], t.KeyQuat[1]);
        Assert.True(Math.Abs(Math.Abs(Quat.Dot(qm, e)) - 1) < 1e-5, $"slerp {qm} vs {e}");
        // loop wrap: at TrackTime the engine is back at key 0; halfway between the last key and TrackTime it blends.
        SkeletalPose.SampleTrack(t, mv.TrackTime, mv.TrackTime, out var qe, out var pe);
        Assert.True(Math.Abs(Math.Abs(Quat.Dot(qe, t.KeyQuat[0])) - 1) < 1e-5);
        Assert.True((pe - t.KeyPos[0]).Length < 1e-3f);
        float tw = (t.KeyTime[^1] + mv.TrackTime) / 2;
        SkeletalPose.SampleTrack(t, mv.TrackTime, tw, out _, out var pw);
        Assert.True((pw - (t.KeyPos[^1] + t.KeyPos[0]) * 0.5f).Length < 1e-3f);
        // a whole pose at a key time is rigid: bone lengths of non-translated bones equal the bind pose
        var ev = new PoseEvaluator(mesh, anim);
        var g = ev.SampleGlobal(si, mv.TrackTime * 0.3f);
        var bind = SkeletalPose.BindGlobal(mesh);
        int head = mesh.BoneIndex("Harry Head"), neck = mesh.BoneIndex("Harry Neck");
        Assert.Equal((bind[head].Translation - bind[neck].Translation).Length, (g[head].Translation - g[neck].Translation).Length, 3);
    }

    static Quat DSlerpHalf(Quat a, Quat b)
    {
        double d = (double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z + (double)a.W * b.W;
        double sgn = d < 0 ? -1 : 1;
        double om = Math.Acos(Math.Min(1, Math.Abs(d)));
        if (om < 1e-9) return a;
        double k = Math.Sin(om / 2) / Math.Sin(om);
        return new Quat((float)(k * (a.X + sgn * b.X)), (float)(k * (a.Y + sgn * b.Y)), (float)(k * (a.Z + sgn * b.Z)), (float)(k * (a.W + sgn * b.W)));
    }

    /// <summary>
    /// Orientation: in glTF space Harry stands on +Y, faces +Z, his left hand is at +X (glTF model convention), and the
    /// stored triangle order written as (w0,w2,w1) faces outward.
    /// </summary>
    [SkippableFact]
    public void HP1_Harry_orientation_in_gltf_space()
    {
        var game = TestData.RequireHP1();
        var (_, mesh, anim) = LoadHarry(game);
        var g = SkeletalPose.BindGlobal(mesh);
        Vec3 B(string name) => MeshSpace.SkeletalRawToGltf(g[mesh.BoneIndex(name)].Translation);
        var head = B("Harry Head");
        var pelvis = B("Harry Pelvis");
        var lFoot = B("Harry L Foot");
        var lToe = B("Harry L Toe0");
        var lHand = B("Harry L Hand");
        var rHand = B("Harry R Hand");
        _out.WriteLine($"head {head} pelvis {pelvis} Lfoot {lFoot} Ltoe {lToe} Lhand {lHand} Rhand {rHand}");
        Assert.True(head.Y > pelvis.Y && pelvis.Y > lFoot.Y, "up = +Y");
        Assert.InRange(lFoot.Y, -1f, 12f);
        Assert.True(head.Y > 60f && head.Y < mesh.BoundingBox.Max.Z);
        Assert.True(lToe.Z > lFoot.Z, "toes point forward (+Z)");
        Assert.True(lHand.X > 10f && rHand.X < -10f, "left hand at +X");
        // In a posed frame ('run'), the feet still are below the head.
        var ev = new PoseEvaluator(mesh, anim);
        var pg = ev.SampleGlobal(anim.SequenceIndex("run"), 0.2f);
        foreach (var bn in new[] { "Harry", "Harry Pelvis", "Harry Head", "Harry L Foot", "Harry R Foot", "Harry L Hand" })
            _out.WriteLine($"run@0.2 {bn}: {MeshSpace.SkeletalRawToGltf(pg[mesh.BoneIndex(bn)].Translation)}");
        Vec3 P(string bn) => MeshSpace.SkeletalRawToGltf(pg[mesh.BoneIndex(bn)].Translation);
        // run @0.2 s: head above both feet, leaning forward (+Z); left leg back while the left arm swings forward,
        // right leg forward — a contralateral gait, so +Z really is the running direction.
        Assert.True(P("Harry Head").Y > Math.Max(P("Harry L Foot").Y, P("Harry R Foot").Y) + 35);
        Assert.True(P("Harry Head").Z > P("Harry Pelvis").Z + 5);
        Assert.True(P("Harry L Foot").Z < -10 && P("Harry R Foot").Z > 10 && P("Harry L Hand").Z > 10);
        // Winding: with (w0,w2,w1), most face normals point away from the mesh centre.
        var pts = mesh.Points.Select(MeshSpace.SkeletalRawToGltf).ToArray();
        var c = new Vec3(pts.Average(p => p.X), pts.Average(p => p.Y), pts.Average(p => p.Z));
        int outward = 0;
        foreach (var f in mesh.Faces)
        {
            var a = pts[mesh.Wedges[f.W0].VertexIndex];
            var b = pts[mesh.Wedges[f.W2].VertexIndex];
            var d = pts[mesh.Wedges[f.W1].VertexIndex];
            var n = Vec3.Cross(b - a, d - a);
            if (Vec3.Dot(n, (a + b + d) * (1f / 3f) - c) > 0) outward++;
        }
        Assert.True(outward > mesh.Faces.Length * 0.65, $"outward {outward}/{mesh.Faces.Length}");
    }

    [SkippableFact]
    public void HP1_Harry_glb_is_structurally_valid_and_matches_pose()
    {
        var game = TestData.RequireHP1();
        var (_, mesh, anim) = LoadHarry(game);
        var stats = new GltfExportStats();
        var glb = GltfExporter.ExportSkeletal(mesh, anim, new GltfExportOptions { UnitScale = 1f }, stats);
        using var doc = GlbValidator.Validate(glb, out var bin);
        var root = doc.RootElement;
        Assert.Equal(59, root.GetProperty("animations").GetArrayLength());
        Assert.Equal(92, root.GetProperty("skins")[0].GetProperty("joints").GetArrayLength());
        Assert.Equal(738, stats.Vertices);
        Assert.Equal(988, stats.Triangles);
        Assert.Equal(0, stats.UnweightedPoints);
        int distinct = mesh.InfluencesPerPoint().Max(l => l.Select(x => x.Bone).Distinct().Count());
        Assert.Equal(distinct, stats.MaxInfluences);
        Assert.Equal((distinct + 3) / 4, stats.InfluenceSets);
        var castAnim = root.GetProperty("animations").EnumerateArray().First(a => a.GetProperty("name").GetString() == "Cast");
        var nf = castAnim.GetProperty("extras").GetProperty("notifies")[0];
        Assert.Equal("Cast", nf.GetProperty("function").GetString());
        Assert.Equal(0.1, nf.GetProperty("time").GetDouble(), 5);
        Assert.Equal(new[] { "skharryTex0", "skharryTex1", "skharryTex2", "skharryTex3" },
            root.GetProperty("materials").EnumerateArray().Select(m => m.GetProperty("name").GetString()));

        // CPU-skin the glb's own data in its bind pose (node TRS + IBM + JOINTS/WEIGHTS): must reproduce POSITION.
        var g = new GlbReader(root, bin);
        var nodesGlobal = g.NodeGlobals(null);
        var skinned = g.SkinPrimitive(0, nodesGlobal);
        var positions = g.Vec3s(root.GetProperty("meshes")[0].GetProperty("primitives")[0].GetProperty("attributes").GetProperty("POSITION").GetInt32());
        double max = 0;
        for (int i = 0; i < positions.Length; i++) max = Math.Max(max, (skinned[i] - positions[i]).Length);
        _out.WriteLine($"glb bind self-skin error {max}");
        Assert.True(max < 1e-3, $"bind self-skin error {max}");

        // Animation channels reproduce the evaluator: sample glTF 'run' at a key time and compare bone positions.
        int si = anim.SequenceIndex("run");
        var ev = new PoseEvaluator(mesh, anim);
        float tk = anim.Moves[si].AnimTracks[0].KeyTime[2];
        var animated = g.NodeGlobals(g.SampleAnimation("run", tk));
        var expect = ev.SampleGlobal(si, tk);
        double maxBone = 0;
        for (int b = 0; b < mesh.RefSkeleton.Length; b++)
            maxBone = Math.Max(maxBone, (animated[1 + b].T - MeshSpace.SkeletalRawToGltf(expect[b].Translation)).Length);
        _out.WriteLine($"glb anim vs evaluator max bone position error {maxBone}");
        Assert.True(maxBone < 1e-2, $"animated bone error {maxBone}");
    }

    [SkippableFact]
    public void HP1_LodMeshes_export_with_morph_targets()
    {
        var game = TestData.RequireHP1();
        var pkg = game.Packages.Get("HPBase");
        var e = pkg.FindExport("BioGelm", "LodMesh");
        var lod = (LodMesh)MeshReader.Read(pkg, e);
        Assert.Equal(0, lod.LeftoverBytes);
        Assert.Equal(56, lod.AnimFrames);
        Assert.Equal(new[] { "All", "Flying", "Still", "hit", "Drip", "Slide", "Shrivel" }, lod.AnimSeqs.Select(s => s.Name));
        var stats = new GltfExportStats();
        var glb = GltfExporter.ExportLodMesh(lod, null, stats);
        using var doc = GlbValidator.Validate(glb, out _);
        Assert.Equal(55, stats.MorphTargets);
        Assert.Equal(7, doc.RootElement.GetProperty("animations").GetArrayLength());
        // spellProj: frame-0 bbox == BoundingBox exactly (FORMAT §4)
        var sp = (LodMesh)MeshReader.Read(pkg, pkg.FindExport("spellProj", "LodMesh"));
        var f0 = Enumerable.Range(0, sp.FrameVerts).Select(i => sp.FrameVertex(0, i)).ToArray();
        Assert.Equal(sp.BoundingBox.Min.X, f0.Min(v => v.X));
        Assert.Equal(sp.BoundingBox.Max.Z, f0.Max(v => v.Z));
    }

    /// <summary>Every HP1 skeletal mesh, exported with its animation, passes the independent GLB checks.</summary>
    [SkippableFact]
    public void HP1_every_skeletal_mesh_exports_valid_glb()
    {
        var game = TestData.RequireHP1();
        int n = 0;
        foreach (var name in new[] { "HPModels", "HProps", "HarryPotter", "HPBase", "DProps", "Hub2", "Tut1" })
        {
            var p = game.Packages.Get(name);
            foreach (var e in p.ExportsOfClass("SkeletalMesh"))
            {
                var m = MeshReader.ReadSkeletal(p, e);
                var a = MeshAssets.FindAnimation(game.Packages, p, m, out _, out _);
                var glb = GltfExporter.ExportSkeletal(m, a);
                using var doc = GlbValidator.Validate(glb, out _);
                n++;
            }
        }
        Assert.Equal(381, n);
    }
}

/// <summary>Independent GLB checks (System.Text.Json, not the exporter's own bookkeeping).</summary>
static class GlbValidator
{
    static readonly Dictionary<string, int> Comps = new() { ["SCALAR"] = 1, ["VEC2"] = 2, ["VEC3"] = 3, ["VEC4"] = 4, ["MAT4"] = 16 };
    static int CompSize(int ct) => ct switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4, _ => throw new Exception($"componentType {ct}") };

    public static JsonDocument Validate(byte[] glb, out byte[] bin)
    {
        Assert.Equal(0x46546C67u, BitConverter.ToUInt32(glb, 0));
        Assert.Equal(2u, BitConverter.ToUInt32(glb, 4));
        Assert.Equal((uint)glb.Length, BitConverter.ToUInt32(glb, 8));
        int jsonLen = BitConverter.ToInt32(glb, 12);
        Assert.Equal(0x4E4F534Au, BitConverter.ToUInt32(glb, 16));
        Assert.Equal(0, jsonLen % 4);
        var doc = JsonDocument.Parse(Encoding.UTF8.GetString(glb, 20, jsonLen));
        int binOff = 20 + jsonLen;
        int binLen = BitConverter.ToInt32(glb, binOff);
        Assert.Equal(0x004E4942u, BitConverter.ToUInt32(glb, binOff + 4));
        Assert.Equal(glb.Length, binOff + 8 + binLen);
        bin = glb.AsSpan(binOff + 8, binLen).ToArray();
        var root = doc.RootElement;
        Assert.Equal("2.0", root.GetProperty("asset").GetProperty("version").GetString());
        Assert.True(root.GetProperty("buffers")[0].GetProperty("byteLength").GetInt32() <= binLen);

        var views = root.GetProperty("bufferViews").EnumerateArray().ToArray();
        foreach (var v in views)
        {
            int off = v.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
            Assert.True(off + v.GetProperty("byteLength").GetInt32() <= binLen);
        }
        var acc = root.GetProperty("accessors").EnumerateArray().ToArray();
        foreach (var a in acc)
        {
            var view = views[a.GetProperty("bufferView").GetInt32()];
            int aoff = a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0;
            int cs = CompSize(a.GetProperty("componentType").GetInt32());
            int nc = Comps[a.GetProperty("type").GetString()!];
            Assert.Equal(0, aoff % cs);
            Assert.True(aoff + a.GetProperty("count").GetInt32() * cs * nc <= view.GetProperty("byteLength").GetInt32(), "accessor overruns its view");
        }
        var r = new GlbReader(root, bin);
        int nodeCount = root.GetProperty("nodes").GetArrayLength();
        // node tree: each node has at most one parent, no cycles
        var parent = new int[nodeCount];
        Array.Fill(parent, -1);
        for (int i = 0; i < nodeCount; i++)
            if (root.GetProperty("nodes")[i].TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) { Assert.Equal(-1, parent[c.GetInt32()]); parent[c.GetInt32()] = i; }
        for (int i = 0; i < nodeCount; i++)
        {
            int k = i, guard = 0;
            while (k >= 0) { k = parent[k]; Assert.True(guard++ < nodeCount, "cycle"); }
            var node = root.GetProperty("nodes")[i];
            if (node.TryGetProperty("rotation", out var rot))
            {
                double l = rot.EnumerateArray().Sum(x => x.GetDouble() * x.GetDouble());
                Assert.InRange(l, 0.999, 1.001);
            }
        }
        int joints = root.TryGetProperty("skins", out var skins) ? skins[0].GetProperty("joints").GetArrayLength() : 0;
        if (joints > 0) Assert.Equal(joints, acc[skins[0].GetProperty("inverseBindMatrices").GetInt32()].GetProperty("count").GetInt32());
        foreach (var mesh in root.GetProperty("meshes").EnumerateArray())
            foreach (var prim in mesh.GetProperty("primitives").EnumerateArray())
            {
                var attrs = prim.GetProperty("attributes");
                int vc = acc[attrs.GetProperty("POSITION").GetInt32()].GetProperty("count").GetInt32();
                Assert.True(acc[attrs.GetProperty("POSITION").GetInt32()].TryGetProperty("min", out _));
                foreach (var at in attrs.EnumerateObject()) Assert.Equal(vc, acc[at.Value.GetInt32()].GetProperty("count").GetInt32());
                foreach (var idx in r.Ints(prim.GetProperty("indices").GetInt32())) Assert.InRange(idx, 0, vc - 1);
                Assert.Equal(0, acc[prim.GetProperty("indices").GetInt32()].GetProperty("count").GetInt32() % 3);
                foreach (var n in r.Vec3s(attrs.GetProperty("NORMAL").GetInt32())) Assert.InRange(n.Length, 0.999f, 1.001f);
                var sums = new double[vc];
                for (int s = 0; attrs.TryGetProperty("WEIGHTS_" + s, out var wa); s++)
                {
                    var js = r.Ints(attrs.GetProperty("JOINTS_" + s).GetInt32());
                    var ws = r.Floats(wa.GetInt32());
                    for (int i = 0; i < ws.Length; i++)
                    {
                        Assert.InRange(js[i], 0, joints - 1);
                        Assert.True(ws[i] >= 0);
                        sums[i / 4] += ws[i];
                    }
                }
                if (attrs.TryGetProperty("WEIGHTS_0", out _)) Assert.All(sums, s => Assert.InRange(s, 0.9999, 1.0001));
                if (prim.TryGetProperty("targets", out var tg))
                    foreach (var t in tg.EnumerateArray()) Assert.Equal(vc, acc[t.GetProperty("POSITION").GetInt32()].GetProperty("count").GetInt32());
            }
        if (root.TryGetProperty("animations", out var anims))
            foreach (var an in anims.EnumerateArray())
            {
                var samplers = an.GetProperty("samplers").EnumerateArray().ToArray();
                foreach (var s in samplers)
                {
                    var times = r.Floats(s.GetProperty("input").GetInt32());
                    for (int i = 1; i < times.Length; i++) Assert.True(times[i] > times[i - 1], "input times must increase");
                    var inAcc = acc[s.GetProperty("input").GetInt32()];
                    Assert.Equal(times.Min(), inAcc.GetProperty("min")[0].GetSingle());
                    Assert.Equal(times.Max(), inAcc.GetProperty("max")[0].GetSingle());
                    var outAcc = acc[s.GetProperty("output").GetInt32()];
                    int outCount = outAcc.GetProperty("count").GetInt32();
                    Assert.Equal(0, outCount % times.Length);
                }
                foreach (var c in an.GetProperty("channels").EnumerateArray())
                {
                    var s = samplers[c.GetProperty("sampler").GetInt32()];
                    string path = c.GetProperty("target").GetProperty("path").GetString()!;
                    var outAcc = acc[s.GetProperty("output").GetInt32()];
                    int inCount = acc[s.GetProperty("input").GetInt32()].GetProperty("count").GetInt32();
                    string type = outAcc.GetProperty("type").GetString()!;
                    if (path == "rotation") { Assert.Equal("VEC4", type); Assert.Equal(inCount, outAcc.GetProperty("count").GetInt32()); }
                    if (path == "translation") { Assert.Equal("VEC3", type); Assert.Equal(inCount, outAcc.GetProperty("count").GetInt32()); }
                    if (path == "rotation")
                    {
                        var q = r.Floats(s.GetProperty("output").GetInt32());
                        for (int i = 0; i < q.Length; i += 4)
                            Assert.InRange(q[i] * q[i] + q[i + 1] * q[i + 1] + q[i + 2] * q[i + 2] + q[i + 3] * q[i + 3], 0.999f, 1.001f);
                    }
                }
            }
        return doc;
    }
}

/// <summary>Reads accessors and evaluates node transforms / skinning / LINEAR animation from a parsed GLB (test oracle).</summary>
sealed class GlbReader
{
    readonly JsonElement _root;
    readonly byte[] _bin;
    public GlbReader(JsonElement root, byte[] bin) { _root = root; _bin = bin; }

    (int Off, int Count, int Ct, int Nc) Acc(int i)
    {
        var a = _root.GetProperty("accessors")[i];
        var v = _root.GetProperty("bufferViews")[a.GetProperty("bufferView").GetInt32()];
        int off = (v.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
        int nc = a.GetProperty("type").GetString() switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => 16 };
        return (off, a.GetProperty("count").GetInt32(), a.GetProperty("componentType").GetInt32(), nc);
    }

    public float[] Floats(int i)
    {
        var (off, count, ct, nc) = Acc(i);
        Assert.Equal(5126, ct);
        var f = new float[count * nc];
        Buffer.BlockCopy(_bin, off, f, 0, f.Length * 4);
        return f;
    }

    public int[] Ints(int i)
    {
        var (off, count, ct, nc) = Acc(i);
        var res = new int[count * nc];
        for (int k = 0; k < res.Length; k++)
            res[k] = ct switch { 5121 => _bin[off + k], 5123 => BitConverter.ToUInt16(_bin, off + 2 * k), 5125 => (int)BitConverter.ToUInt32(_bin, off + 4 * k), _ => throw new Exception() };
        return res;
    }

    public Vec3[] Vec3s(int i)
    {
        var f = Floats(i);
        return Enumerable.Range(0, f.Length / 3).Select(k => new Vec3(f[3 * k], f[3 * k + 1], f[3 * k + 2])).ToArray();
    }

    /// <summary>Global (R,T) per node; overrides = animated local TRS by node index (uniform node scale only).</summary>
    public (Quat R, Vec3 T)[] NodeGlobals(Dictionary<int, (Quat? R, Vec3? T)>? overrides)
    {
        var nodes = _root.GetProperty("nodes");
        int n = nodes.GetArrayLength();
        var local = new (Quat R, Vec3 T, float S)[n];
        var parent = new int[n];
        Array.Fill(parent, -1);
        for (int i = 0; i < n; i++)
        {
            var nd = nodes[i];
            var q = Quat.Identity;
            var t = Vec3.Zero;
            float s = 1;
            if (nd.TryGetProperty("rotation", out var r)) q = new Quat(r[0].GetSingle(), r[1].GetSingle(), r[2].GetSingle(), r[3].GetSingle());
            if (nd.TryGetProperty("translation", out var tr)) t = new Vec3(tr[0].GetSingle(), tr[1].GetSingle(), tr[2].GetSingle());
            if (nd.TryGetProperty("scale", out var sc)) s = sc[0].GetSingle();
            if (overrides != null && overrides.TryGetValue(i, out var o)) { if (o.R.HasValue) q = o.R.Value; if (o.T.HasValue) t = o.T.Value; }
            local[i] = (q, t, s);
            if (nd.TryGetProperty("children", out var ch)) foreach (var c in ch.EnumerateArray()) parent[c.GetInt32()] = i;
        }
        var g = new (Quat R, Vec3 T)[n];
        var gs = new float[n];
        var done = new bool[n];
        void Solve(int i)
        {
            if (done[i]) return;
            if (parent[i] < 0) { g[i] = (local[i].R, local[i].T); gs[i] = local[i].S; }
            else
            {
                Solve(parent[i]);
                var p = g[parent[i]];
                g[i] = (p.R * local[i].R, p.T + p.R.Rotate(local[i].T * gs[parent[i]]));
                gs[i] = gs[parent[i]] * local[i].S;
            }
            done[i] = true;
        }
        for (int i = 0; i < n; i++) Solve(i);
        return g;
    }

    /// <summary>Linear-blend skinning of mesh 0 / primitive <paramref name="prim"/> with the given node globals (unit scale assumed).</summary>
    public Vec3[] SkinPrimitive(int prim, (Quat R, Vec3 T)[] globals)
    {
        var p = _root.GetProperty("meshes")[0].GetProperty("primitives")[prim];
        var attrs = p.GetProperty("attributes");
        var pos = Vec3s(attrs.GetProperty("POSITION").GetInt32());
        var skin = _root.GetProperty("skins")[0];
        var joints = skin.GetProperty("joints").EnumerateArray().Select(j => j.GetInt32()).ToArray();
        var ibm = Floats(skin.GetProperty("inverseBindMatrices").GetInt32());
        var res = new Vec3[pos.Length];
        for (int s = 0; attrs.TryGetProperty("WEIGHTS_" + s, out var wa); s++)
        {
            var js = Ints(attrs.GetProperty("JOINTS_" + s).GetInt32());
            var ws = Floats(wa.GetInt32());
            for (int v = 0; v < pos.Length; v++)
                for (int k = 0; k < 4; k++)
                {
                    float w = ws[v * 4 + k];
                    if (w == 0) continue;
                    int j = js[v * 4 + k];
                    int o = j * 16;
                    var x = pos[v];
                    var bindLocal = new Vec3(
                        ibm[o] * x.X + ibm[o + 4] * x.Y + ibm[o + 8] * x.Z + ibm[o + 12],
                        ibm[o + 1] * x.X + ibm[o + 5] * x.Y + ibm[o + 9] * x.Z + ibm[o + 13],
                        ibm[o + 2] * x.X + ibm[o + 6] * x.Y + ibm[o + 10] * x.Z + ibm[o + 14]);
                    var gj = globals[joints[j]];
                    res[v] += (gj.R.Rotate(bindLocal) + gj.T) * w;
                }
        }
        return res;
    }

    /// <summary>Samples an animation (LINEAR: lerp for translation, normalised nlerp≈slerp for rotation) at time t.</summary>
    public Dictionary<int, (Quat? R, Vec3? T)> SampleAnimation(string name, float t)
    {
        var an = _root.GetProperty("animations").EnumerateArray().First(a => a.GetProperty("name").GetString() == name);
        var samplers = an.GetProperty("samplers");
        var res = new Dictionary<int, (Quat? R, Vec3? T)>();
        foreach (var c in an.GetProperty("channels").EnumerateArray())
        {
            var s = samplers[c.GetProperty("sampler").GetInt32()];
            var times = Floats(s.GetProperty("input").GetInt32());
            var vals = Floats(s.GetProperty("output").GetInt32());
            int node = c.GetProperty("target").GetProperty("node").GetInt32();
            string path = c.GetProperty("target").GetProperty("path").GetString()!;
            int k = 0;
            while (k + 1 < times.Length && times[k + 1] <= t) k++;
            float a = k + 1 < times.Length && t > times[k] ? (t - times[k]) / (times[k + 1] - times[k]) : 0f;
            int k1 = Math.Min(k + 1, times.Length - 1);
            res.TryGetValue(node, out var cur);
            if (path == "rotation")
            {
                var q0 = new Quat(vals[4 * k], vals[4 * k + 1], vals[4 * k + 2], vals[4 * k + 3]);
                var q1 = new Quat(vals[4 * k1], vals[4 * k1 + 1], vals[4 * k1 + 2], vals[4 * k1 + 3]);
                cur.R = Quat.Slerp(q0, q1, a).Normalized();
            }
            else if (path == "translation")
            {
                var p0 = new Vec3(vals[3 * k], vals[3 * k + 1], vals[3 * k + 2]);
                var p1 = new Vec3(vals[3 * k1], vals[3 * k1 + 1], vals[3 * k1 + 2]);
                cur.T = Vec3.Lerp(p0, p1, a);
            }
            res[node] = cur;
        }
        return res;
    }
}

public class MeshTestsHP2
{
    /// <summary>HP2 (v79) uses the same KnowWonder format: 390 SkeletalMesh + 368 Animation + 1 LodMesh parse exactly (docs/analysis/COMPARISON.md).</summary>
    [SkippableFact]
    public void HP2_meshes_and_animations_parse_exactly()
    {
        var game = TestData.RequireHP2();
        int sk = 0, an = 0, lod = 0;
        foreach (var name in game.Packages.PackageNames)
        {
            var p = game.Packages.Get(name);
            foreach (var e in MeshAssets.MeshAndAnimationExports(p))
            {
                if (e.ClassName == "Animation")
                {
                    var a = Animation.Read(p, e);
                    Assert.Equal(0, a.LeftoverBytes);
                    Assert.True(a.PoolsExactlyUsed);
                    an++;
                }
                else
                {
                    var m = MeshReader.Read(p, e);
                    Assert.Equal(0, m.LeftoverBytes);
                    if (m is SkeletalMesh s) { sk++; Assert.True(SkeletalPose.BindPoseError(s) <= 0.02f); }
                    else lod++;
                }
            }
        }
        Assert.Equal((390, 368, 1), (sk, an, lod));
    }
}
