using System.Collections;
using System.IO;
using System.Linq;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Not the original (launcher, owner 2026-11-13): our launcher's game grid and its flow — 9 tiles (3 PC, 3 PS2,
    /// 2 PS1, Quidditch World Cup under "Experimental"), a tile → play mode when the data is located, else the
    /// data-location screen; games not yet playable show "coming later". Runs with and without HP1 data (the no-data
    /// case is forced with LauncherCatalog.NoData). Screenshots: &lt;repo&gt;\work\logs\unity\launcher\test_*.png.
    /// </summary>
    public class LauncherMenuPlayModeTests
    {
        [UnityTest]
        public IEnumerator Launcher_Grid_Modes_DataLocation_Planned()
        {
            TempSettings();
            string work = Path.GetDirectoryName(Path.GetDirectoryName(HPRemake.Tour.TourRunner.DefaultOutDir("x"))) ?? ".";
            string dir = Path.Combine(work, "logs", "unity", "launcher");
            Directory.CreateDirectory(dir);
            GameApp app = null;
            try
            {
                app = new GameObject("Launcher test app").AddComponent<GameApp>();
                app.CaptureOverride = true;
                yield return Frames(3);
                var ui = app.Ui;
                Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
                Assert.That(ui.MenuVisible && ui.IsLauncherScreen);
                foreach (var g in LauncherCatalog.Games) Assert.That(ui.Root.Q("launcher-tile-" + g.Id), Is.Not.Null, g.Id);
                Assert.That(LauncherCatalog.Games.Count(g => g.Platform == "PC" && !g.Experimental), Is.EqualTo(3));
                Assert.That(LauncherCatalog.Games.Count(g => g.Platform == "PS2"), Is.EqualTo(3));
                Assert.That(LauncherCatalog.Games.Count(g => g.Platform == "PS1"), Is.EqualTo(2));
                Assert.That(ui.Root.Q("launcher-experimental")?.Q("launcher-tile-hpqpc"), Is.Not.Null, "Quidditch World Cup sits in the Experimental section");
                Assert.That(ui.Root.Q("launcher-settings"), Is.Not.Null);
                Assert.That(ui.Root.Q("launcher-quit"), Is.Not.Null);
                app.Shot(Path.Combine(dir, "test_grid.png"));

                // With data (when present on this machine): HP1 PC → the game's screen (UI1: the play modes are its tabs),
                // single player enabled.
                if (GameContentSource.Shared != null)
                {
                    ui.PickGame("hp1pc");
                    yield return Frames(2);
                    Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage));
                    Assert.That(ui.Root.Q<Button>("launcher-single").enabledSelf, Is.True);
                    Assert.That(ui.Root.Q("launcher-coming-later"), Is.Null);
                    app.Shot(Path.Combine(dir, "test_modes_hp1pc.png"));
                    ui.Back();
                    yield return Frames(2);
                    Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage), "Back returns to the grid");
                }

                // U15: a game not playable yet (data or not) opens its "planned" screen: no modes, Back only.
                foreach (var id in new[] { "hpqpc", "hp1ps2" })
                {
                    ui.PickGame(id);
                    yield return Frames(2);
                    Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPlannedPage), id);
                    Assert.That(ui.Root.Q("launcher-planned"), Is.Not.Null, id);
                    Assert.That(ui.Root.Q("launcher-single"), Is.Null, id + ": no play modes");
                    app.Shot(Path.Combine(dir, $"test_planned_{id}.png"));
                    ui.Back();
                    yield return Frames(2);
                    Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
                }

                // No data at all: every tile says so and a tile leads to the data-location screen.
                LauncherCatalog.NoData = true;
                ui.ShowLauncher();
                yield return Frames(2);
                Assert.That(ui.Root.Query<Label>("tile-data").ToList().All(l => l.text == "Game data needed"));
                ui.PickGame("hp1pc");
                yield return Frames(2);
                Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherDataPage));
                Assert.That(ui.LauncherGame, Is.EqualTo("hp1pc"));
                var field = ui.Root.Q<TextField>("launcher-data-path");
                Assert.That(field, Is.Not.Null);
                field.value = Path.Combine(Path.GetTempPath(), "no_such_hp1_folder_" + System.Guid.NewGuid().ToString("N"));
                Assert.That(ui.Root.Q<Button>("launcher-data-use"), Is.Not.Null);
                ui.UseDataLocation("hp1pc", field.value);                 // "Use this data"
                yield return Frames(2);
                Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherDataPage), "an invalid folder keeps the data screen");
                Assert.That(ui.Root.Q<Label>("launcher-data-notice"), Is.Not.Null, "with the reason");
                app.Shot(Path.Combine(dir, "test_data_location.png"));
                ui.Back();
                yield return Frames(2);
                Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
                Assert.That(SettingsService.Instance.Current.GameDataPaths, Is.Empty, "nothing saved for an invalid folder");
            }
            finally
            {
                LauncherCatalog.NoData = false;
                if (app != null) Object.Destroy(app.gameObject);
                DestroySettings();
            }
        }
    }
}
