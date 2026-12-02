using System;
using System.IO;

namespace Unreal.Formats.Core
{
    public enum GameId { HP1 = 1, HP2 = 2, HP3 = 3 }

    /// <summary>One original game's installed data: root folder, package set and localisation lookup.</summary>
    public sealed class GameData
    {
        public GameId Game { get; }
        public string Root { get; }
        public PackageSet Packages { get; }
        /// <summary>Language suffix of localisation files (HP1: "eng"; HP2/HP3: "int").</summary>
        public string Language { get; }

        public GameData(GameId game, string root, string language = null)
        {
            Game = game;
            Root = root;
            Language = language ?? (game == GameId.HP1 ? "eng" : "int");
            Packages = new PackageSet(root, Language == "int" ? null : Language);
        }

        public string SystemDir => PackageSet.FindDirIgnoreCase(Root, "System");

        /// <summary>
        /// Localisation file for a section owner, e.g. ("HPdialog") → System\hpdialog.eng if present, else .int.
        /// Matches the engine's Localize(section, key, package) lookup order (language first, then int).
        /// </summary>
        public string LocalisationFile(string name)
        {
            string sys = SystemDir;
            if (sys == null) return null;
            foreach (var ext in new[] { Language, "int" })
            {
                if (ext == null) continue;
                string candidate = Path.Combine(sys, name + "." + ext);
                if (File.Exists(candidate)) return candidate;
                foreach (var f in Directory.EnumerateFiles(sys, "*." + ext))
                    if (string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase))
                        return f;
            }
            return null;
        }
    }
}
