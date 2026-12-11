using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Meshes
{
    /// <summary>
    /// UMesh (+ UPrimitive) as serialised by HP1 (KnowWonder UE1, v61–v76) and HP2 (v79).
    /// Field order: UPrimitive::Serialize Engine.dll!0xf9db0, UMesh::Serialize Engine.dll!0xb7930 — identical to UT436
    /// (work/hp1/meshes/FORMAT_SkeletalMesh.txt §2.1–2.2; tools/hp1/skelmesh.py read_umesh; tools/hp2/meshes.py).
    /// HP1 has no plain Mesh exports (0 in the census); the class is the base of <see cref="LodMesh"/>.
    /// </summary>
    public class Mesh
    {
        public string PackageName;
        public string Name;
        public string ClassName;
        /// <summary>Export reference (index + 1) inside <see cref="PackageName"/>.</summary>
        public int ExportRef;
        public int PackageVersion;

        // UPrimitive
        public MeshBox BoundingBox;
        public MeshSphere BoundingSphere;

        // UMesh
        /// <summary>FMeshVert packed X:11 | Y:11 | Z:10 (signed, LSB first). Empty for skeletal meshes. Use <see cref="UnpackVert"/>.</summary>
        public uint[] Verts = Array.Empty<uint>();
        public MeshTri[] Tris = Array.Empty<MeshTri>();
        public List<MeshAnimSeq> AnimSeqs = new List<MeshAnimSeq>();
        public MeshVertConnect[] Connects = Array.Empty<MeshVertConnect>();
        /// <summary>Second copy written by UMesh::Serialize (same values as the UPrimitive one in HP1).</summary>
        public MeshBox MeshBoundingBox;
        public MeshSphere MeshBoundingSphere;
        public int[] VertLinks = Array.Empty<int>();
        /// <summary>Texture object references (0 = None) and their "Package.Group.Name" paths (null for None).</summary>
        public int[] TextureRefs = Array.Empty<int>();
        public string[] Textures = Array.Empty<string>();
        /// <summary>Skeletal meshes: one per sequence of the default animation (369/381 HP1 meshes); semantics uncertain.</summary>
        public MeshBox[] BoundingBoxes = Array.Empty<MeshBox>();
        public MeshSphere[] BoundingSpheres = Array.Empty<MeshSphere>();
        public int FrameVerts;
        public int AnimFrames;
        public uint AndFlags, OrFlags;
        /// <summary>MESHMAP SCALE (#exec). Applied by the engine at render, see <see cref="MeshSpace"/>.</summary>
        public Vec3 Scale;
        /// <summary>MESH ORIGIN (#exec). The engine SUBTRACTS it at render (USkeletalMesh::GetMeshCoords Engine.dll!0x11ad2f..0x11ad5a).</summary>
        public Vec3 Origin;
        /// <summary>MESH ORIGIN PITCH/YAW/ROLL (stored in 65536ths of a turn; #exec uses 1/256 turn).</summary>
        public Rotator RotOrigin;
        public int CurPoly, CurVertex;
        /// <summary>v &gt;= 66 only.</summary>
        public float[] TextureLOD = Array.Empty<float>();

        /// <summary>Bytes between the end of the parsed data and the end of the export (0 for a correct decode).</summary>
        public int LeftoverBytes;

        /// <summary>UE1 FMeshVert bitfield (MSVC LSB-first): X:11 | Y:11 | Z:10, two's complement (FORMAT_SkeletalMesh.txt §4).</summary>
        public static Vec3 UnpackVert(uint v)
        {
            int x = (int)(v & 0x7FF), y = (int)((v >> 11) & 0x7FF), z = (int)((v >> 22) & 0x3FF);
            if ((x & 0x400) != 0) x -= 0x800;
            if ((y & 0x400) != 0) y -= 0x800;
            if ((z & 0x200) != 0) z -= 0x400;
            return new Vec3(x, y, z);
        }

        public override string ToString() => $"{ClassName} {PackageName}.{Name}";
    }

    /// <summary>ULodMesh (ULodMesh::Serialize Engine.dll!0x5da70; FORMAT_SkeletalMesh.txt §2.3).</summary>
    public class LodMesh : Mesh
    {
        public ushort[] CollapsePointThus = Array.Empty<ushort>();
        public ushort[] FaceLevel = Array.Empty<ushort>();
        public MeshFace[] Faces = Array.Empty<MeshFace>();
        public ushort[] CollapseWedgeThus = Array.Empty<ushort>();
        /// <summary>
        /// Float-UV wedges, parallel to <see cref="Wedges"/>: UE2 (HP3) skeletal and vertex meshes. In KW-UE1 skeletal meshes
        /// the UT436 ExtWedges, present but EMPTY in all 381 HP1 meshes (KnowWonder keeps byte UVs in <see cref="Wedges"/>).
        /// </summary>
        public MeshExtWedge[] ExtWedges = Array.Empty<MeshExtWedge>();
        /// <summary>Wedge = vertex + UV. UVs are BYTE pairs (U,V)/256 in texture space — /256 vs /255 uncertain (FORMAT §2.3).</summary>
        public MeshWedge[] Wedges = Array.Empty<MeshWedge>();
        public MeshMaterial[] Materials = Array.Empty<MeshMaterial>();
        public MeshFace[] SpecialFaces = Array.Empty<MeshFace>();
        public int ModelVerts, SpecialVerts;
        // Names follow UT436 order (Engine.dll writes members 0x180,0x184,0x188,0x19c,0x18c,0x190,0x194,0x198);
        // sizes/types verified, naming uncertain (FORMAT §2.3).
        public float MeshScaleMax, LODHysteresis, LODStrength;
        public int LODMinVerts;
        public float LODMorph, LODZDisplace;
        public ushort[] RemapAnimVerts = Array.Empty<ushort>();
        public int OldFrameVerts;

        /// <summary>Vertex-animation position of a vertex in a frame: Verts[frame*FrameVerts + vertex] (FORMAT §4).</summary>
        public Vec3 FrameVertex(int frame, int vertex) => UnpackVert(Verts[frame * FrameVerts + vertex]);

        /// <summary>Texture path for a material (null for None/out of range).</summary>
        public string MaterialTexture(int materialIndex)
        {
            if (materialIndex < 0 || materialIndex >= Materials.Length) return null;
            int ti = Materials[materialIndex].TextureIndex;
            return ti >= 0 && ti < Textures.Length ? Textures[ti] : null;
        }
    }

    /// <summary>
    /// USkeletalMesh (USkeletalMesh::Serialize Engine.dll!0x11a480; FORMAT_SkeletalMesh.txt §2.4).
    /// Raw mesh space: Z up, character faces +X, left hand at +Y (right-handed, as authored in 3ds Max).
    /// See <see cref="MeshSpace"/> for how the engine and the glTF exporter transform it.
    /// </summary>
    public sealed class SkeletalMesh : LodMesh
    {
        /// <summary>Bind-pose vertex positions in raw mesh space (== skinning of the RefSkeleton, max error 0.016).</summary>
        public Vec3[] Points = Array.Empty<Vec3>();
        public MeshBone[] RefSkeleton = Array.Empty<MeshBone>();
        /// <summary>One per bone.</summary>
        public BoneInfIndex[] BoneWeightIdx = Array.Empty<BoneInfIndex>();
        public BoneInfluence[] BoneWeights = Array.Empty<BoneInfluence>();
        /// <summary>One per <see cref="BoneWeights"/> entry: the point in that bone's bind space.</summary>
        public Vec3[] LocalPoints = Array.Empty<Vec3>();
        public int SkeletalDepth;
        /// <summary>Set by #exec MESH DEFAULTANIM; USkeletalMesh::ApplyAnim (Engine.dll!0x11b710) uses it when the actor's animation slot (AActor+0x68, set by LinkSkelAnim) is empty.</summary>
        public int DefaultAnimationRef;
        public string DefaultAnimation;
        public int WeaponBoneIndex;
        /// <summary>#exec MESH WEAPONPOSITION (Harry: ROLL=10 → 14.06°).</summary>
        public Coords WeaponAdjust;

        public int BoneIndex(string name)
        {
            for (int i = 0; i < RefSkeleton.Length; i++)
                if (string.Equals(RefSkeleton[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>
        /// Influences per point as (bone, weight) with weight = BoneWeight/65535 (USkeletalMesh::GetFrame Engine.dll!0x11dc00 multiplies
        /// by 1.5259022e-05). Ordered by bone, then file order.
        /// </summary>
        public List<(int Bone, float Weight, int Influence)>[] InfluencesPerPoint()
        {
            var res = new List<(int, float, int)>[Points.Length];
            for (int i = 0; i < res.Length; i++) res[i] = new List<(int, float, int)>(4);
            for (int b = 0; b < BoneWeightIdx.Length; b++)
            {
                var bi = BoneWeightIdx[b];
                for (int k = bi.WeightIndex; k < bi.WeightIndex + bi.Number; k++)
                {
                    var w = BoneWeights[k];
                    if (w.PointIndex < res.Length) res[w.PointIndex].Add((b, w.BoneWeight * (1f / 65535f), k));
                }
            }
            return res;
        }
    }

    /// <summary>Reads mesh-class exports (SkeletalMesh, LodMesh, Mesh; UE2 VertMesh).</summary>
    public static class MeshReader
    {
        public static readonly string[] MeshClasses = { "SkeletalMesh", "LodMesh", "Mesh", "VertMesh" };

        public static bool IsMeshClass(string className) =>
            Array.Exists(MeshClasses, c => string.Equals(c, className, StringComparison.OrdinalIgnoreCase));

        /// <summary>Reads a SkeletalMesh / LodMesh / Mesh export. Throws <see cref="UFormatException"/> on malformed data.</summary>
        public static Mesh Read(Package pkg, ExportEntry e)
        {
            // H3.3: UE2 (HP3) skeletal meshes have their own layout (LOD models), read into the same class.
            if (Ue2SkeletalMeshReader.IsUe2(pkg) && string.Equals(e.ClassName, "SkeletalMesh", StringComparison.OrdinalIgnoreCase))
                return Ue2SkeletalMeshReader.Read(pkg, e);
            // H3.CHK: UE2 vertex-animated meshes (the transformation scenes' cat, rat and dog) → LodMesh.
            if (Ue2VertMeshReader.IsVertMesh(e.ClassName))
                return Ue2VertMeshReader.Read(pkg, e);
            Mesh m;
            if (string.Equals(e.ClassName, "SkeletalMesh", StringComparison.OrdinalIgnoreCase)) m = new SkeletalMesh();
            else if (string.Equals(e.ClassName, "LodMesh", StringComparison.OrdinalIgnoreCase)) m = new LodMesh();
            else if (string.Equals(e.ClassName, "Mesh", StringComparison.OrdinalIgnoreCase)) m = new Mesh();
            else throw new ArgumentException($"{e.Path} is a {e.ClassName}, not a mesh");

            m.PackageName = pkg.Name;
            m.Name = e.Name;
            m.ClassName = e.ClassName;
            m.ExportRef = e.Ref;
            m.PackageVersion = pkg.Version;

            // All HP1 mesh exports have an empty property list (FORMAT §1); read it generically anyway.
            ObjectReader.ReadObject(pkg, e, out var r);
            var c = new MeshStream(pkg, r);
            ReadUMesh(c, m);
            if (m is LodMesh lod) ReadLodMesh(c, lod);
            if (m is SkeletalMesh sk) ReadSkeletal(c, sk);
            m.LeftoverBytes = r.Limit - r.Position;
            return m;
        }

        public static SkeletalMesh ReadSkeletal(Package pkg, ExportEntry e) =>
            Read(pkg, e) as SkeletalMesh ?? throw new ArgumentException($"{e.Path} is not a SkeletalMesh");

        static void ReadUMesh(MeshStream c, Mesh m)
        {
            var r = c.R;
            // UPrimitive::Serialize Engine.dll!0xf9db0
            m.BoundingBox = c.Box();
            m.BoundingSphere = c.Sphere();
            // UMesh::Serialize Engine.dll!0xb7930 (UT436 order)
            m.Verts = c.Lazy(() => r.U32());
            m.Tris = c.Lazy(() => new MeshTri
            {
                V0 = r.U16(), V1 = r.U16(), V2 = r.U16(),
                U0 = r.U8(), T0 = r.U8(), U1 = r.U8(), T1 = r.U8(), U2 = r.U8(), T2 = r.U8(),
                PolyFlags = r.U32(), TextureIndex = r.I32(),
            });
            m.AnimSeqs = new List<MeshAnimSeq>(c.Array(() => ReadAnimSeq(c)));
            m.Connects = c.Lazy(() => new MeshVertConnect { NumVertTriangles = r.I32(), TriangleListOffset = r.I32() });
            m.MeshBoundingBox = c.Box();
            m.MeshBoundingSphere = c.Sphere();
            m.VertLinks = c.Lazy(() => r.I32());
            m.TextureRefs = c.Array(() => r.Index());
            m.Textures = Array.ConvertAll(m.TextureRefs, c.ObjectPath);
            m.BoundingBoxes = c.Array(c.Box);
            m.BoundingSpheres = c.Array(c.Sphere);
            m.FrameVerts = r.I32();
            m.AnimFrames = r.I32();
            m.AndFlags = r.U32();
            m.OrFlags = r.U32();
            m.Scale = c.Vec();
            m.Origin = c.Vec();
            m.RotOrigin = new Rotator(r.I32(), r.I32(), r.I32());
            m.CurPoly = r.I32();
            m.CurVertex = r.I32();
            if (c.Version >= 66) m.TextureLOD = c.Array(() => r.F32()); // FORMAT §2.2: TArray<FLOAT> TextureLOD (ver>=66)
        }

        /// <summary>FMeshAnimSeq (Engine.dll!0xb9c10): FName Name, FName Group, INT StartFrame, INT NumFrames, TArray&lt;Notify&gt;, FLOAT Rate.</summary>
        internal static MeshAnimSeq ReadAnimSeq(MeshStream c)
        {
            var r = c.R;
            var s = new MeshAnimSeq { Name = c.Name(), Group = c.Name(), StartFrame = r.I32(), NumFrames = r.I32() };
            int n = c.Count(8);
            for (int i = 0; i < n; i++) s.Notifys.Add(new MeshAnimNotify { Time = r.F32(), Function = c.Name() });
            s.Rate = r.F32();
            return s;
        }

        static void ReadLodMesh(MeshStream c, LodMesh m)
        {
            var r = c.R;
            m.CollapsePointThus = c.Array(() => r.U16());
            m.FaceLevel = c.Array(() => r.U16());
            m.Faces = c.Array(() => ReadFace(r));
            m.CollapseWedgeThus = c.Array(() => r.U16());
            m.Wedges = c.Array(() => new MeshWedge { VertexIndex = r.U16(), U = r.U8(), V = r.U8() });
            m.Materials = c.Array(() => new MeshMaterial { PolyFlags = r.U32(), TextureIndex = r.I32() });
            m.SpecialFaces = c.Array(() => ReadFace(r));
            m.ModelVerts = r.I32();
            m.SpecialVerts = r.I32();
            m.MeshScaleMax = r.F32();
            m.LODHysteresis = r.F32();
            m.LODStrength = r.F32();
            m.LODMinVerts = r.I32();
            m.LODMorph = r.F32();
            m.LODZDisplace = r.F32();
            m.RemapAnimVerts = c.Array(() => r.U16());
            m.OldFrameVerts = r.I32();
        }

        static MeshFace ReadFace(UReader r) => new MeshFace { W0 = r.U16(), W1 = r.U16(), W2 = r.U16(), MaterialIndex = r.U16() };

        static void ReadSkeletal(MeshStream c, SkeletalMesh m)
        {
            var r = c.R;
            m.ExtWedges = c.Array(() => new MeshExtWedge { VertexIndex = r.U16(), Flags = r.U16(), U = r.F32(), V = r.F32() });
            m.Points = c.Array(c.Vec);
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
            });
            m.BoneWeightIdx = c.Array(() => new BoneInfIndex { WeightIndex = r.U16(), Number = r.U16(), DetailA = r.U16(), DetailB = r.U16() });
            m.BoneWeights = c.Array(() => new BoneInfluence { PointIndex = r.U16(), BoneWeight = r.U16() });
            m.LocalPoints = c.Array(c.Vec);
            m.SkeletalDepth = r.I32();
            m.DefaultAnimationRef = r.Index();
            m.DefaultAnimation = c.ObjectPath(m.DefaultAnimationRef);
            m.WeaponBoneIndex = r.I32();
            m.WeaponAdjust = new Coords { Origin = c.Vec(), XAxis = c.Vec(), YAxis = c.Vec(), ZAxis = c.Vec() };
        }
    }

    /// <summary>Shared serialisation helpers for the mesh/animation readers.</summary>
    internal sealed class MeshStream
    {
        public readonly Package Pkg;
        public readonly UReader R;
        public int Version => Pkg.Version;

        public MeshStream(Package pkg, UReader r) { Pkg = pkg; R = r; }

        public Vec3 Vec() => new Vec3(R.F32(), R.F32(), R.F32());

        public MeshBox Box() => new MeshBox { Min = Vec(), Max = Vec(), IsValid = R.U8() != 0 };

        /// <summary>FSphere: W only for ver &gt; 61 (FORMAT §1).</summary>
        public MeshSphere Sphere()
        {
            var s = new MeshSphere { Center = Vec() };
            if (Version > 61) s.Radius = R.F32();
            return s;
        }

        public string Name() => Pkg.NameAt(R.Index());

        /// <summary>"Package.Group.Object" for an object reference; null for None.</summary>
        public string ObjectPath(int objRef)
        {
            if (objRef == 0) return null;
            string p = Pkg.ObjectPath(objRef);
            return objRef > 0 ? Pkg.Name + "." + p : p;
        }

        /// <summary>Compact-index array count, sanity-checked against the bytes left (each element needs ≥ minBytes).</summary>
        public int Count(int minBytes)
        {
            int n = R.Index();
            if (n < 0 || (long)n * minBytes > R.Remaining)
                throw new UFormatException($"{Pkg.Name}: implausible array count {n} at 0x{R.Position:X}");
            return n;
        }

        public T[] Array<T>(Func<T> read, int minBytes = 1)
        {
            int n = Count(minBytes);
            var a = new T[n];
            for (int i = 0; i < n; i++) a[i] = read();
            return a;
        }

        /// <summary>
        /// TLazyArray: for ver &gt; 61 an INT absolute file offset of the array END precedes the TArray
        /// (Engine.dll!0xb9810 'cmp eax,0x3d'); verified against the actual end.
        /// </summary>
        public T[] Lazy<T>(Func<T> read)
        {
            int skip = Version > 61 ? R.I32() : -1;
            var a = Array(read);
            if (skip >= 0 && skip != R.Position)
                throw new UFormatException($"{Pkg.Name}: lazy array end 0x{R.Position:X} != SavedPos 0x{skip:X}");
            return a;
        }
    }
}
