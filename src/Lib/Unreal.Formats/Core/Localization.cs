using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Unreal.Formats.Core
{
    /// <summary>
    /// Reader for Unreal .int/.eng/... localisation files and .ini files: [Section] key=value, ';' comments.
    /// Files are UTF-16 (BOM) or Latin-1. Keys are case-insensitive like the engine's Localize().
    /// </summary>
    public sealed class IniFile
    {
        public string Path { get; }
        readonly Dictionary<string, Dictionary<string, string>> _sections =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Sections with duplicate keys kept in order (e.g. Paths=... lines in Default.ini).</summary>
        readonly Dictionary<string, List<KeyValuePair<string, string>>> _ordered =
            new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);

        public IniFile(string path) : this(path, File.ReadAllBytes(path)) { }

        public IniFile(string path, byte[] bytes)
        {
            Path = path;
            string text = Decode(bytes);
            string section = "";
            foreach (var raw in text.Split('\n'))
            {
                string full = raw.TrimEnd('\r');
                string line = full.Trim();
                if (line.Length == 0 || line[0] == ';') continue;
                if (line[0] == '[' && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2);
                    continue;
                }
                int eq = full.IndexOf('=');
                if (eq < 0 || full.Substring(0, eq).Trim().Length == 0) continue;
                string key = full.Substring(0, eq).Trim();
                // The value is everything after '=' up to the line end, spaces included: the engine's config reader
                // (FConfigCacheIni::Read) does not trim it, and dialog subtitles (hpdialog.int/.eng) end in spaces.
                string value = full.Substring(eq + 1);
                if (!_sections.TryGetValue(section, out var dict))
                {
                    dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    _sections[section] = dict;
                    _ordered[section] = new List<KeyValuePair<string, string>>();
                }
                dict[key] = value; // later duplicates win, like GConfig
                _ordered[section].Add(new KeyValuePair<string, string>(key, value));
            }
        }

        public static string Decode(byte[] b)
        {
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            return Encoding.GetEncoding(28591).GetString(b);
        }

        public IEnumerable<string> Sections => _sections.Keys;

        public string Get(string section, string key, string def = null) =>
            _sections.TryGetValue(section, out var d) && d.TryGetValue(key, out var v) ? v : def;

        public IReadOnlyDictionary<string, string> Section(string section) =>
            _sections.TryGetValue(section, out var d) ? d : new Dictionary<string, string>();

        public IReadOnlyList<KeyValuePair<string, string>> SectionOrdered(string section) =>
            _ordered.TryGetValue(section, out var l) ? l : new List<KeyValuePair<string, string>>();
    }
}
