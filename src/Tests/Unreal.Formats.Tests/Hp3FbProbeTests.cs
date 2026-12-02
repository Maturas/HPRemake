using Unreal.Formats.Core;
using Unreal.Formats.Textures;
using UTexture = Unreal.Formats.Textures.Texture;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>FB1126 (agent hp3fb) manual probes, HP_PROBE=1.</summary>
public class Hp3FbProbeTests
{
    readonly ITestOutputHelper _o;
    public Hp3FbProbeTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void ProbeParticleTextures()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        foreach (var path in (Environment.GetEnvironmentVariable("PROBE_TEX") ?? "HP3_FX.Particles.SquareStar,HP_FX.Particles.Dot_1,HP_FX.Particles.Key3,HP3_FX.Particles.Sparkle_2").Split(','))
        {
            int dot = path.IndexOf('.');
            var p = game.Packages.Get(path.Substring(0, dot));
            foreach (var e in p.Exports.Where(x => string.Equals(p.ObjectPath(p.Exports.IndexOf(x) + 1), path.Substring(dot + 1), StringComparison.OrdinalIgnoreCase)))
                _o.WriteLine($"{path}: export class {e.ClassName}");
            var ex = p.FindExport(path.Substring(dot + 1));
            _o.WriteLine($"{path}: FindExport → {ex?.ClassName}");
            if (ex == null || !UTexture.IsTextureClass(ex.ClassName)) continue;
            var t = UTexture.Read(p, ex);
            Palette pal = null;
            if (t.PaletteRef > 0) pal = Palette.Read(p, p.Exports[t.PaletteRef - 1]);
            else if (t.PaletteRef < 0 && game.Packages.Resolve(p, t.PaletteRef, out var pp, out var pe)) pal = Palette.Read(pp, pe);
            var px = t.Mips.Count > 0 ? t.Mips[0].GetData() : Array.Empty<byte>();
            var hist = px.GroupBy(b => b).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key}x{g.Count()}");
            string Col(int i) => pal == null ? "-" : $"({pal.Rgba[i * 4]},{pal.Rgba[i * 4 + 1]},{pal.Rgba[i * 4 + 2]},{pal.Rgba[i * 4 + 3]})";
            _o.WriteLine($"  fmt {t.Format} {t.USize}x{t.VSize} masked {t.Masked} palette {t.PalettePath} n {pal?.Rgba.Length / 4}; mips {t.Mips.Count} px {px.Length}; corner {(px.Length > 0 ? px[0] + " → " + Col(px[0]) : "-")}; pal0 {Col(0)}; top {string.Join(" ", hist)}");
            var props = t.Properties;
            foreach (var tg in props.Tags)
            {
                string v = tg.Type switch
                {
                    PropertyType.Int => props.GetInt(tg.Name, 0, tg.ArrayIndex).ToString(),
                    PropertyType.Float => props.GetFloat(tg.Name, 0, tg.ArrayIndex).ToString("0.###"),
                    PropertyType.Bool => tg.BoolValue.ToString(),
                    PropertyType.Byte => props.GetByte(tg.Name, 0, tg.ArrayIndex).ToString(),
                    PropertyType.Name => props.GetName(tg.Name, null, tg.ArrayIndex),
                    PropertyType.Object => p.ObjectPath(props.GetObject(tg.Name, tg.ArrayIndex)),
                    _ => BitConverter.ToString(props.GetRaw(tg.Name, tg.ArrayIndex) ?? Array.Empty<byte>()),
                };
                _o.WriteLine($"    {tg.Name}[{tg.ArrayIndex}] = {v}");
            }
        }
    }
}
