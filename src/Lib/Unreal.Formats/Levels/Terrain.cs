using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>
    /// Native data of a UE2 TerrainInfo actor after its tagged properties (HP3 Engine.dll ATerrainInfo::Serialize
    /// !0x234d30, v129 branches): Sectors (TArray&lt;obj&gt;), Vertices (TArray&lt;FVector&gt;), SectorsX, SectorsY
    /// (i32), FaceNormals (TArray of 2 x FVector), ToWorld and ToHeightmap (FCoords: Origin, XAxis, YAxis, ZAxis),
    /// HeightmapX, HeightmapY (i32), VertexColors (TArray&lt;FColor&gt;, v&gt;116). The heightmap itself is the G16
    /// texture named by the TerrainMap property; layers/decorations are tagged properties.
    /// All 27 TerrainInfo actors of the HP3 maps parse to the export end (H3.1).
    /// </summary>
    public sealed class TerrainInfoData
    {
        public ExportEntry Export { get; private set; }
        public PropertyList Properties { get; private set; }
        public int[] Sectors;
        public Vec3[] Vertices;
        public int HeightmapX, HeightmapY;
        /// <summary>Two vectors per heightmap vertex (HeightmapX × HeightmapY pairs: the two triangle normals of the quad at that vertex; inferred from the size, not verified).</summary>
        public Vec3[] FaceNormals;
        public float[] ToWorld, ToHeightmap;
        public int SectorsX, SectorsY;
        public uint[] VertexColors;
        public int Leftover;

        public static TerrainInfoData Read(Package pkg, ExportEntry e)
        {
            var t = new TerrainInfoData { Export = e };
            t.Properties = ObjectReader.ReadObject(pkg, e, out var r);
            int n = StaticMesh.Count(r, 1);
            t.Sectors = new int[n];
            for (int i = 0; i < n; i++) t.Sectors[i] = r.Index();
            n = StaticMesh.Count(r, 12);
            t.Vertices = new Vec3[n];
            for (int i = 0; i < n; i++) t.Vertices[i] = Vec3.Read(r);
            // H3.1b: these two are the sector counts (HP3_COMC TerrainInfo0: 8 x 8 sectors = its 64 sector exports), the
            // heightmap size follows the coords (64 x 64 = Vertices.Length); H3.1a had the names swapped.
            t.SectorsX = r.I32();
            t.SectorsY = r.I32();
            n = StaticMesh.Count(r, 24);
            t.FaceNormals = new Vec3[n * 2];
            for (int i = 0; i < n * 2; i++) t.FaceNormals[i] = Vec3.Read(r);
            t.ToWorld = Floats(r, 12);
            t.ToHeightmap = Floats(r, 12);
            t.HeightmapX = r.I32();
            t.HeightmapY = r.I32();
            n = StaticMesh.Count(r, 4);
            t.VertexColors = new uint[n];
            for (int i = 0; i < n; i++) t.VertexColors[i] = r.U32();
            t.Leftover = r.Remaining;
            return t;
        }

        static float[] Floats(UReader r, int n)
        {
            var f = new float[n];
            for (int i = 0; i < n; i++) f[i] = r.F32();
            return f;
        }
    }

    /// <summary>
    /// UTerrainSector (HP3 Engine.dll !0x22f200, v129 branches): Info (obj, the TerrainInfo), QuadsX, QuadsY, OffsetX,
    /// OffsetY (i32), BoundingBox (FBox, v&gt;116), LightInfos (TArray of {Light obj, VisibilityBits TArray&lt;BYTE&gt;}).
    /// All 402 TerrainSector exports of the HP3 maps parse to the export end (H3.1).
    /// </summary>
    public sealed class TerrainSector
    {
        public ExportEntry Export { get; private set; }
        public int Info;
        public int QuadsX, QuadsY, OffsetX, OffsetY;
        public Box BoundingBox;
        public int[] Lights;
        public byte[][] LightVisibility;
        public int Leftover;

        public static TerrainSector Read(Package pkg, ExportEntry e)
        {
            var s = new TerrainSector { Export = e };
            ObjectReader.ReadObject(pkg, e, out var r);
            s.Info = r.Index();
            s.QuadsX = r.I32();
            s.QuadsY = r.I32();
            s.OffsetX = r.I32();
            s.OffsetY = r.I32();
            s.BoundingBox = Box.Read(r);
            int n = StaticMesh.Count(r, 2);
            s.Lights = new int[n];
            s.LightVisibility = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                s.Lights[i] = r.Index();
                s.LightVisibility[i] = r.Bytes(StaticMesh.Count(r, 1));
            }
            s.Leftover = r.Remaining;
            return s;
        }
    }
}
