using System;
using HP.Game.HP1.Engine;
using HP.Sim;

namespace HP.Game.HP1.FrontEnd
{
    /// <summary>Engine.GameSaveInfo: what a slot page shows of a saved game (HPMenu.HPConsole.DoLevelSave writes it).</summary>
    public sealed class GameSaveInfo
    {
        public int numBeans, numStars, numPoints, savePointID = -1;
        public string currentLevelString = "";
    }

    /// <summary>Player 1's Harry as the book reads and changes it (baseHarry fields/functions). Null without a level.</summary>
    public interface IFrontEndPlayer
    {
        int numBeans { get; }
        int numStars { get; }
        /// <summary>baseHarry.getNumCards.</summary>
        int NumCards { get; }
        int maxPointsPerHouse { get; }
        int HousePointsGryffindor { get; }
        int HousePointsSlytherin { get; }
        int HousePointsHufflepuff { get; }
        int HousePointsRavenclaw { get; }
        /// <summary>baseHarry.getNumHousePointsHarry.</summary>
        int HousePointsHarry { get; }
        /// <summary>baseHarry.addcard (story book 6's last card).</summary>
        void AddCard(int id);
    }

    /// <summary>
    /// The remake's settings behind the original options page (owner 2026-11-12: "map the original's options onto our
    /// settings where they overlap, keep ours as the source of truth"). Options the remake has no setting for keep a
    /// page-local value (Not the original: they change nothing).
    /// </summary>
    public interface IFrontEndOptions
    {
        /// <summary>Resolutions to offer ("1280x720"), and the current one.</summary>
        string[] Resolutions();
        string CurrentResolution();
        void SetResolution(string res);
        /// <summary>Music / sound volume as the original's 0..255 sliders.</summary>
        int MusicVolume { get; set; }
        int SoundVolume { get; set; }
        /// <summary>Keyboard binding display of the page's key rows (0 Forward … 5 Fire Wand; 6/7 broom rows: "").</summary>
        string KeyLabel(int row);
        /// <summary>Starts capturing the next key for a key row (the host rebinds our keyboard action); done when finished.</summary>
        void BeginKeyCapture(int row, Action done);
        bool KeyCaptureActive { get; }
        /// <summary>Not the original: opens the remake's own settings pages over the book.</summary>
        void ShowRemakeSettings();
    }

    /// <summary>
    /// What the front end needs from the program around it (Unity, or a test double): drawing/localisation through the
    /// canvas back end, sounds and music, the level flow (travel, open/save slot), save metadata, quitting and the player.
    /// </summary>
    public interface IFrontEndHost
    {
        ICanvasBackend Backend { get; }
        /// <summary>PlaySound on player 1 (SLOT_* of <see cref="HPConsole"/>).</summary>
        void PlaySound(string sound, int slot, float volume);
        void StopSound(int slot);
        /// <summary>GetSoundDuration (seconds; 0 when unknown).</summary>
        float SoundDuration(string sound);
        /// <summary>baseHarry.ClientSetMusic on the menu (null = silence).</summary>
        void SetMusic(string song);
        /// <summary>WindowConsole.LaunchUWindow / CloseUWindow: Viewport.Actor.SetPause in a standalone game.</summary>
        void SetPaused(bool paused);
        /// <summary>HPConsole.ChangeLevel: Level.ServerTravel(url, items). <paramref name="newGame"/>: FEBook.bNewGame was set.</summary>
        void ChangeLevel(string url, bool travelItems, bool newGame, int selectedSlot);
        /// <summary>ConsoleCommand("open saveN.usa"): load the slot (its level first).</summary>
        void OpenSave(int slot);
        /// <summary>HPConsole.DoLevelSave(N): "SaveGame N" + the GameSaveInfo.</summary>
        void SaveGame(int slot);
        /// <summary>PlayerPawn.LoadGameSaveInfo("GameSaveInfo"$N).</summary>
        bool LoadGameSaveInfo(int slot, GameSaveInfo info);
        /// <summary>LevelInfo.CreateTextureFromBMP of a file in the user's HP1 Save folder; None when the file is missing.</summary>
        ObjRef CreateTextureFromBMP(string fileName);
        /// <summary>Root.DoQuitGame ("exit").</summary>
        void QuitGame();
        /// <summary>Player 1's Harry (null in the menus without a level).</summary>
        IFrontEndPlayer Player { get; }
        /// <summary>Actor.TriggerEvent (a story book interlude's EventWhenDone).</summary>
        void TriggerEvent(string evt);
        IFrontEndOptions Options { get; }
        /// <summary>The simulation is a standalone game (NetMode == NM_Standalone): the book pauses it.</summary>
        bool Standalone { get; }
    }

    /// <summary>
    /// Hand port of HPMenu.HPConsole (+ HPBase.baseConsole / UWindow.WindowConsole as HP1 uses them): the UWindow root,
    /// the menu book, the UWindow state (input to the windows while the book is open), Esc in the game (EscFromConsole),
    /// level changes and saves through <see cref="IFrontEndHost"/>. One per machine, outside the simulation.
    /// </summary>
    public sealed class HPConsole
    {
        public const int SLOT_None = 0, SLOT_Misc = 1, SLOT_Pain = 2, SLOT_Interact = 3, SLOT_Ambient = 4, SLOT_Talk = 5, SLOT_Interface = 6;

        public readonly IFrontEndHost Host;
        public UWindowRootWindow Root;
        public FEBook MenuBook;
        /// <summary>baseConsole.bDebugMode (globalconfig, F7 when Version.bDebugEnabled): the book's debug buttons. Ours: developer option.</summary>
        public bool bDebugMode;
        public bool bInHubFlow, bLoadNewLevel, bLocked, bQuickKeyEnable, bUWindowActive, bCreatedRoot, bNoDrawWorld, bUseAsianFont, bUseThaiFont;
        /// <summary>WindowConsole state 'UWindow' (LaunchUWindow … CloseUWindow).</summary>
        public bool InUWindowState { get; private set; }
        public float MouseX, MouseY;
        /// <summary>Level.TimeSeconds as the menus read it (the front end's own clock, advanced by <see cref="Tick"/>).</summary>
        public float TimeSeconds { get; private set; }
        /// <summary>Canvas size the root was laid out for (640×480 here: the book is drawn on its own 4:3 canvas).</summary>
        public float OldClipX, OldClipY;
        /// <summary>Not the original: open the book on this page instead of the splash on the first render (null = splash).</summary>
        public string FirstPage;

        public HPConsole(IFrontEndHost host) { Host = host; }

        public string Localize(string section, string key, string package) => Host?.Backend?.Localize(section, key, package) ?? "";

        internal bool TexSize(ObjRef t, out int u, out int v)
        {
            u = v = 0;
            return !t.IsNone && Host?.Backend != null && Host.Backend.GetTextureSize(t, out u, out v);
        }

        public void PlaySound(ObjRef sound, int slot, float volume = 1f)
        {
            if (!sound.IsNone) Host?.PlaySound(sound.Path, slot, volume);
        }

        /// <summary>WindowConsole.LaunchUWindow: UWindow active, pause a standalone game, state 'UWindow'.</summary>
        public void LaunchUWindow()
        {
            bUWindowActive = !bQuickKeyEnable;
            bNoDrawWorld = true;
            if (!bQuickKeyEnable && Host != null && Host.Standalone) Host.SetPaused(true);
            if (Root != null) Root.bWindowVisible = true;
            InUWindowState = true;
        }

        /// <summary>HPConsole.CloseUWindow (WindowConsole's, then bNoDrawWorld while a level change is pending).</summary>
        public void CloseUWindow()
        {
            if (!bQuickKeyEnable) Host?.SetPaused(false);
            bNoDrawWorld = false;
            bQuickKeyEnable = false;
            bUWindowActive = false;
            if (Root != null) Root.bWindowVisible = false;
            InUWindowState = false;
            if (bLoadNewLevel) bNoDrawWorld = true;
        }

        /// <summary>HPConsole.ChangeLevel: ServerTravel and remember to save once the level runs.</summary>
        public void ChangeLevel(string lev, bool flag)
        {
            bLoadNewLevel = true;
            int slot = MenuBook?.SlotPage is FESlotPage sp ? sp.nSelectedSlot : -1;
            bool newGame = MenuBook != null && MenuBook.LastTravelWasNewGame;
            Host?.ChangeLevel(lev, flag, newGame, slot);
        }

        /// <summary>The host's new level is running (HPConsole.Tick: Level.NextURL empty again); the first-tick save is the host's.</summary>
        public void LevelStarted() { bNoDrawWorld = false; bLoadNewLevel = false; }

        public void SaveSelectedSlot() => MenuBook?.SaveSelectedSlot();
        public void LoadSelectedSlot() => MenuBook?.LoadSelectedSlot();

        /// <summary>HPConsole.DoLevelSave: the host writes the slot and its GameSaveInfo.</summary>
        public void DoLevelSave(int i) => Host?.SaveGame(i);

        /// <summary>HPConsole.Tick: the menus' clock and window ticks (the first run launches the menus).</summary>
        public void Tick(float delta)
        {
            TimeSeconds += delta;
            if (Root != null && (InUWindowState || (MenuBook != null && MenuBook.bIsOpen))) Root.DoTick(delta);
        }

        /// <summary>
        /// HPConsole.PostRender → RenderUWindow while the book is open: lays out the root for the canvas, creates it and
        /// the book on first use (FEBook opens on the splash, as HPConsole.RenderUWindow), moves the mouse, paints.
        /// FB1126 A1: in state 'UWindow' WindowConsole.UWindow.PostRender (HPConsole's UWindow state does not override it)
        /// renders the root whatever the book does — Quidditch / broom practice's Esc (FEBook.EscFromConsole) opens only
        /// the quit question over the paused game, with the book closed; before, it was never drawn.
        /// </summary>
        public void Render(Canvas canvas)
        {
            if (Root != null && !InUWindowState && !(MenuBook != null && MenuBook.bIsOpen)) return;
            RenderUWindow(canvas);
        }

        public bool BookOpen => MenuBook != null && MenuBook.bIsOpen;

        /// <summary>Creates the root and the book without drawing (tests, and the host before the first frame).</summary>
        public void EnsureCreated(float clipX = 640, float clipY = 480)
        {
            if (bCreatedRoot) return;
            CreateRootWindow(clipX, clipY);
            Root.SetScale(Root.RealWidth / 640f);
            MenuBook = Root.CreateWindow<FEBook>(0, 0, 640, 480, Root);
            MenuBook.OpenBook(FirstPage ?? "Splash");
        }

        void CreateRootWindow(float clipX, float clipY)
        {
            OldClipX = clipX; OldClipY = clipY;
            Root = new UWindowRootWindow();
            Root.BeginPlay();
            Root.Console = this;
            Root.WinTop = 0; Root.WinLeft = 0;
            Root.WinWidth = clipX / Root.GUIScale; Root.WinHeight = clipY / Root.GUIScale;
            Root.RealWidth = clipX; Root.RealHeight = clipY;
            Root.ClippingRegion = new Region(0, 0, (int)Root.WinWidth, (int)Root.WinHeight);
            Root.bUWindowActive = bUWindowActive;
            Root.Created();
            bCreatedRoot = true;
        }

        /// <summary>HPConsole.RenderUWindow.</summary>
        void RenderUWindow(Canvas canvas)
        {
            canvas.bNoSmooth = true;
            canvas.Z = 1;
            canvas.Style = 1;
            canvas.DrawColor = UWindowBase.Rgb(255, 255, 255);
            if (!bCreatedRoot) EnsureCreated(canvas.ClipX, canvas.ClipY);
            Root.bWindowVisible = true;
            Root.bUWindowActive = bUWindowActive;
            Root.bQuickKeyEnable = bQuickKeyEnable;
            if (canvas.ClipX != OldClipX || canvas.ClipY != OldClipY)
            {
                OldClipX = canvas.ClipX; OldClipY = canvas.ClipY;
                Root.WinTop = 0; Root.WinLeft = 0;
                Root.WinWidth = canvas.ClipX / Root.GUIScale; Root.WinHeight = canvas.ClipY / Root.GUIScale;
                Root.RealWidth = canvas.ClipX; Root.RealHeight = canvas.ClipY;
                Root.ClippingRegion = new Region(0, 0, (int)Root.WinWidth, (int)Root.WinHeight);
                Root.Resized();
            }
            ClampMouse();
            var focus = Root.CheckKeyFocusWindow();
            if (focus != Root.KeyFocusWindow)
            {
                Root.KeyFocusWindow.KeyFocusExit();
                Root.KeyFocusWindow = focus;
                Root.KeyFocusWindow.KeyFocusEnter();
            }
            Root.MoveMouse(MouseX, MouseY);
            Root.WindowEvent(WinMessage.WM_Paint, canvas, MouseX, MouseY, 0);
        }

        // ------------------------------------------------------------------------------------------ level info (loading parchment)

        /// <summary>
        /// HPMenu.HPConsole.SetupLanguage's LocalBigFont / LocalMedFont / LocalSmallFont for a language (ENG/INT/POL: the
        /// HugeInk/BigInk/MedInk fonts; others: BigInk/MedInk/SmallInk). Asian/Thai fonts are not ported (TrueType).
        /// </summary>
        public static void LocalFonts(string language, out ObjRef big, out ObjRef med, out ObjRef small)
        {
            switch ((language ?? "INT").ToUpperInvariant())
            {
                case "POL": case "ENG": case "INT":
                    big = new ObjRef("HPBase.HugeInkFont"); med = new ObjRef("HPBase.BigInkFont"); small = new ObjRef("HPBase.MedInkFont");
                    break;
                default:
                    big = new ObjRef("HPBase.BigInkFont"); med = new ObjRef("HPBase.MedInkFont"); small = new ObjRef("HPBase.SmallInkFont");
                    break;
            }
        }

        /// <summary>
        /// When true, <see cref="Canvas.WrappedPrint"/> centres a line at CurX (the HP1 engine's rule, below); while false
        /// <see cref="DrawLevelInfo(Canvas,string,bool)"/> compensates. HP1's UCanvas::WrappedPrint (Engine.dll!0x87c10, at
        /// 0x1038805f: x = ftol(CurX − lineWidth/2), then + OrgX) centres each line on CurX, not on CurX + ClipX/2 as the
        /// HP.Game.HP1 Canvas port does today (requested from the lead; DrawLevelInfo is HP1's only bCenter user).
        /// </summary>
        public static bool CanvasCentresAtCurX = true;

        /// <summary>Draws the parchment for the level being loaded with this console's bInHubFlow.</summary>
        public void DrawLevelInfo(Canvas C, string URL) => DrawLevelInfo(C, URL, bInHubFlow);

        /// <summary>
        /// HPMenu.HPConsole.DrawLevelInfo (event, called by UGameEngine::LoadMap — Engine.dll!0x1039c0b0 — on a black
        /// cleared viewport before the new map loads; the picture stays until the level runs): six 256² parchment tiles
        /// scaled to the frame, then, centred between 15 % and 85 % of the width, the level name (Dobby.int n_&lt;map&gt; →
        /// HPMenu.int level_name_NN, LocalBigFont at 25 % height), the objective (objective_NN, LocalMedFont at 50 %) and, in the
        /// normal hub-to-hub flow, the secret counts (Dobby.int secret_&lt;map&gt; "cards/secrets/", Pickup.int
        /// find_wizard_text_0N at 70 %, find_secret_text_0N at 75 % or 70 %, LocalSmallFont). FrameX/FrameY = the canvas size.
        /// </summary>
        public static void DrawLevelInfo(Canvas C, string URL, bool inHubFlow)
        {
            if (C == null) return;
            var b = C.Backend;
            float FrameX = C.SizeX, FrameY = C.SizeY;
            float sizeX = 256f * FrameX / 640f, sizeY = 256f * FrameY / 480f;
            // The tiles are drawn at full brightness: the launcher capture loadesc_f00903 (work/ref/hp1/shots/frontend) shows
            // the parchment as bright as the book's pages (software renderer, ≈ 0.9× of white-drawn art like every front-end
            // capture). front-end.md §5b had assumed Canvas.Reset's 127 grey from UCanvas::Update; the capture settles it.
            C.DrawColor = UWindowBase.Rgb(255, 255, 255);
            C.CurX = 0; C.CurY = 0; C.DrawRect(new ObjRef("HPMenu.Icons.HPLevelInfoBackground1"), sizeX, sizeY);
            C.CurX = sizeX; C.DrawRect(new ObjRef("HPMenu.Icons.HPLevelInfoBackground2"), sizeX, sizeY);
            C.CurX = 2 * sizeX; C.DrawRect(new ObjRef("HPMenu.Icons.HPLevelInfoBackground3"), sizeX, sizeY);
            C.CurX = 0; C.CurY = sizeY; C.DrawRect(new ObjRef("HPMenu.Icons.HPLevelInfoBackground4"), sizeX, sizeY);
            C.CurX = sizeX; C.DrawRect(new ObjRef("HPMenu.Icons.HPLevelInfoBackground5"), sizeX, sizeY);
            C.CurX = 2 * sizeX; C.DrawRect(new ObjRef("HPMenu.Icons.HPLevelInfoBackground6"), sizeX, sizeY);

            URL ??= "";
            int dot = URL.IndexOf('.');
            if (dot >= 0) URL = URL.Substring(0, dot);

            C.bCenter = true;
            C.OrgX = FrameX * 0.15f;
            C.ClipX = FrameX * 0.7f;
            C.DrawColor = UWindowBase.Rgb(0, 0, 0);
            LocalFonts(b?.Language, out var bigFont, out var medFont, out var smallFont);
            string L(string sec, string key, string pkg) => b?.Localize(sec, key, pkg) ?? "<>";
            // The centre column: CurX = 35 % of the frame (the original's value); the port's WrappedPrint centres on
            // CurX + ClipX/2 instead, so CurX = 35 % − ClipX/2 = 0 gives the same x (see CanvasCentresAtCurX).
            float cx = CanvasCentresAtCurX ? FrameX * 0.35f : FrameX * 0.35f - C.ClipX / 2f;

            string index = L("text", "n_" + URL, "Dobby");
            string text = L("text", "level_name_" + index, "HPMenu");
            if (!text.StartsWith("<", StringComparison.Ordinal))
            {
                C.CurX = cx; C.CurY = FrameY * 0.25f;
                C.Font = bigFont;
                C.DrawText(text);
            }
            text = L("text", "objective_" + index, "HPMenu");
            if (!text.StartsWith("<", StringComparison.Ordinal))
            {
                C.CurX = cx; C.CurY = FrameY * 0.5f;
                C.Font = medFont;
                C.DrawText(text);
            }
            if (inHubFlow)
            {
                text = L("text", "secret_" + URL, "Dobby");
                int cards = text.Length >= 1 && char.IsDigit(text[0]) ? text[0] - '0' : 0;   // int(Left(Text, 1))
                int secrets = text.Length >= 3 && char.IsDigit(text[2]) ? text[2] - '0' : 0; // int(Mid(Text, 2, 1))
                C.Font = smallFont;
                C.CurY = FrameY * 0.7f;
                if (cards > 0)
                {
                    C.CurX = cx;
                    text = L("all", "find_wizard_text_0" + cards, "Pickup");
                    if (!text.StartsWith("<", StringComparison.Ordinal)) C.DrawText(text);
                    C.CurY = FrameY * 0.75f;
                }
                if (secrets > 0)
                {
                    C.CurX = cx;
                    text = L("all", "find_secret_text_0" + secrets, "Pickup");
                    if (!text.StartsWith("<", StringComparison.Ordinal)) C.DrawText(text);
                }
            }
        }

        void ClampMouse()
        {
            if (Root == null) return;
            if (MouseX > Root.WinWidth) MouseX = Root.WinWidth;
            if (MouseY > Root.WinHeight) MouseY = Root.WinHeight;
            if (MouseX < 0) MouseX = 0;
            if (MouseY < 0) MouseY = 0;
        }

        /// <summary>The host's mouse position in root (GUI) units (Viewport.WindowsMouseX/Y / GUIScale).</summary>
        public void SetMouse(float x, float y) { MouseX = x; MouseY = y; ClampMouse(); Root?.MoveMouse(MouseX, MouseY); }

        /// <summary>
        /// Key / mouse-button input (EInputKey, EInputAction). In the UWindow state: the book first (FEBook.KeyEvent),
        /// then WindowConsole's UWindow state (Esc closes the active window, mouse buttons and keys become window
        /// messages). In the game: HPConsole.KeyEvent's Esc → FEBook.EscFromConsole. Returns true when consumed.
        /// </summary>
        public bool KeyEvent(int key, int action)
        {
            if (Root == null) EnsureCreated();
            if (InUWindowState)
            {
                // Not the original: a press outside an open combo list closes it (UWindowComboList's own capture).
                if (key == IK.LeftMouse && action == IST.Press && Root.OpenCombo != null)
                {
                    var l = Root.OpenCombo.List;
                    if (!(MouseX >= l.WinLeft && MouseX <= l.WinLeft + l.WinWidth && MouseY >= l.WinTop && MouseY <= l.WinTop + l.WinHeight))
                    {
                        Root.OpenCombo.CloseUp();
                        return true;
                    }
                }
                if (MenuBook.KeyEvent((byte)key, (byte)action, 0f)) return true;
                if (action == IST.Release)
                {
                    if (key == IK.LeftMouse) Root.WindowEvent(WinMessage.WM_LMouseUp, null, MouseX, MouseY, key);
                    else if (key == IK.RightMouse) Root.WindowEvent(WinMessage.WM_RMouseUp, null, MouseX, MouseY, key);
                    else Root.WindowEvent(WinMessage.WM_KeyUp, null, MouseX, MouseY, key);
                }
                else if (action == IST.Press)
                {
                    if (key == IK.Escape) Root.CloseActiveWindow();
                    else if (key == IK.LeftMouse) Root.WindowEvent(WinMessage.WM_LMouseDown, null, MouseX, MouseY, key);
                    else if (key == IK.RightMouse) Root.WindowEvent(WinMessage.WM_RMouseDown, null, MouseX, MouseY, key);
                    else Root.WindowEvent(WinMessage.WM_KeyDown, null, MouseX, MouseY, key);
                }
                return true;
            }
            if (action == IST.Press && key == IK.Escape)
            {
                MenuBook.EscFromConsole();
                return true;
            }
            return false;
        }
    }
}
