using System;
using System.Collections.Generic;
using HP.Sim;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Canvas = HP.Game.HP1.Engine.Canvas;
using UColor = HP.Game.HP1.Core.Object.Color;

namespace HPRemake.Game
{
    /// <summary>
    /// HP2's own menu book (hgame.FEBook; owner feedback L8, L15/L26, L36, L53), drawn with the original's art, fonts,
    /// strings and 640×480 layout through the UE1 Canvas port (as the HP1 book).
    ///
    /// What the original front end is (L53, round-4 follow-up; RE of hgame.FEBook/FEMainPage/HPConsole and a silent
    /// reference run, work\logs\unity\hp2_unity\fb5\ref_startup_*.png): the HP2 data we have is the pre-release build
    /// HPCos_021009_1205 (system\Version.txt). Its Default.ini LocalMap is startup.unr, a developer test room; HPConsole
    /// creates the FEBook with bGamePlaying set and closes it at once, so the player starts in that room with no menu. The
    /// book's main page (FEMainPage) is a developer level list (story maps at 470,220, previews at 32,210, "Exit"), shown
    /// only when a level loads with the main page current (FEBook.OnLevelLoadDone); its NewGame/LoadGame/Options/Credits
    /// buttons are declared but never created ("load" and "options" are not even pages FEBook.ChangePageNamed knows, and
    /// FEBook.SaveSelectedSlot/LoadSelectedSlot are empty). The player-facing pages are the in-game page (Esc,
    /// FEInGamePage) and the pages it opens: FEInputPage (controls), FESoundVideoPage (video/audio options), FEFolioPage,
    /// FEMapPage, FEQuidPage, FEDuelPage, FEHousepointsPage, FEChallengesPage and (debug only) FECreditsPage. HPMenu.int
    /// already holds the retail front end's strings (Select_Game "Slot 1..6", Main_Menu "Start Game", "Options" …) but no
    /// code or layout for them ships in this build.
    ///
    /// Pages here:
    /// • Main page (launcher HP2 → "Play"): FEMainPage's look — UWindowButton text in font 4 (UWindow.FontHPMenuLarge),
    ///   250/250/250, red 250/5/5 under the mouse, centred in 150×14 at (470, 220), one empty row before Exit; Esc asks
    ///   "Are you sure you want to exit?" (FEMainPage.KeyEvent). Owner feedback L36 removed the debug list.
    ///   **Not the original (labelled):** "Start Game" (Main_Menu_0005; a new game at Privet Drive with our story values)
    ///   and "Options" (Main_Menu_0004; opens the remake's settings, L68) are the declared-but-never-
    ///   created buttons, and so is "Select Saved Game" (LoadGameButton; Select_Game_0003): both open the remake's slot
    ///   page (this build has no load or slot page). Credits (debug mode only in the original) is in our list. Our additions sit apart in the place of the original's grey preview list (32, 210, its grey
    ///   96/96/112 and amber-over colours) under the caption "Remake (not in the original)": Select level, Online co-op,
    ///   Remake settings, Credits. Exit returns to our launcher (L9; the original's Exit calls Root.DoQuitGame at once).
    ///   FEMainPage.Paint's legal line (Localize "Pickup" legal_title_01: no Pickup.int in this install) is not drawn.
    /// • In-game page (Esc in an HP2 game): hand port of hgame.FEInGamePage over FEBook's InGameBackground — the icon
    ///   buttons, wet rollover icons and sounds, the counts, the objective/tooltip line, Back to game, Quit with
    ///   HPMessageBox's "Are you sure…" (Yes/No) → HP2's main page (L26). **Not the original (L68, owner 2026-11-19):** its
    ///   Options (FEInputPage) and Sound/Video (FESoundVideoPage) icons open the remake's settings over the page
    ///   (<see cref="ReplaceOptionsPages"/>; off = the ported pages below, for comparisons).
    /// • Options (FESoundVideoPage; reached only with ReplaceOptionsPages off since L68): its layout (Video: Resolution, Colour Depth, Texture Detail combos, Object Detail and
    ///   Brightness sliders; Audio: Music and Sound Volume sliders with their "Music Volume - n" labels), HPMenuOption
    ///   combo/slider art (hgame.Icons.FEComboIdle/OverTexture, FESlider/FEOverSlider/FESliderKnobTexture), the back
    ///   button (CreateBackPageButton 582, 422) and FEBook's Back1Background. The sliders behave as UWindowHSliderControl
    ///   (click left/right of the knob = one step, drag the knob). Music and Sound Volume drive our music/effects volume
    ///   (SETVOLUMES in the original). **Not the original (labelled):** the video controls show our values and do not
    ///   change them (resolution/colour depth/detail belong to our settings; the original's SetRes/MLOD/Brightness ini
    ///   writes have no counterpart); combos do not drop down.
    /// • The in-game page's other pages (Input, Folio, Map, Quidditch, Duelling, Challenges, House points) and the credits,
    ///   and the remake's slot page (new game into / load from HP2's save slots): Hp2MenuHost.Pages.cs (H2 "UI and saves").
    ///   Main page: "Select Saved Game" is the declared LoadGameButton (labelled as Start Game); "Credits" in our list.
    /// Not the original (labelled), all pages: the 4:3 page is
    /// centred with black bars on wider screens; the mouse drives it (gamepad: B/Start = Esc); text lines are wrapped by
    /// Canvas.DrawText at the page's clip instead of HPHud.DrawCutStyleText's line fitting (**uncertain** spacing).
    /// </summary>
    public sealed partial class Hp2MenuHost : MonoBehaviour
    {
        public GameApp App;
        public VisualElement Overlay { get; private set; }
        public CanvasView View { get; private set; }

        enum Page { None, InGame, Main, SoundVideo, Input, Folio, Map, Quidditch, Duel, Challenges, HousePoints, Credits, Slots }
        /// <summary>
        /// L68 (not the original, owner 2026-11-19): the options pages (FEInputPage, FESoundVideoPage) are replaced by the
        /// remake's settings. Off = the ported original pages (side-by-side comparisons).
        /// </summary>
        public bool ReplaceOptionsPages = true;
        GameUi _ui;
        /// <summary>The UI the book is drawn in (the app's, or the one it was created with in tests).</summary>
        GameUi Ui => App != null && App.Ui != null ? App.Ui : _ui;
        Page _page, _prevPage;
        GameSession _session;
        bool _pausedRunner;
        int _players = 1;
        int _closedFrame = -1, _openedFrame = -1;
        VisualElement _box;
        Canvas _canvas;
        HudBackend _backend;
        GameContentSource _src;
        float _mx = -1, _my = -1;
        string _hover, _pressed;
        bool _confirm;
        string _confirmText;
        Action _confirmYes;
        string _note;
        string _sliding;

        /// <summary>The page shown (tests, status log): "ingame", "main", "soundvideo" or null.</summary>
        public string PageName => _page == Page.None ? null : _page == Page.InGame ? "ingame" : _page.ToString().ToLowerInvariant();
        public bool IsOpen => _page != Page.None;
        /// <summary>Esc closed the menu this frame (the session must not open our pause menu with the same press).</summary>
        public bool ClosedThisFrame => _closedFrame == Time.frameCount;
        /// <summary>The buttons of the page shown (ids), for tests.</summary>
        public List<string> ButtonIds { get { var l = new List<string>(); if (_page != Page.None) foreach (var b in Buttons) l.Add(b.Id); return l; } }
        /// <summary>Clicks handled (button id), for tests.</summary>
        public readonly List<string> Log = new List<string>();
        /// <summary>The last frame drawn (tests).</summary>
        public CanvasFrame Frame => _backend?.Frame;
        /// <summary>The texts drawn in the last frame with their fonts ("text@font"), for tests.</summary>
        public readonly List<string> Texts = new List<string>();

        public static Hp2MenuHost Create(GameApp app, GameUi ui)
        {
            var go = new GameObject("HP2 menu (front end)");
            if (app != null) go.transform.SetParent(app.transform, false);
            var h = go.AddComponent<Hp2MenuHost>();
            h.App = app;
            h._ui = ui;
            h.Overlay = new VisualElement { name = "hp2menu-overlay", pickingMode = PickingMode.Position,
                                            style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0, display = DisplayStyle.None } };
            h._box = new VisualElement { name = "hp2menu-box", pickingMode = PickingMode.Ignore, style = { position = Position.Absolute } };
            h.View = new CanvasView { name = "hp2menu-canvas" };
            h._box.Add(h.View);
            h.Overlay.Add(h._box);
            h.Overlay.RegisterCallback<GeometryChangedEvent>(_ => h.Fit());
            ui.AddBelowMenu(h.Overlay);
            return h;
        }

        void Fit()
        {
            var r = Overlay.layout;
            if (r.width <= 0 || r.height <= 0) return;
            float h = r.height, w = h * 4f / 3f;
            if (w > r.width) { w = r.width; h = w * 3f / 4f; }
            _box.style.left = (r.width - w) / 2; _box.style.top = (r.height - h) / 2;
            _box.style.width = w; _box.style.height = h;
        }

        bool Setup()
        {
            var src = _session?.Level?.Source ?? GameContentSource.SharedHp2;
            if (src == null) return false;
            if (_src != src)
            {
                _src = src;
                _backend = new HudBackend { Content = new CanvasContent(src), Game = src.Game };
                _backend.Frame.SizeX = 640;
                _backend.Frame.SizeY = 480;
                _canvas = new Canvas(_backend, 640, 480);
                View.Content = src;
            }
            return true;
        }

        /// <summary>FEBook.EscFromConsole: the in-game page over the paused game (single player and local co-op).</summary>
        public bool OpenInGame(GameSession s)
        {
            if (s == null || ClosedThisFrame) return ClosedThisFrame;
            _session = s;
            if (!Setup()) return false;
            ChangePage(Page.InGame);
            _prevPage = Page.None;
            _openedFrame = Time.frameCount;
            s.MenuOpen = true;
            // HPConsole.LaunchUWindow(true): the game pauses while the book is open (online: keeps running, as our pause).
            _pausedRunner = s.Runner != null && !s.Runner.Paused && s.Role == NetRole.Offline;
            if (_pausedRunner) s.Runner.Paused = true;
            Overlay.style.display = DisplayStyle.Flex;
            Overlay.style.backgroundColor = new StyleColor(Color.black);
            Log.Add("open ingame");
            return true;
        }

        /// <summary>
        /// hgame.QuidditchKiosk (H2.12): the board's request (HPConsole.LaunchUWindow + menuBook.OpenBook("QUID")): the book
        /// opens on the Quidditch page with no previous page, so its boxes start matches; the game pauses while it is open.
        /// </summary>
        public bool OpenQuidditchFromBoard(GameSession s) => OpenFromGame(s, Page.Quidditch, "open quidditch (board)");

        /// <summary>
        /// hgame.WizDuelKiosk (H2.13): the duelling club's board (HPConsole.LaunchUWindow + menuBook.OpenBook("DUEL")): the book
        /// opens on the duelling page (FEDuelPage) with no previous page; the game pauses while it is open.
        /// </summary>
        public bool OpenDuelFromBoard(GameSession s) => OpenFromGame(s, Page.Duel, "open duel (board)");

        /// <summary>
        /// hgame.harry.CutCommand RunCredits (the Credits map's script, H2.12 follow-up): menuBook.RunTheCredits — the book
        /// opens on the credits page (FECreditsPage); the game pauses while it is open.
        /// </summary>
        public bool OpenCreditsFromGame(GameSession s)
        {
            if (!OpenFromGame(s, Page.Credits, "open credits (RunCredits)")) return false;
            // U1 (step 5): FEBook.bInEndGame re-shows the credits whenever the book closes and the original build has no
            // exit from there; with the launcher in place of the main menu the credits' end returns to the launcher.
            _creditsEndGame = App != null && !App.OriginalMainMenu;
            return true;
        }

        /// <summary>U1: the credits page opened by the game's end (RunCredits) ends the game on close (launcher mode).</summary>
        bool _creditsEndGame;
        /// <summary>U1: a page opened as a launcher extra (no game): closing it returns to the launcher's HP2 screen.</summary>
        bool _launcherExtra;

        /// <summary>
        /// U1 (step 5): the launcher's HP2 "Credits" extra — FECreditsPage (debug only in the original build) with no game;
        /// Esc / Back returns to the launcher's HP2 start screen.
        /// </summary>
        public bool OpenCreditsFromLauncher(int players)
        {
            _session = null;
            if (!Setup()) return false;
            _players = Mathf.Clamp(players, 1, LocalPlayerManager.MaxPlayers);
            _page = Page.None;
            ChangePage(Page.Credits);
            _prevPage = Page.None;
            _openedFrame = Time.frameCount;
            _launcherExtra = true;
            Overlay.style.display = DisplayStyle.Flex;
            Overlay.style.backgroundColor = new StyleColor(Color.black);
            Log.Add("open credits (launcher)");
            return true;
        }

        bool OpenFromGame(GameSession s, Page page, string log)
        {
            if (s == null || IsOpen) return false;
            _session = s;
            if (!Setup()) return false;
            _page = Page.None;
            ChangePage(page);
            _prevPage = Page.None;
            _openedFrame = Time.frameCount;
            s.MenuOpen = true;
            _pausedRunner = s.Runner != null && !s.Runner.Paused && s.Role == NetRole.Offline;
            if (_pausedRunner) s.Runner.Paused = true;
            Overlay.style.display = DisplayStyle.Flex;
            Overlay.style.backgroundColor = new StyleColor(Color.black);
            Log.Add(log);
            return true;
        }

        /// <summary>The main page from the launcher (no game running).</summary>
        public bool OpenMain(int players)
        {
            _session = null;
            if (!Setup()) return false;
            _players = Mathf.Clamp(players, 1, LocalPlayerManager.MaxPlayers);
            ChangePage(Page.Main);
            _prevPage = Page.None;
            _openedFrame = Time.frameCount;
            Overlay.style.display = DisplayStyle.Flex;
            Overlay.style.backgroundColor = new StyleColor(Color.black);
            Log.Add("open main");
            return true;
        }

        /// <summary>FEBook.ChangePage: the previous page is remembered (Back / Esc return to it).</summary>
        void ChangePage(Page p)
        {
            // Not the original (owner feedback L68, 2026-11-19; as HP1's FEBook.ReplaceOptionsPage since 2026-11-13): the
            // options pages (FEInputPage from the in-game page's Options icon, FESoundVideoPage from its Sound/Video icon
            // and from the main page's Options) open the remake's settings over the book instead; the book stays on the
            // page it was on and Back/Esc there returns to it. The ports stay for the side-by-side comparison
            // (ReplaceOptionsPages = false).
            if ((p == Page.SoundVideo || p == Page.Input) && ReplaceOptionsPages && Ui != null)
            {
                Log.Add("settings " + (p == Page.Input ? "FEInputPage" : "FESoundVideoPage"));
                var ui = Ui;
                ui.ShowGameSettings("hp2pc", () => ui.CloseMenu()); // U2: HP2's own settings section
                return;
            }
            if (_page != p) _prevPage = _page;
            _page = p;
            _confirm = false; _note = null; _hover = null; _pressed = null; _sliding = null;
            if (p == Page.SoundVideo) LoadAvailableSettings();
            PreSwitchPage(p);
            Log.Add("page " + PageName);
        }

        /// <summary>FEBook.CloseBook.</summary>
        public void Close()
        {
            if (_page == Page.None) return;
            if (_session != null)
            {
                _session.MenuOpen = false;
                if (_pausedRunner && _session.Runner != null) _session.Runner.Paused = false;
            }
            _pausedRunner = false;
            _page = _prevPage = Page.None;
            _closedFrame = Time.frameCount;
            Overlay.style.display = DisplayStyle.None;
            Log.Add("close");
            bool extra = _launcherExtra, endGame = _creditsEndGame;
            _launcherExtra = _creditsEndGame = false;
            if (App == null) return;
            if (endGame) { Log.Add("credits end -> launcher"); App.Ui.LeaveSession?.Invoke(); }
            else if (extra) App.ReturnToLauncher("hp2pc");
        }

        // ------------------------------------------------------------------------------------------ pages

        sealed class Btn
        {
            public string Id;
            public float X, Y, W, H;
            public string Up, Ro;
            public string TipKey, Tip;
            public string ClickSound, RoSound;
            public string Text;          // text buttons (FEMainPage)
            public UColor TextColor, OverColor;
            public string Url;
            // The book's other pages (Hp2MenuHost.Pages.cs): UWindowButton/UWindowLabelControl text placement and art.
            /// <summary>TA_Left 0, TA_Center 1, TA_Right 2.</summary>
            public int Align = 1;
            public bool Shadow, Label, Stretched;
            public ObjRef Font;
            /// <summary>OverTexture (drawn instead of Up while the mouse is over the control).</summary>
            public string Over;
        }

        const string Rollover1 = "HPSounds.menu_sfx.GUI_Esc_Rollover1", Rollover2 = "HPSounds.menu_sfx.GUI_Esc_Rollover2",
                     Rollover3 = "HPSounds.menu_sfx.GUI_Esc_Rollover3", Rollover4 = "HPSounds.menu_sfx.GUI_Esc_Rollover4";
        const string Click1 = "HPSounds.menu_sfx.GUI_Esc_Click1", Click2 = "HPSounds.menu_sfx.GUI_Esc_Click2",
                     Click3 = "HPSounds.menu_sfx.GUI_Esc_Click3", Click5 = "HPSounds.menu_sfx.GUI_Esc_Click5";

        /// <summary>hgame.FEInGamePage.Created + baseFEPage.CreateBackPageButton(578, 338): place, art, tooltip, sounds.</summary>
        static readonly Btn[] InGameButtons =
        {
            new Btn { Id = "potions", X = 30, Y = 16, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2MenuWPotion", TipKey = "InGameMenu_0020" },
            new Btn { Id = "mucus", X = 110, Y = 16, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2MenuFMucus", TipKey = "InGameMenu_0008" },
            new Btn { Id = "bark", X = 192, Y = 16, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2MenuWBark", TipKey = "InGameMenu_0019" },
            new Btn { Id = "beans", X = 416, Y = 16, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2MenuJellyBeans", TipKey = "InGameMenu_0013" },
            new Btn { Id = "secrets", X = 532, Y = 16, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2MenuSecrets", TipKey = "Report_Card_0006" },
            new Btn { Id = "housepoints", X = 278, Y = 5, W = 70, H = 98, Up = "HP2_Menu.Icons.HP2GriffindorCrest", Ro = "HP2_Menu.Icons.HP2GriffindorCrestWet", TipKey = "InGameMenu_0046", ClickSound = Click3, RoSound = Rollover1 },
            new Btn { Id = "challenges", X = 146, Y = 114, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2MenuChallenges", Ro = "HP2_Menu.HP2ChallengesBarWet", TipKey = "InGameMenu_0044", ClickSound = Click1, RoSound = Rollover2 },
            new Btn { Id = "duel", X = 146, Y = 248, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2MenuWizardDuel", Ro = "HP2_Menu.Icons.HP2MenuWizardDuelWet", TipKey = "InGameMenu_0043", ClickSound = Click1, RoSound = Rollover2 },
            new Btn { Id = "folio", X = 252, Y = 134, W = 136, H = 168, Up = "HP2_Menu.Icons.HP2MenuFolioButtonIdle", Ro = "HP2_Menu.Icons.HP2MenuFolioButtonIdle", TipKey = "InGameMenu_0004", ClickSound = Click2, RoSound = Rollover3 },
            new Btn { Id = "map", X = 438, Y = 114, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2Maps", Ro = "HP2_Menu.Icons.HP2MapsWet", TipKey = "InGameMenu_0045", ClickSound = Click1, RoSound = Rollover2 },
            new Btn { Id = "quidditch", X = 438, Y = 248, W = 64, H = 64, Up = "HP2_Menu.Icons.HP2MenuQuidditch", Ro = "HP2_Menu.Icons.HP2MenuQuidditchWet", TipKey = "InGameMenu_0042", ClickSound = Click1, RoSound = Rollover2 },
            new Btn { Id = "quit", X = 12, Y = 338, W = 48, H = 48, Up = "HP2_Menu.Icons.HP2MenuQuit", Ro = "HP2_Menu.Icons.HP2MenuQuitWet", TipKey = "InGameMenu_0002", ClickSound = Click5, RoSound = Rollover4 },
            new Btn { Id = "input", X = 72, Y = 338, W = 48, H = 48, Up = "HP2_Menu.Icons.HP2Options", Ro = "HP2_Menu.Icons.HP2OptionsWet", TipKey = "InGameMenu_0047", ClickSound = Click5, RoSound = Rollover4 },
            new Btn { Id = "soundvideo", X = 520, Y = 338, W = 48, H = 48, Up = "HP2_Menu.Icons.HP2MenuSoundOptions", Ro = "HP2_Menu.Icons.HP2MenuSoundOptionsWet", TipKey = "InGameMenu_0048", ClickSound = Click5, RoSound = Rollover4 },
            new Btn { Id = "back", X = 578, Y = 338, W = 48, H = 48, Up = "HP2_Menu.Icons.HP2MenuBackToGame", Ro = "HP2_Menu.Icons.HP2MenuBackToGameWet", TipKey = "Main_Menu_0010", ClickSound = Click5, RoSound = Rollover4 },
        };

        static readonly string[] InGameBackground = { "hgame.Icons.FEInGameBackTexture1", "hgame.Icons.FEInGameBackTexture2", "hgame.Icons.FEInGameBackTexture3",
                                                      "hgame.Icons.FEInGameBackTexture4", "hgame.Icons.FEInGameBackTexture5", "hgame.Icons.FEInGameBackTexture6" };
        static readonly string[] Back1Background = { "hgame.Icons.FEBack1Texture1", "hgame.Icons.FEBack1Texture2", "hgame.Icons.FEBack1Texture3",
                                                     "hgame.Icons.FEBack1Texture4", "hgame.Icons.FEBack1Texture5", "hgame.Icons.FEBack1Texture6" };

        List<Btn> _mainButtons;

        /// <summary>
        /// The main page's buttons (see the class summary). FEMainPage.Created's column: (470, 220), 150×14, font 4, white
        /// 250 with red 250/5/5 under the mouse (bColorOver), one empty row before Exit. Our additions in the place of its
        /// preview list: (32, 210), grey 96/96/112 (A 192) with amber 128/96/5 under the mouse.
        /// </summary>
        List<Btn> MainButtons()
        {
            if (_mainButtons != null) return _mainButtons;
            var l = new List<Btn>();
            float x = 470f, y = 220f, w = 150f, h = 14f;
            var white = new UColor { R = 250, G = 250, B = 250, A = 255 };
            var red = new UColor { R = 250, G = 5, B = 5, A = 255 };
            l.Add(new Btn { Id = "newgame", X = x, Y = y, W = w, H = h, Text = Loc("Main_Menu_0005") ?? "Start Game", TextColor = white, OverColor = red, Url = NewGameMap,
                            Tip = "A new game at Privet Drive in a save slot (not the original: the button is declared but never created in this build)" });
            y += h;
            // FEMainPage.LoadGameButton (declared, never created); its label from HPMenu.int's Select_Game strings.
            l.Add(new Btn { Id = "loadgame", X = x, Y = y, W = w, H = h, Text = Loc("Select_Game_0003") ?? "Select Saved Game", TextColor = white, OverColor = red,
                            Tip = "Load a saved game (not the original: this build has no load page; the slot page is the remake's)" });
            y += h;
            l.Add(new Btn { Id = "options", X = x, Y = y, W = w, H = h, Text = Loc("Main_Menu_0004") ?? "Options", TextColor = white, OverColor = red,
                            Tip = "The remake's settings (not the original: no options button on this build's main page; L68)" });
            y += 2 * h;
            l.Add(new Btn { Id = "exit", X = x, Y = y, W = w, H = h, Text = Loc("Main_Menu_0000") ?? "Exit", TextColor = white, OverColor = red, Tip = "Back to the launcher" });
            // Our additions (not the original), apart from the original's buttons.
            var grey = new UColor { R = 96, G = 96, B = 112, A = 192 };
            var amber = new UColor { R = 128, G = 96, B = 5, A = 255 };
            x = 32f; y = 210f;
            l.Add(new Btn { Id = "remake-levels", X = x, Y = y, W = w, H = h, Text = "Select level", TextColor = grey, OverColor = amber, Tip = "Our level select (remake addition)" });
            y += h;
            l.Add(new Btn { Id = "remake-online", X = x, Y = y, W = w, H = h, Text = "Online co-op", TextColor = grey, OverColor = amber, Tip = "Host or join an online game (remake addition)" });
            y += h;
            l.Add(new Btn { Id = "remake-settings", X = x, Y = y, W = w, H = h, Text = "Remake settings", TextColor = grey, OverColor = amber, Tip = "Our settings: controls, modern options (remake addition)" });
            y += h;
            l.Add(new Btn { Id = "remake-credits", X = x, Y = y, W = w, H = h, Text = "Credits", TextColor = grey, OverColor = amber,
                            Tip = "FECreditsPage (the original shows it from the in-game page in debug mode only)" });
            // The experimental PvP duel (H2.11) is not on this page any more (owner feedback 2026-11-19 (1)): it is a mode of
            // the online lobby (Online co-op) and a tile of the launcher's Local co-op start screen.
            return _mainButtons = l;
        }
        const float RemakeCaptionY = 192f;
        const string RemakeCaption = "Remake (not in the original)";

        /// <summary>The map a new game starts on (the story's first level).</summary>
        public const string NewGameMap = "PrivetDr";

        // --- FESoundVideoPage ---------------------------------------------------------------------------------------
        // Created(): fLeftMargin 80, fLeftMarginIndent 160, fRightMargin 400; combos 180×24, sliders 133×24; labels font 1
        // (TahomaB10) in LabelTextColor 40/180/40, group labels and Lo/Hi texts white (font 1 / font 0); vertSpacing 40.
        static readonly UColor LabelGreen = new UColor { R = 40, G = 180, B = 40, A = 255 }, GroupWhite = new UColor { R = 255, G = 255, B = 255, A = 255 },
                               ButtonGrey = new UColor { R = 200, G = 200, B = 200, A = 255 };

        sealed class Slider { public string Id; public float X, Y; public float Min, Max, Step, Value; public bool Live; }
        sealed class Combo { public string Id; public float X, Y; public string Value; }

        readonly Slider _objDetail = new Slider { Id = "objectdetail", X = 160, Y = 260, Min = 0, Max = 4, Step = 1, Value = 4 };
        readonly Slider _brightness = new Slider { Id = "brightness", X = 160, Y = 332, Min = 2, Max = 10, Step = 1, Value = 5 };
        readonly Slider _music = new Slider { Id = "musicvolume", X = 400, Y = 150, Min = 0, Max = 100, Step = 1, Value = 100, Live = true };
        readonly Slider _sound = new Slider { Id = "soundvolume", X = 400, Y = 242, Min = 0, Max = 100, Step = 1, Value = 100, Live = true };
        readonly Combo _res = new Combo { Id = "resolution", X = 160, Y = 130 }, _depth = new Combo { Id = "colordepth", X = 160, Y = 170 },
                       _texDetail = new Combo { Id = "texturedetail", X = 160, Y = 210 };
        Slider[] Sliders => _page == Page.Input ? new[] { _sensitivity } : new[] { _objDetail, _brightness, _music, _sound };
        Combo[] Combos => new[] { _res, _depth, _texDetail };
        const float SliderW = 133f, SliderH = 24f, TrackW = 22f, ComboW = 180f, ComboH = 24f;

        static readonly Btn[] SoundVideoButtons =
        {
            // baseFEPage.CreateBackPageButton() defaults (582, 422); tooltip "Go back to previous screen" (Shared_Menu_0002).
            new Btn { Id = "back", X = 582, Y = 422, W = 48, H = 48, Up = "HP2_Menu.Icons.HP2MenuBackToGame", Ro = "HP2_Menu.Icons.HP2MenuBackToGameWet", TipKey = "Shared_Menu_0002", ClickSound = Click5, RoSound = Rollover4 },
        };

        /// <summary>FESoundVideoPage.LoadAvailableSettings: the values the controls show.</summary>
        void LoadAvailableSettings()
        {
            var st = SettingsService.Instance != null ? SettingsService.Instance.Current : null;
            _music.Value = CheckValue(_music, (st?.MusicVolume ?? 1f) * 100f);
            _sound.Value = CheckValue(_sound, (st?.EffectsVolume ?? 1f) * 100f);
            // Not the original (labelled): our values, shown only. Resolution: the window's; colour depth 32 bit;
            // texture detail High and object detail Very High (we always draw full detail); brightness at HP2's
            // Default.ini value (Brightness 0.5 → slider 5).
            string bits = Loc("Options_0051") ?? "bit";
            _res.Value = $"{Screen.width}x{Screen.height}";
            _depth.Value = "32 " + bits;
            _texDetail.Value = Loc("Options_0002") ?? "High";
            _objDetail.Value = 4;
            _brightness.Value = 5;
        }

        /// <summary>UWindowHSliderControl.CheckValue: snapped to Step, clamped to the range.</summary>
        static float CheckValue(Slider s, float v)
        {
            if (s.Step != 0) v = Mathf.Floor(v / s.Step + 0.5f) * s.Step;
            return Mathf.Clamp(v, s.Min, s.Max);
        }

        /// <summary>UWindowHSliderControl.SetValue → FESoundVideoPage.Notify (MusicVolumeChanged / SoundVolumeChanged).</summary>
        public void SetSlider(string id, float value)
        {
            Slider s = null;
            foreach (var x in Sliders) if (x.Id == id) s = x;
            if (s == null) return;
            float v = CheckValue(s, value);
            if (v == s.Value) return;
            if (!s.Live) return;   // video sliders: shown only (not the original, see the class summary)
            s.Value = v;
            Log.Add($"slider {id} {v:0}");
            if (s == _music) SettingsService.Instance?.Set(c => c.MusicVolume = v / 100f);
            else if (s == _sound) SettingsService.Instance?.Set(c => c.EffectsVolume = v / 100f);
            else if (s == _sensitivity) SensitivityChanged(v);
        }

        /// <summary>A slider's value (tests).</summary>
        public float SliderValue(string id) { foreach (var x in Sliders) if (x.Id == id) return x.Value; return float.NaN; }

        IReadOnlyList<Btn> Buttons => _page == Page.InGame ? (IReadOnlyList<Btn>)InGameButtons : _page == Page.SoundVideo ? SoundVideoButtons
                                    : _page == Page.Main ? MainButtons() : _pageButtons;

        string Loc(string key)
        {
            var s = _backend?.Localize("All", key, "HPMenu");
            return string.IsNullOrEmpty(s) || s.StartsWith("<?") ? null : s;
        }

        static readonly ObjRef HugeInk = R("hgame.HugeInkFont"), BigInk = R("hgame.BigInkFont"), MedInk = R("hgame.MedInkFont");
        // UWindowRootWindow.SetupFonts (GUIScale 1 in the 640×480 page space): 0 Tahoma10, 1 TahomaB10, 4 FontHPMenuLarge.
        static readonly ObjRef Font0 = R("UWindowFonts.Tahoma10"), Font1 = R("UWindowFonts.TahomaB10"), Font4 = R("UWindow.FontHPMenuLarge");

        // ------------------------------------------------------------------------------------------ frame

        void Update()
        {
            if (_page == Page.None) return;
            if (_page == Page.InGame && (_session == null || (App != null && App.Session != _session))) { Close(); return; }
            if (_session != null) _session.MenuOpen = true;   // our settings page over it clears the flag when it closes
            if (Time.frameCount != _openedFrame && !(Ui != null && Ui.MenuVisible)) Input();
            if (_page == Page.None) return;
            TickPage();
            Render();
        }

        void Input()
        {
            var mouse = Mouse.current;
            if (mouse != null && Overlay.panel != null)
            {
                Vector2 sp = mouse.position.ReadValue();
                var pp = RuntimePanelUtils.ScreenToPanel(Overlay.panel, new Vector2(sp.x, Screen.height - sp.y));
                var local = _box.WorldToLocal(pp);
                var r = _box.layout;
                if (r.width > 0) { _mx = local.x * 640f / r.width; _my = local.y * 480f / r.height; }
            }
            string over = null;
            if (_confirm) over = ConfirmHit();
            else
            {
                foreach (var b in Buttons) if (!b.Label && _mx >= b.X && _mx < b.X + b.W && _my >= b.Y && _my < b.Y + b.H) { over = b.Id; break; }
                if (over == null && (_page == Page.SoundVideo || _page == Page.Input))
                {
                    foreach (var s in Sliders) if (_mx >= s.X && _mx < s.X + SliderW && _my >= s.Y && _my < s.Y + SliderH) { over = s.Id; break; }
                    if (_page == Page.SoundVideo)
                        foreach (var c in Combos) if (_mx >= c.X && _mx < c.X + ComboW && _my >= c.Y && _my < c.Y + ComboH) { over = c.Id; break; }
                }
            }
            if (over != _hover)
            {
                _hover = over;
                // baseFEPage.SetRollover: the rollover sound of the button entered.
                var hb = Find(over);
                if (hb?.RoSound != null) PlaySound(hb.RoSound);
            }
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                _pressed = _hover;
                if ((_page == Page.SoundVideo || _page == Page.Input) && !_confirm) SliderDown(_hover);
            }
            if (mouse != null && mouse.leftButton.isPressed && _sliding != null) SliderDrag(_sliding);
            if (mouse != null && mouse.leftButton.wasReleasedThisFrame)
            {
                _sliding = null;
                // UWindowButton: a click is a press and a release over the same control.
                if (_pressed != null && _pressed == _hover && Find(_pressed) != null || _confirm && _pressed != null && _pressed == _hover) Click(_pressed);
                _pressed = null;
            }
            bool esc = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
            foreach (var pad in Gamepad.all) if (pad.buttonEast.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) esc = true;
            if (esc && !KeyCaptureActive) Escape();
        }

        /// <summary>UWindowHSliderControl.LMouseDown: on the knob → sliding; left/right of it → one step.</summary>
        void SliderDown(string id)
        {
            Slider s = null;
            foreach (var x in Sliders) if (x.Id == id) s = x;
            if (s == null) return;
            float sliderDrawX = s.X + 2f;   // HPMenuOptionHSlider.BeforePaint: fSliderOffsetX + (WinWidth − SliderWidth)
            float trackStart = sliderDrawX + (SliderW - TrackW) * ((s.Value - s.Min) / (s.Max - s.Min));
            if (_mx >= trackStart && _mx <= trackStart + TrackW) _sliding = id;
            else if (_mx < trackStart && _mx > sliderDrawX) SetSlider(id, s.Value - (s.Step != 0 ? s.Step : 1));
            else if (_mx > trackStart + TrackW && _mx < sliderDrawX + SliderW) SetSlider(id, s.Value + (s.Step != 0 ? s.Step : 1));
        }

        /// <summary>UWindowHSliderControl.MouseMove while sliding.</summary>
        void SliderDrag(string id)
        {
            Slider s = null;
            foreach (var x in Sliders) if (x.Id == id) s = x;
            if (s == null) return;
            float sliderDrawX = s.X + 2f;
            SetSlider(id, (_mx - sliderDrawX) / (SliderW - TrackW) * (s.Max - s.Min) + s.Min);
        }

        Btn Find(string id)
        {
            if (id == null) return null;
            foreach (var b in Buttons) if (b.Id == id) return b;
            return null;
        }

        /// <summary>
        /// Esc (FEBook.KeyEvent → DoEscapeFromPage): closes a message box (No); the in-game page closes the book; another
        /// page returns to the previous one; on the main page FEMainPage.KeyEvent asks "Are you sure you want to exit?".
        /// </summary>
        public void Escape()
        {
            if (_confirm) { _confirm = false; return; }
            if (_page == Page.InGame) Close();
            else if (_page == Page.Main) Confirm("Are you sure you want to exit?", ExitToLauncher);
            else Back();   // FEBook.DoEscapeFromPage → ChangePagePrevious (the credits: FEBook.KeyEvent, the same)
        }

        /// <summary>FEBook.ChangePagePrevious (the back button / Esc on a sub-page).</summary>
        void Back()
        {
            var prev = _prevPage;
            if (prev == Page.None || prev == _page) { Close(); return; }
            ChangePage(prev);
            _prevPage = Page.None;
        }

        void Confirm(string text, Action yes)
        {
            _confirm = true;
            _confirmText = text;
            _confirmYes = yes;
        }

        // HPMessageBox: (640 − 246)/2, (480 − 102)/2; buttons at (18, 78) and (138, 78), 92×25.
        const float BoxX = (640f - 246f) / 2f, BoxY = (480f - 102f) / 2f;

        string ConfirmHit()
        {
            if (_my >= BoxY + 78 && _my < BoxY + 103)
            {
                if (_mx >= BoxX + 18 && _mx < BoxX + 110) return "yes";
                if (_mx >= BoxX + 138 && _mx < BoxX + 230) return "no";
            }
            return null;
        }

        /// <summary>A click on a control (tests call it with the button id).</summary>
        public void Click(string id)
        {
            Log.Add("click " + id);
            if (_confirm)
            {
                if (id == "yes") { _confirm = false; PlaySound(Click5); _confirmYes?.Invoke(); }
                else if (id == "no") { _confirm = false; PlaySound(Click5); }
                return;
            }
            var b = Find(id);
            if (b?.ClickSound != null) PlaySound(b.ClickSound);
            if (_page == Page.InGame)
            {
                switch (id)
                {
                    case "back": Close(); break;
                    case "quit": Confirm(Loc("InGameMenu_0026") ?? "Are you sure you want to quit this game?", QuitToMainPage); break;
                    // FEInGamePage.Notify → FEBook.ChangePageNamed.
                    case "soundvideo": ChangePage(Page.SoundVideo); break;
                    case "input": ChangePage(Page.Input); break;
                    case "folio": ChangePage(Page.Folio); break;
                    case "map": ChangePage(Page.Map); break;
                    case "quidditch": ChangePage(Page.Quidditch); break;
                    case "duel": ChangePage(Page.Duel); break;
                    case "challenges": ChangePage(Page.Challenges); break;
                    case "housepoints": ChangePage(Page.HousePoints); break;
                }
            }
            else if (_page == Page.SoundVideo)
            {
                if (id == "back") Back();
            }
            else if (_page != Page.Main) ClickPage(id);
            else if (_page == Page.Main)
            {
                switch (id)
                {
                    // FEMainPage.Notify ExitButton: Root.DoQuitGame at once (no question; Esc asks). Ours: the launcher (L9).
                    case "exit": ExitToLauncher(); return;
                    case "options": ChangePage(Page.SoundVideo); return;
                    // Not the original (H2 "UI and saves"): the slot page (a new game into a slot / load a slot).
                    case "newgame": OpenSlots(false); return;
                    case "loadgame": OpenSlots(true); return;
                    case "remake-credits": ChangePage(Page.Credits); return;
                    case "remake-levels":
                    {
                        int n = _players;
                        Close();
                        if (App == null) return;
                        App.Ui.LevelGame = "hp2pc";
                        App.Ui.ShowLevels(() => { App.Ui.CloseMenu(); if (!OpenMain(n)) App.Ui.ShowLauncher(); }, n, false, true);
                        return;
                    }
                    case "remake-online":
                        Close();
                        App?.Ui.ShowStart("hp2pc", 0);   // UI1: the HP2 screen's Online co-op tab (the play-mode screen is gone)
                        return;
                    case "remake-settings":
                        App?.Ui.ShowGameSettings("hp2pc", () => App.Ui.CloseMenu()); // U2
                        return;
                }
                if (b?.Url != null)
                {
                    int n = _players;
                    Close();
                    App?.StartHp2Level(b.Url, n, true);
                }
            }
        }

        /// <summary>
        /// Owner feedback L26 (2026-11-14): the in-game page's Quit ends the game and returns to HP2's main page, as the
        /// original's FEBook returns to the book's main page (FEBook.WindowDone → startup.unr, ChangePage(MainPage)); the
        /// main page's Exit goes to our launcher (L9). The player count of the session is kept for the next start.
        /// </summary>
        void QuitToMainPage()
        {
            var s = _session;
            int n = s?.Locals != null ? Mathf.Clamp(s.Locals.Players.Count, 1, LocalPlayerManager.MaxPlayers) : _players;
            Close();
            if (App == null) return;
            if (s != null) App.Ui.LeaveSession?.Invoke();
            // U1 (step 5): with the launcher in place of the main menu, Quit returns to the launcher's HP2 screen
            // (LeaveSession does; without a session, explicitly).
            if (!App.OriginalMainMenu) { if (s == null) App.ReturnToLauncher("hp2pc"); return; }
            if (!OpenMain(n)) App.Ui.ShowLauncher();
            else App.Ui.CloseMenu();
        }

        /// <summary>Not the original (L9): Exit (main page) goes back to our launcher instead of closing the program.</summary>
        void ExitToLauncher()
        {
            var s = _session;
            Close();
            if (App == null) return;
            if (s != null) App.Ui.LeaveSession?.Invoke();
            else App.Ui.ShowLauncher();
        }

        void PlaySound(string sound)
        {
            if (_session?.Audio != null) _session.Audio.PlayInterfaceSound(sound, 1f);
        }

        // ------------------------------------------------------------------------------------------ drawing

        static readonly UColor White = new UColor { R = 255, G = 255, B = 255, A = 255 };

        void Render()
        {
            if (_canvas == null) return;
            _backend.Frame.Clear();
            Texts.Clear();
            _canvas.Reset();
            var c = _canvas;
            c.Style = 1;
            c.DrawColor = White;
            // FEBook.Paint: the page's background (six 256×256 tiles): InGameBackground for the in-game page,
            // Back1Background for the sub-pages; the main page has none in the original (startup.unr shows behind it) —
            // not the original: Back1Background stands in.
            // FEBook.ChangePage: no book background behind the map (FEMapPage.DrawBackground draws its map) and the credits.
            var bg = _page == Page.InGame ? InGameBackground : _page == Page.Map ? _map.Background() : _page == Page.Credits ? null : Back1Background;
            float[] bx = { 0, 256, 512, 0, 256, 512 }, by = { 0, 0, 0, 256, 256, 256 };
            // Not the original (labelled): each tile samples half a texel in from its edges — our view's filtering otherwise
            // bled the opposite edge into the seams at x 256/512 and y 256 (thin green lines in the captures).
            if (bg != null) for (int i = 0; i < 6; i++) { c.SetPos(bx[i], by[i]); c.DrawTile(R(bg[i]), 256, 256, 0.5f, 0.5f, 255, 255); }
            if (_page == Page.InGame) RenderInGame(c);
            else if (_page == Page.SoundVideo) RenderSoundVideo(c);
            else if (_page == Page.Main) RenderMain(c);
            else RenderPage(c);
            if (_confirm) RenderConfirm(c);
            View.Frame = _backend.Frame;
            View.Refresh();
        }

        void Text(Canvas c, string text, float x, float y, ObjRef font, UColor color, float clipX = 640f)
        {
            if (string.IsNullOrEmpty(text)) return;
            Texts.Add(text + "@" + font.Path);
            c.Font = font;
            c.Style = 2;
            c.DrawColor = color;
            float saveClip = c.ClipX;
            c.ClipX = clipX;
            c.SetPos(x, y);
            c.DrawText(text);
            c.ClipX = saveClip;
            c.Style = 1;
        }

        /// <summary>A UWindow font, or the ink font when the UWindow one is missing from the content.</summary>
        ObjRef UFont(Canvas c, ObjRef font, ObjRef fallback)
        {
            float xl = 0, yl = 0;
            c.Font = font;
            c.TextSize("A", ref xl, ref yl);
            return yl > 0 ? font : fallback;
        }

        /// <summary>Canvas.DrawShadowText (KW): the shadow one pixel down-right, then the text (**uncertain** offset).</summary>
        void ShadowText(Canvas c, string text, float x, float y, ObjRef font, UColor color, UColor shadow)
        {
            Text(c, text, x + 1, y + 1, font, shadow);
            Text(c, text, x, y, font, color);
        }

        void RenderInGame(Canvas c)
        {
            var hb = Find(_hover);
            // FEInGamePage.Paint: the hovered control's tooltip (PaintToolTipText at 6, 424, Big font above 640 wide —
            // our canvas is 640), else the objective (PaintObjectiveText: "Objective" at 14, 400 and the text at 14, 416).
            string tip = _note ?? (hb != null ? Loc(hb.TipKey) : null);
            var menu = (_session?.Sim as Hp2Simulation)?.ReadMenu(0) ?? default;
            if (!string.IsNullOrEmpty(tip)) Text(c, tip, 6, 424, BigInk, White, 634);
            else if (!string.IsNullOrEmpty(menu.ObjectiveId))
            {
                string obj = _backend.Localize("All", menu.ObjectiveId, "HPDialog");
                if (!string.IsNullOrEmpty(obj) && !obj.StartsWith("<?"))
                {
                    // harry.HandleFacialExpression strips the [emotion] tags of a dialogue line (**uncertain**: tags only).
                    obj = System.Text.RegularExpressions.Regex.Replace(obj, @"\[[^\]]*\]", "").Trim();
                    Text(c, Loc("InGameMenu_0027") ?? "Objective", 14, 400, BigInk, White);
                    Text(c, obj, 14, 416, BigInk, White, 626);
                }
            }
            DrawIconButtons(c, InGameButtons);
            // AfterPaint: the counts (StatusItem.DrawSpecifiedCount: centred on nCountMiddleX/Y, Med font at 640, near-white over a black shadow)…
            var near = new UColor { R = 206, G = 200, B = 190, A = 255 };
            var black = new UColor { R = 0, G = 0, B = 0, A = 255 };
            if (menu.Present)
            {
                Count(c, menu.Gryffindor.ToString(), 278, 5, 60, 86, near, black);
                Count(c, menu.Beans.ToString(), 416, 16, 50, 58, near, black);
                Count(c, menu.Potions.ToString(), 30, 16, 50, 58, near, black);
                Count(c, menu.Mucus.ToString(), 110, 16, 50, 58, near, black);
                Count(c, menu.Bark.ToString(), 192, 16, 50, 58, near, black);
                Count(c, $"{menu.SecretsFound}/{menu.SecretsTotal}", 532, 16, 50, 58, near, black);
            }
            DrawRollover(c, hb);
        }

        /// <summary>UWindowButton.Paint for icon buttons: the Up texture at its own size, clipped to the control.</summary>
        void DrawIconButtons(Canvas c, IEnumerable<Btn> buttons)
        {
            foreach (var b in buttons)
            {
                c.Style = 2;
                c.DrawColor = White;
                c.SetPos(b.X, b.Y);
                var up = R(b.Up);
                int u = c.USize(up), v = c.VSize(up);
                if (u > 0 && v > 0) c.DrawTile(up, Mathf.Min(u, b.W), Mathf.Min(v, b.H), 0, 0, Mathf.Min(u, b.W), Mathf.Min(v, b.H));
            }
        }

        /// <summary>baseFEPage.AfterPaint: the rollover icon, translucent over the hovered button (Style 3).</summary>
        void DrawRollover(Canvas c, Btn hb)
        {
            if (hb?.Ro == null || _confirm) return;
            c.Style = 3;
            c.DrawColor = White;
            c.SetPos(hb.X, hb.Y);
            c.DrawIcon(R(hb.Ro), 1f);
            c.Style = 1;
        }

        void Count(Canvas c, string s, float bx, float by, float midX, float midY, UColor color, UColor shadow)
        {
            c.Font = BigInk;   // GetCountFont at a 640-wide canvas: LocalMedFont = hgame.BigInkFont (INT)
            float xl = 0, yl = 0;
            c.TextSize(s, ref xl, ref yl);
            float x = bx + midX - xl / 2, y = by + midY - yl / 2;
            if (x + xl > 640) x = 640 - xl - 2;
            if (y + yl > 480) y = 480 - yl - 2;
            ShadowText(c, s, x, y, BigInk, color, shadow);
        }

        void RenderMain(Canvas c)
        {
            var f4 = UFont(c, Font4, BigInk);
            foreach (var b in MainButtons())
            {
                float xl = 0, yl = 0;
                c.Font = f4;
                c.TextSize(b.Text, ref xl, ref yl);
                // UWindowButton text, TA_Center in the 150-wide control; bColorOver: OverColor while the mouse is over it.
                Text(c, b.Text, b.X + (b.W - xl) / 2, b.Y, f4, b.Id == _hover ? b.OverColor : b.TextColor);
            }
            // Not the original: the caption that marks our additions.
            Text(c, RemakeCaption, 32 + 4, RemakeCaptionY, UFont(c, Font0, MedInk), new UColor { R = 150, G = 150, B = 160, A = 255 });
            // Status line: the hovered button's tooltip (FEBook.ToolTip → StatusBarTextWindow at 0, WinHeight − 26).
            var hb = Find(_hover);
            string tip = _note ?? hb?.Tip;
            if (tip != null) Text(c, tip, 4, 480 - 26, UFont(c, Font0, MedInk), White);
        }

        void RenderSoundVideo(Canvas c)
        {
            var f1 = UFont(c, Font1, MedInk);
            var f0 = UFont(c, Font0, MedInk);
            string lo = Loc("Options_0005") ?? "Low", hi = Loc("Options_0002") ?? "High";
            const float textOffsetY = 24f / 2f - 10f / 2f;   // buttonHeight/2 − textHeight/2
            // Video column.
            Text(c, Loc("Options_0044") ?? "Video", 80, 90, f1, GroupWhite);
            Text(c, Loc("Options_0033") ?? "Resolution", 80, 130 + textOffsetY, f1, LabelGreen);
            Text(c, Loc("Options_0026") ?? "Colour Depth", 80, 170 + textOffsetY, f1, LabelGreen);
            Text(c, Loc("Options_0000") ?? "Texture Detail", 80, 210 + textOffsetY, f1, LabelGreen);
            Text(c, Loc("Options_0007") ?? "Object Detail", 80, 260 + textOffsetY, f1, LabelGreen);
            Text(c, Loc("Options_0006") ?? "Brightness", 80, 332 + textOffsetY, f1, LabelGreen);
            foreach (var cb in Combos) DrawCombo(c, cb, f1);
            DrawSlider(c, _objDetail, f0, lo, hi);
            DrawSlider(c, _brightness, f0, lo, hi);
            // Audio column: "Music Volume - n" (string(float): two decimals).
            Text(c, Loc("Options_0009") ?? "Audio", 400, 90, f1, GroupWhite);
            Text(c, (Loc("Options_0010") ?? "Music Volume") + " - " + _music.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), 400, 120 + textOffsetY, f1, LabelGreen);
            DrawSlider(c, _music, f0, lo, hi);
            Text(c, (Loc("Options_0011") ?? "Sound Volume") + " - " + _sound.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), 400, 212 + textOffsetY, f1, LabelGreen);
            DrawSlider(c, _sound, f0, lo, hi);
            DrawIconButtons(c, SoundVideoButtons);
            var hb = Find(_hover);
            DrawRollover(c, hb);
            string tip = hb != null ? Loc(hb.TipKey) : null;
            if (tip == null && _hover != null && _hover != "musicvolume" && _hover != "soundvolume")
                tip = "Shown only: set in the remake's settings (not the original)";
            if (tip != null) Text(c, tip, 4, 480 - 26, UFont(c, Font0, MedInk), White);
        }

        /// <summary>UWindowWindow.DrawClippedTexture: a texture at its own size, clipped to the control (w × h).</summary>
        static void Clipped(Canvas c, string tex, float x, float y, float w, float h)
        {
            var t = R(tex);
            int u = c.USize(t), v = c.VSize(t);
            if (u <= 0 || v <= 0) return;
            float cw = Mathf.Min(u, w), ch = Mathf.Min(v, h);
            c.SetPos(x, y);
            c.DrawTile(t, cw, ch, 0, 0, cw, ch);
        }

        /// <summary>HPMenuOptionCombo.Paint (idle/over texture at (WinWidth − EditBoxWidth, 1)) + HPMenuOptionEditBox (value at 11, centred, ButtonTextColor).</summary>
        void DrawCombo(Canvas c, Combo cb, ObjRef font)
        {
            c.Style = 2;
            c.DrawColor = White;
            Clipped(c, _hover == cb.Id ? "hgame.Icons.FEComboOverTexture" : "hgame.Icons.FEComboIdleTexture", cb.X, cb.Y + 1, ComboW, ComboH - 1);
            float xl = 0, yl = 0;
            c.Font = font;
            c.TextSize("A", ref xl, ref yl);
            Text(c, cb.Value, cb.X + 11, cb.Y + (ComboH - yl) / 2, font, ButtonGrey, cb.X + ComboW);
        }

        /// <summary>HPMenuOptionHSlider.Paint: the bar (over-bar while hovered) and the knob at TrackStart; the Lo/Hi labels 32 below.</summary>
        void DrawSlider(Canvas c, Slider s, ObjRef small, string lo, string hi)
        {
            float sliderDrawX = s.X + 2f;
            float trackStart = sliderDrawX + (SliderW - TrackW) * ((s.Value - s.Min) / (s.Max - s.Min));
            c.Style = 2;
            c.DrawColor = White;
            Clipped(c, "hgame.Icons.FESliderTexture", sliderDrawX - 2f, s.Y, SliderW, SliderH);
            if (_hover == s.Id || _sliding == s.Id) Clipped(c, "hgame.Icons.FEOverSliderTexture", sliderDrawX - 2f, s.Y, SliderW, SliderH);
            Clipped(c, "hgame.Icons.FESliderKnobTexture", trackStart, s.Y, s.X + SliderW - trackStart, SliderH);
            Text(c, lo, s.X, s.Y + 32, small, GroupWhite);
            Text(c, hi, s.X + SliderW - 20, s.Y + 32, small, GroupWhite);
        }

        void RenderConfirm(Canvas c)
        {
            // HPMessageBox: its background, the message (magenta, wrapped at 26..220), two buttons with white labels.
            c.Style = 2;
            c.DrawColor = White;
            c.SetPos(BoxX, BoxY);
            c.DrawIcon(R("HP2_Menu.icon.Hp2ConfirmLoad"), 1f);
            Text(c, _confirmText, BoxX + 26, BoxY + 27, MedInk, new UColor { R = 215, G = 0, B = 215, A = 255 }, BoxX + 220);
            string hit = ConfirmHit();
            (string id, float x, string label)[] buttons = { ("yes", 18, Loc("Shared_Menu_0003") ?? "Yes"), ("no", 138, Loc("Shared_Menu_0004") ?? "No") };
            foreach (var (id, x, label) in buttons)
            {
                c.Style = 2;
                c.DrawColor = White;
                c.SetPos(BoxX + x, BoxY + 78);
                c.DrawIcon(R(hit == id ? "HP2_Menu.icon.Hp2ConfirmYes_Highlight" : "HP2_Menu.icon.Hp2ConfirmYes"), 1f);
                float xl = 0, yl = 0;
                c.Font = MedInk;
                c.TextSize(label, ref xl, ref yl);
                Text(c, label, BoxX + x + (92 - xl) / 2, BoxY + 78 + (25 - yl) / 2, MedInk, White);
            }
        }
    }
}
