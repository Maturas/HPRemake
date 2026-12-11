using System;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// Not the original (launcher, owner 2026-11-13; docs\prototype\launcher-menu.html v4): the remake's own menu before
    /// the original game's front end. A night-sky stage with the Harry Potter logo, "Classic Games Remake Collection",
    /// menu music of the last played game, Settings and Quit; the game grid (PC, PlayStation 2, PlayStation, and an
    /// "Experimental" section); picking a game → play mode (single player, local co-op, online co-op) when its data is
    /// located, else the data-location screen; games not yet playable show "coming later". Owner feedback 2026-11-13 (8):
    /// game → play mode → start: single player / local co-op then choose between our level select and the original's
    /// main menu (the HP1 book, BookHost); online opens our lobby / join pages (the lobby has its own level choice and
    /// the book). UI1 (owner 2026-12-02, docs/milestones/UI1.md): one screen per game — the play modes are its tabs (no
    /// separate play-mode and online screens), Back always goes to the grid, the developer switches are in the settings.
    /// UI2 (owner 2026-12-10, docs/milestones/UI2.md): a tile opens the game's mode choice again (Single player, Local
    /// co-op, Online co-op, Game settings, Back), each mode its own screen with its options (Select level among them);
    /// both fit without a scrollbar; the explanatory lines under buttons and tiles are gone.
    /// </summary>
    public sealed partial class GameUi
    {
        /// <summary>UI2: the game's mode choice (<see cref="ShowGameModes"/>), the first screen after its tile.</summary>
        public const string LauncherModesPage = "Launcher — play mode";
        public const string LauncherDataPage = "Launcher — game data";
        public const string LauncherQuitPage = "Launcher — quit";
        /// <summary>Owner feedback 2026-11-13 (8): after the play mode, level select or the original main menu. UI2: the
        /// screen of one play mode (<see cref="ShowStart"/>; Back → the mode choice).</summary>
        public const string LauncherStartPage = "Launcher — start";
        /// <summary>U15 (owner feedback FB1119 round 3): a game not playable in the remake yet (PS2, Quidditch World Cup):
        /// its logo/cover, "Planned" and Back only (no data check, no modes).</summary>
        public const string LauncherPlannedPage = "Launcher — planned";
        /// <summary>Local players of the start page (1 = single player, 2–3 = local co-op).</summary>
        public int LauncherStartPlayers { get; private set; } = 1;

        /// <summary>The game whose mode / data screen is open (null on the grid).</summary>
        public string LauncherGame { get; private set; }
        /// <summary>True while the launcher's own screens (grid, mode, data, quit) are shown.</summary>
        public bool IsLauncherScreen => MenuVisible && (CurrentPage == LauncherPage || CurrentPage == LauncherModesPage || CurrentPage == LauncherDataPage || CurrentPage == LauncherQuitPage
                                                        || CurrentPage == LauncherStartPage || CurrentPage == LauncherSlotsPage || CurrentPage == LauncherConfirmPage
                                                        || CurrentPage == LauncherPlannedPage);
        /// <summary>GameApp: the HP1 book is on screen (our pages over it must not hide it behind the launcher's sky).</summary>
        public Func<bool> BookOpen;

        // Palette of the prototype.
        static readonly Color Ink = Hex(0xf3e9cf), InkDim = Hex(0xc9b994), Gold = Hex(0xd8b25a), GoldHi = Hex(0xf4d98b);
        static readonly Color Line = new Color(216 / 255f, 178 / 255f, 90 / 255f, 0.45f), Panel = new Color(15 / 255f, 22 / 255f, 38 / 255f, 0.86f);
        static readonly Color BtnBg = Hex(0x1e2a44), BtnPrimary = Hex(0x6a2222);
        static readonly Color StOk = Hex(0x7fbf7f), StWip = Hex(0xe0b45a), StPlan = Hex(0x8a94a8);
        static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

        const float TileW = 196, TileGap = 16;

        VisualElement _stage, _stageBody, _screen, _stageBottom, _headerActions;
        ScrollView _stageScroll;
        AudioSource _launcherMusic;
        string _launcherSong, _pendingLauncherSong;
        /// <summary>Tests and logs (owner rule: no sound in tests — the music is checked by state): the menu song selected
        /// for the launcher ("hp2pc:sm_dia_Ambient02_01.ogg"), null when silent.</summary>
        public string LauncherMusicSong => _launcherSong ?? _pendingLauncherSong;
        /// <summary>Tests and logs: the song whose clip is loaded and playing now (null: none).</summary>
        public string LauncherMusicPlaying => _launcherMusic != null && _launcherMusic.isPlaying && _launcherMusic.clip != null ? _launcherSong : null;

        // ============================================================================================ fonts (SIL OFL, Assets)

        static Font _cinzel, _cinzelDeco, _alegreya, _alegreyaBold;
        static bool _fontsLoaded;

        static void LoadFonts()
        {
            if (_fontsLoaded) return;
            _fontsLoaded = true;
            _cinzel = Resources.Load<Font>("HPRemake/LauncherFonts/Cinzel-VariableFont_wght");
            _cinzelDeco = Resources.Load<Font>("HPRemake/LauncherFonts/CinzelDecorative-Bold");
            _alegreya = Resources.Load<Font>("HPRemake/LauncherFonts/AlegreyaSans-Medium");
            _alegreyaBold = Resources.Load<Font>("HPRemake/LauncherFonts/AlegreyaSans-Bold");
        }

        static void SetFont(VisualElement e, Font f) { if (f != null) e.style.unityFontDefinition = FontDefinition.FromFont(f); }
        static void Head(VisualElement e) => SetFont(e, _cinzel);
        static void Body(VisualElement e) => SetFont(e, _alegreya);

        static Label L(string text, float size, Color color, Font font = null, bool bold = false)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = color;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            SetFont(l, font ?? _alegreya);
            return l;
        }

        static void Border(VisualElement e, Color c, float w = 1, float radius = 4)
        {
            e.style.borderLeftWidth = w; e.style.borderRightWidth = w; e.style.borderTopWidth = w; e.style.borderBottomWidth = w;
            e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
            e.style.borderTopLeftRadius = radius; e.style.borderTopRightRadius = radius; e.style.borderBottomLeftRadius = radius; e.style.borderBottomRightRadius = radius;
        }

        static void Pad(VisualElement e, float v, float h) { e.style.paddingTop = v; e.style.paddingBottom = v; e.style.paddingLeft = h; e.style.paddingRight = h; }

        /// <summary>Gold border and lift while hovered or focused (the prototype's :hover / :focus-visible).</summary>
        static void Highlight(VisualElement e, Color normal, bool lift = false)
        {
            bool hover = false, focus = false;
            void Apply()
            {
                bool on = hover || focus;
                var c = on ? GoldHi : normal;
                e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
                if (lift) e.style.translate = new Translate(0, on ? -4 : 0);
            }
            e.RegisterCallback<PointerEnterEvent>(_ => { hover = true; Apply(); });
            e.RegisterCallback<PointerLeaveEvent>(_ => { hover = false; Apply(); });
            e.RegisterCallback<FocusInEvent>(_ => { focus = true; Apply(); });
            e.RegisterCallback<FocusOutEvent>(_ => { focus = false; Apply(); });
        }

        /// <summary>The prototype's .btn: navy, gold hairline, Cinzel capitals (primary: ember red).</summary>
        static Button StyledButton(string text, Action onClick, bool primary = false, float size = 13)
        {
            var b = new Button(onClick) { text = text.ToUpperInvariant(), focusable = true };
            b.style.backgroundColor = primary ? BtnPrimary : BtnBg;
            Border(b, primary ? Gold : Line, 1, 3);
            Pad(b, 9, 16);
            b.style.marginLeft = 0; b.style.marginRight = 10; b.style.marginTop = 0; b.style.marginBottom = 0;
            b.style.color = Ink;
            b.style.fontSize = size;
            b.style.letterSpacing = 1.6f;
            b.style.unityFontStyleAndWeight = FontStyle.Bold;
            Head(b);
            Highlight(b, primary ? Gold : Line);
            return b;
        }

        // ============================================================================================ stage

        void BuildStage()
        {
            LoadFonts();
            _stage = new VisualElement { name = "launcher-stage", style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0, display = DisplayStyle.None } };
            var sky = new Image { image = LauncherCatalog.Sky(), scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore,
                                  style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0 } };
            _stage.Add(sky);
            _stage.Add(new CandleMotes());

            var col = new VisualElement { style = { flexGrow = 1, flexDirection = FlexDirection.Column, alignSelf = Align.Center, width = Length.Percent(100), maxWidth = 1280,
                                                    paddingLeft = 24, paddingRight = 24, paddingTop = 18 } };
            _stage.Add(col);

            // Header: logo + wordmark | music, Settings, Quit.
            var header = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, justifyContent = Justify.SpaceBetween, flexShrink = 0, marginBottom = 14 } };
            var brand = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            var logo = LauncherCatalog.Logo();
            if (logo != null)
                brand.Add(new Image { name = "launcher-logo", image = logo, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore,
                                      style = { height = 88, width = 88f * logo.width / logo.height, marginRight = 18 } });
            else
            {
                // No logo file: the slot shows a wordmark (Cinzel Decorative).
                var wm = L("Harry Potter", 40, GoldHi, _cinzelDeco ?? _cinzel, true);
                wm.name = "launcher-logo-text";
                wm.style.marginRight = 18;
                wm.style.textShadow = new TextShadow { offset = Vector2.zero, blurRadius = 12, color = new Color(244 / 255f, 217 / 255f, 139 / 255f, 0.4f) };
                brand.Add(wm);
            }
            var words = new VisualElement();
            var title = L("Classic Games Remake Collection", 24, GoldHi, _cinzelDeco ?? _cinzel, true);
            title.style.textShadow = new TextShadow { offset = Vector2.zero, blurRadius = 10, color = new Color(244 / 255f, 217 / 255f, 139 / 255f, 0.35f) };
            words.Add(title);
            var sub = L("YEARS 1 · 2 · 3 · PC · PS2 · PS1", 12, InkDim, _cinzel);
            sub.style.letterSpacing = 3.8f;
            sub.style.marginTop = 6;
            words.Add(sub);
            brand.Add(words);
            header.Add(brand);

            var actions = _headerActions = new VisualElement { name = "launcher-header-actions", style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            // U8 (owner feedback FB1119 round 3): no "Menu music: last played …" line in the header any more.
            var settings = StyledButton("Settings", () => ShowSettings(() => ShowLauncher()));
            settings.name = "launcher-settings";
            actions.Add(settings);
            var quit = StyledButton("Quit", ShowQuitConfirm);
            quit.name = "launcher-quit";
            quit.style.marginRight = 0;
            actions.Add(quit);
            header.Add(actions);
            col.Add(header);

            _stageScroll = new ScrollView(ScrollViewMode.Vertical) { name = "launcher-scroll", style = { flexGrow = 1, flexShrink = 1, minHeight = 0 } };
            _stageScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            // U5 (owner feedback FB1119): a visible scrollbar when the grid does not fit (wheel, arrows and focus scroll it too).
            _stageScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _stageScroll.mouseWheelScrollSize = 60;
            StyleScroller(_stageScroll.verticalScroller);
            col.Add(_stageScroll);
            _stageBody = _stageScroll.contentContainer;
            _stageBody.style.paddingBottom = 18;
            // Not the prototype's left-aligned auto-fill grid: the fixed three-column grid is centred in the window.
            _screen = new VisualElement { name = "launcher-screen", style = { alignItems = Align.Center } };
            _stageBody.Add(_screen);

            // Era studio logos, the technical note, the footer. U6 (owner feedback FB1119): a fixed bottom panel, always drawn
            // over the grid like the header (the grid scrolls between them), no longer the end of the scrolled content.
            // U10/U11 (owner feedback FB1119 round 3): on the grid only, and shorter: smaller logos, the disclaimer in a
            // smaller type across the panel's full width (1–2 lines), no "Our launcher…" / key-hint footer.
            _stageBottom = new VisualElement { name = "launcher-bottom", style = { flexShrink = 0, paddingTop = 6, paddingBottom = 6 } };
            col.Add(_stageBottom);
            var studios = new VisualElement { name = "launcher-studios", style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, justifyContent = Justify.Center, alignItems = Align.Center,
                                                                                   marginTop = 0, paddingTop = 2, paddingBottom = 2, backgroundColor = new Color(8 / 255f, 12 / 255f, 22 / 255f, 0.55f),
                                                                                   borderTopWidth = 1, borderBottomWidth = 1, borderTopColor = Line, borderBottomColor = Line } };
            foreach (var (file, who, key) in LauncherCatalog.Studios)
            {
                var t = LauncherCatalog.Studio(file, key);
                if (t == null) continue;
                float h = 32, w = Mathf.Min(130, h * t.width / t.height);
                studios.Add(new Image { image = t, scaleMode = ScaleMode.ScaleToFit, tooltip = who, style = { width = w, height = h, marginLeft = 12, marginRight = 12, marginTop = 5, marginBottom = 5, opacity = 0.92f } });
            }
            Debug.Log($"[Launcher] studio logos: {studios.childCount} of {LauncherCatalog.Studios.Length}");
            if (studios.childCount > 0) _stageBottom.Add(studios);
            // UI2 (owner 2026-12-10): the notice kept, short — what it is, that it needs the player's own game files, the
            // trademark line.
            var tech = L("Fan-made remake. Plays from your own copies of the original games; no game content is included. " +
                         "Harry Potter names, logos and box art are trademarks of their owners.", 10.5f, InkDim);
            tech.name = "launcher-tech";
            tech.style.unityTextAlign = TextAnchor.UpperCenter;
            tech.style.alignSelf = Align.Stretch;
            tech.style.marginTop = 5;
            tech.style.opacity = 0.85f;
            _stageBottom.Add(tech);

            // Arrow keys / D-pad: move between the nearest focusable in that direction (tiles are a 2D grid).
            _stage.RegisterCallback<NavigationMoveEvent>(OnStageMove);
            _menu.Insert(0, _stage);
        }

        /// <summary>U5: the grid's scrollbar in the launcher's colours (a thin gold dragger on a dark track).</summary>
        static void StyleScroller(Scroller sc)
        {
            if (sc == null) return;
            sc.style.width = 12;
            sc.style.marginLeft = 6;
            sc.style.backgroundColor = new Color(8 / 255f, 12 / 255f, 22 / 255f, 0.55f);
            sc.style.borderLeftWidth = 0;
            if (sc.lowButton != null) sc.lowButton.style.display = DisplayStyle.None;
            if (sc.highButton != null) sc.highButton.style.display = DisplayStyle.None;
            var tracker = sc.slider?.Q(className: BaseSlider<float>.trackerUssClassName);
            if (tracker != null) { tracker.style.backgroundColor = new Color(0, 0, 0, 0); tracker.style.borderLeftWidth = 0; tracker.style.borderRightWidth = 0; }
            var dragger = sc.slider?.Q(className: BaseSlider<float>.draggerUssClassName);
            if (dragger != null)
            {
                dragger.style.backgroundColor = new Color(216 / 255f, 178 / 255f, 90 / 255f, 0.75f);
                dragger.style.borderTopLeftRadius = 4; dragger.style.borderTopRightRadius = 4; dragger.style.borderBottomLeftRadius = 4; dragger.style.borderBottomRightRadius = 4;
                dragger.style.borderLeftWidth = 0; dragger.style.borderRightWidth = 0; dragger.style.borderTopWidth = 0; dragger.style.borderBottomWidth = 0;
            }
        }

        void OnStageMove(NavigationMoveEvent e)
        {
            if (e.direction == NavigationMoveEvent.Direction.Next || e.direction == NavigationMoveEvent.Direction.Previous || e.direction == NavigationMoveEvent.Direction.None) return;
            if (_page.style.display == DisplayStyle.Flex) return; // a normal page over the stage navigates as before
            var cur = _stage.focusController?.focusedElement as VisualElement;
            if (cur is TextField || cur?.GetFirstAncestorOfType<TextField>() != null) { if (e.direction == NavigationMoveEvent.Direction.Left || e.direction == NavigationMoveEvent.Direction.Right) return; }
            var all = _stage.Query<VisualElement>().Where(x => x.focusable && x.canGrabFocus && x.enabledInHierarchy && x.resolvedStyle.display == DisplayStyle.Flex && !(x is ScrollView) && x.worldBound.width > 0).ToList();
            if (all.Count == 0) return;
            if (cur == null || !all.Contains(cur)) { all[0].Focus(); e.StopPropagation(); return; }
            var c = cur.worldBound.center;
            Vector2 dir = e.direction switch
            {
                NavigationMoveEvent.Direction.Left => Vector2.left, NavigationMoveEvent.Direction.Right => Vector2.right,
                NavigationMoveEvent.Direction.Up => Vector2.down, _ => Vector2.up, // panel y grows downwards
            };
            VisualElement best = null;
            float bestScore = float.MaxValue;
            foreach (var x in all)
            {
                if (x == cur) continue;
                var d = x.worldBound.center - c;
                float along = Vector2.Dot(d, dir);
                if (along <= 4f) continue;
                float across = Mathf.Abs(dir.x != 0 ? d.y : d.x);
                float score = along + across * 2.5f;
                if (score < bestScore) { bestScore = score; best = x; }
            }
            // M4.13: the stage also holds elements outside the scroll view (e.g. the bottom panel); ScrollTo throws for
            // those (seen when a guest's pad navigated the launcher after the host ended the session).
            if (best != null) { best.Focus(); if (_stageScroll != null && _stageScroll.contentContainer.Contains(best)) _stageScroll.ScrollTo(best); }
            e.StopPropagation();
        }

        /// <summary>Shows the stage (sky, header, footer) behind our pages while no game or book is on screen.</summary>
        void UpdateStage(bool launcherScreen)
        {
            if (_stage == null) return;
            bool backdrop = launcherScreen || (Session == null && !(BookOpen?.Invoke() ?? false));
            _stage.style.display = backdrop ? DisplayStyle.Flex : DisplayStyle.None;
            _stageScroll.style.visibility = launcherScreen ? Visibility.Visible : Visibility.Hidden;
            // U10: the bottom panel belongs to the grid only (none in a game's screens or our pages over the sky).
            if (_stageBottom != null) _stageBottom.style.display = launcherScreen && CurrentPage == LauncherPage ? DisplayStyle.Flex : DisplayStyle.None;
            // UI1: the header's Settings and Quit belong to the grid. Under our pages they stayed live (gamepad focus could
            // reach them; Settings opened a second settings page over the first, Quit asked to quit from inside a lobby).
            if (_headerActions != null) _headerActions.style.display = launcherScreen && CurrentPage == LauncherPage ? DisplayStyle.Flex : DisplayStyle.None;
            _page.style.display = launcherScreen ? DisplayStyle.None : DisplayStyle.Flex;
            // A normal page over the stage: below the header, in the launcher's panel colours.
            _page.style.marginTop = backdrop && !launcherScreen ? 110 : 0;
            _page.style.maxHeight = backdrop && !launcherScreen ? Length.Percent(80) : Length.Percent(92);
            _menu.style.backgroundColor = backdrop ? new Color(0, 0, 0, 0) : new Color(0, 0, 0, 0.6f);
        }

        void OpenLauncherScreen(string page, string game, Action back)
        {
            CurrentPage = page;
            LauncherGame = game;
            // U9 (owner feedback FB1119 round 3): entering a game's screen makes its title music the launcher's music for
            // the rest of the menu (the grid and settings too) until another game's screen is entered. A game without
            // menu music (Quidditch World Cup) leaves the current song playing.
            if (game != null && LauncherCatalog.MusicGameFor(game) is LauncherCatalog.Game mg) _menuMusicGame = mg.Id;
            _back = back;
            Rows.Clear();
            _page.Clear();
            _screen.Clear();
            _menu.style.display = DisplayStyle.Flex;
            if (Session != null) Session.MenuOpen = true;
            UpdateStage(true);
            _stageScroll.scrollOffset = Vector2.zero;
        }

        void FocusFirstIn(VisualElement root, VisualElement preferred = null)
        {
            var first = preferred ?? root.Query<VisualElement>().Where(e => e.focusable && e.canGrabFocus && e.enabledInHierarchy && !(e is ScrollView)).First();
            if (first == null) return;
            first.schedule.Execute(() => first.Focus());
            first.Focus();
        }

        // ============================================================================================ main screen: the game grid

        /// <summary>
        /// The start page: our launcher's game grid. <paramref name="notice"/> = why the last attempt failed (hosting, a
        /// session that ended).
        /// </summary>
        public void ShowLauncher(string notice = null)
        {
            OpenLauncherScreen(LauncherPage, null, () => { });
            if (!string.IsNullOrEmpty(notice))
            {
                var n = L(notice, 15, NoticeColor);
                n.name = "menu-notice";
                n.style.marginBottom = 12;
                _screen.Add(n);
            }
            var s = Settings?.Current;
            VisualElement Section(VisualElement head, IEnumerable<LauncherCatalog.Game> games, int columns)
            {
                var sec = new VisualElement { style = { marginBottom = 22, width = columns * TileW + (columns - 1) * TileGap } };
                var h = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, height = 20, marginBottom = 12 } };
                h.Add(head);
                h.Add(new VisualElement { style = { flexGrow = 1, minWidth = 40, height = 1, marginLeft = 12, backgroundColor = Line } });
                sec.Add(h);
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                int i = 0;
                foreach (var g in games)
                {
                    var t = Tile(g, s);
                    if (i++ > 0) t.style.marginLeft = TileGap;
                    row.Add(t);
                }
                sec.Add(row);
                return sec;
            }
            Label H2(string text, Color c, float size = 15, float spacing = 4.2f)
            {
                var l = L(text.ToUpperInvariant(), size, c, _cinzel, true);
                l.style.letterSpacing = spacing;
                l.style.whiteSpace = WhiteSpace.NoWrap;
                l.style.flexShrink = 0;
                return l;
            }
            var main = LauncherCatalog.Games.Where(g => !g.Experimental).ToArray();
            _screen.Add(Section(H2("PC CD-ROM", Gold), main.Where(g => g.Platform == "PC"), 3));
            _screen.Add(Section(H2("PlayStation 2", Gold), main.Where(g => g.Platform == "PS2"), 3));
            // PlayStation (2 tiles) and, in the third column, the Experimental section: tile columns align across rows.
            var pair = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            pair.Add(Section(H2("PlayStation", Gold), main.Where(g => g.Platform == "PS1"), 2));
            var exp = Section(H2("Experimental", StWip, 17, 4.1f), LauncherCatalog.Games.Where(g => g.Experimental), 1);
            exp.name = "launcher-experimental";
            exp.style.marginLeft = TileGap;
            pair.Add(exp);
            _screen.Add(pair);

            var last = LauncherCatalog.Find(s?.LastPlayedGame);
            FocusFirstIn(_screen, last != null ? _screen.Q("launcher-tile-" + last.Id) : null);
        }

        /// <summary>One game tile: the art (or the procedural cover with platform band and title) and the meta lines.</summary>
        VisualElement Tile(LauncherCatalog.Game g, GameSettings s)
        {
            var b = new Button(() => PickGame(g.Id)) { name = "launcher-tile-" + g.Id, focusable = true, tooltip = $"{g.Title}, {g.PlatformName}" };
            b.style.width = TileW;
            b.style.flexDirection = FlexDirection.Column;
            b.style.alignItems = Align.Stretch;
            b.style.backgroundColor = Panel;
            Border(b, Line, 1, 4);
            Pad(b, 0, 0);
            b.style.marginLeft = 0; b.style.marginRight = 0; b.style.marginTop = 0; b.style.marginBottom = 0;
            // No overflow clipping on the rounded tile: a rounded mask needs a stencil buffer, which the -capture UI texture lacks.
            Highlight(b, Line, true);
            b.RegisterCallback<FocusInEvent>(_ => { if (_stageScroll != null && _stageScroll.contentContainer.Contains(b)) _stageScroll.ScrollTo(b); });

            var art = new VisualElement { pickingMode = PickingMode.Ignore, style = { height = TileW * 4f / 3f, overflow = Overflow.Hidden } };
            var tex = LauncherCatalog.Tile(g);
            art.Add(new Image { name = tex != null ? "tile-art" : "tile-fallback", image = tex ?? LauncherCatalog.FallbackTile(g), scaleMode = ScaleMode.ScaleAndCrop, pickingMode = PickingMode.Ignore,
                                style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0 } });
            if (tex == null)
            {
                var (band, ink) = g.Platform switch { "PC" => (Hex(0xe9e1c9), Hex(0x2a2416)), "PS2" => (Hex(0x123a8a), Hex(0xe8eefc)), _ => (Hex(0x111111), Hex(0xf0f0f0)) };
                var plat = L(g.PlatformName.ToUpperInvariant(), 11, ink, _cinzel, true);
                plat.style.letterSpacing = 2f;
                plat.style.backgroundColor = band;
                Pad(plat, 6, 10);
                plat.style.position = Position.Absolute; plat.style.left = 0; plat.style.right = 0; plat.style.top = 0;
                art.Add(plat);
                var t = L(g.Title, 17, GoldHi, _cinzel, true);
                t.style.position = Position.Absolute; t.style.left = 12; t.style.right = 12; t.style.top = 44;
                t.style.unityTextAlign = TextAnchor.UpperCenter;
                art.Add(t);
            }
            b.Add(art);

            var meta = new VisualElement { pickingMode = PickingMode.Ignore, style = { paddingLeft = 12, paddingRight = 12, paddingTop = 10, paddingBottom = 12 } };
            if (tex == null)
            {
                var title = L(g.Title, 15, Ink, _cinzel, true);
                title.style.marginBottom = 5;
                meta.Add(title);
            }
            VisualElement Line2(VisualElement a, VisualElement c)
            {
                var r = new VisualElement { pickingMode = PickingMode.Ignore, style = { flexDirection = FlexDirection.Row, justifyContent = Justify.SpaceBetween, alignItems = Align.Center, marginBottom = 4 } };
                foreach (var x in new[] { a, c }) { x.style.whiteSpace = WhiteSpace.NoWrap; x.style.flexShrink = 0; }
                r.Add(a); r.Add(c);
                return r;
            }
            meta.Add(Line2(L($"{g.PlatformName} · {g.Year}", 13, InkDim), L(g.Developer, 13, InkDim)));
            var st = new VisualElement { pickingMode = PickingMode.Ignore, style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            var sc = g.Status == LauncherCatalog.Status.Complete ? StOk : g.Status == LauncherCatalog.Status.Playable ? StOk : g.Status == LauncherCatalog.Status.InDevelopment ? StWip : StPlan;
            var dot = new VisualElement { pickingMode = PickingMode.Ignore, style = { width = 8, height = 8, marginRight = 6, backgroundColor = sc } };
            Border(dot, sc, 0, 4);
            st.Add(dot);
            var stl = L(LauncherCatalog.StatusText(g.Status).ToUpperInvariant(), 11, sc, _alegreyaBold, true);
            stl.style.letterSpacing = 0.7f;
            stl.style.whiteSpace = WhiteSpace.NoWrap;
            st.Add(stl);
            bool data = LauncherCatalog.DataFound(g, s);
            // UI2: only the missing data is worth a word ("Game data found" ran into "In development" on the HP3 tile).
            var dl = L(data ? "" : "Game data needed", 11, InkDim);
            dl.name = "tile-data";
            meta.Add(Line2(st, dl));
            b.Add(meta);
            return b;
        }

        /// <summary>A tile: play mode when the game's data is located, else the data-location screen.</summary>
        public void PickGame(string id)
        {
            var g = LauncherCatalog.Find(id);
            if (g == null) return;
            // U15 (owner feedback FB1119 round 3): a game not playable yet opens its "planned" screen (no data look-up).
            if (!g.Playable) ShowPlanned(id);
            else if (LauncherCatalog.DataFound(g, Settings?.Current)) ShowGameModes(id);   // UI2: the game's mode choice
            else ShowDataLocation(id);
        }

        /// <summary>
        /// U15 (owner feedback FB1119 round 3; not the original): the screen of a game the remake cannot play yet (the PS2
        /// versions, Quidditch World Cup): logo or title, box cover, "Planned", Back. It reads no game data (the
        /// Quidditch World Cup tile used to search for its data and open the play-mode screen; the owner saw it crash).
        /// </summary>
        public void ShowPlanned(string id)
        {
            var g = LauncherCatalog.Find(id);
            if (g == null) { ShowLauncher(); return; }
            OpenLauncherScreen(LauncherPlannedPage, id, () => ShowLauncher());
            var p = PanelBox(g);
            var planned = L(LauncherCatalog.StatusText(g.Status).ToUpperInvariant(), 15, StPlan, _cinzel, true);
            planned.name = "launcher-planned";
            planned.style.letterSpacing = 3f;
            planned.style.marginBottom = 8;
            p.Add(planned);
            p.Add(Note("Not playable yet."));
            var back = StyledButton("Back", Back);
            back.name = "launcher-back";
            p.Add(RowOf(back));
            FocusFirstIn(_screen, back);
        }

        /// <summary>The game's logo, cover and panel. <paramref name="crumb"/> (UI1): where in the game's screens this is
        /// ("Single player › New game"), after the platform tag: a breadcrumb instead of bare page changes.</summary>
        VisualElement PanelBox(LauncherCatalog.Game g, string crumb = null)
        {
            // U1 (owner addition): the game's own logo, big, above its launcher panels.
            var logo = GameLogo(g);
            if (logo != null) _screen.Add(logo);
            var p = new VisualElement { name = "launcher-panel", style = { backgroundColor = Panel, maxWidth = 800, flexGrow = 1, flexShrink = 1, alignSelf = Align.FlexStart } };
            Border(p, Line, 1, 4);
            Pad(p, 18, 22);
            if (g != null)
            {
                // U14 (owner feedback FB1119 round 3): the platform as a small tag (PC and PS1 versions share a logo), the
                // title only when the data has no logo; the year / developer / status line is gone.
                var plat = L((g.PlatformName + (string.IsNullOrEmpty(crumb) ? "" : "  ›  " + crumb)).ToUpperInvariant(), 12, InkDim, _cinzel, true);
                plat.name = "launcher-platform";
                plat.style.letterSpacing = 2.5f;
                plat.style.marginBottom = logo != null ? 12 : 6;
                p.Add(plat);
                if (logo == null)
                {
                    var h = L(g.Title.ToUpperInvariant(), 20, Gold, _cinzel, true);
                    h.name = "launcher-title";
                    h.style.letterSpacing = 3.5f;
                    h.style.marginBottom = 14;
                    p.Add(h);
                }
                // U14: the game's box cover beside the panel (from its data where it has one, LauncherCatalog.Cover).
                var row = new VisualElement { name = "launcher-gamerow", style = { flexDirection = FlexDirection.Row, alignItems = Align.FlexStart, justifyContent = Justify.Center,
                                                                                   width = Length.Percent(100), maxWidth = 1100, alignSelf = Align.Center } };
                var cover = CoverImage(g);
                if (cover != null) row.Add(cover);
                row.Add(p);
                _screen.Add(row);
                return p;
            }
            p.style.width = Length.Percent(100);
            p.style.alignSelf = Align.Center;
            _screen.Add(p);
            return p;
        }

        /// <summary>U14: the box cover, about two fifths of the window's height (220–400 panel px), with the tile's gold
        /// hairline; null when there is none.</summary>
        VisualElement CoverImage(LauncherCatalog.Game g)
        {
            var tex = LauncherCatalog.Cover(g, Settings?.Current);
            if (tex == null) return null;
            var img = new Image { name = "launcher-cover", image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore,
                                  style = { flexShrink = 0, marginRight = 20 } };
            Border(img, Line, 1, 2);
            float aspect = tex.width / (float)tex.height;
            void Fit()
            {
                var r = _stage != null ? _stage.layout : default;
                float h = r.height > 0 ? Mathf.Clamp(r.height * 0.42f, 220f, 400f) : 320f;
                img.style.height = h;
                img.style.width = h * aspect;
            }
            Fit();
            EventCallback<GeometryChangedEvent> onStage = _ => Fit();
            _stage.RegisterCallback(onStage);
            img.RegisterCallback<DetachFromPanelEvent>(_ => _stage.UnregisterCallback(onStage));
            return img;
        }

        static Label Note(string text, Color? c = null, float size = 14)
        {
            var l = L(text, size, c ?? InkDim);
            l.style.marginBottom = 12;
            return l;
        }

        static VisualElement RowOf(params VisualElement[] items)
        {
            var r = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, flexWrap = Wrap.Wrap, marginTop = 6 } };
            foreach (var i in items) r.Add(i);
            return r;
        }

        // ============================================================================================ the game screen

        /// <summary>UI1: the play mode each game's screen last showed in this run (1 single, 2–3 local co-op, 0 online).</summary>
        readonly Dictionary<string, int> _lastPlayers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>What a game's screens can offer now: any play (its content loads), local co-op, online co-op.</summary>
        (bool play, bool coop, bool online) Modes(LauncherCatalog.Game g)
        {
            bool play = g.Id == "hp1pc" ? GameContentSource.Shared != null : g.Id == "hp2pc" ? GameContentSource.SharedHp2 != null
                      : g.Id == "hp3pc" ? GameContentSource.SharedHp3 != null : true;
            bool ps1 = g.Id == "hp1ps1" || g.Id == "hp2ps1";
            return (play, play && !ps1, play && LauncherCatalog.OnlinePlayable(g));
        }

        /// <summary>
        /// UI2 (owner 2026-12-10: "after entering a game's submenu, no sidebar is needed in the main selection of Single
        /// Player, Online or Local"): the first screen after a game's tile — only the play mode: Single player, Local
        /// co-op, Online co-op, then Game settings and Back (→ the grid). A mode the game cannot do yet is a dimmed,
        /// disabled choice (PS1 co-op and online). Choosing a mode opens that mode's screen (<see cref="ShowStart"/>); the
        /// focus starts on the mode used last for this game in this run. (UI1 had made the modes tabs of one screen with
        /// the mode's options under them; with the options it needed a scrollbar.)
        /// </summary>
        public void ShowGameModes(string id)
        {
            var g = LauncherCatalog.Find(id);
            if (g == null) { ShowLauncher(); return; }
            if (!g.Playable) { ShowPlanned(id); return; }   // U15
            var (play, coop, online) = Modes(g);
            OpenLauncherScreen(LauncherModesPage, id, () => ShowLauncher());
            var p = PanelBox(g);
            var row = new VisualElement { name = "launcher-modes", style = { flexDirection = FlexDirection.Row, marginBottom = 12 } };
            const string notYet = "Not available yet";
            ChoiceTile(row, "launcher-single", "Single player", null, () => ShowStart(id, 1), play);
            ChoiceTile(row, "launcher-coop", "Local co-op", coop ? $"2–{LocalPlayerManager.MaxPlayers} players on this PC" : notYet,
                       () => ShowStart(id, Mathf.Clamp(Mathf.Max(2, LocalCoopPlayers), 2, LocalPlayerManager.MaxPlayers)), coop);
            ChoiceTile(row, "launcher-online", "Online co-op", online ? "Host or join a lobby" : notYet, () => ShowStart(id, 0), online).style.marginRight = 0;
            foreach (var b in row.Children()) b.style.minHeight = 92;
            p.Add(row);
            if (g.Id == "hp1ps1" || g.Id == "hp2ps1")
            {
                var dev = Note(LauncherCatalog.StatusText(g.Status), StWip, 13);   // "In development"
                dev.name = "launcher-indev-note";
                p.Add(dev);
            }
            var back = StyledButton("Back", Back);
            back.name = "launcher-back";
            p.Add(RowOf(GameSettingsButton(id, () => ShowGameModes(id)), back)); // U2: the game's own settings section
            int last = _lastPlayers.TryGetValue(id, out var n) ? n : 1;
            string focus = last == 0 && online ? "launcher-online" : last > 1 && coop ? "launcher-coop" : "launcher-single";
            FocusFirstIn(_screen, _screen.Q(focus));
            // "Show intro logos": the game's logos the first time its screens open in this run (then this screen again).
            if (LauncherReplacesMenus) FrontEnd.PlayIntro(id, () => ShowGameModes(id));
        }

        /// <summary>A big choice button of the launcher's panels (title in capitals, a line of text).</summary>
        Button ChoiceTile(VisualElement row, string name, string title, string text, Action click, bool enabled = true)
        {
            var b = new Button(click) { name = name, focusable = true };
            b.style.flexGrow = 1; b.style.flexBasis = 0;
            b.style.flexDirection = FlexDirection.Column;
            b.style.alignItems = Align.FlexStart;
            b.style.backgroundColor = BtnBg;
            Border(b, Line, 1, 4);
            Pad(b, 16, 16);
            b.style.marginLeft = 0; b.style.marginRight = 12; b.style.marginTop = 0; b.style.marginBottom = 0;
            var t = L(title.ToUpperInvariant(), 15, Ink, _cinzel, true);
            t.style.letterSpacing = 1.2f;
            t.style.marginBottom = string.IsNullOrEmpty(text) ? 0 : 8;
            b.Add(t);
            if (!string.IsNullOrEmpty(text))   // U14: optional (no line where the title says it all)
            {
                var d = L(text, 14, InkDim);
                d.style.unityTextAlign = TextAnchor.UpperLeft;
                b.Add(d);
            }
            Highlight(b, Line);
            b.SetEnabled(enabled);
            row.Add(b);
            return b;
        }

        /// <summary>
        /// UI2 (owner 2026-12-10: "the Select Level button should be AFTER selecting single/online/local"): the screen of
        /// one play mode, opened from the mode choice (<see cref="ShowGameModes"/>); Back (and Esc / B) returns there.
        /// <list type="bullet">
        /// <item>Single player / local co-op (<paramref name="players"/> 1–3; local co-op sets its player count here):
        /// Continue, New game, Load game, the level replay (HP3 bookmarks, PS1 map select), Select level, the HP2 PvP duel
        /// (local co-op) and the main-menu extras (U1, owner 2026-11-19; with the developer toggle "Original main menu":
        /// Select level and the original's main menu instead, owner feedback 2026-11-13 (8)).</item>
        /// <item>Online co-op (<paramref name="players"/> 0): Host a lobby (our lobby page, where the level is chosen) or
        /// Join one (our join page).</item>
        /// </list>
        /// Then Game settings (that game's tab of the settings) and Back. <paramref name="notice"/>: why the last online
        /// attempt failed (shown on the online screen). A mode the game cannot do falls back to single player.
        /// </summary>
        public void ShowStart(string id, int players, string notice = null) => ShowStart(id, players, notice, null);

        void ShowStart(string id, int players, string notice, string focus)
        {
            var g = LauncherCatalog.Find(id);
            if (g == null || !g.Playable) { ShowLauncher(); return; }
            var (play, coop, online) = Modes(g);
            bool ps1 = g.Id == "hp1ps1" || g.Id == "hp2ps1";
            players = Mathf.Clamp(players, 0, LocalPlayerManager.MaxPlayers);
            if (players == 0 && !online) players = 1;
            if (players > 1 && !coop) players = 1;
            if (players > 1) LocalCoopPlayers = players;
            OpenLauncherScreen(LauncherStartPage, id, () => ShowGameModes(id));
            LauncherStartPlayers = players;
            _lastPlayers[id] = players;
            string mode = players == 0 ? "Online co-op" : players == 1 ? "Single player" : $"Local co-op · {players} players";
            var p = PanelBox(g, mode);

            if (ps1)
            {
                // U14 / UI2: the status and the two keys that matter, in one short line.
                var dev = Note("In development · F2 render mode · F4 lighting", StWip, 13);
                dev.name = "launcher-indev-note";
                p.Add(dev);
            }
            if (!string.IsNullOrEmpty(notice)) { var n = Note(notice, NoticeColor); n.name = "menu-notice"; p.Add(n); }

            void Footer()
            {
                var back = StyledButton("Back", Back);
                back.name = "launcher-back";
                p.Add(RowOf(GameSettingsButton(id, () => ShowStart(id, players)), back)); // U2: the game's own settings section
            }

            if (players == 0)
            {
                // UI2: the level is chosen in the lobby (Host); no explanatory paragraph.
                var row = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 10 } };
                ChoiceTile(row, "launcher-host", "Host a lobby", "You choose the level",
                           () => { Settings?.Set(x => x.LastPlayedGame = id); _onlineGame = id; Host?.Invoke(DefaultPort, id); });
                ChoiceTile(row, "launcher-join", "Join a lobby", "Enter the host's address", () => { _onlineGame = id; ShowJoin(null); }).style.marginRight = 0;
                p.Add(row);
                Footer();
                FocusFirstIn(_screen, _screen.Q(focus ?? "launcher-host"));
                return;
            }

            if (players > 1)
            {
                var count = new OptionRow("Players", () => LocalCoopPlayers.ToString(),
                                          d => { int n = Mathf.Clamp(LocalCoopPlayers + (d >= 0 ? 1 : -1), 2, LocalPlayerManager.MaxPlayers); ShowStart(id, n, null, "launcher-coop-count"); },
                                          "Keyboard and mouse is player 1; players 2 and 3 need gamepads (they can also join in the level with Start).") { name = "launcher-coop-count" };
                count.style.marginBottom = 10;
                Rows[count.Key] = count;
                p.Add(count);
            }
            void Played() => Settings?.Set(x => x.LastPlayedGame = g.Id);
            if (LauncherReplacesMenus)
            {
                // U1: the launcher's start screen replaces the game's main menu (the developer toggle in the settings brings it back).
                BuildGameStart(g, p, players);
                Footer();
                var cont = _screen.Q<Button>("launcher-continue");
                FocusFirstIn(_screen, focus != null ? _screen.Q(focus)
                                    : cont != null && cont.enabledSelf ? cont : _screen.Q("launcher-newgame") ?? _screen.Q("launcher-levelselect"));
                // "Show intro logos": the game's logos the first time its screens open in this run (then this screen again).
                FrontEnd.PlayIntro(id, () => ShowStart(id, players));
                return;
            }
            // Developer toggle "Original main menu": our level select (not the original) or the game's own main menu.
            var choices = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 8 } };
            var sel = ChoiceTile(choices, "launcher-levelselect", "Select level", null,
                       () => { Played(); LevelGame = g.Id; ShowLevels(() => ShowStart(id, players), players, false, true); });
            if (g.Id == "hp3pc" || ps1) sel.style.marginRight = 0;   // Not the original (H3.3 / P1.1): no front end ported yet: level select only.
            else if (g.Id == "hp2pc")
            {
                // Owner feedback L15 (2026-11-14): one "Play" into HP2's own front end, as HP1's "Enter main menu". Not the
                // original: FEBook is ported only in part (L8): its main page as shipped in hgame.u and the in-game page.
                ChoiceTile(choices, "launcher-hp2mainmenu", "Play", null,
                           () => { Played(); CloseMenu(); PlayHp2Menu?.Invoke(players); }).style.marginRight = 0;
            }
            else
                ChoiceTile(choices, "launcher-mainmenu", "Enter main menu", null,
                           () => { Played(); CloseMenu(); PlayBook?.Invoke(players); }).style.marginRight = 0;
            AddLocalPvpTile(g.Id, choices, players);   // experimental PvP duel (H2.11): HP2 local co-op only
            foreach (var c in choices.Children()) c.style.marginRight = c == choices[choices.childCount - 1] ? 0 : 12;
            p.Add(choices);
            Footer();
            FocusFirstIn(_screen, focus != null ? _screen.Q(focus) : _screen.Q("launcher-levelselect"));
        }

        // ============================================================================================ data location

        /// <summary>The game's data is not located: type its install folder or disc image (nothing is copied).</summary>
        public void ShowDataLocation(string id, string notice = null)
        {
            var g = LauncherCatalog.Find(id);
            if (g == null) { ShowLauncher(); return; }
            OpenLauncherScreen(LauncherDataPage, id, () => ShowLauncher());
            var p = PanelBox(g, "Game data");
            // UI2: one short line (the remake reads the files where they are; nothing is copied).
            p.Add(Note("Where is your copy of the game installed?" + (g.IsPc ? "" : " A folder or a disc image.")));
            if (!string.IsNullOrEmpty(notice)) { var n = Note(notice, NoticeColor); n.name = "launcher-data-notice"; p.Add(n); }
            LauncherCatalog.SavedPaths(Settings?.Current).TryGetValue(g.Id, out var saved);
            var field = new TextField { name = "launcher-data-path", value = saved ?? "" };
            field.style.flexGrow = 1;
            field.style.marginLeft = 0; field.style.marginRight = 10;
            field.style.fontSize = 14;
            Body(field);
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = Hex(0x0b111c);
                input.style.color = Ink;
                Border(input, Line, 1, 3);
                Pad(input, 8, 10);
            }
            var hint = g.IsPc ? $@"e.g. C:\Games\{g.DefaultFolder}" : $@"e.g. D:\Images\{g.Id.ToUpperInvariant()}.iso (.cue/.bin) or a folder";
            p.Add(L(hint, 13, InkDim));
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginTop = 6, marginBottom = 8 } };
            row.Add(field);
            p.Add(row);
            var use = StyledButton("Use this data", () => UseDataLocation(g.Id, field.value), true);
            use.name = "launcher-data-use";
            var back = StyledButton("Back", Back);
            back.name = "launcher-back";
            p.Add(RowOf(use, back));
            if (!g.Playable) p.Add(Note("Not playable yet.", StWip, 13));
            FocusFirstIn(_screen, field);
        }

        /// <summary>"Use this data": saves a valid location (and uses it: HP1 PC at once) and opens the play mode.</summary>
        public void UseDataLocation(string id, string path)
        {
            var g = LauncherCatalog.Find(id);
            if (g == null) return;
            if (!LauncherCatalog.ValidLocation(g, path, out var why)) { ShowDataLocation(g.Id, why); return; }
            path = path.Trim().Trim('"');
            Settings?.Set(s =>
            {
                var d = LauncherCatalog.SavedPaths(s);
                d[g.Id] = path;
                s.GameDataPaths = LauncherCatalog.FormatPaths(d);
            });
            if (g.Id == "hp1pc") GameContentSource.ConfiguredHp1Root = path;
            if (g.Id == "hp2pc") GameContentSource.ConfiguredHp2Root = path;
            if (g.Id == "hp3pc") GameContentSource.ConfiguredHp3Root = path;
            LauncherCatalog.NoData = false;
            if (LauncherCatalog.DataFound(g, Settings?.Current)) ShowGameModes(g.Id);
            else ShowDataLocation(g.Id, $"'{path}' was saved but could not be used.");
        }

        // ============================================================================================ quit

        void ShowQuitConfirm()
        {
            OpenLauncherScreen(LauncherQuitPage, null, () => ShowLauncher());
            var p = PanelBox(null);
            var h = L("QUIT", 20, Gold, _cinzel, true);
            h.style.letterSpacing = 3.5f;
            h.style.marginBottom = 12;
            p.Add(h);
            p.Add(Note("Close the remake?"));
            var q = StyledButton("Quit", () => Quit?.Invoke(), true);
            q.name = "launcher-quit-confirm";
            var back = StyledButton("Back", Back);
            back.name = "launcher-back";
            p.Add(RowOf(q, back));
            FocusFirstIn(_screen, back);
        }

        /// <summary>Automation (-launcher): grid | bottom (the grid scrolled to the last row) | pick:&lt;id&gt; | modes:&lt;id&gt; |
        /// start:&lt;id&gt;[:players] | levels:&lt;id&gt;[:players] | data:&lt;id&gt; | quit | settings.</summary>
        public void ShowLauncherScreen(string what)
        {
            what ??= "";
            int c = what.IndexOf(':');
            string verb = c >= 0 ? what.Substring(0, c) : what, arg = c >= 0 ? what.Substring(c + 1) : null;
            switch (verb.ToLowerInvariant())
            {
                case "pick": ShowLauncher(); PickGame(arg); break;
                case "modes": ShowGameModes(arg); break;
                case "online": ShowStart(arg ?? "hp1pc", 0); break;   // UI1: the game screen's Online co-op tab
                case "planned": ShowPlanned(arg); break;
                case "start":
                case "levels":
                {
                    string gid = arg ?? "hp1pc";
                    int n = 1, c2 = gid.IndexOf(':');
                    if (c2 >= 0) { int.TryParse(gid.Substring(c2 + 1), out n); gid = gid.Substring(0, c2); }
                    ShowStart(gid, Mathf.Max(1, n));
                    if (verb.Equals("levels", StringComparison.OrdinalIgnoreCase) && CurrentPage == LauncherStartPage)
                    {
                        LevelGame = gid;
                        ShowLevels(() => ShowStart(gid, Mathf.Max(1, n)), Mathf.Max(1, n), false, true);
                    }
                    break;
                }
                case "data": ShowDataLocation(arg); break;
                case "quit": ShowQuitConfirm(); break;
                case "settings": ShowLauncher(); ShowSettings(() => ShowLauncher()); break;
                case "bottom":
                    ShowLauncher();
                    _stageScroll.schedule.Execute(() => _stageScroll.scrollOffset = new Vector2(0, 100000)).StartingIn(200);
                    break;
                default: ShowLauncher(); break;
            }
        }

        // ============================================================================================ menu music

        /// <summary>U9: the PC game whose title music the launcher keeps playing since a game's screen was entered (null:
        /// none entered in this run: the last played game's, U1–U4).</summary>
        string _menuMusicGame;

        /// <summary>Tests: <see cref="_menuMusicGame"/>.</summary>
        public string LauncherMenuMusicGame => _menuMusicGame;

        /// <summary>
        /// Not the original (launcher, owner 2026-11-13; FB1119 U1–U4): while the launcher's stage is on screen it plays
        /// the front-end music of the last played game — HP1 PC: the book's Engine.JS_HP_Title_Screen_v2 (HP1 packages);
        /// Chamber of Secrets: hgame.FEBook's sm_dia_Ambient02_01.ogg; Prisoner of Azkaban: HPPageMainMenu's hud_music.ogg
        /// (the installs' Ogg Vorbis files). The PS1/PS2 versions of a title play their PC original's song; with no game
        /// played yet, the first game with data. At the original's music volume, only when the PC data is located.
        /// </summary>
        void UpdateLauncherMusic()
        {
            if (_stage == null) return;
            bool onStage = MenuVisible && _stage.style.display == DisplayStyle.Flex;
            string want = null, file = null;
            if (onStage)
            {
                // The data look-ups touch the file system: re-checked twice a second or when the last played game changes.
                var set = Settings?.Current;
                // U1 (owner addition): inside a game's launcher screens its own title music plays (PS1/PS2: the PC title's,
                // U3); U9: and it stays the launcher's music after leaving them (grid, settings) until another game's
                // screen is entered; before any, the last played game's (U1–U4).
                string inGame = _menuMusicGame;
                string key = (set?.LastPlayedGame ?? "") + "|" + (set?.GameDataPaths ?? "") + "|" + (GameContentSource.Shared != null) + "|" + inGame;
                if (key != _musicCheckKey || Time.unscaledTime >= _musicCheckAt)
                {
                    _musicCheckKey = key;
                    _musicCheckAt = Time.unscaledTime + 0.5f;
                    _musicWant = _musicFile = null;
                    var g = inGame != null ? LauncherCatalog.MusicGameFor(inGame) : LauncherCatalog.MusicGame(set);
                    if (g != null && LauncherCatalog.DataFound(g, set))
                    {
                        if (g.Id == "hp1pc") { if (GameContentSource.Shared != null) _musicWant = g.Id + ":" + g.MenuSong; }
                        else { _musicFile = LauncherCatalog.MusicFile(g, set); if (_musicFile != null) _musicWant = g.Id + ":" + g.MenuSong; }
                    }
                }
                want = _musicWant;
                file = _musicFile;
            }
            if (want == null)
            {
                if (_launcherMusic != null && (_launcherMusic.isPlaying || _launcherSong != null)) { _launcherMusic.Stop(); DropFileClip(); }
                _launcherSong = null; _pendingLauncherSong = null; _launcherFileLoad = null;
                return;
            }
            if (_launcherMusic == null)
            {
                _launcherMusic = gameObject.AddComponent<AudioSource>();
                _launcherMusic.loop = true;
                _launcherMusic.playOnAwake = false;
                _launcherMusic.spatialBlend = 0;
            }
            if (want != _launcherSong && want != _pendingLauncherSong) { _pendingLauncherSong = want; _launcherMusic.Stop(); DropFileClip(); _launcherFileLoad = null; }
            if (_pendingLauncherSong != null)
            {
                string song = _pendingLauncherSong.Substring(_pendingLauncherSong.IndexOf(':') + 1);
                if (file == null)
                {
                    var src = GameContentSource.Shared;
                    var task = src.Audio.DecodeAsync(song);
                    if (task.IsCompleted)
                    {
                        try
                        {
                            if (!task.IsFaulted && task.Result != null)
                            {
                                var a = src.Audio.Get(song);
                                _launcherMusic.clip = a.Clip;
                                _launcherMusic.Play();
                                Debug.Log($"[Launcher] menu music: {_pendingLauncherSong} (last played {Settings?.Current.LastPlayedGame ?? "none"})");
                            }
                        }
                        catch (Exception e) { Debug.LogWarning("[Launcher] music: " + e.Message); }
                        _launcherSong = _pendingLauncherSong;
                        _pendingLauncherSong = null;
                    }
                }
                else if (_launcherFileLoad != _pendingLauncherSong)
                {
                    _launcherFileLoad = _pendingLauncherSong;
                    StartCoroutine(LoadLauncherSong(_pendingLauncherSong, file));
                }
            }
            var cur = Settings?.Current;
            if (cur != null) _launcherMusic.volume = Mathf.Clamp01(MusicPlayer.OriginalMusicVolume / 255f) * cur.MasterVolume * cur.MusicVolume;
        }

        string _launcherFileLoad, _musicCheckKey, _musicWant, _musicFile;
        float _musicCheckAt;
        AudioClip _launcherFileClip;

        void DropFileClip()
        {
            if (_launcherFileClip == null) return;
            if (_launcherMusic != null && _launcherMusic.clip == _launcherFileClip) _launcherMusic.clip = null;
            Destroy(_launcherFileClip);
            _launcherFileClip = null;
        }

        /// <summary>An HP2/HP3 menu song: the install's Ogg Vorbis file, decoded by Unity (as Hp2StreamMusic).</summary>
        System.Collections.IEnumerator LoadLauncherSong(string key, string file)
        {
            using (var req = UnityEngine.Networking.UnityWebRequestMultimedia.GetAudioClip(new Uri(file).AbsoluteUri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                if (_pendingLauncherSong != key) yield break;   // another song was chosen meanwhile
                _pendingLauncherSong = null;
                _launcherSong = key;
                if (req.result != UnityEngine.Networking.UnityWebRequest.Result.Success) { Debug.LogWarning($"[Launcher] music {file}: {req.error}"); yield break; }
                var clip = UnityEngine.Networking.DownloadHandlerAudioClip.GetContent(req);
                clip.name = key;
                DropFileClip();
                _launcherFileClip = clip;
                if (_launcherMusic == null) yield break;
                _launcherMusic.clip = clip;
                _launcherMusic.Play();
                Debug.Log($"[Launcher] menu music: {key} ({clip.length:0.0} s; last played {Settings?.Current.LastPlayedGame ?? "none"})");
            }
        }

        // ============================================================================================ candle motes

        /// <summary>The prototype's slow candle motes rising over the sky (drawn, no image files).</summary>
        sealed class CandleMotes : VisualElement
        {
            struct Mote { public float x, y, r, v, a; }
            readonly Mote[] _m = new Mote[46];
            float _last;

            public CandleMotes()
            {
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute; style.left = 0; style.top = 0; style.right = 0; style.bottom = 0;
                var rnd = new System.Random(7);
                for (int i = 0; i < _m.Length; i++)
                    _m[i] = new Mote { x = (float)rnd.NextDouble(), y = (float)rnd.NextDouble(), r = (float)rnd.NextDouble() * 1.6f + 0.8f, v = (float)rnd.NextDouble() * 0.012f + 0.004f, a = (float)rnd.NextDouble() * 0.35f + 0.3f };
                generateVisualContent += Draw;
                schedule.Execute(Step).Every(33);
            }

            void Step()
            {
                float now = Time.realtimeSinceStartup, dt = _last > 0 ? Mathf.Min(0.1f, now - _last) : 0.033f;
                _last = now;
                for (int i = 0; i < _m.Length; i++)
                {
                    _m[i].y -= _m[i].v * dt;
                    if (_m[i].y < -0.02f) _m[i].y = 1.02f;
                }
                MarkDirtyRepaint();
            }

            void Draw(MeshGenerationContext ctx)
            {
                var r = contentRect;
                if (r.width <= 0) return;
                var p = ctx.painter2D;
                for (int i = 0; i < _m.Length; i++)
                {
                    var m = _m[i];
                    float x = m.x * r.width, y = m.y * r.height, s = m.r;
                    p.fillColor = new Color(244 / 255f, 194 / 255f, 106 / 255f, m.a * (0.75f + 0.25f * Mathf.Sin(Time.realtimeSinceStartup * 1.7f + i)));
                    p.BeginPath();
                    p.MoveTo(new Vector2(x, y - s)); p.LineTo(new Vector2(x + s, y)); p.LineTo(new Vector2(x, y + s)); p.LineTo(new Vector2(x - s, y));
                    p.ClosePath();
                    p.Fill();
                }
            }
        }
    }
}
