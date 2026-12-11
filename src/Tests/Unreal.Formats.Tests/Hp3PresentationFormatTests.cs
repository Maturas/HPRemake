using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Levels.Lighting;
using Unreal.Formats.Meshes;
using Xunit.Abstractions;
using Vec3 = Unreal.Formats.Levels.Vec3;

namespace Unreal.Formats.Tests;

/// <summary>
/// H3.3: what the Unity presentation of HP3 reads — UE2 SkeletalMesh (LOD model raw arrays) and MeshAnimation of every
/// .ukx package, UE2 materials reduced to texture + blend, and the lightmap pages rebuilt from the per-light visibility
/// bits (docs/milestones/H3.3.md). Skips without HP3\.
/// </summary>
public class Hp3PresentationFormatTests
{
    readonly ITestOutputHelper _o;
    public Hp3PresentationFormatTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Every SkeletalMesh and MeshAnimation export in HP3\Animations reads; skinning data is consistent.</summary>
    [SkippableFact]
    public void EveryHp3SkeletalMeshAndAnimationReads()
    {
        var game = TestData.RequireHP3();
        int meshes = 0, anims = 0, failed = 0, offWeights = 0;
        string first = null;
        foreach (var f in Directory.GetFiles(Path.Combine(game.Root, "Animations"), "*.ukx"))
        {
            var pkg = game.Packages.Get(Path.GetFileNameWithoutExtension(f));
            foreach (var e in pkg.Exports)
            {
                try
                {
                    if (e.ClassName == "SkeletalMesh")
                    {
                        var m = Ue2SkeletalMeshReader.Read(pkg, e, out var info);
                        Assert.True(info.LodModels > 0, $"{e.Path}: LOD models");
                        Assert.Equal(m.Wedges.Length, m.ExtWedges.Length);
                        foreach (var face in m.Faces)
                            Assert.True(face.W0 < m.Wedges.Length && face.W1 < m.Wedges.Length && face.W2 < m.Wedges.Length, $"{e.Path}: face wedge index");
                        foreach (var w in m.Wedges) Assert.True(w.VertexIndex < m.Points.Length, $"{e.Path}: wedge point index");
                        var per = m.InfluencesPerPoint();
                        // Weights as stored: a few meshes (Scabbers, Buckbeak, topiaries …) have points whose weights do not
                        // sum to 1 — counted, not a read failure.
                        if (per.Any(l => l.Count > 0 && Math.Abs(l.Sum(x => x.Weight) - 1f) > 0.02f)) offWeights++;
                        // Bind pose rebuilt from LocalPoints: ≤ 0.002 on the heroes; up to ~1 UU on six meshes (Buckbeak,
                        // Flitwick, topiaries …) whose LAST point's stored weights sum to 0.99 (data, checked 2026-11-13).
                        else Assert.InRange(SkeletalPose.BindPoseError(m), 0f, 2f);
                        meshes++;
                    }
                    else if (e.ClassName == "MeshAnimation")
                    {
                        var a = Ue2MeshAnimationReader.Read(pkg, e);
                        Assert.Equal(0, a.LeftoverBytes);
                        Assert.Equal(a.Moves.Length, a.AnimSeqs.Count);
                        anims++;
                    }
                }
                catch (Exception ex) when (ex is UFormatException || ex is Xunit.Sdk.XunitException || ex is IndexOutOfRangeException)
                {
                    failed++;
                    first ??= "";
                    first += "\n" + pkg.Name + "." + e.Path + ": " + ex.Message.Replace("\n", " ");
                }
            }
            game.Packages.Unload(pkg.Name);
        }
        _o.WriteLine($"skeletal meshes {meshes} ({offWeights} with weight sums ≠ 1), mesh animations {anims}, failed {failed} {first}");
        Assert.True(meshes > 100 && anims > 100);
        Assert.InRange(offWeights, 0, 10);
        Assert.Equal(0, failed);
    }

    /// <summary>The heroes' materials reduce to bitmap textures; the hair FinalBlend is alpha-tested and two-sided.</summary>
    [SkippableFact]
    public void Hp3HeroMaterialsResolve()
    {
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get("HPCharacters_32");
        var harry = Ue2SkeletalMeshReader.Read(pkg, pkg.FindExport("harry", "SkeletalMesh"));
        foreach (var t in harry.Textures)
        {
            var mi = Ue2Materials.Resolve(game.Packages, t);
            _o.WriteLine($"{mi} [{mi.Chain}]");
            Assert.NotNull(mi.Texture);
        }
        var hair = Ue2Materials.Resolve(game.Packages, "HPCharTextures.PrincipalCharactersv2.HP3Harry_hairFB");
        Assert.Equal(Ue2Blend.Masked, hair.Blend);
        Assert.True(hair.TwoSided);
    }

    [SkippableFact]
    public void GlaciusSwitchMaterialsResolveTheirInitialTextures()
    {
        var set = TestData.RequireHP3().Packages;
        var pkg = set.Get("HP3_Ch3Glacius");
        var materials = LevelMap.Load(pkg).MainModel.Sections.Select(section => section.Material).Distinct()
            .Where(reference => LevelMap.RefPathOf(pkg, reference)?.StartsWith("HP3_MaterialSwitch_HW.", StringComparison.OrdinalIgnoreCase) == true)
            .Select(reference => Ue2Materials.Resolve(set, pkg, reference)).ToArray();
        Assert.NotEmpty(materials);
        foreach (var material in materials)
        {
            _o.WriteLine($"{material} [{material.Chain}]");
            Assert.False(string.IsNullOrEmpty(material.Texture), $"{material.Material}: {material.Chain}");
            Assert.True(set.Resolve(material.Texture, null, out _, out _), material.Texture);
        }
    }

    [SkippableFact]
    public void GlaciusSwitchMaterialsResolveTheirFrozenTextures()
    {
        var set = TestData.RequireHP3().Packages;
        var pkg = set.Get("HP3_Ch3Glacius");
        var materials = LevelMap.Load(pkg).MainModel.Sections.Select(section => section.Material).Distinct()
            .Select(reference => Ue2Materials.Resolve(set, pkg, reference))
            .Where(material => material?.SwitchCount > 1).ToArray();
        Assert.NotEmpty(materials);
        var frozen = materials.Select(material => Ue2Materials.Resolve(set, material.Material,
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [material.SwitchPath] = 1 })).ToArray();
        foreach (var material in frozen)
        {
            _o.WriteLine($"{material} [{material.Chain}]");
            Assert.False(string.IsNullOrEmpty(material.Texture), $"{material.Material}: {material.Chain}");
        }
        Assert.Contains(frozen, material => material.Texture.EndsWith(".floor_frost_GL", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// HP3_Adv1Express's lightmap pages rebuild from the visibility bits: every light rectangle matches its bit array,
    /// the pages are lit (not black) and texels outside any light stay at the zone ambient.
    /// </summary>
    [SkippableFact]
    public void Adv1ExpressLightmapsRebuild()
    {
        var game = TestData.RequireHP3();
        var map = LevelMap.Load(game.Packages, "HP3_Adv1Express");
        var m = map.MainModel;
        foreach (var lm in m.Ue2LightMaps)
            foreach (var v in lm.Visibility)
            {
                Assert.Equal(v.Ints[5] - v.Ints[3] + 1, v.Ints[0]);
                Assert.Equal(v.Ints[6] - v.Ints[4] + 1, v.Ints[1]);
                Assert.Equal(((v.Ints[0] + 7) >> 3) * v.Ints[1], v.Bits.Length);
            }
        var pages = Ue2Lighting.BuildPages(m, r =>
        {
            // A white point light of radius 1000 at every referenced light (format check, not the level's lighting).
            var a = map.Actors.FirstOrDefault(x => x.Export.Ref == r);
            if (a?.Properties == null) return null;
            var l = new Ue2Light { Location = ReadLocation(map, a), Brightness = 255, Saturation = 255, Radius = 1000f };
            Ue2Lighting.ColorOf(ref l);
            return l;
        }, null, out var sizes);
        Assert.Equal(m.LightMapTextures.Length, pages.Length);
        long lit = 0, total = 0;
        for (int p = 0; p < pages.Length; p++)
            for (int i = 0; i < pages[p].Length; i += 4) { total++; if (pages[p][i] > 0) lit++; }
        _o.WriteLine($"pages {pages.Length} ({string.Join(",", sizes)}), lit texels {lit}/{total}");
        Assert.True(lit > total / 20, "lightmaps lit");
    }

    static Vec3 ReadLocation(LevelMap map, PlacedActor a)
    {
        var t = a.Properties.Find("Location");
        if (t == null) return default;
        var r = a.Properties.ValueReader(t);
        return new Vec3(r.F32(), r.F32(), r.F32());
    }

    /// <summary>
    /// UE2 root-bone convention (FB1126 T24, SkeletalPose.BindBone): the root's stored quaternion — RefSkeleton and
    /// MeshAnimation key alike — is its real rotation, every other bone is stored conjugated. BlackDog's 'Sitting' root
    /// key, used as a real rotation, raises the dog's nose (mesh up = −Y, forward = +Z under RotOrigin (0, −16384, 16384)).
    /// UE2 files carry no LocalPoints (the reader derives them from the bind pose), so the bind pose rebuilds under either
    /// root rule; the animated meshes decide it (<see cref="Hp3RotatedRestRootAnimations"/>).
    /// </summary>
    [SkippableFact]
    public void Hp3RootBoneConventions()
    {
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get("HPCharacters");
        foreach (var n in new[] { "Buckbeak", "Draconisfors", "Spider" })
        {
            var m = Ue2SkeletalMeshReader.Read(pkg, pkg.FindExport(n, "SkeletalMesh"), out _);
            float err = SkeletalPose.BindPoseError(m);
            _o.WriteLine($"{n}: bind error {err:0.000}");
            Assert.InRange(err, 0f, 2f);
            var bind0 = SkeletalPose.BindLocal(m)[0].Rotation;
            Assert.True(Math.Abs(Quat.Dot(bind0, m.RefSkeleton[0].Orientation)) > 0.9999f, $"{n}: UE2 bind root = stored quaternion");
        }
        var dog = Ue2SkeletalMeshReader.Read(pkg, pkg.FindExport("BlackDog", "SkeletalMesh"), out _);
        var anim = Ue2MeshAnimationReader.Read(pkg, pkg.FindExport("BlackDog", "MeshAnimation"));
        var ev = new PoseEvaluator(dog, anim);
        Assert.True(ev.Ue2RootKeys);
        int sit = anim.AnimSeqs.FindIndex(s => s.Name == "Sitting");
        var root = ev.SampleBoneLocal(sit, 0, 0f);
        var nose = root.Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(0, 0, 1));
        _o.WriteLine($"BlackDog Sitting: forward → {nose.X:0.00},{nose.Y:0.00},{nose.Z:0.00}");
        Assert.True(nose.Y < -0.5f, "the sitting dog's forward axis must point up (−Y)");
        // FB1126 T18: a mesh rotated at rest (the gargoyle, 90° about Z) keeps its rest facing while animating (before:
        // turned 180°); its root keys equal the stored rest root.
        var props = game.Packages.Get("HProps");
        var garg = Ue2SkeletalMeshReader.Read(props, props.FindExport("gargoyle", "SkeletalMesh"), out _);
        var gev = new PoseEvaluator(garg, Ue2MeshAnimationReader.Read(props, props.FindExport("gargoyle", "MeshAnimation")));
        var x = new Unreal.Formats.Meshes.Vec3(1, 0, 0);
        var bindFw = SkeletalPose.BindBone(garg, 0).Rotation.Rotate(x);
        var animFw = gev.SampleBoneLocal(gev.Animation.AnimSeqs.FindIndex(s => s.Name == "Red"), 0, 0f).Rotation.Rotate(x);
        _o.WriteLine($"gargoyle root +X: bind {bindFw.X:0.00},{bindFw.Y:0.00},{bindFw.Z:0.00} Red {animFw.X:0.00},{animFw.Y:0.00},{animFw.Z:0.00}");
        Assert.True(bindFw.X * animFw.X + bindFw.Y * animFw.Y + bindFw.Z * animFw.Z > 0.99f, "the gargoyle's animated root keeps its rest facing");
    }

    /// <summary>Skinned vertices of one sequence at a time, and the height of each along the mesh's up axis (−Y, RotOrigin
    /// (0, −16384, 16384)).</summary>
    static Unreal.Formats.Meshes.Vec3[] SkinAt(PoseEvaluator ev, int seq, float time) =>
        SkeletalPose.Skin(ev.Mesh, SkeletalPose.ToGlobal(ev.Mesh, ev.SampleLocal(seq, time)));

    /// <summary>
    /// FB1126 T24 (hp3crates): animations of meshes whose root is rotated at rest, under the UE2 root rule.
    /// HProps.CratesFalling 'Tumble' (FallBox1, the Express luggage): both crates (64×64×128) end lying flat on the floor
    /// (height 0..64 from the root at floor level), end to end along one horizontal axis — the layout of the
    /// BlockingVolumes the level designer placed for them — and no vertex goes below the floor during the fall. Before
    /// (root conjugated, T18): the top crate ended 148 UU below the floor and both crates tilted. Buckbeak's feet stay on
    /// the ground while running (before: −171).
    /// </summary>
    [SkippableFact]
    public void Hp3RotatedRestRootAnimations()
    {
        var game = TestData.RequireHP3();
        var props = game.Packages.Get("HProps");
        var crates = Ue2SkeletalMeshReader.Read(props, props.FindExport("CratesFalling", "SkeletalMesh"), out _);
        var cev = new PoseEvaluator(crates, Ue2MeshAnimationReader.Read(props, props.FindExport("CratesFalling", "MeshAnimation")));
        int tumble = cev.Animation.AnimSeqs.FindIndex(s => s.Name == "Tumble");
        var seq = cev.Animation.AnimSeqs[tumble];
        var inf = crates.InfluencesPerPoint();
        int BoneOf(int i) => inf[i].OrderByDescending(f => f.Weight).First().Bone;
        float lowest = float.MaxValue;
        for (int f = 0; f < seq.NumFrames; f += 4)
            lowest = Math.Min(lowest, SkinAt(cev, tumble, f / seq.Rate).Min(p => -p.Y));
        // The engine's last frame: AnimLast = 1 − 1/NumFrames of the sequence (frame NumFrames − 1).
        var end = SkinAt(cev, tumble, (seq.NumFrames - 1) / seq.Rate);
        var centres = new List<Unreal.Formats.Meshes.Vec3>();
        foreach (var b in new[] { 1, 2 })
        {
            var pts = Enumerable.Range(0, end.Length).Where(i => BoneOf(i) == b).Select(i => end[i]).ToList();
            float lo = pts.Min(p => -p.Y), hi = pts.Max(p => -p.Y);
            var c = new Unreal.Formats.Meshes.Vec3(pts.Average(p => p.X), pts.Average(p => p.Y), pts.Average(p => p.Z));
            centres.Add(c);
            _o.WriteLine($"Tumble end {crates.RefSkeleton[b].Name}: height {lo:0.0}..{hi:0.0} centre {c}");
            Assert.InRange(lo, -1f, 1f);
            Assert.InRange(hi, 63f, 65f);
        }
        var d = centres[1] - centres[0];
        _o.WriteLine($"crates apart {d}; lowest vertex during the fall {lowest:0.0}");
        Assert.InRange(Math.Abs(d.Z), 140f, 170f);   // end to end along raw Z (the actor's horizontal)
        Assert.InRange(Math.Abs(d.X), 0f, 8f);
        Assert.InRange(Math.Abs(d.Y), 0f, 1f);
        Assert.True(lowest > -2f, "no crate vertex below the floor during Tumble");

        var chars = game.Packages.Get("HPCharacters");
        var bb = Ue2SkeletalMeshReader.Read(chars, chars.FindExport("Buckbeak", "SkeletalMesh"), out _);
        var bev = new PoseEvaluator(bb, Ue2MeshAnimationReader.Read(chars, chars.FindExport("Buckbeak", "MeshAnimation")));
        foreach (var name in new[] { "Idle", "run" })
        {
            int si = bev.Animation.AnimSeqs.FindIndex(s => s.Name == name);
            float low = float.MaxValue;
            for (int f = 0; f <= 16; f++) low = Math.Min(low, SkinAt(bev, si, bev.Animation.Moves[si].TrackTime * f / 16f * 0.995f).Min(p => -p.Y));
            _o.WriteLine($"Buckbeak {name}: lowest vertex {low:0.0}");
            Assert.InRange(low, -30f, 5f);
        }
    }
    /// <summary>
    /// H3.CHK: every UE2 VertMesh export (HGame, Decorations, AmbientCreatures — the transformation scenes' McGonaCat,
    /// PettiScab, DogSirius) reads to its end (UVertMesh::Serialize !0x1054c570) into a LodMesh: VertexCount x FrameCount
    /// packed frame vertices, faces/wedges in range, float UVs, sequences inside the frames.
    /// </summary>
    [SkippableFact]
    public void EveryHp3VertMeshReads()
    {
        var game = TestData.RequireHP3();
        int n = 0;
        foreach (var pn in new[] { "HGame", "Decorations", "AmbientCreatures" })
        {
            var pkg = game.Packages.Get(pn);
            foreach (var e in pkg.Exports)
            {
                if (!Ue2VertMeshReader.IsVertMesh(e.ClassName)) continue;
                var m = Ue2VertMeshReader.Read(pkg, e, out var info);
                _o.WriteLine($"{pn}.{e.Name}: lod v{info.LodVersion} stream v{info.StreamVersion} verts {m.FrameVerts} x frames {m.AnimFrames} ({info.FrameSource}: {m.Verts.Length}) " +
                             $"animMeshVerts {info.AnimMeshVerts} verts2 {info.Verts2} floats {info.FloatArray} normals {info.Normals} faces {m.Faces.Length} wedges {m.Wedges.Length} " +
                             $"materials {m.Materials.Length} textures [{string.Join(", ", m.Textures)}] scale {m.Scale.X:0.###},{m.Scale.Y:0.###},{m.Scale.Z:0.###} origin {m.Origin.X:0.#},{m.Origin.Y:0.#},{m.Origin.Z:0.#} rot {m.RotOrigin.Pitch},{m.RotOrigin.Yaw},{m.RotOrigin.Roll} leftover {m.LeftoverBytes}");
                foreach (var s in m.AnimSeqs) _o.WriteLine($"    {s.Name} [{s.Group}] {s.StartFrame}+{s.NumFrames} @{s.Rate} notifys {s.Notifys.Count}");
                Assert.Equal(0, m.LeftoverBytes);
                Assert.True(m.FrameVerts > 0 && m.AnimFrames > 0, $"{e.Name}: frames");
                Assert.True(m.Verts.Length >= m.FrameVerts * m.AnimFrames, $"{e.Name}: {m.Verts.Length} packed verts < {m.FrameVerts} x {m.AnimFrames}");
                Assert.Equal(m.Wedges.Length, m.ExtWedges.Length);
                foreach (var w in m.Wedges) Assert.True(w.VertexIndex < m.FrameVerts, $"{e.Name}: wedge vertex");
                foreach (var f in m.Faces) Assert.True(f.W0 < m.Wedges.Length && f.W1 < m.Wedges.Length && f.W2 < m.Wedges.Length, $"{e.Name}: face wedge");
                // AmbientCreatures.Firefly.FastFly runs 4+2 of 5 frames (data); the animator clamps to the last frame.
                foreach (var s in m.AnimSeqs) Assert.True(s.StartFrame >= 0 && s.StartFrame < m.AnimFrames, $"{e.Name}.{s.Name}: frames");
                Assert.NotEmpty(m.AnimSeqs);
                n++;
            }
        }
        Assert.Equal(10, n);
        var hg = game.Packages.Get("HGame");
        foreach (var name in new[] { "McGonaCat", "PettiScab", "DogSirius" })
            Assert.True(MeshReader.Read(hg, hg.FindExport(name, "VertMesh")) is LodMesh { AnimFrames: > 1 }, name);
    }
    /// <summary>
    /// H3.CHK: triangle winding of the UE2 vertex meshes against the UE2 skeletal meshes. Signed volume of the stored
    /// (w0, w1, w2) triangles in Unreal space (right-hand rule): the same sign for both means the presentation's UE2 rule
    /// (MeshFactory: reversed for Unity's front faces) applies to vertex meshes as well.
    /// </summary>
    [SkippableFact]
    public void Hp3VertMeshWindingMatchesSkeletal()
    {
        var game = TestData.RequireHP3();
        static double Volume(MeshFace[] faces, MeshWedge[] wedges, Func<int, Unreal.Formats.Meshes.Vec3> point)
        {
            double v = 0;
            foreach (var f in faces)
            {
                var a = point(wedges[f.W0].VertexIndex); var b = point(wedges[f.W1].VertexIndex); var c = point(wedges[f.W2].VertexIndex);
                v += (a.X * (b.Y * c.Z - b.Z * c.Y) - a.Y * (b.X * c.Z - b.Z * c.X) + a.Z * (b.X * c.Y - b.Y * c.X)) / 6.0;
            }
            return v;
        }
        var chars = game.Packages.Get("HPCharacters");
        var dog = Ue2SkeletalMeshReader.Read(chars, chars.FindExport("BlackDog", "SkeletalMesh"), out _);
        double skel = Volume(dog.Faces, dog.Wedges, i => dog.Points[i]);
        var hg = game.Packages.Get("HGame");
        foreach (var name in new[] { "McGonaCat", "PettiScab", "DogSirius", "SiriusDog" })
        {
            var m = Ue2VertMeshReader.Read(hg, hg.FindExport(name, "VertMesh"));
            double v = Volume(m.Faces, m.Wedges, i => m.FrameVertex(0, i));
            _o.WriteLine($"{name}: signed volume {v:0} (BlackDog skeletal {skel:0})");
            Assert.True(Math.Sign(v) == Math.Sign(skel), $"{name}: winding differs from the UE2 skeletal meshes");
        }
    }
}
