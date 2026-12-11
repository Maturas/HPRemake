using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Unreal.Formats.Core;
using Unreal.Formats.Script;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>Kinds of assets the catalog lists.</summary>
    public enum AssetKind { Texture, Sound, Music, Mesh, Font, Map }

    /// <summary>One asset export in a package file (shadowed and localised files included, like the M0 converter).</summary>
    public sealed class AssetEntry
    {
        public AssetKind Kind;
        /// <summary>Package file on disk.</summary>
        public string File;
        /// <summary>Package name used for import resolution (file stem).</summary>
        public string Package;
        public int ExportIndex;
        public string ClassName;
        /// <summary>Dotted path inside the package ("Skins.skharryTex0").</summary>
        public string Path;
        /// <summary>"Package.Path" — also the cache key; for shadowed files the file name is appended.</summary>
        public string Key;
        public string Group => Path.IndexOf('.') > 0 ? Path.Substring(0, Path.LastIndexOf('.')) : "";
        public string Name => Path.IndexOf('.') >= 0 ? Path.Substring(Path.LastIndexOf('.') + 1) : Path;
        public override string ToString() => Key;
    }

    /// <summary>
    /// The game's content as the remake sees it (handover §4.2 "one conversion library, two content sources").
    /// This implementation reads the player's own original files at runtime through Unreal.Formats; a baked cache can
    /// implement the same interface later.
    /// </summary>
    public interface IContentSource
    {
        GameData Game { get; }
        /// <summary>Typed class defaults (built on first use; thread-safe through <see cref="WithClasses{T}"/>).</summary>
        T WithClasses<T>(Func<ClassRegistry, T> f);
        TextureFactory Textures { get; }
        AudioFactory Audio { get; }
        MeshFactory Meshes { get; }
        FontFactory Fonts { get; }
    }

    /// <summary>
    /// <see cref="IContentSource"/> over an installed HP1 (<c>&lt;repo&gt;\HP1</c> by default; override with the
    /// command line <c>-hp1 &lt;dir&gt;</c> or the environment variable HPREMAKE_HP1).
    /// Threading: package parsing and decoding run on worker threads; object-graph lookups that touch lazily built
    /// dictionaries inside Unreal.Formats (Package.FindExport, ClassRegistry) are serialised by <see cref="Sync"/>;
    /// Unity objects are created on the main thread only (the factories' Get* methods).
    /// </summary>
    public sealed class GameContentSource : IContentSource, IDisposable
    {
        public GameData Game { get; }
        public TextureFactory Textures { get; }
        public AudioFactory Audio { get; }
        public MeshFactory Meshes { get; }
        public FontFactory Fonts { get; }

        /// <summary>Guards Package.FindExport/PackageSet.Resolve (lazy, unsynchronised dictionaries) and the ClassRegistry.</summary>
        public readonly object Sync = new object();

        ClassRegistry _classes;
        readonly ConcurrentDictionary<string, Package> _filePackages = new ConcurrentDictionary<string, Package>(StringComparer.OrdinalIgnoreCase);
        List<AssetEntry> _catalog;

        public GameContentSource(string hp1Root) : this(hp1Root, GameId.HP1) { }

        /// <summary>A source over the install of <paramref name="game"/> (HP1, or HP2 — the same KW-UE1 formats, package v79).</summary>
        public GameContentSource(string root, GameId game)
        {
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"{game} data folder not found: {root}");
            Game = new GameData(game, root);
            Textures = new TextureFactory(this);
            Audio = new AudioFactory(this);
            Meshes = new MeshFactory(this);
            Fonts = new FontFactory(this);
            // HP1 skeletal meshes use up to 9 bones per vertex (M0: max_influences 9); Unity's default is 4.
            QualitySettings.skinWeights = SkinWeights.Unlimited;
        }

        static GameContentSource _shared;

        /// <summary>Process-wide source over the default HP1 folder (null when the data is absent).</summary>
        public static GameContentSource Shared
        {
            get
            {
                if (_shared == null)
                {
                    string root = FindHp1Root();
                    if (root != null) _shared = new GameContentSource(root);
                }
                return _shared;
            }
        }

        static GameContentSource _sharedHp2;

        /// <summary>
        /// Process-wide source over the HP2 (Chamber of Secrets, PC) install (null when absent): <see cref="FindHp2Root"/>.
        /// Not the original (launcher): HP2 is the second game the remake reads.
        /// </summary>
        public static GameContentSource SharedHp2
        {
            get
            {
                if (_sharedHp2 == null)
                {
                    string root = FindHp2Root();
                    if (root != null) _sharedHp2 = new GameContentSource(root, GameId.HP2);
                }
                return _sharedHp2;
            }
        }

        /// <summary>The shared source of a game (HP1, HP2 or HP3; null when the data is absent).</summary>
        public static GameContentSource For(GameId game) =>
            game == GameId.HP3 ? SharedHp3 : game == GameId.HP2 ? SharedHp2 : game == GameId.HP1 ? Shared : null;

        static GameContentSource _sharedHp3;

        /// <summary>
        /// Process-wide source over the HP3 (Prisoner of Azkaban, PC) install (null when absent): <see cref="FindHp3Root"/>.
        /// HP3 is KW-UE2 (packages v99–v129): levels are built by <see cref="Ue2LevelBuilder"/> (H3.3).
        /// </summary>
        public static GameContentSource SharedHp3
        {
            get
            {
                if (_sharedHp3 == null)
                {
                    string root = FindHp3Root();
                    if (root != null) _sharedHp3 = new GameContentSource(root, GameId.HP3);
                }
                return _sharedHp3;
            }
        }

        /// <summary>The HP3 install folder chosen on the launcher's data-location screen (GameSettings.GameDataPaths "hp3pc").</summary>
        public static string ConfiguredHp3Root
        {
            get => _configuredHp3;
            set { if (!string.Equals(_configuredHp3, value, StringComparison.OrdinalIgnoreCase)) { _configuredHp3 = value; _sharedHp3 = null; } }
        }
        static string _configuredHp3;

        /// <summary>An HP3 install: a folder with Maps\ and System\.</summary>
        public static bool IsHp3Install(string dir) => IsHp2Install(dir);

        /// <summary>HP3 root: -hp3 &lt;dir&gt;, else HPREMAKE_HP3, else the launcher's saved folder, else an "HP3" install folder walking up.</summary>
        public static string FindHp3Root()
        {
            if (!AutoDiscovery) return IsHp3Install(ConfiguredHp3Root) ? ConfiguredHp3Root : null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], "-hp3", StringComparison.OrdinalIgnoreCase) && IsHp3Install(args[i + 1]))
                    return args[i + 1];
            string env = Environment.GetEnvironmentVariable("HPREMAKE_HP3");
            if (IsHp3Install(env)) return env;
            if (IsHp3Install(ConfiguredHp3Root)) return ConfiguredHp3Root;
            for (var d = new DirectoryInfo(Application.dataPath); d != null; d = d.Parent)
            {
                string c = System.IO.Path.Combine(d.FullName, "HP3");
                if (IsHp3Install(c)) return c;
            }
            return null;
        }

        /// <summary>The HP2 install folder chosen on the launcher's data-location screen (GameSettings.GameDataPaths "hp2pc").</summary>
        public static string ConfiguredHp2Root
        {
            get => _configuredHp2;
            set { if (!string.Equals(_configuredHp2, value, StringComparison.OrdinalIgnoreCase)) { _configuredHp2 = value; _sharedHp2 = null; } }
        }
        static string _configuredHp2;

        /// <summary>An HP2 install: a folder with Maps\ and System\ (the disc image folder alone does not count).</summary>
        public static bool IsHp2Install(string dir) =>
            !string.IsNullOrEmpty(dir) && Directory.Exists(System.IO.Path.Combine(dir, "Maps")) && Directory.Exists(System.IO.Path.Combine(dir, "System"));

        /// <summary>
        /// HP2 root: -hp2 &lt;dir&gt;, else HPREMAKE_HP2, else the launcher's saved folder, else walking up from the
        /// project/player folder: work\hp2\install (our extraction of the disc, H2.0), then an "HP2" folder that is an install.
        /// </summary>
        public static string FindHp2Root()
        {
            if (!AutoDiscovery) return IsHp2Install(ConfiguredHp2Root) ? ConfiguredHp2Root : null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], "-hp2", StringComparison.OrdinalIgnoreCase) && IsHp2Install(args[i + 1]))
                    return args[i + 1];
            string env = Environment.GetEnvironmentVariable("HPREMAKE_HP2");
            if (IsHp2Install(env)) return env;
            if (IsHp2Install(ConfiguredHp2Root)) return ConfiguredHp2Root;
            for (var d = new DirectoryInfo(Application.dataPath); d != null; d = d.Parent)
            {
                string c = System.IO.Path.Combine(d.FullName, "work", "hp2", "install");
                if (IsHp2Install(c)) return c;
                c = System.IO.Path.Combine(d.FullName, "HP2");
                if (IsHp2Install(c)) return c;
            }
            return null;
        }

        /// <summary>Not the original (launcher, owner 2026-11-13): the HP1 folder the player chose on the launcher's
        /// data-location screen (GameSettings.GameDataPaths), used after -hp1 and HPREMAKE_HP1.</summary>
        public static string ConfiguredHp1Root;

        /// <summary>False (automation -nodata): only <see cref="ConfiguredHp1Root"/> counts (no -hp1, environment or folder search).</summary>
        public static bool AutoDiscovery = true;

        /// <summary>Automation (-nodata): forget the shared source and stop searching for the HP1 folder.</summary>
        public static void DisableDiscovery() { AutoDiscovery = false; _shared = null; _sharedHp2 = null; _sharedHp3 = null; }

        /// <summary>
        /// HP1 root: -hp1 &lt;dir&gt; on the command line, else HPREMAKE_HP1, else the first "HP1" folder (with System\)
        /// found walking up from the project/player folder.
        /// </summary>
        public static string FindHp1Root()
        {
            if (!AutoDiscovery) return ConfiguredHp1Root != null && Directory.Exists(System.IO.Path.Combine(ConfiguredHp1Root, "System")) ? ConfiguredHp1Root : null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], "-hp1", StringComparison.OrdinalIgnoreCase) && Directory.Exists(args[i + 1]))
                    return args[i + 1];
            string env = Environment.GetEnvironmentVariable("HPREMAKE_HP1");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            if (ConfiguredHp1Root != null && Directory.Exists(System.IO.Path.Combine(ConfiguredHp1Root, "System"))) return ConfiguredHp1Root;
            for (var d = new DirectoryInfo(Application.dataPath); d != null; d = d.Parent)
            {
                string c = System.IO.Path.Combine(d.FullName, "HP1");
                if (Directory.Exists(System.IO.Path.Combine(c, "System"))) return c;
            }
            return null;
        }

        // ------------------------------------------------------------------------------------------------
        // Packages and resolution

        /// <summary>Package by name (the file the engine would load).</summary>
        public Package GetPackage(string name) => Game.Packages.Get(name);

        /// <summary>Package of a specific file (shadowed/localised files get their own instance).</summary>
        public Package GetPackageFile(string file, string packageName)
        {
            if (string.Equals(Game.Packages.FileOf(packageName), file, StringComparison.OrdinalIgnoreCase))
                return Game.Packages.Get(packageName);
            return _filePackages.GetOrAdd(file, f => Package.Load(f, packageName));
        }

        /// <summary>"Package.Group.Name" (optionally of a class) → defining package and export.</summary>
        public bool TryResolve(string fullPath, string className, out Package pkg, out ExportEntry export)
        {
            pkg = null;
            export = null;
            if (string.IsNullOrEmpty(fullPath)) return false;
            int dot = fullPath.IndexOf('.');
            if (dot <= 0) return false;
            var p = Game.Packages.Get(fullPath.Substring(0, dot)); // has its own lock (and parses outside ours)
            if (p == null) return false;
            lock (Sync)
            {
                string path = fullPath.Substring(dot + 1);
                export = (className != null ? p.FindExport(path, className) : null) ?? p.FindExport(path);
            }
            if (export == null) return false;
            pkg = p;
            return true;
        }

        /// <summary>Object reference of <paramref name="from"/> → defining package and export.</summary>
        public bool TryResolve(Package from, int objRef, out Package pkg, out ExportEntry export)
        {
            if (objRef > 0) { pkg = from; export = from.Exports[objRef - 1]; return true; }
            if (objRef == 0) { pkg = null; export = null; return false; }
            // Preload the target package outside the lock (parsing is slow), then resolve inside it.
            string full = from.ObjectPath(objRef);
            int dot = full.IndexOf('.');
            if (dot > 0) Game.Packages.Get(full.Substring(0, dot));
            lock (Sync) return Game.Packages.Resolve(from, objRef, out pkg, out export);
        }

        /// <summary>Runs <paramref name="f"/> with the class registry under the content lock.</summary>
        public T WithClasses<T>(Func<ClassRegistry, T> f)
        {
            lock (Sync)
            {
                if (_classes == null) _classes = ClassRegistry.Load(Game);
                return f(_classes);
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Catalog

        static readonly HashSet<string> MeshClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SkeletalMesh", "LodMesh", "Mesh", "VertMesh" };

        /// <summary>
        /// Every texture/sound/music/font export of every package file (incl. shadowed/localised files, as the M0
        /// converter counts them), meshes of the packages the engine loads (PackageSet names), and the maps.
        /// </summary>
        public IReadOnlyList<AssetEntry> Catalog
        {
            get
            {
                if (_catalog != null) return _catalog;
                var list = new List<AssetEntry>();
                var files = new List<string>(Game.Packages.AllPackageFiles);
                files.Sort(StringComparer.OrdinalIgnoreCase);
                var perFile = new List<AssetEntry>[files.Count];
                Parallel.For(0, files.Count, i =>
                {
                    var f = files[i];
                    var l = new List<AssetEntry>();
                    try
                    {
                        string name = Package.PackageNameFromFile(f);
                        bool primary = string.Equals(Game.Packages.FileOf(name), f, StringComparison.OrdinalIgnoreCase);
                        var pkg = GetPackageFile(f, name);
                        if (f.EndsWith(".unr", StringComparison.OrdinalIgnoreCase) && primary)
                            l.Add(new AssetEntry { Kind = AssetKind.Map, File = f, Package = name, ExportIndex = -1, ClassName = "Level", Path = name, Key = name });
                        foreach (var e in pkg.Exports)
                        {
                            AssetKind kind;
                            if (Unreal.Formats.Textures.Texture.IsTextureClass(e.ClassName)) kind = AssetKind.Texture;
                            else if (e.ClassName == "Sound" && e.SerialSize > 0) kind = AssetKind.Sound;
                            else if (e.ClassName == "Music" && e.SerialSize > 0) kind = AssetKind.Music;
                            else if (e.ClassName == "Font") kind = AssetKind.Font;
                            else if (MeshClasses.Contains(e.ClassName) && primary) kind = AssetKind.Mesh;
                            else continue;
                            string key = name + "." + e.Path + (primary ? "" : " [" + System.IO.Path.GetFileName(f) + "]");
                            l.Add(new AssetEntry { Kind = kind, File = f, Package = name, ExportIndex = e.Index, ClassName = e.ClassName, Path = e.Path, Key = key });
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"[Content] catalog {f}: {ex.Message}");
                    }
                    perFile[i] = l;
                });
                foreach (var l in perFile) if (l != null) list.AddRange(l);
                _catalog = list;
                return _catalog;
            }
        }

        public IEnumerable<AssetEntry> CatalogOf(AssetKind kind)
        {
            foreach (var e in Catalog) if (e.Kind == kind) yield return e;
        }

        public (Package pkg, ExportEntry export) Open(AssetEntry entry)
        {
            var pkg = GetPackageFile(entry.File, entry.Package);
            return (pkg, entry.ExportIndex >= 0 ? pkg.Exports[entry.ExportIndex] : null);
        }

        /// <summary>Destroys every Unity object the factories created (textures, clips, meshes, materials).</summary>
        public void ClearUnityObjects()
        {
            Textures.Clear();
            Audio.Clear();
            Meshes.Clear();
            Fonts.Clear();
            MaterialLibrary.Clear();
        }

        /// <summary>Drops a map package from the package cache (bounds memory during the tour).</summary>
        public void UnloadPackage(string name) => Game.Packages.Unload(name);

        public void Dispose() => ClearUnityObjects();
    }

    /// <summary>Destroys a Unity object in edit and play mode.</summary>
    public static class UnityObjects
    {
        public static void Destroy(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
