using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using Unreal.Formats.Script.Bytecode;
using Unreal.Formats.Script.Decompiler;

namespace HP.Decompile
{
    /// <summary>
    /// HP.Decompile (H2.0 step 1): UnrealScript decompiler CLI.
    ///   validate hp1|hp2|hp3 [--out dir]       decompile every body that has original source and compare statement by statement
    ///   decompile hp1|hp2|hp3 [--out dir] [--packages A,B]   write one .uc per class (default hp2 → work\hp2\src)
    ///   class hp1|hp2|hp3 Pkg.Class            print one decompiled class
    ///   dis hp1|hp2|hp3 Pkg.Class[.State].Func raw token listing + expression listing
    /// Output goes under work\ only (derived from game data, gitignored).
    /// </summary>
    public static class Program
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static int Main(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("usage: HP.Decompile validate|decompile|class|dis hp1|hp2|hp3 ..."); return 2; }
            string root = FindRepoRoot();
            string gameName = args[1].ToLowerInvariant();
            var game = gameName == "hp1" ? new GameData(GameId.HP1, Path.Combine(root, "HP1"))
                     : gameName == "hp3" ? new GameData(GameId.HP3, Path.Combine(root, "HP3"))
                                         : new GameData(GameId.HP2, Path.Combine(root, "work", "hp2", "install"));
            string outDir = null;
            HashSet<string> packages = null;
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "--out") outDir = args[++i];
                else if (args[i] == "--packages") packages = new HashSet<string>(args[++i].Split(','), StringComparer.OrdinalIgnoreCase);
            }
            var reg = ClassRegistry.Load(game);
            switch (args[0])
            {
                case "dis": return Dis(reg, args[2]);
                case "class":
                {
                    var cls = reg.Classes.FirstOrDefault(c => string.Equals(c.FullName, args[2], StringComparison.OrdinalIgnoreCase));
                    if (cls == null) { Console.Error.WriteLine("class not found"); return 1; }
                    var cd = new ClassDecompiler(reg);
                    Console.Write(cd.Class(cls));
                    Console.Error.WriteLine(cd.Stats);
                    return 0;
                }
                case "validate":
                    return Validate(reg, packages, outDir ?? Path.Combine(root, "work", gameName, "decompile_validation"));
                case "decompile":
                    return DecompileAll(reg, packages, outDir ?? Path.Combine(root, "work", gameName, "src"));
            }
            return 2;
        }

        static int Dis(ClassRegistry reg, string path)
        {
            foreach (var pkg in reg.ScriptPackages)
                foreach (var e in pkg.Exports)
                {
                    if (e.ClassName != "Function" && e.ClassName != "State") continue;
                    if (!string.Equals(pkg.Name + "." + e.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                    var s = (UStruct)reg.Field(pkg, e);
                    var d = new Disassembler(reg);
                    foreach (var l in d.RawListing(s)) Console.WriteLine(l);
                    Console.WriteLine("----");
                    var cls = reg.Classes.FirstOrDefault(c => c.Package == pkg && path.StartsWith(c.FullName + ".", StringComparison.OrdinalIgnoreCase));
                    var cd = new ClassDecompiler(reg);
                    Console.Write(cd.BodyText(cls, s, 0));
                    Console.Error.WriteLine(cd.Stats);
                }
            return 0;
        }

        static int Validate(ClassRegistry reg, HashSet<string> packages, string outDir)
        {
            var classes = reg.Classes.Where(c => packages == null || packages.Contains(c.Package.Name)).ToList();
            var r = DecompilerValidation.Run(reg, classes);
            Console.WriteLine("validation: " + r);
            Console.WriteLine("decompile:  " + r.Stats);
            foreach (var g in r.Bodies.GroupBy(b => b.Path.Substring(0, b.Path.IndexOf('.'))).OrderBy(g => g.Key))
            {
                int si = g.Sum(b => b.SourceItems), m = g.Sum(b => b.Matched);
                Console.WriteLine($"  {g.Key,-14} bodies {g.Count(),5}  exact {g.Count(b => b.Exact),5}  statements {m,6}/{si,6} = {(si == 0 ? 0 : (double)m / si):P2}");
            }
            Directory.CreateDirectory(outDir);
            var sb = new StringBuilder();
            sb.Append("# Decompiler validation (derived from game data; do not commit)\n").Append(r).Append('\n').Append(r.Stats).Append("\n\n");
            // Most frequent missing / extra normalised statements: what the decompiler gets wrong most often.
            sb.Append("## Top missing (source statement not produced)\n");
            foreach (var kv in r.Bodies.SelectMany(b => b.Missing).GroupBy(x => Shape(x)).OrderByDescending(g => g.Count()).Take(60))
                sb.Append(kv.Count()).Append("  ").Append(kv.Key).Append("   e.g. ").Append(kv.First()).Append('\n');
            sb.Append("\n## Top extra (decompiled statement not in source)\n");
            foreach (var kv in r.Bodies.SelectMany(b => b.Extra).GroupBy(x => Shape(x)).OrderByDescending(g => g.Count()).Take(60))
                sb.Append(kv.Count()).Append("  ").Append(kv.Key).Append("   e.g. ").Append(kv.First()).Append('\n');
            sb.Append("\n## Non-exact bodies\n");
            foreach (var b in r.Bodies.Where(b => !b.Exact).OrderByDescending(b => b.Missing.Count + b.Extra.Count))
            {
                sb.Append("### ").Append(b.Path).Append($"  {b.Matched}/{b.SourceItems} (decompiled {b.DecompiledItems}, gotos {b.Fallbacks})\n");
                foreach (var x in b.Missing) sb.Append("  - ").Append(x).Append('\n');
                foreach (var x in b.Extra) sb.Append("  + ").Append(x).Append('\n');
            }
            sb.Append("\n## Bodies without a source body\n");
            foreach (var p in r.NoSource) sb.Append(p).Append('\n');
            sb.Append("\n## Failures\n");
            foreach (var p in r.Stats.FailedPaths) sb.Append(p).Append('\n');
            File.WriteAllText(Path.Combine(outDir, "validation.md"), sb.ToString(), Utf8);
            Console.WriteLine("wrote " + Path.Combine(outDir, "validation.md"));
            return 0;
        }

        /// <summary>Statement shape for grouping: first word(s).</summary>
        static string Shape(string item)
        {
            var parts = item.Split(' ');
            return parts.Length > 1 && (parts[0] == "if" || parts[0] == "while" || parts[0] == "case" || parts[0] == "foreach" || parts[0] == "switch" || parts[0] == "until" || parts[0] == "label")
                ? parts[0] : parts.Length > 1 ? parts[0] + " " + parts[1] : parts[0];
        }

        static int DecompileAll(ClassRegistry reg, HashSet<string> packages, string outDir)
        {
            var cd = new ClassDecompiler(reg);
            int files = 0;
            var perPkg = new SortedDictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var cls in reg.Classes)
            {
                if (packages != null && !packages.Contains(cls.Package.Name)) continue;
                var before = (cd.Stats.Functions + cd.Stats.StateCodes, cd.Stats.Structured, cd.Stats.WithFallbacks, cd.Stats.Failed);
                string text;
                try { text = cd.Class(cls); }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    text = "// class decompile failed: " + ex.GetType().Name + ": " + ex.Message + "\n";
                    cd.Stats.Failed++;
                    cd.Stats.FailedPaths.Add(cls.FullName + ": " + ex.Message);
                }
                string dir = Path.Combine(outDir, cls.Package.Name);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, cls.Name + ".uc"), text, Utf8);
                files++;
                if (!perPkg.TryGetValue(cls.Package.Name, out var a)) perPkg[cls.Package.Name] = a = new int[5];
                a[0]++;
                a[1] += cd.Stats.Functions + cd.Stats.StateCodes - before.Item1;
                a[2] += cd.Stats.Structured - before.Item2;
                a[3] += cd.Stats.WithFallbacks - before.Item3;
                a[4] += cd.Stats.Failed - before.Item4;
            }
            var sb = new StringBuilder();
            sb.Append("# Decompile summary (derived from game data; do not commit)\n").Append(cd.Stats).Append("\n\n");
            sb.Append("| package | classes | bodies | structured | with goto | failed |\n|---|---:|---:|---:|---:|---:|\n");
            foreach (var kv in perPkg)
                sb.Append($"| {kv.Key} | {kv.Value[0]} | {kv.Value[1]} | {kv.Value[2]} | {kv.Value[3]} | {kv.Value[4]} |\n");
            sb.Append("\n## Bodies with goto fallbacks\n");
            foreach (var p in cd.Stats.FallbackPaths) sb.Append(p).Append('\n');
            sb.Append("\n## Failures\n");
            foreach (var p in cd.Stats.FailedPaths) sb.Append(p).Append('\n');
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "_summary.md"), sb.ToString(), Utf8);
            Console.WriteLine($"wrote {files} classes to {outDir}: {cd.Stats}");
            foreach (var kv in perPkg)
                Console.WriteLine($"  {kv.Key,-14} classes {kv.Value[0],4}  bodies {kv.Value[1],5}  structured {kv.Value[2],5}  goto {kv.Value[3],4}  failed {kv.Value[4],3}");
            return cd.Stats.Failed == 0 ? 0 : 1;
        }

        public static string FindRepoRoot()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "src", "HPRemake.sln"))) d = d.Parent;
            return d?.FullName ?? Directory.GetCurrentDirectory();
        }
    }
}
