using System.Collections.Generic;

namespace Unreal.Formats.Meshes
{
    /// <summary>FBox: Min, Max, BYTE IsValid (25 bytes).</summary>
    public struct MeshBox
    {
        public Vec3 Min, Max;
        public bool IsValid;
        public override string ToString() => $"{Min}..{Max}{(IsValid ? "" : " (invalid)")}";
    }

    /// <summary>FSphere: X, Y, Z and (package version &gt; 61) W = radius.</summary>
    public struct MeshSphere
    {
        public Vec3 Center;
        public float Radius;
    }

    /// <summary>FMeshAnimNotify (Engine.dll!0xb9f80): Time is a FRACTION of the sequence (0..1), FUNCTION an FName.</summary>
    public sealed class MeshAnimNotify
    {
        public float Time;
        public string Function;
        public override string ToString() => $"{Time:G4}:{Function}";
    }

    /// <summary>FMeshAnimSeq (Engine.dll!0xb9c10). Used by UMesh (vertex meshes) and UAnimation.</summary>
    public sealed class MeshAnimSeq
    {
        public string Name;
        public string Group;
        public int StartFrame;
        public int NumFrames;
        public List<MeshAnimNotify> Notifys = new List<MeshAnimNotify>();
        /// <summary>Frames per second (30 for every HP1 sequence).</summary>
        public float Rate;
        public override string ToString() => $"{Name} [{Group}] {NumFrames}f @{Rate}";
    }

    /// <summary>UT-layout FMeshTri (20 bytes): iVertex[3], 3 × (BYTE U, BYTE V), DWORD PolyFlags, INT TextureIndex.</summary>
    public struct MeshTri
    {
        public ushort V0, V1, V2;
        public byte U0, T0, U1, T1, U2, T2;
        public uint PolyFlags;
        public int TextureIndex;
    }

    /// <summary>FMeshVertConnect: INT NumVertTriangles, INT TriangleListOffset.</summary>
    public struct MeshVertConnect
    {
        public int NumVertTriangles, TriangleListOffset;
    }

    /// <summary>FMeshFace (Engine.dll!0x61610, 8 bytes): _WORD iWedge[3], _WORD MaterialIndex.</summary>
    public struct MeshFace
    {
        public ushort W0, W1, W2, MaterialIndex;
        public ushort this[int i] => i == 0 ? W0 : i == 1 ? W1 : W2;
    }

    /// <summary>FMeshWedge (Engine.dll!0x61a70, 4 bytes): _WORD iVertex, BYTE U, BYTE V.</summary>
    public struct MeshWedge
    {
        public ushort VertexIndex;
        public byte U, V;
    }

    /// <summary>FMeshExtWedge (Engine.dll!0x11f410, 12 bytes): _WORD iVertex, _WORD Flags, FLOAT U, FLOAT V. Empty in all HP1 meshes.</summary>
    public struct MeshExtWedge
    {
        public ushort VertexIndex, Flags;
        public float U, V;
    }

    /// <summary>FMeshMaterial (Engine.dll!0x61df0, 8 bytes): DWORD PolyFlags, INT TextureIndex (into UMesh.Textures).</summary>
    public struct MeshMaterial
    {
        public uint PolyFlags;
        public int TextureIndex;
    }

    /// <summary>UE1 EPolyFlags subset seen on HP1 mesh materials (names from the UE1 headers; census in FORMAT_SkeletalMesh.txt §2.3).</summary>
    public static class PolyFlags
    {
        public const uint Masked = 0x2;
        public const uint Translucent = 0x4;
        public const uint Modulated = 0x40;
        public const uint TwoSided = 0x100;
    }

    /// <summary>
    /// FMeshBone (Engine.dll!0x11f630). <see cref="Orientation"/> is stored CONJUGATED (for every bone, root included —
    /// FORMAT_SkeletalMesh.txt §5/§6); <see cref="SkeletalPose.BindLocal"/> returns the real rotation.
    /// </summary>
    public sealed class MeshBone
    {
        public string Name;
        public uint Flags;
        public Quat Orientation;
        public Vec3 Position;
        public float Length;
        public Vec3 Size;
        /// <summary>Count of ALL descendants (root of Harry: 91).</summary>
        public int NumChildren;
        /// <summary>Parent bone; the root points at itself (0). Parents always precede children.</summary>
        public int ParentIndex;
        public override string ToString() => $"{Name} (parent {ParentIndex})";
    }

    /// <summary>VBoneInfIndex (Engine.dll!0x11f950): bone b owns BoneWeights[WeightIndex .. WeightIndex+Number-1].</summary>
    public struct BoneInfIndex
    {
        public ushort WeightIndex, Number, DetailA, DetailB;
    }

    /// <summary>VBoneInfluence (Engine.dll!0x11fb60): _WORD PointIndex, _WORD BoneWeight (weight = value/65535).</summary>
    public struct BoneInfluence
    {
        public ushort PointIndex, BoneWeight;
    }

    /// <summary>FNamedBone (Engine.dll!0x11fd30): FName, DWORD Flags, INT ParentIndex.</summary>
    public sealed class NamedBone
    {
        public string Name;
        public uint Flags;
        public int ParentIndex;
        public override string ToString() => $"{Name} (parent {ParentIndex})";
    }
}
