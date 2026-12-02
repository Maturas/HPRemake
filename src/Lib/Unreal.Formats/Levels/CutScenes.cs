using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    public sealed class CutSceneSlot
    {
        public string Property;
        public int Index;
        /// <summary>Referenced actor as "Map.ActorName" (CutCast.actorName / CutLoc.locName).</summary>
        public string Actor;
        public string Alias;
    }

    public sealed class CutSceneLine
    {
        /// <summary>Property name, e.g. "Cast0Script".</summary>
        public string Property;
        public int Index;
        public string Text;
        /// <summary>First word, lower-case (the command: sleep, moveto, waitfor, cue, ...).</summary>
        public string Command
        {
            get
            {
                var t = Text.Trim();
                int sp = t.IndexOfAny(new[] { ' ', '\t' });
                return (sp < 0 ? t : t.Substring(0, sp)).ToLowerInvariant();
            }
        }
    }

    /// <summary>A placed cut-scene script actor (HPBase.CutScene and relatives) with its string-array script.</summary>
    public sealed class CutSceneScript
    {
        public string ActorName, ClassName, Tag, Event;
        /// <summary>Bool properties the instance sets (bLevelLoadStarts, bTouchStarts, ...).</summary>
        public List<KeyValuePair<string, bool>> Flags = new List<KeyValuePair<string, bool>>();
        public List<CutSceneSlot> Cast = new List<CutSceneSlot>();
        public List<CutSceneSlot> Locs = new List<CutSceneSlot>();
        public List<CutSceneLine> Lines = new List<CutSceneLine>();
    }

    /// <summary>
    /// Extracts the in-map cut-scene scripts, as tools/hp1/cutscenes.py does: HPBase.CutScene keeps its script in
    /// string arrays Cast0Script[40] .. Cast6Script[40] (HPBase CutScene.uc lines 76-82), actors in
    /// "CutCast Cast[12]" and named locations in "CutLoc Locs[40]". A line is every string property whose name
    /// contains "Script", "Line" or "Action"; lines are ordered by property name, then array index.
    /// </summary>
    public static class CutScenes
    {
        public static readonly string[] ScriptClasses = { "CutScene", "CutScriptII", "Conversation", "CutScript" };

        public static bool IsScriptClass(string cls)
        {
            foreach (var c in ScriptClasses)
                if (string.Equals(c, cls, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static List<CutSceneScript> Extract(LevelMap map)
        {
            // Export order (as tools/hp1/cutscenes.py), not ULevel.Actors order.
            var actors = new List<PlacedActor>();
            foreach (var a in map.Actors)
                if (IsScriptClass(a.ClassName) && a.Properties != null) actors.Add(a);
            actors.Sort((x, y) => x.Export.Index.CompareTo(y.Export.Index));
            var res = new List<CutSceneScript>();
            foreach (var a in actors) res.Add(Extract(a));
            return res;
        }

        public static CutSceneScript Extract(PlacedActor a)
        {
            var p = a.Properties;
            var pkg = a.Package;
            var s = new CutSceneScript
            {
                ActorName = a.Name,
                ClassName = a.ClassName,
                Tag = p.GetName("Tag", "None"),
                Event = p.GetName("Event", "None"),
            };
            foreach (var t in p.Tags)
            {
                if (t.Type == PropertyType.Bool && t.Name.StartsWith("b", StringComparison.Ordinal))
                    s.Flags.Add(new KeyValuePair<string, bool>(t.Name, t.BoolValue));
                else if (t.Type == PropertyType.Struct && (Eq(t.Name, "Cast") || Eq(t.Name, "Locs")))
                {
                    // Struct values are SerializeBin in declaration order (docs/analysis/HP1.md §3):
                    // CutCast { actor actorName; string alias; ... }, CutLoc { actor locName; string alias; } (HPBase CutScene.uc 44-58).
                    var r = new UReader(pkg.Data, t.ValueOffset, t.ValueOffset + t.Size);
                    var slot = new CutSceneSlot { Property = t.Name, Index = t.ArrayIndex };
                    slot.Actor = LevelMap.RefPathOf(pkg, r.Index());
                    slot.Alias = r.FString();
                    (Eq(t.Name, "Cast") ? s.Cast : s.Locs).Add(slot);
                }
                else if ((t.Type == PropertyType.Str || t.Type == PropertyType.String) &&
                         (t.Name.Contains("Script") || t.Name.Contains("Line") || t.Name.Contains("Action")))
                {
                    var r = new UReader(pkg.Data, t.ValueOffset, t.ValueOffset + t.Size);
                    s.Lines.Add(new CutSceneLine { Property = t.Name, Index = t.ArrayIndex, Text = r.FString() });
                }
            }
            s.Cast.Sort((x, y) => x.Index.CompareTo(y.Index));
            s.Locs.Sort((x, y) => x.Index.CompareTo(y.Index));
            s.Lines.Sort((x, y) =>
            {
                int c = string.CompareOrdinal(x.Property, y.Property);
                return c != 0 ? c : x.Index.CompareTo(y.Index);
            });
            return s;
        }

        static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Readable text in the layout of tools/hp1/cutscenes.py.</summary>
        public static string Format(IEnumerable<CutSceneScript> scripts)
        {
            var sb = new StringBuilder();
            foreach (var s in scripts)
            {
                sb.Append("=== ").Append(s.ClassName).Append(' ').Append(s.ActorName)
                  .Append("  Tag=").Append(s.Tag).Append(" Event=").Append(s.Event);
                foreach (var f in s.Flags) sb.Append(' ').Append(f.Key).Append('=').Append(f.Value ? "True" : "False");
                sb.Append('\n');
                foreach (var c in s.Cast) sb.Append("  Cast[").Append(c.Index).Append("] = ").Append(c.Actor).Append(" alias=").Append(c.Alias).Append('\n');
                foreach (var c in s.Locs) sb.Append("  Locs[").Append(c.Index).Append("] = ").Append(c.Actor).Append(" alias=").Append(c.Alias).Append('\n');
                foreach (var l in s.Lines)
                    sb.Append("  ").Append((l.Index == 0 ? l.Property : l.Property + "[" + l.Index + "]").PadRight(22))
                      .Append(' ').Append(l.Text).Append('\n');
            }
            return sb.ToString();
        }

        static readonly Regex ChangeLevelCmd = new Regex(@"^\s*changelevel\s+(\S+)", RegexOptions.IgnoreCase);

        /// <summary>Target of a "ChangeLevel &lt;map&gt;" script line, or null.</summary>
        public static string ChangeLevelTarget(CutSceneLine line)
        {
            var m = ChangeLevelCmd.Match(line.Text);
            return m.Success ? m.Groups[1].Value : null;
        }
    }
}
