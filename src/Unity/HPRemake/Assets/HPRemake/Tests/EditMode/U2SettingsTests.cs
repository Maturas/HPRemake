using System;
using System.IO;
using System.Linq;
using HPRemake.Game;
using HPRemake.Psx;
using NUnit.Framework;
using Psx.Vm;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HPRemake.Tests
{
    /// <summary>
    /// U2 (docs/milestones/U2.md): settings sections (global + per game), migration of version-1 files, the per-game
    /// and per-player binding storage, conflicts, reset and "apply to all games".
    /// </summary>
    public sealed class U2SettingsTests
    {
        // A version-1 file as the remake wrote it before U2 (top-level modern camera, HP1 HP2 options, one binding set).
        const string V1 = @"{
    ""Version"": 1,
    ""ResolutionWidth"": 1600, ""ResolutionHeight"": 900, ""WindowMode"": 1,
    ""MasterVolume"": 0.5, ""Subtitles"": false, ""ModernSubtitles"": true,
    ""Hp2CharacterModels"": true, ""Hp2SpellVoices"": true,
    ""BindingOverrides"": ""{\""bindings\"":[{\""action\"":\""Gameplay/Jump\"",\""id\"":\""x\"",\""path\"":\""<Keyboard>/k\"",\""interactions\"":\""\"",\""processors\"":\""\""}]}"",
    ""ModernControls"": true, ""ModernShoulderCamera"": true, ""ShoulderDistance"": 180.0,
    ""MouseLookSensitivity"": 1.5, ""InvertLook"": true, ""GameSpeed"": 2.0
}";

        [Test]
        public void Migration_V1_MovesSharedOptionsIntoEveryGameSection()
        {
            var s = SettingsStore.FromJson(V1);
            Assert.That(s.Version, Is.EqualTo(GameSettings.CurrentVersion));
            // Global options are kept.
            Assert.That(s.ResolutionWidth, Is.EqualTo(1600));
            Assert.That(s.WindowMode, Is.EqualTo(WindowMode.BorderlessWindow));
            Assert.That(s.MasterVolume, Is.EqualTo(0.5f));
            Assert.That(s.Subtitles, Is.False);
            Assert.That(s.ModernSubtitles, Is.True);
            Assert.That(s.MouseLookSensitivity, Is.EqualTo(1.5f));
            Assert.That(s.InvertLook, Is.True);
            Assert.That(s.GameSpeed, Is.EqualTo(2f));
            // HP1's own options.
            Assert.That(s.Hp1Pc.Hp2CharacterModels && s.Hp1Pc.Hp2SpellVoices);
            // The shared modern camera and bindings go to each PC game (nothing changes for the player).
            foreach (var id in new[] { "hp1pc", "hp2pc", "hp3pc" })
            {
                var g = s.Pc(id);
                Assert.That(g.ModernControls, id);   // U16: the old "Movement camera" value is dropped
                Assert.That(g.ShoulderDistance, Is.EqualTo(180f), id);
                Assert.That(g.Controls.Player1, Does.Contain("<Keyboard>/k"), id);
                Assert.That(g.Controls.Player2Own || g.Controls.Player3Own, Is.False, id);
            }
            // PS1: nothing was stored before; defaults.
            Assert.That(s.Hp1Ps1.RenderMode, Is.EqualTo(PsxRenderMode.Faithful));
            Assert.That(s.Hp2Ps1.Controls.Player1, Is.Empty);
        }

        [Test]
        public void Migration_UnversionedFile_IsTreatedAsV1_AndV2FilesAreNotTouched()
        {
            var s = SettingsStore.FromJson("{\"ModernControls\": true, \"Hp2SpellVoices\": true}");
            Assert.That(s.Hp2Pc.ModernControls && s.Hp1Pc.Hp2SpellVoices);
            var v2 = GameSettings.Defaults();
            v2.Hp2Pc.ModernControls = true;          // per game: HP1 stays off
            v2.Hp1Ps1.RenderMode = PsxRenderMode.Modern;
            var back = SettingsStore.FromJson(JsonUtility.ToJson(v2));
            Assert.That(back.Hp2Pc.ModernControls && !back.Hp1Pc.ModernControls && !back.Hp3Pc.ModernControls);
            Assert.That(back.Hp1Ps1.RenderMode, Is.EqualTo(PsxRenderMode.Modern));
            Assert.That(back.Hp2Ps1.RenderMode, Is.EqualTo(PsxRenderMode.Faithful));
        }

        /// <summary>U16 (owner feedback FB1119 round 3): "Movement camera" is gone; a stored over-the-shoulder value (v1 or v2
        /// file) is ignored and the next save drops it — the original movement camera in all cases.</summary>
        [Test]
        public void U16_MovementCamera_Removed_StoredValueDropped()
        {
            Assert.That(typeof(PcGameSettings).GetField("ModernShoulderCamera"), Is.Null, "no such setting any more");
            string v2 = "{\"Version\": 2, \"Hp2Pc\": {\"ModernControls\": true, \"ModernShoulderCamera\": true, \"ShoulderDistance\": 200.0}}";
            var s = SettingsStore.FromJson(v2);
            Assert.That(s.Hp2Pc.ModernControls && Mathf.Approximately(s.Hp2Pc.ShoulderDistance, 200f));
            Assert.That(JsonUtility.ToJson(s), Does.Not.Contain("ModernShoulderCamera"), "dropped on save");
            var s1 = SettingsStore.FromJson(V1);
            Assert.That(JsonUtility.ToJson(s1), Does.Not.Contain("ModernShoulderCamera"), "v1 migration does not carry it over");
        }

        [Test]
        public void Migration_ThroughTheStore_SavesVersion2()
        {
            string path = Path.Combine(Path.GetTempPath(), $"hpremake_u2_{Guid.NewGuid():N}.json");
            try
            {
                File.WriteAllText(path, V1);
                var s = SettingsStore.Load(path);
                SettingsStore.Save(s, path);
                string json = File.ReadAllText(path);
                Assert.That(json, Does.Contain("\"Version\": 2"));
                Assert.That(json, Does.Not.Contain("\"BindingOverrides\""));
                var again = SettingsStore.Load(path);
                Assert.That(JsonUtility.ToJson(again), Is.EqualTo(JsonUtility.ToJson(s)), "a version-2 file loads unchanged");
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Test]
        public void ControlSet_PerPlayer()
        {
            var c = new ControlSet { Player1 = "p1" };
            Assert.That(c.For(0) == "p1" && c.For(1) == "p1" && c.For(2) == "p1", "players 2/3 use player 1's set by default");
            c.Set(1, "p2");
            Assert.That(c.Player2Own && c.For(1) == "p2" && c.For(2) == "p1");
            c.SetOwn(2, true);
            Assert.That(c.For(2), Is.EqualTo("p1"), "own set starts as a copy of player 1's");
            c.SetOwn(1, false);
            Assert.That(c.For(1), Is.EqualTo("p1"));
            c.Reset(0);
            Assert.That(c.For(0), Is.Empty);
            var json = JsonUtility.ToJson(c);
            var back = JsonUtility.FromJson<ControlSet>(json);
            Assert.That(JsonUtility.ToJson(back), Is.EqualTo(json));
        }

        [Test]
        public void Remap_StoredPerGame_AndAppliedToAllGamesOfTheSameLayout()
        {
            var s = GameSettings.Defaults();
            string json;
            using (var l = new ControlLayout("hp2pc"))
            {
                var jump = l.Actions.First(a => a.name == "Jump");
                int idx = jump.bindings.IndexOf(b => b.groups != null && b.groups.Contains(GameplayControls.KeyboardMouseScheme));
                jump.ApplyBindingOverride(idx, "<Keyboard>/k");
                json = l.Save();
            }
            s.Hp2Pc.Controls.Set(0, json);
            Assert.That(s.Hp1Pc.Controls.Player1, Is.Empty, "HP1 keeps its own bindings");
            using (var l1 = new ControlLayout("hp1pc"))
            {
                l1.Load(s.Hp1Pc.Controls.Player1);
                Assert.That(l1.Actions.First(a => a.name == "Jump").bindings.Any(b => b.effectivePath == "<Keyboard>/k"), Is.False);
            }
            var changed = s.ApplyControlsToAll("hp2pc");
            Assert.That(changed, Is.EquivalentTo(new[] { "hp1pc", "hp3pc" }), "PC layout only");
            using (var l1 = new ControlLayout("hp1pc"))
            {
                l1.Load(s.Hp1Pc.Controls.Player1);
                Assert.That(l1.Actions.First(a => a.name == "Jump").bindings.Any(b => b.effectivePath == "<Keyboard>/k"));
            }
            Assert.That(s.Hp1Ps1.Controls.Player1, Is.Empty);
            // The copies are independent.
            s.Hp1Pc.Controls.Reset(0);
            Assert.That(s.Hp3Pc.Controls.Player1, Is.EqualTo(json));
        }

        [Test]
        public void Conflicts_DefaultsHaveNone_ARebindOntoAnotherActionIsReported_ResetClears()
        {
            foreach (var id in GameSettings.GameIds)
                using (var l = new ControlLayout(id))
                    Assert.That(l.AllConflicts(), Is.Empty, $"{id}: the default layout's overlaps are the originals' (not conflicts)");

            using (var pc = new ControlLayout("hp1pc"))
            {
                var use = pc.Actions.First(a => a.name == "Use");
                int idx = use.bindings.IndexOf(b => b.groups != null && b.groups.Contains(GameplayControls.KeyboardMouseScheme));
                use.ApplyBindingOverride(idx, "<Keyboard>/space"); // Space already jumps
                var c = pc.Conflicts(GameplayControls.KeyboardMouseScheme);
                Assert.That(c.Count, Is.EqualTo(1));
                Assert.That(c[0].Actions, Does.Contain("Use").And.Contain("Jump"));
                Assert.That(pc.Conflicts(GameplayControls.GamepadScheme), Is.Empty, "per scheme");
                var slot = pc.Slots(GameplayControls.KeyboardMouseScheme).First(x => x.Action == use && x.Index == idx);
                Assert.That(ControlLayout.PartnersOf(slot, c), Does.Contain("Jump"));
                // Stored and loaded again (what the settings keep), then reset.
                string json = pc.Save();
                pc.Load("");
                Assert.That(pc.AllConflicts(), Is.Empty);
                pc.Load(json);
                Assert.That(pc.AllConflicts().Count, Is.EqualTo(1));
            }

            using (var ps = new ControlLayout("hp2ps1"))
            {
                var tri = ps.Actions.First(a => a.name == "Triangle");
                int idx = tri.bindings.IndexOf(b => b.groups != null && b.groups.Contains(GameplayControls.GamepadScheme));
                tri.ApplyBindingOverride(idx, "<Gamepad>/buttonSouth"); // Cross's button
                var c = ps.Conflicts(GameplayControls.GamepadScheme);
                Assert.That(c.Count == 1 && c[0].Actions.Contains("Cross") && c[0].Actions.Contains("Triangle"));
            }
        }

        [Test]
        public void Ps1Pad_DefaultsMatchTheFormerFixedKeys_AndOverridesLoad()
        {
            using var pad = new PsxControls();
            string KeyOf(string action) => string.Join(",", pad.Asset.FindAction(action).bindings.Where(b => b.groups.Contains(PsxControls.KeyboardMouseScheme)).Select(b => b.path));
            Assert.That(KeyOf("Cross"), Is.EqualTo("<Keyboard>/space"));
            Assert.That(KeyOf("Square"), Is.EqualTo("<Keyboard>/e,<Keyboard>/leftCtrl"));
            Assert.That(KeyOf("D-pad up"), Is.EqualTo("<Keyboard>/upArrow,<Keyboard>/w"));
            var cross = pad.Asset.FindAction("Cross");
            cross.ApplyBindingOverride(0, "<Keyboard>/j");
            string json = pad.SaveOverrides();
            using var pad2 = new PsxControls();
            pad2.LoadOverrides(json);
            Assert.That(pad2.Asset.FindAction("Cross").bindings[0].effectivePath, Is.EqualTo("<Keyboard>/j"), "stable binding ids across copies");
        }
    }
}
