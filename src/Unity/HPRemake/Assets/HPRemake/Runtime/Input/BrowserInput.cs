using UnityEngine;
using UnityEngine.InputSystem;

namespace HPRemake.Controls
{
    /// <summary>
    /// Input System action map of the asset browser — keyboard + mouse and gamepad (the project's first controller
    /// support). Built in code so it needs no asset import. UI navigation itself goes through the EventSystem's
    /// InputSystemUIInputModule (its default UI actions: arrows/WASD/d-pad/left stick, Enter/South, Escape/East).
    /// </summary>
    public sealed class BrowserInput
    {
        public InputActionAsset Asset { get; }
        public InputActionMap Fly { get; }
        public InputActionMap Global { get; }

        /// <summary>Planar movement: WASD / left stick.</summary>
        public InputAction Move { get; }
        /// <summary>Mouse delta (only while LookHold is held) — pixels per frame.</summary>
        public InputAction MouseLook { get; }
        /// <summary>Right stick — per second.</summary>
        public InputAction StickLook { get; }
        public InputAction LookHold { get; }
        /// <summary>Up/down: E/Space vs Q/C, right/left trigger.</summary>
        public InputAction Elevate { get; }
        public InputAction Boost { get; }
        public InputAction ToggleUi { get; }
        public InputAction CycleLighting { get; }
        public InputAction ToggleGizmos { get; }

        public BrowserInput()
        {
            Asset = ScriptableObject.CreateInstance<InputActionAsset>();
            Asset.name = "HPRemake Browser Input";
            Fly = Asset.AddActionMap("Fly");
            Move = Fly.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s").With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow").With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            Move.AddBinding("<Gamepad>/leftStick");

            MouseLook = Fly.AddAction("MouseLook", InputActionType.Value, "<Mouse>/delta", expectedControlLayout: "Vector2");
            StickLook = Fly.AddAction("StickLook", InputActionType.Value, "<Gamepad>/rightStick", expectedControlLayout: "Vector2");
            LookHold = Fly.AddAction("LookHold", InputActionType.Button, "<Mouse>/rightButton");

            Elevate = Fly.AddAction("Elevate", InputActionType.Value, expectedControlLayout: "Axis");
            Elevate.AddCompositeBinding("1DAxis").With("Positive", "<Keyboard>/e").With("Negative", "<Keyboard>/q");
            Elevate.AddCompositeBinding("1DAxis").With("Positive", "<Keyboard>/space").With("Negative", "<Keyboard>/c");
            Elevate.AddCompositeBinding("1DAxis").With("Positive", "<Gamepad>/rightTrigger").With("Negative", "<Gamepad>/leftTrigger");

            Boost = Fly.AddAction("Boost", InputActionType.Button);
            Boost.AddBinding("<Keyboard>/leftShift");
            Boost.AddBinding("<Gamepad>/leftStickPress");
            Boost.AddBinding("<Gamepad>/rightShoulder");

            Global = Asset.AddActionMap("Global");
            ToggleUi = Global.AddAction("ToggleUI", InputActionType.Button);
            ToggleUi.AddBinding("<Keyboard>/tab");
            ToggleUi.AddBinding("<Gamepad>/start");
            CycleLighting = Global.AddAction("CycleLighting", InputActionType.Button);
            CycleLighting.AddBinding("<Keyboard>/l");
            CycleLighting.AddBinding("<Gamepad>/buttonNorth");
            ToggleGizmos = Global.AddAction("ToggleGizmos", InputActionType.Button);
            ToggleGizmos.AddBinding("<Keyboard>/g");
            ToggleGizmos.AddBinding("<Gamepad>/select");
        }

        public void Enable() => Asset.Enable();
        public void Disable() => Asset.Disable();
    }
}
