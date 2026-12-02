using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;

namespace HP.Convert.Commands
{
    /// <summary>
    /// Maps: actors.json (class, name, common props), bsp.glb (visible BSP surfaces, one material per texture),
    /// cutscenes.txt per map; map_table.csv, transitions.csv, levels_summary.csv, bsp_summary.csv,
    /// actor_class_totals.csv and report.txt. Every Model/Polys export is parsed and must end exactly at its export end.
    /// </summary>
    public sealed class LevelsCommand : ICommand
    {
        public string Name => "levels";
        public string Description => "maps: actors.json, bsp.glb, cutscenes.txt; map table, transitions, BSP/lightmap stats";
        public int Order => 60;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public int Run(ConvertContext ctx)
        {
            var sw = Stopwatch.StartNew();
            var game = ctx.Game;
            var set = game.Packages;
            string outDir = ctx.Dir("levels");
            var chains = new ClassChains(set);
            var defaults = new StockActorDefaults(chains);
            var textures = new PackageTextureInfo(set);
            var enums = ActorEnums.Load(set);
            var order = MapTable.PlayOrder(game);
            var names = MapTable.LevelNames(game);

            var mapFiles = set.AllPackageFiles
                .Where(f => string.Equals(Path.GetExtension(f), ".unr", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (!string.IsNullOrEmpty(ctx.Only))
                mapFiles = mapFiles.Where(f => Path.GetFileName(f).IndexOf(ctx.Only, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            int failures = 0, mapsOk = 0;
            int modelsOk = 0, modelsBad = 0, polysOk = 0, polysBad = 0, actorErrors = 0, actorsTotal = 0;
            long lightmapsTotal = 0, lightBitsTotal = 0, zonesTotal = 0, glbTris = 0, glbPolys = 0;
            int cutActors = 0, cutLines = 0, duplicateSlots = 0, movers = 0, moverPolyCount = 0;
            var classTotals = new Dictionary<string, int>(StringComparer.Ordinal);
            var rows = new List<MapRow>();
            var transitions = new List<Transition>();
            var bspRows = new List<string>();
            var flagHist = new Dictionary<uint, int>();
            var problems = new List<string>();
            var cmdCensus = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var file in mapFiles)
            {
                string mapName = Package.PackageNameFromFile(file);
                try
                {
                    var pkg = set.Get(mapName) ?? Package.Load(file);
                    var map = LevelMap.Load(pkg);
                    string mdir = Path.Combine(outDir, map.Name);
                    Directory.CreateDirectory(mdir);
                    int mapFailures = 0;

                    if (map.Level.Leftover != 0) { problems.Add($"{map.Name}: ULevel leftover {map.Level.Leftover}"); mapFailures++; }

                    // ---- actors: tag streams must end at the export end and decode structurally ----
                    var actorSet = new HashSet<int>(map.Actors.Select(a => a.Export.Ref));
                    int stackExports = pkg.Exports.Count(e => e.HasStack && e.ClassName != "Model" && e.ClassName != "Polys");
                    int stackNotInLevel = pkg.Exports.Count(e => e.HasStack && e.ClassName != "Model" && e.ClassName != "Polys" && !actorSet.Contains(e.Ref));
                    if (stackNotInLevel != 0 || stackExports != map.Actors.Count)
                    {
                        problems.Add($"{map.Name}: {map.Actors.Count} level actors vs {stackExports} RF_HasStack exports ({stackNotInLevel} not in ULevel.Actors)");
                        mapFailures++;
                    }
                    duplicateSlots += map.DuplicateActorSlots;
                    int mapActorErrors = 0;
                    foreach (var a in map.Actors)
                    {
                        actorsTotal++;
                        classTotals[a.ClassName] = classTotals.TryGetValue(a.ClassName, out var c) ? c + 1 : 1;
                        if (a.Properties == null) { mapActorErrors++; problems.Add($"{map.Name}.{a.Name}: {a.Error}"); continue; }
                        if (a.TrailingBytes != 0) { mapActorErrors++; problems.Add($"{map.Name}.{a.Name}: {a.TrailingBytes} bytes after properties"); }
                        var errs = PropertyCheck.Validate(a.Properties, a.Export.SerialOffset + a.Export.SerialSize);
                        mapActorErrors += errs.Count;
                        foreach (var er in errs.Take(3)) problems.Add($"{map.Name}.{a.Name}: {er}");
                    }
                    actorErrors += mapActorErrors;
                    mapFailures += mapActorErrors;

                    // ---- every Model / Polys ----
                    foreach (var e in pkg.ExportsOfClass("Model"))
                    {
                        try
                        {
                            var m = Model.Read(pkg, e);
                            if (m.Leftover != 0) throw new UFormatException($"leftover {m.Leftover}");
                            modelsOk++;
                        }
                        catch (Exception ex) { modelsBad++; mapFailures++; problems.Add($"{map.Name}.{e.Path} Model: {ex.Message}"); }
                    }
                    foreach (var e in pkg.ExportsOfClass("Polys"))
                    {
                        try
                        {
                            var p = Polys.Read(pkg, e);
                            if (p.Leftover != 0) throw new UFormatException($"leftover {p.Leftover}");
                            polysOk++;
                        }
                        catch (Exception ex) { polysBad++; mapFailures++; problems.Add($"{map.Name}.{e.Path} Polys: {ex.Message}"); }
                    }

                    // ---- main BSP ----
                    var model = map.MainModel;
                    if (model != null)
                    {
                        lightmapsTotal += model.LightMaps.Length;
                        lightBitsTotal += model.LightBits.Length;
                        zonesTotal += model.Zones.Length;
                        var (maskBytes, outOfRange, overlap, maskCount) = LightMapData.Check(model);
                        if (maskBytes != model.LightBits.Length || outOfRange != 0 || overlap != 0)
                        {
                            problems.Add($"{map.Name}: lightmap masks {maskBytes} bytes vs LightBits {model.LightBits.Length}, out of range {outOfRange}, overlap {overlap}");
                            mapFailures++;
                        }
                        foreach (var s in model.Surfs) flagHist[s.PolyFlags] = flagHist.TryGetValue(s.PolyFlags, out var fc) ? fc + 1 : 1;
                        bspRows.Add(string.Join(",", map.Name, model.Export.Name, model.Export.SerialSize, model.Points.Length, model.Nodes.Length,
                            model.Surfs.Length, model.Zones.Length, model.LightMaps.Length, model.LightBits.Length, model.Leaves.Length,
                            model.Lights.Length, maskCount, model.Vectors.Length, model.Verts.Length, model.Bounds.Length, model.LeafHulls.Length));

                        var polys = BspGeometry.Build(model, textures);
                        var moverPolys = new List<BspPolygon>();
                        foreach (var a in map.Actors)
                            if (a.Properties != null && chains.IsA(pkg, a.Export.ClassRef, "Mover"))
                            {
                                var mp = BrushGeometry.Build(map, a, textures);
                                moverPolys.AddRange(mp);
                                movers++;
                                if (BrushTransform.Of(a).HasSheer) problems.Add($"{map.Name}.{a.Name}: mover brush has shear (not applied)");
                            }
                        var glb = new BspGlb();
                        File.WriteAllBytes(Path.Combine(mdir, "bsp.glb"), glb.Build(polys, map.Name, moverPolys));
                        moverPolyCount += moverPolys.Count;
                        glbTris += glb.TriangleCount;
                        glbPolys += glb.PolygonCount;
                    }

                    // ---- cut scenes ----
                    var scripts = CutScenes.Extract(map);
                    if (scripts.Count > 0)
                        File.WriteAllText(Path.Combine(mdir, "cutscenes.txt"), CutScenes.Format(scripts), new UTF8Encoding(false));
                    foreach (var s in scripts)
                    {
                        if (string.Equals(s.ClassName, "CutScene", StringComparison.OrdinalIgnoreCase)) cutActors++;
                        cutLines += s.Lines.Count;
                        foreach (var l in s.Lines)
                        {
                            string cmd = l.Command;
                            cmdCensus[cmd] = cmdCensus.TryGetValue(cmd, out var cc) ? cc + 1 : 1;
                        }
                    }

                    // ---- actors.json, table rows ----
                    WriteActorsJson(Path.Combine(mdir, "actors.json"), map, defaults, enums);
                    var row = MapTable.Row(map, chains, order, names);
                    rows.Add(row);
                    transitions.AddRange(MapTable.Transitions(map));

                    ctx.Log($"{map.Name,-18} v{pkg.Version} actors={map.Actors.Count,5} models={row.Models,5} surfs={row.BspSurfs,5} zones={row.BspZones,3} " +
                            $"lightmaps={model?.LightMaps.Length ?? 0,5} cutscenes={row.CutScenes,3} pawn={row.PlayerPawn} errors={mapFailures}");
                    failures += mapFailures;
                    if (mapFailures == 0) mapsOk++;
                    set.Unload(mapName);
                }
                catch (Exception ex)
                {
                    ctx.Fail(mapName, ex);
                    problems.Add($"{mapName}: {ex.GetType().Name}: {ex.Message}");
                    failures++;
                }
            }

            // ---- tables ----
            using (var w = new StreamWriter(Path.Combine(outDir, "map_table.csv"), false, new UTF8Encoding(false)))
            {
                w.WriteLine("index,map,level_name,title,summary_title,author,song,kb,version,actors,brushes,models,polys,lights,zoneinfos,bsp_surfs,bsp_zones,cutscenes,cutscene_lines,player_pawn,player_pawn_actor");
                foreach (var r in rows.OrderBy(r => r.Index).ThenBy(r => r.Map, StringComparer.OrdinalIgnoreCase))
                    w.WriteLine(string.Join(",", r.Index.ToString("00", Inv), r.Map, Csv(r.LevelName), Csv(r.Title), Csv(r.SummaryTitle), Csv(r.Author), Csv(r.Song),
                        (r.FileBytes / 1024).ToString(Inv), r.Version, r.Actors, r.Brushes, r.Models, r.Polys, r.Lights, r.ZoneInfos, r.BspSurfs, r.BspZones,
                        r.CutScenes, r.CutSceneLines, r.PlayerPawn, r.PlayerPawnName));
            }
            using (var w = new StreamWriter(Path.Combine(outDir, "transitions.csv"), false, new UTF8Encoding(false)))
            {
                w.WriteLine("map,actor,kind,target,tag,event,extra");
                foreach (var t in transitions)
                    w.WriteLine(string.Join(",", t.Map, t.Actor, Csv(t.Kind), Csv(t.Target), Csv(t.Tag), Csv(t.Event), Csv(t.Extra)));
            }
            using (var w = new StreamWriter(Path.Combine(outDir, "bsp_summary.csv"), false, new UTF8Encoding(false)))
            {
                w.WriteLine("map,model,bytes,points,nodes,surfs,zones,lightmaps,lightbits_bytes,leaves,light_refs,light_masks,vectors,verts,bounds,leafhulls");
                foreach (var l in bspRows) w.WriteLine(l);
            }
            using (var w = new StreamWriter(Path.Combine(outDir, "actor_class_totals.csv"), false, new UTF8Encoding(false)))
            {
                w.WriteLine("class,count");
                foreach (var kv in classTotals.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal))
                    w.WriteLine($"{kv.Key},{kv.Value}");
            }
            using (var w = new StreamWriter(Path.Combine(outDir, "surface_flags.csv"), false, new UTF8Encoding(false)))
            {
                w.WriteLine("poly_flags_hex,names,surfaces");
                foreach (var kv in flagHist.OrderByDescending(k => k.Value))
                    w.WriteLine($"0x{kv.Key:X8},{Csv(PolyFlags.Describe(kv.Key))},{kv.Value}");
            }

            // ---- report ----
            var rep = new List<string>
            {
                $"levels: {mapsOk}/{mapFiles.Count} maps clean, {actorsTotal} actors ({actorErrors} property errors, {duplicateSlots} repeated ULevel.Actors slots skipped)",
                $"models: {modelsOk} parse exactly, {modelsBad} failed; polys: {polysOk} parse exactly, {polysBad} failed",
                $"main BSP: {lightmapsTotal} lightmap entries, {lightBitsTotal} LightBits bytes, {zonesTotal} zones; glb: {glbPolys} polygons ({moverPolyCount} from {movers} movers), {glbTris} triangles",
                $"cutscenes: {cutActors} CutScene actors, {cutLines} script lines",
                $"BSP textures: {textures.Known.Count} distinct, {textures.Known.Count(t => !t.Found)} unresolved ({string.Join(" ", textures.Known.Where(t => !t.Found).Select(t => t.Path).Take(8))}), " +
                    $"{textures.Known.Count(t => t.Found && Math.Abs(t.DrawScale - 1f) > 1e-6)} with DrawScale != 1",
                "actor classes: " + string.Join(", ", new[] { "Light", "Mover", "Trigger", "CutScene", "Brush", "PlayerStart" }
                    .Select(c => $"{c} {(classTotals.TryGetValue(c, out var n) ? n : 0)}")),
                "cutscene commands: " + string.Join(", ", cmdCensus.OrderByDescending(k => k.Value).Take(25).Select(k => $"{k.Key} {k.Value}")),
                $"transitions: {transitions.Count}; time {sw.Elapsed.TotalSeconds:0.0}s",
            };
            File.WriteAllLines(Path.Combine(outDir, "report.txt"), rep.Concat(new[] { "", "problems:" }).Concat(problems.Count == 0 ? new[] { "(none)" } : problems));
            foreach (var l in rep) ctx.Report(l);
            foreach (var p in problems.Take(20)) ctx.Log("PROBLEM " + p);
            return failures;
        }

        static string Csv(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        static void WriteActorsJson(string path, LevelMap map, IActorDefaults defaults, ActorEnums enums)
        {
            using var fs = File.Create(path);
            using var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            w.WriteString("map", map.Name);
            w.WriteNumber("version", map.Package.Version);
            w.WriteString("url", map.Level.Url.ToString());
            w.WriteString("mainModel", map.Level.ModelRef > 0 ? map.Package.Exports[map.Level.ModelRef - 1].Name : null);
            w.WriteNumber("reachSpecs", map.Level.ReachSpecs.Length);
            w.WriteNumber("duplicateActorSlots", map.DuplicateActorSlots);
            w.WriteString("defaultsNote", "Common props not listed in an actor's 'explicit' come from the stock Engine.Actor/Engine.Light " +
                "defaults only; game-class defaults (Mesh, DrawType, collision of e.g. Harry) need the Script area's typed decoder.");
            w.WriteStartArray("actors");
            foreach (var a in map.Actors)
            {
                var info = ActorInfo.From(a, defaults);
                w.WriteStartObject();
                w.WriteString("name", a.Name);
                w.WriteString("class", a.ClassName);
                w.WriteNumber("levelIndex", a.LevelIndex);
                Vec(w, "location", info.Location.X, info.Location.Y, info.Location.Z);
                w.WriteStartArray("rotation"); w.WriteNumberValue(info.Rotation.Pitch); w.WriteNumberValue(info.Rotation.Yaw); w.WriteNumberValue(info.Rotation.Roll); w.WriteEndArray();
                Num(w, "drawScale", info.DrawScale);
                w.WriteString("tag", info.Tag);
                w.WriteString("event", info.Event);
                w.WriteString("group", info.Group);
                Num(w, "collisionRadius", info.CollisionRadius);
                Num(w, "collisionHeight", info.CollisionHeight);
                w.WriteBoolean("hidden", info.bHidden);
                w.WriteString("drawType", EnumNames.Name(enums.DrawType, info.DrawType));
                w.WriteString("style", EnumNames.Name(enums.Style, info.Style));
                if (info.Mesh != null) w.WriteString("mesh", info.Mesh);
                if (info.Texture != null) w.WriteString("texture", info.Texture);
                if (info.Skin != null) w.WriteString("skin", info.Skin);
                if (info.IsLight)
                {
                    w.WriteStartObject("light");
                    w.WriteString("type", EnumNames.Name(enums.LightType, info.LightType));
                    w.WriteString("effect", EnumNames.Name(enums.LightEffect, info.LightEffect));
                    w.WriteNumber("brightness", info.LightBrightness);
                    w.WriteNumber("hue", info.LightHue);
                    w.WriteNumber("saturation", info.LightSaturation);
                    w.WriteNumber("radius", info.LightRadius);
                    w.WriteEndObject();
                }
                w.WriteStartArray("explicit");
                foreach (var x in info.Explicit.OrderBy(x => x, StringComparer.Ordinal)) w.WriteStringValue(x);
                w.WriteEndArray();
                if (a.Properties != null)
                {
                    w.WriteStartObject("props");
                    foreach (var t in a.Properties.Tags) WriteProp(w, a.Package, t);
                    w.WriteEndObject();
                }
                if (a.Error != null) w.WriteString("error", a.Error);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        static void Vec(Utf8JsonWriter w, string name, float x, float y, float z)
        {
            w.WriteStartArray(name); NumV(w, x); NumV(w, y); NumV(w, z); w.WriteEndArray();
        }

        /// <summary>A float as a JSON number; non-finite values (HP2 Ch3Diffindo has an infinite float property) as the
        /// strings "Infinity", "-Infinity", "NaN" (JSON has no such numbers).</summary>
        static void NumV(Utf8JsonWriter w, float v)
        {
            if (float.IsFinite(v)) w.WriteNumberValue(v);
            else w.WriteStringValue(float.IsNaN(v) ? "NaN" : v > 0 ? "Infinity" : "-Infinity");
        }

        static void Num(Utf8JsonWriter w, string key, float v) { w.WritePropertyName(key); NumV(w, v); }

        /// <summary>Instance properties whose layout follows from the tag alone; other structs/arrays as {struct,size}.</summary>
        static void WriteProp(Utf8JsonWriter w, Package pkg, PropertyTag t)
        {
            string key = t.ArrayIndex == 0 ? t.Name : $"{t.Name}[{t.ArrayIndex}]";
            var r = new UReader(pkg.Data, t.ValueOffset, t.ValueOffset + t.Size);
            switch (t.Type)
            {
                case PropertyType.Byte: w.WriteNumber(key, r.U8()); break;
                case PropertyType.Int: w.WriteNumber(key, r.I32()); break;
                case PropertyType.Float: Num(w, key, r.F32()); break;
                case PropertyType.Bool: w.WriteBoolean(key, t.BoolValue); break;
                case PropertyType.Name: w.WriteString(key, pkg.NameAt(r.Index())); break;
                case PropertyType.Object:
                case PropertyType.Class: w.WriteString(key, LevelMap.RefPathOf(pkg, r.Index()) ?? "None"); break;
                case PropertyType.Str:
                case PropertyType.String: w.WriteString(key, r.FString()); break;
                case PropertyType.Struct when (t.StructName == "Vector") && t.Size == 12:
                    Vec(w, key, r.F32(), r.F32(), r.F32()); break;
                case PropertyType.Struct when (t.StructName == "Rotator") && t.Size == 12:
                    w.WriteStartArray(key); w.WriteNumberValue(r.I32()); w.WriteNumberValue(r.I32()); w.WriteNumberValue(r.I32()); w.WriteEndArray(); break;
                default:
                    w.WriteStartObject(key);
                    w.WriteString("type", t.StructName ?? t.Type.ToString());
                    w.WriteNumber("size", t.Size);
                    w.WriteEndObject();
                    break;
            }
        }
    }
}
