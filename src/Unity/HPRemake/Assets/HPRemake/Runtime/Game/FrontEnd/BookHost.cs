using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP.Game.HP1.FrontEnd;
using HP.Sim;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Canvas = HP.Game.HP1.Engine.Canvas;
using GameSaveInfo = HP.Game.HP1.FrontEnd.GameSaveInfo;

namespace HPRemake.Game
{
    /// <summary>
    /// Unity host of the original HP1 book menu (HP.Game.HP1.FrontEnd: HPConsole + FEBook, engine-free;
    /// docs/specs/front-end.md): draws the book's canvas (640×480, the original's art and fonts read from the user's HP1
    /// folder) into a 4:3 box over a black screen, feeds it mouse and keys, plays its sounds and music, and turns its
    /// requests (new game, open slot, save, quit) into sessions through <see cref="GameApp"/>.
    /// **Not the original**: the 4:3 book is centred with black bars on wider screens (HP1 only ran 4:3 modes); a gamepad
    /// navigates the book (d-pad/stick moves a highlight between controls, A clicks, B/Start = Esc, left/right on sliders
    /// and combo boxes) — the original needs a mouse; the OS cursor is never moved, locked or hidden.
    /// </summary>
    public sealed class BookHost : MonoBehaviour, IFrontEndHost, IFrontEndOptions
    {
        public GameApp App;
        public HPConsole Console { get; private set; }
        public CanvasView View { get; private set; }
        public VisualElement Overlay { get; private set; }
        /// <summary>Local players of the game the book starts (launcher: single player 1, local co-op 1–3).</summary>
        public int LocalPlayers = 1;
        /// <summary>Times the book was opened from the launcher (the splash plays the first time only).</summary>
        public int Opened { get; private set; }
        public FEBook Book => Console?.MenuBook;
        public bool IsOpen => Console != null && Console.BookOpen;
        /// <summary>Recorded requests ("travel …", "open n", "save n", "quit") for tests and the status log.</summary>
        public readonly List<string> Log = new List<string>();

        Canvas _canvas;
        HudBackend _backend;
        BookContent _content;
        VisualElement _box;
        AudioSource _music, _interact;
        readonly List<AudioSource> _sfx = new List<AudioSource>();
        string _song, _pendingSong;
        readonly List<(string sound, int slot, float vol, float until)> _pendingSounds = new List<(string, int, float, float)>();
        readonly Dictionary<string, Texture2D> _bmp = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        int _openedFrame = -1;
        Vector2 _lastMouse;
        UWindowWindow _focus;
        float _navRepeat;
        GameplayControls _keys;
        InputActionRebindingExtensions.RebindingOperation _rebind;

        static GameContentSource Src => GameContentSource.Shared;
        SettingsService Settings => SettingsService.Instance;

        public static BookHost Create(GameApp app, GameUi ui)
        {
            var go = new GameObject("HP1 book (front end)");
            go.transform.SetParent(app.transform, false);
            var h = go.AddComponent<BookHost>();
            h.App = app;
            h.Setup(ui);
            return h;
        }

        void Setup(GameUi ui)
        {
            _content = new BookContent(Src != null ? new CanvasContent(Src) : null, this);
            _backend = new HudBackend { Content = _content, Game = Src?.Game };
            _backend.Frame.SizeX = 640;
            _backend.Frame.SizeY = 480;
            _canvas = new Canvas(_backend, 640, 480);
            Overlay = new VisualElement { name = "book-overlay", pickingMode = PickingMode.Position,
                                          style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0, backgroundColor = Color.black, display = DisplayStyle.None } };
            _box = new VisualElement { name = "book-box", pickingMode = PickingMode.Ignore, style = { position = Position.Absolute } };
            View = new CanvasView { name = "book-canvas", Content = Src };
            View.ExtraTexture = p => _bmp.TryGetValue(p, out var t) ? t : null;
            _box.Add(View);
            Overlay.Add(_box);
            Overlay.RegisterCallback<GeometryChangedEvent>(_ => Fit());
            ui.AddBelowMenu(Overlay);
            _music = gameObject.AddComponent<AudioSource>();
            _music.loop = true; _music.playOnAwake = false; _music.spatialBlend = 0f;
            _interact = gameObject.AddComponent<AudioSource>();
            _interact.playOnAwake = false; _interact.spatialBlend = 0f;
            for (int i = 0; i < 4; i++) { var a = gameObject.AddComponent<AudioSource>(); a.playOnAwake = false; a.spatialBlend = 0f; _sfx.Add(a); }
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

        /// <summary>Opens the book from the launcher: a fresh console (the original's lives for the program; ours per visit), splash the first time.</summary>
        public void OpenFromLauncher(string firstPage = null)
        {
            Console = new HPConsole(this) { bDebugMode = Settings != null && Settings.Current.BookDebugMode };
            Console.FirstPage = firstPage ?? (Opened == 0 ? null : "MAIN");
            Opened++;
            Console.EnsureCreated();
            if (Book.StoryBookPage is FEStoryBookPage sb) sb.SkipAllowed = () => Settings != null && Settings.Current.CutSceneSkip;
            _openedFrame = Time.frameCount;
            Overlay.style.display = DisplayStyle.Flex;
            Log.Add("open book " + (Console.FirstPage ?? "splash"));
        }

        // ------------------------------------------------------------------------------------------ U1: the launcher's HP1 start
        // Not the original (U1, docs/analysis/legacy-menus.md §7 and the migration plan): the launcher replaces the book's
        // splash, main page and slot page. What those pages set for the game is set here by the original's own code
        // (FESlotPage.LoadSelectedSlot / CreateSelectedSlot): the selected slot, bNewGame, the hub-flow flag and story book 3.

        /// <summary>
        /// A console and its book for a game started from the launcher, without showing the splash or the main page: the
        /// book is created on the main page (FEBook.ChangePage(MainPage) clears bGamePlaying, bPlayingQuidditch,
        /// bCameFromStoryBook and bInEndGame, as the original's main page did before every start) and closed again.
        /// </summary>
        FEBook FreshBookClosed()
        {
            Console = new HPConsole(this) { bDebugMode = Settings != null && Settings.Current.BookDebugMode, FirstPage = "MAIN" };
            Opened++;
            Console.EnsureCreated();
            if (Book.StoryBookPage is FEStoryBookPage sb) sb.SkipAllowed = () => Settings != null && Settings.Current.CutSceneSkip;
            Book.CloseBook();
            SetMusic(null);
            Overlay.style.display = DisplayStyle.None;
            return Book;
        }

        /// <summary>The slot the game saves into (FESlotPage.nSelectedSlot), -1 without a book.</summary>
        public int SelectedSlot => Book?.SlotPage is FESlotPage sp ? sp.nSelectedSlot : -1;

        /// <summary>
        /// Launcher "Continue" / "Load game" (migration plan step 1): FESlotPage.LoadSelectedSlot on <paramref name="slot"/> —
        /// "open saveN.usa" (the save's level, then its snapshot), bInHubFlow = true, bGamePlaying = true, the book closed.
        /// False when the slot is empty.
        /// </summary>
        public bool LoadSlotFromLauncher(int slot)
        {
            if (App?.Saves.Read(slot, true) == null) return false;
            var b = FreshBookClosed();
            var sp = (FESlotPage)b.SlotPage;
            sp.SetSelectedSlot(slot);
            Log.Add($"launcher load {slot}");
            sp.LoadSelectedSlot();
            return true;
        }

        /// <summary>
        /// Launcher "New game" (step 2): FESlotPage.CreateSelectedSlot on <paramref name="slot"/> — bNewGame, story book 3
        /// with Lev_Tut1 after it, bGamePlaying — the book opens straight on the story page (no splash, no main page).
        /// </summary>
        public void NewGameFromLauncher(int slot)
        {
            var b = FreshBookClosed();
            var sp = (FESlotPage)b.SlotPage;
            sp.SetSelectedSlot(slot);
            Log.Add($"launcher new game {slot}");
            b.OpenBook();
            sp.CreateSelectedSlot();
            _openedFrame = Time.frameCount;
            Overlay.style.display = DisplayStyle.Flex;
        }

        /// <summary>
        /// Launcher extras (step 4): the book on one page with no game — "QUIDMATCH" (FEQuidMatchPage: broom practice and
        /// the league, which runs as a state machine on that page) or "CREDITSPAGE" (FEBook.ShowCredits). The page's way
        /// back to the main page returns to the launcher (<see cref="Update"/>).
        /// </summary>
        public void OpenExtraFromLauncher(string page)
        {
            var b = FreshBookClosed();
            Log.Add("launcher extra " + page);
            b.OpenBook();
            if (string.Equals(page, "CREDITSPAGE", StringComparison.OrdinalIgnoreCase)) b.ShowCredits();
            else b.ChangePageNamed(page);
            _openedFrame = Time.frameCount;
            Overlay.style.display = DisplayStyle.Flex;
        }

        /// <summary>
        /// "Show intro logos" (step 6, off by default): the book's splash screens (EA logo, legal; FEBook.SplashScreens)
        /// once, then <paramref name="done"/> (the splash ends on the main page, which hands back to the launcher).
        /// </summary>
        public void PlaySplashFromLauncher(Action done)
        {
            Console = new HPConsole(this) { bDebugMode = Settings != null && Settings.Current.BookDebugMode, FirstPage = null };
            Opened++;
            Console.EnsureCreated();
            _openedFrame = Time.frameCount;
            Overlay.style.display = DisplayStyle.Flex;
            _afterSplash = done;
            Log.Add("launcher splash");
        }

        Action _afterSplash;

        /// <summary>HPMenu localisation (text section) for the launcher's copies of the book's questions; null when missing.</summary>
        public string MenuText(string id)
        {
            var s = _backend?.Localize("text", id, "HPMenu");
            return string.IsNullOrEmpty(s) || s == id ? null : s;
        }

        /// <summary>A slot's thumbnail as FESlotPage.UpdateSlots picks it ("SGS level+savepoint", "SGS level", DefaultGameSnap).</summary>
        public Texture2D SlotThumbnail(string level, int savePointId)
        {
            Texture2D T(string f) { var r = CreateTextureFromBMP(f); return r.IsNone ? null : _bmp["bmp:" + f]; }
            return (savePointId >= 0 ? T($"SGS {level}{savePointId}.bmp") : null) ?? T($"SGS {level}.bmp") ?? T("DefaultGameSnap.bmp");
        }

        /// <summary>The game's Esc (FEBook.EscFromConsole): the report page.</summary>
        public void EscFromGame()
        {
            if (Console == null) return;
            Console.KeyEvent(IK.Escape, IST.Press);
            _openedFrame = Time.frameCount;
        }

        /// <summary>Drops the book (back to the launcher / lobby).</summary>
        public void CloseAll()
        {
            if (Console != null && Console.InUWindowState) Console.CloseUWindow();
            if (Book != null) Book.bIsOpen = false;
            Console = null;
            _focus = null;
            Overlay.style.display = DisplayStyle.None;
            StopMusic();
            _interact.Stop();
            var s = App != null ? App.Session : null;
            if (s != null && s.Audio != null && s.Audio.Music != null) s.Audio.Music.Suspended = false;   // K14
        }

        void Update()
        {
            RunPendingStart();
            if (Console == null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            Console.Tick(dt);
            bool open = IsOpen;
            // FB1126 A1 (owner: Esc in broomstick practice paused with no menu): WindowConsole's state 'UWindow' draws and
            // feeds the root while it is active, the book open or not — Quidditch's Esc shows only the quit question
            // (FEBook.EscFromConsole: LaunchUWindow + doHPMessageBox) over the paused game (bNoDrawWorld: black).
            bool shown = open || Console.InUWindowState;
            Overlay.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            var s = App != null ? App.Session : null;
            if (s != null && App.BookGame)
            {
                s.MenuOpen = shown || App.Ui.MenuVisible;
                // K14 (owner 2026-11-13): the book's music replaces the game's while the book is open over the game.
                if (s.Audio != null && s.Audio.Music != null) s.Audio.Music.Suspended = open;
                // FEReportPage → Quit → the main page: the game is over (the original keeps the level loaded behind the book).
                if (shown && Book != null && !Book.bGamePlaying && Book.curPage == Book.MainPage && App.OriginalMainMenu) App.EndGameFromBook();
            }
            // U1 (migration plan step 3; not the original): with the launcher in place of the main menu, every way the book
            // reaches its main page with no game running — the report page's Quit, the end of the credits (game end or the
            // extra), quitting a Quidditch match or the league page, the end of the splash — returns to the launcher's
            // start screen for HP1 (the game, if any, ends). A story book that ends on the main page and runs its level in
            // the same call (RunURL) is not caught: bGamePlaying is set again and the URL is pending.
            if (shown && Book != null && App != null && !App.OriginalMainMenu && !Book.bGamePlaying && Book.curPage == Book.MainPage
                && !Book.bShowSplash && string.IsNullOrEmpty(Book._URLToLoad))
            {
                var after = _afterSplash;
                _afterSplash = null;
                Log.Add("main page -> launcher");
                if (after != null) { CloseAll(); after(); }
                else App.BookReachedMainPage();
                return;
            }
            if (!open && (_music.isPlaying || _song != null)) StopMusic();
            if (!shown) return;
            // Not the original (owner feedback 2026-11-13): the Esc that closed our settings page over the book stays there.
            if (!App.Ui.MenuVisible && !App.Ui.MenuClosedThisFrame && Time.frameCount != _openedFrame) Input();
            _backend.Frame.Clear();
            _canvas.Reset();
            Console.Render(_canvas);
            View.Frame = _backend.Frame;
            View.Refresh();
            UpdateAudio();
        }

        // ============================================================================================ input

        static readonly (Key key, int ik)[] Keys =
        {
            (Key.Escape, IK.Escape), (Key.Space, IK.Space), (Key.Enter, IK.Enter), (Key.NumpadEnter, IK.Enter), (Key.Tab, IK.Tab),
            (Key.LeftArrow, IK.Left), (Key.RightArrow, IK.Right), (Key.UpArrow, IK.Up), (Key.DownArrow, IK.Down),
            (Key.Home, IK.Home), (Key.End, IK.End), (Key.F, IK.F),
        };

        void Input()
        {
            if (_rebind != null) return;
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (mouse != null && Overlay.panel != null)
            {
                Vector2 sp = mouse.position.ReadValue();
                if ((sp - _lastMouse).sqrMagnitude > 0.25f)
                {
                    _lastMouse = sp;
                    var pp = RuntimePanelUtils.ScreenToPanel(Overlay.panel, new Vector2(sp.x, Screen.height - sp.y));
                    var local = _box.WorldToLocal(pp);
                    var r = _box.layout;
                    if (r.width > 0) { Console.SetMouse(local.x * 640f / r.width, local.y * 480f / r.height); _focus = null; }
                }
                if (mouse.leftButton.wasPressedThisFrame) Console.KeyEvent(IK.LeftMouse, IST.Press);
                if (mouse.leftButton.wasReleasedThisFrame) Console.KeyEvent(IK.LeftMouse, IST.Release);
                if (mouse.rightButton.wasPressedThisFrame) Console.KeyEvent(IK.RightMouse, IST.Press);
                if (mouse.rightButton.wasReleasedThisFrame) Console.KeyEvent(IK.RightMouse, IST.Release);
                if (mouse.middleButton.wasPressedThisFrame) Console.KeyEvent(IK.MiddleMouse, IST.Press);
                if (mouse.middleButton.wasReleasedThisFrame) Console.KeyEvent(IK.MiddleMouse, IST.Release);
            }
            if (kb != null)
                foreach (var (key, ik) in Keys)
                {
                    if (kb[key].wasPressedThisFrame) Console.KeyEvent(ik, IST.Press);
                    else if (kb[key].wasReleasedThisFrame) Console.KeyEvent(ik, IST.Release);
                }
            foreach (var pad in Gamepad.all) PadInput(pad);
        }

        /// <summary>Not the original (controller adaptation): gamepad navigation between the book's controls.</summary>
        void PadInput(Gamepad pad)
        {
            if (InIntroPanels)
            {
                // Not the original (modern option, owner G1): gamepad A/Start turn an intro panel as Space does; B ends the
                // story book as Esc does (FEBook.ModernIntroAdvance).
                if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) Console.KeyEvent(IK.Space, IST.Press);
                else if (pad.buttonEast.wasPressedThisFrame) Console.KeyEvent(IK.Escape, IST.Press);
                return;
            }
            Vector2 d = pad.dpad.ReadValue() + pad.leftStick.ReadValue();
            _navRepeat -= Time.unscaledDeltaTime;
            if (d.magnitude < 0.5f) _navRepeat = 0f;
            else if (_navRepeat <= 0f)
            {
                _navRepeat = 0.25f;
                Navigate(Mathf.Abs(d.x) > Mathf.Abs(d.y) ? new Vector2(Mathf.Sign(d.x), 0) : new Vector2(0, -Mathf.Sign(d.y)));
            }
            if (pad.buttonSouth.wasPressedThisFrame) Activate();
            if (pad.buttonEast.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) Console.KeyEvent(IK.Escape, IST.Press);
        }

        /// <summary>The book shows a splash screen or a story-book page (the intro panels G1 advances).</summary>
        public bool InIntroPanels => Book != null && Book.ModernIntroAdvance && (Book.bShowSplash || (Book.curPage != null && Book.curPage == Book.StoryBookPage));

        /// <summary>The clickable controls of the active layer (a modal box, else the book), visible and enabled.</summary>
        public List<UWindowWindow> Focusable()
        {
            var list = new List<UWindowWindow>();
            if (Console?.Root == null) return list;
            UWindowWindow top = Console.Root.ModalWindow != null && Console.Root.WaitModal() ? Console.Root.ModalWindow : Book;
            void Walk(UWindowWindow w)
            {
                for (var c = w.FirstChildWindow; c != null; c = c.NextSiblingWindow)
                {
                    if (!c.bWindowVisible) continue;
                    if (c is UWindowButton b && !b.bDisabled && !b.bNotFocusable && (!string.IsNullOrEmpty(b.Text) || !b.UpTexture.IsNone)) list.Add(c);
                    else if (c is UWindowHSliderControl || c is UWindowComboControl) list.Add(c);
                    Walk(c);
                }
            }
            if (top != null) Walk(top);
            return list;
        }

        static Vector2 Centre(UWindowWindow w)
        {
            w.WindowToGlobal(w.WinWidth / 2, w.WinHeight / 2, out float x, out float y);
            return new Vector2(x, y);
        }

        public void Navigate(Vector2 dir)
        {
            var all = Focusable();
            if (all.Count == 0) return;
            if (_focus != null && dir.x != 0 && (_focus is UWindowHSliderControl sl))
            {
                sl.SetValue(sl.Value + Math.Sign(dir.x) * Math.Max(1f, (int)sl.Step));
                return;
            }
            if (_focus != null && dir.x != 0 && _focus is UWindowComboControl cb && cb.Items.Count > 0)
            {
                int i = Math.Max(0, cb.GetSelectedIndex());
                cb.SetSelectedIndex((i + (dir.x > 0 ? 1 : cb.Items.Count - 1)) % cb.Items.Count);
                return;
            }
            if (_focus == null || !all.Contains(_focus)) { SetFocus(all.OrderBy(w => Centre(w).y).ThenBy(w => Centre(w).x).First()); return; }
            var from = Centre(_focus);
            UWindowWindow best = null;
            float bestScore = float.MaxValue;
            foreach (var w in all)
            {
                if (w == _focus) continue;
                var v = Centre(w) - from;
                float along = Vector2.Dot(v, dir);
                if (along <= 1f) continue;
                float across = Mathf.Abs(dir.x != 0 ? v.y : v.x);
                float score = along + across * 2f;
                if (score < bestScore) { bestScore = score; best = w; }
            }
            if (best != null) SetFocus(best);
        }

        void SetFocus(UWindowWindow w)
        {
            _focus = w;
            var c = Centre(w);
            Console.SetMouse(c.x, c.y); // the book's own mouse (hover highlight); the OS cursor is not touched
        }

        /// <summary>A click at the highlighted control.</summary>
        public void Activate()
        {
            if (_focus == null) { Navigate(Vector2.down); return; }
            var c = Centre(_focus);
            Console.SetMouse(c.x, c.y);
            Console.KeyEvent(IK.LeftMouse, IST.Press);
            Console.KeyEvent(IK.LeftMouse, IST.Release);
        }

        /// <summary>Tests and automation: click a control of the book (as the mouse would).</summary>
        public void Click(UWindowWindow w)
        {
            var c = Centre(w);
            Console.SetMouse(c.x, c.y);
            Console.KeyEvent(IK.LeftMouse, IST.Press);
            Console.KeyEvent(IK.LeftMouse, IST.Release);
        }

        // ============================================================================================ audio

        float Master => Settings != null ? Settings.Current.MasterVolume : 1f;

        void UpdateAudio()
        {
            if (_pendingSong != null)
            {
                var a = TryClip(_pendingSong, out bool missing);
                if (a != null) { _music.clip = a.Clip; _music.Play(); _song = _pendingSong; _pendingSong = null; }
                else if (missing) _pendingSong = null;
            }
            if (Settings != null) _music.volume = Mathf.Clamp01(MusicPlayer.OriginalMusicVolume / 255f) * Master * Settings.Current.MusicVolume;
            for (int i = _pendingSounds.Count - 1; i >= 0; i--)
            {
                var p = _pendingSounds[i];
                var a = TryClip(p.sound, out bool missing);
                if (a != null) { _pendingSounds.RemoveAt(i); Play(a.Clip, p.slot, p.vol); }
                else if (missing || Time.unscaledTime > p.until) _pendingSounds.RemoveAt(i);
            }
        }

        AudioAsset TryClip(string path, out bool missing)
        {
            missing = false;
            if (Src == null) { missing = true; return null; }
            var t = Src.Audio.DecodeAsync(path);
            if (!t.IsCompleted) return null;
            if (t.IsFaulted || t.Result == null) { missing = true; return null; }
            try { return Src.Audio.Get(path); }
            catch (Exception) { missing = true; return null; }
        }

        void Play(AudioClip clip, int slot, float volume)
        {
            if (clip == null) return;
            float cat = Settings == null ? 1f : slot == HPConsole.SLOT_Interact || slot == HPConsole.SLOT_Talk ? Settings.Current.VoiceVolume : Settings.Current.EffectsVolume;
            float v = Mathf.Clamp01(volume) * Master * cat;
            if (slot == HPConsole.SLOT_Interact) { _interact.Stop(); _interact.clip = clip; _interact.volume = v; _interact.Play(); return; }
            var src = _sfx.FirstOrDefault(x => !x.isPlaying) ?? _sfx[0];
            src.PlayOneShot(clip, v);
        }

        void StopMusic() { _music.Stop(); _music.clip = null; _song = null; _pendingSong = null; }

        /// <summary>Tests (K3): the book's song (playing, or requested and still decoding) and the voice line on SLOT_Interact.</summary>
        public string AudioState => $"song={_song ?? "-"} pending={_pendingSong ?? "-"} musicClip={(_music.clip != null ? _music.clip.name : "-")} playing={_music.isPlaying} voice={(_interact.clip != null ? _interact.clip.name : "-")} voicePlaying={_interact.isPlaying} pendingSounds={_pendingSounds.Count}";

        // ============================================================================================ IFrontEndHost

        public HP.Game.HP1.Engine.ICanvasBackend Backend => _backend;

        public void PlaySound(string sound, int slot, float volume)
        {
            if (string.IsNullOrEmpty(sound)) return;
            var a = TryClip(sound, out bool missing);
            if (a != null) Play(a.Clip, slot, volume);
            else if (!missing) _pendingSounds.Add((sound, slot, volume, Time.unscaledTime + 1f));
        }

        public void StopSound(int slot) { if (slot == HPConsole.SLOT_Interact) _interact.Stop(); }

        public float SoundDuration(string sound)
        {
            if (Src == null || string.IsNullOrEmpty(sound)) return -1f;
            try
            {
                var d = Src.Audio.DecodeAsync(sound).Result;
                if (d == null) return -1f;
                double len = d.DecodedDuration > 0 ? d.DecodedDuration : d.StoredDuration;
                return len > 0 ? (float)len : -1f;
            }
            catch (Exception) { return -1f; }
        }

        public void SetMusic(string song)
        {
            if (string.IsNullOrEmpty(song)) { StopMusic(); return; }
            if (song == _song || song == _pendingSong) return;
            _music.Stop();
            _song = null;
            _pendingSong = song;
        }

        public void SetPaused(bool paused) => App?.SetGamePaused(paused);

        public void ChangeLevel(string url, bool travelItems, bool newGame, int selectedSlot)
        {
            string map = MapOf(url);
            Log.Add($"travel {map} items={travelItems} new={newGame} slot={selectedSlot}");
            StartWithLevelInfo(map, selectedSlot, -1);
        }

        (string map, int selected, int load)? _pendingStart;
        int _pendingStartFrame;

        /// <summary>
        /// UGameEngine::LoadMap draws HPConsole.DrawLevelInfo before the map loads: offline the parchment is shown for one
        /// rendered frame and the session is built on the next (it stays on screen meanwhile). Online the lobby starts
        /// the level at once (the guests load on their own).
        /// </summary>
        void StartWithLevelInfo(string map, int selectedSlot, int loadSlot)
        {
            if (App == null) return;
            if (App.LevelInfo == null || App.Lobby.IsHost) { App.StartGameFromBook(map, selectedSlot, loadSlot); return; }
            App.LevelInfo.Show(HPSimulation.ResolveTravel(map, out _));
            _pendingStart = (map, selectedSlot, loadSlot);
            _pendingStartFrame = Time.frameCount;
        }

        void RunPendingStart()
        {
            if (_pendingStart == null || Time.frameCount <= _pendingStartFrame + 1) return; // two rendered frames: the parchment is surely presented
            var (map, sel, load) = _pendingStart.Value;
            _pendingStart = null;
            try { App.StartGameFromBook(map, sel, load); }
            finally { App.LevelInfo?.Hide(); }
        }

        // ------------------------------------------------------------------------------------------ story-book interludes

        /// <summary>The done-event the book sends at the end of an interlude opened by <see cref="ShowInterlude"/> (handled here).</summary>
        const string InterludeDoneEvent = "HPRemake.InterludeDone";
        Action _interludeDone;

        /// <summary>
        /// HPConsole.menuBook.DoStoryBookInterlude(idx, event) for the game (HarryPotter.TriggerGotoStoryBook; the skipped
        /// broom levels' books): opens the story page over the game (a standalone game pauses), <paramref name="done"/>
        /// runs when the book closes (the original: the viewport player triggers the event). A session started without the
        /// book (developer level choice) gets a console here. False when no book can be shown.
        /// </summary>
        public bool ShowInterlude(int storyBookIdx, Action done)
        {
            if (Console == null)
            {
                Console = new HPConsole(this) { bDebugMode = Settings != null && Settings.Current.BookDebugMode, FirstPage = "MAIN" };
                Console.EnsureCreated();
                if (Book.StoryBookPage is FEStoryBookPage sb0) sb0.SkipAllowed = () => Settings != null && Settings.Current.CutSceneSkip;
            }
            if (Book == null) return false;
            Book.bGamePlaying = true;
            _interludeDone = done ?? (() => { });
            Log.Add($"interlude {storyBookIdx}");
            Book.DoStoryBookInterlude(storyBookIdx, InterludeDoneEvent);
            _openedFrame = Time.frameCount;
            Overlay.style.display = DisplayStyle.Flex;
            return true;
        }

        /// <summary>
        /// The end of a league match (Hub2.QuidditchReferee → FEQuidMatchPage.FinishGame → OpenBook("QUIDMATCH")): the book
        /// opens over the game on the Quidditch page with the round's results (or the final's). False when no book.
        /// </summary>
        public bool ShowLeaguePage()
        {
            if (Console == null)
            {
                Console = new HPConsole(this) { bDebugMode = Settings != null && Settings.Current.BookDebugMode, FirstPage = "MAIN" };
                Console.EnsureCreated();
                if (Book.StoryBookPage is FEStoryBookPage sb0) sb0.SkipAllowed = () => Settings != null && Settings.Current.CutSceneSkip;
            }
            if (!(Book?.QuidMatchPage is FEQuidMatchPage page)) return false;
            Book.bGamePlaying = true;
            Book.bPlayingQuidditch = false;
            Log.Add("league page " + page.League.CurScreen);
            page.ShowAfterMatch();
            _openedFrame = Time.frameCount;
            Overlay.style.display = DisplayStyle.Flex;
            return true;
        }

        /// <summary>An interlude page is open (a pending level change waits for it).</summary>
        public bool InterludeOpen => _interludeDone != null && IsOpen;

        static string MapOf(string url)
        {
            string m = url ?? "";
            int q = m.IndexOf('?'); if (q >= 0) m = m.Substring(0, q);
            int h = m.IndexOf('#'); if (h >= 0) m = m.Substring(0, h);
            if (m.EndsWith(".unr", StringComparison.OrdinalIgnoreCase)) m = m.Substring(0, m.Length - 4);
            return m;
        }

        public void OpenSave(int slot)
        {
            var h = App?.Saves.Read(slot, true);
            Log.Add($"open {slot}" + (h == null ? " (empty)" : $" {h.Map}"));
            if (h == null) { App?.ReturnToBookMain($"Slot {slot + 1} is empty"); return; }
            StartWithLevelInfo(h.Map, slot, slot);
        }

        public void SaveGame(int slot)
        {
            Log.Add($"save {slot}");
            App?.SaveFromBook(slot);
        }

        public bool LoadGameSaveInfo(int slot, GameSaveInfo info)
        {
            var h = App?.Saves.Read(slot, true);
            if (h == null) return false;
            info.numBeans = h.Info.NumBeans;
            info.numStars = h.Info.NumStars;
            info.numPoints = h.Info.NumPoints;
            info.savePointID = h.Info.SavePointId;
            info.currentLevelString = string.IsNullOrEmpty(h.Info.CurrentLevel) ? h.Map : h.Info.CurrentLevel;
            return true;
        }

        /// <summary>LevelInfo.CreateTextureFromBMP: a bitmap from the user's HP1\Save folder (the slot thumbnails "SGS &lt;level&gt;.bmp").</summary>
        public ObjRef CreateTextureFromBMP(string fileName)
        {
            string key = "bmp:" + fileName;
            if (_bmp.ContainsKey(key)) return _bmp[key] != null ? new ObjRef(key) : ObjRef.None;
            Texture2D tex = null;
            try
            {
                string dir = Src != null ? PackageSetDir(Src.Game.Root, "Save") : null;
                string file = dir != null ? Directory.GetFiles(dir).FirstOrDefault(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase)) : null;
                if (file != null) tex = BmpDecoder.Load(File.ReadAllBytes(file), fileName);
            }
            catch (Exception ex) { Debug.LogWarning($"[Book] {fileName}: {ex.Message}"); }
            _bmp[key] = tex;
            return tex != null ? new ObjRef(key) : ObjRef.None;
        }

        static string PackageSetDir(string root, string name)
        {
            if (root == null || !Directory.Exists(root)) return null;
            return Directory.GetDirectories(root).FirstOrDefault(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
        }

        internal bool BmpSize(string path, out int w, out int h)
        {
            w = h = 0;
            if (!_bmp.TryGetValue(path, out var t) || t == null) return false;
            w = t.width; h = t.height;
            return true;
        }

        public void QuitGame()
        {
            Log.Add("quit");
            App?.QuitFromBook();
        }

        public IFrontEndPlayer Player => App?.Session?.HPSim?.FrontEndPlayer(0);

        public void TriggerEvent(string evt)
        {
            if (evt == InterludeDoneEvent)
            {
                var d = _interludeDone;
                _interludeDone = null;
                Log.Add("interlude done");
                d?.Invoke();
                return;
            }
            App?.Session?.HPSim?.DebugTriggerEvent(evt);
        }

        public IFrontEndOptions Options => this;

        public bool Standalone => App == null || App.Session == null || App.Session.Role == NetRole.Offline;

        // ============================================================================================ IFrontEndOptions

        /// <summary>Entries of the book's Resolution list (see <see cref="Resolutions"/>).</summary>
        public const int MaxBookResolutions = 5;

        public string[] Resolutions()
        {
            var l = new List<string>();
            foreach (var r in Screen.resolutions) { string s = $"{r.width}x{r.height}"; if (!l.Contains(s)) l.Add(s); }
            foreach (var s in new[] { "1024x768", "1280x720", "1600x900", "1920x1080" }) if (!l.Contains(s)) l.Add(s);
            // Not the original (list length): HPMenuOptionComboList fits every item into 82 pixels ((89 − 7) / count), so a
            // modern display's 15–25 modes overlap into an unreadable column (book side-by-side options2_f00920). The book
            // lists at most MaxBookResolutions: the current one and the nearest others by pixel count, ascending; every
            // mode stays available on our own settings pages.
            string cur = CurrentResolution();
            if (!l.Contains(cur)) l.Add(cur);
            long Px(string s) { var p = s.Split('x'); return p.Length == 2 && long.TryParse(p[0], out long w) && long.TryParse(p[1], out long h) ? w * h : 0; }
            long curPx = Px(cur);
            var pick = l.OrderBy(s => s == cur ? -1 : Math.Abs(Px(s) - curPx)).Take(MaxBookResolutions).OrderBy(Px).ToArray();
            return pick;
        }

        public string CurrentResolution()
        {
            var c = Settings?.Current;
            return c != null && c.ResolutionWidth > 0 ? $"{c.ResolutionWidth}x{c.ResolutionHeight}" : $"{Screen.width}x{Screen.height}";
        }

        public void SetResolution(string res)
        {
            var p = (res ?? "").Split('x');
            if (p.Length == 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h)) Settings?.Set(s => { s.ResolutionWidth = w; s.ResolutionHeight = h; });
        }

        public int MusicVolume
        {
            get => Mathf.RoundToInt((Settings?.Current.MusicVolume ?? 1f) * 255f);
            set => Settings?.Set(s => s.MusicVolume = Mathf.Clamp01(value / 255f));
        }

        public int SoundVolume
        {
            get => Mathf.RoundToInt((Settings?.Current.EffectsVolume ?? 1f) * 255f);
            set => Settings?.Set(s => { s.EffectsVolume = Mathf.Clamp01(value / 255f); s.VoiceVolume = s.EffectsVolume; });
        }

        /// <summary>Key rows of FEOptionsPage → our keyboard bindings (action, composite part).</summary>
        (InputAction action, string part) KeyRow(int row)
        {
            _keys ??= new GameplayControls();
            _keys.LoadOverrides(Settings?.Current.Hp1Pc.Controls.Player1);
            return row switch
            {
                0 => (_keys.Move, "up"), 1 => (_keys.Move, "down"), 2 => (_keys.Turn, "negative"), 3 => (_keys.Turn, "positive"),
                4 => (_keys.Jump, null), 5 => (_keys.AltFire, null),
                // M4.11: the broom rows (Speed Up / Slow Down) were empty since the broom levels play (HP1 DefUser.ini: A / Z).
                6 => (_keys.BroomBoost, null), 7 => (_keys.BroomBrake, null), _ => (null, null),
            };
        }

        List<int> KeyboardBindings(InputAction a, string part)
        {
            var l = new List<int>();
            for (int i = 0; i < a.bindings.Count; i++)
            {
                var b = a.bindings[i];
                if (b.isComposite || b.groups == null || !b.groups.Contains(GameplayControls.KeyboardMouseScheme)) continue;
                if (part != null && !(b.isPartOfComposite && string.Equals(b.name, part, StringComparison.OrdinalIgnoreCase))) continue;
                if (part == null && b.isPartOfComposite) continue;
                l.Add(i);
            }
            return l;
        }

        public string KeyLabel(int row)
        {
            var (a, part) = KeyRow(row);
            if (a == null) return "";
            var idx = KeyboardBindings(a, part);
            return string.Join(" or ", idx.Take(2).Select(i => a.GetBindingDisplayString(i)));
        }

        public bool KeyCaptureActive => _rebind != null;

        /// <summary>FEOptionsPage key polling: our interactive rebind of the row's first keyboard binding (Esc cancels).</summary>
        public void BeginKeyCapture(int row, Action done)
        {
            var (a, part) = KeyRow(row);
            var idx = a != null ? KeyboardBindings(a, part) : new List<int>();
            if (idx.Count == 0) { done?.Invoke(); return; }
            _rebind?.Dispose();
            _rebind = a.PerformInteractiveRebinding(idx[0]).WithCancelingThrough("<Keyboard>/escape")
                .WithControlsHavingToMatchPath("<Keyboard>").OnMatchWaitForAnother(0.1f)
                .OnComplete(o => { Settings?.Set(s => s.Hp1Pc.Controls.Player1 = _keys.SaveOverrides()); EndRebind(done); })
                .OnCancel(o => EndRebind(done)).Start();
        }

        void EndRebind(Action done)
        {
            _rebind?.Dispose();
            _rebind = null;
            _openedFrame = Time.frameCount; // the bound key must not also reach the book
            done?.Invoke();
        }

        public void ShowRemakeSettings() => App?.Ui.ShowGameSettings("hp1pc", () => App.Ui.CloseMenu()); // U2: HP1's own settings section

        void OnDestroy()
        {
            _rebind?.Dispose();
            _keys?.Dispose();
            foreach (var t in _bmp.Values) if (t != null) Destroy(t);
        }

        /// <summary>Texture sizes of the book's canvas: save thumbnails first, then the game's packages.</summary>
        sealed class BookContent : ICanvasContent
        {
            readonly ICanvasContent _inner;
            readonly BookHost _host;
            public BookContent(ICanvasContent inner, BookHost host) { _inner = inner; _host = host; }
            public CanvasFont Font(string path) => _inner?.Font(path);
            public bool TextureInfo(string path, out int uSize, out int vSize, out bool masked)
            {
                masked = false;
                if (path != null && path.StartsWith("bmp:", StringComparison.Ordinal)) return _host.BmpSize(path, out uSize, out vSize);
                uSize = vSize = 0;
                return _inner != null && _inner.TextureInfo(path, out uSize, out vSize, out masked);
            }
        }
    }

    /// <summary>Uncompressed 8/24/32-bit Windows bitmaps (the HP1 Save folder's thumbnails), top row first (CanvasView's convention).</summary>
    public static class BmpDecoder
    {
        public static Texture2D Load(byte[] b, string name)
        {
            if (b.Length < 54 || b[0] != 'B' || b[1] != 'M') return null;
            int off = BitConverter.ToInt32(b, 10), hdr = BitConverter.ToInt32(b, 14);
            int w = BitConverter.ToInt32(b, 18), h = BitConverter.ToInt32(b, 22);
            int bpp = BitConverter.ToInt16(b, 28), comp = BitConverter.ToInt32(b, 30);
            if (comp != 0 || w <= 0 || h == 0) return null;
            bool bottomUp = h > 0;
            h = Math.Abs(h);
            int stride = ((w * bpp + 31) / 32) * 4;
            var px = new Color32[w * h];
            int palOff = 14 + hdr;
            for (int y = 0; y < h; y++)
            {
                int row = off + (bottomUp ? h - 1 - y : y) * stride;
                for (int x = 0; x < w; x++)
                {
                    Color32 c;
                    if (bpp == 8) { int i = palOff + b[row + x] * 4; c = new Color32(b[i + 2], b[i + 1], b[i], 255); }
                    else if (bpp == 24) { int i = row + x * 3; c = new Color32(b[i + 2], b[i + 1], b[i], 255); }
                    else if (bpp == 32) { int i = row + x * 4; c = new Color32(b[i + 2], b[i + 1], b[i], 255); }
                    else return null;
                    px[y * w + x] = c; // row 0 = top
                }
            }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }
    }
}
