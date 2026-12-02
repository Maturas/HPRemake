using Unreal.Formats.Content;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Levels.Lighting;
using Unreal.Formats.Script;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>
/// FB1119 L71 (owner feedback, round 2: the Lumos walls are see-through before Lumos). The walls are BSP surfaces with
/// PolyFlags Modulated|NotSolid|HighShadowDetail (+Gouraud). HP2's D3D device draws every surface in passes
/// (D3DDrv.dll!0x3ac0 UD3DRenderDevice::DrawComplexSurface: texture with the surface's blending, then the lightmap with
/// SetBlending(0x40) = modulate, whatever the surface's own blending), so a modulated surface's lightmap darkens what is
/// behind it: unlit (dark lightmap) it is black, lit by Lumos (a dynamic light, merged into the lightmap) it lets the
/// background through. Render.dll!0x24f30 URender::DrawFrame draws Modulated/HighShadowDetail surfaces only when the
/// viewport actor is a PlayerPawn, through the same DrawComplexSurface on hardware devices (SpanBased == 0).
/// This test checks the data side: the Adv3 Lumos walls carry lightmaps and those are dark.
/// </summary>
public class FB1119bLumosWallTests
{
    readonly ITestOutputHelper _o;
    public FB1119bLumosWallTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void L71LumosWallsAreLightmappedAndDark()
    {
        var game = TestData.RequireHP2();
        var defs = new ScriptActorDefaults(ClassRegistry.Load(game));
        var map = LevelMap.Load(game.Packages, "Adv3DungeonQuest");
        var model = map.MainModel;
        var lit = LightMapBuilder.Build(map, defs, new LightingOptions { KeepTexels = true });
        int walls = 0, withLightmap = 0;
        double sum = 0; int n = 0;
        var seen = new HashSet<int>();
        for (int i = 0; i < model.Nodes.Length; i++)
        {
            var node = model.Nodes[i];
            if (node.iSurf < 0 || !seen.Add(node.iSurf)) continue;
            var s = model.Surfs[node.iSurf];
            if ((s.PolyFlags & PolyFlags.Modulated) == 0 || (s.PolyFlags & (PolyFlags.Translucent | PolyFlags.Invisible)) != 0) continue;
            walls++;
            if (s.iLightMap < 0) continue;
            withLightmap++;
            var sl = lit.Get(node.iSurf, node.iZone1) ?? lit.Get(node.iSurf, node.iZone0);
            if (sl?.Snapshot7 == null) continue;
            foreach (var t in sl.Snapshot7) sum += t;
            n += sl.Snapshot7.Length;
        }
        _o.WriteLine($"Adv3DungeonQuest: {walls} modulated BSP surfaces, {withLightmap} with a lightmap, L7 average {(n > 0 ? sum / n : -1):0.0} over {n / 3} texels");
        Assert.True(walls > 0);
        Assert.Equal(walls, withLightmap);
        // 60 surfaces (2 chasm walls 0x00800048, 53 Lumos-stair faces 0x00A00048, 5 ledge faces 0x00A01048), L7 ≈ 25:
        // the lightmap pass multiplies what is behind by 4·25/255 ≈ 0.4 on top of the texture's 2·tex.
        Assert.True(n > 0 && sum / n < 32, "the Lumos walls' lightmaps are dark (L7 average < 32 of 127)");
    }
}
