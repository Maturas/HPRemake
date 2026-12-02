using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Unreal.Formats.Core;
using Unreal.Formats.Textures;

namespace HP.Convert.Commands
{
    /// <summary>
    /// Every Texture-class export of every package file → textures\&lt;PackageDir&gt;\&lt;Group.Name&gt;.png (mip 0, RGBA),
    /// + .dxt1.png for CompMips, procedurals → .palette.png strip + .procedural.json; every Font →
    /// fonts\&lt;PackageDir&gt;\&lt;Font&gt;\page_N.png + glyphs.json; textures_manifest.csv, fonts_manifest.csv.
    /// Folder names follow tools/hp1/assetlib.py out_dir_name (Editor_u / Editor_utx, MenuArt_eng_utx) so the
    /// outputs line up with the Python reference in work\hp1\textures\.
    /// </summary>
    public sealed class TexturesCommand : ICommand
    {
        public string Name => "textures";
        public string Description => "Texture/Palette/Font → PNG (+CompMips, procedural palettes, font pages + glyph JSON), manifests";
        public int Order => 20;

        sealed class Row
        {
            public string File, Path, Class, Format = "", Palette = "", PalettePackage = "", Png = "", Result = "", Extra = "";
            public int USize, VSize, Mips, CompMips, NativeTail;
            public bool Masked;
        }

        sealed class Job
        {
            public Texture Tex;
            public Palette Pal;
            public string OutBase;
            public Row Row;
        }

        public int Run(ConvertContext ctx)
        {
            var set = ctx.Game.Packages;
            string texDir = ctx.Dir("textures");
            string fontDir = ctx.Dir("fonts");
            var files = set.AllPackageFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var stemCount = files.GroupBy(f => System.IO.Path.GetFileNameWithoutExtension(f).ToLowerInvariant())
                .ToDictionary(g => g.Key, g => g.Count());

            var rows = new List<Row>();
            var fontRows = new List<string>();
            var byFormat = new SortedDictionary<string, int>();
            var byClass = new SortedDictionary<string, int>();
            var byResult = new SortedDictionary<string, int>();
            int failures = 0, masked = 0, compDecoded = 0, procedural = 0, bitmapFonts = 0, ttfFonts = 0, fontFail = 0, pkgsWith = 0;
            string only = ctx.Only;

            foreach (var file in files)
            {
                string pkgName = Package.PackageNameFromFile(file);
                Package pkg;
                bool fromSet = string.Equals(set.FileOf(pkgName), file, StringComparison.OrdinalIgnoreCase);
                try { pkg = fromSet ? set.Get(pkgName) : Package.Load(file, pkgName); }
                catch (Exception ex) { ctx.Fail(file, ex); failures++; continue; }

                bool pkgMatches = only == null || pkgName.IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0;
                var texExports = pkg.Exports.Where(e => e.SerialSize > 0 && Texture.IsTextureClass(e.ClassName) &&
                    (pkgMatches || e.Path.IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                var fontExports = pkg.Exports.Where(e => e.SerialSize > 0 && e.ClassName == "Font" &&
                    (pkgMatches || e.Path.IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                if (texExports.Count == 0 && fontExports.Count == 0)
                {
                    if (fromSet) set.Unload(pkgName);
                    continue;
                }
                string dirName = OutDirName(file, stemCount);
                string fileName = System.IO.Path.GetFileName(file);

                // Phase 1 (sequential: PackageSet is not thread-safe): parse + resolve palettes.
                var jobs = new List<Job>();
                var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                if (texExports.Count > 0)
                {
                    pkgsWith++;
                    Directory.CreateDirectory(System.IO.Path.Combine(texDir, dirName));
                }
                foreach (var e in texExports)
                {
                    var row = new Row { File = fileName, Path = e.Path, Class = e.ClassName };
                    rows.Add(row);
                    Inc(byClass, e.ClassName);
                    try
                    {
                        var t = Texture.Read(pkg, e);
                        row.Format = t.Format.ToString();
                        row.USize = t.USize;
                        row.VSize = t.VSize;
                        row.Mips = t.Mips.Count;
                        row.CompMips = t.CompMips.Count;
                        row.Masked = t.Masked;
                        row.NativeTail = t.NativeTail;
                        Inc(byFormat, t.Format.ToString());
                        if (t.Masked) masked++;
                        var extra = new List<string>();
                        if (t.HasComp) extra.Add($"CompMips={t.CompMips.Count}x{t.CompFormat}");
                        if (t.Procedural != null)
                        {
                            if (t.Procedural.SourceTexturePath != null) extra.Add("SourceTexture=" + t.Procedural.SourceTexturePath);
                            if (t.Procedural.GlassTexturePath != null) extra.Add("GlassTexture=" + t.Procedural.GlassTexturePath);
                            if (t.Procedural.Sparks != null) extra.Add("Sparks=" + t.Procedural.Sparks.Length);
                            if (t.Procedural.Drops != null && t.Procedural.Drops.Count > 0) extra.Add("Drops=" + t.Procedural.Drops.Count);
                        }
                        row.Extra = string.Join("; ", extra);

                        Palette pal = null;
                        if (t.PaletteRef != 0)
                        {
                            pal = t.LoadPalette(set, out var palPkg);
                            row.PalettePackage = palPkg?.Name ?? "";
                            row.Palette = pal != null ? pal.Path : t.PalettePath + " (UNRESOLVED)";
                        }
                        string safe = SafeName(e.Path);
                        if (used.TryGetValue(safe, out int k)) { used[safe] = k + 1; safe = $"{safe}__{k + 1}"; }
                        else used[safe] = 0;
                        jobs.Add(new Job { Tex = t, Pal = pal, Row = row, OutBase = System.IO.Path.Combine(texDir, dirName, safe) });
                    }
                    catch (Exception ex)
                    {
                        row.Result = "FAIL: " + ex.Message;
                        ctx.Fail($"{fileName} {e.Path}", ex);
                    }
                }

                // Phase 2 (parallel): decode + PNG encode + write.
                Parallel.ForEach(jobs, job =>
                {
                    var t = job.Tex;
                    var row = job.Row;
                    try
                    {
                        if (!t.HasPixels)
                        {
                            row.Result = t.Procedural != null ? "procedural (generated at runtime)" : "empty-mip";
                            if (job.Pal != null)
                            {
                                PngWriter.WriteRgba(job.OutBase + ".palette.png", job.Pal.Count, 16, PaletteStrip(job.Pal));
                                row.Png = Rel(ctx, job.OutBase + ".palette.png");
                            }
                            if (t.Procedural != null) File.WriteAllText(job.OutBase + ".procedural.json", ProceduralJson(t));
                            return;
                        }
                        if (t.Format == TextureFormat.P8 && job.Pal == null)
                            throw new UFormatException("palette missing: " + row.Palette);
                        var m = t.Mips[0];
                        PngWriter.WriteRgba(job.OutBase + ".png", m.USize, m.VSize, t.DecodeRgba(job.Pal));
                        row.Png = Rel(ctx, job.OutBase + ".png");
                        if (t.CompMips.Count > 0 && !t.CompMips[0].IsEmpty)
                        {
                            var c = t.CompMips[0];
                            string ext = "." + t.CompFormat.ToString().ToLowerInvariant() + ".png";
                            PngWriter.WriteRgba(job.OutBase + ext, c.USize, c.VSize, t.DecodeCompRgba());
                            System.Threading.Interlocked.Increment(ref compDecoded);
                        }
                        row.Result = "ok";
                    }
                    catch (Exception ex)
                    {
                        row.Result = "FAIL: " + ex.Message;
                        ctx.Fail($"{row.File} {row.Path}", ex);
                    }
                });

                foreach (var e in fontExports)
                {
                    try
                    {
                        var f = Font.Read(pkg, e);
                        string od = System.IO.Path.Combine(fontDir, dirName, SafeName(e.Path));
                        Directory.CreateDirectory(od);
                        var pageFiles = new List<string>();
                        for (int i = 0; i < f.Pages.Count; i++)
                        {
                            var page = f.Pages[i];
                            if (!set.Resolve(pkg, page.TextureRef, out var tp, out var te))
                                throw new UFormatException($"page {i} texture {page.TexturePath} unresolved");
                            var pt = Texture.Read(tp, te);
                            var pal = pt.LoadPalette(set);
                            string fn = System.IO.Path.Combine(od, $"page_{i}.png");
                            PngWriter.WriteRgba(fn, pt.Mips[0].USize, pt.Mips[0].VSize, pt.DecodeRgba(pal));
                            pageFiles.Add($"page_{i}.png");
                        }
                        File.WriteAllText(System.IO.Path.Combine(od, "glyphs.json"), FontJson(f, fileName, pageFiles));
                        if (f.IsTrueType) ttfFonts++;
                        else bitmapFonts++;
                        int glyphs = f.Pages.Sum(p => p.Characters.Count(c => !c.IsEmpty));
                        fontRows.Add(Csv(fileName, e.Path, pkg.Version.ToString(), f.Pages.Count.ToString(), f.CharactersPerPage.ToString(),
                            glyphs.ToString(), f.IsTrueType ? $"{f.TrueTypeName} {f.TrueTypeHeight}" : "", f.CharRemap.Count.ToString(),
                            f.NativeTail.ToString(), f.NativeTail == 0 ? "ok" : $"ok, {f.NativeTail} bytes unparsed"));
                    }
                    catch (Exception ex)
                    {
                        fontFail++;
                        ctx.Fail($"{fileName} font {e.Path}", ex);
                        fontRows.Add(Csv(fileName, e.Path, pkg.Version.ToString(), "", "", "", "", "", "", "FAIL: " + ex.Message));
                    }
                }

                if (fromSet) set.Unload(pkgName);
            }

            foreach (var r in rows)
            {
                string key = r.Result.StartsWith("FAIL", StringComparison.Ordinal) ? "FAIL" : r.Result;
                Inc(byResult, key);
                if (r.Result != "ok" && !r.Result.StartsWith("procedural", StringComparison.Ordinal)) failures++;
                if (r.Result.StartsWith("procedural", StringComparison.Ordinal)) procedural++;
            }
            failures += fontFail;

            using (var w = new StreamWriter(System.IO.Path.Combine(ctx.OutDir, "textures_manifest.csv"), false, new UTF8Encoding(false)))
            {
                w.WriteLine("package,path,class,format,usize,vsize,mips,compmips,masked,palette_package,palette,extra,native_tail,png,result");
                foreach (var r in rows)
                    w.WriteLine(Csv(r.File, r.Path, r.Class, r.Format, r.USize.ToString(), r.VSize.ToString(), r.Mips.ToString(),
                        r.CompMips.ToString(), r.Masked ? "1" : "0", r.PalettePackage, r.Palette, r.Extra, r.NativeTail.ToString(), r.Png, r.Result));
            }
            using (var w = new StreamWriter(System.IO.Path.Combine(ctx.OutDir, "fonts_manifest.csv"), false, new UTF8Encoding(false)))
            {
                w.WriteLine("package,font,version,pages,chars_per_page,nonempty_glyphs,truetype,remap_pairs,native_tail,result");
                foreach (var l in fontRows) w.WriteLine(l);
            }

            int ok = byResult.TryGetValue("ok", out var okc) ? okc : 0;
            int plain = byClass.TryGetValue("Texture", out var tc) ? tc : 0;
            int tails = rows.Count(r => r.NativeTail != 0);
            ctx.Log($"packages with textures: {pkgsWith}; texture-class exports: {rows.Count}");
            ctx.Log($"Texture exports → PNG: {ok}/{plain}; procedural: {procedural}; failures: {failures - fontFail}; exports with unparsed tail: {tails}");
            ctx.Log("classes: " + string.Join(", ", byClass.Select(kv => $"{kv.Key} {kv.Value}")));
            ctx.Log("base formats: " + string.Join(", ", byFormat.Select(kv => $"{kv.Key} {kv.Value}")));
            ctx.Log($"bMasked: {masked}; CompMips decoded: {compDecoded}");
            ctx.Log($"fonts: {bitmapFonts + ttfFonts}/{bitmapFonts + ttfFonts + fontFail} ({bitmapFonts} bitmap, {ttfFonts} TrueType-by-name)");
            ctx.Report($"textures: {ok}/{plain} Texture → PNG, {procedural} procedural, {masked} bMasked, {compDecoded} CompMips, " +
                       $"fonts {bitmapFonts}+{ttfFonts}, failures {failures}");
            return failures;
        }

        static void Inc(SortedDictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out var v) ? v + 1 : 1;

        static string Rel(ConvertContext ctx, string path) => System.IO.Path.GetRelativePath(ctx.OutDir, path);

        /// <summary>tools/hp1/assetlib.py safe_name: Windows-invalid characters → '_'.</summary>
        public static string SafeName(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) sb.Append("<>:\"/\\|?*".IndexOf(c) >= 0 ? '_' : c);
            return sb.ToString();
        }

        /// <summary>
        /// tools/hp1/assetlib.py out_dir_name: file stem; stems shared by two files get the extension (Editor_u /
        /// Editor_utx); localised variants keep it (MenuArt.eng_utx → MenuArt_eng_utx).
        /// </summary>
        public static string OutDirName(string file, Dictionary<string, int> stemCount)
        {
            string b = System.IO.Path.GetFileName(file);
            string ext = System.IO.Path.GetExtension(b);
            string stem = System.IO.Path.GetFileNameWithoutExtension(b);
            switch (ext.ToLowerInvariant())
            {
                case ".utx": case ".uax": case ".umx": case ".u": case ".unr": case ".usx": case ".ukx":
                    return stemCount.TryGetValue(stem.ToLowerInvariant(), out int n) && n > 1 ? $"{stem}_{ext.Substring(1)}" : stem;
                default:
                    return b.Replace('.', '_');
            }
        }

        /// <summary>Palette as a Count x 16 strip (alpha forced to 255), like tools/hp1/tex2png.py.</summary>
        static byte[] PaletteStrip(Palette p)
        {
            var px = new byte[p.Count * 16 * 4];
            for (int y = 0; y < 16; y++)
            for (int i = 0; i < p.Count; i++)
            {
                int o = (y * p.Count + i) * 4;
                px[o] = p.Rgba[i * 4];
                px[o + 1] = p.Rgba[i * 4 + 1];
                px[o + 2] = p.Rgba[i * 4 + 2];
                px[o + 3] = 255;
            }
            return px;
        }

        static string ProceduralJson(Texture t)
        {
            var pt = t.Procedural;
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteString("package", t.Package.Name);
                w.WriteString("path", t.Path);
                w.WriteString("class", t.ClassName);
                w.WriteString("kind", pt.Kind.ToString());
                w.WriteNumber("usize", t.USize);
                w.WriteNumber("vsize", t.VSize);
                w.WriteString("palette", t.PalettePath);
                w.WriteString("source_texture", pt.SourceTexturePath);
                w.WriteString("glass_texture", pt.GlassTexturePath);
                w.WriteStartObject("parameters");
                foreach (var p in pt.Parameters)
                {
                    switch (p.Value)
                    {
                        case bool b: w.WriteBoolean(p.Key, b); break;
                        case int i when p.Type != PropertyType.Object && p.Type != PropertyType.Class: w.WriteNumber(p.Key, i); break;
                        case float f: w.WriteNumber(p.Key, f); break;
                        case byte[] raw: w.WriteString(p.Key, System.Convert.ToHexString(raw)); break;
                        default: w.WriteString(p.Key, p.ObjectPath ?? System.Convert.ToString(p.Value, CultureInfo.InvariantCulture)); break;
                    }
                }
                w.WriteEndObject();
                if (pt.Sparks != null)
                {
                    w.WriteStartArray("sparks");
                    foreach (var s in pt.Sparks)
                    {
                        w.WriteStartArray();
                        foreach (var b in new[] { s.Type, s.Heat, s.X, s.Y, s.ByteA, s.ByteB, s.ByteC, s.ByteD }) w.WriteNumberValue(b);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                }
                if (pt.Drops != null)
                {
                    w.WriteStartArray("drops");
                    foreach (var kv in pt.Drops)
                    {
                        var d = kv.Value;
                        w.WriteStartArray();
                        w.WriteNumberValue(kv.Key);
                        foreach (var b in new[] { d.Type, d.Depth, d.X, d.Y, d.ByteA, d.ByteB, d.ByteC, d.ByteD }) w.WriteNumberValue(b);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        static string FontJson(Font f, string fileName, List<string> pageFiles)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteString("package", fileName);
                w.WriteString("font", f.Path);
                w.WriteNumber("version", f.Package.Version);
                w.WriteNumber("characters_per_page", f.CharactersPerPage);
                w.WriteBoolean("is_remapped", f.IsRemapped);
                w.WriteStartArray("char_remap");
                foreach (var kv in f.CharRemap)
                {
                    w.WriteStartArray();
                    w.WriteNumberValue(kv.Key);
                    w.WriteNumberValue(kv.Value);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                if (f.IsTrueType)
                {
                    w.WriteString("truetype_name", f.TrueTypeName);
                    w.WriteNumber("truetype_height", f.TrueTypeHeight);
                }
                w.WriteStartArray("pages");
                for (int i = 0; i < f.Pages.Count; i++)
                {
                    var p = f.Pages[i];
                    w.WriteStartObject();
                    w.WriteString("texture", p.TexturePath);
                    w.WriteString("png", i < pageFiles.Count ? pageFiles[i] : null);
                    w.WriteStartArray("glyphs");
                    for (int c = 0; c < p.Characters.Length; c++)
                    {
                        var g = p.Characters[c];
                        w.WriteStartArray();
                        w.WriteNumberValue(i * f.CharactersPerPage + c); // character code
                        w.WriteNumberValue(g.StartU);
                        w.WriteNumberValue(g.StartV);
                        w.WriteNumberValue(g.USize);
                        w.WriteNumberValue(g.VSize);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        static string Csv(params string[] f) => string.Join(",", f.Select(Esc));

        static string Esc(string s)
        {
            if (s == null) return "";
            return s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
    }
}
