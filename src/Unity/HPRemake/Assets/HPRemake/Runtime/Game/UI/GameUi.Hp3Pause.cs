using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// H3.11 round 4 (hp3next): HP3's in-game menu on Esc — HGame.Tab_Stats (the status tab of HPPageMainMenu, the page
    /// KWHeroController.strGameMenu opens; work/hp3/src/HGame/Tab_Stats.uc, HPPageMainMenu.uc) laid out at the original
    /// fractions of the screen: the background (HP3_Menu.A_Placeholder.BackgroundTest), the title lblTitle (0, 0, 1, 1/6:
    /// HPMenu mainmenu_2), the current objective lblInfo (0.18, 0.2133, 0.64, 0.2133: HPMenu &lt;harry.PlayerObjectiveDialogTag&gt;,
    /// empty without one), the hint line lblHint (0.125, 5/6, 0.75, 1/6: mainmenu_22, the hovered control's hint), Back
    /// (0, 5/6, 0.125, 1/6: MainMenu_13 "Return to Game" — ExitMenu: unpause) and Quit (0.875, 5/6, 0.125, 1/6:
    /// MainMenu_12 → HPPageQuit's "Are you sure you want to quit?" YES / NO at its rectangle (0.18, 0.2867, 0.64, 0.4267)
    /// with the buttons at (0.34, 0.5533 / 0.62, 0.32, 0.0533)). The game pauses while it is open (UnPause on exit).
    /// **Not the original (labelled):** the buttons are text buttons (the GUIGFXButton graphics of the page's default
    /// subobjects are not read); the other tabs (map, portraits, mini games, commerce, shields, cards, options), the
    /// heroes' health bars, secrets and stars of Tab_Stats and the menu sounds/music are not drawn; Exit Game returns to the
    /// launcher (the remake's quit, L9) instead of closing the program.
    /// </summary>
    public sealed partial class GameUi
    {
        VisualElement _hp3Pause;
        bool _hp3PausedRunner;
        /// <summary>The objective text the HP3 menu shows (tests).</summary>
        public string Hp3PauseObjective { get; private set; }
        public bool Hp3PauseOpen => _hp3Pause != null && _hp3Pause.parent != null;

        string Hp3Text(string key)
        {
            var w = Session?.Hp3Sim?.World;
            string s = w != null ? w.Localize("All", key, "HPMenu") : null;
            return string.IsNullOrEmpty(s) || s.StartsWith("<?", StringComparison.Ordinal) ? key : s;
        }

        static Texture2D Hp3MenuTexture(string name)
        {
            try { return HPRemake.Content.GameContentSource.SharedHp3?.Textures.Get(name, null)?.Texture; }
            catch (Exception e) { Debug.LogWarning($"[Hp3Menu] {name}: {e.Message}"); return null; }
        }

        static void Frac(VisualElement e, float l, float t, float w, float h)
        {
            e.style.position = Position.Absolute;
            e.style.left = Length.Percent(l * 100f); e.style.top = Length.Percent(t * 100f);
            e.style.width = Length.Percent(w * 100f); e.style.height = Length.Percent(h * 100f);
        }

        /// <summary>Opens HP3's in-game menu (false when no HP3 game runs here: the remake's pause page opens instead).</summary>
        public bool ShowHp3Pause()
        {
            if (Session == null || Session.Options == null || !Session.Options.IsHp3 || Session.Hp3Sim == null) return false;
            if (Session.Hp3Sim.FinalCreditsOpen) return EndHp3Credits();   // H3.25: Esc on the final credits (Credits_OnKeyEvent)
            CloseHp3Pause(false);
            OpenPage("", CloseMenu);
            _page.style.display = DisplayStyle.None;
            _back = CloseMenu;
            CurrentPage = "HP3 menu";
            var root = new VisualElement { name = "hp3-pause" };
            Frac(root, 0, 0, 1, 1);
            var bg = Hp3MenuTexture("HP3_Menu.A_Placeholder.BackgroundTest");
            if (bg != null) { root.style.backgroundImage = new StyleBackground(bg); root.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; }
            else root.style.backgroundColor = new Color(0.05f, 0.04f, 0.03f, 0.95f);

            Label Lbl(string text, float l, float t, float w, float h, int size, string name)
            {
                var x = new Label(text) { name = name, pickingMode = PickingMode.Ignore };
                Frac(x, l, t, w, h);
                x.style.fontSize = size; x.style.color = Ink; x.style.unityTextAlign = TextAnchor.MiddleCenter; x.style.whiteSpace = WhiteSpace.Normal;
                root.Add(x);
                return x;
            }

            const float Sixth = 0.16666667f;
            Head(Lbl(Hp3Text("mainmenu_2"), 0, 0, 1, Sixth, 34, "hp3-title"));
            // Tab_Stats.InitInfo: the objective of the inventory carrier (harry), localized from HPMenu.
            string tag = (Session.Hp3Sim.World.Level?.InventoryCarrierPawn as HP.Game.HP3.HGame.harry)?.PlayerObjectiveDialogTag;
            Hp3PauseObjective = string.IsNullOrEmpty(tag) ? "" : Hp3Text(tag);
            var info = Lbl(Hp3PauseObjective, 0.18f, 0.2133333f, 0.64f, 0.2133333f, 22, "hp3-objective");
            string defaultHint = Hp3Text("mainmenu_22");
            var hint = Lbl(defaultHint, 0.125f, 1f - Sixth, 1f - 0.125f * 2f, Sixth, 18, "hp3-hint");
            info.pickingMode = PickingMode.Position;
            info.RegisterCallback<PointerEnterEvent>(_ => hint.text = Hp3Text("mainmenu_16"));
            info.RegisterCallback<PointerLeaveEvent>(_ => hint.text = defaultHint);

            Button Btn(string text, string hintKey, float l, float t, float w, float h, Action click, string name)
            {
                var b = new Button(click) { text = text, name = name, focusable = true };
                Frac(b, l, t, w, h);
                b.style.fontSize = 16; b.style.whiteSpace = WhiteSpace.Normal; b.style.backgroundColor = BtnBg; b.style.color = Ink;
                Border(b, Line, 1, 3);
                Highlight(b, Line);
                string bh = hintKey != null ? Hp3Text(hintKey) : null;
                if (bh != null)
                {
                    b.RegisterCallback<PointerEnterEvent>(_ => hint.text = bh);
                    b.RegisterCallback<FocusInEvent>(_ => hint.text = bh);
                    b.RegisterCallback<PointerLeaveEvent>(_ => hint.text = defaultHint);
                }
                root.Add(b);
                return b;
            }

            var back = Btn(Hp3Text("MainMenu_13"), "MainMenu_13", 0f, 1f - Sixth, 0.125f, Sixth, CloseMenu, "hp3-back");
            Btn(Hp3Text("MainMenu_12"), "MainMenu_12", 0.875f, 1f - Sixth, 0.125f, Sixth, () => ShowHp3Quit(root), "hp3-quit");
            _hp3Pause = root;
            _menu.Add(root);
            // HPPageMainMenu: the game pauses under the menu (offline; online the others keep playing).
            if (Session.Role == NetRole.Offline && Session.Runner != null && !Session.Runner.Paused) { Session.Runner.Paused = true; _hp3PausedRunner = true; }
            back.schedule.Execute(() => back.Focus());
            back.Focus();
            return true;
        }

        /// <summary>HPPageQuit over the menu: "Are you sure you want to quit?" YES (to the launcher) / NO.</summary>
        void ShowHp3Quit(VisualElement root)
        {
            var box = new VisualElement { name = "hp3-quit-box" };
            Frac(box, 0.18f, 0.286667f, 0.64f, 0.42667f);
            var pop = Hp3MenuTexture("HP3_Menu.A_Misc.PopUpHalf");
            if (pop != null) { box.style.backgroundImage = new StyleBackground(pop); box.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; }
            else box.style.backgroundColor = new Color(0.1f, 0.08f, 0.06f, 0.97f);
            root.Add(box);
            // lblMsg: 150/800 from the left, 500/800 wide, five 32/600 lines, on the page (not bound to the box).
            var msg = new Label(Hp3Text("ingamepopups_1")) { name = "hp3-quit-msg", pickingMode = PickingMode.Ignore };
            Frac(msg, 150f / 800f, 0.286667f, 500f / 800f, 32f / 600f * 5f);
            msg.style.fontSize = 20; msg.style.color = Ink; msg.style.unityTextAlign = TextAnchor.MiddleCenter; msg.style.whiteSpace = WhiteSpace.Normal;
            root.Add(msg);
            Button YesNo(string key, float top, Action click, string name)
            {
                var b = new Button(click) { text = Hp3Text(key), name = name, focusable = true };
                Frac(b, 0.34f, top, 0.32f, 0.05333f);
                b.style.fontSize = 16; b.style.backgroundColor = BtnBg; b.style.color = Ink;
                Border(b, Line, 1, 3);
                Highlight(b, Line);
                root.Add(b);
                return b;
            }
            VisualElement yes = null, no = null;
            void Remove() { box.RemoveFromHierarchy(); msg.RemoveFromHierarchy(); yes?.RemoveFromHierarchy(); no?.RemoveFromHierarchy(); _back = CloseMenu; }
            yes = YesNo("ingamepopups_2", 0.55333f, () => { CloseMenu(); LeaveSession?.Invoke(); }, "hp3-quit-yes");
            no = YesNo("ingamepopups_3", 0.62f, Remove, "hp3-quit-no");
            _back = Remove;
            no.schedule.Execute(() => no.Focus());
            no.Focus();
        }

        /// <summary>Closes the HP3 menu (CloseMenu calls it); the game resumes when the menu paused it.</summary>
        void CloseHp3Pause(bool resume = true)
        {
            if (_hp3Pause != null) { _hp3Pause.RemoveFromHierarchy(); _hp3Pause = null; }
            if (_page != null) _page.style.display = DisplayStyle.Flex;
            if (resume && _hp3PausedRunner && Session?.Runner != null) Session.Runner.Paused = false;
            if (resume) _hp3PausedRunner = false;
        }
    }
}
