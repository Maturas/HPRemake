using System.Text.Json;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;

namespace Unreal.Formats.Tests;

/// <summary>
/// Golden tests for the Levels area against docs/analysis/HP1.md (§2, §3, §5.1) and the Python reference
/// outputs in work/hp1/levels (levels_summary.csv, bsp_summary.csv, map_table.md, cutscenes/).
/// </summary>
public class LevelTests
{
    static IEnumerable<string> MapFiles(GameData game) =>
        game.Packages.AllPackageFiles.Where(f => string.Equals(Path.GetExtension(f), ".unr", StringComparison.OrdinalIgnoreCase));

    static LevelMap Load(GameData game, string map) => LevelMap.Load(game.Packages, map);

    [SkippableFact]
    public void AllMaps_ModelsActorsCutscenes_MatchGoldenTotals()
    {
        var game = TestData.RequireHP1();
        int maps = 0, modelsOk = 0, polysOk = 0, propErrors = 0, cutActors = 0, cutLines = 0;
        long lightmaps = 0, lightBits = 0, zones = 0;
        var classes = new Dictionary<string, int>();
        foreach (var file in MapFiles(game))
        {
            var pkg = Package.Load(file);
            var map = LevelMap.Load(pkg);
            maps++;
            Assert.Equal(0, map.Level.Leftover);
            Assert.Equal(pkg.Exports.Count(e => e.HasStack && e.ClassName != "Model" && e.ClassName != "Polys"), map.Actors.Count);
            foreach (var a in map.Actors)
            {
                classes[a.ClassName] = classes.GetValueOrDefault(a.ClassName) + 1;
                Assert.NotNull(a.Properties);
                Assert.Equal(0, a.TrailingBytes);
                propErrors += PropertyCheck.Validate(a.Properties, a.Export.SerialOffset + a.Export.SerialSize).Count;
            }
            foreach (var e in pkg.ExportsOfClass("Model"))
            {
                var m = Model.Read(pkg, e);
                Assert.Equal(0, m.Leftover);
                modelsOk++;
            }
            foreach (var e in pkg.ExportsOfClass("Polys"))
            {
                var p = Polys.Read(pkg, e);
                Assert.Equal(0, p.Leftover);
                polysOk++;
            }
            var main = map.MainModel;
            lightmaps += main.LightMaps.Length;
            lightBits += main.LightBits.Length;
            zones += main.Zones.Length;
            foreach (var s in CutScenes.Extract(map))
            {
                if (s.ClassName == "CutScene") cutActors++;
                cutLines += s.Lines.Count;
            }
        }
        Assert.Equal(41, maps);
        Assert.Equal(20307, modelsOk);
        Assert.Equal(20307, polysOk);
        Assert.Equal(0, propErrors);
        // HP1.md §3: main-level models: 97,539 lightmap entries, 7.6 MB LightBits, 498 zones (bsp_summary.csv sums).
        Assert.Equal(97539, lightmaps);
        Assert.Equal(7596233, lightBits);
        Assert.Equal(498, zones);
        // HP1.md §2 placed-actor census and §4.3 cut-scenes.
        Assert.Equal(13550, classes["Light"]);
        Assert.Equal(873, classes["Mover"]);
        Assert.Equal(403, classes["Trigger"]);
        Assert.Equal(1169, classes["BlockAll"]);
        Assert.Equal(989, classes["InterpolationPoint"]);
        Assert.Equal(287, cutActors);
        Assert.Equal(9142, cutLines);
    }

    [SkippableFact]
    public void LevTut1_MainModel_MatchesReferenceAndLightBitsTile()
    {
        var game = TestData.RequireHP1();
        var map = Load(game, "Lev_Tut1");
        var m = map.MainModel;
        // work/hp1/levels/bsp_summary.csv row Lev_Tut1.unr
        Assert.Equal("Model994", m.Export.Name);
        Assert.Equal(2141731, m.Export.SerialSize);
        Assert.Equal(11521, m.Points.Length);
        Assert.Equal(7344, m.Nodes.Length);
        Assert.Equal(3658, m.Surfs.Length);
        Assert.Equal(14, m.Zones.Length);
        Assert.Equal(3616, m.LightMaps.Length);
        Assert.Equal(567924, m.LightBits.Length);
        Assert.Equal(1679, m.Leaves.Length);
        Assert.Equal(110081, m.Lights.Length);

        // Every lightmap's masks (one per light, ceil(UClamp/8)*VClamp bytes) tile LightBits exactly.
        var (maskBytes, outOfRange, overlap, _) = LightMapData.Check(m);
        Assert.Equal(m.LightBits.Length, maskBytes);
        Assert.Equal(0, outOfRange);
        Assert.Equal(0, overlap);
        // Lightmap light lists name Light actors of the map.
        var lm = LightMapData.All(m).First(x => x.Masks.Length > 0);
        Assert.All(lm.Masks, k => Assert.True(map.Package.Exports[k.LightActor - 1].ClassName.Contains("Light") ||
                                                map.Package.Exports[k.LightActor - 1].HasStack));
        // Zones reference ZoneInfo-like actors or the LevelInfo (zone 0).
        Assert.All(m.Zones.Where(z => z.ZoneActor != 0), z => Assert.Contains("Info", map.Package.ClassNameOf(z.ZoneActor)));

        // Exactly one Model is the level BSP; the others belong to brush actors.
        var owners = map.ModelOwners();
        Assert.Single(owners, o => o.Kind == ModelKind.LevelBsp);
        Assert.Equal(map.Level.ModelRef, owners.Single(o => o.Kind == ModelKind.LevelBsp).Export.Ref);
        Assert.Equal(map.ActorsOfClass("Brush").Count(), owners.Count(o => o.Kind == ModelKind.CsgBrush));
        Assert.Equal(15, owners.Count(o => o.Kind == ModelKind.ActorBrush && o.Owner.ClassName == "Mover"));
    }

    [SkippableFact]
    public void LevTut1_ActorsAndActorInfo()
    {
        var game = TestData.RequireHP1();
        var map = Load(game, "Lev_Tut1");
        // ULevel.Actors(0) is the real LevelInfo (LevelInfo5 is a stray second one).
        Assert.Equal("LevelInfo0", map.LevelInfo.Name);
        Assert.Equal(0, map.LevelInfo.LevelIndex);
        Assert.Equal("Hogwarts Entrance", map.Summary.GetString("Title"));

        var chains = new ClassChains(game.Packages);
        var defaults = new StockActorDefaults(chains);
        var harry = map.Actors.Single(a => a.Name == "harry0");
        Assert.Equal(new[] { "Harry", "baseHarry", "PlayerPawn", "Pawn", "Actor", "Object" }, chains.Chain(map.Package, harry.Export.ClassRef));
        var hi = ActorInfo.From(harry, defaults);
        Assert.Equal(-72.277519f, hi.Location.X, 4);
        Assert.Equal(-1418.956787f, hi.Location.Y, 4);
        Assert.Equal(-231.260498f, hi.Location.Z, 4);
        Assert.Equal(-43396, hi.Rotation.Yaw);
        Assert.Equal("Harry", hi.Tag);
        Assert.Equal("None,Entrance Hall", hi.Group);

        var light = ActorInfo.From(map.Actors.Single(a => a.Name == "Light2249"), defaults);
        Assert.Equal(0.5f, light.DrawScale);
        Assert.False(light.bHidden);                      // explicit, class default is True
        Assert.Equal(0, light.LightBrightness);           // explicit
        Assert.Equal(1, light.LightType);                 // Engine.Light.default.LightType = LT_Steady
        Assert.Equal(64, light.LightRadius);              // Engine.Light.default.LightRadius
        Assert.Equal("HPParticle.hp_fx.General.CandleF", light.Texture);
        Assert.Contains("DrawScale", light.Explicit);
        Assert.DoesNotContain("LightType", light.Explicit);

        var enums = ActorEnums.Load(game.Packages);
        Assert.Equal("LT_Steady", enums.LightType[1]);
        Assert.Equal("LE_None", enums.LightEffect[0]);
        Assert.Equal("DT_Mesh", enums.DrawType[2]);
        Assert.Equal("STY_Translucent", enums.Style[3]);

        var brush = map.Actors.Single(a => a.Name == "Brush1369");
        Assert.Equal("Model72", map.Package.ObjectName(brush.Properties.GetObject("Brush")));
    }

    [SkippableFact]
    public void MapTable_PlayerPawnsAndOrder()
    {
        var game = TestData.RequireHP1();
        var chains = new ClassChains(game.Packages);
        var order = MapTable.PlayOrder(game);
        var names = MapTable.LevelNames(game);
        // map_table.md (HP1.md §5.1)
        var expect = new (string map, int idx, string name, string pawn, int surfs, int zones, int cuts)[]
        {
            ("Lev_Tut1", 1, "Hogwarts Main Entrance", "Harry", 3658, 14, 16),
            ("Lev_Tut2", 4, "Flying Lesson", "BroomHarry", 751, 3, 14),
            ("Lev4_Sneak", 28, "Sneak Up To The Tower", "InvisibleHarry", 3212, 22, 18),
            ("Lev5_fluffy", 31, "The Forbidden Corridor", "HarryL502", 2954, 11, 7),
            ("startup", 99, "", "Harry", 10, 2, 1),
            ("Entry", 99, "", "", 0, 0, 0),
        };
        foreach (var e in expect)
        {
            var row = MapTable.Row(Load(game, e.map), chains, order, names);
            Assert.Equal(e.idx, row.Index);
            Assert.Equal(e.name, row.LevelName);
            Assert.Equal(e.pawn, row.PlayerPawn);
            Assert.Equal(e.surfs, row.BspSurfs);
            Assert.Equal(e.zones, row.BspZones);
            Assert.Equal(e.cuts, row.CutScenes);
        }
        var tr = MapTable.Transitions(Load(game, "Lev_Tut2"));
        Assert.Contains(tr, t => t.Kind == "TriggerChangeLevel" && t.Target == "lev_tut3.unr" && t.Tag == "ChangeLevel");
        Assert.Contains(tr, t => t.Kind == "TriggerGotoStoryBook" && t.Target == "storybook 2");
    }

    [SkippableFact]
    public void LevTut1_CutSceneScripts()
    {
        var game = TestData.RequireHP1();
        var scripts = CutScenes.Extract(Load(game, "Lev_Tut1"));
        Assert.Equal(16, scripts.Count);
        Assert.Equal(603, scripts.Sum(s => s.Lines.Count)); // work/hp1/levels/cutscenes/Lev_Tut1.txt
        var cs = scripts.Single(s => s.ActorName == "CutScene4");
        Assert.Equal("CutScene", cs.Tag);
        Assert.Contains(cs.Flags, f => f.Key == "bLevelLoadStarts" && f.Value);
        Assert.Equal("Capture", cs.Lines[0].Text);
        Assert.Equal(("Cast0Script", 1), (cs.Lines[0].Property, cs.Lines[0].Index));
        Assert.Equal("Waitfor HarryIntro", cs.Lines[1].Text);
        Assert.Equal("Lev_Tut1.harry0", cs.Cast[0].Actor);
        Assert.Equal("Harry", cs.Cast[0].Alias);
        var loc = cs.Locs.Single(l => l.Index == 3);
        Assert.Equal(("Lev_Tut1.CutCameraPos18", "StartCam"), (loc.Actor, loc.Alias));
        Assert.Contains("  Cast0Script[3]         Waitfor HarryIntro", CutScenes.Format(scripts));
    }

    [SkippableFact]
    public void LevTut1_BspGeometry_WindingUVsAndGlb()
    {
        var game = TestData.RequireHP1();
        var map = Load(game, "Lev_Tut1");
        var m = map.MainModel;
        var tex = new PackageTextureInfo(game.Packages);
        var polys = BspGeometry.Build(m, tex);
        Assert.True(polys.Count > 5000, $"{polys.Count} polygons");
        Assert.All(polys, p => Assert.False(PolyFlags.IsHidden(p.PolyFlags)));
        Assert.All(polys, p => Assert.True(p.Texture.Found, p.Texture.Path));
        Assert.All(polys, p => Assert.All(p.UVs, uv => Assert.True(float.IsFinite(uv.X) && float.IsFinite(uv.Y))));

        // Node vertex order agrees with the surface normal in the FPoly::CalcNormal sense.
        int agree = polys.Count(p => Vec3.Dot(BspGeometry.PolygonNormal(p.Vertices), p.Normal) > 0);
        Assert.True(agree >= polys.Count * 0.999, $"{agree}/{polys.Count} polygons wound along their normal");
        // Vertices lie on the node plane.
        foreach (var p in polys.Take(500))
        {
            var pl = m.Nodes[p.Node].Plane;
            foreach (var v in p.Vertices) Assert.True(Math.Abs(Vec3.Dot(pl.Normal, v) - pl.W) < 0.5f);
        }

        // Texture sizes come from the Texture export (HP_1st.Wall.Woodwall_1 is 128x256 in work/hp1/textures_manifest.csv).
        var wall = polys.First(p => p.Texture.Path == "HP_1st.Wall.Woodwall_1").Texture;
        Assert.Equal((128, 256), (wall.USize, wall.VSize));

        // The player stands inside the BSP bounds.
        var harry = ActorInfo.From(map.Actors.Single(a => a.Name == "harry0"));
        Assert.Equal(0, m.BoundingBox.IsValid); // the level BSP's stored UPrimitive bounds are empty
        var bounds = m.PointBounds();
        Assert.True(bounds.Contains(harry.Location), $"{harry.Location} not in {bounds}");

        // glb: header, JSON, one material per texture, POSITION bounds contain Harry in glTF axes (X, Z, Y).
        var glb = new BspGlb();
        var bytes = glb.Build(polys, map.Name);
        Assert.Equal(0x46546C67u, BitConverter.ToUInt32(bytes, 0));
        Assert.Equal(2u, BitConverter.ToUInt32(bytes, 4));
        Assert.Equal((uint)bytes.Length, BitConverter.ToUInt32(bytes, 8));
        int jlen = (int)BitConverter.ToUInt32(bytes, 12);
        using var doc = JsonDocument.Parse(bytes.AsMemory(20, jlen));
        var root = doc.RootElement;
        int distinctTextures = polys.Select(p => p.Texture.Path).Distinct().Count();
        Assert.Equal(distinctTextures, root.GetProperty("materials").GetArrayLength());
        Assert.Contains(root.GetProperty("materials").EnumerateArray(), x => x.GetProperty("name").GetString() == "HP_1st.Wall.Woodwall_1");
        int idxCount = 0;
        float[] mn = { float.MaxValue, float.MaxValue, float.MaxValue }, mx = { float.MinValue, float.MinValue, float.MinValue };
        foreach (var mesh in root.GetProperty("meshes").EnumerateArray())
            foreach (var prim in mesh.GetProperty("primitives").EnumerateArray())
            {
                var acc = root.GetProperty("accessors");
                idxCount += acc[prim.GetProperty("indices").GetInt32()].GetProperty("count").GetInt32();
                var pos = acc[prim.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                for (int i = 0; i < 3; i++)
                {
                    mn[i] = Math.Min(mn[i], pos.GetProperty("min")[i].GetSingle());
                    mx[i] = Math.Max(mx[i], pos.GetProperty("max")[i].GetSingle());
                }
            }
        Assert.Equal(glb.TriangleCount * 3, idxCount);
        float[] h = { harry.Location.X, harry.Location.Z, harry.Location.Y };
        for (int i = 0; i < 3; i++) Assert.InRange(h[i], mn[i], mx[i]);
    }

    [SkippableFact]
    public void BrushPolys_AreEditorPolygons()
    {
        var game = TestData.RequireHP1();
        var map = Load(game, "Lev_Tut1");
        var brush = map.Actors.Single(a => a.Name == "Brush1369");
        var model = Model.Read(map.Package, map.Package.Exports[brush.Properties.GetObject("Brush") - 1]);
        Assert.Equal(0, model.Leftover);
        Assert.Empty(model.Nodes); // CSG brushes carry polygons only; the BSP lives in the level model
        var polys = Polys.Read(map.Package, map.Package.Exports[model.PolysRef - 1]);
        Assert.Equal(0, polys.Leftover);
        Assert.NotEmpty(polys.Items);
        foreach (var p in polys.Items)
        {
            Assert.InRange(p.Vertices.Length, 3, Polys.MaxVertices);
            Assert.InRange(p.Normal.Length, 0.99f, 1.01f);
            Assert.True(Vec3.Dot(BspGeometry.PolygonNormal(p.Vertices), p.Normal) > 0);
        }
    }

    [SkippableFact]
    public void LevTut1_MoverBrush_PlacedInDoorway()
    {
        var game = TestData.RequireHP1();
        var map = Load(game, "Lev_Tut1");
        var door = map.Actors.Single(a => a.Name == "Mover0"); // GrandHallDoors, Location (-288,-1200,-188)
        var xf = BrushTransform.Of(door);
        Assert.Equal(-147456, xf.Rotation.Yaw);
        var r = new BrushTransform { Rotation = new Rotator(0, 16384, 0), MainScale = new Vec3(1, 1, 1), PostScale = new Vec3(1, 1, 1) };
        var x = r.Rotate(new Vec3(1, 0, 0)); // yaw turns +X toward +Y
        Assert.Equal((0f, 1f, 0f), ((float)Math.Round(x.X, 5), (float)Math.Round(x.Y, 5), (float)Math.Round(x.Z, 5)));

        var polys = BrushGeometry.Build(map, door, new PackageTextureInfo(game.Packages));
        Assert.NotEmpty(polys);
        foreach (var p in polys)
        {
            Assert.True(p.Texture.Found, p.Texture.Path);
            foreach (var v in p.Vertices) Assert.True((v - xf.Location).Length < 200f, $"{v} far from {xf.Location}");
            Assert.True(Vec3.Dot(BspGeometry.PolygonNormal(p.Vertices), p.Normal) > 0);
        }
        // The door slab is thin along X after the -90 degree yaw (it closes the doorway in the Y-Z plane).
        float minX = polys.SelectMany(p => p.Vertices).Min(v => v.X), maxX = polys.SelectMany(p => p.Vertices).Max(v => v.X);
        float minY = polys.SelectMany(p => p.Vertices).Min(v => v.Y), maxY = polys.SelectMany(p => p.Vertices).Max(v => v.Y);
        Assert.True(maxX - minX < maxY - minY, $"x extent {maxX - minX}, y extent {maxY - minY}");
    }

    /// <summary>HP2 (v79) uses the same ULevel/UModel/UPolys layouts (docs/analysis/HP2.md: BSP parses exactly on all 42 maps).</summary>
    [SkippableFact]
    public void HP2_Maps_LevelAndModelsParseExactly()
    {
        var game = TestData.RequireHP2();
        int maps = 0, models = 0;
        foreach (var file in MapFiles(game))
        {
            var pkg = Package.Load(file);
            var map = LevelMap.Load(pkg);
            Assert.Equal(0, map.Level.Leftover);
            Assert.All(map.Actors, a => Assert.Equal(0, a.TrailingBytes));
            foreach (var e in pkg.ExportsOfClass("Model"))
            {
                Assert.Equal(0, Model.Read(pkg, e).Leftover);
                models++;
            }
            foreach (var e in pkg.ExportsOfClass("Polys")) Assert.Equal(0, Polys.Read(pkg, e).Leftover);
            var (maskBytes, outOfRange, overlap, _) = LightMapData.Check(map.MainModel);
            Assert.Equal(map.MainModel.LightBits.Length, maskBytes);
            maps++;
        }
        Assert.True(maps >= 40, $"{maps} HP2 maps");
        Assert.True(models > maps);
    }
}
