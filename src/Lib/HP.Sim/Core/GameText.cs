using System;
using System.Collections.Generic;
using Unreal.Formats.Audio;
using Unreal.Formats.Core;

namespace HP.Sim
{
    /// <summary>
    /// Game content the ported script reads at run time that is not an actor: localized text (Core.Object.Localize) and
    /// sound objects by path (DynamicLoadObject(path, class'Sound')) with the duration the native GetSoundDuration returns
    /// (USound::GetDuration → FSoundData::GetPeriod, stored as float). Durations drive cut-scene timing, so they are part of
    /// the simulation and always come from the game's own packages. H2.2 (shared by HP2; HP1's dialog source delegates here).
    /// </summary>
    public interface IGameText
    {
        /// <summary>Core.Object.Localize(Section, Key, PackageName): the value, or the engine's "&lt;?lang?File.Section.Key?&gt;"
        /// marker when the file or key is missing.</summary>
        string Localize(string section, string key, string file);

        /// <summary>DynamicLoadObject(path, class'Sound'): false when no such sound exists (the script then gets None).</summary>
        bool TryGetSound(string path, out ObjRef sound, out float duration);
    }

    /// <summary>
    /// <see cref="IGameText"/> over an installed game: localisation files through <see cref="GameData.LocalisationFile"/>
    /// (language first, then .int; a file name may carry a sub-folder, e.g. HP2's "Cutscenes\00001PrivetIntro"), sounds from
    /// the packages of <see cref="GameData.Packages"/>. Thread-safe, lazily loaded, cached per instance.
    /// </summary>
    public sealed class PackageGameText : IGameText
    {
        readonly GameData _game;
        readonly object _lock = new object();
        readonly Dictionary<string, IniFile> _files = new Dictionary<string, IniFile>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Dictionary<string, ExportEntry>> _sounds = new Dictionary<string, Dictionary<string, ExportEntry>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, float> _durations = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        public PackageGameText(GameData game) { _game = game ?? throw new ArgumentNullException(nameof(game)); }

        public string Localize(string section, string key, string file)
        {
            lock (_lock)
            {
                if (!_files.TryGetValue(file ?? "", out var ini))
                {
                    string path = string.IsNullOrEmpty(file) ? null : _game.LocalisationFile(file);
                    ini = path != null ? new IniFile(path) : null;
                    _files[file ?? ""] = ini;
                }
                string v = ini?.Get(section, key);
                // Missing key: the engine returns a marker string (**uncertain**: exact UE1 format not read from Core.dll;
                // HP2's CutScriptDisk.load and CutScene.CreateThreads test for "<?").
                return v ?? $"<?{_game.Language}?{file}.{section}.{key}?>";
            }
        }

        public bool TryGetSound(string path, out ObjRef sound, out float duration)
        {
            sound = ObjRef.None;
            duration = 0f;
            if (string.IsNullOrEmpty(path)) return false;
            int dot = path.IndexOf('.');
            if (dot <= 0) return false;
            string pkgName = path.Substring(0, dot), rest = path.Substring(dot + 1);
            lock (_lock)
            {
                if (!_sounds.TryGetValue(pkgName, out var byPath))
                {
                    byPath = new Dictionary<string, ExportEntry>(StringComparer.OrdinalIgnoreCase);
                    if (_game.Packages.Contains(pkgName))
                    {
                        var pkg = _game.Packages.Get(pkgName);
                        foreach (var e in pkg.Exports)
                        {
                            if (!string.Equals(e.ClassName, "Sound", StringComparison.OrdinalIgnoreCase)) continue;
                            // FName comparison is case-insensitive; the first export of a path wins (object lookup order).
                            string key = e.Outer == 0 ? e.Name : pkg.Exports[e.Outer - 1].Name + "." + e.Name;
                            if (!byPath.ContainsKey(key)) byPath[key] = e;
                        }
                    }
                    _sounds[pkgName] = byPath;
                }
                if (!byPath.TryGetValue(rest, out var exp))
                {
                    // "Pkg.Name" also finds Name inside a group of Pkg: HP2's AllDialog keeps its lines in group "Int"
                    // (the trace hears AllDialog.Int.PC_Nar_PrivetIntro_57 for DynamicLoadObject("AllDialog.PC_Nar_…")).
                    // **uncertain**: which match wins when several groups hold the name — the first export here.
                    if (rest.IndexOf('.') >= 0) return false;
                    foreach (var kv in byPath)
                        if (kv.Key.EndsWith("." + rest, StringComparison.OrdinalIgnoreCase)) { exp = kv.Value; rest = kv.Key; break; }
                    if (exp == null) return false;
                }
                string full = pkgName + "." + rest;
                sound = new ObjRef(full);
                if (!_durations.TryGetValue(full, out duration))
                {
                    duration = (float)Sound.Read(_game.Packages.Get(pkgName), exp).StoredDuration;
                    _durations[full] = duration;
                }
                return true;
            }
        }
    }

    public sealed partial class World
    {
        /// <summary>Text and sound content for the ported script (H2.2). Null in hand-built worlds: Localize then returns the
        /// missing-key marker and no sound is found. Not part of snapshots (content, re-attached with the level).</summary>
        public IGameText GameText;

        /// <summary>HP2 spline following for Engine.Pawn (H2.2; attached by HP.Game.HP2's level loader, null otherwise).</summary>
        public Engine.IKwV79Splines KwSplines;

        /// <summary>Core.Object.Localize through <see cref="GameText"/>.</summary>
        public string Localize(string section, string key, string file) =>
            GameText != null ? GameText.Localize(section, key, file) : $"<?int?{file}.{section}.{key}?>";
    }
}
