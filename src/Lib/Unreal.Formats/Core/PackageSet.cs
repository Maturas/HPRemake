using System;
using System.Collections.Generic;
using System.IO;

namespace Unreal.Formats.Core
{
    /// <summary>
    /// All packages of one installed game, with lazy loading and cross-package import resolution.
    /// Mirrors the engine's package search over the Paths= folders of Default.ini.
    /// </summary>
    public sealed class PackageSet
    {
        static readonly string[] PackageExtensions = { "u", "unr", "utx", "uax", "umx", "usx", "ukx" };
        static readonly string[] KnownFolders = { "System", "Maps", "Textures", "Sounds", "Music", "StaticMeshes", "Animations" };

        public string Root { get; }
        /// <summary>Language suffix for localised package files, e.g. "eng" for AllDialog.eng_uax.</summary>
        public string Language { get; }

        readonly Dictionary<string, string> _files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Package> _loaded = new Dictionary<string, Package>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> _localisedFiles = new List<string>();
        readonly List<string> _allFiles = new List<string>();

        /// <param name="root">Game folder containing System\, Maps\, ...</param>
        /// <param name="language">Localised package suffix ("eng" in HP1). Null/"int" = base files only.</param>
        /// <param name="preferLocalised">
        /// HP1: Core.dll!appFindPackageFile builds "&lt;Pkg&gt;.&lt;lang&gt;_&lt;ext&gt;" names (Core.dll!0x541e3) — consistent with the
        /// localised file winning over the base file. **Uncertain** (call flow not fully traced, docs/analysis/HP1.md §1).
        /// </param>
        public PackageSet(string root, string language = null, bool preferLocalised = true)
        {
            Root = root;
            Language = language;
            foreach (var folder in KnownFolders)
            {
                string dir = FindDirIgnoreCase(root, folder);
                if (dir == null) continue;
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    string fn = Path.GetFileName(file);
                    int dot = fn.IndexOf('.');
                    if (dot <= 0) continue;
                    string ext = fn.Substring(dot + 1);
                    string name = fn.Substring(0, dot);
                    if (Array.IndexOf(PackageExtensions, ext.ToLowerInvariant()) >= 0)
                    {
                        _allFiles.Add(file);
                        // First folder in search order wins (System before Textures, like Default.ini Paths=).
                        if (!_files.ContainsKey(name)) _files[name] = file;
                        continue;
                    }
                    // Localised variant: <name>.<lang>_<ext>
                    int us = ext.IndexOf('_');
                    if (us > 0 && Array.IndexOf(PackageExtensions, ext.Substring(us + 1).ToLowerInvariant()) >= 0)
                    {
                        _localisedFiles.Add(file);
                        _allFiles.Add(file);
                    }
                }
            }
            if (language == null) return;
            foreach (var file in _localisedFiles)
            {
                string fn = Path.GetFileName(file);
                int dot = fn.IndexOf('.');
                string name = fn.Substring(0, dot);
                bool sameLanguage = fn.Substring(dot + 1).StartsWith(language + "_", StringComparison.OrdinalIgnoreCase);
                if (sameLanguage && (preferLocalised || !_files.ContainsKey(name)))
                    _files[name] = file;
            }
        }

        public static string FindDirIgnoreCase(string parent, string name)
        {
            if (!Directory.Exists(parent)) return null;
            foreach (var d in Directory.EnumerateDirectories(parent))
                if (string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase))
                    return d;
            return null;
        }

        /// <summary>Package names known to this set (one entry per package, localisation already chosen).</summary>
        public IEnumerable<string> PackageNames => _files.Keys;

        /// <summary>Every package file on disk, including files shadowed by a same-named package or a localised variant.</summary>
        public IReadOnlyList<string> AllPackageFiles => _allFiles;

        public string FileOf(string packageName) => _files.TryGetValue(packageName, out var f) ? f : null;

        public bool Contains(string packageName) => _files.ContainsKey(packageName);

        /// <summary>Loads (and caches) a package by name; null if it does not exist in this game.</summary>
        public Package Get(string packageName)
        {
            // Thread-safe: callers decode in parallel. _files is read-only after construction.
            if (!_files.TryGetValue(packageName, out var file)) return null;
            lock (_loaded)
            {
                if (_loaded.TryGetValue(packageName, out var p)) return p;
                p = Package.Load(file, packageName);
                _loaded[packageName] = p;
                return p;
            }
        }

        /// <summary>Drops cached packages (large maps) to bound memory during batch conversion.</summary>
        public void Unload(string packageName) { lock (_loaded) _loaded.Remove(packageName); }

        /// <summary>
        /// Resolves an object reference of <paramref name="pkg"/> to the package and export that define it.
        /// Exports resolve to themselves; imports are looked up by path and class in their package.
        /// Returns false if the defining package is missing (some HP data references absent packages).
        /// </summary>
        public bool Resolve(Package pkg, int objRef, out Package defPkg, out ExportEntry export)
        {
            defPkg = null;
            export = null;
            if (objRef == 0) return false;
            if (objRef > 0)
            {
                defPkg = pkg;
                export = pkg.Exports[objRef - 1];
                return true;
            }
            string full = pkg.ObjectPath(objRef);
            int dot = full.IndexOf('.');
            if (dot < 0) return false; // the import is a package itself
            string pkgName = full.Substring(0, dot);
            string path = full.Substring(dot + 1);
            var target = Get(pkgName);
            if (target == null) return false;
            var imp = pkg.Imports[-objRef - 1];
            export = target.FindExport(path, imp.ClassName) ?? target.FindExport(path);
            if (export == null) return false;
            defPkg = target;
            return true;
        }

        /// <summary>Resolves "Package.Group.Object" (e.g. "AllDialog.PC_Dum_Intro_01").</summary>
        public bool Resolve(string fullPath, string className, out Package defPkg, out ExportEntry export)
        {
            defPkg = null;
            export = null;
            int dot = fullPath.IndexOf('.');
            if (dot < 0) return false;
            var target = Get(fullPath.Substring(0, dot));
            if (target == null) return false;
            export = target.FindExport(fullPath.Substring(dot + 1), className);
            if (export == null) return false;
            defPkg = target;
            return true;
        }
    }
}
