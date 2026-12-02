using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Psx;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// U2 (docs/milestones/U2.md): the settings pages (global + per game + controls) and remapped keys driving each game.
    /// Muted (AudioMuteSetUp; run with -batchmode -mute), windowed/hidden, settings on a temporary file.
    /// </summary>
    public sealed class U2SettingsPlayModeTests
    {
        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();
        string _name;

        [TearDown]
        public void TearDown()
        {
            if (_name != null)
            {
                try { File.WriteAllText(Path.Combine(OutDir(), _name + ".log"), _log.ToString()); } catch { }
            }
            _log.Clear();
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
        }

        static string OutDir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "settings2");
            Directory.CreateDirectory(d);
            return d;
        }

        void Log(string s) { _log.AppendLine(s); Debug.Log("[U2] " + s); }

        T Add<T>(string name) where T : InputDevice
        {
            var d = InputSystem.AddDevice<T>(name);
            _devices.Add(d);
            return d;
        }

        GameApp NewApp()
        {
            var app = new GameObject("U2 test app").AddComponent<GameApp>();
            app.CaptureOverride = true;
            _cleanup.Add(app);
            return app;
        }

        static void Click(GameUi ui, string name)
        {
            var b = ui.Root.Q<Button>(name);
            Assert.That(b, Is.Not.Null, name);
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = b;
            b.SendEvent(submit);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator U2_Menus_GlobalAndGameSections_Controls()
        {
            _name = "u2_menus";
            var settings = TempSettings();
            var app = NewApp();
            yield return Frames(3);
            var ui = app.Ui;

            // Global section: shared rows only; links to every game's section.
            ui.ShowSettings(ui.CloseMenu);
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.SettingsPage));
            foreach (var r in new[] { "VSync", "Master volume", "Modern subtitles", "Mouse look sensitivity", "Invert look", "Three-player split" })
                Assert.That(ui.Rows.ContainsKey(r), r);
            foreach (var r in new[] { "Modern controls", "HP2 character models", "HP2 spell voice lines", "Render mode" })
                Assert.That(ui.Rows.ContainsKey(r), Is.False, r + " is a game's own option");
            foreach (var id in GameSettings.GameIds) Assert.That(ui.Root.Q<Button>("settings-game-" + id), Is.Not.Null, id);
            app.Shot(Path.Combine(OutDir(), "u2_global.png"));

            // HP2's section: its own modern camera (HP1's untouched).
            Click(ui, "settings-game-hp2pc");
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.GameSettingsPage("hp2pc")));
            Assert.That(ui.Rows.ContainsKey("HP2 character models"), Is.False, "HP1-only option");
            ui.Rows["Modern controls"].Step(1);
            ui.Rows["Shoulder camera distance"].Step(1);
            Assert.That(settings.Current.Hp2Pc.ModernControls && settings.Current.Hp2Pc.ShoulderDistance == 140f);
            Assert.That(settings.Current.Hp1Pc.ModernControls || settings.Current.Hp3Pc.ModernControls, Is.False, "per game");
            app.Shot(Path.Combine(OutDir(), "u2_hp2pc.png"));
            ui.Back();
            yield return Frames(2);
            Assert.That(ui.MenuVisible, Is.False, "UI1: the sections are tabs (they do not stack): Back returns to where the settings were opened");

            // HP1's section: the two HP2 options; the way to the global section.
            ui.ShowGameSettings("hp1pc", ui.CloseMenu);
            yield return Frames(2);
            ui.Rows["HP2 character models"].Step(1);
            ui.Rows["HP2 spell voice lines"].Step(1);
            Assert.That(settings.Current.Hp1Pc.Hp2CharacterModels && settings.Current.Hp1Pc.Hp2SpellVoices);
            settings.Set(c => { c.Hp1Pc.Hp2CharacterModels = false; c.Hp1Pc.Hp2SpellVoices = false; });
            app.Shot(Path.Combine(OutDir(), "u2_hp1pc.png"));
            Click(ui, "settings-global");
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.SettingsPage));
            Click(ui, "settings-game-hp1pc");
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.GameSettingsPage("hp1pc")), "UI1: the tabs go both ways");
            ui.Back();
            yield return Frames(2);
            Assert.That(ui.MenuVisible, Is.False, "UI1: one Back leaves the settings after any number of tabs");

            // PS1 sections keep their render mode per game.
            ui.ShowGameSettings("hp1ps1", ui.CloseMenu);
            yield return Frames(2);
            ui.Rows["Render mode"].Step(1);
            Assert.That(settings.Current.Hp1Ps1.RenderMode, Is.EqualTo(PsxRenderMode.Modern));
            Assert.That(settings.Current.Hp2Ps1.RenderMode, Is.EqualTo(PsxRenderMode.Faithful));
            Assert.That(ui.Rows.ContainsKey("Modern controls"), Is.False);

            // HP2's controls page: player 2 gets own bindings, a conflict is shown, reset, apply to all games.
            ui.ShowControls("hp2pc", ui.CloseMenu);
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.ControlsPage("hp2pc")));
            Assert.That(ui.ControlConflicts, Is.Empty);
            int rows = ui.Rows.Keys.Count(k => k.StartsWith(GameplayControls.KeyboardMouseScheme + ":") || k.StartsWith(GameplayControls.GamepadScheme + ":"));
            Log($"hp2pc controls rows {rows}");
            Assert.That(rows, Is.GreaterThan(20));
            ui.Rows["Player"].Step(1);
            yield return Frames(2);
            Assert.That(ui.ControlsPlayer, Is.EqualTo(1));
            Assert.That(ui.Rows["Bindings"].ValueText, Is.EqualTo("Same as player 1"));
            var use = ui.ControlsLayout.Actions.First(a => a.name == "Use");
            int ui0 = use.bindings.IndexOf(b => b.groups != null && b.groups.Contains(GameplayControls.GamepadScheme));
            ui.SaveBinding("hp2pc", 1, use, ui0, "<Gamepad>/buttonSouth"); // A already jumps
            ui.ShowControls("hp2pc", ui.CloseMenu, 1);
            yield return Frames(2);
            Assert.That(settings.Current.Hp2Pc.Controls.Player2Own, "player 2 has own bindings now");
            Assert.That(settings.Current.Hp2Pc.Controls.Player1, Is.Empty, "player 1 unchanged");
            Assert.That(ui.ControlConflicts.Count, Is.EqualTo(1));
            string text = ui.Root.Q<Label>("controls-conflicts").text;
            Log("conflicts: " + text);
            Assert.That(text, Does.Contain("Use").And.Contain("Jump"));
            app.Shot(Path.Combine(OutDir(), "u2_controls_conflict.png"));
            Click(ui, "controls-reset");
            yield return Frames(2);
            Assert.That(ui.ControlConflicts, Is.Empty);
            Assert.That(settings.Current.Hp2Pc.Controls.For(1), Is.Empty);
            ui.SaveBinding("hp2pc", 1, use, ui0, "<Gamepad>/buttonNorth");
            Click(ui, "controls-apply-all");
            yield return Frames(2);
            foreach (var id in new[] { "hp1pc", "hp3pc" })
                Assert.That(settings.Current.Pc(id).Controls.For(1), Does.Contain("buttonNorth"), id);
            Assert.That(settings.Current.Hp1Ps1.Controls.Player1, Is.Empty, "the PS1 pad is another layout");

            // PS1 controls page: no player row (single player).
            ui.ShowControls("hp2ps1", ui.CloseMenu);
            yield return Frames(2);
            Assert.That(ui.Rows.ContainsKey("Player"), Is.False);
            Assert.That(ui.Rows.Keys.Any(k => k.Contains("Cross")));
            app.Shot(Path.Combine(OutDir(), "u2_controls_ps1.png"));

            // The launcher's game start screen opens its game's section (when the game's data is there).
            ui.CloseMenu();
            ui.ShowStart("hp1pc", 1);
            yield return Frames(2);
            if (ui.CurrentPage == GameUi.LauncherStartPage)
            {
                Click(ui, "launcher-game-settings");
                yield return Frames(2);
                Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.GameSettingsPage("hp1pc")));
                ui.Back();
                yield return Frames(2);
                Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage));
            }
            else Log("hp1pc start screen not shown (data missing): launcher button not checked");
        }

        /// <summary>
        /// A key remapped in one PC game's controls drives that game's action (Jump on K) and not the other games'; a
        /// player 2 gamepad with its own bindings jumps with its remapped button (local co-op slots).
        /// </summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator U2_RemappedKey_DrivesTheAction_InEachPcGame()
        {
            _name = "u2_remap_pc";
            using var input = new BackgroundInputScope();
            foreach (var game in new[] { Unreal.Formats.Core.GameId.HP1, Unreal.Formats.Core.GameId.HP2, Unreal.Formats.Core.GameId.HP3 })
            {
                var settings = TempSettings();
                string id = GameSettings.PcGameId(game);
                string JumpOn(string scheme, string path)
                {
                    using var l = new ControlLayout(id);
                    var jump = l.Actions.First(a => a.name == "Jump");
                    int i = jump.bindings.IndexOf(b => b.groups != null && b.groups.Contains(scheme));
                    jump.ApplyBindingOverride(i, path);
                    return l.Save();
                }
                string kJump = JumpOn(GameplayControls.KeyboardMouseScheme, "<Keyboard>/k");
                string padJump = JumpOn(GameplayControls.GamepadScheme, "<Gamepad>/buttonNorth");
                settings.Set(c =>
                {
                    c.Pc(id).Controls.Set(0, kJump);
                    c.Pc(id).Controls.Set(1, padJump);
                    // Every other game: K stays unbound for jumping.
                    foreach (var other in GameSettings.GameIds) if (other != id && c.Pc(other) != null) c.Pc(other).Controls = new ControlSet();
                });
                var session = GameSession.Create(new SessionOptions { LoadLevel = false, AutoJoinKeyboard = false, Game = game });
                _cleanup.Add(session);
                Assert.That(session.SettingsGameId, Is.EqualTo(id));
                var kb = Add<Keyboard>("u2kb" + id);
                Add<Mouse>("u2mouse" + id);
                var pad = Add<Gamepad>("u2pad" + id);
                kb.MakeCurrent();
                yield return null;
                InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Enter));
                yield return Frames(2);
                InputSystem.QueueStateEvent(kb, new KeyboardState());
                yield return Frames(2);
                yield return Tap(pad, GamepadButton.Start);
                Assert.That(session.Locals.Players.Count, Is.EqualTo(2), $"{id}: keyboard + pad players");
                var p1 = session.Locals.Players[0];
                var p2 = session.Locals.Players[1];
                Assert.That(p1.Controls.Jump.bindings.Any(b => b.effectivePath == "<Keyboard>/k"), id);
                Assert.That(p2.Controls.Jump.bindings.Any(b => b.effectivePath == "<Gamepad>/buttonNorth"), id + ": player 2's own set");
                // Space no longer jumps (it was the binding K replaced), K does.
                InputSystem.QueueStateEvent(kb, new KeyboardState(Key.K));
                yield return null;
                InputSystem.QueueStateEvent(kb, new KeyboardState());
                yield return Until(() => session.Runner.TryGetCurrent(p1.Slot + 1, out var s) && s.Physics == 2, 1f);
                bool kJumped = session.Runner.TryGetCurrent(p1.Slot + 1, out var st1) && st1.Physics == 2;
                yield return Tap(pad, GamepadButton.North);
                yield return Until(() => session.Runner.TryGetCurrent(p2.Slot + 1, out var s) && s.Physics == 2, 1f);
                bool yJumped = session.Runner.TryGetCurrent(p2.Slot + 1, out var st2) && st2.Physics == 2;
                Log($"{id}: K jumps player 1 {kJumped}, Y jumps player 2 {yJumped}");
                Assert.That(kJumped, $"{id}: the remapped K drives Jump");
                Assert.That(yJumped, $"{id}: player 2's remapped Y drives Jump");
                Object.Destroy(session.gameObject);
                _cleanup.Remove(session);
                foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
                _devices.Clear();
                yield return Frames(2);
            }
        }

        /// <summary>A remapped key drives the PS1 pad: in a running HP1 PS1 / HP2 PS1 level, J (bound to ✕) sets ✕ in the game's pad word.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator U2_RemappedKey_DrivesThePad_InEachPs1Game()
        {
            _name = "u2_remap_ps1";
            using var input = new BackgroundInputScope();
            int ran = 0;
            foreach (var (game, map) in new[] { ("hp1ps1", "T1L1M007"), ("hp2ps1", "T1L4M001") })
            {
                var settings = TempSettings();
                if (LauncherCatalog.DataLocation(LauncherCatalog.Find(game), settings.Current) == null) { Log(game + ": disc not present"); continue; }
                using (var l = new ControlLayout(game))
                {
                    var cross = l.Actions.First(a => a.name == "Cross");
                    cross.ApplyBindingOverride(cross.bindings.IndexOf(b => b.groups.Contains(PsxControls.KeyboardMouseScheme)), "<Keyboard>/j");
                    string json = l.Save();
                    settings.Set(c => { c.Ps1(game).Controls.Set(0, json); c.Ps1(game).RenderMode = PsxRenderMode.Modern; });
                }
                var kb = Add<Keyboard>("u2psx" + game);
                kb.MakeCurrent();
                var app = NewApp();
                yield return Frames(2);
                app.StartPs1Level(map, game);
                var scene = app.GetComponentInChildren<PsxScene>();
                yield return Until(() => scene.Vm != null && scene.Vm.Tick > 5, 30f);
                Assert.That(scene.Error, Is.Null);
                Assert.That(scene.Mode, Is.EqualTo(PsxRenderMode.Modern), game + ": the game's stored render mode");
                // Held for up to 2 s of real time (the PS1 logic runs at 25 Hz; batch frames are much shorter).
                bool seen = false, read = false;
                float until = Time.realtimeSinceStartup + 2f;
                while (!seen && Time.realtimeSinceStartup < until)
                {
                    InputSystem.QueueStateEvent(kb, new KeyboardState(Key.J));
                    yield return null;
                    scene.ReadPad(out uint held, out _, out _);
                    read |= (held & PadBitCross) != 0;
                    seen = (scene.Vm.Ram.U32(0x80078E10) & PadBitCross) != 0;
                }
                Log($"{game}: J held reads Cross {read}");
                InputSystem.QueueStateEvent(kb, new KeyboardState());
                yield return Frames(2);
                scene.ReadPad(out uint space, out _, out _);
                Log($"{game}: J sets Cross in the pad word {seen}; released bits {space:X}");
                Assert.That(seen, game + ": the remapped J drives Cross");
                InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Space));
                yield return null;
                scene.ReadPad(out uint withSpace, out _, out _);
                InputSystem.QueueStateEvent(kb, new KeyboardState());
                Assert.That(withSpace & PadBitCross, Is.EqualTo(0u), game + ": Space (the replaced key) no longer presses Cross");
                Object.Destroy(app.gameObject);
                _cleanup.Remove(app);
                yield return Frames(3);
                ran++;
            }
            if (ran == 0) Assert.Ignore("no PS1 disc image present");
        }

        const uint PadBitCross = 0x4000; // Psx.Vm.PadBit.Cross
    }
}
