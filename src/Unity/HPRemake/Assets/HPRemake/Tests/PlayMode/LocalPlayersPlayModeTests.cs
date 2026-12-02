using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>M2 local co-op and settings in a running session (placeholder floor, virtual devices).</summary>
    public sealed class LocalPlayersPlayModeTests
    {
        readonly List<InputDevice> _devices = new List<InputDevice>();
        GameSession _session;
        GameUi _ui;

        [TearDown]
        public void TearDown()
        {
            if (_ui != null) Object.Destroy(_ui.gameObject);
            if (_session != null) Object.Destroy(_session.gameObject);
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
        }

        T Add<T>(string name) where T : InputDevice
        {
            var d = InputSystem.AddDevice<T>(name);
            _devices.Add(d);
            return d;
        }

        [UnityTest]
        public IEnumerator ThreePadsJoin_LayoutsAndListener_FourthRefused_SelectLeaves()
        {
            var settings = TempSettings();
            _session = GameSession.Create(new SessionOptions { LoadLevel = false, AutoJoinKeyboard = false });
            var pads = new[] { Add<Gamepad>("p1"), Add<Gamepad>("p2"), Add<Gamepad>("p3"), Add<Gamepad>("p4") };
            yield return Frames(2);
            Assert.That(_session.Locals.Players.Count, Is.EqualTo(0));

            yield return Tap(pads[0], GamepadButton.Start);
            Assert.That(_session.Locals.Players.Count, Is.EqualTo(1));
            Assert.That(_session.Locals.Players[0].View.Camera.rect, Is.EqualTo(new Rect(0, 0, 1, 1)));

            yield return Tap(pads[1], GamepadButton.South);
            Assert.That(_session.Locals.Players.Count, Is.EqualTo(2));
            var p = _session.Locals.Players;
            Assert.That(p[0].View.Camera.rect, Is.EqualTo(new Rect(0, 0, 0.5f, 1)), "vertical split by default");
            Assert.That(p[1].View.Camera.rect, Is.EqualTo(new Rect(0.5f, 0, 0.5f, 1)));
            settings.Set(s => s.SplitLayout = SplitLayout.Horizontal);
            yield return null;
            Assert.That(p[0].View.Camera.rect, Is.EqualTo(new Rect(0, 0.5f, 1, 0.5f)), "horizontal option applies live");

            yield return Tap(pads[2], GamepadButton.Start);
            yield return Tap(pads[3], GamepadButton.Start);
            Assert.That(_session.Locals.Players.Count, Is.EqualTo(3), "max 3 players");
            Assert.That(_session.Locals.Players.Select(x => x.Slot), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(_session.Locals.Players[0].View.Camera.rect, Is.EqualTo(new Rect(0, 0.5f, 1, 0.5f)));
            Assert.That(_session.Locals.Players[1].View.Camera.rect, Is.EqualTo(new Rect(0, 0, 0.5f, 0.5f)));
            Assert.That(_session.Locals.Players[2].View.Camera.rect, Is.EqualTo(new Rect(0.5f, 0, 0.5f, 0.5f)));
            var listeners = Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Where(l => l.enabled && l.GetComponentInParent<GameSession>() != null).ToList();
            Assert.That(listeners.Count, Is.EqualTo(1));
            Assert.That(listeners[0].gameObject, Is.SameAs(_session.Locals.Players[0].View.gameObject), "audio listener on player 1");

            // Each pad drives only its own pawn.
            yield return Frames(5);
            var before = Positions();
            yield return Hold(pads[1], new GamepadState { leftStick = new Vector2(0, 1) }, 0.5f);
            var after = Positions();
            Assert.That(Dist(before[1], after[1]), Is.GreaterThan(60f), "P2 moved");
            Assert.That(Dist(before[0], after[0]), Is.LessThan(0.5f), "P1 still");
            Assert.That(Dist(before[2], after[2]), Is.LessThan(0.5f), "P3 still");

            // Select leaves: P2's slot frees, layout goes back to 2 players.
            yield return Tap(pads[1], GamepadButton.Select);
            Assert.That(_session.Locals.Players.Count, Is.EqualTo(2));
            Assert.That(_session.Sim.HasPlayer(1), Is.False);
            Assert.That(_session.Locals.Players[1].View.Camera.rect, Is.EqualTo(new Rect(0, 0, 1, 0.5f)));
            // Unplugging a pad removes its player too.
            InputSystem.RemoveDevice(pads[2]);
            yield return null;
            Assert.That(_session.Locals.Players.Count, Is.EqualTo(1));
        }

        Dictionary<int, Vector3> Positions()
        {
            var d = new Dictionary<int, Vector3>();
            for (int slot = 0; slot < 3; slot++)
            {
                var ids = new List<int>();
                _session.Runner.CollectIds(ids);
                foreach (var id in ids)
                    if (_session.Runner.TryGetCurrent(id, out var s) && s.PlayerSlot == slot) d[slot] = new Vector3(s.X, s.Y, s.Z);
            }
            return d;
        }

        static float Dist(Vector3 a, Vector3 b) => Vector3.Distance(a, b);

        [UnityTest]
        public IEnumerator KeyboardMouse_JoinsAsOnePlayer_AndJumps()
        {
            TempSettings();
            // Batch mode has no focused window: let keyboard/mouse events through as a focused game would get them.
            var bg = InputSystem.settings.backgroundBehavior;
            var ed = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            try
            {
            _session = GameSession.Create(new SessionOptions { LoadLevel = false, AutoJoinKeyboard = false });
            var kb = Add<Keyboard>("kb");
            Add<Mouse>("mouse");
            kb.MakeCurrent();
            Mouse.current.MakeCurrent();
            yield return null;
            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Enter));
            yield return Frames(2);
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return Frames(2);
            Assert.That(_session.Locals.Players.Count, Is.EqualTo(1));
            Assert.That(_session.Locals.Players[0].IsKeyboardMouse);
            // Space = Jump (tap shorter than a tick is not lost: Pressed edge).
            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Space));
            yield return null;
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return Until(() => _session.Runner.TryGetCurrent(1, out var s) && s.Physics == 2, 1f);
            Assert.That(_session.Runner.TryGetCurrent(1, out var st) && st.Physics == 2, "pawn is falling after the jump");
            // A second keyboard press does not create a second player.
            InputSystem.QueueStateEvent(kb, new KeyboardState(Key.A));
            yield return Frames(2);
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return Frames(2);
            Assert.That(_session.Locals.Players.Count, Is.EqualTo(1));
            }
            finally
            {
                InputSystem.settings.backgroundBehavior = bg;
                InputSystem.settings.editorInputBehaviorInPlayMode = ed;
            }
        }

        [UnityTest]
        public IEnumerator Settings_ApplyLive_AndMenuIsGamepadNavigable()
        {
            var settings = TempSettings();
            var pad = Add<Gamepad>("pad");
            _session = GameSession.Create(new SessionOptions { LoadLevel = false, AutoJoinKeyboard = false, JoinGamepads = new[] { pad } });
            _ui = GameUi.Create(null, false, 0, 0);
            _ui.AttachSession(_session);
            yield return Frames(3);
            var view = _session.Locals.Players[0].View;

            // Machine-wide settings.
            settings.Set(s => { s.VSync = false; s.FrameLimit = 75; });
            Assert.That(QualitySettings.vSyncCount, Is.EqualTo(0));
            Assert.That(Application.targetFrameRate, Is.EqualTo(75));
            settings.Set(s => s.FrameLimit = 0);
            Assert.That(Application.targetFrameRate, Is.EqualTo(-1), "uncapped");
            settings.Set(s => s.VSync = true);
            Assert.That(QualitySettings.vSyncCount, Is.EqualTo(1));
            settings.Set(s => s.VSync = false);
            float scale0 = UniversalRenderPipeline.asset.renderScale;
            settings.Set(s => s.RenderScale = 0.5f);
            Assert.That(UniversalRenderPipeline.asset.renderScale, Is.EqualTo(0.5f));
            settings.Set(s => s.MasterVolume = 0.3f);
            Assert.That(HPRemake.Content.AudioMute.Master, Is.EqualTo(0.3f).Within(1e-6f));
            // Test runs are muted (AudioMuteSetUp): the master volume is kept, the listener stays silent.
            Assert.That(AudioListener.volume, Is.EqualTo(HPRemake.Content.AudioMute.Muted ? 0f : 0.3f).Within(1e-6f));
            settings.Set(s => { s.Bloom = true; s.Ssao = true; s.AntiAliasing = AntiAliasingMode.SMAA; });
            Assert.That(settings.BloomActive);
            Assert.That(settings.SsaoActive, "SSAO renderer feature switched on (M2Batch.Setup adds it)");
            Assert.That(view.CameraData.antialiasing, Is.EqualTo(AntialiasingMode.SubpixelMorphologicalAntiAliasing));
            Assert.That(view.CameraData.renderPostProcessing);
            yield return Frames(3); // renders with post-processing on
            settings.Set(s => s.ApplyPreset(SettingsPreset.Original));
            Assert.That(settings.BloomActive || settings.SsaoActive, Is.False);
            Assert.That(view.CameraData.renderPostProcessing, Is.False, "Original: no post-processing at all");
            // Window mode: recorded, never applied in the editor/batch (owner rule: windowed only).
            var mode0 = Screen.fullScreenMode;
            settings.Set(s => s.WindowMode = WindowMode.BorderlessWindow);
            Assert.That(settings.RequestedScreenMode, Is.EqualTo(FullScreenMode.FullScreenWindow));
            Assert.That(Screen.fullScreenMode, Is.EqualTo(mode0));
            settings.Set(s => s.WindowMode = WindowMode.Windowed);
            // FOV/aspect.
            settings.Set(s => { s.FieldOfView = 90; s.Aspect = AspectMode.Original; });
            yield return null;
            float a = (float)view.Camera.pixelWidth / view.Camera.pixelHeight;
            Assert.That(view.Camera.fieldOfView, Is.EqualTo(ViewFov.Vertical(90, a, AspectMode.Original)).Within(1e-3f));
            settings.Set(s => s.FieldOfView = 110);
            yield return null;
            Assert.That(view.Camera.fieldOfView, Is.EqualTo(ViewFov.Vertical(110, a, AspectMode.Original)).Within(1e-3f));
            // Game speed reaches the runner.
            settings.Set(s => s.GameSpeed = 2f);
            Assert.That(_session.Runner.GameSpeed, Is.EqualTo(2f));
            settings.Set(s => s.GameSpeed = 1f);

            // The settings menu, driven by the gamepad: d-pad down moves focus, right changes the focused value.
            _ui.ShowSettings(_ui.CloseMenu);
            yield return Frames(3);
            Assert.That(_session.MenuOpen, "menu suppresses gameplay input");
            var vsync = _ui.Rows["VSync"];
            vsync.Focus();
            yield return Frames(2);
            var focused = _ui.Root.focusController.focusedElement;
            Assert.That(focused, Is.SameAs(vsync));
            yield return Tap(pad, GamepadButton.DpadRight);
            yield return Frames(2);
            Assert.That(settings.Current.VSync, Is.True, "d-pad right toggled VSync");
            Assert.That(QualitySettings.vSyncCount, Is.EqualTo(1));
            yield return Tap(pad, GamepadButton.DpadDown);
            yield return Frames(2);
            Assert.That(_ui.Root.focusController.focusedElement, Is.SameAs(_ui.Rows["Frame limit"]), "d-pad down moved to the next row");
            yield return Tap(pad, GamepadButton.DpadRight);
            Assert.That(settings.Current.FrameLimit, Is.EqualTo(30));
            yield return Tap(pad, GamepadButton.East); // back
            yield return Frames(2);
            Assert.That(_ui.MenuVisible, Is.False);
            Assert.That(_session.MenuOpen, Is.False);
            settings.Set(s => { s.VSync = false; s.FrameLimit = 0; s.RenderScale = scale0; s.MasterVolume = 1; });
        }

        [UnityTest]
        public IEnumerator Rebinding_OverridesApplyToEveryPlayer()
        {
            var settings = TempSettings();
            var pads = new[] { Add<Gamepad>("a"), Add<Gamepad>("b") };
            _session = GameSession.Create(new SessionOptions { LoadLevel = false, AutoJoinKeyboard = false, JoinGamepads = pads });
            yield return Frames(2);
            // Bind Jump to the West button for the gamepad scheme (what the rebinding menu saves).
            var master = new GameplayControls();
            int idx = master.Jump.bindings.IndexOf(b => b.groups != null && b.groups.Contains(GameplayControls.GamepadScheme));
            master.Jump.ApplyBindingOverride(idx, "<Gamepad>/buttonWest");
            settings.Set(s => s.Hp1Pc.Controls.Player1 = master.SaveOverrides());
            master.Dispose();
            yield return null;
            foreach (var p in _session.Locals.Players)
                Assert.That(p.Controls.Jump.bindings[idx].effectivePath, Is.EqualTo("<Gamepad>/buttonWest"));
            yield return Tap(pads[1], GamepadButton.West);
            yield return Until(() => _session.Runner.TryGetCurrent(2, out var s) && s.Physics == 2, 1f);
            Assert.That(_session.Runner.TryGetCurrent(2, out var st) && st.Physics == 2, "P2 jumps with the rebound button");
        }
    }
}
