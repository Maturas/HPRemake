using System.IO.Compression;
using System.Text.Json;
using Unreal.Formats.Core;
using Unreal.Formats.Textures;

namespace Unreal.Formats.Tests;

/// <summary>
/// Golden tests for Unreal.Formats.Textures against HP1 (docs/analysis/HP1.md §3, work\hp1\assets_summary.txt)
/// and the Python reference outputs in work\hp1\textures\ (tools/hp1/tex2png.py, fonts.py).
/// </summary>
public class TextureTests
{
    // ---------------------------------------------------------------- helpers

    /// <summary>Opens a package by file name (e.g. "MenuArt.eng_utx"); shares the PackageSet cache when it is the canonical file.</summary>
    static Package Open(GameData game, string fileName)
    {
        var file = game.Packages.AllPackageFiles.First(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase));
        string name = Package.PackageNameFromFile(file);
        return string.Equals(game.Packages.FileOf(name), file, StringComparison.OrdinalIgnoreCase)
            ? game.Packages.Get(name)
            : Package.Load(file, name);
    }

    static IEnumerable<(Package pkg, ExportEntry e)> AllExports(GameData game, Func<ExportEntry, bool> pred)
    {
        foreach (var f in game.Packages.AllPackageFiles)
        {
            var p = Package.Load(f);
            foreach (var e in p.Exports)
                if (e.SerialSize > 0 && pred(e)) yield return (p, e);
        }
    }

    /// <summary>Python manifest rows (work\hp1\textures_manifest.csv): package,path,cls,format,...,png,result.</summary>
    static List<Dictionary<string, string>> ReadCsv(string path)
    {
        var lines = File.ReadAllLines(path);
        var head = SplitCsv(lines[0]);
        var rows = new List<Dictionary<string, string>>();
        foreach (var l in lines.Skip(1))
        {
            var f = SplitCsv(l);
            var d = new Dictionary<string, string>();
            for (int i = 0; i < head.Count; i++) d[head[i]] = i < f.Count ? f[i] : "";
            rows.Add(d);
        }
        return rows;
    }

    static List<string> SplitCsv(string line)
    {
        var res = new List<string>();
        var sb = new System.Text.StringBuilder();
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') q = false;
                else sb.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString());
        return res;
    }

    /// <summary>RGBA of a Python reference texture (palette resolved through PackageSet like the converter).</summary>
    static byte[] DecodeLikeConverter(GameData game, string file, string path, out int w, out int h)
    {
        var pkg = Open(game, file);
        var e = pkg.Exports.First(x => x.Path == path && Texture.IsTextureClass(x.ClassName) && x.SerialSize > 0);
        var t = Texture.Read(pkg, e);
        w = t.Mips[0].USize;
        h = t.Mips[0].VSize;
        return t.DecodeRgba(t.LoadPalette(game.Packages));
    }

    // ---------------------------------------------------------------- golden counts

    /// <summary>HP1.md §3: 3452 Texture + 217 procedurals, all P8, 655 bMasked, 30 DXT1 CompMips, every export parsed to its last byte.</summary>
    [SkippableFact]
    public void HP1_texture_census_matches_reference()
    {
        var game = TestData.RequireHP1();
        int plain = 0, withPixels = 0, masked = 0, comp = 0, nonP8 = 0, tails = 0;
        var procedural = new Dictionary<string, int>();
        foreach (var (pkg, e) in AllExports(game, e => Texture.IsTextureClass(e.ClassName)))
        {
            var t = Texture.Read(pkg, e);
            if (t.ClassName == "Texture") plain++;
            else procedural[t.ClassName] = procedural.GetValueOrDefault(t.ClassName) + 1;
            if (t.HasPixels) withPixels++;
            else Assert.NotNull(t.Procedural);
            if (t.Masked) masked++;
            if (t.Format != TextureFormat.P8) nonP8++;
            if (t.HasComp)
            {
                comp++;
                Assert.Equal(TextureFormat.DXT1, t.CompFormat);
                Assert.Equal(t.Mips[0].USize, t.CompMips[0].USize);
            }
            if (t.NativeTail != 0) tails++;
            if (t.HasPixels) Assert.Equal(t.Mips[0].USize * t.Mips[0].VSize, t.Mips[0].DataLength);
        }
        Assert.Equal(3452, plain);
        Assert.Equal(3452, withPixels);
        Assert.Equal(175, procedural["FireTexture"]);
        Assert.Equal(25, procedural["WetTexture"]);
        Assert.Equal(16, procedural["IceTexture"]);
        Assert.Equal(1, procedural["WaveTexture"]);
        Assert.Equal(4, procedural.Count);
        Assert.Equal(655, masked);
        Assert.Equal(30, comp);
        Assert.Equal(0, nonP8);
        Assert.Equal(0, tails);
    }

    /// <summary>v61 Epic leftovers have no mip skip INT (Detail.utx paint1 @15597: 08 4080 02 ...), v>=63 do.</summary>
    [SkippableFact]
    public void HP1_v61_and_v76_mip_layouts()
    {
        var game = TestData.RequireHP1();
        var detail = Open(game, "Detail.utx");
        Assert.Equal(61, detail.Version);
        var paint1 = Texture.Read(detail, detail.FindExport("paint1", "Texture"));
        Assert.Equal(8, paint1.Mips.Count);
        Assert.All(paint1.Mips, m => Assert.Equal(-1, m.SkipOffset));
        Assert.Equal(15597 + 1 + 3, paint1.Mips[0].DataOffset); // count byte + compact size 40 80 02 = 16384 (128x128)

        var skins = Open(game, "HP_Skins.utx");
        var dumb = Texture.Read(skins, skins.FindExport("Skin.DUMB_SKIN03", "Texture"));
        // HP_Skins.utx Skin.DUMB_SKIN03 @56634: 08 | 42fd0000 = 64834 | 4080 01 = 8192 bytes.
        Assert.Equal(64834, dumb.Mips[0].SkipOffset);
        Assert.Equal(8192, dumb.Mips[0].DataLength);
        Assert.Equal(dumb.Mips[0].DataOffset + 8192, dumb.Mips[0].SkipOffset);
    }

    // ---------------------------------------------------------------- pixels vs Python reference

    /// <summary>
    /// RGBA of a stride sample (every 23rd → 151 textures, all 71 packages represented in the full run) plus named
    /// edge cases must equal the Python reference PNGs byte for byte. A one-off full run (stride 1) over all
    /// 3452 textures matched as well (see the M0 textures report).
    /// </summary>
    [SkippableFact]
    public void HP1_textures_match_python_reference_pixels()
    {
        var game = TestData.RequireHP1();
        string manifest = TestData.Work(Path.Combine("hp1", "textures_manifest.csv"));
        Skip.IfNot(File.Exists(manifest), "Python reference outputs not present");
        int stride = int.TryParse(Environment.GetEnvironmentVariable("HP_TEX_STRIDE"), out var s) ? s : 23;
        var rows = ReadCsv(manifest).Where(r => r["result"] == "ok").ToList();
        var named = new HashSet<string>
        {
            "Detail.utx|paint1",                 // v61
            "HPBase.u|Icons.HarryBarFull",       // bMasked
            "MenuArt.eng_utx|moontitle6",        // localised package
            "HarryPotter.u|Skins.skdracoTex0",   // System .u with cross-checked colours
            "UWindowFonts.utx|Tahoma10.Texture0" // font page
        };
        var sample = rows.Where((r, i) => i % stride == 0 || named.Contains(r["package"] + "|" + r["path"])).ToList();
        Assert.True(sample.Count >= 50, $"sample too small: {sample.Count}");
        var mismatches = new List<string>();
        var packages = new HashSet<string>();
        foreach (var r in sample)
        {
            var rgba = DecodeLikeConverter(game, r["package"], r["path"], out int w, out int h);
            var refPng = MiniPng.Read(TestData.Work(Path.Combine("hp1", r["png"])));
            packages.Add(r["package"]);
            if (refPng.Width != w || refPng.Height != h || !refPng.Rgba.AsSpan().SequenceEqual(rgba))
                mismatches.Add($"{r["package"]} {r["path"]}");
        }
        Assert.True(mismatches.Count == 0, "pixel mismatches: " + string.Join("; ", mismatches.Take(20)));
        Assert.True(stride > 1 || sample.Count == rows.Count);
        Assert.True(packages.Count >= (stride > 30 ? 20 : 40), $"only {packages.Count} packages sampled");
    }

    /// <summary>
    /// The 30 DXT1 CompMips. Ours expands 565 by bit replication (= round(c*255/31), D3D UNORM rule, same as
    /// tools/hp3/textures.py); tools/hp1/assetlib.py uses floor(c*255/31). So channels may differ by a small
    /// rounding amount, never more, and alpha (DXT1 punch-through) must be identical.
    /// </summary>
    [SkippableFact]
    public void HP1_dxt1_compmips_match_python_within_565_rounding()
    {
        var game = TestData.RequireHP1();
        string manifest = TestData.Work(Path.Combine("hp1", "textures_manifest.csv"));
        Skip.IfNot(File.Exists(manifest), "Python reference outputs not present");
        var rows = ReadCsv(manifest).Where(r => r["extra"].Contains("CompMips=")).ToList();
        Assert.Equal(30, rows.Count);
        int exact = 0, maxDiff = 0;
        foreach (var r in rows)
        {
            var pkg = Open(game, r["package"]);
            var t = Texture.Read(pkg, pkg.Exports.First(x => x.Path == r["path"] && x.ClassName == "Texture"));
            var ours = t.DecodeCompRgba();
            var refPng = MiniPng.Read(TestData.Work(Path.Combine("hp1", Path.ChangeExtension(r["png"], null) + ".dxt1.png")));
            Assert.Equal(t.CompMips[0].USize, refPng.Width);
            Assert.Equal(t.CompMips[0].VSize, refPng.Height);
            int d = 0;
            for (int i = 0; i < ours.Length; i++)
            {
                int diff = Math.Abs(ours[i] - refPng.Rgba[i]);
                if ((i & 3) == 3) Assert.Equal(refPng.Rgba[i], ours[i]);
                d = Math.Max(d, diff);
            }
            if (d == 0) exact++;
            maxDiff = Math.Max(maxDiff, d);
        }
        // floor vs round of c*255/31 differs by ≤1 at the endpoints; thirds of those by ≤1 as well.
        Assert.InRange(maxDiff, 0, 1);
    }

    /// <summary>Procedural palettes (no pixels) are written as strips; they must match the Python strips.</summary>
    [SkippableFact]
    public void HP1_procedural_palettes_match_python_strips()
    {
        var game = TestData.RequireHP1();
        string manifest = TestData.Work(Path.Combine("hp1", "textures_manifest.csv"));
        Skip.IfNot(File.Exists(manifest), "Python reference outputs not present");
        var rows = ReadCsv(manifest).Where(r => r["result"].StartsWith("empty-mip") && r["png"] != "").ToList();
        Assert.Equal(201, rows.Count); // 217 procedurals - 16 with genfluid palettes (package not shipped)
        foreach (var r in rows.Where((_, i) => i % 4 == 0))
        {
            var pkg = Open(game, r["package"]);
            var t = Texture.Read(pkg, pkg.Exports.First(x => x.Path == r["path"] && Texture.IsTextureClass(x.ClassName)));
            Assert.False(t.HasPixels);
            var pal = t.LoadPalette(game.Packages);
            Assert.NotNull(pal);
            var refPng = MiniPng.Read(TestData.Work(Path.Combine("hp1", r["png"])));
            Assert.Equal(pal.Count, refPng.Width);
            for (int i = 0; i < pal.Count; i++)
                for (int k = 0; k < 3; k++)
                    Assert.Equal(refPng.Rgba[i * 4 + k], pal.Rgba[i * 4 + k]);
        }
    }

    // ---------------------------------------------------------------- procedurals

    /// <summary>FireEng.utx JWFire2: one FSpark after the mips (assets_summary.txt), SparksLimit 1024 tag.</summary>
    [SkippableFact]
    public void HP1_fire_texture_sparks_and_parameters()
    {
        var game = TestData.RequireHP1();
        var pkg = Open(game, "FireEng.utx");
        var t = Texture.Read(pkg, pkg.FindExport("JWFire2", "FireTexture"));
        Assert.Equal(ProceduralKind.Fire, t.Procedural.Kind);
        Assert.False(t.HasPixels);
        Assert.Single(t.Procedural.Sparks);
        var sp = t.Procedural.Sparks[0];
        Assert.Equal(new byte[] { 26, 128, 32, 32, 16, 32, 128, 223 }, new[] { sp.Type, sp.Heat, sp.X, sp.Y, sp.ByteA, sp.ByteB, sp.ByteC, sp.ByteD });
        Assert.Equal(26, t.Procedural.GetInt("SparkType"));
        Assert.Equal(1024, t.Procedural.GetInt("SparksLimit"));
        Assert.Equal(1, t.Procedural.GetInt("NumSparks"));

        // Every FireTexture stores exactly NumSparks sparks; Wet textures expose SourceTexture + drops.
        int fires = 0, wetWithSource = 0;
        foreach (var (p, e) in AllExports(game, e => e.ClassName is "FireTexture" or "WetTexture" or "IceTexture"))
        {
            var x = Texture.Read(p, e);
            if (x.Procedural.Kind == ProceduralKind.Fire)
            {
                fires++;
                Assert.Equal(x.Procedural.GetInt("NumSparks"), x.Procedural.Sparks.Length);
            }
            else if (x.Procedural.Kind == ProceduralKind.Wet && x.Procedural.SourceTextureRef != 0) wetWithSource++;
            else if (x.Procedural.Kind == ProceduralKind.Ice) Assert.NotEqual(0, x.Procedural.GlassTextureRef);
        }
        Assert.Equal(175, fires);
        Assert.Equal(25, wetWithSource);
    }

    // ---------------------------------------------------------------- fonts

    /// <summary>HP1.md §3: 33 fonts = 21 bitmap + 12 KnowWonder TrueType-by-name; glyph tables equal fonts.py JSON.</summary>
    [SkippableFact]
    public void HP1_fonts_match_reference()
    {
        var game = TestData.RequireHP1();
        int bitmap = 0, ttf = 0, compared = 0;
        var overflowPages = new List<string>();
        var faces = new SortedSet<string>();
        foreach (var (pkg, e) in AllExports(game, e => e.ClassName == "Font"))
        {
            var f = Font.Read(pkg, e);
            Assert.Equal(0, f.NativeTail);
            Assert.Empty(f.CharRemap);
            if (f.IsTrueType)
            {
                ttf++;
                Assert.Empty(f.Pages);
                faces.Add($"{e.Name}={f.TrueTypeName} {f.TrueTypeHeight}");
                continue;
            }
            bitmap++;
            Assert.Equal(256, f.Pages.Count * f.CharactersPerPage);
            foreach (var page in f.Pages)
            {
                Assert.True(page.TextureRef > 0, "font pages are same-package exports");
                var pt = Texture.Read(pkg, pkg.Exports[page.TextureRef - 1]);
                Assert.True(pt.Masked, $"{e.Name} page {page.TexturePath} not bMasked");
                bool overflow = false;
                foreach (var c in page.Characters)
                {
                    Assert.True(c.StartU + c.USize <= pt.USize, $"{e.Name} glyph past page width");
                    Assert.True(c.StartV + c.VSize <= pt.VSize + 1, $"{e.Name} glyph more than 1 row past page height");
                    overflow |= c.StartV + c.VSize > pt.VSize;
                }
                // Data quirk: 4 MedInkFont pages are 256x16 but their glyphs are V=1..16 (one row past the page).
                if (overflow) overflowPages.Add(page.TexturePath);
            }
            // Compare the glyph table with tools/hp1/fonts.py output.
            string dir = TestData.Work(Path.Combine("hp1", "fonts", Path.GetFileNameWithoutExtension(pkg.FilePath)));
            string json = Path.Combine(dir, e.Path + ".json");
            if (File.Exists(json))
            {
                compared++;
                using var doc = JsonDocument.Parse(File.ReadAllText(json));
                var pages = doc.RootElement.GetProperty("pages");
                Assert.Equal(pages.GetArrayLength(), f.Pages.Count);
                for (int i = 0; i < f.Pages.Count; i++)
                {
                    var chars = pages[i].GetProperty("chars");
                    Assert.Equal(pages[i].GetProperty("texture").GetString(), f.Pages[i].TexturePath);
                    for (int c = 0; c < f.Pages[i].Characters.Length; c++)
                    {
                        var g = f.Pages[i].Characters[c];
                        var rg = chars[c];
                        Assert.Equal(new[] { rg[0].GetInt32(), rg[1].GetInt32(), rg[2].GetInt32(), rg[3].GetInt32() },
                            new[] { g.StartU, g.StartV, g.USize, g.VSize });
                    }
                }
            }
        }
        Assert.Equal(21, bitmap);
        Assert.Equal(12, ttf);
        Assert.Equal(21, compared);
        Assert.Equal(new[] { "MedInkFont.Texture17", "MedInkFont.Texture19", "MedInkFont.Texture21", "MedInkFont.Texture23" },
            overflowPages.OrderBy(x => x, StringComparer.Ordinal));
        Assert.Contains("AsianFontBig=Batang 18", faces);
        Assert.Contains("ThaiFontHuge=Tahoma 24", faces);
        Assert.Contains("SystemFontSmall=system 12", faces);

        var hpbase = game.Packages.Get("HPBase");
        var ink = Font.Read(hpbase, hpbase.FindExport("MedInkFont", "Font"));
        Assert.Equal(8, ink.Pages.Count);
        Assert.Equal(32, ink.CharactersPerPage);
        Assert.True(ink.TryGetGlyph('A', out int pi, out var ga));
        Assert.Equal(2, pi); // 65 / 32
        Assert.False(ga.IsEmpty);
    }

    // ---------------------------------------------------------------- PNG writer

    [Fact]
    public void Png_checksums_are_standard()
    {
        var nine = System.Text.Encoding.ASCII.GetBytes("123456789");
        Assert.Equal(0xCBF43926u, PngWriter.Crc32(nine, 0, nine.Length));
        Assert.Equal(0x11E60398u, PngWriter.Adler32(System.Text.Encoding.ASCII.GetBytes("Wikipedia")));
        var big = new byte[100_000];
        for (int i = 0; i < big.Length; i++) big[i] = 0xFF;
        // Adler-32 of 100000 x 0xFF computed modulo 65521 directly (no block shortcut).
        uint a = 1, b = 0;
        foreach (var x in big) { a = (a + x) % 65521; b = (b + a) % 65521; }
        Assert.Equal((b << 16) | a, PngWriter.Adler32(big));
    }

    [Fact]
    public void Png_rgba_and_indexed_round_trip()
    {
        var rnd = new Random(1234);
        int w = 37, h = 23;
        var rgba = new byte[w * h * 4];
        for (int i = 0; i < rgba.Length; i++) rgba[i] = (byte)(i % 7 == 0 ? rnd.Next(256) : (i / 4) % 256);
        var png = MiniPng.Decode(PngWriter.EncodeRgba(w, h, rgba));
        Assert.Equal(w, png.Width);
        Assert.Equal(rgba, png.Rgba);

        var pal = new byte[256 * 4];
        for (int i = 0; i < 256; i++) { pal[i * 4] = (byte)i; pal[i * 4 + 1] = (byte)(255 - i); pal[i * 4 + 2] = (byte)(i * 3); pal[i * 4 + 3] = 255; }
        pal[3] = 0; // masked index 0
        var idx = new byte[w * h];
        rnd.NextBytes(idx);
        var ipng = MiniPng.Decode(PngWriter.EncodeIndexed(w, h, idx, pal, true));
        Assert.Equal(TextureDecoder.DecodeP8(idx, 0, w, h, pal, masked: true), ipng.Rgba);
    }

    [Fact]
    public void Dxt1_decoder_handles_both_block_modes()
    {
        // Block 1: c0 = 0xF800 (red) > c1 = 0x001F (blue): 4-colour mode, indices 0,1,2,3 in the first row.
        // Block 2: c0 = 0x001F < c1 = 0xF800: 3-colour mode, index 3 = transparent black.
        var data = new byte[]
        {
            0x00, 0xF8, 0x1F, 0x00, 0xE4, 0x00, 0x00, 0x00,
            0x1F, 0x00, 0x00, 0xF8, 0xE4, 0x00, 0x00, 0x00,
        };
        var px = TextureDecoder.DecodeDxt(data, 0, data.Length, 8, 4, 1);
        byte[] P(int x, int y) => px.Skip((y * 8 + x) * 4).Take(4).ToArray();
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, P(0, 0));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, P(1, 0));
        Assert.Equal(new byte[] { 170, 0, 85, 255 }, P(2, 0));
        Assert.Equal(new byte[] { 85, 0, 170, 255 }, P(3, 0));
        Assert.Equal(new byte[] { 127, 0, 127, 255 }, P(6, 0));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, P(7, 0));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, P(4, 1)); // index 0 = c0 = blue
    }
}

/// <summary>Minimal PNG reader for the test oracles (8-bit gray/RGB/RGBA/indexed, non-interlaced, all 5 filters).</summary>
static class MiniPng
{
    public sealed class Image { public int Width, Height; public byte[] Rgba = Array.Empty<byte>(); }

    public static Image Read(string path) => Decode(File.ReadAllBytes(path));

    public static Image Decode(byte[] b)
    {
        int p = 8;
        int w = 0, h = 0, depth = 0, ct = 0;
        byte[]? plte = null, trns = null;
        var idat = new MemoryStream();
        while (p < b.Length)
        {
            int len = (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];
            string type = System.Text.Encoding.ASCII.GetString(b, p + 4, 4);
            int d = p + 8;
            switch (type)
            {
                case "IHDR":
                    w = (b[d] << 24) | (b[d + 1] << 16) | (b[d + 2] << 8) | b[d + 3];
                    h = (b[d + 4] << 24) | (b[d + 5] << 16) | (b[d + 6] << 8) | b[d + 7];
                    depth = b[d + 8];
                    ct = b[d + 9];
                    if (b[d + 12] != 0) throw new NotSupportedException("interlaced");
                    break;
                case "PLTE": plte = b[d..(d + len)]; break;
                case "tRNS": trns = b[d..(d + len)]; break;
                case "IDAT": idat.Write(b, d, len); break;
            }
            p += 12 + len;
            if (type == "IEND") break;
        }
        if (depth != 8) throw new NotSupportedException($"bit depth {depth}");
        int bpp = ct switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException($"colour type {ct}") };
        var z = idat.ToArray();
        var raw = new MemoryStream();
        using (var ds = new DeflateStream(new MemoryStream(z, 2, z.Length - 2), CompressionMode.Decompress)) ds.CopyTo(raw);
        var f = raw.ToArray();
        int stride = w * bpp;
        var px = new byte[stride * h];
        for (int y = 0; y < h; y++)
        {
            int ft = f[y * (stride + 1)];
            int src = y * (stride + 1) + 1, row = y * stride, prev = row - stride;
            for (int x = 0; x < stride; x++)
            {
                int a = x >= bpp ? px[row + x - bpp] : 0;
                int up = y > 0 ? px[prev + x] : 0;
                int c = x >= bpp && y > 0 ? px[prev + x - bpp] : 0;
                int v = f[src + x];
                int pr = ft switch
                {
                    0 => 0, 1 => a, 2 => up, 3 => (a + up) >> 1,
                    4 => Paeth(a, up, c),
                    _ => throw new InvalidDataException($"filter {ft}"),
                };
                px[row + x] = (byte)(v + pr);
            }
        }
        var rgba = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            int o = i * 4;
            switch (ct)
            {
                case 0: rgba[o] = rgba[o + 1] = rgba[o + 2] = px[i]; rgba[o + 3] = 255; break;
                case 4: rgba[o] = rgba[o + 1] = rgba[o + 2] = px[i * 2]; rgba[o + 3] = px[i * 2 + 1]; break;
                case 2: rgba[o] = px[i * 3]; rgba[o + 1] = px[i * 3 + 1]; rgba[o + 2] = px[i * 3 + 2]; rgba[o + 3] = 255; break;
                case 6: Buffer.BlockCopy(px, o, rgba, o, 4); break;
                case 3:
                    int k = px[i];
                    rgba[o] = plte![k * 3]; rgba[o + 1] = plte[k * 3 + 1]; rgba[o + 2] = plte[k * 3 + 2];
                    rgba[o + 3] = trns != null && k < trns.Length ? trns[k] : (byte)255;
                    break;
            }
        }
        return new Image { Width = w, Height = h, Rgba = rgba };
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
