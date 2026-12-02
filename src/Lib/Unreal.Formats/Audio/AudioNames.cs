using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Unreal.Formats.Audio
{
    /// <summary>
    /// Output naming shared by the converter, the tests and later tools, identical to the Python reference
    /// (tools/hp1/assetlib.py out_dir_name / safe_name, tools/hp1/sounds.py and music.py), so converted files line
    /// up with work\hp1\sounds*, music*.
    /// </summary>
    public static class AudioNames
    {
        static readonly string[] PlainExtensions = { ".u", ".uax", ".umx", ".utx", ".unr", ".usx", ".ukx" };

        /// <summary>
        /// Folder for one package file: its stem; localised files keep the extension (AllDialog.eng_uax →
        /// AllDialog_eng_uax); a stem shared by several files gets the extension appended (AllDialog.uax → AllDialog_uax).
        /// </summary>
        public static string PackageDirName(string file, IEnumerable<string> allPackageFiles)
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            string ext = Path.GetExtension(file);
            if (Array.IndexOf(PlainExtensions, ext.ToLowerInvariant()) < 0)
                return Path.GetFileName(file).Replace('.', '_');
            int n = 0;
            foreach (var f in allPackageFiles)
                if (string.Equals(Path.GetFileNameWithoutExtension(f), stem, StringComparison.OrdinalIgnoreCase)) n++;
            return n > 1 ? stem + "_" + ext.Substring(1) : stem;
        }

        /// <summary>Music file name: the export name when it equals the package file stem, else "&lt;stem&gt;__&lt;path&gt;".</summary>
        public static string MusicName(string packageFile, string exportName, string exportPath)
        {
            string stem = Path.GetFileNameWithoutExtension(packageFile);
            return SafeName(string.Equals(exportName, stem, StringComparison.OrdinalIgnoreCase) ? exportName : stem + "__" + exportPath);
        }

        /// <summary>Replaces characters that are invalid in Windows file names with '_'.</summary>
        public static string SafeName(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) sb.Append("<>:\"/\\|?*".IndexOf(c) >= 0 ? '_' : c);
            return sb.ToString();
        }

        /// <summary>Case-insensitive duplicates get "__1", "__2", ... in order of appearance.</summary>
        public static List<string> UniqueNames(IEnumerable<string> names)
        {
            var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var outp = new List<string>();
            foreach (var n in names)
            {
                if (used.TryGetValue(n, out int k)) { used[n] = k + 1; outp.Add(n + "__" + (k + 1)); }
                else { used[n] = 0; outp.Add(n); }
            }
            return outp;
        }
    }
}
