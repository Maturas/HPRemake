using System;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>FStaticMeshSection: IsStrip(i32), FirstIndex, MinVertexIndex, MaxVertexIndex, NumTriangles, NumPrimitives (u16).</summary>
    public struct StaticMeshSection
    {
        public int IsStrip;
        public ushort FirstIndex, MinVertexIndex, MaxVertexIndex, NumTriangles, NumPrimitives;
    }

    /// <summary>kDOP collision triangle (HP3 Engine.dll operator&lt;&lt;(FArchive&amp;,FStaticMeshCollisionTriangle&amp;),
    /// export thunk 0x6370): three vertex indices (u16) and a material index (compact).</summary>
    public struct StaticMeshCollisionTriangle
    {
        public ushort V0, V1, V2;
        public int MaterialIndex;
    }

    /// <summary>
    /// kDOP tree node (export thunk 0xa12d): four u16 (on the data: first triangle/child index and counts; names not
    /// verified) and a compressed bound of six i16 (CBox), scaled by <see cref="StaticMesh.CollisionScale"/>.
    /// </summary>
    public struct StaticMeshCollisionNode
    {
        public ushort A, B, C, D;
        public short MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
    }

    /// <summary>
    /// FStaticMeshTriangle (v&gt;=111, HP3 Engine.dll thunk 0x10509850): three vertices, NumUVs (i32), NumUVs x three
    /// (U,V) pairs, three FColor, MaterialIndex (i32), SmoothingMask (u32). The editor source triangles (lazy array).
    /// </summary>
    public struct StaticMeshTriangle
    {
        public Vec3 V0, V1, V2;
        /// <summary>UV per set and corner: [set*6 + corner*2 + 0/1].</summary>
        public float[] UVs;
        public int NumUVs;
        public uint Color0, Color1, Color2;
        public int MaterialIndex;
        public uint SmoothingMask;
    }

    /// <summary>
    /// UE2 UStaticMesh (HP3 v129, HP3 Engine.dll UStaticMesh::Serialize !0x20cf30, v129 branches):
    /// tagged properties (Materials, UseSimpleLineCollision, ...), UPrimitive (BoundingBox, BoundingSphere),
    /// Sections, BoundingBox, VertexStream {TArray&lt;Position, Normal&gt;, Revision}, ColorStream and AlphaStream
    /// {TArray&lt;FColor&gt;, Revision}, UVStreams {TArray&lt;U,V&gt;, CoordinateIndex, Revision}, IndexBuffer and
    /// WireframeIndexBuffer {TArray&lt;u16&gt;, Revision}, CollisionModel (obj; a UModel for brush-like collision),
    /// kDOP CollisionTriangles, CollisionNodes and the bound decompression scale (3 f32, v&gt;=126), RawTriangles
    /// (TLazyArray, v&gt;=97), InternalVersion (i32, 9 on every HP3 mesh), an object reference (v&gt;99) and a u32
    /// (v&gt;119). Verified: all 923 StaticMesh exports of HP3 (14 .usx, maps, Editor.u) parse to the export end (H3.1).
    /// Colours are kept as the four disk bytes packed little-endian (B,G,R,A order, docs/analysis/HP3.md §3).
    /// </summary>
    public sealed class StaticMesh
    {
        public Package Package { get; private set; }
        public ExportEntry Export { get; private set; }
        public PropertyList Properties { get; private set; }

        public Box BoundingBox;
        public Sphere BoundingSphere;
        public StaticMeshSection[] Sections;
        public Box SectionBounds;
        public Vec3[] Positions, Normals;
        public int VertexRevision;
        public uint[] Colors, Alphas;
        /// <summary>UV sets: per set U,V interleaved (2 floats per vertex).</summary>
        public float[][] UVs;
        public int[] UVCoordinateIndex;
        public ushort[] Indices, WireframeIndices;
        public int CollisionModel;
        public StaticMeshCollisionTriangle[] CollisionTriangles;
        public StaticMeshCollisionNode[] CollisionNodes;
        public Vec3 CollisionScale;
        public StaticMeshTriangle[] RawTriangles;
        public int InternalVersion;
        public int TrailingObject;
        public uint TrailingValue;
        public int Leftover;

        public static StaticMesh Read(Package pkg, ExportEntry e)
        {
            if (pkg.Version < 126)
                throw new UFormatException($"{pkg.Name}.{e.Path}: StaticMesh before v126 not supported (v{pkg.Version})");
            var m = new StaticMesh { Package = pkg, Export = e };
            m.Properties = ObjectReader.ReadObject(pkg, e, out var r);
            m.BoundingBox = Box.Read(r);
            m.BoundingSphere = Sphere.Read(r);

            int n = Count(r, 14);
            m.Sections = new StaticMeshSection[n];
            for (int i = 0; i < n; i++)
                m.Sections[i] = new StaticMeshSection
                {
                    IsStrip = r.I32(), FirstIndex = r.U16(), MinVertexIndex = r.U16(), MaxVertexIndex = r.U16(),
                    NumTriangles = r.U16(), NumPrimitives = r.U16(),
                };
            m.SectionBounds = Box.Read(r);

            n = Count(r, 24);
            m.Positions = new Vec3[n];
            m.Normals = new Vec3[n];
            for (int i = 0; i < n; i++) { m.Positions[i] = Vec3.Read(r); m.Normals[i] = Vec3.Read(r); }
            m.VertexRevision = r.I32();
            m.Colors = ReadColors(r);
            m.Alphas = ReadColors(r);

            n = Count(r, 9);
            m.UVs = new float[n][];
            m.UVCoordinateIndex = new int[n];
            for (int i = 0; i < n; i++)
            {
                int nv = Count(r, 8);
                var uv = new float[nv * 2];
                for (int k = 0; k < uv.Length; k++) uv[k] = r.F32();
                m.UVs[i] = uv;
                m.UVCoordinateIndex[i] = r.I32();
                r.I32(); // Revision
            }
            m.Indices = ReadIndexBuffer(r);
            m.WireframeIndices = ReadIndexBuffer(r);

            m.CollisionModel = r.Index();
            n = Count(r, 7);
            m.CollisionTriangles = new StaticMeshCollisionTriangle[n];
            for (int i = 0; i < n; i++)
                m.CollisionTriangles[i] = new StaticMeshCollisionTriangle { V0 = r.U16(), V1 = r.U16(), V2 = r.U16(), MaterialIndex = r.Index() };
            n = Count(r, 20);
            m.CollisionNodes = new StaticMeshCollisionNode[n];
            for (int i = 0; i < n; i++)
                m.CollisionNodes[i] = new StaticMeshCollisionNode
                {
                    A = r.U16(), B = r.U16(), C = r.U16(), D = r.U16(),
                    MinX = r.I16(), MinY = r.I16(), MinZ = r.I16(), MaxX = r.I16(), MaxY = r.I16(), MaxZ = r.I16(),
                };
            m.CollisionScale = Vec3.Read(r);

            // RawTriangles: TLazyArray<FStaticMeshTriangle> = SkipPos(i32) + TArray.
            int skip = r.I32();
            n = Count(r, 60);
            m.RawTriangles = new StaticMeshTriangle[n];
            for (int i = 0; i < n; i++)
            {
                StaticMeshTriangle t = default;
                t.V0 = Vec3.Read(r);
                t.V1 = Vec3.Read(r);
                t.V2 = Vec3.Read(r);
                t.NumUVs = r.I32();
                if (t.NumUVs < 0 || t.NumUVs > 8) throw new UFormatException($"{pkg.Name}.{e.Path}: triangle {i} has {t.NumUVs} UV sets");
                t.UVs = new float[t.NumUVs * 6];
                for (int k = 0; k < t.UVs.Length; k++) t.UVs[k] = r.F32();
                t.Color0 = r.U32();
                t.Color1 = r.U32();
                t.Color2 = r.U32();
                t.MaterialIndex = r.I32();
                t.SmoothingMask = r.U32();
                m.RawTriangles[i] = t;
            }
            if (skip != r.Position) throw new UFormatException($"{pkg.Name}.{e.Path}: RawTriangles end 0x{skip:X} != 0x{r.Position:X}");
            m.InternalVersion = r.I32();
            m.TrailingObject = r.Index();
            m.TrailingValue = r.U32();
            m.Leftover = r.Remaining;
            return m;
        }

        /// <summary>Triangle count of the render sections (sum of NumPrimitives; lists only, no strips on HP3).</summary>
        public int TriangleCount
        {
            get { int n = 0; foreach (var s in Sections) n += s.NumPrimitives; return n; }
        }

        /// <summary>Decompressed bound of a kDOP node (CBox value x <see cref="CollisionScale"/>; scale semantics
        /// inferred from the layout, not verified against the engine's line check).</summary>
        public Box NodeBounds(in StaticMeshCollisionNode n) => new Box
        {
            Min = new Vec3(n.MinX * CollisionScale.X, n.MinY * CollisionScale.Y, n.MinZ * CollisionScale.Z),
            Max = new Vec3(n.MaxX * CollisionScale.X, n.MaxY * CollisionScale.Y, n.MaxZ * CollisionScale.Z),
            IsValid = 1,
        };

        static uint[] ReadColors(UReader r)
        {
            int n = Count(r, 4);
            var c = new uint[n];
            for (int i = 0; i < n; i++) c[i] = r.U32();
            r.I32(); // Revision
            return c;
        }

        static ushort[] ReadIndexBuffer(UReader r)
        {
            int n = Count(r, 2);
            var b = new ushort[n];
            for (int i = 0; i < n; i++) b[i] = r.U16();
            r.I32(); // Revision
            return b;
        }

        internal static int Count(UReader r, int minElementBytes)
        {
            int n = r.Index();
            if (n < 0 || (long)n * minElementBytes > r.Remaining)
                throw new UFormatException($"bad array count {n} at 0x{r.Position:X}");
            return n;
        }

        public override string ToString() =>
            $"StaticMesh {Package?.Name}.{Export?.Path}: {Positions.Length} verts, {TriangleCount} tris, {Sections.Length} sections, {CollisionTriangles.Length} collision tris";
    }

    /// <summary>One light's contribution to a static mesh instance: Light (obj), VisibilityBits (TArray&lt;BYTE&gt;),
    /// bApplyLight? (i32) (FStaticMeshLightInfo, export thunk 0xbc85).</summary>
    public struct StaticMeshLightInfo
    {
        public int Light;
        public byte[] VisibilityBits;
        public int Applied;
    }

    /// <summary>
    /// UStaticMeshInstance (HP3 Engine.dll !0x20cc60): per-actor baked lighting of a StaticMeshActor — ColorStream
    /// {TArray&lt;FColor&gt;, Revision} (v&gt;=112) and Lights (TArray&lt;FStaticMeshLightInfo&gt;, v&gt;109).
    /// All 14,866 exports of the HP3 maps parse to the export end (H3.1).
    /// </summary>
    public sealed class StaticMeshInstance
    {
        public ExportEntry Export { get; private set; }
        public uint[] Colors;
        public StaticMeshLightInfo[] Lights;
        public int Leftover;

        public static StaticMeshInstance Read(Package pkg, ExportEntry e)
        {
            var s = new StaticMeshInstance { Export = e };
            ObjectReader.ReadObject(pkg, e, out var r);
            int n = StaticMesh.Count(r, 4);
            s.Colors = new uint[n];
            for (int i = 0; i < n; i++) s.Colors[i] = r.U32();
            r.I32();
            n = StaticMesh.Count(r, 6);
            s.Lights = new StaticMeshLightInfo[n];
            for (int i = 0; i < n; i++)
                s.Lights[i] = new StaticMeshLightInfo { Light = r.Index(), VisibilityBits = r.Bytes(StaticMesh.Count(r, 1)), Applied = r.I32() };
            s.Leftover = r.Remaining;
            return s;
        }
    }
}
