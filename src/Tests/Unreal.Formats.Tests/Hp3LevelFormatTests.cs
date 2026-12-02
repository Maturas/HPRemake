using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>
/// H3.1: the UE2 (HP3 v129) level formats — Model (BSP, sections, lightmaps), Polys, StaticMesh (render streams, kDOP
/// collision, raw triangles), StaticMeshInstance, TerrainInfo, TerrainSector — read every object of every HP3 map
/// to the exact export end, and the data is structurally consistent. Skips without HP3\.
/// </summary>
public class Hp3LevelFormatTests
{
    readonly ITestOutputHelper _o;
    public Hp3LevelFormatTests(ITestOutputHelper o) { _o = o; }

    static IEnumerable<string> MapNames(GameData game) =>
        game.Packages.AllPackageFiles.Where(f => string.Equals(Path.GetExtension(f), ".unr", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension).OrderBy(m => m, StringComparer.OrdinalIgnoreCase);

    [SkippableFact]
    public void EveryHp3MapReadsAllUe2LevelObjects()
    {
        var game = TestData.RequireHP3();
        var totals = new SortedDictionary<string, int>();
        int maps = 0, users = 0, resolved = 0;
        foreach (var name in MapNames(game))
        {
            var map = LevelMap.Load(game.Packages, name);
            var s = Ue2LevelScan.Run(game.Packages, map);
            maps++;
            foreach (var kv in s.ByClass)
            {
                Assert.True(kv.Value.Failed == 0, $"{name} {kv.Key}: {kv.Value.Failed} failed, first: {kv.Value.FirstError}");
                totals[kv.Key] = totals.GetValueOrDefault(kv.Key) + kv.Value.Ok;
            }
            Assert.True(s.BspNodes > 0, name);
            Assert.Equal(s.MeshesUsed, s.MeshesUsedRead);
            users += s.StaticMeshUsers;
            resolved += s.StaticMeshUsersResolved;
            game.Packages.Unload(name);
        }
        _o.WriteLine($"{maps} maps: " + string.Join(", ", totals.Select(kv => $"{kv.Key} {kv.Value}")) + $"; static mesh users {users}, resolved {resolved}");
        Assert.Equal(34, maps);
        // docs/analysis/HP3.md §2 census (maps only): Model/Polys 11,743 each, StaticMeshInstance 14,866, TerrainSector 402.
        Assert.Equal(11743, totals["Model"]);
        Assert.Equal(11743, totals["Polys"]);
        Assert.Equal(14866, totals["StaticMeshInstance"]);
        Assert.Equal(402, totals["TerrainSector"]);
        Assert.Equal(27, totals["TerrainInfo"]);
        Assert.Equal(users, resolved);
    }

    [SkippableFact]
    public void EveryHp3StaticMeshReadsAndIsConsistent()
    {
        var game = TestData.RequireHP3();
        int n = 0, withCollisionModel = 0, tris = 0;
        foreach (var file in game.Packages.AllPackageFiles)
        {
            var pkg = Package.Load(file);
            foreach (var e in pkg.ExportsOfClass("StaticMesh"))
            {
                var m = StaticMesh.Read(pkg, e);
                Assert.Equal(0, m.Leftover);
                Assert.Equal(9, m.InternalVersion);
                foreach (var s in m.Sections)
                {
                    Assert.Equal(0, s.IsStrip);
                    Assert.True(s.FirstIndex + 3 * s.NumPrimitives <= m.Indices.Length, $"{pkg.Name}.{e.Path}");
                }
                foreach (int i in m.Indices) Assert.True(i < m.Positions.Length);
                foreach (var t in m.CollisionTriangles)
                    Assert.True(t.V0 < m.Positions.Length && t.V1 < m.Positions.Length && t.V2 < m.Positions.Length, $"{pkg.Name}.{e.Path}");
                if (m.CollisionModel != 0) withCollisionModel++;
                tris += m.TriangleCount;
                n++;
            }
        }
        _o.WriteLine($"{n} static meshes, {tris} triangles, {withCollisionModel} with a collision model");
        Assert.Equal(923, n); // docs/analysis/HP3.md §2
    }

    [SkippableFact]
    public void Hp3InfirmaryBspIsConsistent()
    {
        var game = TestData.RequireHP3();
        var map = LevelMap.Load(game.Packages, "HP3_Infirmary");
        var m = map.MainModel;
        Assert.True(m.IsUE2);
        Assert.Equal(0, m.Leftover);
        Assert.Empty(m.LightMaps);
        Assert.NotEmpty(m.Sections);
        foreach (var nd in m.Nodes)
        {
            Assert.True(nd.iVertPool + nd.NumVertices <= m.Verts.Length);
            Assert.True(nd.iSurf >= 0 && nd.iSurf < m.Surfs.Length);
            Assert.True(nd.iSection >= -1 && nd.iSection < m.Sections.Length);
            Assert.True(nd.iLightMap >= -1 && nd.iLightMap < m.Ue2LightMaps.Length);
            if (nd.iSection >= 0 && nd.NumVertices > 0)
                Assert.True(nd.iFirstVertex + nd.NumVertices <= m.Sections[nd.iSection].Vertices.Length);
            float len = nd.Plane.Normal.Length;
            Assert.InRange(len, 0.99f, 1.01f);
        }
        foreach (var s in m.Surfs) Assert.True(s.LightMapScale > 0);
        int fullMasks = 0, shortMasks = 0;
        foreach (var l in m.Ue2LightMaps)
        {
            Assert.True(l.iSurf >= 0 && l.iSurf < m.Surfs.Length);
            Assert.True(l.iTexture >= 0 && l.iTexture < m.LightMapTextures.Length);
            foreach (var v in l.Visibility)
            {
                // The mask covers the rectangle Ints[3..6] (MinX, MinY, MaxX, MaxY) of size Ints[0] x Ints[1].
                Assert.Equal(((v.Ints[0] + 7) / 8) * v.Ints[1], v.Bits.Length);
                Assert.Equal(v.Ints[5] - v.Ints[3] + 1, v.Ints[0]);
                Assert.Equal(v.Ints[6] - v.Ints[4] + 1, v.Ints[1]);
                Assert.True(v.Ints[5] < l.SizeX && v.Ints[6] < l.SizeY);
                if (v.Ints[0] == l.SizeX && v.Ints[1] == l.SizeY) fullMasks++;
                else shortMasks++;
            }
        }
        _o.WriteLine($"light masks: {fullMasks} whole-lightmap, {shortMasks} sub-rectangle");
        // Lightmap texels are not stored: both texel arrays of every lightmap texture are empty (rebuilt at load).
        foreach (var t in m.LightMapTextures) { Assert.Empty(t.Data0); Assert.Empty(t.Data1); }
        // Every lightmap belongs to exactly one texture page.
        Assert.Equal(m.Ue2LightMaps.Length, m.LightMapTextures.Sum(t => t.LightMaps.Length));
        _o.WriteLine($"{m}; {m.Sections.Length} sections, {m.Ue2LightMaps.Length} lightmaps on {m.LightMapTextures.Length} pages");
    }
}
