using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2.hgame;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H2 "UI and saves" (agent hp2ui): HP2's in-game book pages (FEHousepointsPage, FEChallengesPage, FEDuelPage,
    /// FEQuidPage, FEFolioPage, FEMapPage, FEInputPage, FECreditsPage) and the slot page, and an HP2 save → load round trip
    /// in a session. Evidence in work\logs\unity\hp2_unity\ui\. Muted (editor tests).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2MenuPages
    /// </summary>
    public sealed class Hp2MenuPagesPlayModeTests
    {
        const int W = 1280, H = 720;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();
        readonly List<string> _errors = new List<string>();
        string _name, _saveDir;

        void OnLog(string msg, string st, LogType type) { if (type == LogType.Exception || type == LogType.Error) _errors.Add(msg); }

        [SetUp] public void SetUp() { Application.logMessageReceived += OnLog; }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            if (_name != null) File.WriteAllText(Path.Combine(Dir(), _name + ".log"), _log.ToString());
            _log.Clear();
            _errors.Clear();
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            if (_saveDir != null && Directory.Exists(_saveDir)) Directory.Delete(_saveDir, true);
        }

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "ui");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[hp2ui] " + s); }

        GameSession Start(string map, out GameUi ui)
        {
            var pad = InputSystem.AddDevice<Gamepad>("hp2uipad");
            _devices.Add(pad);
            var s = GameSession.Create(new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = true, DisableCutSceneSkip = true,
            });
            _cleanup.Add(s);
            s.AutoSaves = false;
            _saveDir = Path.Combine(Path.GetTempPath(), "hp2ui_saves_" + Guid.NewGuid().ToString("N"));
            s.Saves = new SaveStore(_saveDir);
            ui = GameUi.Create(null, true, W, H);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            _cleanup.Add(ui);
            return s;
        }

        static IEnumerator Step(GameSession s, int ticks)
        {
            s.Runner.AutoRun = false;
            for (int k = 0; k < ticks; k++)
            {
                s.Runner.StepOnce();
                if (k % 4 == 0) yield return null;
            }
            s.Runner.ResetInterpolation();
            yield return Frames(3);
        }

        void Shot(GameSession s, GameUi ui, string name)
        {
            File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), s.CapturePng(ui.UiTexture));
            Note("shot " + name);
        }

        static harry Harry(GameSession s) => s.Hp2Sim.Host.PawnOf(0) as harry;

        /// <summary>Every in-game sub-page opens from the in-game page with its data, draws, and Back returns.</summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator InGameSubPages()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            _name = "hp2ui_pages";
            TempSettings();
            var s = Start("Grandstaircase_hub", out var ui);
            Assert.That(s.Hp2Sim, Is.Not.Null, s.Message);
            yield return Step(s, 120);
            var h = Harry(s);
            Assert.That(h, Is.Not.Null);
            h.managerStatus.AddHPointsG(35); h.managerStatus.AddHPointsH(20); h.managerStatus.AddHPointsR(15); h.managerStatus.AddHPointsS(40);
            h.ChallengeScores[0].nHighScore = 64; h.ChallengeScores[0].nMaxScore = 100;
            var bronze = (StatusItemWizardCards)h.managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemBronzeCards));
            int given = 0;
            for (int id = 1; id < 120 && given < 13; id++)
            {
                var c = bronze.GetCardClassFromId(id);
                if (c != null && typeof(BronzeCards).IsAssignableFrom(c)) { h.managerStatus.GiveCardToHarry(id); given++; }
            }
            h.curWizardDuelRank = 4;
            var host = Hp2MenuHost.Create(null, ui);
            host.ReplaceOptionsPages = false;   // the ported FEInputPage/FESoundVideoPage (L68: the remake's settings otherwise)
            _cleanup.Add(host);
            Assert.That(host.OpenInGame(s));
            yield return Frames(4);

            foreach (var page in new[] { "housepoints", "challenges", "duel", "quidditch", "folio", "map", "input" })
            {
                host.Click(page);
                yield return Frames(4);
                Assert.That(host.PageName, Is.EqualTo(page), page);
                Note($"{page}: buttons {string.Join(",", host.ButtonIds)}");
                Note($"{page}: texts {string.Join(" | ", host.Texts.Take(40))}");
                Note($"{page}: textures {string.Join(",", host.Frame?.Items.Select(i => i.Texture).Where(t => t != null).Distinct() ?? Enumerable.Empty<string>())}");
                Shot(s, ui, "ui_" + page);
                switch (page)
                {
                    case "housepoints":
                        Assert.That(host.HousePointsShown, Is.EqualTo(new[] { 35, 20, 15, 40 }));
                        Assert.That(host.Texts.Any(t => t.StartsWith("40@")), "Slytherin's count drawn");
                        break;
                    case "challenges":
                        Assert.That(host.Texts.Any(t => t.StartsWith("64 / 100@")), "the Rictusempra high score");
                        break;
                    case "duel":
                        Assert.That(host.ButtonIds.Count(i => i.StartsWith("rank")), Is.EqualTo(10));
                        Assert.That(host.Texts.Any(t => t.StartsWith("5. ")), "Harry's row");
                        break;
                    case "quidditch":
                        Assert.That(host.ButtonIds.Count(i => i.StartsWith("match") && !i.StartsWith("matchlabel")), Is.EqualTo(6));
                        Assert.That(host.Frame.Items.Any(i => i.Texture != null && i.Texture.EndsWith("BlankTexture") || i.Texture != null && i.Texture.IndexOf("Blank", StringComparison.OrdinalIgnoreCase) >= 0), "the locked matches' grey crests");
                        break;
                    case "folio":
                        Assert.That(host.Folio.nHarrysBronzeCount, Is.EqualTo(given));
                        Assert.That(host.Folio.nCurrPage, Is.EqualTo(1));
                        host.Click("card0");
                        yield return Frames(3);
                        Assert.That(host.Folio.nCurrItemOnPage, Is.EqualTo(0));
                        Shot(s, ui, "ui_folio_card");
                        host.Click("silver");
                        yield return Frames(3);
                        Assert.That(host.Folio.CurrCardGroup, Is.EqualTo(HP.Game.HP2.FrontEnd.Hp2FolioPage.ECardGroup.CardGroup_Silver));
                        Shot(s, ui, "ui_folio_silver");
                        break;
                    case "map":
                        Assert.That(host.MapPage.CurrPage, Is.EqualTo(2), "Grandstaircase_hub is on map 2");
                        int link = host.MapPage.MapButtonIdx[2];
                        while (host.MapPage.Buttons[link].MapLink != 1) link++;
                        host.Click("mapbtn" + link);
                        yield return Frames(3);
                        Assert.That(host.MapPage.CurrPage, Is.EqualTo(1));
                        Shot(s, ui, "ui_map_page1");
                        break;
                    case "input":
                        Note("key rows: " + string.Join(" | ", Enumerable.Range(0, 13).Select(i => host.KeyRowText("key" + i))));
                        Assert.That(host.KeyRowText("key4"), Does.Contain("Space"));
                        bool jump = h.bAutoJump;
                        host.Click("autojump");
                        yield return Frames(2);
                        Assert.That(h.bAutoJump, Is.EqualTo(!jump), "Auto Jump sets Harry's bAutoJump");
                        Assert.That(host.CheckState("autojump"), Is.EqualTo(!jump));
                        break;
                }
                host.Click("back");
                yield return Frames(2);
                Assert.That(host.PageName, Is.EqualTo("ingame"), page + ": back to the in-game page");
            }
            host.Close();
            Note("log: " + string.Join(", ", host.Log));
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }

        /// <summary>
        /// An HP2 save in a session: house points, beans and a spell set, saved to slot 0 (snapshot + game state), changed,
        /// loaded back (values restored, entry travel kept); the slot page lists the save; the credits page scrolls.
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator SaveLoadAndSlotPage()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            _name = "hp2ui_saves";
            TempSettings();
            var s = Start("Ch1Rictusempra", out var ui);
            Assert.That(s.Hp2Sim, Is.Not.Null, s.Message);
            yield return Step(s, 200);
            var h = Harry(s);
            h.managerStatus.AddHPointsG(55);
            h.managerStatus.IncrementCount(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans), 23);
            Assert.That(s.SaveTo(0, "manual"), s.Message);
            var saved = s.Saves.Read(0, true);
            var st = GameSession.Hp2StateOf(saved);
            Assert.That(st, Is.Not.Null, "the save carries the HP2 game state");
            Note($"saved: {saved.Map} tick {saved.Tick} version {saved.Version}; state {st.Map} {st.CurrentGameState} houses {string.Join("/", st.HousePoints)} beans {st.Beans} spells {string.Join(",", st.Spells)} entry {(st.EntryTravel != null ? string.Join(",", st.EntryTravel.Keys) : "-")}");
            Assert.That(st.HousePoints[0], Is.EqualTo(55));
            Assert.That(st.Beans, Is.EqualTo(23));
            Assert.That(st.CurrentGameState, Is.EqualTo("GSTATE030").IgnoreCase);
            int savedTick = saved.Tick;
            yield return Step(s, 60);
            h.managerStatus.AddHPointsG(100);
            Assert.That(s.LoadFrom(0), s.Message);
            yield return Frames(3);
            h = Harry(s);
            Assert.That(s.Sim.Tick, Is.EqualTo(savedTick));
            Assert.That(h.managerStatus.GetHPointsG(), Is.EqualTo(55), "house points as saved");
            var entry = HP.Game.HP2.Hp2LevelFlow.EntryTravel(s.Hp2Sim.World);
            Assert.That(entry != null && (string)entry["CurrentGameState"] == "GSTATE030", "the entry travel is kept for LoadGame 0");
            Shot(s, ui, "ui_after_load");

            var host = Hp2MenuHost.Create(null, ui);
            host.ReplaceOptionsPages = false;   // the ported FEInputPage/FESoundVideoPage (L68: the remake's settings otherwise)
            _cleanup.Add(host);
            host.SlotStore = s.Saves;
            Assert.That(host.OpenMain(1));
            yield return Frames(3);
            host.Click("loadgame");
            yield return Frames(4);
            Assert.That(host.PageName, Is.EqualTo("slots"));
            Note("slots: " + string.Join(" || ", host.SlotTexts));
            Assert.That(host.SlotTexts[0], Does.Contain("Ch1Rictusempra").And.Contain("beans 23"));
            Assert.That(host.SlotTexts[1], Does.Contain("Empty"));
            Shot(s, ui, "ui_slots_load");
            host.Escape();
            yield return Frames(2);
            Assert.That(host.PageName, Is.EqualTo("main"));
            host.Click("remake-credits");
            yield return new WaitForSecondsRealtime(3f);   // 30 px/s: the first lines are in the window after ~1 s
            yield return Frames(2);
            Assert.That(host.PageName, Is.EqualTo("credits"));
            Note($"credits: {host.CreditLinesDrawn} lines drawn; texts {string.Join(" | ", host.Texts.Take(12))}");
            Shot(s, ui, "ui_credits");
            Assert.That(host.CreditLinesDrawn, Is.GreaterThan(0), "HPCredits.int lines scroll");
            host.Escape();
            yield return Frames(2);
            Assert.That(host.PageName, Is.EqualTo("main"));
            host.Close();
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }
    }
}
