using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// Co-op gather triggers (owner decision 2026-11-19, docs/specs/coop-rules.md §8; not the original): while a party
    /// member is frozen at a party trigger, every other local player's view shows "Teleport to &lt;name&gt; [key]" with his own
    /// binding of the remappable action "Co-op: teleport to waiting player" (GameplayControls.CoopTeleport). Pressing it
    /// sends the teleport button with the player's input frame; the simulation does the teleport (World.CoopSync), so it
    /// is the same on every machine.
    /// </summary>
    public sealed partial class GameUi
    {
        readonly Dictionary<LocalPlayer, Label> _teleportPrompts = new Dictionary<LocalPlayer, Label>();

        /// <summary>The prompt label of a local player's view (tests).</summary>
        public Label TeleportPromptOf(LocalPlayer p) => _teleportPrompts.TryGetValue(p, out var l) ? l : null;

        /// <summary>Character names by slot (PLAN: Harry, Ron, Hermione; in HP1/HP2 Ron and Hermione play Harry).</summary>
        static readonly string[] SlotNames = { "Harry", "Ron", "Hermione" };

        internal static string CoopSlotName(int slot) => slot >= 0 && slot < SlotNames.Length ? SlotNames[slot] : $"player {slot + 1}";

        void UpdateTeleportPrompt(LocalPlayer p, VisualElement root)
        {
            if (!_teleportPrompts.TryGetValue(p, out var l) || l.parent != root)
            {
                l = new Label { name = $"teleport-p{p.LocalIndex + 1}", pickingMode = PickingMode.Ignore,
                    style = { position = Position.Absolute, left = 0, right = 0, bottom = Length.Percent(18), unityTextAlign = TextAnchor.MiddleCenter,
                              color = new Color(1f, 0.95f, 0.75f, 0.95f), fontSize = 18, unityFontStyleAndWeight = FontStyle.Bold,
                              display = DisplayStyle.None } };
                root.Add(l);
                _teleportPrompts[p] = l;
            }
            int target = Session != null && Session.LoadingTravel == null ? Session.CoopTeleportTargetSlot(p.Slot) : -1;
            if (target < 0) { l.style.display = DisplayStyle.None; return; }
            l.text = $"Teleport to {CoopSlotName(target)} [{TeleportKeyOf(p)}]";
            l.style.display = DisplayStyle.Flex;
        }

        static string TeleportKeyOf(LocalPlayer p)
        {
            var a = p.Controls?.CoopTeleport;
            if (a == null) return "?";
            string s = string.IsNullOrEmpty(p.Scheme) ? a.GetBindingDisplayString() : a.GetBindingDisplayString(InputBinding.MaskByGroup(p.Scheme));
            return string.IsNullOrEmpty(s) ? "unbound" : s;
        }
    }
}
