using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP3.kwGame;
using HP.Sim.Engine;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H3.25 (hp3content17), muted (-mute), hidden batch editor: the end of HP3's story on screen.
    /// • Hp3LastDay_AchievementsPage: HP3_GroundsHub at GState100 — 10510TaskedLastDay ends with MenuObject_FinalDay: the
    ///   achievements page (HPPageAchievements) appears with the list of a fresh game (0/10 shields … 0/8 passwords, 0/80
    ///   cards, every check Check_No), the game pauses under it; Back → the sim's 10531EndLastDayNO, the page closes and
    ///   the game runs again. Capture achievements_page.
    /// • Hp3LastDay_FinalCredits: HP3_Final at GState100 — 10530EndLastDayYes_EndGame's RunFinalCredits: the credits roll
    ///   (HPPageCredits over the install's credits.txt) is drawn over the HUD ("credits" in the HUD's drawn items) and
    ///   scrolls; Esc's ExitCredits ends the final credits (the sim's bFinalCredits cleared). Captures credits_*.
    /// Captures/log: work\logs\unity\hp3_unity\hp3lastday\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3LastDay
    /// </summary>
    public sealed class Hp3LastDayPlayModeTests
    {
        const int W = 1280, H = 720;
        GameSession _s;
        GameUi _ui;
        string _dir;
        readonly StringBuilder _log = new StringBuilder();

        static string OutDir()
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "hp3lastday");
            Directory.CreateDirectory(d);
            return d;
        }

        Hp3Simulation Sim => _s.Hp3Sim;

        IEnumerator Start(string map, string state)
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            TempSettings();
            _dir = OutDir();
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP3, Hp3GameState = state, AutoJoinKeyboard = false, CaptureMode = true,
                CaptureWidth = W, CaptureHeight = H, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                ScriptedInput = (tick, slot) => PlayerInputFrame.Neutral,
            };
            _s = GameSession.Create(opt);
            Assert.That(_s.Hp3Sim, Is.Not.Null, _s.Message);
            _s.Runner.AutoRun = false;
            _s.AutoSaves = false;
            _ui = GameUi.Create(null, true, W, H);
            _ui.DebugOverlay = false;
            _ui.AttachSession(_s);
            yield return Frames(3);
        }

        void Shot(string name)
        {
            File.WriteAllBytes(Path.Combine(_dir, name + ".png"), _s.CapturePng(_ui.UiTexture));
            Note("shot " + name);
        }

        void Note(string s) { _log.AppendLine($"{_s?.Sim?.Tick},{s}"); Debug.Log("[HP3 last day test] " + s); }

        void Finish(string name)
        {
            if (_dir != null) File.WriteAllText(Path.Combine(_dir, name + ".log"), _log.ToString());
            if (_ui != null) Object.Destroy(_ui.gameObject);
            if (_s != null) Object.Destroy(_s.gameObject);
            _ui = null; _s = null;
            DestroySettings();
        }

        /// <summary>Steps the game (≤ <paramref name="ticks"/>) with a frame every 30 ticks, until <paramref name="until"/>.</summary>
        IEnumerator StepUntil(int ticks, System.Func<bool> until)
        {
            for (int i = 0; i < ticks && !until(); i++)
            {
                if (!_s.Runner.Paused) _s.Runner.StepOnce();
                if (i % 30 == 29) yield return null;
            }
            yield return Frames(2);
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3LastDay_AchievementsPage()
        {
            try
            {
                yield return Start("HP3_GroundsHub", "GState100");
                yield return StepUntil(60 * 90, () => _ui.Hp3AchievementsPageOpen);
                Note($"page {_ui.Hp3AchievementsPageOpen} at t{Sim.World.Level.TimeSeconds:0.0}; scene {KWCutScene.Playing(Sim.World)?.ScriptFileName}");
                Assert.That(_ui.Hp3AchievementsPageOpen, Is.True, "MenuObject_FinalDay opens the achievements page");
                Assert.That(_s.Runner.Paused, Is.True, "HPPageAchievements: SetPause(true)");
                var root = _ui.Root.Q<VisualElement>("hp3-achievements");
                Assert.That(root, Is.Not.Null);
                Assert.That(root.Q<Label>("hp3-ach-title").text, Is.EqualTo("Achievements List"));
                Assert.That(root.Q<Label>("hp3-ach-txt6").text, Is.EqualTo("Portrait Passwords"));
                string[] want = { "0/10", "0/10", "0/10", "0/5", "0/5", "0/5", "0/8", "0/80" };
                for (int i = 0; i < 8; i++) Assert.That(root.Q<Label>($"hp3-ach-score{i}").text, Is.EqualTo(want[i]), $"row {i}");
                Assert.That(root.Q<VisualElement>("hp3-ach-check0").resolvedStyle.backgroundImage.texture, Is.Not.Null, "Check_No drawn");
                yield return Frames(3);
                Shot("achievements_page");

                _ui.Hp3AchievementsBack();
                yield return Frames(2);
                Assert.That(_ui.Hp3AchievementsPageOpen, Is.False);
                Assert.That(_s.Runner.Paused, Is.False, "UnPause");
                yield return StepUntil(60 * 10, () => CutLog.Lines(Sim.World).Any(l => l.Contains("10531ENDLASTDAYNO")));
                Note("after Back: " + string.Join(" | ", CutLog.Lines(Sim.World).Where(l => l.Contains("Achievements") || l.Contains("MenuObject")).TakeLast(4)));
                Assert.That(CutLog.Lines(Sim.World).Any(l => l.Contains("HPPageAchievements Back: all done False")), Is.True);
                Assert.That(CutLog.Lines(Sim.World).Any(l => l.Contains("10531ENDLASTDAYNO")), Is.True, "the list not done → 10531EndLastDayNO");
                yield return Frames(3);
                Shot("achievements_back");
            }
            finally { Finish("achievements"); }
        }

        /// <summary>
        /// Fred and George's vendor page (HPPageVendor) in HP3_InsideHub at GState060. **Staging (not by input):** 10
        /// cauldron cakes put into the hero's collection and the scroll's Bump called with the hero (the shop is on the
        /// seventh floor; the purchase by input is the sim test Hp3VendorTests.Vendor_BuyAllPasswords_ByInput). The page
        /// shows the next password (Bertie Bott: vendor_popup_7, cost 10) with Buy / Don't Buy; Buy → the password owned.
        /// Capture vendor_page.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3LastDay_VendorPage()
        {
            try
            {
                yield return Start("HP3_InsideHub", "GState060");
                yield return StepUntil(60 * 30, () => KWCutScene.Playing(Sim.World) == null && Sim.World.Level.PlayerHeroActor != null);
                var hero = Sim.World.Level.PlayerHeroActor;
                (Sim.World.Level.InventoryCarrierPawn as KWPawn).AddToInventoryCollection(typeof(HP.Game.HP3.HGame.CauldronCakeCollection), 10);
                var scroll = Sim.World.AllActors<HP.Game.HP3.HGame.VI_PortraitPassword>().OrderBy(s => s.ObjectName.ToString()).First();
                scroll.Bump(hero);   // staging, see the summary
                yield return StepUntil(60 * 20, () => _ui.Hp3VendorPageOpen);
                Note($"vendor page {_ui.Hp3VendorPageOpen}; manager {Hp3Game.VendorManagerOf(Sim.World).GetStateName()}");
                Assert.That(_ui.Hp3VendorPageOpen, Is.True);
                var root = _ui.Root.Q<VisualElement>("hp3-vendor");
                Assert.That(root.Q<Label>("hp3-vendor-info0").text, Is.EqualTo("Portrait Password"));
                Assert.That(root.Q<Label>("hp3-vendor-info1").text, Does.Contain("Bertie Bott"));
                Assert.That(root.Q<Label>("hp3-vendor-cost").text, Is.EqualTo("10"));
                Assert.That(root.Q<Button>("hp3-vendor-yes"), Is.Not.Null);
                yield return Frames(3);
                Shot("vendor_page");
                _ui.Hp3VendorClick(true);
                yield return Frames(2);
                Assert.That(_ui.Hp3VendorPageOpen, Is.False);
                yield return StepUntil(60 * 30, () => Hp3Game.VendorManagerOf(Sim.World).GetStateName() == "Idle");
                Assert.That(Hp3Game.PortraitPasswordManagerOf(Sim.World).GetOwnedPortraitPasswordCount(), Is.EqualTo(1));
            }
            finally { Finish("vendor"); }
        }

        /// <summary>
        /// H3.27: the vendor page for a wizard card in HP3_InsideHub at GState060. **Staging (not by input):** the hero
        /// placed at the shop's tables and VI_WizardCard0's Bump called with the hero (the purchase by input is the sim test
        /// Hp3VendorGoodsTests.Shop_FrogAndCards_ByInput). The page shows the card (WC_GroganStump: "Grogan Stump", its
        /// picture, 25 pumpkin pasties — unaffordable: OK only); the tables' cards are drawn with their own cards. Captures
        /// shop_tables, vendor_card_page.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3LastDay_VendorCardPage()
        {
            try
            {
                yield return Start("HP3_InsideHub", "GState060");
                // The level's start: CutFactory's manufacturing (SendPlayerStartEvent → the cards' PostPersistentDataRestored)
                // and the opening scene 6130TaskedTrans.
                yield return StepUntil(60 * 5, () => CutLog.Lines(Sim.World).Any(l => l.Contains("VI_WizardCard0 PostPersistentDataRestored")));
                bool scene = false;
                yield return StepUntil(60 * 150, () => { if (KWCutScene.Playing(Sim.World) != null) scene = true; return scene && KWCutScene.Playing(Sim.World) == null && Sim.World.Level.PlayerHeroActor != null; });
                var hero = Sim.World.Level.PlayerHeroActor;
                hero.SetLocation(new HP.Sim.Vector(150f, -2300f, 2152.65f));   // staging, see the summary
                hero.SetRotation(new HP.Sim.Rotator(0, 32768, 0));
                yield return StepUntil(60 * 2, () => false);   // the camera follows the placed hero
                yield return Frames(3);
                Shot("shop_tables");
                var card = Sim.World.AllActors<HP.Game.HP3.HGame.VI_WizardCard>().First(c => c.ObjectName == "VI_WizardCard0");
                Note("log: " + string.Join(" | ", CutLog.Lines(Sim.World).Where(l => l.Contains("PostPersistentDataRestored") || l.Contains("PlayerStart")).Take(12)));
                Note($"card {card.ObjectName} sells {card.WizardCardClass?.Name} {card.cost} {card.CurrencyType} hidden {card.bHidden} phys {card.Physics}");
                Assert.That(card.WizardCardClass?.Name, Is.EqualTo("WC_GroganStump"));
                card.Bump(hero);   // staging
                yield return StepUntil(60 * 20, () => _ui.Hp3VendorPageOpen);
                Assert.That(_ui.Hp3VendorPageOpen, Is.True);
                var root = _ui.Root.Q<VisualElement>("hp3-vendor");
                Assert.That(root.Q<Label>("hp3-vendor-info0").text, Is.EqualTo("Grogan Stump"));
                Assert.That(root.Q<Label>("hp3-vendor-info1").text, Does.Contain("Minister for Magic"));
                Assert.That(root.Q<Label>("hp3-vendor-cost").text, Is.EqualTo("25"));
                Assert.That(root.Q<VisualElement>("hp3-vendor-item").style.backgroundImage.value.texture, Is.Not.Null, "the card's picture");
                yield return Frames(3);
                Shot("vendor_card_page");
                _ui.Hp3VendorClick(false);
                yield return Frames(2);
                Assert.That(_ui.Hp3VendorPageOpen, Is.False);
            }
            finally { Finish("vendor_card"); }
        }

        /// <summary>H3.26: HP3_COMC at GState060 — HippoFlyGame's Menu: Buckbeak's track menu (HPPageHippoFlyMenu) appears
        /// (track 1 open, 2–5 locked, no cards), the game pauses under it; Play → the first track starts (the page closes, the
        /// game runs: WaitingForMiniGameStart / PlayingMiniGame). Capture hippo_menu.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3LastDay_HippoMenu()
        {
            try
            {
                yield return Start("HP3_COMC", "GState060");
                yield return StepUntil(60 * 90, () => _ui.Hp3HippoMenuOpen);
                Note($"menu {_ui.Hp3HippoMenuOpen} at t{Sim.World.Level.TimeSeconds:0.0}; scene {KWCutScene.Playing(Sim.World)?.ScriptFileName}");
                Assert.That(_ui.Hp3HippoMenuOpen, Is.True, "HippoFlyGame.Menu opens the track menu");
                Assert.That(_s.Runner.Paused, Is.True, "HPPageHippoFlyMenu: SetPause(true)");
                var root = _ui.Root.Q<VisualElement>("hp3-hippo");
                Assert.That(root.Q<Label>("hp3-hippo-title").text, Is.EqualTo("Hippogriff Course Selection"));
                Assert.That(root.Q<Button>("hp3-hippo-track0").enabledSelf, Is.True);
                Assert.That(root.Q<Button>("hp3-hippo-track1").enabledSelf, Is.False, "track 2 locked");
                Assert.That(root.Q<Button>("hp3-hippo-play").text, Is.EqualTo("Play"));
                yield return Frames(3);
                Shot("hippo_menu");
                Assert.That(_ui.Hp3HippoPlay(), Is.True);
                yield return Frames(2);
                Assert.That(_ui.Hp3HippoMenuOpen, Is.False);
                Assert.That(_s.Runner.Paused, Is.False);
                var g = Sim.World.Actors.OfType<HP.Game.HP3.HGame.HippoFlyGame>().First(x => x.Tag == "HippoFlyGame");
                Note($"after Play: game {g.GetStateName()} track {g.CurGame.Track}");
                Assert.That(g.GetStateName().ToString() == "WaitingForMiniGameStart" || g.GetStateName().ToString() == "PlayingMiniGame", Is.True, "the track starts");
                Assert.That(g.CurGame.Track, Is.EqualTo(0));
            }
            finally { Finish("hippo"); }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Hp3LastDay_FinalCredits()
        {
            try
            {
                yield return Start("HP3_Final", "GState100");
                yield return StepUntil(60 * 120, () => Sim.FinalCreditsOpen);
                Note($"credits {Sim.FinalCreditsOpen} at t{Sim.World.Level.TimeSeconds:0.0}");
                Assert.That(Sim.FinalCreditsOpen, Is.True, "RunFinalCredits");
                for (int i = 0; i < 10; i++) { _s.Runner.StepOnce(); yield return null; }
                Assert.That(_ui.Hp3Credits, Is.Not.Null, "the credits roll runs");
                Assert.That(_ui.Hp3Credits.FileString.Count, Is.GreaterThan(400), "credits.txt read");
                // Fast-forward the page's real-time timer (0.5 s per frame) to the first names, then capture.
                _ui.Hp3CreditsFixedStep = 0.5f;
                for (int i = 0; i < 12; i++) { _s.Runner.StepOnce(); yield return null; }
                _ui.Hp3CreditsFixedStep = 0f;
                for (int i = 0; i < 3; i++) { _s.Runner.StepOnce(); yield return null; }
                var drawn = Hp3HudRenderer.LastItems(0);
                Note($"hud {drawn}; index {_ui.Hp3Credits.StringIndex}; lines " + string.Join(" / ", _ui.Hp3Credits.LS.Where(l => l.Valid && l.Text != "").Select(l => $"{l.Text}@{l.Y:0.00}")));
                var fr = _s.Hud?.FrameForView(0, -1);
                Note($"frame {fr?.SizeX}x{fr?.SizeY} items {fr?.Items.Count}: " + string.Join(" / ", (fr?.Items ?? new System.Collections.Generic.List<HPRemake.Simulation.CanvasItem>()).Take(4).Select(i => $"{i.Texture} {i.X},{i.Y} {i.W}x{i.H} rgb {i.R},{i.G},{i.B} f {i.PolyFlags:x}")));
                {
                    var rt = _ui.UiTexture; var prev = RenderTexture.active; RenderTexture.active = rt;
                    var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false); t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); t.Apply(); RenderTexture.active = prev;
                    var corner = t.GetPixel(5, 5);
                    Note($"ui rt {rt.width}x{rt.height} px(200,150)={t.GetPixel(200, 150)} px(640,100)={t.GetPixel(640, 100)} px(1200,700)={t.GetPixel(1200, 700)}");
                    Object.Destroy(t);
                    // The page's black KWMenu.HUD.CutBorder tile: the UI layer is opaque black away from the text.
                    Assert.That(corner.a, Is.GreaterThan(0.99f)); Assert.That(corner.r + corner.g + corner.b, Is.LessThan(0.01f));
                }
                Assert.That(drawn, Does.Contain("credits"));
                Assert.That(_ui.Hp3Credits.StringIndex, Is.GreaterThan(18));
                Shot("credits_roll");
                // H3.26: the two layers apart (the end scene's figures over the black page — which layer holds them).
                File.WriteAllBytes(Path.Combine(_dir, "credits_scene.png"), _s.CapturePng(null));
                {
                    var rt = _ui.UiTexture; var prev = RenderTexture.active; RenderTexture.active = rt;
                    var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false); t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); t.Apply(); RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(_dir, "credits_ui.png"), t.EncodeToPNG());
                    // the same layer read back as CapturePng does (Graphics.Blit into an sRGB ARGB32 temporary)
                    var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(rt, tmp);
                    RenderTexture.active = tmp;
                    var tb = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false); tb.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tb.Apply(); RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(tmp);
                    int bh = 0; foreach (var c in tb.GetPixels32()) if (c.a < 250) bh++;
                    Note($"ui layer through Blit: {bh} pixels with alpha < 250; px(220,120)={tb.GetPixel(220, 120)} direct {t.GetPixel(220, 120)}");
                    File.WriteAllBytes(Path.Combine(_dir, "credits_ui_blit.png"), tb.EncodeToPNG());
                    var png = _s.CapturePng(_ui.UiTexture);
                    var dec = new Texture2D(2, 2); dec.LoadImage(png);
                    Note($"composite {dec.width}x{dec.height} px(220,120)={dec.GetPixel(220, 120)} px(640,400)={dec.GetPixel(640, 400)}; capture {_s.Options.CaptureWidth}x{_s.Options.CaptureHeight}");
                    // H3.26: the capture is opaque and black where the page is (Hermione's figure was at (220, 120)).
                    Assert.That(dec.GetPixel(220, 120).a, Is.EqualTo(1f));
                    Assert.That(dec.GetPixel(220, 120).r + dec.GetPixel(220, 120).g + dec.GetPixel(220, 120).b, Is.LessThan(0.01f));
                    Object.Destroy(dec);
                    Object.Destroy(tb);
                    int holes = 0;
                    foreach (var c in t.GetPixels32()) if (c.a < 250) holes++;
                    Note($"ui layer: {holes} pixels with alpha < 250 of {t.width * t.height}");
                    Object.Destroy(t);
                }

                Assert.That(_ui.ShowHp3Pause(), Is.True, "Esc on the credits: ExitCredits");
                yield return Frames(2);
                Assert.That(Sim.FinalCreditsOpen, Is.False, "bFinalCredits cleared");
                Assert.That(_ui.Hp3Credits, Is.Null);
                Assert.That(_ui.Hp3PauseOpen, Is.False);
            }
            finally { Finish("credits"); }
        }
    }
}
