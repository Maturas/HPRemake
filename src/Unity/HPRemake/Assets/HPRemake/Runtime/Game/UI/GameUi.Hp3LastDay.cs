using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// H3.25 (hp3content17): the end of HP3's story on screen.
    /// • The last day's achievements page — HGame.HPPageAchievements (work/hp3/src/HGame/HPPageAchievements.uc), opened by
    ///   MenuObject_FinalDay (the simulation side: Ported/HGame/LastDay.cs). Laid out at the original fractions: the
    ///   background HP3_Menu.A_Placeholder.BackgroundTest; lblTitle (0, 0, 1, 0.16667: HPMenu achievemntsmenu_1); the checks
    ///   imgCheck0..6 (left 0.05, tops 0.193333 / 0.246667 / 0.3 / 0.42 / 0.473333 / 0.526667 / 0.633333, 0.08 × 0.10667:
    ///   A_Misc.Check_On when done, Check_No else); the lines lblTxt0..7 (left 0.14, tops 0.2267 / 0.28 / 0.3333 / 0.4533 /
    ///   0.5067 / 0.56 / 0.6667 / 0.72, 0.8 × 0.06: achievemntsmenu_2..9); the score scrolls (Achievements_OnDraw: A_Misc.Scroll
    ///   at (624, 136 / 168 / 200 / 272 / 304 / 336 / 400 / 432) of 800 × 600, 128 × 32, with "n/of" centred at x 688 —
    ///   DrawMenuText) and their hint masks (btnScroll0..7Mask: achievemntsmenu_13/13/13/15/16/14/17/18); the bars imgBar0/1
    ///   (0.34, 0.39333 / 0.61333, 0.32 × 0.02667); the hint line lblHint (0.15, 0.9, 0.7, 0.1: achievemntsmenu_10, the hovered
    ///   control's hint); ButtonBack (0.125 × 0.16667: achievemntsmenu_11). Back (or Esc, Achievements_OnKeyEvent) →
    ///   UnPause, Hp3Simulation.CloseAchievements (every item 0..6 done or bLastDayCheat → 10530EndLastDayYes, else
    ///   10531EndLastDayNO). The game pauses under the page (SetPause(true); offline only, as the HP3 menu). Only the host /
    ///   offline game shows it (player 1's page; a guest sees the host's choice through the scenes).
    /// • The final credits — HGame.HPPageCredits after HPAction_RunFinalCredits: the roll is HP.Game.HP3's CreditsRoll (the
    ///   page's timer and lines, advanced here on real time) drawn by Hp3HudRenderer over the HUD; its end (or Esc) →
    ///   ExitCredits: Hp3Simulation.EndFinalCredits, then the front end.
    /// **Not the original (labelled):** text and images are UI Toolkit elements (the GUILabel/GUIButton styles of the page's
    /// default subobjects are not read: the text is drawn in HPHud.GetMenuTextColor (102, 51, 0); ButtonBack is drawn at
    /// (0, 0.8333) — HPPageMainMenu's place for its ButtonBack, cButtonBack's own WinLeft/WinTop are not decoded — with the
    /// A_Menu.A_Back_Off/On graphics (**uncertain**); the bars' image is A_Misc.Bar (**uncertain**); Quit stays hidden as in
    /// the script. The credits' "ReplaceMenu HGame.HPPageFrontEnd" returns to the launcher (the remake's front end).
    /// </summary>
    public sealed partial class GameUi
    {
        VisualElement _hp3Ach;
        bool _hp3AchPausedRunner;
        HP.Game.HP3.HGame.CreditsRoll _hp3Credits;
        /// <summary>The achievements page is shown (tests).</summary>
        public bool Hp3AchievementsPageOpen => _hp3Ach != null && _hp3Ach.parent != null;
        /// <summary>The final credits roll runs (tests).</summary>
        public HP.Game.HP3.HGame.CreditsRoll Hp3Credits => _hp3Credits;
        /// <summary>Tests: the credits advance by this many seconds per frame instead of the real frame time (0: real time).</summary>
        public float Hp3CreditsFixedStep;

        static readonly Color MenuText = new Color(102 / 255f, 51 / 255f, 0f, 1f);

        void UpdateHp3LastDay()
        {
            var sim = Session?.Hp3Sim;
            bool host = sim != null && Session.Role != NetRole.Client;
            var list = host ? sim.AchievementsPage : null;
            if (list == null) { if (_hp3Ach != null) CloseHp3Achievements(); }
            else if (!Hp3AchievementsPageOpen) OpenHp3Achievements(sim, list);
            UpdateHp3Credits(sim, host);
        }

        void OpenHp3Achievements(HPRemake.Simulation.Hp3Simulation sim, (int count, int of, bool done)[] list)
        {
            OpenPage("", Hp3AchievementsBack);
            _page.style.display = DisplayStyle.None;
            CurrentPage = "HP3 achievements";
            var root = new VisualElement { name = "hp3-achievements" };
            Frac(root, 0, 0, 1, 1);
            var bg = Hp3MenuTexture("HP3_Menu.A_Placeholder.BackgroundTest");
            if (bg != null) { root.style.backgroundImage = new StyleBackground(bg); root.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; }
            else root.style.backgroundColor = new Color(0.85f, 0.78f, 0.6f, 1f);

            Label Lbl(string text, float l, float t, float w, float h, int size, string name, TextAnchor align)
            {
                var x = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
                Frac(x, l, t, w, h);
                x.style.fontSize = size; x.style.color = MenuText; x.style.unityTextAlign = align; x.style.whiteSpace = WhiteSpace.Normal;
                root.Add(x);
                return x;
            }
            VisualElement Img(string tex, float l, float t, float w, float h, string name, ScaleMode mode = ScaleMode.ScaleToFit)
            {
                var e = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Frac(e, l, t, w, h);
                var tx = Hp3MenuTexture(tex);
                if (tx != null) { e.style.backgroundImage = new StyleBackground(tx); e.style.unityBackgroundScaleMode = mode; }
                root.Add(e);
                return e;
            }

            Head(Lbl(Hp3Text("achievemntsmenu_1"), 0, 0, 1, 0.16667f, 34, "hp3-ach-title", TextAnchor.MiddleCenter));
            float[] checkTop = { 0.193333f, 0.246667f, 0.3f, 0.42f, 0.473333f, 0.526667f, 0.633333f };
            for (int i = 0; i < 7; i++)
                Img(list[i].done ? "HP3_Menu.A_Misc.Check_On" : "HP3_Menu.A_Misc.Check_No", 0.05f, checkTop[i], 0.08f, 0.10667f, $"hp3-ach-check{i}");
            float[] txtTop = { 0.2267f, 0.28f, 0.3333f, 0.4533f, 0.5067f, 0.56f, 0.6667f, 0.72f };
            for (int i = 0; i < 8; i++)
                Lbl(Hp3Text("achievemntsmenu_" + (2 + i)), 0.14f, txtTop[i], 0.8f, 0.06f, 20, $"hp3-ach-txt{i}", TextAnchor.MiddleLeft);
            Img("HP3_Menu.A_Misc.Bar", 0.34f, 0.39333335f, 0.32f, 0.02666667f, "hp3-ach-bar0", ScaleMode.StretchToFill);
            Img("HP3_Menu.A_Misc.Bar", 0.34f, 0.6133333f, 0.32f, 0.0266667f, "hp3-ach-bar1", ScaleMode.StretchToFill);

            string defaultHint = Hp3Text("achievemntsmenu_10");
            var hint = Lbl(defaultHint, 0.15f, 0.9f, 0.7f, 0.1f, 16, "hp3-ach-hint", TextAnchor.MiddleCenter);
            void Hint(VisualElement e, string key)
            {
                string h = Hp3Text(key);
                e.RegisterCallback<PointerEnterEvent>(_ => hint.text = h);
                e.RegisterCallback<FocusInEvent>(_ => hint.text = h);
                e.RegisterCallback<PointerLeaveEvent>(_ => hint.text = defaultHint);
            }
            float[] scrollY = { 136, 168, 200, 272, 304, 336, 400, 432 };
            string[] maskHint = { "achievemntsmenu_13", "achievemntsmenu_13", "achievemntsmenu_13", "achievemntsmenu_15", "achievemntsmenu_16", "achievemntsmenu_14", "achievemntsmenu_17", "achievemntsmenu_18" };
            for (int row = 0; row < 8; row++)
            {
                var scroll = Img("HP3_Menu.A_Misc.Scroll", 624f / 800f, scrollY[row] / 600f, 128f / 800f, 32f / 600f, $"hp3-ach-scroll{row}", ScaleMode.StretchToFill);
                scroll.pickingMode = PickingMode.Position;
                // DrawMenuText: centred on (688, ScrollY + 15) — the scroll's centre within a pixel.
                var score = new Label($"{list[row].count}/{list[row].of}") { name = $"hp3-ach-score{row}", pickingMode = PickingMode.Ignore };
                score.style.position = Position.Absolute; score.style.left = 0; score.style.right = 0; score.style.top = 0; score.style.bottom = 0;
                score.style.fontSize = 18; score.style.color = MenuText; score.style.unityTextAlign = TextAnchor.MiddleCenter;
                scroll.Add(score);
                Hint(scroll, maskHint[row]);
            }

            var back = new Button(Hp3AchievementsBack) { name = "hp3-ach-back", focusable = true, text = "" };
            Frac(back, 0f, 0.8333f, 0.125f, 0.16666667f);
            var off = Hp3MenuTexture("HP3_Menu.A_Menu.A_Back_Off");
            var on = Hp3MenuTexture("HP3_Menu.A_Menu.A_Back_On");
            back.style.backgroundColor = Color.clear;
            back.style.borderLeftWidth = back.style.borderRightWidth = back.style.borderTopWidth = back.style.borderBottomWidth = 0;
            if (off != null) { back.style.backgroundImage = new StyleBackground(off); back.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit; }
            else { back.text = Hp3Text("MainMenu_13"); back.style.color = MenuText; }
            if (on != null)
            {
                back.RegisterCallback<PointerEnterEvent>(_ => back.style.backgroundImage = new StyleBackground(on));
                back.RegisterCallback<FocusInEvent>(_ => back.style.backgroundImage = new StyleBackground(on));
                back.RegisterCallback<PointerLeaveEvent>(_ => { if (off != null && back.focusController?.focusedElement != back) back.style.backgroundImage = new StyleBackground(off); });
                back.RegisterCallback<FocusOutEvent>(_ => { if (off != null) back.style.backgroundImage = new StyleBackground(off); });
            }
            Hint(back, "achievemntsmenu_11");
            root.Add(back);
            _hp3Ach = root;
            _menu.Add(root);
            // HPPageAchievements.InitComponent: SetPause(true) (offline; online the others keep playing).
            if (Session.Role == NetRole.Offline && Session.Runner != null && !Session.Runner.Paused) { Session.Runner.Paused = true; _hp3AchPausedRunner = true; }
            back.schedule.Execute(() => back.Focus());
            back.Focus();
            Debug.Log("[HP3] achievements page: " + string.Join(" ", Array.ConvertAll(list, a => $"{a.count}/{a.of}{(a.done ? "+" : "")}")));
        }

        /// <summary>HPPageAchievements.InternalOnClick(ButtonBack): UnPause, the MenuObject's exit event by the list (the
        /// simulation decides, Hp3Game.CloseAchievements), CloseMenu.</summary>
        public void Hp3AchievementsBack()
        {
            var sim = Session?.Hp3Sim;
            if (_hp3AchPausedRunner && Session?.Runner != null) Session.Runner.Paused = false;
            _hp3AchPausedRunner = false;
            bool ok = sim != null && sim.CloseAchievements();
            Debug.Log("[HP3] achievements page: Back " + ok);
            CloseHp3Achievements();
        }

        void CloseHp3Achievements()
        {
            if (_hp3Ach != null) { _hp3Ach.RemoveFromHierarchy(); _hp3Ach = null; }
            if (_hp3AchPausedRunner && Session?.Runner != null) Session.Runner.Paused = false;
            _hp3AchPausedRunner = false;
            if (_page != null) _page.style.display = DisplayStyle.Flex;
            if (CurrentPage == "HP3 achievements") CloseMenu();
        }

        void UpdateHp3Credits(HPRemake.Simulation.Hp3Simulation sim, bool host)
        {
            bool open = sim != null && sim.FinalCreditsOpen;
            if (!open)
            {
                if (_hp3Credits != null) { _hp3Credits = null; Hp3HudRenderer.Credits = null; }
                return;
            }
            if (_hp3Credits == null)
            {
                string root = HPRemake.Content.GameContentSource.FindHp3Root();
                _hp3Credits = root != null ? HP.Game.HP3.HGame.CreditsRoll.Load(System.IO.Path.Combine(root, "System")) : null;
                _hp3Credits ??= new HP.Game.HP3.HGame.CreditsRoll(Array.Empty<string>());
                Hp3HudRenderer.Credits = _hp3Credits;
                Debug.Log($"[HP3] final credits: {_hp3Credits.FileString.Count} lines");
            }
            float dt = Hp3CreditsFixedStep > 0f ? Hp3CreditsFixedStep : Time.unscaledDeltaTime;
            if (_hp3Credits.Advance(dt) && host) EndHp3Credits();
        }

        /// <summary>HPPageCredits.ExitCredits (the roll's end, or Esc: Credits_OnKeyEvent): the game side, then the front
        /// end (the launcher; not the original's HPPageFrontEnd, labelled in the class remarks).</summary>
        public bool EndHp3Credits()
        {
            var sim = Session?.Hp3Sim;
            if (sim == null || !sim.FinalCreditsOpen) return false;
            _hp3Credits?.ExitCredits();
            sim.EndFinalCredits();
            Debug.Log("[HP3] final credits: ExitCredits → front end");
            _hp3Credits = null;
            Hp3HudRenderer.Credits = null;
            LeaveSession?.Invoke();
            return true;
        }
    }
}
