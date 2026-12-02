using System;
using System.Collections;
using System.IO;
using HPRemake.Game;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace HPRemake.Tests
{
    static class GameTestUtil
    {
        public sealed class BackgroundInputScope : IDisposable
        {
            readonly InputSettings.BackgroundBehavior _background = InputSystem.settings.backgroundBehavior;
            readonly InputSettings.EditorInputBehaviorInPlayMode _editor = InputSystem.settings.editorInputBehaviorInPlayMode;

            public BackgroundInputScope()
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            }

            public void Dispose()
            {
                InputSystem.settings.backgroundBehavior = _background;
                InputSystem.settings.editorInputBehaviorInPlayMode = _editor;
            }
        }

        public static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        /// <summary>Waits until <paramref name="cond"/> holds or <paramref name="seconds"/> of real time pass.</summary>
        public static IEnumerator Until(Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        }

        public static IEnumerator Hold(Gamepad pad, GamepadState state, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end)
            {
                InputSystem.QueueStateEvent(pad, state);
                yield return null;
            }
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
        }

        public static IEnumerator Tap(Gamepad pad, GamepadButton button)
        {
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
            yield return Frames(2);
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return Frames(2);
        }

        /// <summary>A settings service on a temporary file (never the user's settings), not saving.</summary>
        public static SettingsService TempSettings()
        {
            if (SettingsService.Instance != null) UnityEngine.Object.DestroyImmediate(SettingsService.Instance.gameObject);
            string path = Path.Combine(Path.GetTempPath(), $"hpremake_test_settings_{Guid.NewGuid():N}.json");
            var s = SettingsService.Ensure(path, autoSave: false);
            // U1: the tests written for the games' own front ends (the HP1 book from its main page, HP2's main page) run
            // with the developer toggle "Original main menu" on; the launcher's replacement flow is tested with it off
            // (LauncherFrontEndPlayModeTests).
            s.Set(x => x.OriginalMainMenu = true);
            return s;
        }

        public static void DestroySettings()
        {
            if (SettingsService.Instance != null) UnityEngine.Object.Destroy(SettingsService.Instance.gameObject);
        }

        public static ushort RandomPort() => (ushort)UnityEngine.Random.Range(30000, 45000);

        public static string TourDir(string sub = null)
        {
            string d = HPRemake.Tour.TourRunner.DefaultOutDir("m2");
            if (sub != null) d = Path.Combine(d, sub);
            Directory.CreateDirectory(d);
            return d;
        }
    }
}
