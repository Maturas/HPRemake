using Unreal.Formats.Content;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Levels.Lighting;
using Unreal.Formats.Script;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>
/// FB1119 L63 (owner feedback, round 2: the Grand Staircase's movers still far too bright after L60). A mover brush's
/// stored FLightMapIndex entries belong to its polygons (Polys, in order): BrushModel pairs them by the texel span of each
/// polygon, LightMapBuilder builds one rect per lightmap in its polygon's frame. Before, only brushes with one polygon per
/// surface (77 of Grandstaircase_hub's movers) were lightmapped; the moving staircases (ElevatorMovers: 55 polygons,
/// 55 lightmaps, 37 surfaces) kept the shadowless radius rule.
/// </summary>
public class FB1119bMoverLightingTests
{
    readonly ITestOutputHelper _o;
    public FB1119bMoverLightingTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void L63MoverLightmapsBelongToTheirPolygons()
    {
        var game = TestData.RequireHP2();
        var defs = new ScriptActorDefaults(ClassRegistry.Load(game));
        var map = LevelMap.Load(game.Packages, "Grandstaircase_hub");
        var movers = new List<MoverLightInput>();
        int brushes = 0, fullyPaired = 0;
        var centre = new Dictionary<string, Vec3>();
        foreach (var a in map.Actors)
        {
            if (a.Properties == null || !a.Properties.Has("Brush") || a.ClassName == "Brush") continue;
            var b = BrushModel.Build(map, a, null);
            if (b.Brush == null || b.Brush.LightMaps == null || b.Brush.LightMaps.Length == 0 || b.Polygons.Count == 0) continue;
            brushes++;
            // Every polygon whose texels fit is paired; with as many lightmaps as polygons, all of them.
            if (b.Polygons.All(p => p.LightMap >= 0)) fullyPaired++;
            else _o.WriteLine($"{a.Name}: {b.Polygons.Count(p => p.LightMap < 0)} of {b.Polygons.Count} polygons without a lightmap ({b.Brush.LightMaps.Length} lightmaps)");
            int zone = MeshLighting.PointRegion(map.MainModel, b.Transform.Location).zone;
            movers.Add(new MoverLightInput { Name = a.Name, Brush = b.Brush, Transform = b.Transform, Zone = Math.Max(0, zone), LightMapFacets = b.LightMapFacets });
            var vs = b.Polygons.SelectMany(p => p.Vertices).ToList();
            centre[a.Name] = b.Transform.ToWorld(new Vec3(vs.Average(v => v.X), vs.Average(v => v.Y), vs.Average(v => v.Z)));
        }
        var lit = LightMapBuilder.Build(map, defs, new LightingOptions { KeepTexels = true }, movers);
        _o.WriteLine($"brushes with lightmaps {brushes}, fully paired {fullyPaired}, lit movers {lit.MoverRects.Count}; {lit.Stats}");
        Assert.True(fullyPaired >= 100, $"{fullyPaired} of {brushes}");
        Assert.True(lit.MoverRects.Count >= 100);
        Assert.Equal(55, lit.MoverRects["ElevatorMover4"].Count(r => r != null));

        // The moving staircases' lightmaps are no brighter than the BSP around them (L7 averages; walls within 400 uu).
        var bsp = lit.Surfaces.Where(s => s.Model == null).ToList();
        foreach (var name in new[] { "ElevatorMover1", "ElevatorMover4", "ElevatorMover5", "ElevatorMover6" })
        {
            double sum = 0; int n = 0;
            foreach (var r in lit.MoverRects[name]) if (r?.Snapshot7 != null) { foreach (var t in r.Snapshot7) sum += t; n += r.Snapshot7.Length; }
            double around = 0; int an = 0;
            foreach (var s in bsp)
            {
                var o = s.Facet.TexelOrigin + s.Facet.UStep * (s.Width / 2f) + s.Facet.VStep * (s.Height / 2f) - centre[name];
                if (Math.Sqrt(o.X * o.X + o.Y * o.Y + o.Z * o.Z) > 400 || s.Snapshot7 == null) continue;
                foreach (var t in s.Snapshot7) around += t;
                an += s.Snapshot7.Length;
            }
            _o.WriteLine($"{name}: L7 {sum / n:0.0} over {n / 3} texels, BSP within 400 uu {around / an:0.0}");
            Assert.True(sum / n <= around / an * 1.25, name);
        }
    }
}
