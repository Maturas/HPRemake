using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using Unreal.Formats.Script.Bytecode;

namespace HP.Convert.Commands
{
    /// <summary>
    /// Script area: walks every script object of the System packages (walk_report.txt), dumps the embedded
    /// source (src\&lt;Package&gt;\&lt;Class&gt;.uc), the class tree, class defaults (defaults\&lt;Package&gt;\&lt;Class&gt;.txt +
    /// all_defaults.json), gestures.json and per-class disassembly (disasm\&lt;Package&gt;\&lt;Class&gt;.txt).
    /// </summary>
    public sealed class ScriptCommand : ICommand
    {
        public string Name => "script";
        public string Description => "script objects + bytecode walk, source, class tree, defaults, gestures, disassembly";
        public int Order => 10;

        static readonly string[] Kinds = { "Class", "State", "Function", "Struct", "Const", "Enum" };

        public int Run(ConvertContext ctx)
        {
            string outDir = ctx.Dir("script");
            var game = ctx.Game;
            int failures = 0;
            bool Want(string s) => ctx.Only == null || s.IndexOf(ctx.Only, StringComparison.OrdinalIgnoreCase) >= 0;

            var scriptPkgs = ClassRegistry.SystemScriptPackages(game);
            failures += Walk(ctx, outDir, scriptPkgs, Want);
            failures += DumpSource(ctx, outDir, Want);

            var reg = ClassRegistry.Load(game);
            foreach (var w in reg.Warnings) ctx.Log("registry warning: " + w);
            WriteClassTree(ctx, outDir, reg);
            failures += WriteDefaults(ctx, outDir, reg, Want);
            failures += WriteGestures(ctx, outDir, reg);
            failures += WriteDisassembly(ctx, outDir, reg, Want);
            return failures;
        }

        // ---------------------------------------------------------------------------------------------
        static int Walk(ConvertContext ctx, string outDir, List<string> pkgNames, Func<string, bool> want)
        {
            var ok = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var bad = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var fails = new List<string>();
            var hist = new int[256];
            var sizes = new List<string>();
            var natives = new List<string>();
            int total = 0;
            foreach (var name in pkgNames)
            {
                if (!want(name)) continue;
                var pkg = ctx.Game.Packages.Get(name);
                var table = TokenTable.ForVersion(pkg.Version);
                long mem = 0, disk = 0;
                foreach (var e in pkg.Exports)
                {
                    if (!ScriptObjectReader.IsScriptField(e.ClassName)) continue;
                    try
                    {
                        var f = ScriptObjectReader.Read(pkg, e, table, hist);
                        ok[e.ClassName] = ok.GetValueOrDefault(e.ClassName) + 1;
                        total++;
                        if (f is UStruct s) { mem += s.ScriptSize; disk += s.ScriptDiskSize; }
                        if (f is UFunction fn && fn.NativeIndex != 0)
                            natives.Add($"  {name,-12} {fn.NativeIndex,5} {e.Path}");
                    }
                    catch (Exception ex)
                    {
                        bad[e.ClassName] = bad.GetValueOrDefault(e.ClassName) + 1;
                        fails.Add($"FAIL {name} {e.Path} {e.ClassName}: {ex.Message}");
                    }
                }
                sizes.Add($"  {name,-16} v{pkg.Version} {table.Name,-56} {mem,8} {disk,8}");
            }
            using (var w = new StreamWriter(Path.Combine(outDir, "walk_report.txt")))
            {
                w.WriteLine($"script fields parsed OK: {total} — " + string.Join(", ", ok.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}")));
                w.WriteLine("failed: " + fails.Count + (bad.Count > 0 ? " — " + string.Join(", ", bad.Select(k => $"{k.Key}={k.Value}")) : ""));
                w.WriteLine("Every field ends exactly at its export end; every script walks to exactly its ScriptSize.");
                foreach (var f in fails.Take(500)) w.WriteLine(f);
                w.WriteLine();
                w.WriteLine("bytecode token histogram (opcode: count; natives by first byte; list-ending 0x16 not counted):");
                for (int i = 0; i < 256; i++) if (hist[i] > 0) w.WriteLine($"  0x{i:x2}: {hist[i]}");
                w.WriteLine();
                w.WriteLine("script size per package (version, token table, in-memory / on-disk bytes):");
                foreach (var s in sizes) w.WriteLine(s);
                w.WriteLine();
                w.WriteLine("functions with iNative != 0 (package, index, function):");
                foreach (var n in natives) w.WriteLine(n);
            }
            ctx.Log($"walk: {pkgNames.Count} packages, {total} script fields OK ({string.Join(", ", Kinds.Select(k => $"{k}={ok.GetValueOrDefault(k)}"))}, properties={ok.Where(k => k.Key.EndsWith("Property")).Sum(k => k.Value)}), {fails.Count} failures");
            foreach (var f in fails.Take(10)) ctx.Log(f);
            return fails.Count;
        }

        // ---------------------------------------------------------------------------------------------
        static int DumpSource(ConvertContext ctx, string outDir, Func<string, bool> want)
        {
            var game = ctx.Game;
            string srcDir = Path.Combine(outDir, "src");
            var files = new List<string>();
            foreach (var folder in new[] { "System", "Maps", "Textures" })
            {
                string dir = PackageSet.FindDirIgnoreCase(game.Root, folder);
                if (dir == null) continue;
                foreach (var f in game.Packages.AllPackageFiles)
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    bool kind = folder == "System" ? ext == ".u" : folder == "Maps" ? ext == ".unr" : ext == ".utx";
                    if (kind && string.Equals(Path.GetDirectoryName(f), dir, StringComparison.OrdinalIgnoreCase)) files.Add(f);
                }
            }
            files.Sort(StringComparer.Ordinal);
            int nPkg = 0, nClasses = 0, nTexts = 0, fails = 0;
            var noText = new List<string>();
            var summary = new List<string>();
            foreach (var file in files)
            {
                string pname = Package.PackageNameFromFile(file);
                if (!want(pname)) continue;
                Package pkg;
                try
                {
                    // Load directly: Textures\Editor.utx shares its package name with System\Editor.u.
                    pkg = file.EndsWith(".u", StringComparison.OrdinalIgnoreCase) ? game.Packages.Get(pname) : Package.Load(file);
                }
                catch (Exception ex) { ctx.Fail(file, ex); fails++; continue; }
                var classes = pkg.Exports.Where(e => e.ClassName == "Class").ToList();
                if (classes.Count == 0) continue;
                nPkg++;
                string dirName = file.EndsWith(".utx", StringComparison.OrdinalIgnoreCase) ? pname + "_utx" : pname;
                string pdir = Path.Combine(srcDir, dirName);
                Directory.CreateDirectory(pdir);
                var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                List<ScriptTextEntry> texts;
                try { texts = ScriptSource.ReadAll(pkg); }
                catch (Exception ex) { ctx.Fail(file, ex); fails++; continue; }
                foreach (var t in texts)
                {
                    if (t.IsStripped) continue; // HP2: stripped 12-byte buffers
                    owners.Add(t.Owner);
                    string fn = t.IsClassSource ? t.Owner + ".uc" : t.Owner + "." + t.BufferName + ".txt";
                    File.WriteAllText(Path.Combine(pdir, fn), t.Text, new UTF8Encoding(false));
                }
                var missing = classes.Where(c => !owners.Contains(c.Name)).Select(c => c.Name).ToList();
                noText.AddRange(missing.Select(m => pname + "." + m));
                nClasses += classes.Count;
                nTexts += owners.Count;
                summary.Add($"{Path.GetRelativePath(game.Root, file),-28} classes={classes.Count,4} texts={owners.Count,4} no_text={missing.Count} {string.Join(" ", missing.Take(20))}");
            }
            summary.Add("");
            summary.Add($"TOTAL package files with classes={nPkg} classes={nClasses} script texts={nTexts} classes without text={noText.Count}");
            File.WriteAllLines(Path.Combine(outDir, "srcdump_summary.txt"), summary);
            ctx.Log($"source: {nPkg} package files with classes, {nClasses} classes, {nTexts} script texts, {noText.Count} classes without text");
            return fails;
        }

        // ---------------------------------------------------------------------------------------------
        static void WriteClassTree(ConvertContext ctx, string outDir, ClassRegistry reg)
        {
            var stock = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "Core", "Engine", "Editor", "Fire", "IpDrv", "IpServer", "UWeb", "UWindow", "UBrowser", "UnrealShare" };
            var counts = new Dictionary<ScriptClass, (int st, int fn)>();
            foreach (var c in reg.Classes) counts[c] = (0, 0);
            foreach (var pkg in reg.ScriptPackages)
                foreach (var e in pkg.Exports)
                {
                    if (e.ClassName != "State" && e.ClassName != "Function") continue;
                    if (e.Outer <= 0) continue;
                    var outer = pkg.Exports[e.Outer - 1];
                    var clsExp = outer.ClassName == "Class" ? outer : outer.Outer > 0 ? pkg.Exports[outer.Outer - 1] : outer;
                    var c = reg.ClassOf(clsExp);
                    if (c == null) continue;
                    var (st, fn) = counts[c];
                    counts[c] = e.ClassName == "State" ? (st + 1, fn) : (st, fn + 1);
                }
            // One node per class name (first package wins, as tools/hp1/srcdump.py).
            var byName = new Dictionary<string, ScriptClass>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in reg.Classes) if (!byName.ContainsKey(c.Name)) byName[c.Name] = c;
            var children = new Dictionary<string, List<ScriptClass>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in byName.Values)
            {
                string sup = c.Super?.Name ?? c.SuperName;
                if (!children.TryGetValue(sup, out var l)) children[sup] = l = new List<ScriptClass>();
                l.Add(c);
            }
            var lines = new List<string> { "Class tree of all System\\*.u packages. st/fn = states / functions (incl. state functions). '*' = class in a non-Epic (KnowWonder) package." };
            void Walk(ScriptClass c, int depth)
            {
                var (st, fn) = counts[c];
                lines.Add($"{new string(' ', depth * 2)}{c.Name} [{c.Package.Name}] st={st} fn={fn}{(stock.Contains(c.Package.Name) ? "" : "  *")}");
                if (children.TryGetValue(c.Name, out var ch))
                    foreach (var x in ch.OrderBy(x => x.Name.ToLowerInvariant(), StringComparer.Ordinal)) Walk(x, depth + 1); // Python str.lower order
            }
            foreach (var root in byName.Values.Where(c => !byName.ContainsKey(c.Super?.Name ?? c.SuperName)).OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                lines.Add($"(super {(root.SuperName == "" ? "-" : root.SuperName)})");
                Walk(root, 1);
            }
            File.WriteAllLines(Path.Combine(outDir, "class_tree.txt"), lines);
            ctx.Log($"class tree: {byName.Count} class names ({reg.Classes.Count} class exports)");
        }

        // ---------------------------------------------------------------------------------------------
        static int WriteDefaults(ConvertContext ctx, string outDir, ClassRegistry reg, Func<string, bool> want)
        {
            string ddir = Path.Combine(outDir, "defaults");
            Directory.CreateDirectory(ddir);
            int tags = 0, errors = 0, uniqueTags = 0, uniqueErrors = 0, written = 0;
            var errLines = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var json = new StringBuilder("{\n");
            bool first = true;
            foreach (var c in reg.Classes)
            {
                ClassDefaults d;
                try { d = reg.GetDefaults(c); }
                catch (Exception ex) { errLines.Add($"{c.FullName}: {ex.Message}"); errors++; continue; }
                bool unique = seen.Add(c.Name);
                foreach (var p in d.Own.Items)
                {
                    tags++;
                    if (unique) uniqueTags++;
                    if (p.Error != null)
                    {
                        errors++;
                        if (unique) uniqueErrors++;
                        errLines.Add($"{c.FullName}.{p.Key}: {p.Error}");
                    }
                }
                if (!want(c.FullName)) continue;
                written++;
                string pdir = Path.Combine(ddir, c.Package.Name);
                Directory.CreateDirectory(pdir);
                var sb = new StringBuilder();
                sb.Append("// ").Append(c.FullName).Append("   chain: ")
                  .AppendLine(string.Join(" <- ", c.Chain().Select(x => $"{x.Name}[{x.Package.Name}]")));
                sb.AppendLine($"// defaults offset in {c.Package.Name}: 0x{c.Object.DefaultsOffset:X}");
                sb.AppendLine("// ---- own (delta vs. superclass) defaults");
                foreach (var p in d.Own.Items) sb.AppendLine(p.ToString());
                sb.AppendLine("// ---- effective defaults (merged down the class chain; '<- Class' = where set)");
                foreach (var e in d.Effective) sb.AppendLine(e.ToString());
                File.WriteAllText(Path.Combine(pdir, c.Name + ".txt"), sb.ToString(), new UTF8Encoding(false));

                if (!first) json.Append(",\n");
                first = false;
                PropertyValue.JsonString(json, c.FullName);
                json.Append(":{\"package\":");
                PropertyValue.JsonString(json, c.Package.Name);
                json.Append(",\"class\":");
                PropertyValue.JsonString(json, c.Name);
                json.Append(",\"super\":");
                PropertyValue.JsonString(json, c.Super?.FullName ?? c.SuperName);
                json.Append(",\"own\":{");
                AppendProps(json, d.Own.Items.Select(p => (p.Key, p.Value)));
                json.Append("},\"effective\":{");
                AppendProps(json, d.Effective.Select(e => (e.Key, e.Value)));
                json.Append("},\"source\":{");
                bool f2 = true;
                foreach (var e in d.Effective)
                {
                    if (!f2) json.Append(',');
                    f2 = false;
                    PropertyValue.JsonString(json, e.Key);
                    json.Append(':');
                    PropertyValue.JsonString(json, e.SetBy.Name);
                }
                json.Append("}}");
            }
            json.Append("\n}\n");
            File.WriteAllText(Path.Combine(ddir, "all_defaults.json"), json.ToString(), new UTF8Encoding(false));
            var report = new List<string>
            {
                $"class exports {reg.Classes.Count}, unique class names {seen.Count}",
                $"default property tags decoded: {tags} (unique-name classes: {uniqueTags}), with errors: {errors} (unique-name classes: {uniqueErrors})",
            };
            report.AddRange(errLines);
            File.WriteAllLines(Path.Combine(ddir, "decode_report.txt"), report);
            ctx.Log($"defaults: {seen.Count} unique classes ({reg.Classes.Count} exports), {uniqueTags} tags ({tags} over all exports), {uniqueErrors} errors ({errors} over all); {written} files written");
            foreach (var e in errLines.Take(10)) ctx.Log("  " + e);
            return errors;
        }

        static void AppendProps(StringBuilder json, IEnumerable<(string key, PropertyValue v)> items)
        {
            bool first = true;
            foreach (var (key, v) in items)
            {
                if (!first) json.Append(',');
                first = false;
                PropertyValue.JsonString(json, key);
                json.Append(':');
                v.WriteJson(json);
            }
        }

        // ---------------------------------------------------------------------------------------------
        static int WriteGestures(ConvertContext ctx, string outDir, ClassRegistry reg)
        {
            List<Gesture> gestures;
            try { gestures = Gesture.LoadAll(reg); }
            catch (Exception ex) { ctx.Fail("gestures", ex); return 1; }
            var sb = new StringBuilder("{\n");
            for (int i = 0; i < gestures.Count; i++)
            {
                var g = gestures[i];
                if (i > 0) sb.Append(",\n");
                PropertyValue.JsonString(sb, g.Path);
                sb.Append(":{\"Points\":[");
                sb.Append(string.Join(",", g.Points.Select(p => $"[{F(p.X)},{F(p.Y)},{F(p.Z)}]")));
                sb.Append("],\"Segments\":[").Append(string.Join(",", g.Segments)).Append("],\"properties\":{");
                AppendProps(sb, g.Properties.Items.Select(p => (p.Key, p.Value)));
                sb.Append("}}");
            }
            sb.Append("\n}\n");
            File.WriteAllText(Path.Combine(outDir, "gestures.json"), sb.ToString(), new UTF8Encoding(false));
            ctx.Log($"gestures: {gestures.Count} ({string.Join(", ", gestures.Select(g => $"{g.Path} {g.Points.Count} pts"))})");
            return 0;
        }

        static string F(float f) => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        // ---------------------------------------------------------------------------------------------
        static int WriteDisassembly(ConvertContext ctx, string outDir, ClassRegistry reg, Func<string, bool> want)
        {
            string ddir = Path.Combine(outDir, "disasm");
            var dis = new Disassembler(reg);
            int nFiles = 0, nBodies = 0, fails = 0;
            foreach (var pkg in reg.ScriptPackages)
            {
                if (!want(pkg.Name)) continue;
                var perClass = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in pkg.Exports)
                {
                    if (e.ClassName != "Function" && e.ClassName != "State" && e.ClassName != "Class") continue;
                    UStruct s;
                    try { s = (UStruct)reg.Field(pkg, e); }
                    catch (Exception ex) { ctx.Fail(pkg.Name + "." + e.Path, ex); fails++; continue; }
                    if (s.ScriptSize == 0) continue;
                    string cls = e.Path.Split('.')[0];
                    if (!perClass.TryGetValue(cls, out var sb)) perClass[cls] = sb = new StringBuilder();
                    string head = e.ClassName == "Function" && s is UFunction fn
                        ? $"function {e.Path}  [{FunctionFlagBits.Describe(fn.FunctionFlags)}]"
                        : $"{e.ClassName.ToLowerInvariant()} {e.Path}";
                    sb.AppendLine($"// {head}  size {s.ScriptSize} (disk {s.ScriptDiskSize} @0x{s.ScriptDiskOffset:X})");
                    try { foreach (var l in dis.Listing(s)) sb.AppendLine(l); }
                    catch (Exception ex) { sb.AppendLine("// disassembly failed: " + ex.Message); fails++; }
                    sb.AppendLine();
                    nBodies++;
                }
                if (perClass.Count == 0) continue;
                string pdir = Path.Combine(ddir, pkg.Name);
                Directory.CreateDirectory(pdir);
                foreach (var kv in perClass)
                {
                    File.WriteAllText(Path.Combine(pdir, kv.Key + ".txt"), kv.Value.ToString(), new UTF8Encoding(false));
                    nFiles++;
                }
            }
            ctx.Log($"disassembly: {nBodies} scripts in {nFiles} class files");
            return fails;
        }
    }
}
