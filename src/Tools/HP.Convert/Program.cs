using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Unreal.Formats.Core;

namespace HP.Convert
{
    /// <summary>
    /// HP.Convert &lt;command|all|list&gt; [--game hp1] [--root path] [--out path] [--only filter]
    /// Defaults: --root = &lt;repo&gt;\HP1, --out = &lt;repo&gt;\work\convert\&lt;game&gt;.
    /// Writes report.txt with one summary line per command; exit code = total failures (capped at 255).
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var commands = typeof(Program).Assembly.GetTypes()
                .Where(t => typeof(ICommand).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
                .Select(t => (ICommand)Activator.CreateInstance(t))
                .OrderBy(c => c.Order).ThenBy(c => c.Name)
                .ToList();

            if (args.Length == 0 || args[0] == "list" || args[0] == "--help")
            {
                Console.WriteLine("usage: HP.Convert <command|all|list> [--game hp1|hp2|hp3] [--root dir] [--out dir] [--only filter]");
                foreach (var c in commands) Console.WriteLine($"  {c.Name,-12} {c.Description}");
                return 0;
            }

            Unreal.Formats.Audio.OggVorbis.Decoder ??= new NVorbisOggDecoder(); // H2.1: HP2 Ogg music (NVorbis, HD3)
            string verb = args[0];
            string game = Opt(args, "--game") ?? "hp1";
            string repo = FindRepoRoot();
            var id = (GameId)Enum.Parse(typeof(GameId), game, true);
            string root = Opt(args, "--root") ?? DefaultRoot(repo, id);
            string outDir = Opt(args, "--out") ?? Path.Combine(repo, "work", "convert", game.ToLowerInvariant());

            if (!Directory.Exists(root))
            {
                Console.Error.WriteLine($"game data not found: {root}");
                return 2;
            }

            var ctx = new ConvertContext(new GameData(id, root), outDir, Opt(args, "--only"));
            var run = verb == "all" ? commands : commands.Where(c => c.Name == verb).ToList();
            if (run.Count == 0)
            {
                Console.Error.WriteLine($"unknown command '{verb}' (try: list)");
                return 2;
            }

            int failures = 0;
            foreach (var c in run)
            {
                var sw = Stopwatch.StartNew();
                Console.WriteLine($"== {c.Name}");
                int f;
                try { f = c.Run(ctx); }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"  command {c.Name} crashed: {ex}");
                    f = 1;
                }
                failures += f;
                ctx.Report($"{c.Name}: {(f == 0 ? "ok" : f + " failures")} ({sw.Elapsed.TotalSeconds:F1} s)");
            }

            File.WriteAllLines(Path.Combine(outDir, verb == "all" ? "report.txt" : $"report_{verb}.txt"), ctx.ReportLines);
            Console.WriteLine($"total failures: {failures}");
            return Math.Min(failures, 255);
        }

        static string Opt(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static string DefaultRoot(string repo, GameId id) => id switch
        {
            GameId.HP1 => Path.Combine(repo, "HP1"),
            GameId.HP2 => Path.Combine(repo, "work", "hp2", "install"),
            _ => Path.Combine(repo, "HP3"),
        };

        /// <summary>The folder that contains src\HPRemake.sln.</summary>
        public static string FindRepoRoot()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "src", "HPRemake.sln"))) d = d.Parent;
            return d?.FullName ?? Directory.GetCurrentDirectory();
        }
    }
}
