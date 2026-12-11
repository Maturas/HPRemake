using System;
using System.Collections.Generic;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HPRemake.Game
{
    /// <summary>
    /// The gameplay action map (built in code, no asset import), one instance per local player restricted to that
    /// player's devices. Two control schemes: "KeyboardMouse" and "Gamepad". Default keys follow HP1's
    /// DefUser.ini where it has them (arrows move/turn, Ctrl and right mouse jump, left mouse/Alt cast = AltFire),
    /// plus WASD + mouse look as the modern layout. Every binding is rebindable; overrides are kept as the Input
    /// System's JSON (settings) and applied to every player's copy.
    /// </summary>
    public sealed class GameplayControls : IDisposable
    {
        public const string KeyboardMouseScheme = "KeyboardMouse";
        public const string GamepadScheme = "Gamepad";

        public InputActionAsset Asset { get; }
        public InputActionMap Map { get; }
        public InputAction Move { get; }
        public InputAction Turn { get; }
        public InputAction LookKeys { get; }
        public InputAction MouseLook { get; }
        public InputAction StickLook { get; }
        public InputAction Jump { get; }
        public InputAction Fire { get; }
        public InputAction AltFire { get; }
        public InputAction Use { get; }
        public InputAction Duck { get; }
        public InputAction Run { get; }
        public InputAction Menu { get; }
        public InputAction BroomBoost { get; }
        public InputAction BroomBrake { get; }
        public InputAction DrinkPotion { get; }
        public InputAction DuelSpell1 { get; }
        public InputAction DuelSpell2 { get; }
        public InputAction DuelSpell3 { get; }
        public InputAction DuelCycleSpell { get; }
        /// <summary>Not the original (co-op gather triggers, owner 2026-11-19, docs/specs/coop-rules.md §8): teleport to the
        /// party member waiting at a party trigger (T / left shoulder).</summary>
        public InputAction CoopTeleport { get; }
        /// <summary>Not the original (FB1210 C10, co-op): while a partner controls a Lapifors rabbit or a Draconifors bird,
        /// toggles between following his creature (the default) and the player's own view (V / right stick press).</summary>
        public InputAction CoopSpectate { get; }

        /// <summary>Actions shown in the rebinding menu (display name → action).</summary>
        public IEnumerable<InputAction> Rebindable
        {
            get
            {
                yield return Move; yield return Turn; yield return LookKeys; yield return StickLook;
                yield return Jump; yield return AltFire; yield return Fire; yield return Use; yield return Duck; yield return Run; yield return Menu;
                yield return BroomBoost; yield return BroomBrake; yield return DrinkPotion;
                yield return DuelSpell1; yield return DuelSpell2; yield return DuelSpell3; yield return DuelCycleSpell;
                yield return CoopTeleport;
                yield return CoopSpectate;
            }
        }

        const string Kbm = KeyboardMouseScheme, Pad = GamepadScheme;

        public GameplayControls()
        {
            Asset = ScriptableObject.CreateInstance<InputActionAsset>();
            Asset.name = "HPRemake Gameplay Input";
            Asset.AddControlScheme(Kbm).WithRequiredDevice("<Keyboard>").WithOptionalDevice("<Mouse>");
            Asset.AddControlScheme(Pad).WithRequiredDevice("<Gamepad>");
            Map = Asset.AddActionMap("Gameplay");

            Move = Map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w", Kbm).With("Down", "<Keyboard>/s", Kbm).With("Left", "<Keyboard>/a", Kbm).With("Right", "<Keyboard>/d", Kbm);
            // HP1 DefUser.ini: Up=MoveForward, Down=MoveBackward.
            Move.AddCompositeBinding("2DVector").With("Up", "<Keyboard>/upArrow", Kbm).With("Down", "<Keyboard>/downArrow", Kbm);
            Move.AddBinding("<Gamepad>/leftStick", groups: Pad);

            // HP1 DefUser.ini: Left=RotLeft, Right=RotRight (aBaseX).
            Turn = Map.AddAction("Turn", InputActionType.Value, expectedControlLayout: "Axis");
            Turn.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/leftArrow", Kbm).With("Positive", "<Keyboard>/rightArrow", Kbm);

            // HP1 has LookUp/LookDown aliases (aLookUp ±100) without default keys.
            LookKeys = Map.AddAction("LookUpDown", InputActionType.Value, expectedControlLayout: "Axis");
            LookKeys.AddCompositeBinding("1DAxis").With("Positive", "<Keyboard>/pageUp", Kbm).With("Negative", "<Keyboard>/pageDown", Kbm);

            MouseLook = Map.AddAction("MouseLook", InputActionType.Value, expectedControlLayout: "Vector2");
            MouseLook.AddBinding("<Mouse>/delta", groups: Kbm);
            StickLook = Map.AddAction("Look", InputActionType.Value, expectedControlLayout: "Vector2");
            StickLook.AddBinding("<Gamepad>/rightStick", groups: Pad);

            Jump = Button("Jump", Kbm, "<Keyboard>/space", "<Keyboard>/leftCtrl", "<Mouse>/rightButton");
            Jump.AddBinding("<Gamepad>/buttonSouth", groups: Pad);
            AltFire = Button("Cast (AltFire)", Kbm, "<Mouse>/leftButton", "<Keyboard>/leftAlt", "<Keyboard>/slash");
            AltFire.AddBinding("<Gamepad>/rightTrigger", groups: Pad);
            Fire = Button("Fire", Kbm, "<Keyboard>/f");
            Fire.AddBinding("<Gamepad>/rightShoulder", groups: Pad);
            Use = Button("Use", Kbm, "<Keyboard>/e");
            Use.AddBinding("<Gamepad>/buttonWest", groups: Pad);
            Duck = Button("Duck", Kbm, "<Keyboard>/c");
            Duck.AddBinding("<Gamepad>/buttonEast", groups: Pad);
            Run = Button("Walk (bRun)", Kbm, "<Keyboard>/leftShift");
            Run.AddBinding("<Gamepad>/leftStickPress", groups: Pad);
            Menu = Button("Menu", Kbm, "<Keyboard>/escape");
            Menu.AddBinding("<Gamepad>/start", groups: Pad);
            // HP1 DefUser.ini broom buttons: RightMouse and A → bBroomBoost, Z → bBroomBrake (LeftMouse = AltFire brakes in
            // the simulation). Only broom flight reads them (HP.Sim InputMapping.MapBroom). Gamepad: not the original
            // (no pad bindings in HP1): Y boosts, the left trigger brakes.
            BroomBoost = Button("Broom boost", Kbm, "<Mouse>/rightButton", "<Keyboard>/a");
            BroomBoost.AddBinding("<Gamepad>/buttonNorth", groups: Pad);
            BroomBrake = Button("Broom brake", Kbm, "<Keyboard>/z");
            BroomBrake.AddBinding("<Gamepad>/leftTrigger", groups: Pad);
            // HP2 DefUser.ini: Q → Button bDrinkWiggenwell (H2.9; Space also, but it is shared with the duel spell cycle
            // there). Gamepad: not the original (no pad bindings in HP2): d-pad down.
            DrinkPotion = Button("Drink potion", Kbm, "<Keyboard>/q");
            DrinkPotion.AddBinding("<Gamepad>/dpad/down", groups: Pad);
            // HP2 DefUser.ini duel keys (H2.9, hp2duel): 1/2/3 → bDuelRictusempra / bDuelMimblewimble / bDuelExpelliarmus,
            // Space and RightMouse → bDuelCycleSpell (only a duel reads them). Gamepad: not the original (no pad bindings
            // in HP2): d-pad left/up/right pick the spell, the right shoulder cycles.
            DuelSpell1 = Button("Duel: Rictusempra", Kbm, "<Keyboard>/1");
            DuelSpell1.AddBinding("<Gamepad>/dpad/left", groups: Pad);
            DuelSpell2 = Button("Duel: Mimblewimble", Kbm, "<Keyboard>/2");
            DuelSpell2.AddBinding("<Gamepad>/dpad/up", groups: Pad);
            DuelSpell3 = Button("Duel: Expelliarmus", Kbm, "<Keyboard>/3");
            DuelSpell3.AddBinding("<Gamepad>/dpad/right", groups: Pad);
            DuelCycleSpell = Button("Duel: cycle spell", Kbm, "<Keyboard>/space", "<Mouse>/rightButton");
            DuelCycleSpell.AddBinding("<Gamepad>/rightShoulder", groups: Pad);
            // Not the original (co-op gather triggers, owner 2026-11-19): T / the left shoulder (both unused by every game).
            CoopTeleport = Button("Co-op: teleport to waiting player", Kbm, "<Keyboard>/t");
            CoopTeleport.AddBinding("<Gamepad>/leftShoulder", groups: Pad);
            // Not the original (FB1210 C10): V / the right stick press (both unused by every game).
            CoopSpectate = Button("Co-op: follow partner's creature / own view", Kbm, "<Keyboard>/v");
            CoopSpectate.AddBinding("<Gamepad>/rightStickPress", groups: Pad);

            // Stable binding ids: override JSON is matched by binding id, so every copy (each player, the rebinding
            // menu, the next run of the game) must give the same binding the same id. MD5 of "action/n".
            var counts = new Dictionary<string, int>();
            for (int i = 0; i < Map.bindings.Count; i++)
            {
                var b = Map.bindings[i];
                counts.TryGetValue(b.action ?? "", out int n);
                counts[b.action ?? ""] = n + 1;
                b.id = StableGuid($"hpremake.gameplay/{b.action}/{n}");
                Map.ChangeBinding(i).To(b);
            }
        }

        static Guid StableGuid(string s)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            return new Guid(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(s)));
        }

        InputAction Button(string name, string group, params string[] paths)
        {
            var a = Map.AddAction(name, InputActionType.Button);
            foreach (var p in paths) a.AddBinding(p, groups: group);
            return a;
        }

        /// <summary>Restricts this copy to one player's devices and scheme, and enables it.</summary>
        public void Bind(IReadOnlyList<InputDevice> devices, string scheme)
        {
            Asset.devices = new UnityEngine.InputSystem.Utilities.ReadOnlyArray<InputDevice>(new List<InputDevice>(devices).ToArray());
            Asset.bindingMask = InputBinding.MaskByGroup(scheme);
            Asset.Enable();
        }

        public string SaveOverrides() => Asset.SaveBindingOverridesAsJson();

        public void LoadOverrides(string json)
        {
            Asset.RemoveAllBindingOverrides();
            if (!string.IsNullOrEmpty(json)) Asset.LoadBindingOverridesFromJson(json);
        }

        public void Dispose()
        {
            Asset.Disable();
            if (Application.isPlaying) UnityEngine.Object.Destroy(Asset); else UnityEngine.Object.DestroyImmediate(Asset); // EditMode tests (U2)
        }

        /// <summary>The digital buttons as held now.</summary>
        public PlayerButtons HeldButtons()
        {
            var b = PlayerButtons.None;
            if (Jump.IsPressed()) b |= PlayerButtons.Jump;
            if (Fire.IsPressed()) b |= PlayerButtons.Fire;
            if (AltFire.IsPressed()) b |= PlayerButtons.AltFire;
            if (Use.IsPressed()) b |= PlayerButtons.Use;
            if (Duck.IsPressed()) b |= PlayerButtons.Duck;
            if (Run.IsPressed()) b |= PlayerButtons.Run;
            if (BroomBoost.IsPressed()) b |= PlayerButtons.BroomBoost;
            if (BroomBrake.IsPressed()) b |= PlayerButtons.BroomBrake;
            if (DrinkPotion.IsPressed()) b |= PlayerButtons.DrinkPotion;
            if (DuelSpell1.IsPressed()) b |= PlayerButtons.DuelRictusempra;
            if (DuelSpell2.IsPressed()) b |= PlayerButtons.DuelMimblewimble;
            if (DuelSpell3.IsPressed()) b |= PlayerButtons.DuelExpelliarmus;
            if (DuelCycleSpell.IsPressed()) b |= PlayerButtons.DuelCycleSpell;
            if (CoopTeleport.IsPressed()) b |= PlayerButtons.CoopTeleport;
            return b;
        }

        /// <summary>Buttons that went down during this frame.</summary>
        public PlayerButtons PressedThisFrame()
        {
            var b = PlayerButtons.None;
            if (Jump.WasPressedThisFrame()) b |= PlayerButtons.Jump;
            if (Fire.WasPressedThisFrame()) b |= PlayerButtons.Fire;
            if (AltFire.WasPressedThisFrame()) b |= PlayerButtons.AltFire;
            if (Use.WasPressedThisFrame()) b |= PlayerButtons.Use;
            if (Duck.WasPressedThisFrame()) b |= PlayerButtons.Duck;
            if (Run.WasPressedThisFrame()) b |= PlayerButtons.Run;
            if (BroomBoost.WasPressedThisFrame()) b |= PlayerButtons.BroomBoost;
            if (BroomBrake.WasPressedThisFrame()) b |= PlayerButtons.BroomBrake;
            if (DrinkPotion.WasPressedThisFrame()) b |= PlayerButtons.DrinkPotion;
            if (DuelSpell1.WasPressedThisFrame()) b |= PlayerButtons.DuelRictusempra;
            if (DuelSpell2.WasPressedThisFrame()) b |= PlayerButtons.DuelMimblewimble;
            if (DuelSpell3.WasPressedThisFrame()) b |= PlayerButtons.DuelExpelliarmus;
            if (DuelCycleSpell.WasPressedThisFrame()) b |= PlayerButtons.DuelCycleSpell;
            if (CoopTeleport.WasPressedThisFrame()) b |= PlayerButtons.CoopTeleport;
            return b;
        }
    }
}
