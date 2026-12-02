using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP1;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Script;

namespace HP.Coverage
{
    /// <summary>
    /// The M4 chunk that ports a map's content (docs/milestones/M4.md "Chunks"). Lev_Tut1/Lev_Tut1b were M3; classes still
    /// unported there are assigned to 4.1.
    /// </summary>
    public static class Chunks
    {
        static readonly (string Chunk, string[] Maps)[] Table =
        {
            ("M3", new[] { "Lev_Tut1", "Lev_Tut1b" }),
            ("4.1", new[] { "Lev_Tut3", "Lev_Tut3b" }),
            ("4.2", new[] { "Lev2_HogFront", "Lev2_HogFront_2", "Lev2_HogFront_3", "Lev2_Inc_A", "Lev2_Inc_B", "Lev2_Fire2", "Lev2_fire1" }),
            ("4.3", new[] { "Lev3_Intro", "Lev3_Lumos", "Lev3_PreDungeon", "Lev3_Dungeon", "Lev3_DungeonB", "Lev3_PreTroll", "Lev3_Troll" }),
            ("4.4", new[] { "Lev4_Sneak", "Lev4_Sneak2" }),
            ("4.5", new[] { "Lev5_fluffy", "Lev5_Snare", "Lev5_Chess", "Lev5_Final", "Snapes_Office" }),
            ("4.6", new[] { "startup", "Entry" }),
            ("4.8", new[] { "Lev_Tut2" }),
            ("4.9", new[] { "Lev2_RemChase", "Lev5_FlyKeys" }),
            ("4.10", new[] { "Lev2_Quid1", "Lev3_Quid2", "Quid_SlythA", "Quid_SlythB", "Quid_SlythC", "Quid_RavenA", "Quid_RavenB", "Quid_RavenC", "Quid_HuffleA", "Quid_HuffleB", "Quid_HuffleC" }),
        };

        public static readonly string[] Order = Table.Select(t => t.Chunk).ToArray();

        public static string OfMap(string map)
        {
            foreach (var (c, maps) in Table)
                if (maps.Any(m => string.Equals(m, map, StringComparison.OrdinalIgnoreCase))) return c;
            return "?";
        }

        /// <summary>The chunk that ports a class: the earliest chunk whose maps place it (M3 maps → 4.1).</summary>
        public static string ForClass(IEnumerable<string> maps)
        {
            int best = int.MaxValue;
            foreach (var m in maps) { int i = Array.IndexOf(Order, OfMap(m)); if (i >= 0 && i < best) best = i; }
            if (best == int.MaxValue) return "?";
            return Order[best] == "M3" ? "4.1" : Order[best];
        }
    }

    /// <summary>docs/reports/hp1-coverage.md: per map, every placed class with its porting state and the chunk that ports it.</summary>
    public sealed class CoverageReport
    {
        public sealed class MapInfo
        {
            public string Map;
            public int Index;
            /// <summary>Placed actors per class (LevelMap of the .unr).</summary>
            public SortedDictionary<string, int> Placed = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public SmokeResult Smoke;
        }

        public readonly List<MapInfo> Maps = new List<MapInfo>();
        readonly CoverageModel _model;
        readonly Hp1LevelFlow _flow;

        public CoverageReport(CoverageModel model, Hp1LevelFlow flow) { _model = model; _flow = flow; }

        /// <summary>Every map of the game in play order (Dobby.int), then the maps without an index (startup, Entry).</summary>
        public static List<string> AllMaps(GameData game, Hp1LevelFlow flow)
        {
            var dir = PackageSet.FindDirIgnoreCase(game.Root, "Maps");
            var files = Directory.GetFiles(dir, "*.unr").Select(Path.GetFileNameWithoutExtension).ToList();
            return files.OrderBy(m => flow.IndexOf(m) < 0 ? 1000 : flow.IndexOf(m)).ThenBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public MapInfo AddMap(GameData game, string map, SmokeResult smoke)
        {
            var mi = new MapInfo { Map = map, Index = _flow.IndexOf(map), Smoke = smoke };
            var lm = LevelMap.Load(game.Packages, map);
            foreach (var a in lm.Actors)
            {
                if (a == null) continue;
                mi.Placed.TryGetValue(a.ClassName, out int n);
                mi.Placed[a.ClassName] = n + 1;
            }
            Maps.Add(mi);
            return mi;
        }

        static string KindText(CoverageKind k) => k switch
        {
            CoverageKind.Ported => "ported",
            CoverageKind.Partly => "partly ported",
            CoverageKind.Engine => "engine (HP.Sim)",
            CoverageKind.DataOnly => "data-only",
            _ => "scaffold-only",
        };

        /// <summary>Per-map table order: work first (scaffold-only, partly), then ported, engine, data-only.</summary>
        static int Rank(ClassCoverage c) => c == null ? 5 : c.Kind switch
        {
            CoverageKind.ScaffoldOnly => 0, CoverageKind.Partly => 1, CoverageKind.Ported => 2, CoverageKind.Engine => 3, _ => 4,
        };

        static bool NeedsWork(ClassCoverage c) => c != null && (c.Kind == CoverageKind.Partly || c.Kind == CoverageKind.ScaffoldOnly);

        public string Write()
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            void L(string s = "") => sb.Append(s).Append('\n');

            // class → maps / instances
            var classMaps = new SortedDictionary<string, List<(string Map, int N)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in Maps)
                foreach (var kv in m.Placed)
                {
                    if (!classMaps.TryGetValue(kv.Key, out var l)) classMaps[kv.Key] = l = new List<(string, int)>();
                    l.Add((m.Map, kv.Value));
                }

            L("# HP1 coverage report (generated)");
            L();
            L("Generated by `dotnet run --project src\\Tools\\HP.Coverage -c Release` (M4.0 §2) from the HP1 maps, the hand ports in");
            L("`src/Lib/HP.Game.HP1/Ported` and HP.Sim; do not edit. Method and decisions: `docs/specs/hp1-level-flow.md` §4.");
            L();
            L("Kinds: **ported** = every behaviour item the class runs (functions, state functions, state code — own and");
            L("inherited from game classes) is hand-ported; **partly ported**; **engine (HP.Sim)** = an Engine class HP.Sim ports;");
            L("**data-only** = no script behaviour on top of its HP.Sim class; **scaffold-only** = behaviour exists, none ported.");
            L("\"Items\" = ported/total behaviour items. \"Chunk\" = the M4 chunk that ports it (earliest chunk placing it; M3");
            L("leftovers → 4.1). Smoke = the map loaded, began play with player 1 and stepped 600 ticks with no input (no");
            L("exception), and a snapshot taken at the end restored into a fresh load and stepped 30 more ticks bit-identically.");
            L();

            // ----------------------------------------------------------------------------------- summary
            L("## 1. Maps");
            L();
            L("| # | Map | Chunk | Placed actors | Classes | ported | partly | engine | data-only | scaffold-only | Instances needing work | Smoke | Snapshot | Unported functions reached |");
            L("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            int totalOk = 0;
            foreach (var m in Maps)
            {
                var counts = new int[5];
                int work = 0, actors = 0;
                foreach (var kv in m.Placed)
                {
                    actors += kv.Value;
                    var c = _model.Of(kv.Key);
                    if (c == null) continue;
                    counts[(int)c.Kind]++;
                    if (NeedsWork(c)) work += kv.Value;
                }
                var s = m.Smoke;
                string smoke = s == null ? "not run" : s.Error == null ? $"ok ({s.TicksRun})" : $"**FAIL** {s.FailStage}@{s.FailTick}";
                string snap = s == null || !s.SnapshotChecked ? "—" : s.SnapshotOk ? "ok" : "**FAIL**";
                if (s != null && s.Ok) totalOk++;
                L($"| {(m.Index < 0 ? "–" : m.Index.ToString("00", inv))} | {m.Map} | {Chunks.OfMap(m.Map)} | {actors} | {m.Placed.Count} | {counts[0]} | {counts[1]} | {counts[2]} | {counts[3]} | {counts[4]} | {work} | {smoke} | {snap} | {(s == null ? "—" : s.Unported.Count.ToString(inv))} |");
            }
            L();
            L($"Smoke: {totalOk}/{Maps.Count} maps ok.");
            L();
            var failed = Maps.Where(m => m.Smoke != null && !m.Smoke.Ok).ToList();
            if (failed.Count > 0)
            {
                L("Failures:");
                L();
                foreach (var m in failed) L($"- {m.Map}: {m.Smoke.Error ?? m.Smoke.SnapshotError}");
                L();
            }

            // ----------------------------------------------------------------------------------- per chunk
            L("## 2. Work per chunk");
            L();
            L("Classes that are partly ported or scaffold-only, by the chunk that ports them. Missing items are listed as");
            L("`DeclaringClass.Function` / `DeclaringClass.State.Function` / `….State.<code>`.");
            L();
            var byChunk = new SortedDictionary<string, List<string>>(Comparer<string>.Create((a, b) => Array.IndexOf(Chunks.Order, a).CompareTo(Array.IndexOf(Chunks.Order, b))));
            foreach (var kv in classMaps)
            {
                var c = _model.Of(kv.Key);
                if (!NeedsWork(c)) continue;
                string ch = Chunks.ForClass(kv.Value.Select(x => x.Map));
                if (!byChunk.TryGetValue(ch, out var l)) byChunk[ch] = l = new List<string>();
                l.Add(kv.Key);
            }
            foreach (var kv in byChunk)
            {
                int inst = kv.Value.Sum(n => classMaps[n].Sum(x => x.N));
                L($"### {kv.Key} — {kv.Value.Count} classes, {inst} placed instances");
                L();
                L("| Class | Kind | Items | Instances | Maps | Missing items |");
                L("|---|---|---|---|---|---|");
                foreach (var n in kv.Value)
                {
                    var c = _model.Of(n);
                    var maps = classMaps[n];
                    string mapText = maps.Count > 4 ? $"{maps.Count} maps" : string.Join(", ", maps.Select(x => x.Map));
                    string missing = c.Missing.Count > 6 ? string.Join(", ", c.Missing.Take(6)) + $", … (+{c.Missing.Count - 6})" : string.Join(", ", c.Missing);
                    L($"| {c.FullName} | {KindText(c.Kind)} | {c.PortedItems}/{c.Items} | {maps.Sum(x => x.N)} | {mapText} | {missing} |");
                }
                L();
            }

            // ----------------------------------------------------------------------------------- per map
            L("## 3. Per map");
            L();
            foreach (var m in Maps)
            {
                L($"### {m.Map} ({(m.Index < 0 ? "no index" : m.Index.ToString("00", inv))}, chunk {Chunks.OfMap(m.Map)})");
                L();
                L("| Class | Kind | Instances | Items | Chunk |");
                L("|---|---|---|---|---|");
                foreach (var kv in m.Placed.OrderBy(k => Rank(_model.Of(k.Key))).ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var c = _model.Of(kv.Key);
                    if (c == null) { L($"| {kv.Key} | unknown class | {kv.Value} | — | — |"); continue; }
                    string ch = NeedsWork(c) ? Chunks.ForClass(classMaps[kv.Key].Select(x => x.Map)) : "—";
                    string items = c.Kind == CoverageKind.Engine || c.Kind == CoverageKind.DataOnly ? "—" : $"{c.PortedItems}/{c.Items}";
                    L($"| {c.FullName} | {KindText(c.Kind)} | {kv.Value} | {items} | {ch} |");
                }
                L();
                var s = m.Smoke;
                if (s != null)
                {
                    L($"Smoke ({s.Players} player, {s.TicksRun} ticks): {(s.Error == null ? "no exception" : "**" + s.Error + "**")}; actors {s.PlacedActors} placed, {s.ActorsAfterBeginPlay} after BeginPlay, {s.Spawned} spawned, {s.Destroyed} destroyed, {s.FinalActors} at the end; {s.SoundEvents} sounds; level change: {(s.Travel == null ? "none" : s.Travel + " @" + s.TravelTick)}; snapshot {(s.SnapshotChecked ? (s.SnapshotOk ? "ok" : s.SnapshotError) : "not checked")}.");
                    if (s.Unported.Count > 0)
                    {
                        L();
                        var top = s.Unported.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).ToList();
                        string more = top.Count > 40 ? $", … (+{top.Count - 40})" : "";
                        L($"Unported functions reached ({s.Unported.Count}; calls): " + string.Join(", ", top.Take(40).Select(k => $"{k.Key} ({k.Value})")) + more + ".");
                    }
                    L();
                }
            }
            return sb.ToString();
        }
    }
}
