using System.Collections;
using System.IO;
using HPRemake.Browser;
using HPRemake.Content;
using HPRemake.Tour;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace HPRemake.Tests
{
    /// <summary>
    /// Drives the runtime browser like a user: every tab, an entry in each, a level in both lighting modes, then a
    /// virtual gamepad for the fly camera and the UI. Saves composited screenshots to work\tour\m1\browser\.
    /// </summary>
    public sealed class BrowserPlayModeTests
    {
        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        [UnityTest]
        public IEnumerator Browser_Tabs_Levels_And_Gamepad()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = Path.Combine(TourRunner.DefaultOutDir("m1"), "browser");
            Directory.CreateDirectory(dir);
            BrowserApp.CaptureMode = true;
            var app = new GameObject("browser").AddComponent<BrowserApp>();
            Gamepad pad = null;
            try
            {
                yield return Frames(3);
                Assert.That(app.CurrentTab, Is.EqualTo("Levels"));

                app.SelectTab("Textures");
                yield return null;
                Assert.That(app.SelectEntry("HarryPotter.Skins.skharryTex0"));
                yield return Frames(4);
                app.Capture(Path.Combine(dir, "browser_textures.png"));

                app.SelectTab("Audio");
                yield return null;
                Assert.That(app.SelectEntry("AllDialog.127Harry1"));
                yield return Frames(4);
                app.Capture(Path.Combine(dir, "browser_audio.png"));

                app.SelectTab("Meshes");
                yield return null;
                Assert.That(app.SelectEntry("HarryPotter.skharryMesh"));
                yield return Frames(20);
                Assert.That(app.MeshAnimator, Is.Not.Null);
                Assert.That(app.MeshAnimator.Time, Is.GreaterThan(0f), "the first sequence plays");
                app.Capture(Path.Combine(dir, "browser_meshes.png"));

                app.SelectTab("Levels");
                yield return null;
                app.Load("Lev_Tut1");
                yield return Frames(4);
                Assert.That(app.Level, Is.Not.Null);
                app.Capture(Path.Combine(dir, "browser_levels_faithful.png"));
                app.Lighting.SetMode(LightingMode.Modern);
                yield return Frames(4);
                app.Capture(Path.Combine(dir, "browser_levels_modern.png"));

                // Gamepad: left stick flies forward, right stick turns.
                pad = InputSystem.AddDevice<Gamepad>();
                yield return null;
                var p0 = app.Fly.transform.position;
                var r0 = app.Fly.transform.rotation;
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(0, 1), rightStick = new Vector2(1, 0) });
                yield return Frames(20);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return Frames(2);
                Assert.That((app.Fly.transform.position - p0).magnitude, Is.GreaterThan(0.05f), "left stick moves the camera");
                Assert.That(Quaternion.Angle(app.Fly.transform.rotation, r0), Is.GreaterThan(1f), "right stick turns the camera");
                app.Capture(Path.Combine(dir, "browser_levels_after_gamepad.png"));

                // Gamepad UI navigation: d-pad right moves focus between the tab buttons, South submits.
                app.TabButtons[0].Focus();
                yield return Frames(2);
                var f0 = app.Root.focusController.focusedElement;
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadRight));
                yield return Frames(3);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return Frames(3);
                var f1 = app.Root.focusController.focusedElement;
                Assert.That(f1, Is.Not.SameAs(f0), "d-pad moves UI focus");
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                yield return Frames(3);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return Frames(3);
                Assert.That(app.CurrentTab, Is.EqualTo(((Button)f1).text), "South button activates the focused tab");
            }
            finally
            {
                if (pad != null) InputSystem.RemoveDevice(pad);
                if (app != null && app.Level != null) Object.Destroy(app.Level.gameObject);
                if (app != null) Object.Destroy(app.gameObject);
                BrowserApp.CaptureMode = false;
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }
    }
}
