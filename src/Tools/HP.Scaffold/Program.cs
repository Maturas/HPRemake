using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Scaffold
{
    /// <summary>
    /// HP.Scaffold: generates src/Lib/HP.Game.HP1/Generated/** from the original HP1 packages (docs/specs/scaffold.md).
    ///   dotnet run --project src/Tools/HP.Scaffold [-- --game hp1|hp2] [--hp1 dir] [--hp2 dir] [--out dir] [--ported dir] [--check]
    /// --game hp2 generates src/Lib/HP.Game.HP2/Generated/** from work\hp2\install (H2.0).
    /// --game hp3 generates src/Lib/HP.Game.HP3/Generated/** from HP3\ (H3.0).
    /// --check: compare with the files on disk, write nothing, exit 1 on any difference.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            string root = FindRepoRoot();
            string hp1 = Path.Combine(root, "HP1");
            string hp2 = Path.Combine(root, "work", "hp2", "install");
            string hp3 = Path.Combine(root, "HP3");
            string data = null, outDir = null, ported = null;
            var gameId = GameId.HP1;
            bool check = false;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--game":
                        string g = args[++i].ToLowerInvariant();
                        if (g == "hp2") gameId = GameId.HP2;
                        else if (g == "hp3") gameId = GameId.HP3;
                        else if (g != "hp1") { Console.Error.WriteLine("--game hp1|hp2|hp3"); return 2; }
                        break;
                    case "--hp1": hp1 = args[++i]; break;
                    case "--hp2": hp2 = args[++i]; break;
                    case "--hp3": hp3 = args[++i]; break;
                    case "--out": outDir = args[++i]; break;
                    case "--ported": ported = args[++i]; break;
                    case "--check": check = true; break;
                    case "--engine-diff":
                    {
                        // H2.0: HP1 vs HP2 script package comparison (docs/specs/hp2-engine-diff.md).
                        var r1 = ClassRegistry.Load(new GameData(GameId.HP1, hp1));
                        var r2 = ClassRegistry.Load(new GameData(GameId.HP2, hp2));
                        foreach (var pkg in new[] { "Core", "Engine", "UWindow", "Fire", "UnrealShare" })
                            Console.WriteLine(EngineDiff.Compare(r1, r2, pkg));
                        return 0;
                    }
                    case "--engine-diff3":
                    {
                        // H3.0: HP2 (KW-UE1 v79) vs HP3 (KW-UE2 v129) script packages (docs/specs/hp3-engine-diff.md).
                        var r2 = ClassRegistry.Load(new GameData(GameId.HP2, hp2));
                        var r3 = ClassRegistry.Load(new GameData(GameId.HP3, hp3));
                        foreach (var pkg in new[] { "Core", "Engine", "UWindow", "Fire" })
                            Console.WriteLine(EngineDiff.Compare(r2, r3, pkg, "HP2", "HP3"));
                        return 0;
                    }
                    default: Console.Error.WriteLine("unknown argument " + args[i]); return 2;
                }
            }
            string proj = "HP.Game." + gameId;
            outDir ??= Path.Combine(root, "src", "Lib", proj, "Generated");
            ported ??= Path.Combine(root, "src", "Lib", proj, "Ported");
            data = gameId == GameId.HP3 ? hp3 : gameId == GameId.HP2 ? hp2 : hp1;
            var game = new GameData(gameId, data);
            var reg = ClassRegistry.Load(game);
            var gen = new Generator(reg, PortedIndex.Scan(ported), new SimModel(typeof(HP.Sim.World).Assembly), gameId);
            var files = gen.Generate();
            Console.WriteLine("HP.Scaffold: " + gen.Stats);
            if (check)
            {
                var diffs = Compare(outDir, files);
                foreach (var d in diffs.Take(20)) Console.WriteLine("  differs: " + d);
                Console.WriteLine(diffs.Count == 0 ? "up to date" : $"{diffs.Count} file(s) differ");
                return diffs.Count == 0 ? 0 : 1;
            }
            Write(outDir, files);
            Console.WriteLine($"wrote {files.Count} files to {outDir}");
            return 0;
        }

        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>Writes the files (LF, UTF-8 without BOM) and deletes stale *.g.cs files.</summary>
        public static void Write(string outDir, SortedDictionary<string, string> files)
        {
            Directory.CreateDirectory(outDir);
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in files)
            {
                string p = Path.Combine(outDir, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                keep.Add(Path.GetFullPath(p));
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                var bytes = Utf8NoBom.GetBytes(kv.Value);
                if (!File.Exists(p) || !File.ReadAllBytes(p).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(p, bytes);
            }
            foreach (var f in Directory.GetFiles(outDir, "*.g.cs", SearchOption.AllDirectories))
                if (!keep.Contains(Path.GetFullPath(f))) File.Delete(f);
        }

        /// <summary>Relative paths whose on-disk bytes differ from <paramref name="files"/> (missing, changed or stale).</summary>
        public static List<string> Compare(string outDir, SortedDictionary<string, string> files)
        {
            var diffs = new List<string>();
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in files)
            {
                string p = Path.Combine(outDir, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                keep.Add(Path.GetFullPath(p));
                // Line endings do not count: a checkout with core.autocrlf=true writes the LF files as CRLF.
                if (!File.Exists(p) || File.ReadAllText(p, Utf8NoBom).Replace("\r\n", "\n") != kv.Value.Replace("\r\n", "\n")) diffs.Add(kv.Key);
            }
            if (Directory.Exists(outDir))
                foreach (var f in Directory.GetFiles(outDir, "*.g.cs", SearchOption.AllDirectories))
                    if (!keep.Contains(Path.GetFullPath(f))) diffs.Add(Path.GetRelativePath(outDir, f) + " (stale)");
            return diffs;
        }

        public static string FindRepoRoot()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "src", "HPRemake.sln"))) d = d.Parent;
            return d?.FullName ?? Directory.GetCurrentDirectory();
        }
    }
}
