using System;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>
    /// FBspNode, 64 bytes in memory. Disk order (Engine.dll!0x203b operator&lt;&lt;(FArchive&amp;,FBspNode&amp;)):
    /// Plane(4 f32), ZoneMask(u64), NodeFlags(u8), iVertPool, iSurf, iBack, iFront, iPlane, iCollisionBound,
    /// iRenderBound (7 compact), iZone[2](u8), NumVertices(u8), iLeaf[2](i32).
    /// </summary>
    public struct BspNode
    {
        public Plane Plane;
        public ulong ZoneMask;
        /// <summary>NF_* flags; the engine masks them with 0x1f on load (Engine.dll!0x203b), done here too.</summary>
        public byte NodeFlags;
        public int iVertPool, iSurf, iBack, iFront, iPlane, iCollisionBound, iRenderBound;
        /// <summary>Zone on the back (0) and front (1) side of the node plane.</summary>
        public byte iZone0, iZone1;
        public byte NumVertices;
        public int iLeaf0, iLeaf1;

        // UE2 only (spheres v>69, the three ints v>100): HP3 Engine.dll operator<<(FArchive&,FBspNode&)
        // (export thunk 0x6609, ??6@YAAAVFArchive@@AAV0@AAVFBspNode@@@Z).
        /// <summary>UE2: bounding sphere of the node polygon (centre, radius). Zero on UE1.</summary>
        public Sphere ExclusiveSphereBound;
        /// <summary>UE2: second FSphere of the node (all zero in every HP3 map checked; meaning not verified).</summary>
        public Sphere Sphere2;
        /// <summary>UE2: render section (<see cref="Model.Sections"/>) of this node, first vertex in it, lightmap
        /// (<see cref="Model.Ue2LightMaps"/>); not serialised on UE1 (0).</summary>
        public int iSection, iFirstVertex, iLightMap;
    }

    /// <summary>
    /// FBspSurf. Disk order (UModel::Serialize Engine.dll!0x46ab → array serialiser !0xbd620, verified by
    /// exact-end parse of all 20,307 HP1 Models): Texture(obj), PolyFlags(u32), pBase, vNormal, vTextureU,
    /// vTextureV, iLightMap, iBrushPoly (6 compact), PanU(i16), PanV(i16), Actor(obj).
    /// </summary>
    public struct BspSurf
    {
        public int Texture;
        public uint PolyFlags;
        public int pBase, vNormal, vTextureU, vTextureV, iLightMap, iBrushPoly;
        public short PanU, PanV;
        /// <summary>Brush actor that produced this surface (object reference).</summary>
        public int Actor;
        /// <summary>UE2: surface plane (v&gt;86). Zero on UE1.</summary>
        public Plane Plane;
        /// <summary>UE2: lightmap texel size in world units (v&gt;105; per surface, e.g. 8 or 32 on HP3_Infirmary. The decompile also shows a 32.0 store
        /// on load whose condition is not verified; HP3 Engine.dll operator&lt;&lt;(FArchive&amp;,FBspSurf&amp;) thunk 0x1ef1). 0 on UE1.</summary>
        public float LightMapScale;
    }

    /// <summary>
    /// UE2 FBspVertex (HP3 Engine.dll operator&lt;&lt;(FArchive&amp;,FBspVertex&amp;), thunk 0x2220): disk order
    /// Position, U, V, U2, V2 (lightmap), then Normal (v&gt;108).
    /// </summary>
    public struct BspVertex
    {
        public Vec3 Position, Normal;
        public float U, V, U2, V2;
    }

    /// <summary>
    /// UE2 FBspSection (render batch of BSP polygons sharing a material; thunk 0x4f89): Vertices
    /// (TArray&lt;FBspVertex&gt;), Revision (i32), Material (obj), NumNodes (i32), PolyFlags (u32),
    /// iLightMapTexture (i32). Field names after the memory layout; Revision and NumNodes hold the same value in every
    /// section of HP3_Infirmary (checked), the split is not verified further.
    /// </summary>
    public struct BspSection
    {
        public BspVertex[] Vertices;
        public int Revision;
        public int Material;
        public int NumNodes;
        public uint PolyFlags;
        public int iLightMapTexture;
    }

    /// <summary>
    /// Visibility of one light on a UE2 lightmap (element of FLightMap's TArray, Engine.dll thunk 0x1035c990):
    /// Light (obj), Bits (TArray&lt;BYTE&gt;, 1 bit per texel), then 7 i32 (v&gt;90 / v&gt;106). On HP3 the ints read
    /// as (SizeX, SizeY, ?, MinX, MinY, MaxX, MaxY) of the masked rectangle inside the lightmap (Bits = ceil(SizeX/8) x SizeY
    /// bytes; checked on every lightmap of HP3_Infirmary, Hp3LevelFormatTests); the third int is not identified.
    /// </summary>
    public struct LightVisibility
    {
        public int Light;
        public byte[] Bits;
        public int[] Ints;
    }

    /// <summary>
    /// UE2 FLightMap (thunk 0x8bac): 7 compact ints (on HP3: iTexture, iSurf, iZone?, OffsetX, OffsetY, SizeX, SizeY —
    /// offsets advance by the previous size inside one texture), WorldToLightMap (FMatrix), Origin, XAxis, YAxis
    /// (FVector each), Visibility (TArray, v&gt;106), then an object reference and an i32 (v&gt;109; meaning not verified).
    /// </summary>
    public struct Ue2LightMap
    {
        public int iTexture, iSurf, iZone, OffsetX, OffsetY, SizeX, SizeY;
        public float[] WorldToLightMap;
        public Vec3 Origin, XAxis, YAxis;
        public LightVisibility[] Visibility;
        public int ObjectRef;
        public int Value;
    }

    /// <summary>
    /// UE2 FLightMapTexture (thunk 0xb456): Level/owner (obj), LightMaps (TArray&lt;INT&gt;, indices into
    /// <see cref="Model.Ue2LightMaps"/>), CacheId (u64), Revision (i32), then FStaticLightMapTexture (v&gt;115, thunk
    /// 0x7207): two lazy byte arrays (texel data), Format (u8), USize, VSize, Revision (i32). In every HP3 map both
    /// texel arrays are empty: the engine rebuilds lightmap texels from the per-light visibility bits at load.
    /// </summary>
    public struct LightMapTexture
    {
        public int Owner;
        public int[] LightMaps;
        public ulong CacheId;
        public int Revision;
        public byte[] Data0, Data1;
        public byte Format;
        public int USize, VSize, StaticRevision;
    }

    /// <summary>FVert: pVertex (index into Points), iSide (shared side, -1 = none).</summary>
    public struct BspVert
    {
        public int pVertex, iSide;
    }

    /// <summary>FZoneProperties on disk: ZoneActor(obj), Connectivity(u64), Visibility(u64) (Engine.dll!0x131c0);
    /// UE2 adds LastRenderTime (f32, HP3 Engine.dll thunk 0x10449270).</summary>
    public struct ZoneProperties
    {
        public int ZoneActor;
        public ulong Connectivity, Visibility;
        public float LastRenderTime;
    }

    /// <summary>
    /// FLightMapIndex (Engine.dll!0xbd7f0): DataOffset(i32), Pan(FVector), UClamp(compact), VClamp(compact),
    /// UScale(f32), VScale(f32), iLightActors(i32). UClamp/VClamp are compact indices here as in HP2
    /// (docs/analysis/HP2.md "KW quirk"); this is also the stock UT order.
    /// </summary>
    public struct LightMapIndex
    {
        /// <summary>Byte offset of the first light's shadow mask in <see cref="Model.LightBits"/>.</summary>
        public int DataOffset;
        /// <summary>World-space origin of the lightmap texel grid.</summary>
        public Vec3 Pan;
        /// <summary>Lightmap size in texels.</summary>
        public int UClamp, VClamp;
        /// <summary>World units per lightmap texel.</summary>
        public float UScale, VScale;
        /// <summary>Start of a 0-terminated list of light actor references in <see cref="Model.Lights"/> (-1 = none).</summary>
        public int iLightActors;

        /// <summary>Bytes of one light's 1-bit mask: rows of ceil(UClamp/8) bytes, VClamp rows.</summary>
        public int MaskBytes => ((UClamp + 7) >> 3) * VClamp;
    }

    /// <summary>FLeaf: iZone, iPermeating, iVolumetric (compact), VisibleZones(u64).</summary>
    public struct BspLeaf
    {
        public int iZone, iPermeating, iVolumetric;
        public ulong VisibleZones;
    }

    /// <summary>
    /// UE1 UModel (BSP), the v62+ layout used by HP1 (v72-v76) and HP2 (v79).
    /// UModel::Serialize (Engine.dll!0x46ab): UPrimitive (BoundingBox, BoundingSphere), then Vectors, Points,
    /// Nodes, Surfs, Verts, NumSharedSides(i32), NumZones(i32), Zones[NumZones], Polys(obj), LightMap, LightBits,
    /// Bounds, LeafHulls, Leaves, Lights, RootOutside(i32), Linked(i32). docs/analysis/HP1.md §3 (20,307/20,307
    /// parse with 0 leftover bytes).
    /// </summary>
    public sealed class Model
    {
        public Package Package { get; private set; }
        public ExportEntry Export { get; private set; }
        public PropertyList Properties { get; private set; }

        public Box BoundingBox;
        public Sphere BoundingSphere;
        public Vec3[] Vectors;
        public Vec3[] Points;
        public BspNode[] Nodes;
        public BspSurf[] Surfs;
        public BspVert[] Verts;
        public int NumSharedSides;
        public ZoneProperties[] Zones;
        /// <summary>Object reference of the editor UPolys of this model (brush polygons), 0 = none.</summary>
        public int PolysRef;
        public LightMapIndex[] LightMaps;
        /// <summary>Concatenated 1-bit shadow masks (one per light per lightmap).</summary>
        public byte[] LightBits;
        public Box[] Bounds;
        public int[] LeafHulls;
        public BspLeaf[] Leaves;
        /// <summary>Light actor references; lightmaps index into this with 0-terminated runs.</summary>
        public int[] Lights;
        public int RootOutside;
        public int Linked;
        /// <summary>UE2: render sections (batches by material). Empty on UE1.</summary>
        public BspSection[] Sections = Array.Empty<BspSection>();
        /// <summary>UE2: lightmaps (UE1 uses <see cref="LightMaps"/>/<see cref="LightBits"/>, empty on UE2).</summary>
        public Ue2LightMap[] Ue2LightMaps = Array.Empty<Ue2LightMap>();
        /// <summary>UE2: lightmap texture pages.</summary>
        public LightMapTexture[] LightMapTextures = Array.Empty<LightMapTexture>();
        /// <summary>Bytes between the end of the parsed data and the export end (0 for a correct parse).</summary>
        public int Leftover;

        public bool IsUE2 => Package != null && Package.Version >= Script.ScriptObjectReader.UE2Version;

        public static Model Read(Package pkg, ExportEntry e)
        {
            if (pkg.Version < 62)
                // UModel::Serialize has a separate pre-v62 path (Engine.dll!0x46ab, branch ver < 0x3e) not used by HP1/HP2 maps.
                throw new UFormatException($"{pkg.Name}.{e.Path}: pre-v62 UModel layout not supported (v{pkg.Version})");
            if (pkg.Version >= Script.ScriptObjectReader.UE2Version)
            {
                if (pkg.Version < 126)
                    // The UE2 path below follows the v129 branches of HP3's UModel::Serialize; older UE2 versions
                    // (v92-v125) take other branches there (old lightmap arrays, v<0x6e) and are not used by any HP3 map.
                    throw new UFormatException($"{pkg.Name}.{e.Path}: UE2 UModel before v126 not supported (v{pkg.Version})");
                return ReadUe2(pkg, e);
            }

            var m = new Model { Package = pkg, Export = e };
            // RF_HasStack models (brushes of movers) carry a state frame; ObjectReader handles it (tools/hp1/model.py).
            m.Properties = ObjectReader.ReadObject(pkg, e, out var r);

            // UPrimitive::Serialize (Engine.dll!0x3fe9): BoundingBox = 6 floats + IsValid u8, BoundingSphere = 4 floats (v>=62; 3 before).
            m.BoundingBox = Box.Read(r);
            m.BoundingSphere = Sphere.Read(r);

            m.Vectors = ReadVectors(r);
            m.Points = ReadVectors(r);

            int n = Count(r, 39);
            m.Nodes = new BspNode[n];
            for (int i = 0; i < n; i++)
            {
                BspNode nd = default;
                nd.Plane = Plane.Read(r);
                nd.ZoneMask = r.U64();
                nd.NodeFlags = (byte)(r.U8() & 0x1f);
                nd.iVertPool = r.Index();
                nd.iSurf = r.Index();
                nd.iBack = r.Index();
                nd.iFront = r.Index();
                nd.iPlane = r.Index();
                nd.iCollisionBound = r.Index();
                nd.iRenderBound = r.Index();
                nd.iZone0 = r.U8();
                nd.iZone1 = r.U8();
                nd.NumVertices = r.U8();
                nd.iLeaf0 = r.I32();
                nd.iLeaf1 = r.I32();
                m.Nodes[i] = nd;
            }

            n = Count(r, 13);
            m.Surfs = new BspSurf[n];
            for (int i = 0; i < n; i++)
            {
                BspSurf s = default;
                s.Texture = r.Index();
                s.PolyFlags = r.U32();
                s.pBase = r.Index();
                s.vNormal = r.Index();
                s.vTextureU = r.Index();
                s.vTextureV = r.Index();
                s.iLightMap = r.Index();
                s.iBrushPoly = r.Index();
                s.PanU = r.I16();
                s.PanV = r.I16();
                s.Actor = r.Index();
                m.Surfs[i] = s;
            }

            n = Count(r, 2);
            m.Verts = new BspVert[n];
            for (int i = 0; i < n; i++) m.Verts[i] = new BspVert { pVertex = r.Index(), iSide = r.Index() };

            // Plain i32s, not compact (Engine.dll!0x46ab: Serialize(this+0xfc,4), (this+0x100,4)).
            m.NumSharedSides = r.I32();
            int nz = r.I32();
            if (nz < 0 || nz > 64) throw new UFormatException($"{pkg.Name}.{e.Path}: bad NumZones {nz}");
            m.Zones = new ZoneProperties[nz];
            for (int i = 0; i < nz; i++)
                m.Zones[i] = new ZoneProperties { ZoneActor = r.Index(), Connectivity = r.U64(), Visibility = r.U64() };

            m.PolysRef = r.Index();

            n = Count(r, 30);
            m.LightMaps = new LightMapIndex[n];
            for (int i = 0; i < n; i++)
            {
                LightMapIndex l;
                l.DataOffset = r.I32();
                l.Pan = Vec3.Read(r);
                l.UClamp = r.Index();
                l.VClamp = r.Index();
                l.UScale = r.F32();
                l.VScale = r.F32();
                l.iLightActors = r.I32();
                m.LightMaps[i] = l;
            }

            n = Count(r, 1);
            m.LightBits = r.Bytes(n);

            n = Count(r, 25);
            m.Bounds = new Box[n];
            for (int i = 0; i < n; i++) m.Bounds[i] = Box.Read(r);

            n = Count(r, 4);
            m.LeafHulls = new int[n];
            for (int i = 0; i < n; i++) m.LeafHulls[i] = r.I32();

            n = Count(r, 11);
            m.Leaves = new BspLeaf[n];
            for (int i = 0; i < n; i++)
                m.Leaves[i] = new BspLeaf { iZone = r.Index(), iPermeating = r.Index(), iVolumetric = r.Index(), VisibleZones = r.U64() };

            n = Count(r, 1);
            m.Lights = new int[n];
            for (int i = 0; i < n; i++) m.Lights[i] = r.Index();

            m.RootOutside = r.I32();
            m.Linked = r.I32();
            m.Leftover = r.Remaining;
            return m;
        }

        /// <summary>
        /// UE2 UModel (HP3 v129). UModel::Serialize (HP3 Engine.dll!0x14f4c0), v129 branches: UPrimitive (BoundingBox,
        /// BoundingSphere), Vectors, Points, Nodes, Surfs, Verts, NumSharedSides(i32), NumZones(i32), Zones, Polys(obj),
        /// Bounds, LeafHulls, Leaves, Lights, RootOutside(i32), Linked(i32), then Sections (v&gt;104), LightMaps
        /// (v&gt;104), LightMapTextures (v&gt;109). The UE1 LightMap/LightBits arrays are gone (v&gt;104 skips them).
        /// Verified: all 11,743 Model exports of the 34 HP3 maps parse to exactly the export end (H3.1).
        /// </summary>
        static Model ReadUe2(Package pkg, ExportEntry e)
        {
            var m = new Model { Package = pkg, Export = e };
            m.Properties = ObjectReader.ReadObject(pkg, e, out var r);
            m.BoundingBox = Box.Read(r);
            m.BoundingSphere = Sphere.Read(r);
            m.Vectors = ReadVectors(r);
            m.Points = ReadVectors(r);

            int n = Count(r, 74);
            m.Nodes = new BspNode[n];
            for (int i = 0; i < n; i++)
            {
                BspNode nd = default;
                nd.Plane = Plane.Read(r);
                nd.ZoneMask = r.U64();
                nd.NodeFlags = (byte)(r.U8() & 0x1f);
                nd.iVertPool = r.Index();
                nd.iSurf = r.Index();
                nd.iBack = r.Index();
                nd.iFront = r.Index();
                nd.iPlane = r.Index();
                nd.iCollisionBound = r.Index();
                nd.iRenderBound = r.Index();
                nd.ExclusiveSphereBound = Sphere.Read(r);
                nd.Sphere2 = Sphere.Read(r);
                nd.iZone0 = r.U8();
                nd.iZone1 = r.U8();
                nd.NumVertices = r.U8();
                nd.iLeaf0 = r.I32();
                nd.iLeaf1 = r.I32();
                nd.iSection = r.I32();
                nd.iFirstVertex = r.I32();
                nd.iLightMap = r.I32();
                m.Nodes[i] = nd;
            }

            // FBspSurf v129: Material, PolyFlags, pBase, vNormal, vTextureU, vTextureV, iBrushPoly, Actor, Plane,
            // LightMapScale. iLightMap (v<101) and PanU/PanV (v<78) are not serialised.
            n = Count(r, 30);
            m.Surfs = new BspSurf[n];
            for (int i = 0; i < n; i++)
            {
                BspSurf s = default;
                s.Texture = r.Index();
                s.PolyFlags = r.U32();
                s.pBase = r.Index();
                s.vNormal = r.Index();
                s.vTextureU = r.Index();
                s.vTextureV = r.Index();
                s.iLightMap = -1;
                s.iBrushPoly = r.Index();
                s.Actor = r.Index();
                s.Plane = Plane.Read(r);
                s.LightMapScale = r.F32();
                m.Surfs[i] = s;
            }

            n = Count(r, 2);
            m.Verts = new BspVert[n];
            for (int i = 0; i < n; i++) m.Verts[i] = new BspVert { pVertex = r.Index(), iSide = r.Index() };

            m.NumSharedSides = r.I32();
            int nz = r.I32();
            if (nz < 0 || nz > 64) throw new UFormatException($"{pkg.Name}.{e.Path}: bad NumZones {nz}");
            m.Zones = new ZoneProperties[nz];
            for (int i = 0; i < nz; i++)
                m.Zones[i] = new ZoneProperties { ZoneActor = r.Index(), Connectivity = r.U64(), Visibility = r.U64(), LastRenderTime = r.F32() };

            m.PolysRef = r.Index();
            m.LightMaps = Array.Empty<LightMapIndex>();
            m.LightBits = Array.Empty<byte>();

            n = Count(r, 25);
            m.Bounds = new Box[n];
            for (int i = 0; i < n; i++) m.Bounds[i] = Box.Read(r);

            n = Count(r, 4);
            m.LeafHulls = new int[n];
            for (int i = 0; i < n; i++) m.LeafHulls[i] = r.I32();

            n = Count(r, 11);
            m.Leaves = new BspLeaf[n];
            for (int i = 0; i < n; i++)
                m.Leaves[i] = new BspLeaf { iZone = r.Index(), iPermeating = r.Index(), iVolumetric = r.Index(), VisibleZones = r.U64() };

            n = Count(r, 1);
            m.Lights = new int[n];
            for (int i = 0; i < n; i++) m.Lights[i] = r.Index();

            m.RootOutside = r.I32();
            m.Linked = r.I32();

            n = Count(r, 17);
            m.Sections = new BspSection[n];
            for (int i = 0; i < n; i++)
            {
                BspSection s = default;
                int nv = Count(r, 40);
                s.Vertices = new BspVertex[nv];
                for (int k = 0; k < nv; k++)
                {
                    BspVertex v;
                    v.Position = Vec3.Read(r);
                    v.U = r.F32();
                    v.V = r.F32();
                    v.U2 = r.F32();
                    v.V2 = r.F32();
                    v.Normal = Vec3.Read(r);
                    s.Vertices[k] = v;
                }
                s.Revision = r.I32();
                s.Material = r.Index();
                s.NumNodes = r.I32();
                s.PolyFlags = r.U32();
                s.iLightMapTexture = r.I32();
                m.Sections[i] = s;
            }

            n = Count(r, 110);
            m.Ue2LightMaps = new Ue2LightMap[n];
            for (int i = 0; i < n; i++)
            {
                Ue2LightMap l = default;
                l.iTexture = r.Index();
                l.iSurf = r.Index();
                l.iZone = r.Index();
                l.OffsetX = r.Index();
                l.OffsetY = r.Index();
                l.SizeX = r.Index();
                l.SizeY = r.Index();
                l.WorldToLightMap = new float[16];
                for (int k = 0; k < 16; k++) l.WorldToLightMap[k] = r.F32();
                l.Origin = Vec3.Read(r);
                l.XAxis = Vec3.Read(r);
                l.YAxis = Vec3.Read(r);
                int nl = Count(r, 30);
                l.Visibility = new LightVisibility[nl];
                for (int k = 0; k < nl; k++)
                {
                    LightVisibility v;
                    v.Light = r.Index();
                    v.Bits = r.Bytes(Count(r, 1));
                    v.Ints = new int[7];
                    for (int j = 0; j < 7; j++) v.Ints[j] = r.I32();
                    l.Visibility[k] = v;
                }
                l.ObjectRef = r.Index();
                l.Value = r.I32();
                m.Ue2LightMaps[i] = l;
            }

            n = Count(r, 31);
            m.LightMapTextures = new LightMapTexture[n];
            for (int i = 0; i < n; i++)
            {
                LightMapTexture t = default;
                t.Owner = r.Index();
                int nl = Count(r, 4);
                t.LightMaps = new int[nl];
                for (int k = 0; k < nl; k++) t.LightMaps[k] = r.I32();
                t.CacheId = r.U64();
                t.Revision = r.I32();
                t.Data0 = LazyBytes(r);
                t.Data1 = LazyBytes(r);
                t.Format = r.U8();
                t.USize = r.I32();
                t.VSize = r.I32();
                t.StaticRevision = r.I32();
                m.LightMapTextures[i] = t;
            }
            m.Leftover = r.Remaining;
            return m;
        }

        /// <summary>TLazyArray&lt;BYTE&gt; (v&gt;=62): SkipPos (absolute file offset of the end), compact count, bytes.</summary>
        internal static byte[] LazyBytes(UReader r)
        {
            int skip = r.I32();
            var b = r.Bytes(Count(r, 1));
            if (skip != r.Position) throw new UFormatException($"lazy array end 0x{skip:X} != 0x{r.Position:X}");
            return b;
        }

        static Vec3[] ReadVectors(UReader r)
        {
            int n = Count(r, 12);
            var v = new Vec3[n];
            for (int i = 0; i < n; i++) v[i] = Vec3.Read(r);
            return v;
        }

        /// <summary>TArray count (compact) with a sanity bound from the minimum element size.</summary>
        static int Count(UReader r, int minElementBytes)
        {
            int n = r.Index();
            if (n < 0 || (long)n * minElementBytes > r.Remaining)
                throw new UFormatException($"bad array count {n} at 0x{r.Position:X}");
            return n;
        }

        /// <summary>
        /// Bounds of all Points. The stored UPrimitive BoundingBox of the level BSP is empty (IsValid=0, all zero)
        /// in HP1 maps, so use this for the level extent.
        /// </summary>
        public Box PointBounds()
        {
            if (Points.Length == 0) return new Box();
            var b = new Box { Min = Points[0], Max = Points[0], IsValid = 1 };
            foreach (var p in Points)
            {
                b.Min = new Vec3(Math.Min(b.Min.X, p.X), Math.Min(b.Min.Y, p.Y), Math.Min(b.Min.Z, p.Z));
                b.Max = new Vec3(Math.Max(b.Max.X, p.X), Math.Max(b.Max.Y, p.Y), Math.Max(b.Max.Z, p.Z));
            }
            return b;
        }

        /// <summary>Polygon vertex indices of a node (into <see cref="Points"/>).</summary>
        public int NodeVertex(in BspNode node, int k) => Verts[node.iVertPool + k].pVertex;

        /// <summary>
        /// Light actor references of one lightmap: the 0-terminated run starting at iLightActors.
        /// Structure checked on HP1: the masks of all lightmaps exactly tile LightBits (see LightMapData).
        /// </summary>
        public int[] LightActorsOf(in LightMapIndex lm)
        {
            if (lm.iLightActors < 0) return Array.Empty<int>();
            int k = 0;
            while (lm.iLightActors + k < Lights.Length && Lights[lm.iLightActors + k] != 0) k++;
            var res = new int[k];
            Array.Copy(Lights, lm.iLightActors, res, 0, k);
            return res;
        }

        public override string ToString() =>
            $"Model {Package?.Name}.{Export?.Path}: {Points.Length} points, {Nodes.Length} nodes, {Surfs.Length} surfs, {Zones.Length} zones, {(IsUE2 ? Ue2LightMaps.Length : LightMaps.Length)} lightmaps";
    }
}
