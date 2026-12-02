using System.Collections;
using System.Collections.Generic;
using System.IO;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M2 tour: Lev_Tut1 with 1, 2 (vertical and horizontal) and 3 local players driven by virtual gamepads,
    /// rendered offscreen and composed with the HUD into work\tour\m2\ (run: -runTests -testPlatform PlayMode
    /// -testFilter M2Tour). Skipped without the HP1 data.
    /// </summary>
    public sealed class M2TourPlayModeTests
    {
        [UnityTest]
        public IEnumerator M2Tour_SplitscreenLayouts_LevTut1()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = TourDir();
            var settings = TempSettings();
            var pads = new List<Gamepad>();
            GameSession session = null;
            GameUi ui = null;
            const int W = 1600, H = 900;
            try
            {
                float t0 = Time.realtimeSinceStartup;
                session = GameSession.Create(new SessionOptions
                {
                    Map = "Lev_Tut1", AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                });
                Assert.That(session.Level, Is.Not.Null, session.Message);
                Debug.Log($"[M2Tour] Lev_Tut1 session ready in {(Time.realtimeSinceStartup - t0) * 1000:0} ms");
                ui = GameUi.Create(null, true, W, H);
                ui.AttachSession(session);
                for (int i = 0; i < 3; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"tourpad{i}"));

                void Shot(string name)
                {
                    File.WriteAllBytes(Path.Combine(dir, name), session.CapturePng(ui.UiTexture));
                    Debug.Log($"[M2Tour] {name}: {session.Locals.Players.Count} player(s), layout {settings.Current.SplitLayout}");
                }

                yield return Tap(pads[0], GamepadButton.Start);
                Assert.That(session.Locals.Players.Count, Is.EqualTo(1));
                // P1 turns a little to look along the hall, walks forward.
                yield return Hold(pads[0], new GamepadState { leftStick = new Vector2(0, 0.6f) }, 0.6f);
                yield return Frames(10);
                Shot("m2_1p.png");

                yield return Tap(pads[1], GamepadButton.Start);
                yield return Hold(pads[1], new GamepadState { leftStick = new Vector2(0, 0.7f), rightStick = new Vector2(-0.5f, 0) }, 0.5f);
                yield return Frames(10);
                Assert.That(session.Locals.Players.Count, Is.EqualTo(2));
                Shot("m2_2p_vertical.png");
                settings.Set(s => s.SplitLayout = SplitLayout.Horizontal);
                yield return Frames(10);
                Shot("m2_2p_horizontal.png");
                settings.Set(s => s.SplitLayout = SplitLayout.Vertical);

                yield return Tap(pads[2], GamepadButton.Start);
                yield return Hold(pads[2], new GamepadState { leftStick = new Vector2(0.3f, 0.8f), rightStick = new Vector2(0.4f, 0) }, 0.5f);
                // P2 jumps for the picture.
                InputSystem.QueueStateEvent(pads[1], new GamepadState().WithButton(GamepadButton.South));
                yield return Frames(2);
                InputSystem.QueueStateEvent(pads[1], new GamepadState());
                yield return Until(() => false, 0.35f);
                Assert.That(session.Locals.Players.Count, Is.EqualTo(3));
                Shot("m2_3p.png");

                settings.Set(s => s.ApplyPreset(SettingsPreset.Enhanced));
                yield return Frames(10);
                Shot("m2_3p_enhanced.png");
                // Same view without the post effects (AA, bloom, SSAO): the pair shows what they change.
                settings.Set(s => { s.AntiAliasing = AntiAliasingMode.None; s.Bloom = false; s.Ssao = false; });
                yield return Frames(10);
                Shot("m2_3p_enhanced_without_post.png");
                settings.Set(s => s.ApplyPreset(SettingsPreset.Original));
                yield return Frames(10);
                Shot("m2_3p_original.png");
                settings.Set(s => s.Lighting = LightingMode.Modern);
                yield return Frames(10);
                Shot("m2_3p_modern_lighting.png");
                settings.Set(s => s.Lighting = LightingMode.Faithful);

                ui.ShowSettings(ui.CloseMenu);
                yield return Frames(10);
                Shot("m2_settings_menu.png");
                ui.ShowBindings(ui.CloseMenu);
                yield return Frames(10);
                Shot("m2_controls_menu.png");
                ui.CloseMenu();
                yield return Frames(2);
            }
            finally
            {
                if (ui != null) Object.Destroy(ui.gameObject);
                if (session != null) Object.Destroy(session.gameObject);
                foreach (var p in pads) if (p.added) InputSystem.RemoveDevice(p);
                DestroySettings();
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }
    }
}
