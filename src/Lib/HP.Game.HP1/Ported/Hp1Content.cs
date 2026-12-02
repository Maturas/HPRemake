using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HP.Sim;
using Unreal.Formats.Audio;
using Unreal.Formats.Core;

namespace HP.Game.HP1
{
    /// <summary>
    /// Dialog content the HP1 dialog code reads (HPBase.baseDialog.FindDialog / DeliverDialog): the subtitle text
    /// (<c>Localize("all", ID, "HPdialog")</c>) and the voice sound <c>AllDialog.&lt;ID&gt;</c> with the duration the native
    /// AActor::execGetSoundDuration (Engine.dll!0x10baa0) returns for it (USound::GetDuration → FSoundData::GetPeriod,
    /// Engine.dll!0x7ec40). Durations drive cut-scene timing, so they are part of the simulation: they always come from
    /// the game's own English AllDialog package (handover §4.4: sizes the simulation reads must not depend on the loaded
    /// language). Texts may be swapped by a language overlay (presentation-only effect: the subtitle string).
    /// </summary>
    public interface IDialogSource
    {
        /// <summary>Core.Object.Localize("all", id, "HPdialog").</summary>
        string LocalizeDialog(string id);

        /// <summary>
        /// DynamicLoadObject("AllDialog."$id, class'Sound'): false when the package has no such sound (the script then
        /// gets None). <paramref name="duration"/> = GetSoundDuration(sound) as the float the native returns.
        /// </summary>
        bool TryGetDialogSound(string id, out ObjRef sound, out float duration);
    }

    /// <summary>
    /// <see cref="IDialogSource"/> over the installed HP1 data: System\hpdialog.eng (language first, then .int, like the
    /// engine's Localize) and the AllDialog sound package as resolved by <see cref="PackageSet"/> (AllDialog.eng_uax wins
    /// over AllDialog.uax with language "eng", PackageSet notes). Thread-safe, lazily loaded, cached per instance.
    /// </summary>
    public sealed class PackageDialogSource : IDialogSource
    {
        readonly GameData _game;
        readonly object _lock = new object();
        IniFile _text;
        Package _sounds;
        Dictionary<string, ExportEntry> _soundByName;
        readonly Dictionary<string, float> _durations = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        public PackageDialogSource(GameData game) { _game = game ?? throw new ArgumentNullException(nameof(game)); }

        void Load()
        {
            if (_soundByName != null) return;
            string file = _game.LocalisationFile("HPdialog");
            _text = file != null ? new IniFile(file) : null;
            _soundByName = new Dictionary<string, ExportEntry>(StringComparer.OrdinalIgnoreCase);
            if (_game.Packages.Contains("AllDialog"))
            {
                _sounds = _game.Packages.Get("AllDialog");
                // DynamicLoadObject("AllDialog.<ID>") finds a top-level object of the package (outer = the package);
                // FName comparison is case-insensitive.
                foreach (var e in _sounds.Exports)
                    if (e.Outer == 0 && string.Equals(e.ClassName, "Sound", StringComparison.OrdinalIgnoreCase) && !_soundByName.ContainsKey(e.Name))
                        _soundByName[e.Name] = e;
            }
        }

        public string LocalizeDialog(string id)
        {
            lock (_lock)
            {
                Load();
                string v = _text?.Get("all", id);
                // Localize of a missing key: the engine returns a marker string (**uncertain**: exact UE1 format not read
                // from Core.dll; only reached for script typos).
                return v ?? $"<?{_game.Language}?HPdialog.all.{id}?>";
            }
        }

        public bool TryGetDialogSound(string id, out ObjRef sound, out float duration)
        {
            lock (_lock)
            {
                Load();
                sound = ObjRef.None;
                duration = 0f;
                if (string.IsNullOrEmpty(id) || !_soundByName.TryGetValue(id, out var e)) return false;
                sound = new ObjRef("AllDialog." + e.Name);
                if (!_durations.TryGetValue(e.Name, out duration))
                {
                    // FSoundData::GetPeriod computes on the x87 and the native stores a float (USound+0x60).
                    duration = (float)Sound.Read(_sounds, e).StoredDuration;
                    _durations[e.Name] = duration;
                }
                return true;
            }
        }
    }

    /// <summary>
    /// Per-world HP1 content services that are not actors (dialog data, navigation network). Attach once after loading a level
    /// (<see cref="Hp1Classes.LoadLevel"/> does it). Content is not part of snapshots: a restored world needs the same
    /// attachment, which <see cref="Hp1Classes.LoadLevel"/> also provides for the world a snapshot is restored into.
    /// </summary>
    public static class Hp1Content
    {
        static readonly ConditionalWeakTable<World, IDialogSource> _dialog = new ConditionalWeakTable<World, IDialogSource>();

        /// <summary>Fallback for worlds without an attachment (e.g. hand-built test worlds); may stay null.</summary>
        public static IDialogSource DefaultDialog;

        public static void AttachDialog(World w, IDialogSource source)
        {
            lock (_dialog)
            {
                _dialog.Remove(w);
                if (source != null) _dialog.Add(w, source);
            }
        }

        public static IDialogSource DialogOf(World w)
        {
            if (w == null) return DefaultDialog;
            lock (_dialog) return _dialog.TryGetValue(w, out var s) ? s : DefaultDialog;
        }

        static readonly ConditionalWeakTable<World, NavGraph> _nav = new ConditionalWeakTable<World, NavGraph>();

        public static void AttachNav(World w, NavGraph g)
        {
            lock (_nav)
            {
                _nav.Remove(w);
                if (g != null) _nav.Add(w, g);
            }
        }

        /// <summary>The level's navigation network (null when not attached: path natives then find nothing).</summary>
        public static NavGraph NavOf(World w)
        {
            if (w == null) return null;
            lock (_nav) return _nav.TryGetValue(w, out var g) ? g : null;
        }

        static readonly ConditionalWeakTable<GameData, PackageDialogSource> _perGame = new ConditionalWeakTable<GameData, PackageDialogSource>();

        /// <summary>One shared dialog source per installed game (the AllDialog package is parsed once).</summary>
        public static IDialogSource DialogFor(GameData game)
        {
            lock (_perGame) return _perGame.GetValue(game, g => new PackageDialogSource(g));
        }
    }
}
