using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Script;

namespace HP.Coverage
{
    /// <summary>
    /// docs/reports/hp3-coverage.md (H3.0 step 4): every HP3 (UE2 v129) map loaded in HP.Sim with the generated HP3
    /// classes, its smoke result, every placed class classified as in the HP1/HP2 reports, and per map the UE2 level
    /// data the readers do not cover yet (BSP Model, static meshes, terrain, emitters, volumes). Class names and counts
    /// only.
    /// </summary>
    public sealed class Hp3Report
    {
        /// <summary>Story order of the maps (docs/analysis/HP3.md §5.1); the rest follow by name.</summary>
        public static readonly string[] StoryOrder =
        {
            "Entry", "HP_Preamble", "HP3_Adv1Express", "HP3_GroundsDada", "HP3_Ch1CarpeRetractum", "HP3_Ch1CarpeRetractumB",
            "HP3_InsideHub", "HP3_DungeonHUB", "HP3_GroundsHub", "HP3_COMC", "HP3_Ch2Draconifors", "HP3_Ch2DraconiforsB",
            "HP3_Quidditch", "HP3_Adv2ExpPatronum", "HP3_Adv3Library", "HP3_Ch3Glacius", "HP3_Ch3GlaciusB",
            "HP3_BuckyExecuted", "HP3_Adv5Shack", "HP3_WhompingWillow", "HP3_DementorBattle", "HP3_Infirmary",
            "HP3_Adv6Paddock", "HP3_DarkTower", "HP3_FA1Ron", "HP3_FA2Hermione", "HP3_FA3Harry", "HP3_Final",
        };

        /// <summary>UE2 placed classes whose level data HP.Sim / Unreal.Formats cannot use yet, by what is missing.</summary>
        static readonly (string Class, string Missing)[] Ue2Data =
        {
            ("StaticMeshActor", "read (StaticMesh streams + kDOP tree, StaticMeshInstance lighting); not yet collided against or rendered"),
            ("TerrainInfo", "read (TerrainInfo tail + TerrainSector); heightmap collision and rendering not yet"),
            ("Emitter", "UE2 particle Emitter (ParticleEmitter subobjects: Sprite/Mesh/Beam/Spark/Ribbon)"),
            ("BlockingVolume", "brush Model read; UE2 volume blocking rules not ported"),
            ("KWBlockingVolume", "brush Model read; UE2 volume blocking rules not ported"),
            ("CameraBlockingVolume", "brush Model read; camera blocking not ported"),
            ("PhysicsVolume", "PhysicsVolume brush (gravity/friction zones replace UE1 ZoneInfo rules)"),
            ("DefaultPhysicsVolume", "PhysicsVolume brush"),
            ("MountVolume", "KW mount volume brush"),
            ("SlidingVolume", "KW slide volume brush"),
            ("ConvexVolume", "Volume brush"),
            ("Volume", "Volume brush"),
            ("FluidSurfaceInfo", "UE2 fluid surface simulation"),
            ("Projector", "UE2 projected textures (decals/shadows)"),
        };

        public sealed class MapInfo
        {
            public string Map;
            public int Index;
            public SortedDictionary<string, int> Placed = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            /// <summary>Effective Physics of the placed actors (UE2 EPhysics names).</summary>
            public SortedDictionary<string, int> Physics = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public SmokeResult Smoke;
            public string LoadError;
            public int Unlisted;
            public SortedDictionary<string, int> UnlistedClasses = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public int Models, TerrainSectors, StaticMeshInstances, ReachSpecs, LevelLeftover = -1;
            public bool HasBsp;
            public int ActorErrors, ActorTrailing;
            /// <summary>H3.1: the UE2 level-data readers over this map (null if the map did not load).</summary>
            public Ue2LevelScan Scan;
        }

        public readonly List<MapInfo> Maps = new List<MapInfo>();
        readonly CoverageModel _model;
        readonly ClassRegistry _reg;
        readonly int _ticks;

        public Hp3Report(CoverageModel model, ClassRegistry reg, int ticks) { _model = model; _reg = reg; _ticks = ticks; }

        public static int IndexOf(string map) => Array.FindIndex(StoryOrder, m => string.Equals(m, map, StringComparison.OrdinalIgnoreCase));

        public static List<string> AllMaps(GameData game)
        {
            var dir = PackageSet.FindDirIgnoreCase(game.Root, "Maps");
            return Directory.GetFiles(dir, "*.unr").Select(Path.GetFileNameWithoutExtension)
                .OrderBy(m => IndexOf(m) < 0 ? 1000 : IndexOf(m)).ThenBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public void AddMap(GameData game, string map, SmokeResult smoke)
        {
            var mi = new MapInfo { Map = map, Index = IndexOf(map), Smoke = smoke };
            try
            {
                var lm = LevelMap.Load(game.Packages, map);
                var listed = new HashSet<int>();
                foreach (var a in lm.Actors)
                {
                    if (a == null) continue;
                    listed.Add(a.Export.Ref);
                    mi.Placed.TryGetValue(a.ClassName, out int n);
                    mi.Placed[a.ClassName] = n + 1;
                    if (a.Error != null) mi.ActorErrors++;
                    if (a.TrailingBytes != 0) mi.ActorTrailing++;
                    string phys = PhysicsOf(lm.Package, a);
                    if (phys != null) { mi.Physics.TryGetValue(phys, out int k); mi.Physics[phys] = k + 1; }
                }
                // Exports with an actor state frame that ULevel.Actors does not list (not spawned by the engine).
                foreach (var e in lm.Package.Exports)
                {
                    if (!e.HasStack || listed.Contains(e.Ref) || e.ClassName == "Level") continue;
                    mi.Unlisted++;
                    mi.UnlistedClasses.TryGetValue(e.ClassName, out int n);
                    mi.UnlistedClasses[e.ClassName] = n + 1;
                }
                mi.Models = lm.Package.ExportsOfClass("Model").Count();
                mi.TerrainSectors = lm.Package.ExportsOfClass("TerrainSector").Count();
                mi.StaticMeshInstances = lm.Package.ExportsOfClass("StaticMeshInstance").Count();
                mi.ReachSpecs = lm.Package.ExportsOfClass("ReachSpec").Count();
                mi.HasBsp = lm.Level.ModelRef > 0;
                mi.LevelLeftover = lm.Level.Leftover;
                mi.Scan = Ue2LevelScan.Run(game.Packages, lm);
            }
            catch (Exception e) { mi.LoadError = e.GetType().Name + ": " + e.Message; }
            Maps.Add(mi);
        }

        string PhysicsOf(Package pkg, PlacedActor a)
        {
            var sc = _reg.FindClass(a.ClassName);
            if (sc == null) return null;
            PropertyValue v = null;
            try
            {
                if (a.Properties != null && a.Properties.Find("Physics") != null)
                    v = _reg.Decode(pkg, a.Properties, sc).Get("Physics");
                v ??= _reg.GetDefaults(sc)["Physics"];
            }
            catch (UFormatException) { return null; }
            return v is ByteValue b ? (b.EnumName ?? b.Value.ToString(CultureInfo.InvariantCulture)) : "PHYS_None";
        }

        static string KindText(CoverageKind k) => k switch
        {
            CoverageKind.Ported => "ported",
            CoverageKind.Partly => "partly ported",
            CoverageKind.Engine => "engine (HP.Sim, HP1 rules)",
            CoverageKind.DataOnly => "data-only",
            _ => "scaffold-only",
        };

        public string Write()
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            void L(string s = "") => sb.Append(s).Append('\n');
            int[] Counts(MapInfo m)
            {
                var c = new int[6];
                foreach (var kv in m.Placed)
                {
                    var cov = _model.Of(kv.Key);
                    c[cov == null ? 5 : (int)cov.Kind]++;
                }
                return c;
            }

            L("# HP3 coverage report (generated)");
            L();
            L("Generated by `dotnet run --project src\\Tools\\HP.Coverage -c Release -- --game hp3` (H3.0 step 4, H3.1) from the HP3 maps");
            L("(`HP3\\maps`, UE2 v129), the generated `src/Lib/HP.Game.HP3` classes and HP.Sim; do not edit. Each map is loaded with");
            L($"`Hp3Classes.LoadLevel` (actor list, properties, UE2 BSP and brush models since H3.1), begun, joined by one player and stepped {_ticks} ticks at 60 Hz with");
            L("no input; then a snapshot is saved, restored into a fresh load, both are stepped 30 ticks and compared.");
            L("Since H3.1b the worlds run the **UE2 engine layer** (Controller/Pawn split, PhysicsVolumes, UE2 walking/falling");
            L("physics, collision with static meshes, terrain and blocking volumes): player 1 joins as `KWGame.Login` does — a");
            L("`PlayerController` possesses the map's first pawn with `bIsMainPlayer` (harry), or, on maps without one, a");
            L("fallback pawn spawned at the first PlayerStart (not the original). **Not covered:** the hero controller's script");
            L("(KWHeroController/HPHeroController, H3.2), swimming/flying/ladder physics, UE2 emitters — see \"UE2 level data\"");
            L("and docs/milestones/H3.1.md. Kinds as in");
            L("`hp1-coverage.md`; **engine** = an Engine class name HP.Sim ports (KW-UE2 layer since H3.1b); **unknown** = not in");
            L("the HP3 script packages.");
            L();
            int ok = Maps.Count(m => m.Smoke != null && m.Smoke.Ok);
            int snapOk = Maps.Count(m => m.Smoke != null && m.Smoke.SnapshotOk);
            int ran = Maps.Count(m => m.Smoke != null && m.Smoke.Error == null);
            int loadOk = Maps.Count(m => m.LoadError == null);
            L($"**Maps: {Maps.Count}. Actor lists read: {loadOk}. Smoke without exception: {ran}. Snapshot round trip identical: {snapOk}. Fully ok: {ok}.**");
            L();
            int onFloor = Maps.Count(m => m.Smoke != null && m.Smoke.PlayerOnFloor);
            int mainJoin = Maps.Count(m => m.Smoke?.PlayerJoin == "main");
            var floorKinds = Maps.Where(m => m.Smoke?.PlayerOnFloor == true).GroupBy(m => m.Smoke.PlayerFloor).OrderByDescending(g => g.Count())
                                 .Select(g => $"{g.Key} {g.Count()}");
            L($"**Player on a floor after {_ticks} ticks (walking, walkable floor ≤ 2.4 below the feet): {onFloor}/{Maps.Count}** " +
              $"(joined the map's main pawn: {mainJoin}, fallback pawn: {Maps.Count(m => m.Smoke?.PlayerJoin == "fallback")}; floors: {string.Join(", ", floorKinds)}).");
            L();
            L("| # | Map | Placed actors | Classes | engine | data-only | scaffold-only | unknown | Smoke | Snapshot | Unported functions reached |");
            L("|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var m in Maps)
            {
                var c = Counts(m);
                var s = m.Smoke;
                int actors = m.Placed.Values.Sum();
                string smoke = s == null ? "—" : s.Error == null ? $"ok ({s.TicksRun})" : $"FAIL {s.FailStage}" + (s.FailTick >= 0 ? " @" + s.FailTick : "");
                string snap = s == null || !s.SnapshotChecked ? "—" : s.SnapshotOk ? "ok" : "FAIL";
                L($"| {(m.Index < 0 ? "–" : m.Index.ToString("00", inv))} | {m.Map} | {actors} | {m.Placed.Count} | {c[2]} | {c[3]} | {c[4]} | {c[5]} | {smoke} | {snap} | {(s == null ? "—" : s.Unported.Count.ToString(inv))} |");
            }
            L();

            L("## Failures by cause");
            L();
            var fails = Maps.Where(m => m.LoadError != null || m.Smoke != null && (m.Smoke.Error != null || (m.Smoke.SnapshotChecked && !m.Smoke.SnapshotOk))).ToList();
            if (fails.Count == 0) L("None.");
            foreach (var g in fails.GroupBy(m => m.LoadError != null ? "actor list: " + m.LoadError
                                               : m.Smoke.Error != null ? m.Smoke.FailStage + ": " + m.Smoke.Error : "snapshot: " + m.Smoke.SnapshotError)
                                   .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
                L($"* **{g.Count()}×** `{g.Key}` — {string.Join(", ", g.Select(m => m.Map))}");
            L();

            // UE2 level data.
            L("## UE2 level data");
            L();
            L("Read for every map: package tables, the `ULevel` export (actor list, URL, Model reference, TravelInfo — UE2 drops the");
            L("UE1 ReachSpec array, ReachSpecs are objects), every listed actor's tagged properties (UE2 tagged struct values), class");
            L("defaults, and since H3.1 the native UE2 level objects (`Unreal.Formats.Levels`: `Model` incl. sections and lightmaps,");
            L("`Polys`, `StaticMesh`, `StaticMeshInstance`, `TerrainInfo` tail, `TerrainSector`). Read = parsed to the exact export end.");
            L();
            var scans = Maps.Where(m => m.Scan != null).Select(m => m.Scan).ToList();
            L("| Map | Model | Polys | StaticMesh (map) | StaticMeshInstance | TerrainInfo | TerrainSector | Failed | BSP nodes / surfs / sections / zones | Mesh users resolved | Meshes used read | Player (join, class, Z lost, physics, floor, gap) |");
            L("|---|---|---|---|---|---|---|---|---|---|---|---|");
            string Ok(Ue2LevelScan sc, string c) => sc.ByClass.TryGetValue(c, out var v) ? v.Ok.ToString(inv) : "0";
            foreach (var m in Maps)
            {
                var sc = m.Scan;
                if (sc == null) { L($"| {m.Map} | — | — | — | — | — | — | — | — | — | — | — |"); continue; }
                var s = m.Smoke;
                string pl = s == null || s.PlayerPhysics == null ? "— (no player pawn)"
                    : $"{s.PlayerJoin ?? "—"}, {s.PlayerClass}, {(s.PlayerStartZ - s.PlayerEndZ).ToString("0", inv)}, {s.PlayerPhysics}, {s.PlayerFloor ?? "no floor"}, {(s.PlayerFloorGap < 0 ? "—" : s.PlayerFloorGap.ToString("0.00", inv))}{(s.PlayerOnFloor ? "" : " **not on a floor: " + s.PlayerNotOnFloorWhy + "**")}";
                L($"| {m.Map} | {Ok(sc, "Model")} | {Ok(sc, "Polys")} | {Ok(sc, "StaticMesh")} | {Ok(sc, "StaticMeshInstance")} | {Ok(sc, "TerrainInfo")} | {Ok(sc, "TerrainSector")} | {sc.Failed} | " +
                  $"{sc.BspNodes} / {sc.BspSurfs} / {sc.BspSections} / {sc.BspZones} | {sc.StaticMeshUsersResolved}/{sc.StaticMeshUsers} | {sc.MeshesUsedRead}/{sc.MeshesUsed} | {pl} |");
            }
            int T(string c) => scans.Sum(sc => sc.ByClass.TryGetValue(c, out var v) ? v.Ok : 0);
            L($"| **total** | {T("Model")} | {T("Polys")} | {T("StaticMesh")} | {T("StaticMeshInstance")} | {T("TerrainInfo")} | {T("TerrainSector")} | {scans.Sum(sc => sc.Failed)} | " +
              $"{scans.Sum(sc => sc.BspNodes)} / {scans.Sum(sc => sc.BspSurfs)} / {scans.Sum(sc => sc.BspSections)} / {scans.Sum(sc => sc.BspZones)} | " +
              $"{scans.Sum(sc => sc.StaticMeshUsersResolved)}/{scans.Sum(sc => sc.StaticMeshUsers)} | {scans.Sum(sc => sc.MeshesUsedRead)}/{scans.Sum(sc => sc.MeshesUsed)} | |");
            L();
            foreach (var sc in scans)
                foreach (var kv in sc.ByClass.Where(kv => kv.Value.Failed > 0))
                    L($"* {sc.Map} `{kv.Key}`: {kv.Value.Failed} failed, first `{kv.Value.FirstError}`");
            L("Player: how player 1 joined (main = the map's bIsMainPlayer pawn, fallback = spawned at a PlayerStart), the pawn's class,");
            L("Z lost between joining and the last tick, final `Physics`, what a cylinder trace MaxStepHeight + 2 down hits (BSP,");
            L("static mesh, terrain, volume…) and the gap between the feet and it.");
            L();
            L("Object counts per map:");
            L();
            L("| Map | BSP Model | Models | StaticMeshActor | StaticMeshInstance | TerrainInfo / sectors | Emitter | Volumes | ReachSpec objects | Actors not in ULevel.Actors |");
            L("|---|---|---|---|---|---|---|---|---|---|");
            int P(MapInfo m, string c) => m.Placed.TryGetValue(c, out int n) ? n : 0;
            int Volumes(MapInfo m) => m.Placed.Where(kv => kv.Key.EndsWith("Volume", StringComparison.OrdinalIgnoreCase)).Sum(kv => kv.Value);
            foreach (var m in Maps)
                L($"| {m.Map} | {(m.HasBsp ? "yes" : "no")} | {m.Models} | {P(m, "StaticMeshActor")} | {m.StaticMeshInstances} | {P(m, "TerrainInfo")} / {m.TerrainSectors} | {P(m, "Emitter")} | {Volumes(m)} | {m.ReachSpecs} | {m.Unlisted} |");
            L($"| **total** | {Maps.Count(m => m.HasBsp)} | {Maps.Sum(m => m.Models)} | {Maps.Sum(m => P(m, "StaticMeshActor"))} | {Maps.Sum(m => m.StaticMeshInstances)} | " +
              $"{Maps.Sum(m => P(m, "TerrainInfo"))} / {Maps.Sum(m => m.TerrainSectors)} | {Maps.Sum(m => P(m, "Emitter"))} | {Maps.Sum(Volumes)} | {Maps.Sum(m => m.ReachSpecs)} | {Maps.Sum(m => m.Unlisted)} |");
            L();
            L("State per placed UE2 class:");
            L();
            foreach (var (cls, missing) in Ue2Data)
            {
                int n = Maps.Sum(m => P(m, cls));
                if (n > 0) L($"* `{cls}` ×{n} ({Maps.Count(m => P(m, cls) > 0)} maps): {missing}.");
            }
            L();
            var unl = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in Maps) foreach (var kv in m.UnlistedClasses) { unl.TryGetValue(kv.Key, out int n); unl[kv.Key] = n + kv.Value; }
            if (unl.Count > 0)
            {
                L("Exports with an actor state frame that `ULevel.Actors` does not list (kept in the package, not spawned; the");
                L("smoke ignores them, as the engine does): " + string.Join(", ", unl.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(20).Select(kv => $"{kv.Key} {kv.Value}")) + ".");
                L();
            }
            int errs = Maps.Sum(m => m.ActorErrors), trail = Maps.Sum(m => m.ActorTrailing);
            L($"Listed actors whose property stream failed: {errs}; with bytes after the property terminator: {trail}.");
            L();
            var phys = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in Maps) foreach (var kv in m.Physics) { phys.TryGetValue(kv.Key, out int n); phys[kv.Key] = n + kv.Value; }
            L("Effective `Physics` of the placed actors (UE2 `EPhysics`, instance value or class default; **no actor uses PHYS_Karma /");
            L("PHYS_KarmaRagDoll** unless listed): " + string.Join(", ", phys.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")) + ".");
            L();

            // Classes across maps.
            var classMaps = new SortedDictionary<string, (int Maps, int N)>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in Maps)
                foreach (var kv in m.Placed)
                {
                    classMaps.TryGetValue(kv.Key, out var v);
                    classMaps[kv.Key] = (v.Maps + 1, v.N + kv.Value);
                }
            var byKind = classMaps.GroupBy(kv => _model.Of(kv.Key)?.Kind).ToDictionary(g => g.Key, g => g.Count());
            L("## Placed classes over all maps");
            L();
            L($"{classMaps.Count} distinct placed classes: " + string.Join(", ",
                byKind.OrderBy(k => k.Key.HasValue ? (int)k.Key.Value : 9).Select(k => $"{(k.Key.HasValue ? KindText(k.Key.Value) : "unknown")} {k.Value}")) + ".");
            L();
            L("Scaffold-only classes by placements (the porting backlog; behaviour items = functions/state functions/state code):");
            L();
            L("| Class | Package | Maps | Instances | Behaviour items |");
            L("|---|---|---|---|---|");
            foreach (var kv in classMaps.Where(kv => _model.Of(kv.Key)?.Kind == CoverageKind.ScaffoldOnly)
                                        .OrderByDescending(kv => kv.Value.N).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(80))
            {
                var cov = _model.Of(kv.Key);
                L($"| {cov.Name} | {cov.Package} | {kv.Value.Maps} | {kv.Value.N} | {cov.Items} |");
            }
            L();
            var engine = classMaps.Where(kv => _model.Of(kv.Key)?.Kind == CoverageKind.Engine).OrderByDescending(kv => kv.Value.N).ToList();
            L("Engine classes (HP.Sim, HP1 rules), by placements: " + string.Join(", ", engine.Select(kv => $"{kv.Key} ({kv.Value.N})")) + ".");
            L();
            var data = classMaps.Where(kv => _model.Of(kv.Key)?.Kind == CoverageKind.DataOnly).OrderByDescending(kv => kv.Value.N).ToList();
            L("Data-only classes, by placements: " + string.Join(", ", data.Select(kv => $"{kv.Key} ({kv.Value.N})")) + ".");
            L();
            var unknown = classMaps.Where(kv => _model.Of(kv.Key) == null).ToList();
            if (unknown.Count > 0) { L("Unknown classes: " + string.Join(", ", unknown.Select(kv => $"{kv.Key} ({kv.Value.N})")) + "."); L(); }

            var reached = new Dictionary<string, (int Maps, int Calls)>(StringComparer.Ordinal);
            foreach (var m in Maps.Where(m => m.Smoke != null))
                foreach (var kv in m.Smoke.Unported)
                {
                    reached.TryGetValue(kv.Key, out var v);
                    reached[kv.Key] = (v.Maps + 1, v.Calls + kv.Value);
                }
            L("## Unported functions reached");
            L();
            L($"{reached.Count} distinct generated stubs were called during the smoke runs. Most widespread (maps, calls):");
            L();
            foreach (var kv in reached.OrderByDescending(k => k.Value.Maps).ThenByDescending(k => k.Value.Calls).ThenBy(k => k.Key, StringComparer.Ordinal).Take(40))
                L($"* `{kv.Key}` — {kv.Value.Maps} maps, {kv.Value.Calls} calls");
            L();

            L("## Per map");
            L();
            foreach (var m in Maps)
            {
                var s = m.Smoke;
                L($"### {m.Map}");
                L();
                if (m.LoadError != null) L("LevelMap: " + m.LoadError);
                if (s != null)
                {
                    L($"Actors placed {s.PlacedActors}, after BeginPlay {s.ActorsAfterBeginPlay}, final {s.FinalActors} (spawned {s.Spawned}, destroyed {s.Destroyed}); " +
                      $"sound events {s.SoundEvents}; snapshot {(s.SnapshotChecked ? (s.SnapshotOk ? "ok" : "FAIL") + $" ({s.SnapshotBytes} bytes)" : "not checked")}.");
                    if (s.Error != null) L($"**Failed** at {s.FailStage}{(s.FailTick >= 0 ? " tick " + s.FailTick : "")}: `{s.Error}`");
                    if (s.SnapshotError != null) L($"Snapshot: `{s.SnapshotError}`");
                    if (s.Travel != null) L($"Level change requested at tick {s.TravelTick}.");
                }
                var work = m.Placed.Where(kv => _model.Of(kv.Key)?.Kind == CoverageKind.ScaffoldOnly).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(25).ToList();
                if (work.Count > 0) L("Scaffold-only placed (top 25): " + string.Join(", ", work.Select(kv => $"{kv.Key} ×{kv.Value}")) + ".");
                L();
            }
            return sb.ToString();
        }
    }
}
