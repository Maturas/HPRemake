using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Meshes
{
    /// <summary>
    /// UE2 (HP3, package v126–v129) USkeletalMesh and UMeshAnimation readers (H3.3). Both produce the KW-UE1 classes
    /// <see cref="SkeletalMesh"/> / <see cref="Animation"/> so the remake's skinning and pose code is shared:
    ///
    /// SkeletalMesh = ULodMesh::Serialize (HP3 Engine.dll !0x10441230; ported from tools/hp3/skelanim.py
    /// read_skelmesh_head, which reads every HP3 mesh head) + USkeletalMesh::Serialize (!0x104fa080): Points2,
    /// RefSkeleton, Animation, SkeletalDepth, WeightIndices, BoneInfluences, AttachAliases/BoneNames/Coords, then (LOD
    /// version ≥ 2) LODModels (TArray of FStaticLODModel, element serializer thunk 0x104f94a0): SkinningData
    /// (TArray&lt;DWORD&gt;), SkinPoints (16-byte elements, thunk 0x104ecf00), NumDynWedges, SmoothSections/RigidSections
    /// (9 × WORD, thunk 0x104e31b0), SmoothIndices/RigidIndices (FRawIndexBuffer: TArray&lt;WORD&gt; + Revision),
    /// VertexStream (FSkinVertexStream: 3 INT + TArray of 32-byte vertices), then the lazy arrays VertInfluences (8),
    /// Wedges, Faces (8), Points (12), then LODDistanceFactor, LODHysteresis, NumSharedVerts, LODMaxInfluences + 2 INT.
    /// Only the first (full-detail) LOD model's raw arrays are kept: Points, Wedges (float UVs → <see cref="SkeletalMesh.ExtWedges"/>),
    /// Faces and VertInfluences (regrouped per bone into BoneWeightIdx/BoneWeights; LocalPoints from the bind pose).
    /// The lazy arrays carry their end offset, which every read checks.
    /// </summary>
    public static class Ue2SkeletalMeshReader
    {
        public static bool IsUe2(Package pkg) => pkg.Version >= 100;

        /// <summary>Per-mesh LOD information beside the shared classes (counts for tests/reports).</summary>
        public sealed class Info
        {
            public int LodVersion, LodModels, SmoothSections, RigidSections, VertexStreamVerts;
            public string[] AttachAliases = Array.Empty<string>(), AttachBones = Array.Empty<string>();
            public Coords[] AttachCoords = Array.Empty<Coords>();
            /// <summary>Material object references of ULodMesh.Textures (Shaders, FinalBlends, textures …) as "Package.Group.Name".</summary>
            public string[] MaterialPaths = Array.Empty<string>();
        }

        public static SkeletalMesh Read(Package pkg, ExportEntry e) => Read(pkg, e, out _);

        public static SkeletalMesh Read(Package pkg, ExportEntry e, out Info info)
        {
            var m = new SkeletalMesh { PackageName = pkg.Name, Name = e.Name, ClassName = e.ClassName, ExportRef = e.Ref, PackageVersion = pkg.Version };
            info = new Info();
            ObjectReader.ReadObject(pkg, e, out var r);
            var c = new MeshStream(pkg, r);
            // UPrimitive
            m.BoundingBox = c.Box();
            m.BoundingSphere = c.Sphere();
            // ULodMesh (UE2)
            var lodWedges = ReadLodMeshHead(c, m, out int lodVersion);
            info.LodVersion = lodVersion;
            info.MaterialPaths = m.Textures;
            // USkeletalMesh
            m.LocalPoints = Array.Empty<Vec3>();
            var points2 = c.Array(c.Vec, 12);
            m.RefSkeleton = c.Array(() => new MeshBone
            {
                Name = c.Name(),
                Flags = r.U32(),
                Orientation = new Quat(r.F32(), r.F32(), r.F32(), r.F32()),
                Position = c.Vec(),
                Length = r.F32(),
                Size = c.Vec(),
                NumChildren = r.I32(),
                ParentIndex = r.I32(),
            }, 40);
            // A few meshes (Scabbers, Buckbeak, McGonagall, Flitwick, topiaries) store non-unit bone quaternions: normalised
            // here so the shared float skinning and Unity's bind poses agree.
            foreach (var b in m.RefSkeleton) b.Orientation = Normalize(b.Orientation);
            m.DefaultAnimationRef = r.Index();
            m.DefaultAnimation = c.ObjectPath(m.DefaultAnimationRef);
            m.SkeletalDepth = r.I32();
            c.Array(() => { r.Skip(8); return 0; }, 8);     // WeightIndices (legacy)
            c.Array(() => { r.Skip(4); return 0; }, 4);     // BoneInfluences (legacy)
            info.AttachAliases = c.Array(c.Name);
            info.AttachBones = c.Array(c.Name);
            info.AttachCoords = c.Array(() => new Coords { Origin = c.Vec(), XAxis = c.Vec(), YAxis = c.Vec(), ZAxis = c.Vec() }, 48);
            if (lodVersion < 2)
                throw new UFormatException($"{pkg.Name}.{e.Path}: UE2 skeletal LOD version {lodVersion} (legacy LODs) not supported");

            int nLod = c.Count(16);
            info.LodModels = nLod;
            for (int l = 0; l < nLod; l++)
            {
                c.Array(() => r.U32(), 4);                                // SkinningData
                c.Array(() => { r.Skip(16); return 0; }, 16);             // SkinPoints
                r.I32();                                                  // NumDynWedges
                int smooth = c.Array(() => { r.Skip(18); return 0; }, 18).Length;
                int rigid = c.Array(() => { r.Skip(18); return 0; }, 18).Length;
                c.Array(() => r.U16(), 2); r.I32();                       // SmoothIndices
                c.Array(() => r.U16(), 2); r.I32();                       // RigidIndices
                r.I32(); r.I32(); r.I32();                                // VertexStream header (persistent part)
                int vs = c.Array(() => { r.Skip(32); return 0; }, 32).Length;
                var infl = c.Lazy(() => (Weight: r.F32(), Point: r.U16(), Bone: r.U16()));
                var wedges = c.Lazy(() => new MeshExtWedge { VertexIndex = r.U16(), U = r.F32(), V = r.F32() });
                var faces = c.Lazy(() => new MeshFace { W0 = r.U16(), W1 = r.U16(), W2 = r.U16(), MaterialIndex = r.U16() });
                var points = c.Lazy(c.Vec);
                r.F32(); r.F32(); r.I32(); r.I32(); r.I32(); r.I32();
                if (l != 0) continue;
                info.SmoothSections = smooth;
                info.RigidSections = rigid;
                info.VertexStreamVerts = vs;
                m.Points = points;
                m.ExtWedges = wedges;
                m.Faces = faces;
                m.Wedges = Array.ConvertAll(wedges, w => new MeshWedge { VertexIndex = w.VertexIndex });
                BuildWeights(m, infl);
            }
            if (nLod == 0)
            {
                // Not seen in HP3; keep the base arrays.
                m.Points = points2;
                m.ExtWedges = lodWedges;
                m.Wedges = Array.ConvertAll(lodWedges, w => new MeshWedge { VertexIndex = w.VertexIndex });
            }
            // The rest (Points/Wedges/Triangles/VertInfluences of the import data, CollapseWedge, AuthKey, v124+ fields)
            // is not needed for drawing; LeftoverBytes reports it.
            m.LeftoverBytes = r.Limit - r.Position;
            return m;
        }

        /// <summary>
        /// ULodMesh::Serialize (UE2, HP3 Engine.dll !0x10441230) after UPrimitive: shared by USkeletalMesh and UVertMesh.
        /// Returns the ULodMesh float-UV wedges; fills Verts (packed FMeshVert), Textures, Scale/Origin/RotOrigin,
        /// FaceLevel, Faces, CollapseWedgeThus, Materials and the LOD parameters.
        /// </summary>
        internal static MeshExtWedge[] ReadLodMeshHead(MeshStream c, LodMesh m, out int lodVersion)
        {
            var r = c.R;
            lodVersion = r.I32();
            m.FrameVerts = r.I32();                       // VertexCount
            m.Verts = c.Array(() => r.U32(), 4);
            m.TextureRefs = c.Array(() => r.Index());
            m.Textures = Array.ConvertAll(m.TextureRefs, c.ObjectPath);
            m.Scale = c.Vec();
            m.Origin = c.Vec();
            m.RotOrigin = new Rotator(r.I32(), r.I32(), r.I32());
            m.FaceLevel = c.Array(() => r.U16(), 2);
            m.Faces = c.Array(() => new MeshFace { W0 = r.U16(), W1 = r.U16(), W2 = r.U16(), MaterialIndex = r.U16() }, 8);
            m.CollapseWedgeThus = c.Array(() => r.U16(), 2);
            var lodWedges = c.Array(() => new MeshExtWedge { VertexIndex = r.U16(), U = r.F32(), V = r.F32() }, 10);
            m.Materials = c.Array(() => new MeshMaterial { PolyFlags = r.U32(), TextureIndex = r.I32() }, 8);
            m.MeshScaleMax = r.F32();
            m.LODHysteresis = r.F32();
            m.LODStrength = r.F32();
            m.LODMinVerts = r.I32();
            m.LODMorph = r.F32();
            m.LODZDisplace = r.F32();
            if (lodVersion >= 3)
            {
                r.I32();          // HasImpostor
                r.Index();        // SpriteMaterial
                r.Skip(36);       // ImpScale, ImpLocation, ImpRotation
                r.Skip(16);       // ImpSpaceMode, ImpDrawMode, ImpLightMode + 1 INT (skelanim.py, verified on all meshes)
            }
            if (lodVersion >= 4) r.F32(); // SkinTesselationFactor
            return lodWedges;
        }

        internal static Quat Normalize(Quat q)
        {
            double l = Math.Sqrt((double)q.X * q.X + (double)q.Y * q.Y + (double)q.Z * q.Z + (double)q.W * q.W);
            return l > 1e-9 && Math.Abs(l - 1.0) > 1e-6 ? new Quat((float)(q.X / l), (float)(q.Y / l), (float)(q.Z / l), (float)(q.W / l)) : q;
        }

        /// <summary>Influences (weight, point, bone) regrouped per bone as the KW-UE1 layout; LocalPoints = point in the bone's bind frame.</summary>
        static void BuildWeights(SkeletalMesh m, (float Weight, ushort Point, ushort Bone)[] infl)
        {
            int nb = m.RefSkeleton.Length;
            var perBone = new List<(ushort Point, float Weight)>[nb];
            for (int b = 0; b < nb; b++) perBone[b] = new List<(ushort, float)>();
            var covered = new bool[m.Points.Length];
            foreach (var i in infl)
                if (i.Bone < nb && i.Point < covered.Length) { perBone[i.Bone].Add((i.Point, i.Weight)); covered[i.Point] = true; }
            // Not in the data's influences: a point follows bone 0 (keeps its bind position; not seen to matter in HP3).
            for (int p = 0; p < covered.Length; p++)
                if (!covered[p] && nb > 0) perBone[0].Add(((ushort)p, 1f));
            // Point order inside each bone (the shared single-bone skinning path reads LocalPoints[i] as point i).
            foreach (var l in perBone) l.Sort((a, b) => a.Point.CompareTo(b.Point));
            var idx = new BoneInfIndex[nb];
            var w = new List<BoneInfluence>(infl.Length);
            var local = new List<Vec3>(infl.Length);
            var bind = SkeletalPose.BindGlobal(m);
            for (int b = 0; b < nb; b++)
            {
                idx[b] = new BoneInfIndex { WeightIndex = (ushort)Math.Min(w.Count, ushort.MaxValue), Number = (ushort)perBone[b].Count };
                foreach (var (p, wt) in perBone[b])
                {
                    w.Add(new BoneInfluence { PointIndex = p, BoneWeight = (ushort)Math.Max(0, Math.Min(65535, (int)Math.Round(wt * 65535f))) });
                    local.Add(p < m.Points.Length ? bind[b].Rotation.Conjugate.Rotate(m.Points[p] - bind[b].Translation) : default);
                }
            }
            m.BoneWeightIdx = idx;
            m.BoneWeights = w.ToArray();
            m.LocalPoints = local.ToArray();
        }
    }

    /// <summary>
    /// UE2 UMeshAnimation (HP3 .ukx; port of tools/hp3/skelanim.py read_meshanim, which parses every HP3 MeshAnimation to
    /// the export end): Version, RefBones (FNamedBone), Moves (MotionChunk: RootSpeed3D, TrackTime, StartBone, Flags,
    /// BoneIndices, AnimTracks + RootTrack — AnalogTrack {Flags, TArray&lt;FQuat&gt;, TArray&lt;FVector&gt;, TArray&lt;FLOAT&gt; KeyTime} —
    /// and one KW byte), AnimSeqs (a KW leading FLOAT, Name, Groups, StartFrame, NumFrames, Notifys {Time, Function,
    /// NotifyObject}, Rate). Keys are stored as floats (no KW-UE1 pools). Converted into <see cref="Animation"/>.
    /// </summary>
    public static class Ue2MeshAnimationReader
    {
        public static bool IsMeshAnimation(string className) => string.Equals(className, "MeshAnimation", StringComparison.OrdinalIgnoreCase);

        public static Animation Read(Package pkg, ExportEntry e)
        {
            var a = new Animation { PackageName = pkg.Name, Name = e.Name, ExportRef = e.Ref };
            ObjectReader.ReadObject(pkg, e, out var r);
            var c = new MeshStream(pkg, r);
            r.I32(); // Version
            a.RefBones = c.Array(() => new NamedBone { Name = c.Name(), Flags = r.U32(), ParentIndex = r.I32() }, 9);
            a.Moves = c.Array(() =>
            {
                var m = new MotionChunk { RootSpeed3D = c.Vec(), TrackTime = r.F32(), StartBone = r.I32(), Flags = r.U32() };
                m.BoneIndices = c.Array(() => r.I32(), 4);
                m.AnimTracks = c.Array(() => ReadTrack(c), 4);
                ReadTrack(c);  // RootTrack
                r.U8();        // KW/v129 byte per chunk (skelanim.py)
                return m;
            }, 20);
            a.AnimSeqs = new List<MeshAnimSeq>(c.Array(() =>
            {
                r.F32(); // KW leading float per sequence (0.5 / 0.0; meaning not verified)
                var s = new MeshAnimSeq { Name = c.Name() };
                var groups = c.Array(c.Name);
                s.Group = groups.Length > 0 ? groups[0] : "None";
                s.StartFrame = r.I32();
                s.NumFrames = r.I32();
                int n = c.Count(9);
                for (int i = 0; i < n; i++)
                {
                    var no = new MeshAnimNotify { Time = r.F32(), Function = c.Name() };
                    r.Index(); // NotifyObject
                    s.Notifys.Add(no);
                }
                s.Rate = r.F32();
                return s;
            }, 16));
            a.LeftoverBytes = r.Limit - r.Position;
            a.PoolsExactlyUsed = true;
            // UE2 stores TrackTime and KeyTime in frames (HP3: TrackTime = NumFrames, e.g. 259 for a 259-frame sequence);
            // the shared pose code (KW-UE1 layout) runs in seconds: divide by the sequence's Rate.
            for (int i = 0; i < a.Moves.Length && i < a.AnimSeqs.Count; i++)
            {
                float rate = a.AnimSeqs[i].Rate > 0f ? a.AnimSeqs[i].Rate : 30f;
                var mv = a.Moves[i];
                mv.TrackTime /= rate;
                foreach (var t in mv.AnimTracks)
                    for (int k = 0; k < t.KeyTime.Length; k++) t.KeyTime[k] /= rate;
            }
            return a;
        }

        static AnalogTrack ReadTrack(MeshStream c)
        {
            var r = c.R;
            var t = new AnalogTrack { Flags = r.U32() };
            t.KeyQuat = c.Array(() => Ue2SkeletalMeshReader.Normalize(new Quat(r.F32(), r.F32(), r.F32(), r.F32())), 16);
            t.KeyPos = c.Array(c.Vec, 12);
            t.KeyTime = c.Array(() => r.F32(), 4);
            t.TimeScale = 1f;
            // SampleTrack uses KeyQuat.Length ≥ NumKeys (KeyTime.Length): a constant track may store one rotation.
            if (t.KeyQuat.Length < t.KeyTime.Length && t.KeyQuat.Length > 0)
            {
                var q = new Quat[t.KeyTime.Length];
                for (int k = 0; k < q.Length; k++) q[k] = t.KeyQuat[Math.Min(k, t.KeyQuat.Length - 1)];
                t.KeyQuat = q;
            }
            return t;
        }
    }
}
