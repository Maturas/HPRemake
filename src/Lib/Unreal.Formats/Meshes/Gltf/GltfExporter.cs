using System;
using System.Collections.Generic;
using System.Linq;

namespace Unreal.Formats.Meshes.Gltf
{
    public sealed class GltfExportOptions
    {
        /// <summary>
        /// Metres per Unreal unit, applied as the scale of the top-level node (data stays in Unreal units).
        /// Default 0.02 (Harry, 82.9 uu, becomes 1.66 m). Use 1 for raw units.
        /// </summary>
        public float UnitScale = 0.02f;
        /// <summary>Multiply the top-level node scale by Mesh.Scale (MESHMAP SCALE), as the engine does at render.</summary>
        public bool ApplyMeshScale = true;
        public bool IncludeAnimations = true;
        /// <summary>Optional: returns PNG bytes for a texture path ("Skins.skharryTex0") to embed, or null.</summary>
        public Func<string, byte[]> TextureProvider;
    }

    /// <summary>Counts describing an exported document (for reports and tests).</summary>
    public sealed class GltfExportStats
    {
        public int Vertices, Triangles, Primitives, Joints, MaxInfluences, InfluenceSets, UnweightedPoints;
        public int Animations, Channels, DroppedDuplicateKeys, MorphTargets, EmbeddedTextures;
    }

    /// <summary>
    /// glTF 2.0 binary (.glb) export of HP1/HP2 SkeletalMesh (+ Animation) and LodMesh. Own JSON/binary writer, no packages.
    /// Coordinates: <see cref="MeshSpace"/> (skeletal raw (x,y,z) → glTF (y,z,x), faces written (w0,w2,w1)).
    /// Skinning: every influence is kept — JOINTS_n/WEIGHTS_n sets of 4, as many sets as the largest influence count
    /// (HP1 max 14 → 4 sets), sorted by weight so JOINTS_0 holds the strongest four, weights normalised to sum 1.
    /// Animation: one glTF animation per sequence, keys at the stored key times (seconds), values produced by
    /// <see cref="PoseEvaluator"/> (engine sampling rule), LINEAR (slerp/lerp, as ApplyAnim), plus a final key at
    /// TrackTime equal to key 0 because ApplyAnim interpolates from the last key back to the first (loop wrap).
    /// Notifies, group, rate, frames go into the animation's extras.
    /// </summary>
    public static class GltfExporter
    {
        public static byte[] ExportSkeletal(SkeletalMesh mesh, Animation anim, GltfExportOptions opt = null, GltfExportStats stats = null)
        {
            opt ??= new GltfExportOptions();
            stats ??= new GltfExportStats();
            var b = new GltfBuilder();
            int nb = mesh.RefSkeleton.Length;
            if (nb == 0) throw new ArgumentException($"{mesh}: no bones");

            // ---- vertices (one glTF vertex per wedge) -------------------------------------------------------
            bool ext = mesh.ExtWedges.Length > 0;
            int nw = ext ? mesh.ExtWedges.Length : mesh.Wedges.Length;
            int WedgeVertex(int w) => ext ? mesh.ExtWedges[w].VertexIndex : mesh.Wedges[w].VertexIndex;
            var pos = new float[nw * 3];
            var uv = new float[nw * 2];
            for (int w = 0; w < nw; w++)
            {
                var p = MeshSpace.SkeletalRawToGltf(mesh.Points[WedgeVertex(w)]);
                pos[3 * w] = p.X; pos[3 * w + 1] = p.Y; pos[3 * w + 2] = p.Z;
                if (ext) { uv[2 * w] = mesh.ExtWedges[w].U; uv[2 * w + 1] = mesh.ExtWedges[w].V; }
                else { uv[2 * w] = mesh.Wedges[w].U / 256f; uv[2 * w + 1] = mesh.Wedges[w].V / 256f; } // FORMAT §2.3: /256 (uncertain vs /255)
            }
            var gltfPoints = Array.ConvertAll(mesh.Points, MeshSpace.SkeletalRawToGltf);
            var faces = mesh.Faces;
            var normals = WedgeNormals(gltfPoints, faces, nw, WedgeVertex);

            // ---- skin weights ---------------------------------------------------------------------------
            var infl = mesh.InfluencesPerPoint();
            var merged = new List<(int Bone, float W)>[mesh.Points.Length];
            int maxInf = 1;
            for (int i = 0; i < merged.Length; i++)
            {
                var d = new Dictionary<int, float>();
                if (mesh.BoneWeightIdx.Length == 1) d[0] = 1f; // GetFrame single-bone branch: weights ignored
                else foreach (var (bone, wt, _) in infl[i]) if (wt > 0) d[bone] = (d.TryGetValue(bone, out var o) ? o : 0) + wt;
                if (d.Count == 0) { d[0] = 1f; stats.UnweightedPoints++; }
                var l = d.Select(kv => (kv.Key, kv.Value)).OrderByDescending(x => x.Value).ThenBy(x => x.Key).ToList();
                float sum = l.Sum(x => x.Value);
                for (int k = 0; k < l.Count; k++) l[k] = (l[k].Key, l[k].Value / sum);
                merged[i] = l;
                maxInf = Math.Max(maxInf, l.Count);
            }
            int sets = (maxInf + 3) / 4;
            stats.MaxInfluences = maxInf;
            stats.InfluenceSets = sets;

            var attrs = new JObj();
            attrs.Add("POSITION", b.FloatAccessor(pos, 3, GltfBuilder.ArrayBuffer));
            attrs.Add("NORMAL", b.FloatAccessor(normals, 3, GltfBuilder.ArrayBuffer));
            attrs.Add("TEXCOORD_0", b.FloatAccessor(uv, 2, GltfBuilder.ArrayBuffer));
            for (int s = 0; s < sets; s++)
            {
                var joints = new ushort[nw * 4];
                var weights = new float[nw * 4];
                for (int w = 0; w < nw; w++)
                {
                    var l = merged[WedgeVertex(w)];
                    for (int k = 0; k < 4; k++)
                    {
                        int idx = s * 4 + k;
                        if (idx < l.Count) { joints[w * 4 + k] = (ushort)l[idx].Bone; weights[w * 4 + k] = l[idx].W; }
                    }
                }
                attrs.Add("JOINTS_" + s, b.UShortAccessor(joints, 4, GltfBuilder.ArrayBuffer));
                attrs.Add("WEIGHTS_" + s, b.FloatAccessor(weights, 4, GltfBuilder.ArrayBuffer));
            }

            var matIndex = AddMaterials(b, mesh, opt, stats);
            var prims = Primitives(b, faces, attrs, matIndex, null, stats);
            b.Meshes.Add(new JObj().Add("name", mesh.Name).Add("primitives", prims));
            stats.Vertices = nw;

            // ---- skeleton nodes ---------------------------------------------------------------------------
            var bindLocal = SkeletalPose.BindLocal(mesh);
            var children = new List<int>[nb];
            for (int i = 0; i < nb; i++) children[i] = new List<int>();
            var roots = new List<int>();
            for (int i = 0; i < nb; i++)
            {
                int p = mesh.RefSkeleton[i].ParentIndex;
                if (i == 0 || p == i || p < 0 || p >= i) roots.Add(i);
                else children[p].Add(i);
            }
            const int boneNode0 = 1;
            var top = new JObj().Add("name", mesh.Name).Add("children", new JArr(roots.Select(r => (object)(boneNode0 + r))));
            var sc = opt.ApplyMeshScale ? MeshSpace.SkeletalRawToGltf(mesh.Scale) : new Vec3(1, 1, 1);
            sc = sc * opt.UnitScale;
            if (sc.X != 1 || sc.Y != 1 || sc.Z != 1) top.Add("scale", new JArr { sc.X, sc.Y, sc.Z });
            top.Add("extras", MeshExtras(mesh, opt));
            b.AddNode(top);
            for (int i = 0; i < nb; i++)
            {
                var t = MeshSpace.SkeletalRawToGltf(bindLocal[i].Translation);
                var q = MeshSpace.SkeletalRawToGltf(bindLocal[i].Rotation).Normalized();
                var node = new JObj().Add("name", mesh.RefSkeleton[i].Name)
                    .Add("translation", new JArr { t.X, t.Y, t.Z })
                    .Add("rotation", new JArr { q.X, q.Y, q.Z, q.W });
                if (children[i].Count > 0) node.Add("children", new JArr(children[i].Select(c => (object)(boneNode0 + c))));
                b.AddNode(node);
            }
            int meshNode = b.AddNode(new JObj().Add("name", mesh.Name + "_skin").Add("mesh", 0).Add("skin", 0));
            b.SceneNodes.Add(0);
            b.SceneNodes.Add(meshNode);

            // Inverse bind matrices from the same (normalised) node transforms, in glTF space, unscaled.
            var nodeLocal = new BoneTransform[nb];
            for (int i = 0; i < nb; i++)
                nodeLocal[i] = new BoneTransform(MeshSpace.SkeletalRawToGltf(bindLocal[i].Rotation).Normalized(), MeshSpace.SkeletalRawToGltf(bindLocal[i].Translation));
            var nodeGlobal = SkeletalPose.ToGlobal(mesh, nodeLocal);
            var ibm = new float[nb * 16];
            for (int i = 0; i < nb; i++) WriteInverseRigid(nodeGlobal[i], ibm, i * 16);
            int ibmAcc = b.FloatAccessor(ibm, 16, null, false);
            b.Skins.Add(new JObj().Add("name", mesh.Name).Add("inverseBindMatrices", ibmAcc)
                .Add("skeleton", roots.Count == 1 ? boneNode0 + roots[0] : (object)null) // must be a common root of all joints
                .Add("joints", new JArr(Enumerable.Range(0, nb).Select(i => (object)(boneNode0 + i)))));
            stats.Joints = nb;

            // ---- animations -------------------------------------------------------------------------------
            if (anim != null && opt.IncludeAnimations) AddSkeletalAnimations(b, mesh, anim, boneNode0, stats);
            b.AssetExtras = new JObj().Add("source", $"{mesh.PackageName}.{mesh.Name}")
                .Add("animation", anim != null ? $"{anim.PackageName}.{anim.Name}" : null)
                .Add("unitScale", opt.UnitScale)
                .Add("coordinates", "Unreal skeletal raw (x,y,z) -> glTF (y,z,x); faces (w0,w2,w1); see Unreal.Formats.Meshes.MeshSpace");
            return b.ToGlb();
        }

        static void AddSkeletalAnimations(GltfBuilder b, SkeletalMesh mesh, Animation anim, int boneNode0, GltfExportStats stats)
        {
            var ev = new PoseEvaluator(mesh, anim);
            int single = -1;
            int n = Math.Min(anim.AnimSeqs.Count, anim.Moves.Length);
            for (int s = 0; s < n; s++)
            {
                var seq = anim.AnimSeqs[s];
                var move = anim.Moves[s];
                var samplers = new JArr();
                var channels = new JArr();
                var inputCache = new Dictionary<string, int>();
                for (int bone = 0; bone < mesh.RefSkeleton.Length; bone++)
                {
                    var tracks = ev.TracksAffecting(s, bone);
                    if (tracks.Count == 0) continue; // unanimated: stays at the bind pose, like the engine (RefSkeleton)
                    var times = SampleTimes(tracks, move.TrackTime, stats);
                    bool constPos = tracks.Count == 1 && tracks[0].KeyPos.Length <= 1;

                    var rot = new float[times.Length * 4];
                    var tr = new float[times.Length * 3];
                    Quat prevQ = Quat.Identity;
                    for (int k = 0; k < times.Length; k++)
                    {
                        var lt = ev.SampleBoneLocal(s, bone, times[k]);
                        var q = MeshSpace.SkeletalRawToGltf(lt.Rotation).Normalized();
                        if (k > 0 && Quat.Dot(prevQ, q) < 0) q = -q; // keep the shortest arc, like SlerpQuat
                        prevQ = q;
                        rot[4 * k] = q.X; rot[4 * k + 1] = q.Y; rot[4 * k + 2] = q.Z; rot[4 * k + 3] = q.W;
                        var t = MeshSpace.SkeletalRawToGltf(lt.Translation);
                        tr[3 * k] = t.X; tr[3 * k + 1] = t.Y; tr[3 * k + 2] = t.Z;
                    }
                    int input = InputAccessor(b, times, inputCache);
                    samplers.Add(new JObj().Add("input", input).Add("interpolation", "LINEAR").Add("output", b.PackedFloatAccessor(rot, 4)));
                    channels.Add(new JObj().Add("sampler", samplers.Count - 1)
                        .Add("target", new JObj().Add("node", boneNode0 + bone).Add("path", "rotation")));
                    if (constPos && times.Length > 1)
                    {
                        if (single < 0) single = b.PackedFloatAccessor(new[] { 0f }, 1);
                        samplers.Add(new JObj().Add("input", single).Add("interpolation", "LINEAR").Add("output", b.PackedFloatAccessor(new[] { tr[0], tr[1], tr[2] }, 3)));
                    }
                    else samplers.Add(new JObj().Add("input", input).Add("interpolation", "LINEAR").Add("output", b.PackedFloatAccessor(tr, 3)));
                    channels.Add(new JObj().Add("sampler", samplers.Count - 1)
                        .Add("target", new JObj().Add("node", boneNode0 + bone).Add("path", "translation")));
                }
                if (channels.Count == 0) continue;
                var notifies = new JArr(seq.Notifys.Select(nf => (object)new JObj().Add("function", nf.Function).Add("time", nf.Time)
                    .Add("seconds", nf.Time * move.TrackTime)));
                b.Animations.Add(new JObj().Add("name", seq.Name).Add("channels", channels).Add("samplers", samplers)
                    .Add("extras", new JObj().Add("group", seq.Group).Add("frames", seq.NumFrames).Add("rate", seq.Rate)
                        .Add("trackTime", move.TrackTime).Add("notifies", notifies)));
                stats.Animations++;
                stats.Channels += channels.Count;
            }
        }

        /// <summary>Key times of the tracks (union), strictly increasing, plus the loop-wrap key at TrackTime.</summary>
        static float[] SampleTimes(List<AnalogTrack> tracks, float trackTime, GltfExportStats stats)
        {
            var list = new List<float>();
            bool multi = false;
            foreach (var t in tracks)
            {
                if (t.NumKeys > 1) multi = true;
                list.AddRange(t.KeyTime);
            }
            if (list.Count == 0) list.Add(0f);
            list.Sort();
            var res = new List<float>(list.Count + 1);
            foreach (float x in list)
            {
                if (res.Count > 0 && !(x > res[res.Count - 1])) { if (tracks.Count == 1) stats.DroppedDuplicateKeys++; continue; }
                res.Add(x);
            }
            if (multi && trackTime > res[res.Count - 1]) res.Add(trackTime);
            return res.ToArray();
        }

        static int InputAccessor(GltfBuilder b, float[] times, Dictionary<string, int> cache)
        {
            string key = string.Join(",", times.Select(t => BitConverter.SingleToInt32Bits(t)));
            if (!cache.TryGetValue(key, out int acc))
            {
                acc = b.PackedFloatAccessor(times, 1);
                cache[key] = acc;
            }
            return acc;
        }

        /// <summary>Column-major inverse of a rigid transform: [Rᵀ | −Rᵀt].</summary>
        static void WriteInverseRigid(BoneTransform g, float[] m, int o)
        {
            double x = g.Rotation.X, y = g.Rotation.Y, z = g.Rotation.Z, w = g.Rotation.W;
            // R (row r, column c)
            double r00 = 1 - 2 * (y * y + z * z), r01 = 2 * (x * y - z * w), r02 = 2 * (x * z + y * w);
            double r10 = 2 * (x * y + z * w), r11 = 1 - 2 * (x * x + z * z), r12 = 2 * (y * z - x * w);
            double r20 = 2 * (x * z - y * w), r21 = 2 * (y * z + x * w), r22 = 1 - 2 * (x * x + y * y);
            double tx = g.Translation.X, ty = g.Translation.Y, tz = g.Translation.Z;
            // Inverse: M = Rᵀ, column-major m[col*4+row] = M[row][col] = R[col][row]
            m[o + 0] = (float)r00; m[o + 1] = (float)r01; m[o + 2] = (float)r02; m[o + 3] = 0;
            m[o + 4] = (float)r10; m[o + 5] = (float)r11; m[o + 6] = (float)r12; m[o + 7] = 0;
            m[o + 8] = (float)r20; m[o + 9] = (float)r21; m[o + 10] = (float)r22; m[o + 11] = 0;
            m[o + 12] = (float)-(r00 * tx + r10 * ty + r20 * tz);
            m[o + 13] = (float)-(r01 * tx + r11 * ty + r21 * tz);
            m[o + 14] = (float)-(r02 * tx + r12 * ty + r22 * tz);
            m[o + 15] = 1;
        }

        static JObj MeshExtras(Mesh mesh, GltfExportOptions opt)
        {
            var e = new JObj().Add("package", mesh.PackageName).Add("class", mesh.ClassName)
                .Add("origin", new JArr { mesh.Origin.X, mesh.Origin.Y, mesh.Origin.Z })
                .Add("scale", new JArr { mesh.Scale.X, mesh.Scale.Y, mesh.Scale.Z })
                .Add("rotOrigin", new JArr { mesh.RotOrigin.Pitch, mesh.RotOrigin.Yaw, mesh.RotOrigin.Roll })
                .Add("textures", new JArr(mesh.Textures.Select(t => (object)(t ?? "None"))));
            if (mesh is SkeletalMesh sk)
            {
                e.Add("defaultAnimation", sk.DefaultAnimation);
                if (sk.WeaponBoneIndex >= 0 && sk.WeaponBoneIndex < sk.RefSkeleton.Length)
                    e.Add("weaponBone", sk.RefSkeleton[sk.WeaponBoneIndex].Name);
            }
            return e;
        }

        // ---- materials / primitives ----------------------------------------------------------------------

        static Dictionary<int, int> AddMaterials(GltfBuilder b, LodMesh mesh, GltfExportOptions opt, GltfExportStats stats)
        {
            var map = new Dictionary<int, int>();
            var imageCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var used = mesh.Faces.Select(f => (int)f.MaterialIndex).Distinct().OrderBy(x => x);
            foreach (int mi in used)
            {
                string tex = mesh.MaterialTexture(mi);
                uint flags = mi < mesh.Materials.Length ? mesh.Materials[mi].PolyFlags : 0;
                string name = tex != null ? tex.Substring(tex.LastIndexOf('.') + 1) : $"mat{mi}";
                var pbr = new JObj().Add("baseColorFactor", new JArr { 1f, 1f, 1f, 1f });
                if (tex != null && opt.TextureProvider != null)
                {
                    if (!imageCache.TryGetValue(tex, out int texIndex))
                    {
                        texIndex = -1;
                        byte[] png = null;
                        try { png = opt.TextureProvider(tex); } catch { png = null; }
                        if (png != null && png.Length > 8)
                        {
                            int view = b.AddBufferView(png, null);
                            b.Images.Add(new JObj().Add("name", name).Add("bufferView", view).Add("mimeType", "image/png"));
                            if (b.Samplers.Count == 0) b.Samplers.Add(new JObj().Add("wrapS", 10497).Add("wrapT", 10497));
                            b.Textures.Add(new JObj().Add("sampler", 0).Add("source", b.Images.Count - 1));
                            texIndex = b.Textures.Count - 1;
                            stats.EmbeddedTextures++;
                        }
                        imageCache[tex] = texIndex;
                    }
                    if (texIndex >= 0) pbr.Add("baseColorTexture", new JObj().Add("index", texIndex));
                }
                pbr.Add("metallicFactor", 0f).Add("roughnessFactor", 1f);
                var m = new JObj().Add("name", name).Add("pbrMetallicRoughness", pbr);
                if ((flags & PolyFlags.Translucent) != 0) m.Add("alphaMode", "BLEND");
                else if ((flags & PolyFlags.Masked) != 0) m.Add("alphaMode", "MASK").Add("alphaCutoff", 0.5f);
                if ((flags & PolyFlags.TwoSided) != 0) m.Add("doubleSided", true);
                m.Add("extras", new JObj().Add("texture", tex ?? "None").Add("polyFlags", flags).Add("materialIndex", mi));
                b.Materials.Add(m);
                map[mi] = b.Materials.Count - 1;
            }
            return map;
        }

        static JArr Primitives(GltfBuilder b, MeshFace[] faces, JObj attrs, Dictionary<int, int> matIndex, JArr targets, GltfExportStats stats)
        {
            var prims = new JArr();
            foreach (var g in faces.GroupBy(f => (int)f.MaterialIndex).OrderBy(g => g.Key))
            {
                var idx = new List<int>();
                foreach (var f in g)
                {
                    // Stored winding is clockwise seen from outside in raw space (MeshSpace remarks): write (w0, w2, w1).
                    idx.Add(f.W0); idx.Add(f.W2); idx.Add(f.W1);
                }
                var p = new JObj().Add("attributes", attrs).Add("indices", b.IndexAccessor(idx.ToArray()))
                    .Add("material", matIndex[g.Key]).Add("mode", 4).Add("targets", targets);
                prims.Add(p);
                stats.Triangles += idx.Count / 3;
                stats.Primitives++;
            }
            return prims;
        }

        /// <summary>Smooth per-point normals (area weighted, glTF winding), copied to each wedge.</summary>
        static float[] WedgeNormals(Vec3[] points, MeshFace[] faces, int wedgeCount, Func<int, int> wedgeVertex)
        {
            var acc = new Vec3[points.Length];
            foreach (var f in faces)
            {
                int a = wedgeVertex(f.W0), c = wedgeVertex(f.W1), bb = wedgeVertex(f.W2); // glTF order (w0, w2, w1)
                var n = Vec3.Cross(points[bb] - points[a], points[c] - points[a]);
                acc[a] += n; acc[bb] += n; acc[c] += n;
            }
            var res = new float[wedgeCount * 3];
            for (int w = 0; w < wedgeCount; w++)
            {
                var n = acc[wedgeVertex(w)].Normalized(new Vec3(0, 1, 0));
                res[3 * w] = n.X; res[3 * w + 1] = n.Y; res[3 * w + 2] = n.Z;
            }
            return res;
        }

        // ---- LodMesh (vertex animation) --------------------------------------------------------------------

        /// <summary>
        /// LodMesh export: frame 0 as the base mesh, every further frame as a morph target, each sequence as a weights
        /// animation (one-hot per frame, LINEAR = the engine's vertex lerp, plus a wrap key back to the first frame).
        /// Vertices are Verts[frame*FrameVerts + wedge.iVertex] (FORMAT §4), in Unreal space (MeshSpace remarks, uncertain).
        /// </summary>
        public static byte[] ExportLodMesh(LodMesh mesh, GltfExportOptions opt = null, GltfExportStats stats = null)
        {
            opt ??= new GltfExportOptions();
            stats ??= new GltfExportStats();
            if (mesh.FrameVerts <= 0 || mesh.Verts.Length < mesh.FrameVerts) throw new ArgumentException($"{mesh}: no vertex frames");
            int frames = Math.Max(1, Math.Min(mesh.AnimFrames, mesh.Verts.Length / mesh.FrameVerts));
            var b = new GltfBuilder();
            int nw = mesh.Wedges.Length;
            int WedgeVertex(int w) => mesh.Wedges[w].VertexIndex;
            Vec3[] Frame(int f)
            {
                var v = new Vec3[mesh.FrameVerts];
                for (int i = 0; i < v.Length; i++) v[i] = MeshSpace.UnrealToGltf(mesh.FrameVertex(f, i));
                return v;
            }
            var f0 = Frame(0);
            var pos = new float[nw * 3];
            var uv = new float[nw * 2];
            for (int w = 0; w < nw; w++)
            {
                var p = f0[WedgeVertex(w)];
                pos[3 * w] = p.X; pos[3 * w + 1] = p.Y; pos[3 * w + 2] = p.Z;
                uv[2 * w] = mesh.Wedges[w].U / 256f;
                uv[2 * w + 1] = mesh.Wedges[w].V / 256f;
            }
            var attrs = new JObj()
                .Add("POSITION", b.FloatAccessor(pos, 3, GltfBuilder.ArrayBuffer))
                .Add("NORMAL", b.FloatAccessor(WedgeNormals(f0, mesh.Faces, nw, WedgeVertex), 3, GltfBuilder.ArrayBuffer))
                .Add("TEXCOORD_0", b.FloatAccessor(uv, 2, GltfBuilder.ArrayBuffer));
            JArr targets = null;
            if (frames > 1)
            {
                targets = new JArr();
                for (int f = 1; f < frames; f++)
                {
                    var fv = Frame(f);
                    var d = new float[nw * 3];
                    for (int w = 0; w < nw; w++)
                    {
                        var dv = fv[WedgeVertex(w)] - f0[WedgeVertex(w)];
                        d[3 * w] = dv.X; d[3 * w + 1] = dv.Y; d[3 * w + 2] = dv.Z;
                    }
                    targets.Add(new JObj().Add("POSITION", b.FloatAccessor(d, 3, GltfBuilder.ArrayBuffer)));
                }
                stats.MorphTargets = frames - 1;
            }
            var matIndex = AddMaterials(b, mesh, opt, stats);
            var meshObj = new JObj().Add("name", mesh.Name).Add("primitives", Primitives(b, mesh.Faces, attrs, matIndex, targets, stats));
            if (targets != null) meshObj.Add("weights", new JArr(Enumerable.Repeat((object)0f, frames - 1)));
            b.Meshes.Add(meshObj);
            stats.Vertices = nw;

            var sc = opt.ApplyMeshScale ? new Vec3(mesh.Scale.Y, mesh.Scale.Z, mesh.Scale.X) : new Vec3(1, 1, 1);
            sc = sc * opt.UnitScale;
            var node = new JObj().Add("name", mesh.Name).Add("mesh", 0);
            if (sc.X != 1 || sc.Y != 1 || sc.Z != 1) node.Add("scale", new JArr { sc.X, sc.Y, sc.Z });
            node.Add("extras", MeshExtras(mesh, opt));
            b.AddNode(node);
            b.SceneNodes.Add(0);

            if (targets != null && opt.IncludeAnimations)
            {
                int nt = frames - 1;
                foreach (var seq in mesh.AnimSeqs)
                {
                    int nf = Math.Min(seq.NumFrames, frames - seq.StartFrame);
                    if (nf <= 0 || seq.StartFrame < 0) continue;
                    float rate = seq.Rate > 0 ? seq.Rate : 30f;
                    var times = new List<float>();
                    var frameOf = new List<int>();
                    for (int k = 0; k < nf; k++) { times.Add(k / rate); frameOf.Add(seq.StartFrame + k); }
                    if (nf > 1) { times.Add(nf / rate); frameOf.Add(seq.StartFrame); } // UE1 vertex anims loop back to the first frame
                    var wts = new float[times.Count * nt];
                    for (int k = 0; k < times.Count; k++)
                        if (frameOf[k] > 0) wts[k * nt + frameOf[k] - 1] = 1f;
                    var sampler = new JObj().Add("input", b.PackedFloatAccessor(times.ToArray(), 1)).Add("interpolation", "LINEAR")
                        .Add("output", b.PackedFloatAccessor(wts, 1));
                    var notifies = new JArr(seq.Notifys.Select(nf2 => (object)new JObj().Add("function", nf2.Function).Add("time", nf2.Time)));
                    b.Animations.Add(new JObj().Add("name", seq.Name)
                        .Add("channels", new JArr { new JObj().Add("sampler", 0).Add("target", new JObj().Add("node", 0).Add("path", "weights")) })
                        .Add("samplers", new JArr { sampler })
                        .Add("extras", new JObj().Add("group", seq.Group).Add("frames", seq.NumFrames).Add("startFrame", seq.StartFrame)
                            .Add("rate", seq.Rate).Add("notifies", notifies)));
                    stats.Animations++;
                    stats.Channels++;
                }
            }
            b.AssetExtras = new JObj().Add("source", $"{mesh.PackageName}.{mesh.Name}").Add("unitScale", opt.UnitScale)
                .Add("coordinates", "Unreal (x,y,z) -> glTF (-y,z,x); faces (w0,w2,w1); see Unreal.Formats.Meshes.MeshSpace");
            return b.ToGlb();
        }
    }
}
