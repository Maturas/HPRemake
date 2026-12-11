using System;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HPRemake.Game
{
    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §3): this machine's modern
    /// control options, shared by its local players (GameSettings: ModernControls, MouseLookSensitivity, InvertLook).
    /// </summary>
    public sealed class ModernInputOptions
    {
        /// <summary>The scheme is on: every input frame carries PlayerButtons.ModernControls.</summary>
        public bool Enabled;
        /// <summary>Mouse look counts × this while the pawn runs the modern rules.</summary>
        public float MouseScale = 1f;
        /// <summary>Mouse/stick look up-down inverted while the pawn runs the modern rules.</summary>
        public bool InvertLook;
    }

    /// <summary>One player on this machine: its devices, its action map copy, its sim slot, camera and HUD.</summary>
    public sealed class LocalPlayer
    {
        /// <summary>Order of joining on this machine (0 = first local player, owns the audio listener).</summary>
        public int LocalIndex;
        /// <summary>Simulation player slot (0..2), −1 while a network client waits for the host's assignment.</summary>
        public int Slot = -1;
        public InputDevice[] Devices;
        public string Scheme;
        public GameplayControls Controls;
        public PlayerView View;

        Vector2 _mouse;
        PlayerButtons _pressed;

        /// <summary>
        /// **Not the original (modern option, controller adaptation):** while the player draws a spell gesture (Harry in
        /// state SpellLearning; HPBase.SpellLearnTrigger moves the wand from PlayerPawn.SmoothMouseX/Y), the right stick
        /// produces mouse counts instead of turning/looking: <see cref="StickMouseCounts"/> counts per tick at full
        /// deflection (≈ the whole drawing area in a second: SpellLearnTrigger adds SmoothMouseX·30·dt/64000 per tick and
        /// SmoothMouseX ≈ 72 × the tick's counts at 1/60 s). Set every frame by the session.
        /// </summary>
        public bool StickAsMouse;
        public const float StickMouseCounts = 60f;

        /// <summary>
        /// **Not the original (owner feedback L12, 2026-11-14: HP2 cut scenes and dialogues could not be skipped):** player 1
        /// watches an HP2 cut scene and the skip option is on — HP1's skip keys (Space = Jump, left mouse = AltFire, their
        /// gamepad buttons) also press HP2's own skip key (PlayerButtons.SkipCutScene; the original binds it to Enter), so
        /// the scene fast-forwards as the original's does. Set every frame by the session.
        /// </summary>
        public bool Hp2SkipKeys;

        /// <summary>Not the original (modern controls): the machine's modern options (null = off). Set by the manager.</summary>
        public ModernInputOptions Modern;

        /// <summary>
        /// Not the original (modern controls): the pawn ran the modern rules last tick (its view's pose flags), so the
        /// look sensitivity and inversion apply; elsewhere (a spell lesson draws with the mouse) the counts stay raw.
        /// </summary>
        public bool ModernLookActive => View != null && View.HasTarget && (View.Target.ModernFlags & (byte)HP.Sim.ModernViewFlags.Active) != 0;

        public bool IsKeyboardMouse => Scheme == GameplayControls.KeyboardMouseScheme;
        /// <summary>
        /// **Not the original (local co-op, owner 2026-11-12):** a seat the launcher reserved without an input device: the
        /// player's Harry is in the game and stands idle (neutral input) until a gamepad is plugged in or pressed
        /// (<see cref="LocalPlayerManager.BindDevice"/>).
        /// </summary>
        public bool HasNoDevice => Devices == null || Devices.Length == 0;
        public string DeviceLabel => HasNoDevice ? "no controller (press A/Start on a gamepad)" : IsKeyboardMouse ? "Keyboard & Mouse" : Devices[0].displayName;
        public bool Uses(InputDevice d) => Array.IndexOf(Devices, d) >= 0;

        /// <summary>
        /// Not the original (FB1210 C10, co-op): this player chose his own view while a partner controls a Lapifors rabbit
        /// or a Draconifors bird (the spectate action toggles it; the session clears it when the creature is gone, so the
        /// next creature is followed again). Presentation only: nothing is sent to the simulation.
        /// </summary>
        public bool CreatureOwnView;

        /// <summary>Called every frame before ticks run: collects what per-frame reads would otherwise lose.</summary>
        public void Accumulate()
        {
            if (Controls == null) return;
            _mouse += Controls.MouseLook.ReadValue<Vector2>();
            _pressed |= Controls.PressedThisFrame();
            if (Controls.CoopSpectate != null && Controls.CoopSpectate.WasPressedThisFrame()) CreatureOwnView = !CreatureOwnView;
        }

        /// <summary>
        /// The input frame for the next tick (quantised), consuming the accumulated mouse motion and press edges.
        /// When several ticks run in one frame the first takes the frame's mouse motion and edges; the others repeat
        /// the held state (no input is counted twice).
        /// </summary>
        /// <summary>Automation evidence (status log): the last frame's forward axis and whether it was suppressed.</summary>
        public float LastForward;
        public bool LastSuppressed;

        public PlayerInputFrame TakeFrame(bool suppressed)
        {
            LastSuppressed = suppressed || Controls == null;
            // Not the original (modern controls): the scheme bit is held in every frame, neutral ones included (a menu
            // must not switch the player's Harry back to the original rules).
            var modernBit = Modern != null && Modern.Enabled ? PlayerButtons.ModernControls : PlayerButtons.None;
            if (Controls == null || suppressed)
            {
                LastForward = 0f;
                _mouse = Vector2.zero;
                _pressed = PlayerButtons.None;
                var n = PlayerInputFrame.Neutral;
                n.Buttons = modernBit;
                return n;
            }
            var move = Vector2.ClampMagnitude(Controls.Move.ReadValue<Vector2>(), 1f);
            var stick = Controls.StickLook.ReadValue<Vector2>();
            var held = Controls.HeldButtons();
            if (StickAsMouse)
            {
                _mouse += stick * StickMouseCounts;
                stick = Vector2.zero;
            }
            if (modernBit != PlayerButtons.None && ModernLookActive)
            {
                // Not the original (modern controls): look sensitivity and inversion (the simulation takes raw counts).
                _mouse *= Mathf.Max(0.05f, Modern.MouseScale);
                if (Modern.InvertLook) { _mouse.y = -_mouse.y; stick.y = -stick.y; }
            }
            // Not the original (L12): HP1's skip keys press HP2's cut-scene skip key while a scene runs.
            if (Hp2SkipKeys && ((held | _pressed) & (PlayerButtons.Jump | PlayerButtons.AltFire)) != 0) held |= PlayerButtons.SkipCutScene;
            var f = new PlayerInputFrame
            {
                aForward = move.y,
                aStrafe = move.x,
                aTurn = Mathf.Clamp(Controls.Turn.ReadValue<float>() + stick.x, -1f, 1f),
                aLookUp = Mathf.Clamp(Controls.LookKeys.ReadValue<float>() + stick.y, -1f, 1f),
                aUp = ((held & PlayerButtons.Jump) != 0 ? 1f : 0f) - ((held & PlayerButtons.Duck) != 0 ? 1f : 0f),
                MouseX = _mouse.x,
                MouseY = _mouse.y,
                Buttons = held | modernBit,
                Pressed = _pressed, // edges collected since the last tick
            };
            _mouse = Vector2.zero;
            _pressed = PlayerButtons.None;
            LastForward = f.aForward;
            return f.Quantized();
        }
    }

    /// <summary>
    /// Local co-op joining in the style of the Input System's PlayerInputManager (which is not used directly because
    /// HP's layouts and per-player slot assignment need full control): keyboard+mouse is one player, each gamepad
    /// is one player; a player joins by pressing a button on an unused device (Start/South on a gamepad, any key or
    /// click on the keyboard/mouse) while joining is allowed. Gamepad Select leaves; unplugging a device removes its
    /// player. At most <see cref="MaxPlayers"/> (3, owner decision) and never more than the session allows
    /// (<see cref="CanJoin"/>: online, host and clients share the 3 slots).
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class LocalPlayerManager : MonoBehaviour
    {
        public const int MaxPlayers = 3;

        public readonly List<LocalPlayer> Players = new List<LocalPlayer>();
        /// <summary>Not the original (modern controls): this machine's modern options, given to every local player.</summary>
        public readonly ModernInputOptions Modern = new ModernInputOptions();
        public bool JoiningEnabled = true;
        /// <summary>Gameplay input suppressed (menu open): frames are neutral.</summary>
        public bool Suppressed;
        /// <summary>Extra admission check by the session (online capacity).</summary>
        public Func<bool> CanJoin;
        public event Action<LocalPlayer> Joined;
        public event Action<LocalPlayer> Left;

        /// <summary>Binding overrides (Input System JSON): setting it gives every player the same set.</summary>
        public string BindingOverrides
        {
            get => _overrides[0];
            set => SetBindings(value, value, value);
        }

        /// <summary>
        /// U2: the running game's bindings per local player (ControlSet: player 1's set, players 2/3 their own or player
        /// 1's). Each player's action map copy is reloaded when its set changes.
        /// </summary>
        public void SetBindings(ControlSet c) => SetBindings(c?.For(0), c?.For(1), c?.For(2));

        public void SetBindings(string p1, string p2, string p3)
        {
            var want = new[] { p1 ?? "", p2 ?? "", p3 ?? "" };
            for (int i = 0; i < want.Length; i++)
            {
                if (want[i] == _overrides[i]) continue;
                _overrides[i] = want[i];
                foreach (var p in Players) if (p.LocalIndex == i) p.Controls?.LoadOverrides(want[i]);
            }
        }

        /// <summary>The overrides local player <paramref name="localIndex"/> (0-based) plays with.</summary>
        public string OverridesFor(int localIndex) => _overrides[Mathf.Clamp(localIndex, 0, _overrides.Length - 1)];

        readonly string[] _overrides = { "", "", "" };

        void OnEnable() => InputSystem.onDeviceChange += OnDeviceChange;
        void OnDisable() => InputSystem.onDeviceChange -= OnDeviceChange;

        void OnDestroy()
        {
            foreach (var p in Players) p.Controls?.Dispose();
            Players.Clear();
        }

        /// <summary>
        /// Local players the session keeps whatever devices exist (launcher's local co-op count; 0 = none reserved): a
        /// reserved player whose gamepad is unplugged stays in the game without a device instead of leaving.
        /// </summary>
        public int ReservedPlayers;

        void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change == InputDeviceChange.Added && device is Gamepad pad)
            {
                // Hot-plug: a new gamepad drives the first player waiting without a device.
                if (!Players.Any(x => x.Uses(pad))) BindDevice(pad);
                return;
            }
            if (change != InputDeviceChange.Removed && change != InputDeviceChange.Disconnected) return;
            var p = Players.FirstOrDefault(x => x.Uses(device));
            if (p == null) return;
            if (Players.Count <= ReservedPlayers) Unbind(p);
            else Leave(p);
        }

        public bool HasRoom => Players.Count < MaxPlayers && (CanJoin == null || CanJoin());

        /// <summary>
        /// Not the original (local co-op): adds a reserved player without an input device (its Harry joins and stands
        /// idle). Null when there is no room.
        /// </summary>
        public LocalPlayer JoinWithoutDevice()
        {
            if (!HasRoom) return null;
            var lp = new LocalPlayer { Devices = Array.Empty<InputDevice>(), Scheme = "", LocalIndex = NextIndex(), Modern = Modern };
            Players.Add(lp);
            Players.Sort((a, b) => a.LocalIndex.CompareTo(b.LocalIndex));
            Joined?.Invoke(lp);
            return lp;
        }

        /// <summary>Gives a gamepad to the first local player without a device (false when every player has one).</summary>
        public bool BindDevice(Gamepad pad)
        {
            var p = Players.FirstOrDefault(x => x.HasNoDevice);
            if (p == null || pad == null) return false;
            p.Devices = new InputDevice[] { pad };
            p.Scheme = GameplayControls.GamepadScheme;
            p.Controls = new GameplayControls();
            p.Controls.LoadOverrides(OverridesFor(p.LocalIndex));
            p.Controls.Bind(p.Devices, p.Scheme);
            DeviceBound?.Invoke(p);
            return true;
        }

        /// <summary>A reserved player lost its device: it stays (idle) until another gamepad is bound.</summary>
        void Unbind(LocalPlayer p)
        {
            p.Controls?.Dispose();
            p.Controls = null;
            p.Devices = Array.Empty<InputDevice>();
            p.Scheme = "";
            DeviceBound?.Invoke(p);
        }

        /// <summary>A player's devices changed (bound to a hot-plugged gamepad, or unbound).</summary>
        public event Action<LocalPlayer> DeviceBound;

        void Update()
        {
            foreach (var p in Players) p.Accumulate();
            // A gamepad nobody uses pressing A/Start drives the first player waiting without a device (also with joining
            // paused: the seat exists already).
            if (Players.Any(x => x.HasNoDevice))
                foreach (var pad in Gamepad.all)
                    if (!Players.Any(p => p.Uses(pad)) && (pad.startButton.wasPressedThisFrame || pad.buttonSouth.wasPressedThisFrame)) { BindDevice(pad); break; }
            if (!JoiningEnabled) { CheckLeave(); return; }
            if (HasRoom && !Players.Any(p => p.IsKeyboardMouse))
            {
                // Every keyboard and mouse together form the one keyboard/mouse player.
                bool pressed = false;
                foreach (var d in InputSystem.devices)
                    if (d is Keyboard k && k.anyKey.wasPressedThisFrame || d is Mouse m && m.leftButton.wasPressedThisFrame) pressed = true;
                if (pressed) JoinKeyboardMouse();
            }
            foreach (var pad in Gamepad.all)
            {
                if (!HasRoom) break;
                if (Players.Any(p => p.Uses(pad))) continue;
                if (pad.startButton.wasPressedThisFrame || pad.buttonSouth.wasPressedThisFrame) JoinGamepad(pad);
            }
            CheckLeave();
        }

        void CheckLeave()
        {
            for (int i = Players.Count - 1; i >= 0; i--)
            {
                var p = Players[i];
                if (p.IsKeyboardMouse || p.HasNoDevice) continue;
                if (p.Devices[0] is Gamepad g && g.selectButton.wasPressedThisFrame && !Suppressed)
                {
                    if (Players.Count <= ReservedPlayers) Unbind(p); else Leave(p);
                }
            }
        }

        public LocalPlayer JoinKeyboardMouse()
        {
            var devs = InputSystem.devices.Where(d => d is Keyboard || d is Mouse).ToArray();
            if (!devs.Any(d => d is Keyboard)) return null;
            return Join(devs, GameplayControls.KeyboardMouseScheme);
        }

        public LocalPlayer JoinGamepad(Gamepad pad) => Join(new InputDevice[] { pad }, GameplayControls.GamepadScheme);

        public LocalPlayer Join(InputDevice[] devices, string scheme)
        {
            if (!HasRoom) return null;
            if (Players.Any(p => devices.Any(p.Uses))) return null;
            var lp = new LocalPlayer { Devices = devices, Scheme = scheme, LocalIndex = NextIndex(), Modern = Modern };
            lp.Controls = new GameplayControls();
            lp.Controls.LoadOverrides(OverridesFor(lp.LocalIndex));
            lp.Controls.Bind(devices, scheme);
            Players.Add(lp);
            Players.Sort((a, b) => a.LocalIndex.CompareTo(b.LocalIndex));
            Joined?.Invoke(lp);
            return lp;
        }

        int NextIndex()
        {
            for (int i = 0; ; i++) if (!Players.Any(p => p.LocalIndex == i)) return i;
        }

        public void Leave(LocalPlayer p)
        {
            if (!Players.Remove(p)) return;
            p.Controls?.Dispose();
            p.Controls = null;
            Left?.Invoke(p);
        }

        public void LeaveAll()
        {
            for (int i = Players.Count - 1; i >= 0; i--) Leave(Players[i]);
        }

        /// <summary>True when any local player pressed Menu this frame.</summary>
        public bool MenuPressed()
        {
            foreach (var p in Players) if (p.Controls != null && p.Controls.Menu.WasPressedThisFrame()) return true;
            return false;
        }
    }
}
