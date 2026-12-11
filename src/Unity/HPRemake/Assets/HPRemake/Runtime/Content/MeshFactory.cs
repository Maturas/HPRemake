using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Collections;
using Unreal.Formats.Core;
using Unreal.Formats.Meshes;
using UnityEngine;
using Ue2Materials = Unreal.Formats.Levels.Ue2Materials;
using Ue2MaterialInfo = Unreal.Formats.Levels.Ue2MaterialInfo;
using Ue2Blend = Unreal.Formats.Levels.Ue2Blend;
using UnityEngine.Rendering;
using UMesh = Unreal.Formats.Meshes.Mesh;
using UAnimation = Unreal.Formats.Meshes.Animation;
using MVec3 = Unreal.Formats.Meshes.Vec3;

namespace HPRemake.Content
{
    /// <summary>Engine-free part of a mesh asset (decoded on a worker thread).</summary>
    public sealed class DecodedMesh
    {
        public string Key;
        public LodMesh Lod;
        /// <summary>Same object as <see cref="Lod"/> for skeletal meshes, else null.</summary>
        public SkeletalMesh Skeletal;
        public UAnimation Animation;
        public string AnimationPath;
        public AnimationLink AnimationLink;
        public PoseEvaluator Evaluator;
        public bool IsSkeletal => Skeletal != null;
        /// <summary>UE2 (HP3) mesh: Unreal-space skeletal data (UnrealSpace.SkeletalToUnity).</summary>
        public bool IsUe2 => Lod != null && Lod.PackageVersion >= 100;
    }

    /// <summary>A mesh uploaded to Unity: one vertex per wedge, one submesh per mesh material.</summary>
    public sealed class MeshAsset
    {
        public DecodedMesh Data;
        public UnityEngine.Mesh Mesh;
        /// <summary>Material index (into LodMesh.Materials) of each submesh.</summary>
        public int[] SubmeshMaterial;
        /// <summary>Point index of each Unity vertex (wedge → point), for vertex animation.</summary>
        public int[] VertexPoint;
        public Matrix4x4[] BindPoses;
        /// <summary>The mesh's own texture slots (UMesh.Textures paths; null = None).</summary>
        public string[] TextureSlots => Data.Lod.Textures;
        public string Key => Data.Key;
        public int SequenceCount => Data.IsSkeletal ? (Data.Animation?.AnimSeqs.Count ?? 0) : Data.Lod.AnimSeqs.Count;

        public MeshAnimSeq Sequence(int i) => Data.IsSkeletal ? Data.Animation.AnimSeqs[i] : Data.Lod.AnimSeqs[i];

        public int SequenceIndex(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < SequenceCount; i++)
                if (string.Equals(Sequence(i).Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }

    /// <summary>
    /// SkeletalMesh / LodMesh → Unity meshes and rigs (M1.md §1: SkinWeights.Unlimited, own animator).
    ///
    /// Frame hierarchy of an instance (UnrealSpace has the axis rules):
    ///   actor (Location, Rotation)
    ///    └ "MeshFrame"  localRotation = RotOrigin, localScale = Mesh.Scale × DrawScale × 0.02 (axes permuted)
    ///       └ "Pivot"   localPosition = −Origin (mesh space)  [renderer + bone hierarchy]
    /// = USkeletalMesh::GetMeshCoords (Engine.dll!0x11aba0): (p − Origin) × Scale × DrawScale with Y negated for
    /// skeletal raw data, then the actor transform. **Uncertain**: where RotOrigin sits relative to the scale (the
    /// decompiled FCoords chain is ambiguous, Meshes/MeshSpace.cs; only 4 HP1 meshes have a non-zero RotOrigin), the
    /// Fatness term (X,Y × Fatness/128) and the optional drop onto the collision cylinder are not applied.
    /// </summary>
    public sealed class MeshFactory
    {
        readonly GameContentSource _src;
        readonly ConcurrentDictionary<string, Lazy<Task<DecodedMesh>>> _decoded = new ConcurrentDictionary<string, Lazy<Task<DecodedMesh>>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, MeshAsset> _uploaded = new Dictionary<string, MeshAsset>(StringComparer.OrdinalIgnoreCase);

        internal MeshFactory(GameContentSource src) { _src = src; }

        public Task<DecodedMesh> DecodeAsync(string fullPath) =>
            _decoded.GetOrAdd(fullPath, p => new Lazy<Task<DecodedMesh>>(() => Task.Run(() =>
                // "SkeletalMesh" first: HP3 names a mesh and its MeshAnimation alike (HPCharacters_32.harry); then "VertMesh":
                // HGame names the transformation meshes like their classes (HGame.McGonaCat); others fall back.
                (_src.TryResolve(p, "SkeletalMesh", out var pkg, out var e) && MeshReader.IsMeshClass(e.ClassName)) ||
                (_src.TryResolve(p, "VertMesh", out pkg, out e) && MeshReader.IsMeshClass(e.ClassName)) ? Decode(pkg, e, p) : null))).Value;

        public DecodedMesh Decode(Package pkg, ExportEntry e, string key)
        {
            var m = MeshReader.Read(pkg, e) as LodMesh ?? throw new UFormatException($"{key}: plain Mesh exports are not supported");
            var d = new DecodedMesh { Key = key, Lod = m, Skeletal = m as SkeletalMesh };
            if (pkg.Version >= 100) lock (_src.Sync) ResolveUe2Materials(m);
            if (d.Skeletal != null)
            {
                // MeshAssets.FindAnimation resolves through PackageSet (FindExport) → under the content lock.
                lock (_src.Sync) d.Animation = MeshAssets.FindAnimation(_src.Game.Packages, pkg, d.Skeletal, out d.AnimationLink, out d.AnimationPath);
                if (d.Animation != null && d.Animation.Moves.Length > 0) d.Evaluator = new PoseEvaluator(d.Skeletal, d.Animation);
            }
            return d;
        }

        /// <summary>
        /// H3.3, HP3 (UE2): the mesh's texture slots hold materials (Shader, FinalBlend …). Each is reduced to its bitmap
        /// texture and blend (Ue2Materials, **Not the original (approximation)**) and the blend is written into the
        /// material slots' PolyFlags so the UE1 material path draws it (masked/translucent/modulated/alpha/two-sided).
        /// </summary>
        void ResolveUe2Materials(LodMesh m)
        {
            var flags = new uint[m.Textures.Length];
            for (int i = 0; i < m.Textures.Length; i++)
            {
                var info = Ue2Materials.Resolve(_src.Game.Packages, m.Textures[i]);
                if (info == null) continue;
                m.Textures[i] = info.Texture;
                flags[i] = Ue2PolyFlags(info);
            }
            for (int i = 0; i < m.Materials.Length; i++)
            {
                // USkeletalMeshInstance::GetMaterial (HP3 Engine.dll!0x1034b6b0): an index past the mesh's Textures takes
                // Textures[0] (no Skins). HPCharacters_32.Hermione: 10 materials, 9 textures — material 9 is her hair
                // (216 faces), drawn with HairMS (slot 0) by the original; ours drew Engine.DefaultTexture (owner 2026-11-13).
                if (m.Materials[i].TextureIndex >= m.Textures.Length && m.Textures.Length > 0) m.Materials[i].TextureIndex = 0;
                int ti = m.Materials[i].TextureIndex;
                if (ti >= 0 && ti < flags.Length) m.Materials[i].PolyFlags = flags[ti];
            }
        }

        /// <summary>UE2 material blend → the UE1 PolyFlags MaterialLibrary understands (alpha blend = Translucent | 0x10000000).</summary>
        public static uint Ue2PolyFlags(Ue2MaterialInfo info)
        {
            uint f = 0;
            switch (info.Blend)
            {
                case Ue2Blend.Masked: f |= 0x2; break;
                case Ue2Blend.Translucent: f |= 0x4; break;
                case Ue2Blend.Modulate: f |= 0x40; break;
                case Ue2Blend.AlphaBlend: f |= 0x4 | 0x10000000u; break;
                case Ue2Blend.Invisible: f |= 0x1; break;
            }
            if (info.TwoSided) f |= 0x100;
            return f;
        }

        public MeshAsset Get(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return null;
            if (_uploaded.TryGetValue(fullPath, out var a)) return a;
            DecodedMesh d;
            try { d = DecodeAsync(fullPath).Result; }
            catch (AggregateException ex) { throw ex.InnerException ?? ex; }
            a = d == null ? null : Upload(d);
            _uploaded[fullPath] = a;
            return a;
        }

        public int UploadedCount => _uploaded.Count;

        /// <summary>Wedge U,V bytes → texture space: /256 (FORMAT_SkeletalMesh.txt §2.3; /255 is **uncertain**, M0 open item).</summary>
        public const float WedgeUVScale = 1f / 256f;

        static MeshAsset Upload(DecodedMesh d)
        {
            var m = d.Lod;
            int nv = m.Wedges.Length;
            var pos = new Vector3[nv];
            var uv = new Vector2[nv];
            var vp = new int[nv];
            int pointCount = d.IsSkeletal ? d.Skeletal.Points.Length : Math.Max(m.FrameVerts, 1);
            var pointPos = new Vector3[pointCount];
            for (int i = 0; i < pointCount; i++)
                pointPos[i] = d.IsSkeletal ? UnrealSpace.SkeletalToUnity(d.Skeletal.Points[i], d.IsUe2)
                                           : (m.Verts.Length > i ? UnrealSpace.UnrealToUnityUnscaled(UMesh.UnpackVert(m.Verts[i])) : Vector3.zero);
            // UE2 (HP3) wedges carry float UVs (LodMesh.ExtWedges: Ue2SkeletalMeshReader, Ue2VertMeshReader).
            var ext = m.ExtWedges.Length == nv && m.PackageVersion >= 100 ? m.ExtWedges : null;
            for (int i = 0; i < nv; i++)
            {
                var w = m.Wedges[i];
                int p = Math.Min(w.VertexIndex, pointCount - 1);
                vp[i] = p;
                pos[i] = pointPos[p];
                uv[i] = ext != null ? new Vector2(ext[i].U, ext[i].V) : new Vector2(w.U * WedgeUVScale, w.V * WedgeUVScale);
            }

            // Smooth normals per point (UE1 meshes are lit per vertex with normals averaged over the faces that share a
            // point — URender::DrawLodMesh accumulates face normals into the point slots, Render.dll!0x133e).
            // Raw stored winding (w0,w1,w2) maps to Unity front faces unchanged (UnrealSpace remarks).
            var pn = new Vector3[pointCount];
            foreach (var f in m.Faces)
            {
                Vector3 a = pointPos[vp[f.W0]], b = pointPos[vp[f.W1]], c = pointPos[vp[f.W2]];
                var n = Vector3.Cross(b - a, c - a);
                pn[vp[f.W0]] += n; pn[vp[f.W1]] += n; pn[vp[f.W2]] += n;
            }
            var nrm = new Vector3[nv];
            for (int i = 0; i < nv; i++) nrm[i] = pn[vp[i]].sqrMagnitude > 0 ? pn[vp[i]].normalized : Vector3.up;

            var mesh = new UnityEngine.Mesh { name = d.Key, indexFormat = IndexFormat.UInt32 };
            mesh.vertices = pos;
            mesh.normals = nrm;
            mesh.uv = uv;
            mesh.colors32 = new Color32[nv]; // alpha 0 = unlit until FaithfulLighting writes UE1 vertex lighting

            var byMat = new SortedDictionary<int, List<int>>();
            foreach (var f in m.Faces)
            {
                if (!byMat.TryGetValue(f.MaterialIndex, out var l)) byMat[f.MaterialIndex] = l = new List<int>();
                // UE2 meshes map to Unity without the KW-UE1 mirror: their winding is reversed for Unity's front faces
                // (**uncertain** until compared with a capture; two-sided materials are unaffected).
                if (d.IsUe2) { l.Add(f.W0); l.Add(f.W2); l.Add(f.W1); }
                else { l.Add(f.W0); l.Add(f.W1); l.Add(f.W2); }
            }
            mesh.subMeshCount = byMat.Count;
            var subMat = new int[byMat.Count];
            int s = 0;
            foreach (var kv in byMat)
            {
                mesh.SetTriangles(kv.Value, s, false);
                subMat[s++] = kv.Key;
            }

            var asset = new MeshAsset { Data = d, Mesh = mesh, SubmeshMaterial = subMat, VertexPoint = vp };
            if (d.IsSkeletal) SetupSkin(asset, mesh, vp);
            mesh.RecalculateBounds();
            // Skinned/animated meshes move outside their bind bounds; keep culling conservative.
            var bb = mesh.bounds;
            bb.Expand(bb.size.magnitude);
            mesh.bounds = bb;
            mesh.UploadMeshData(false);
            return asset;
        }

        static void SetupSkin(MeshAsset asset, UnityEngine.Mesh mesh, int[] vp)
        {
            var sk = asset.Data.Skeletal;
            int nb = sk.RefSkeleton.Length;
            var perPoint = new List<BoneWeight1>[sk.Points.Length];
            if (sk.BoneWeightIdx.Length == 1)
            {
                // GetFrame single-bone branch (Engine.dll!0x11dc00): every point follows bone 0.
                for (int i = 0; i < perPoint.Length; i++) perPoint[i] = new List<BoneWeight1> { new BoneWeight1 { boneIndex = 0, weight = 1 } };
            }
            else
            {
                var inf = sk.InfluencesPerPoint();
                for (int i = 0; i < perPoint.Length; i++)
                {
                    var l = new List<BoneWeight1>();
                    if (i < inf.Length && inf[i] != null)
                        foreach (var (bone, weight, _) in inf[i])
                            l.Add(new BoneWeight1 { boneIndex = bone, weight = weight });
                    // Weights are used as stored (GetFrame does not renormalise); Unity wants them sorted descending.
                    l.Sort((a, b) => b.weight.CompareTo(a.weight));
                    if (l.Count == 0) l.Add(new BoneWeight1 { boneIndex = 0, weight = 1 });
                    perPoint[i] = l;
                }
            }
            var counts = new NativeArray<byte>(vp.Length, Allocator.Temp);
            int total = 0;
            for (int i = 0; i < vp.Length; i++) { counts[i] = (byte)perPoint[vp[i]].Count; total += counts[i]; }
            var weights = new NativeArray<BoneWeight1>(total, Allocator.Temp);
            int k = 0;
            for (int i = 0; i < vp.Length; i++)
                foreach (var bw in perPoint[vp[i]]) weights[k++] = bw;
            mesh.SetBoneWeights(counts, weights);
            counts.Dispose();
            weights.Dispose();

            var bind = SkeletalPose.BindGlobal(sk);
            var bp = new Matrix4x4[nb];
            for (int b = 0; b < nb; b++)
                bp[b] = Matrix4x4.TRS(UnrealSpace.SkeletalToUnity(bind[b].Translation, asset.Data.IsUe2), UnrealSpace.SkeletalToUnity(bind[b].Rotation, asset.Data.IsUe2), Vector3.one).inverse;
            mesh.bindposes = bp;
            asset.BindPoses = bp;
        }

        /// <summary>
        /// Creates the mesh frame hierarchy under <paramref name="parent"/> and returns the animator.
        /// <paramref name="materials"/> has one entry per submesh.
        /// </summary>
        public static UnrealAnimator Instantiate(MeshAsset asset, Material[] materials, Transform parent, float drawScale, string name = null)
        {
            var m = asset.Data.Lod;
            var frame = new GameObject(name ?? "MeshFrame").transform;
            frame.SetParent(parent, false);
            frame.localRotation = UnrealSpace.ToUnity(m.RotOrigin);
            frame.localScale = new Vector3(m.Scale.Y, m.Scale.Z, m.Scale.X) * (drawScale * UnrealSpace.UnitScale);
            var pivot = new GameObject("Pivot").transform;
            pivot.SetParent(frame, false);
            pivot.localPosition = -(asset.Data.IsSkeletal ? UnrealSpace.SkeletalToUnity(m.Origin, asset.Data.IsUe2) : UnrealSpace.UnrealToUnityUnscaled(m.Origin));

            var anim = pivot.gameObject.AddComponent<UnrealAnimator>();
            if (asset.Data.IsSkeletal)
            {
                var sk = asset.Data.Skeletal;
                var bones = new Transform[sk.RefSkeleton.Length];
                var local = SkeletalPose.BindLocal(sk);
                for (int b = 0; b < bones.Length; b++)
                {
                    var t = new GameObject(sk.RefSkeleton[b].Name).transform;
                    int p = sk.RefSkeleton[b].ParentIndex;
                    t.SetParent(b == 0 || p == b || p < 0 || p >= b ? pivot : bones[p], false);
                    t.localPosition = UnrealSpace.SkeletalToUnity(local[b].Translation, asset.Data.IsUe2);
                    t.localRotation = UnrealSpace.SkeletalToUnity(local[b].Rotation, asset.Data.IsUe2);
                    bones[b] = t;
                }
                var smr = pivot.gameObject.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = asset.Mesh;
                smr.bones = bones;
                smr.rootBone = pivot;
                smr.sharedMaterials = materials;
                smr.quality = SkinQuality.Auto;
                smr.updateWhenOffscreen = true;
                smr.localBounds = asset.Mesh.bounds;
                anim.Init(asset, bones, smr, null);
            }
            else
            {
                var mf = pivot.gameObject.AddComponent<MeshFilter>();
                var mr = pivot.gameObject.AddComponent<MeshRenderer>();
                // Vertex animation needs a per-instance copy of the mesh.
                var inst = UnityEngine.Object.Instantiate(asset.Mesh);
                inst.name = asset.Mesh.name + " (instance)";
                mf.sharedMesh = inst;
                mr.sharedMaterials = materials;
                anim.Init(asset, null, null, inst);
            }
            return anim;
        }

        public void Clear()
        {
            foreach (var a in _uploaded.Values) if (a != null) UnityObjects.Destroy(a.Mesh);
            _uploaded.Clear();
            _decoded.Clear();
        }
    }
}
