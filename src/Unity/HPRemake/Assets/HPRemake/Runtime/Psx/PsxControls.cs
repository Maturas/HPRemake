using System;
using System.Collections.Generic;
using Psx.Vm;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HPRemake.Psx
{
    /// <summary>
    /// U2 (owner 2026-11-19): the PS1 games' pad as a rebindable action map (keyboard and gamepad), replacing the fixed
    /// keys of PsxScene.ReadPad. Defaults = the keys that were fixed before (arrows/WASD d-pad, Space ✕, E/Ctrl □, Q ○,
    /// R △, Z L1, C R1, Enter Start, Backspace Select; the gamepad's buttons by position). The analog left stick is read
    /// directly (not rebindable). Single player (no PS1 co-op, owner 2026-11-18): every keyboard and gamepad drive it.
    /// Not the original: the PS1 had no remapping. Scheme names match HPRemake.Game.GameplayControls.
    /// </summary>
    public sealed class PsxControls : IDisposable
    {
        public const string KeyboardMouseScheme = "KeyboardMouse";
        public const string GamepadScheme = "Gamepad";

        public InputActionAsset Asset { get; }
        public InputActionMap Map { get; }
        readonly List<(InputAction action, uint bit)> _buttons = new List<(InputAction, uint)>();

        /// <summary>Every pad button, in menu order.</summary>
        public IEnumerable<InputAction> Rebindable { get { foreach (var b in _buttons) yield return b.action; } }

        const string Kbm = KeyboardMouseScheme, Pad = GamepadScheme;

        public PsxControls()
        {
            Asset = ScriptableObject.CreateInstance<InputActionAsset>();
            Asset.name = "HPRemake PS1 pad";
            Asset.AddControlScheme(Kbm).WithRequiredDevice("<Keyboard>").WithOptionalDevice("<Mouse>");
            Asset.AddControlScheme(Pad).WithRequiredDevice("<Gamepad>");
            Map = Asset.AddActionMap("PS1 pad");
            Add("D-pad up", PadBit.Up, "<Gamepad>/dpad/up", "<Keyboard>/upArrow", "<Keyboard>/w");
            Add("D-pad down", PadBit.Down, "<Gamepad>/dpad/down", "<Keyboard>/downArrow", "<Keyboard>/s");
            Add("D-pad left", PadBit.Left, "<Gamepad>/dpad/left", "<Keyboard>/leftArrow", "<Keyboard>/a");
            Add("D-pad right", PadBit.Right, "<Gamepad>/dpad/right", "<Keyboard>/rightArrow", "<Keyboard>/d");
            Add("Cross", PadBit.Cross, "<Gamepad>/buttonSouth", "<Keyboard>/space");
            Add("Square", PadBit.Square, "<Gamepad>/buttonWest", "<Keyboard>/e", "<Keyboard>/leftCtrl");
            Add("Circle", PadBit.Circle, "<Gamepad>/buttonEast", "<Keyboard>/q");
            Add("Triangle", PadBit.Triangle, "<Gamepad>/buttonNorth", "<Keyboard>/r");
            Add("L1", PadBit.L1, "<Gamepad>/leftShoulder", "<Keyboard>/z");
            Add("R1", PadBit.R1, "<Gamepad>/rightShoulder", "<Keyboard>/c");
            Add("L2", PadBit.L2, "<Gamepad>/leftTrigger");
            Add("R2", PadBit.R2, "<Gamepad>/rightTrigger");
            Add("Start", PadBit.Start, "<Gamepad>/start", "<Keyboard>/enter");
            Add("Select", PadBit.Select, "<Gamepad>/select", "<Keyboard>/backspace");

            // Stable binding ids (override JSON is matched by id): MD5 of "action/n", as GameplayControls.
            var counts = new Dictionary<string, int>();
            for (int i = 0; i < Map.bindings.Count; i++)
            {
                var b = Map.bindings[i];
                counts.TryGetValue(b.action ?? "", out int n);
                counts[b.action ?? ""] = n + 1;
                using (var md5 = System.Security.Cryptography.MD5.Create())
                    b.id = new Guid(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes($"hpremake.ps1pad/{b.action}/{n}")));
                Map.ChangeBinding(i).To(b);
            }
        }

        void Add(string name, uint bit, string pad, params string[] keys)
        {
            var a = Map.AddAction(name, InputActionType.Button);
            foreach (var k in keys) a.AddBinding(k, groups: Kbm);
            // A keyboard-only button with no default key still gets a free keyboard slot to bind (L2, R2).
            if (keys.Length == 0) a.AddBinding("", groups: Kbm);
            a.AddBinding(pad, groups: Pad);
            _buttons.Add((a, bit));
        }

        public void Enable() => Asset.Enable();

        public string SaveOverrides() => Asset.SaveBindingOverridesAsJson();

        public void LoadOverrides(string json)
        {
            Asset.RemoveAllBindingOverrides();
            if (!string.IsNullOrEmpty(json)) Asset.LoadBindingOverridesFromJson(json);
        }

        /// <summary>The pad bits held now.</summary>
        public uint Held()
        {
            uint bits = 0;
            foreach (var (a, bit) in _buttons) if (a.IsPressed()) bits |= bit;
            return bits;
        }

        public void Dispose()
        {
            Asset.Disable();
            if (Application.isPlaying) UnityEngine.Object.Destroy(Asset); else UnityEngine.Object.DestroyImmediate(Asset);
        }
    }
}
