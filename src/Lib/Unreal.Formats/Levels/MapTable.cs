using System;
using System.Collections.Generic;
using System.IO;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>One row of the map table (docs/analysis/HP1.md ยง5.1, work/hp1/levels/map_table.md).</summary>
    public sealed class MapRow
    {
        public string Map;
        /// <summary>Play-order index from Dobby.int "n_&lt;map&gt;" (99 = not in the table).</summary>
        public int Index = 99;
        /// <summary>hpmenu "[text] level_name_NN".</summary>
        public string LevelName = "";
        public string Title = "", SummaryTitle = "", Author = "", Song = "";
        public int Version;
        public long FileBytes;
        /// <summary>Placed actors (non-null ULevel.Actors entries).</summary>
        public int Actors;
        public int Brushes, Models, Polys, Lights, ZoneInfos, CutScenes, CutSceneLines;
        public int BspSurfs, BspZones;
        public string PlayerPawn = "";
        public string PlayerPawnName = "";
    }

    public sealed class Transition
    {
        public string Map, Actor, Kind, Target, Tag, Event, Extra;
    }

    /// <summary>Map table and level transitions, as tools/hp1/levels.py and map_table.md report them.</summary>
    public static class MapTable
    {
        /// <summary>Play order: Dobby.int [text] n_&lt;map&gt;=NN (HPMenu turns NN into level_name_NN).</summary>
        public static Dictionary<string, int> PlayOrder(GameData game)
        {
            var res = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string f = game.LocalisationFile("Dobby");
            if (f == null) return res;
            foreach (var kv in new IniFile(f).SectionOrdered("text"))
                if (kv.Key.StartsWith("n_", StringComparison.OrdinalIgnoreCase) && int.TryParse(kv.Value.Trim(), out int n))
                    res[kv.Key.Substring(2)] = n;
            return res;
        }

        public static Dictionary<int, string> LevelNames(GameData game)
        {
            var res = new Dictionary<int, string>();
            string f = game.LocalisationFile("HPMenu");
            if (f == null) return res;
            foreach (var kv in new IniFile(f).SectionOrdered("text"))
                if (kv.Key.StartsWith("level_name_", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(kv.Key.Substring("level_name_".Length), out int n))
                    res[n] = kv.Value;
            return res;
        }

        /// <summary>
        /// Builds the table row for one loaded map. The player pawn is the first placed actor whose class IsA
        /// PlayerPawn but not Camera (GameInfo.Login adopts the placed pawn in standalone, docs/analysis/HP1.md ง6).
        /// </summary>
        public static MapRow Row(LevelMap map, ClassChains chains, Dictionary<string, int> order, Dictionary<int, string> names)
        {
            var pkg = map.Package;
            var row = new MapRow { Map = map.Name, Version = pkg.Version, Actors = map.Actors.Count };
            if (File.Exists(pkg.FilePath)) row.FileBytes = new FileInfo(pkg.FilePath).Length;
            if (order != null && order.TryGetValue(map.Name, out int idx))
            {
                row.Index = idx;
                if (names != null && names.TryGetValue(idx, out var ln)) row.LevelName = ln;
            }
            foreach (var e in pkg.Exports)
            {
                switch (e.ClassName)
                {
                    case "Brush": row.Brushes++; break;
                    case "Model": row.Models++; break;
                    case "Polys": row.Polys++; break;
                    case "Light": row.Lights++; break;
                    case "ZoneInfo": case "SkyZoneInfo": case "WarpZoneInfo": row.ZoneInfos++; break;
                }
            }
            var li = map.LevelInfo?.Properties;
            if (li != null)
            {
                row.Title = li.GetString("Title", "");
                row.Song = LevelMap.RefPathOf(pkg, li.GetObject("Song")) ?? "";
            }
            if (map.Summary != null)
            {
                row.SummaryTitle = map.Summary.GetString("Title", "");
                row.Author = map.Summary.GetString("Author", "");
            }
            foreach (var a in map.Actors)
            {
                // Engine.Camera extends PlayerPawn but is a placed spectator view (Lev_Tut1 has 7), not the player.
                if (string.IsNullOrEmpty(row.PlayerPawn) && chains.IsA(pkg, a.Export.ClassRef, "PlayerPawn") &&
                    !chains.IsA(pkg, a.Export.ClassRef, "Camera"))
                {
                    row.PlayerPawn = a.ClassName;
                    row.PlayerPawnName = a.Name;
                }
                if (string.Equals(a.ClassName, "CutScene", StringComparison.OrdinalIgnoreCase)) row.CutScenes++;
            }
            foreach (var s in CutScenes.Extract(map)) row.CutSceneLines += s.Lines.Count;
            var m = map.MainModel;
            if (m != null)
            {
                row.BspSurfs = m.Surfs.Length;
                row.BspZones = m.Zones.Length;
            }
            return row;
        }

        /// <summary>TriggerChangeLevel, Teleporter URLs, TriggerGotoStoryBook and cut-scene "ChangeLevel" lines.</summary>
        public static List<Transition> Transitions(LevelMap map)
        {
            var res = new List<Transition>();
            var pkg = map.Package;
            foreach (var a in map.Actors)
            {
                var p = a.Properties;
                if (p == null) continue;
                string tag = p.GetName("Tag", "None"), ev = p.GetName("Event", "None");
                switch (a.ClassName)
                {
                    case "TriggerChangeLevel":
                        // HPBase.TriggerChangeLevel: var() string NewMapName
                        if (p.Has("NewMapName"))
                            res.Add(new Transition { Map = map.Name, Actor = a.Name, Kind = a.ClassName, Target = p.GetString("NewMapName"), Tag = tag, Event = ev });
                        break;
                    case "Teleporter":
                        {
                            string url = p.GetString("URL", "");
                            if (url.Length > 0)
                                res.Add(new Transition { Map = map.Name, Actor = a.Name, Kind = a.ClassName, Target = url, Tag = tag, Event = ev });
                            break;
                        }
                    case "TriggerGotoStoryBook":
                        // HarryPotter.TriggerGotoStoryBook: var() int StoryBookIdx; var() name TriggerToSendWhenDone
                        res.Add(new Transition
                        {
                            Map = map.Name, Actor = a.Name, Kind = a.ClassName, Target = "storybook " + p.GetInt("StoryBookIdx"),
                            Tag = tag, Event = ev, Extra = "send=" + p.GetName("TriggerToSendWhenDone", "None"),
                        });
                        break;
                }
            }
            foreach (var s in CutScenes.Extract(map))
                foreach (var l in s.Lines)
                {
                    string target = CutScenes.ChangeLevelTarget(l);
                    if (target != null)
                        res.Add(new Transition { Map = map.Name, Actor = s.ActorName, Kind = "CutScene ChangeLevel", Target = target, Tag = s.Tag, Event = s.Event, Extra = l.Property + "[" + l.Index + "]" });
                }
            return res;
        }
    }
}
