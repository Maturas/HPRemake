using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// H3.26 (hp3content18): Buckbeak's track menu in HP3_COMC — HGame.HPPageHippoFlyMenu
    /// (work/hp3/src/HGame/HPPageHippoFlyMenu.uc), opened by HippoFlyGame's Menu state (the simulation side:
    /// Ported/HGame/HippoFlyMenu.cs). Laid out at the original pixel places of 800 × 600 (InitComponent): the background
    /// HP3_Menu.A_Placeholder.BackgroundTest; lblTitle (0, 0, 1, 0.16667: hipposelectscrn_1); the headings lblHeading0/1
    /// (Col − 100, 125, 200 × 32: hipposelectscrn_7 "High Score:", _8 "Last Score"; Col1 = 192, Col2 = 400); per row
    /// (Row = 148 / 212 / 276 / 340 / 404) the track button btnTrackN (24, Row, 64 × 64), the high and last score scrolls
    /// (HippoFlyMenu_OnDraw: A_Misc.Scroll when unlocked, Scroll_No else, at (Col − 64, Row + 20), 128 × 32, the score
    /// centred at (Col, Row + 35) — DrawMenuText), the card image imgCardN (504, Row − 4, 64 × 64: A_Misc.CardTiny_In when
    /// passed, CardTiny_No else); btnPlay (560, 216, 266.67 × 64: HippoSelectScrn_11) and btnQuit (560, 345:
    /// HippoSelectScrn_20); lblHint (0.125, 0.8333, 0.75, 0.16667: hipposelectscrn_12, the hovered control's hint). A track
    /// button selects it (locked ones are disabled), Play → Hp3Simulation.HippoMenuPlay (PlayTrack), QUIT → HPPageExit's
    /// question (hipposelectscrn_14 Yes / No) → Yes: HippoMenuQuit (the game's LevelExitEvent: back to the grounds). The game
    /// pauses under the page (SetPause(true); offline only). Only the host / offline game shows it (player 1's page).
    /// **Not the original (labelled):** text and images are UI Toolkit elements; the GUIGFXButton graphics of the track
    /// buttons and the flourishes (imgFlourish00..30) are subobjects of the page not decoded: the track buttons show their
    /// number in the menu ink (the focused one framed), the flourishes are not drawn (**uncertain**); btnExit (exit to the
    /// main menu, ExitState 2) is not offered (the launcher's own Esc menu leaves the game); the menu music is not played.
    /// </summary>
    public sealed partial class GameUi
    {
        VisualElement _hp3Hippo;
        bool _hp3HippoPausedRunner;
        /// <summary>The track menu is shown (tests).</summary>
        public bool Hp3HippoMenuOpen => _hp3Hippo != null && _hp3Hippo.parent != null;

        void UpdateHp3HippoMenu()
        {
            var sim = Session?.Hp3Sim;
            var rows = sim != null && Session.Role != NetRole.Client ? sim.HippoMenu : null;
            if (rows == null) { if (_hp3Hippo != null) CloseHp3HippoMenu(); return; }
            if (Hp3HippoMenuOpen) return;
            OpenHp3HippoMenu(sim, rows);
        }

        void OpenHp3HippoMenu(HPRemake.Simulation.Hp3Simulation sim, (int high, int last, bool passed, bool unlocked)[] rows)
        {
            OpenPage("", () => { });
            _page.style.display = DisplayStyle.None;
            CurrentPage = "HP3 hippogriff menu";
            var root = new VisualElement { name = "hp3-hippo" };
            Frac(root, 0, 0, 1, 1);
            var bg = Hp3MenuTexture("HP3_Menu.A_Placeholder.BackgroundTest");
            if (bg != null) { root.style.backgroundImage = new StyleBackground(bg); root.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; }
            else root.style.backgroundColor = new Color(0.85f, 0.78f, 0.6f, 1f);

            Label Lbl(VisualElement parent, string text, float l, float t, float w, float h, int size, string name, TextAnchor align = TextAnchor.MiddleCenter)
            {
                var x = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
                Frac(x, l, t, w, h);
                x.style.fontSize = size; x.style.color = MenuText; x.style.unityTextAlign = align; x.style.whiteSpace = WhiteSpace.Normal;
                parent.Add(x);
                return x;
            }
            VisualElement Img(string tex, float l, float t, float w, float h, string name, ScaleMode mode = ScaleMode.StretchToFill)
            {
                var e = new VisualElement { name = name, pickingMode = PickingMode.Position };
                Frac(e, l, t, w, h);
                var tx = Hp3MenuTexture(tex);
                if (tx != null) { e.style.backgroundImage = new StyleBackground(tx); e.style.unityBackgroundScaleMode = mode; }
                root.Add(e);
                return e;
            }

            Head(Lbl(root, Hp3Text("hipposelectscrn_1"), 0, 0, 1, 0.16667f, 34, "hp3-hippo-title"));
            float[] row = { 148, 212, 276, 340, 404 };
            float[] col = { 24, 192, 400, 504 };
            Lbl(root, Hp3Text("hipposelectscrn_7"), (col[1] - 100) / 800f, 125f / 600f, 200f / 800f, 32f / 600f, 18, "hp3-hippo-head0");
            Lbl(root, Hp3Text("hipposelectscrn_8"), (col[2] - 100) / 800f, 125f / 600f, 200f / 800f, 32f / 600f, 18, "hp3-hippo-head1");

            string defaultHint = Hp3Text("hipposelectscrn_12"), selectHint = Hp3Text("hipposelectscrn_21"), lockedHint = Hp3Text("hipposelectscrn_13");
            var hint = Lbl(root, defaultHint, 0.125f, 1f - 0.16666667f, 0.75f, 0.16666667f, 16, "hp3-hippo-hint");
            void Hint(VisualElement e, string h)
            {
                e.RegisterCallback<PointerEnterEvent>(_ => hint.text = h);
                e.RegisterCallback<FocusInEvent>(_ => hint.text = h);
                e.RegisterCallback<PointerLeaveEvent>(_ => hint.text = defaultHint);
            }

            var trackBtn = new Button[5];
            void Mark(int sel)
            {
                for (int i = 0; i < 5; i++) Border(trackBtn[i], i == sel ? MenuText : Color.clear, i == sel ? 3 : 0, 6);
            }
            for (int i = 0; i < 5; i++)
            {
                int track = i;
                bool open = rows[i].unlocked;
                var b = new Button(() => { if (sim.HippoMenuSelect(track)) Mark(track); }) { text = (i + 1).ToString(), name = $"hp3-hippo-track{i}", focusable = open };
                Frac(b, col[0] / 800f, row[i] / 600f, 64f / 800f, 64f / 600f);
                b.style.fontSize = 30; b.style.color = open ? MenuText : new Color(0.4f, 0.35f, 0.3f, 0.5f);
                b.style.backgroundColor = Color.clear;
                b.SetEnabled(open);
                Hint(b, open ? selectHint : lockedHint);
                root.Add(b);
                trackBtn[i] = b;
                for (int c = 0; c < 2; c++)
                {
                    var s = Img(open ? "HP3_Menu.A_Misc.Scroll" : "HP3_Menu.A_Misc.Scroll_No", (col[1 + c] - 64f) / 800f, (row[i] + 20f) / 600f, 128f / 800f, 32f / 600f, $"hp3-hippo-score{c}{i}");
                    int v = c == 0 ? rows[i].high : rows[i].last;
                    // ScoreText: the score when not 0; an unlocked track without a score shows "0" (UpdateTrackStats).
                    string txt = v != 0 ? v.ToString() : open && i > 0 ? "0" : "";
                    var t = new Label(txt) { name = $"hp3-hippo-scoretext{c}{i}", pickingMode = PickingMode.Ignore };
                    t.style.position = Position.Absolute; t.style.left = 0; t.style.right = 0; t.style.top = 0; t.style.bottom = 0;
                    t.style.fontSize = 18; t.style.color = MenuText; t.style.unityTextAlign = TextAnchor.MiddleCenter;
                    s.Add(t);
                    Hint(s, open ? selectHint : lockedHint);
                }
                var card = Img(rows[i].passed ? "HP3_Menu.A_Misc.CardTiny_In" : "HP3_Menu.A_Misc.CardTiny_No", col[3] / 800f, (row[i] - 4f) / 600f, 64f / 800f, 64f / 600f, $"hp3-hippo-card{i}", ScaleMode.ScaleToFit);
                Hint(card, open ? selectHint : lockedHint);
            }
            Mark(sim.HippoMenuSelection);

            Button Big(string key, float top, Action click, string name, string hintKey)
            {
                var b = new Button(click) { text = Hp3Text(key), name = name, focusable = true };
                Frac(b, 560f / 800f, top / 600f, 800f / 3f / 800f, 0.10667f);
                b.style.fontSize = 28; b.style.backgroundColor = BtnBg; b.style.color = Ink;
                Border(b, Line, 1, 3);
                Highlight(b, Line);
                Hint(b, Hp3Text(hintKey));
                root.Add(b);
                return b;
            }
            var play = Big("HippoSelectScrn_11", 216f, () => Hp3HippoPlay(), "hp3-hippo-play", "HippoSelectScrn_22");
            Big("HippoSelectScrn_20", 345f, () => Hp3HippoQuitAsk(root), "hp3-hippo-quit", "HippoSelectScrn_23");

            _hp3Hippo = root;
            _menu.Add(root);
            if (Session.Role == NetRole.Offline && Session.Runner != null && !Session.Runner.Paused) { Session.Runner.Paused = true; _hp3HippoPausedRunner = true; }
            play.schedule.Execute(() => play.Focus());
            play.Focus();
            Debug.Log("[HP3] hippogriff menu: " + string.Join(" ", Array.ConvertAll(rows, r => $"{r.high}/{r.last}{(r.passed ? "+" : "")}{(r.unlocked ? "" : "x")}")) + $" sel {sim.HippoMenuSelection}");
        }

        /// <summary>PageHippoFlyMenu_OnClick(btnPlay): PlayTrack(Selection), SetPause(false), CloseMenu.</summary>
        public bool Hp3HippoPlay()
        {
            var sim = Session?.Hp3Sim;
            if (_hp3HippoPausedRunner && Session?.Runner != null) Session.Runner.Paused = false;
            _hp3HippoPausedRunner = false;
            bool ok = sim != null && sim.HippoMenuPlay();
            Debug.Log("[HP3] hippogriff menu: Play " + ok);
            CloseHp3HippoMenu();
            return ok;
        }

        /// <summary>PageHippoFlyMenu_OnClick(btnTrackN), for tests.</summary>
        public bool Hp3HippoSelect(int track) => Session?.Hp3Sim != null && Session.Hp3Sim.HippoMenuSelect(track);

        /// <summary>btnQuit → HPPageExit (ExitState 1): "Are you sure you want to return to the Hogwarts grounds?" Yes / No.</summary>
        void Hp3HippoQuitAsk(VisualElement root)
        {
            var box = new VisualElement { name = "hp3-hippo-exit" };
            Frac(box, 0.18f, 0.3f, 0.64f, 0.4f);
            var pop = Hp3MenuTexture("HP3_Menu.A_Misc.Popup");
            if (pop != null) { box.style.backgroundImage = new StyleBackground(pop); box.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; }
            else box.style.backgroundColor = new Color(0.85f, 0.78f, 0.6f, 1f);
            var q = new Label(Hp3Text("hipposelectscrn_14")) { pickingMode = PickingMode.Ignore };
            Frac(q, 0.1f, 0.15f, 0.8f, 0.4f);
            q.style.fontSize = 20; q.style.color = MenuText; q.style.unityTextAlign = TextAnchor.MiddleCenter; q.style.whiteSpace = WhiteSpace.Normal;
            box.Add(q);
            Button B(string key, float left, Action click, string name)
            {
                var b = new Button(click) { text = Hp3Text(key), name = name, focusable = true };
                Frac(b, left, 0.65f, 0.3f, 0.18f);
                b.style.fontSize = 18; b.style.backgroundColor = BtnBg; b.style.color = Ink;
                Border(b, Line, 1, 3);
                Highlight(b, Line);
                box.Add(b);
                return b;
            }
            var no = B("hipposelectscrn_16", 0.55f, () => box.RemoveFromHierarchy(), "hp3-hippo-exit-no");
            B("hipposelectscrn_15", 0.15f, () => Hp3HippoQuit(), "hp3-hippo-exit-yes");
            root.Add(box);
            no.Focus();
        }

        /// <summary>HPPageExit Yes (ExitState 1): SetPause(false), the game's LevelExitEvent, CloseAll.</summary>
        public bool Hp3HippoQuit()
        {
            var sim = Session?.Hp3Sim;
            if (_hp3HippoPausedRunner && Session?.Runner != null) Session.Runner.Paused = false;
            _hp3HippoPausedRunner = false;
            bool ok = sim != null && sim.HippoMenuQuit();
            Debug.Log("[HP3] hippogriff menu: Quit " + ok);
            CloseHp3HippoMenu();
            return ok;
        }

        void CloseHp3HippoMenu()
        {
            if (_hp3Hippo != null) { _hp3Hippo.RemoveFromHierarchy(); _hp3Hippo = null; }
            if (_hp3HippoPausedRunner && Session?.Runner != null) Session.Runner.Paused = false;
            _hp3HippoPausedRunner = false;
            if (_page != null) _page.style.display = DisplayStyle.Flex;
            if (CurrentPage == "HP3 hippogriff menu") CloseMenu();
        }
    }
}
