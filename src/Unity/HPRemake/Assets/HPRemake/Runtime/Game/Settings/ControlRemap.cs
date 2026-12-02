using System;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Psx;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HPRemake.Game
{
    /// <summary>
    /// U2 (owner 2026-11-19): one game's rebindable action map for the controls page and its checks — the PC games'
    /// <see cref="GameplayControls"/> or the PS1 games' <see cref="PsxControls"/>. Not the original (the games' own
    /// key pages are replaced, FB1119 L68).
    /// </summary>
    public sealed class ControlLayout : IDisposable
    {
        public string GameId { get; }
        public bool IsPs1 { get; }
        public InputActionAsset Asset { get; }
        public IReadOnlyList<InputAction> Actions { get; }
        public IReadOnlyList<string> Schemes { get; }
        readonly GameplayControls _pc;
        readonly PsxControls _ps1;

        public ControlLayout(string gameId)
        {
            GameId = gameId;
            IsPs1 = GameSettings.IsPs1Game(gameId);
            if (IsPs1) { _ps1 = new PsxControls(); Asset = _ps1.Asset; Actions = _ps1.Rebindable.ToList(); }
            else { _pc = new GameplayControls(); Asset = _pc.Asset; Actions = _pc.Rebindable.ToList(); }
            Schemes = new[] { GameplayControls.KeyboardMouseScheme, GameplayControls.GamepadScheme };
        }

        public void Load(string json) { if (_pc != null) _pc.LoadOverrides(json); else _ps1.LoadOverrides(json); }
        public string Save() => _pc != null ? _pc.SaveOverrides() : _ps1.SaveOverrides();

        public void Dispose() { _pc?.Dispose(); _ps1?.Dispose(); }

        /// <summary>One binding row of the page: action, binding index, its label.</summary>
        public struct Slot { public InputAction Action; public int Index; public string Label; public string Scheme; }

        /// <summary>Every rebindable binding of <paramref name="scheme"/> (composite parts included, composite heads not).</summary>
        public IEnumerable<Slot> Slots(string scheme)
        {
            foreach (var a in Actions)
                for (int i = 0; i < a.bindings.Count; i++)
                {
                    var b = a.bindings[i];
                    if (b.isComposite || b.groups == null || !b.groups.Contains(scheme)) continue;
                    yield return new Slot { Action = a, Index = i, Scheme = scheme, Label = b.isPartOfComposite ? $"{a.name} ({b.name})" : a.name };
                }
        }

        static string Norm(string path) => string.IsNullOrEmpty(path) ? null : path.Trim().ToLowerInvariant();

        /// <summary>Control path → the actions bound to it in <paramref name="scheme"/>.</summary>
        public Dictionary<string, SortedSet<string>> ByControl(string scheme)
        {
            var map = new Dictionary<string, SortedSet<string>>();
            foreach (var s in Slots(scheme))
            {
                string p = Norm(s.Action.bindings[s.Index].effectivePath);
                if (p == null) continue;
                if (!map.TryGetValue(p, out var set)) map[p] = set = new SortedSet<string>(StringComparer.Ordinal);
                set.Add(s.Action.name);
            }
            return map;
        }

        /// <summary>"path|actionA|actionB" for every pair of different actions on one control.</summary>
        public HashSet<string> Pairs(string scheme)
        {
            var pairs = new HashSet<string>();
            foreach (var kv in ByControl(scheme))
            {
                var acts = kv.Value.ToArray();
                for (int i = 0; i < acts.Length; i++)
                    for (int j = i + 1; j < acts.Length; j++) pairs.Add($"{kv.Key}|{acts[i]}|{acts[j]}");
            }
            return pairs;
        }

        /// <summary>
        /// Conflicts: two different actions on one control in <paramref name="scheme"/>, except the overlaps the default
        /// layout has on purpose (the originals' DefUser.ini: Space jumps and cycles the duel spell, the right mouse button
        /// jumps and boosts the broom, …; each is read in a different situation). Returns (control, actions).
        /// </summary>
        public List<Conflict> Conflicts(string scheme)
        {
            HashSet<string> defaults;
            using (var d = new ControlLayout(GameId)) defaults = d.Pairs(scheme);
            var found = new Dictionary<string, SortedSet<string>>();
            foreach (var pair in Pairs(scheme))
            {
                if (defaults.Contains(pair)) continue;
                var parts = pair.Split('|');
                if (!found.TryGetValue(parts[0], out var set)) found[parts[0]] = set = new SortedSet<string>(StringComparer.Ordinal);
                set.Add(parts[1]);
                set.Add(parts[2]);
            }
            return found.Select(kv => new Conflict { Control = kv.Key, Scheme = scheme, Actions = kv.Value.ToList() }).ToList();
        }

        public List<Conflict> AllConflicts() => Schemes.SelectMany(Conflicts).ToList();

        /// <summary>The other actions a slot conflicts with (empty when none).</summary>
        public static List<string> PartnersOf(Slot s, IEnumerable<Conflict> conflicts)
        {
            string p = Norm(s.Action.bindings[s.Index].effectivePath);
            var l = new List<string>();
            if (p == null) return l;
            foreach (var c in conflicts)
                if (c.Scheme == s.Scheme && c.Control == p && c.Actions.Contains(s.Action.name))
                    l.AddRange(c.Actions.Where(a => a != s.Action.name));
            return l;
        }

        public struct Conflict
        {
            public string Control, Scheme;
            public List<string> Actions;
            public override string ToString() => $"{InputControlPath.ToHumanReadableString(Control, InputControlPath.HumanReadableStringOptions.OmitDevice)}: {string.Join(", ", Actions)}";
        }
    }
}
