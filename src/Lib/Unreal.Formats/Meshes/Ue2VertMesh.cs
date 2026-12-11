using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Meshes
{
    /// <summary>
    /// UE2 (HP3) UVertMesh — vertex-animated meshes (HGame: McGonaCat, PettiScab, DogSirius …; Decorations,
    /// AmbientCreatures). Read into the KW-UE1 <see cref="LodMesh"/> so the remake's vertex-animation path (HP1 LodMesh:
    /// UnrealAnimator lerps <see cref="LodMesh.FrameVertex"/>) draws it.
    ///
    /// UVertMesh::Serialize (HP3 Engine.dll !0x1054c570): ULodMesh::Serialize (<see cref="Ue2SkeletalMeshReader.ReadLodMeshHead"/>),
    /// then AnimMeshVerts (TArray of 32-byte elements, thunk 0x10339fa0: 8 floats), StreamVersion (INT), Verts2
    /// (TArray&lt;DWORD&gt;), a TArray&lt;FLOAT&gt;, AnimSeqs (TArray&lt;FMeshAnimSeq&gt;, thunk 0x104468b0 — the same element as
    /// UMeshAnimation's: ver ≥ 0x73 leading FLOAT, Name, Groups, StartFrame, NumFrames, Notifys, Rate), Normals
    /// (TArray&lt;DWORD&gt;), VertexCount, FrameCount (INT), BoundingBoxes (FBox), BoundingSpheres (FSphere); the render
    /// streams after that are transient (not persistent).
    /// The frame vertices are ULodMesh.Verts (packed FMeshVert X:11 Y:11 Z:10, VertexCount × FrameCount) unless that is
    /// empty and Verts2 holds them (both seen in UE2 builds).
    /// </summary>
    public static class Ue2VertMeshReader
    {
        public static bool IsVertMesh(string className) => string.Equals(className, "VertMesh", StringComparison.OrdinalIgnoreCase);

        /// <summary>Counts beside the shared class (tests/reports).</summary>
        public sealed class Info
        {
            public int LodVersion, StreamVersion, AnimMeshVerts, Verts2, FloatArray, Normals;
            /// <summary>Which array held the frame vertices: "Verts" (ULodMesh) or "Verts2".</summary>
            public string FrameSource;
        }

        public static LodMesh Read(Package pkg, ExportEntry e) => Read(pkg, e, out _);

        public static LodMesh Read(Package pkg, ExportEntry e, out Info info)
        {
            var m = new LodMesh { PackageName = pkg.Name, Name = e.Name, ClassName = e.ClassName, ExportRef = e.Ref, PackageVersion = pkg.Version };
            info = new Info();
            ObjectReader.ReadObject(pkg, e, out var r);
            var c = new MeshStream(pkg, r);
            // UPrimitive
            m.BoundingBox = c.Box();
            m.BoundingSphere = c.Sphere();
            // ULodMesh
            var wedges = Ue2SkeletalMeshReader.ReadLodMeshHead(c, m, out int lodVersion);
            info.LodVersion = lodVersion;
            m.ExtWedges = wedges;
            m.Wedges = Array.ConvertAll(wedges, w => new MeshWedge { VertexIndex = w.VertexIndex });
            // UVertMesh
            info.AnimMeshVerts = c.Array(() => { r.Skip(32); return 0; }, 32).Length;
            info.StreamVersion = r.I32();
            var verts2 = c.Array(() => r.U32(), 4);
            info.Verts2 = verts2.Length;
            info.FloatArray = c.Array(() => r.F32(), 4).Length;
            m.AnimSeqs = new List<MeshAnimSeq>(c.Array(() =>
            {
                if (c.Version >= 0x73) r.F32(); // leading FLOAT (KW/UE2; as in UMeshAnimation)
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
            info.Normals = c.Array(() => r.U32(), 4).Length;
            int vertexCount = r.I32();
            int frameCount = r.I32();
            m.BoundingBoxes = c.Array(c.Box, 25);
            m.BoundingSpheres = c.Array(c.Sphere, 16);
            if (vertexCount > 0) m.FrameVerts = vertexCount;
            m.AnimFrames = frameCount;
            if (m.FrameVerts > 0 && m.Verts.Length < (long)m.FrameVerts * frameCount && verts2.Length >= (long)m.FrameVerts * frameCount)
            {
                m.Verts = verts2;
                info.FrameSource = "Verts2";
            }
            else info.FrameSource = "Verts";
            m.LeftoverBytes = r.Limit - r.Position;
            return m;
        }
    }
}
