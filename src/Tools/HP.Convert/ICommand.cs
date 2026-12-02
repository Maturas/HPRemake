using System;
using System.Collections.Generic;
using System.IO;
using Unreal.Formats.Core;

namespace HP.Convert
{
    /// <summary>
    /// One converter area (textures, audio, meshes, ...). Implementations are discovered by reflection,
    /// so each area lives in its own file under Commands\ and nobody edits a shared registry.
    /// </summary>
    public interface ICommand
    {
        /// <summary>Command-line name, e.g. "textures".</summary>
        string Name { get; }
        string Description { get; }
        /// <summary>Order within "all" (lower first).</summary>
        int Order { get; }
        /// <summary>Returns the number of failures (0 = success).</summary>
        int Run(ConvertContext ctx);
    }

    public sealed class ConvertContext
    {
        public GameData Game { get; }
        /// <summary>Root output folder for this game, e.g. work\convert\hp1.</summary>
        public string OutDir { get; }
        /// <summary>Optional filter passed with --only (package or object name substring).</summary>
        public string Only { get; }
        readonly List<string> _report = new List<string>();

        public ConvertContext(GameData game, string outDir, string only)
        {
            Game = game;
            OutDir = outDir;
            Only = only;
            Directory.CreateDirectory(outDir);
        }

        public string Dir(string sub)
        {
            string d = Path.Combine(OutDir, sub);
            Directory.CreateDirectory(d);
            return d;
        }

        /// <summary>Adds a line to the summary report (report.txt) and prints it.</summary>
        public void Report(string line)
        {
            lock (_report) _report.Add(line);
            Console.WriteLine(line);
        }

        public void Log(string line) => Console.WriteLine("  " + line);

        public void Fail(string what, Exception ex) => Console.Error.WriteLine($"  FAIL {what}: {ex.GetType().Name}: {ex.Message}");

        public IReadOnlyList<string> ReportLines => _report;
    }
}
