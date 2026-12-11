using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP1;
using HP.Scaffold;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Coverage
{
    /// <summary>
    /// HP.Coverage (M4.0 §2): the all-maps smoke run and the coverage report.
    ///   dotnet run --project src/Tools/HP.Coverage -c Release [-- --hp1 dir] [--out file] [--ticks 600] [--players 1]
    ///       [--no-smoke] [--maps A,B] [--check]
    /// Writes docs/reports/hp1-coverage.md (LF, UTF-8). --check compares with the file instead (exit 1 when stale).
    /// Exit code 1 also when a map's smoke run failed.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            string root = FindRepoRoot();
            string hp1 = Path.Combine(root, "HP1");
            string outFile = Path.Combine(root, "docs", "reports", "hp1-coverage.md");
            string ported = Path.Combine(root, "src", "Lib", "HP.Game.HP1", "Ported");
            string traces = Path.Combine(root, "work", "ref", "hp1", "traces", "m4_0");
            string traceOut = Path.Combine(root, "docs", "reports", "hp1-smoke-traces.md");
            var o = new SmokeOptions();
            bool smoke = true, check = false, hp2 = false, hp3 = false, ledges = false;
            string hp3Root = Path.Combine(root, "HP3");
            string hp2Root = Path.Combine(root, "work", "hp2", "install");
            HashSet<string> only = null;
            string profile = null; int pFrom = 300, pTo = 900, pRepeat = 3;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--hp1": hp1 = args[++i]; break;
                    case "--hp2": hp2Root = args[++i]; break;
                    case "--game":
                        string gname = args[++i].ToLowerInvariant();
                        if (gname == "hp2") hp2 = true;
                        else if (gname == "hp3") hp3 = true;
                        else if (gname != "hp1") { Console.Error.WriteLine("--game hp1|hp2|hp3"); return 2; }
                        break;
                    case "--out": outFile = args[++i]; break;
                    case "--ticks": o.Ticks = int.Parse(args[++i]); break;
                    case "--players": o.Players = int.Parse(args[++i]); break;
                    case "--no-smoke": smoke = false; break;
                    case "--maps": only = new HashSet<string>(args[++i].Split(','), StringComparer.OrdinalIgnoreCase); break;
                    case "--check": check = true; break;
                    case "--profile": profile = args[++i]; break;
                    case "--from": pFrom = int.Parse(args[++i]); break;
                    case "--to": pTo = int.Parse(args[++i]); break;
                    case "--repeat": pRepeat = int.Parse(args[++i]); break;
                    case "--traces": traces = args[++i]; break;
                    case "--no-traces": traces = null; break;
                    case "--trace-out": traceOut = args[++i]; break;
                    case "--ledges": ledges = true; break;
                    default: Console.Error.WriteLine("unknown argument " + args[i]); return 2;
                }
            }
            if (hp3)
            {
                if (profile != null)
                {
                    var game3 = new GameData(GameId.HP3, hp3Root);
                    Profile.Run(game3, ClassRegistry.Load(game3), profile, pFrom, pTo, o.Players, pRepeat, Console.WriteLine);
                    return 0;
                }
                if (outFile == Path.Combine(root, "docs", "reports", "hp1-coverage.md")) outFile = Path.Combine(root, "docs", "reports", "hp3-coverage.md");
                return RunHp3(root, hp3Root, outFile, smoke ? o : null, only, check);
            }
            if (hp2)
            {
                if (profile != null)
                {
                    // H2.1: profile an HP2 map (Grandstaircase_hub took 57 s per 600 stub ticks in H2.0)
                    var g2 = new GameData(GameId.HP2, hp2Root);
                    Profile.Run(g2, ClassRegistry.Load(g2), profile, pFrom, pTo, o.Players, pRepeat, Console.WriteLine);
                    return 0;
                }
                if (outFile == Path.Combine(root, "docs", "reports", "hp1-coverage.md")) outFile = Path.Combine(root, "docs", "reports", "hp2-coverage.md");
                return RunHp2(root, hp2Root, outFile, smoke ? o : null, only, check);
            }
            var game = new GameData(GameId.HP1, hp1);
            var reg = ClassRegistry.Load(game);
            var flow = Hp1LevelFlow.For(game);
            if (profile != null) { Profile.Run(game, reg, profile, pFrom, pTo, o.Players, pRepeat, Console.WriteLine); return 0; }
            if (ledges)
            {
                // K17: climbable-ledge audit of every HP1 map (docs/reports/hp1-ledges.md).
                var all = new List<LedgeSample>();
                foreach (var map in CoverageReport.AllMaps(game, flow))
                {
                    if (only != null && !only.Contains(map)) continue;
                    try { all.AddRange(LedgeAudit.Run(game, reg, map, Console.WriteLine)); }
                    catch (Exception e) { Console.WriteLine($"{map}: {e.GetType().Name}: {e.Message}"); }
                }
                string lout = outFile == Path.Combine(root, "docs", "reports", "hp1-coverage.md") ? Path.Combine(root, "docs", "reports", "hp1-ledges.md") : outFile;
                File.WriteAllText(lout, LedgeAudit.Report(all), new UTF8Encoding(false));
                // Failures as TSV (stand point, facing yaw) for the reference-launcher check (tools/reflauncher/scripts/ledge_ref.py).
                if (Environment.GetEnvironmentVariable("HP_LEDGE_TSV") is string tsv && tsv.Length > 0)
                    File.WriteAllText(tsv, LedgeAudit.FailureTsv(all), new UTF8Encoding(false));
                Console.WriteLine($"wrote {lout}");
                return all.Any(s => s.Result == "fail") ? 1 : 0;
            }
            var comparisons = new List<TraceComparison>();
            var report = Build(game, reg, PortedIndex.Scan(ported), flow, smoke ? o : null, only, Console.WriteLine,
                               smoke && traces != null && Directory.Exists(traces) ? traces : null, comparisons);
            var text = report.Write();
            string traceText = comparisons.Count > 0 ? TraceReport.Write(comparisons) : null;
            int failed = report.Maps.Count(m => m.Smoke != null && !m.Smoke.Ok);
            if (check)
            {
                bool same = File.Exists(outFile) && File.ReadAllText(outFile).Replace("\r\n", "\n") == text;
                Console.WriteLine(same ? "report up to date" : "report differs: " + outFile);
                return same && failed == 0 ? 0 : 1;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(outFile));
            File.WriteAllText(outFile, text, new UTF8Encoding(false));
            if (traceText != null)
            {
                File.WriteAllText(traceOut, traceText, new UTF8Encoding(false));
                Console.WriteLine($"wrote {traceOut} ({comparisons.Count} maps compared)");
            }
            Console.WriteLine($"wrote {outFile} ({report.Maps.Count} maps, {failed} smoke failures)");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>Builds the report: classification of every placed class, and the smoke run of every map when <paramref name="smoke"/> is set.</summary>
        public static CoverageReport Build(GameData game, ClassRegistry reg, PortedIndex ported, Hp1LevelFlow flow, SmokeOptions smoke,
                                           ICollection<string> only = null, Action<string> log = null,
                                           string traceDir = null, List<TraceComparison> comparisons = null)
        {
            var model = new CoverageModel(reg, ported, new SimModel(typeof(HP.Sim.World).Assembly));
            var report = new CoverageReport(model, flow);
            foreach (var map in CoverageReport.AllMaps(game, flow))
            {
                if (only != null && !only.Contains(map)) continue;
                TraceComparer cmp = null;
                string csv = traceDir != null ? Path.Combine(traceDir, map + ".csv") : null;
                if (csv != null && File.Exists(csv) && smoke != null && smoke.Players == 1)
                {
                    cmp = new TraceComparer(SmokeTrace.Load(csv), map, cls => model.Of(cls)?.Kind);
                    cmp.LoadEvents(Path.Combine(traceDir, map + "_events.csv"));
                }
                SmokeResult r = null;
                if (smoke != null)
                {
                    var o = new SmokeOptions { Ticks = smoke.Ticks, Players = smoke.Players, SnapshotCheck = smoke.SnapshotCheck, SnapshotTicks = smoke.SnapshotTicks, OnTick = smoke.OnTick };
                    if (cmp != null) { var prev = o.OnTick; o.OnTick = (w, t) => { prev?.Invoke(w, t); cmp.Observe(w, t); }; }
                    r = MapSmoke.Run(game, reg, map, o);
                }
                if (cmp != null)
                {
                    var c = cmp.Finish();
                    comparisons?.Add(c);
                    log?.Invoke($"     {map,-16} trace: {c.Actors.Count(a => a.Exact)}/{c.Actors.Count} actors exact");
                }
                if (r != null) log?.Invoke($"{(r.Ok ? "ok  " : "FAIL")} {map,-16} {r.TicksRun} ticks {r.Milliseconds,7:0} ms  unported reached {r.Unported.Count}{(r.Ok ? "" : "  " + (r.Error ?? r.SnapshotError))}");
                report.AddMap(game, map, r);
            }
            return report;
        }

        /// <summary>H2.0 step 3: HP2 all-maps smoke and docs/reports/hp2-coverage.md (Hp2Report).</summary>
        static int RunHp2(string root, string hp2Root, string outFile, SmokeOptions smoke, ICollection<string> only, bool check)
        {
            var game = new GameData(GameId.HP2, hp2Root);
            var reg = ClassRegistry.Load(game);
            var ported = PortedIndex.Scan(Path.Combine(root, "src", "Lib", "HP.Game.HP2", "Ported"));
            var model = new CoverageModel(reg, ported, new SimModel(typeof(HP.Sim.World).Assembly, true), "HP.Game.HP2");
            var report = new Hp2Report(model, smoke?.Ticks ?? 0);
            foreach (var map in Hp2Report.AllMaps(game))
            {
                if (only != null && !only.Contains(map)) continue;
                SmokeResult r = null;
                if (smoke != null)
                {
                    r = MapSmoke.Run(game, reg, map, new SmokeOptions { Ticks = smoke.Ticks, Players = smoke.Players, SnapshotCheck = smoke.SnapshotCheck, SnapshotTicks = smoke.SnapshotTicks });
                    Console.WriteLine($"{(r.Ok ? "ok  " : "FAIL")} {map,-20} {r.TicksRun} ticks {r.Milliseconds,7:0} ms  unported reached {r.Unported.Count}{(r.Ok ? "" : "  " + r.FailStage + ": " + (r.Error ?? r.SnapshotError))}");
                }
                report.AddMap(game, map, r);
            }
            var text = report.Write();
            int failed = report.Maps.Count(m => m.Smoke != null && !m.Smoke.Ok);
            if (check)
            {
                bool same = File.Exists(outFile) && File.ReadAllText(outFile).Replace("\r\n", "\n") == text;
                Console.WriteLine(same ? "report up to date" : "report differs: " + outFile);
                return same ? 0 : 1;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(outFile));
            File.WriteAllText(outFile, text, new UTF8Encoding(false));
            Console.WriteLine($"wrote {outFile} ({report.Maps.Count} maps, {failed} not fully ok)");
            return 0;
        }

        /// <summary>H3.0 step 4: every HP3 map → docs/reports/hp3-coverage.md.</summary>
        static int RunHp3(string root, string hp3Root, string outFile, SmokeOptions smoke, ICollection<string> only, bool check)
        {
            var game = new GameData(GameId.HP3, hp3Root);
            var reg = ClassRegistry.Load(game);
            var ported = PortedIndex.Scan(Path.Combine(root, "src", "Lib", "HP.Game.HP3", "Ported"));
            var model = new CoverageModel(reg, ported, new SimModel(typeof(HP.Sim.World).Assembly, false), "HP.Game.HP3");
            var report = new Hp3Report(model, reg, smoke?.Ticks ?? 0);
            foreach (var map in Hp3Report.AllMaps(game))
            {
                if (only != null && !only.Contains(map)) continue;
                SmokeResult r = null;
                if (smoke != null)
                {
                    r = MapSmoke.Run(game, reg, map, new SmokeOptions { Ticks = smoke.Ticks, Players = smoke.Players, SnapshotCheck = smoke.SnapshotCheck, SnapshotTicks = smoke.SnapshotTicks });
                    Console.WriteLine($"{(r.Ok ? "ok  " : "FAIL")} {map,-24} {r.TicksRun} ticks {r.Milliseconds,7:0} ms  unported reached {r.Unported.Count}{(r.Ok ? "" : "  " + r.FailStage + ": " + (r.Error ?? r.SnapshotError))}");
                }
                report.AddMap(game, map, r);
            }
            var text = report.Write();
            int failed = report.Maps.Count(m => m.LoadError != null || m.Smoke != null && !m.Smoke.Ok);
            if (check)
            {
                bool same = File.Exists(outFile) && File.ReadAllText(outFile).Replace("\r\n", "\n") == text;
                Console.WriteLine(same ? "report up to date" : "report differs: " + outFile);
                return same ? 0 : 1;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(outFile));
            File.WriteAllText(outFile, text, new UTF8Encoding(false));
            Console.WriteLine($"wrote {outFile} ({report.Maps.Count} maps, {failed} not fully ok)");
            return 0;
        }

        static string FindRepoRoot()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "src", "HPRemake.sln"))) d = d.Parent;
            return d?.FullName ?? Directory.GetCurrentDirectory();
        }
    }
}
