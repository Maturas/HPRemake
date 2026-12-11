using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// **Not the original (U1, owner 2026-11-19: the launcher replaces the legacy main menus of HP1 PC, HP2 PC, HP3 PC,
    /// HP1 PS1 and HP2 PS1; docs/analysis/legacy-menus.md §7):** the launcher's per-game start screen — Continue, New
    /// game, Load game (the game's save slots with the original's replace question), level replay (HP3 bookmarks, PS1 map
    /// select), Select level, the main-menu-only extras — under the game's own logo beside its box cover (U7/U14: no title art), with its
    /// title music. The developer toggle "Original main menu" brings back the games' own main-menu flow.
    /// </summary>
    public sealed partial class GameUi
    {
        public const string LauncherSlotsPage = "Launcher — slots";
        public const string LauncherConfirmPage = "Launcher — question";

        /// <summary>The launcher's per-game data and starts (GameApp's <see cref="LauncherGames"/>).</summary>
        public LauncherGames FrontEnd;
        /// <summary>GameApp: the original main-menu flow is on (developer toggle or automation of the original front end).</summary>
        public Func<bool> OriginalMenuFlow;
        bool LauncherReplacesMenus => FrontEnd != null && !(OriginalMenuFlow?.Invoke() ?? false);

        public enum SlotMode { New, Load, Replay, Online }

        /// <summary>The slot page's mode (tests).</summary>
        public SlotMode LauncherSlotMode { get; private set; }

        /// <summary>The per-game part of <see cref="ShowStart"/> when the launcher replaces the main menu.</summary>
        void BuildGameStart(LauncherCatalog.Game g, VisualElement p, int players)
        {
            string id = g.Id;
            var fe = FrontEnd;
            var row = new VisualElement { name = "launcher-start-play", style = { flexDirection = FlexDirection.Row, marginBottom = 10 } };
            if (LauncherGames.HasSlots(id))
            {
                var slots = fe.Slots(id);
                int latest = fe.LatestSlot(id);
                var last = latest >= 0 ? slots[latest] : null;
                // UI2 (owner 2026-12-10: no over-explaining labels): Continue names the save (slot and level); the points,
                // beans and date line stays on the slot page.
                ChoiceTile(row, "launcher-continue", "Continue", last != null ? last.Title : "No saved game yet.",
                           () => { if (!fe.LoadSlot(id, latest, players)) ShowStart(id, players); }, last != null);
                // U14 (owner feedback FB1119 round 3): no explanatory lines where the title says it all.
                ChoiceTile(row, "launcher-newgame", "New game", null, () => ShowLauncherSlots(id, players, SlotMode.New));
                ChoiceTile(row, "launcher-load", "Load game", null, () => ShowLauncherSlots(id, players, SlotMode.Load),
                           slots.Any(s => s.Used)).style.marginRight = 0;
                p.Add(row);
                row = new VisualElement { style = { flexDirection = FlexDirection.Row, marginBottom = 10 } };
                if (LauncherGames.HasReplay(id))
                    ChoiceTile(row, "launcher-replay", id == "hp3pc" ? "Replay a level" : "Map select", null,
                               () => ShowLauncherSlots(id, players, SlotMode.Replay), slots.Any(s => s.Used));
            }
            // Not the original (our level select; UI2: the "Not the original." line is gone from the screen, labelled here
            // and in docs/specs/front-end.md §4).
            var sel = ChoiceTile(row, "launcher-levelselect", "Select level", null,
                       () => { Settings?.Set(x => x.LastPlayedGame = id); LevelGame = id; ShowLevels(() => ShowStart(id, players), players, false, true); });
            // UI2: the HP2 PvP duel sits in the same row (its own row pushed Back under the fold at 720p).
            if (AddLocalPvpTile(id, row, players) == null) sel.style.marginRight = 0;
            p.Add(row);

            var extras = fe.Extras(id);
            if (extras.Count > 0)
            {
                var h = L("EXTRAS", 13, Gold, _cinzel, true);
                h.style.letterSpacing = 3f;
                h.style.marginTop = 2;
                h.style.marginBottom = 6;
                p.Add(h);
                var er = new VisualElement { name = "launcher-extras", style = { flexDirection = FlexDirection.Row, marginBottom = 8 } };
                Button lastTile = null;
                foreach (var e in extras)
                {
                    var ex = e;
                    lastTile = ChoiceTile(er, "launcher-extra-" + ex.Id, ex.Title, ex.Text, () => fe.RunExtra(id, ex.Id, players), ex.Enabled);
                }
                if (lastTile != null) lastTile.style.marginRight = 0;
                p.Add(er);
            }
            // U14 (owner feedback FB1119 round 3): the "launcher replaces the main menu" line is gone from the screen; the
            // deviation stays labelled here and in docs/specs/front-end.md §4 (the whole launcher is not the original).
        }

        /// <summary>
        /// Experimental PvP duel (H2.11, not the original; owner feedback 2026-11-19 (1)): HP2's Local co-op start screen
        /// offers the split-screen duel (the local arena picker, <see cref="ShowPvp"/>); single player does not, and online
        /// PvP is the lobby's PvP mode.
        /// </summary>
        /// <remarks>UI2: added to the given row (beside Select level); null when the game and mode have none.</remarks>
        Button AddLocalPvpTile(string id, VisualElement row, int players)
        {
            if (id != "hp2pc" || players < 2) return null;
            var b = ChoiceTile(row, "launcher-pvp", "PvP duel", "Experimental · Harry vs Ron",
                               () => { Settings?.Set(x => x.LastPlayedGame = id); ShowPvp(() => ShowStart(id, players)); });
            b.style.marginRight = 0;
            return b;
        }

        // UI1: the developer rows (original main menu, intro logos, HP1 book debug) moved to the settings (GameUi.Settings.cs).

        // ============================================================================================ slots

        /// <summary>The game's save slots: new game into one (the original's replace question for a used slot), load one, or
        /// (replay) pick the saved game whose levels to replay. Online: the HP1 host's new game / load before the lobby starts.</summary>
        public void ShowLauncherSlots(string id, int players, SlotMode mode)
        {
            var g = LauncherCatalog.Find(id);
            var fe = FrontEnd;
            if (g == null || fe == null) { ShowLauncher(); return; }
            Action back = mode == SlotMode.Online ? (Action)ShowLobby : () => ShowStart(id, players);
            OpenLauncherScreen(LauncherSlotsPage, id, back);
            LauncherSlotMode = mode;
            var p = PanelBox(g, (mode == SlotMode.Online ? "Online co-op" : players == 1 ? "Single player" : "Local co-op") + "  ›  " +
                                (mode == SlotMode.New ? "New game" : mode == SlotMode.Load ? "Load game" : mode == SlotMode.Replay ? (id == "hp3pc" ? "Replay" : "Map select") : "New game or load"));
            string head = mode switch
            {
                SlotMode.New => "NEW GAME · CHOOSE A SLOT", SlotMode.Load => "LOAD GAME",
                SlotMode.Replay => id == "hp3pc" ? "REPLAY · CHOOSE A SAVED GAME" : "MAP SELECT · CHOOSE A GAME SAVE",
                _ => "NEW GAME OR LOAD",
            };
            var hl = L(head, 15, StWip, _cinzel, true);
            hl.style.letterSpacing = 3f;
            hl.style.marginBottom = 12;
            p.Add(hl);
            Button first = null;
            foreach (var s in fe.Slots(id))
            {
                var slot = s;
                var b = new Button { name = "launcher-slot-" + slot.Index, focusable = true };
                b.style.flexDirection = FlexDirection.Row;
                b.style.alignItems = Align.Center;
                b.style.backgroundColor = BtnBg;
                Border(b, Line, 1, 4);
                Pad(b, 8, 12);
                b.style.marginLeft = 0; b.style.marginRight = 0; b.style.marginTop = 0; b.style.marginBottom = 8;
                Highlight(b, Line);
                var thumb = new VisualElement { pickingMode = PickingMode.Ignore, style = { width = 72, height = 54, marginRight = 14, backgroundColor = new Color(0, 0, 0, 0.35f), flexShrink = 0 } };
                if (slot.Thumbnail != null)
                {
                    var img = new Image { image = slot.Thumbnail, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore, style = { flexGrow = 1 } };
                    if (slot.ThumbnailTopFirst) img.style.scale = new Scale(new Vector2(1, -1));
                    thumb.Add(img);
                }
                b.Add(thumb);
                var txt = new VisualElement { pickingMode = PickingMode.Ignore, style = { flexGrow = 1, flexShrink = 1, alignItems = Align.FlexStart } };
                var t = L(slot.Used ? slot.Title : $"{slot.Title} · Empty", 15, slot.Used ? Ink : InkDim, _cinzel, true);
                t.style.marginBottom = 3;
                t.style.unityTextAlign = TextAnchor.UpperLeft;
                txt.Add(t);
                // UI2: an empty slot's title says "Empty" (no "Start a new game here." line).
                if (slot.Used && !string.IsNullOrEmpty(slot.Detail))
                {
                    var dl = L(slot.Detail, 13, InkDim);
                    dl.style.unityTextAlign = TextAnchor.UpperLeft;
                    txt.Add(dl);
                }
                b.Add(txt);
                bool enabled = mode == SlotMode.New || mode == SlotMode.Online || slot.Used;
                b.SetEnabled(enabled);
                b.clicked += () =>
                {
                    switch (mode)
                    {
                        case SlotMode.New:
                        case SlotMode.Online:
                            if (!slot.Used) fe.NewGame(id, slot.Index, players);
                            else if (mode == SlotMode.Online) ShowSlotChoice(id, players, slot, mode);
                            else ShowLauncherConfirm(id, fe.ReplaceQuestion(id), () => fe.NewGame(id, slot.Index, players), () => ShowLauncherSlots(id, players, mode));
                            break;
                        case SlotMode.Load:
                            if (!fe.LoadSlot(id, slot.Index, players)) ShowLauncherSlots(id, players, mode);
                            break;
                        case SlotMode.Replay:
                            ShowLauncherBookmarks(id, players, slot);
                            break;
                    }
                };
                p.Add(b);
                if (enabled && first == null) first = b;
            }
            var bk = StyledButton("Back", Back);
            bk.name = "launcher-back";
            p.Add(RowOf(bk));
            FocusFirstIn(_screen, (VisualElement)first ?? bk);
        }

        /// <summary>A used slot online (HP1 FESlotPage): Resume or Replace (with the replace question).</summary>
        void ShowSlotChoice(string id, int players, LauncherSlot slot, SlotMode mode)
        {
            var g = LauncherCatalog.Find(id);
            OpenLauncherScreen(LauncherConfirmPage, id, () => ShowLauncherSlots(id, players, mode));
            var p = PanelBox(g);
            p.Add(Note($"{slot.Title}. {slot.Detail}"));
            var resume = StyledButton("Resume", () => { if (!FrontEnd.LoadSlot(id, slot.Index, players)) ShowLauncherSlots(id, players, mode); }, true);
            resume.name = "launcher-slot-resume";
            var replace = StyledButton("Replace", () => ShowLauncherConfirm(id, FrontEnd.ReplaceQuestion(id), () => FrontEnd.NewGame(id, slot.Index, players), () => ShowLauncherSlots(id, players, mode)));
            replace.name = "launcher-slot-replace";
            var back = StyledButton("Back", Back);
            p.Add(RowOf(resume, replace, back));
            FocusFirstIn(_screen, resume);
        }

        /// <summary>The levels a saved game has reached (HP3 HPPageLoadLevel's bookmarks, PS1 map select).</summary>
        void ShowLauncherBookmarks(string id, int players, LauncherSlot slot)
        {
            var g = LauncherCatalog.Find(id);
            OpenLauncherScreen(LauncherSlotsPage, id, () => ShowLauncherSlots(id, players, SlotMode.Replay));
            LauncherSlotMode = SlotMode.Replay;
            var p = PanelBox(g, (id == "hp3pc" ? "Replay" : "Map select") + "  ›  " + slot.Title);
            Button first = null;   // UI2: the breadcrumb names the save (no "the levels this game has reached" line)
            int i = 0;
            foreach (var (map, name) in FrontEnd.Bookmarks(id, slot.Index))
            {
                string m = map;
                var b = StyledButton(name, () =>
                {
                    string q = FrontEnd.ReplayQuestion(id);
                    if (q == null) FrontEnd.Replay(id, slot.Index, m, players);
                    else ShowLauncherConfirm(id, q, () => FrontEnd.Replay(id, slot.Index, m, players), () => ShowLauncherBookmarks(id, players, slot));
                });
                b.name = "launcher-bookmark-" + i++;
                b.style.marginBottom = 6;
                p.Add(b);
                first ??= b;
            }
            var bk = StyledButton("Back", Back);
            bk.name = "launcher-back";
            p.Add(RowOf(bk));
            FocusFirstIn(_screen, (VisualElement)first ?? bk);
        }

        /// <summary>A yes/no question of the original (replace a slot, the PS1 continues warning) on the launcher.</summary>
        public void ShowLauncherConfirm(string id, string question, Action yes, Action no)
        {
            var g = LauncherCatalog.Find(id);
            OpenLauncherScreen(LauncherConfirmPage, id, no);
            var p = PanelBox(g);
            var q = Note(question, Ink, 16);
            q.name = "launcher-question";
            p.Add(q);
            var y = StyledButton("Yes", yes, true);
            y.name = "launcher-confirm-yes";
            var n = StyledButton("No", Back);
            n.name = "launcher-confirm-no";
            p.Add(RowOf(y, n));
            FocusFirstIn(_screen, n);
        }

        /// <summary>
        /// PS1 game over (GAMEOVER.IMG: Continue / Quit). **Not the original (labelled):** our page stands in for the
        /// GAMEOVER.IMG screen; Continue runs the game's own restore, Quit returns to the launcher.
        /// </summary>
        public void ShowPsxGameOver(Action cont, Action quit)
        {
            OpenPage("Game over", cont);
            Text("Not the original's GAMEOVER.IMG screen (labelled): Continue restarts from the last checkpoint, Quit returns to the launcher.", null, 13);
            MenuButton("Continue", cont).name = "psx-gameover-continue";
            MenuButton("Quit", () => { CloseMenu(); quit(); }).name = "psx-gameover-quit";
            FocusFirst();
        }

        // ============================================================================================ theming

        // U7 (owner feedback FB1119 round 3): the games' title art (HP1 MoonTitle, HP2 FEBack1, HP3 FEBG_11) is no longer
        // drawn behind their launcher screens: only the game's logo (and its box cover, U14) over the launcher's sky.

        /// <summary>
        /// Owner addition (U1): the game's big logo from its own data above its launcher panels — scaled with the window
        /// (about a quarter of its height, at most the panel's width), so it reads at 720p and fills ultrawide screens
        /// without overflowing. Null when the data has no logo.
        /// </summary>
        VisualElement GameLogo(LauncherCatalog.Game g)
        {
            if (FrontEnd == null || g == null) return null;
            var pieces = FrontEnd.Logo(g.Id);
            if (pieces.Count == 0) return null;
            var row = new VisualElement { name = "launcher-gamelogo", pickingMode = PickingMode.Ignore, style = { flexDirection = FlexDirection.Row, alignSelf = Align.Center, justifyContent = Justify.Center, marginBottom = 10, flexShrink = 0 } };
            float aw = pieces.Sum(t => (float)t.width), ah = pieces.Max(t => (float)t.height);
            var imgs = pieces.Select(t => new Image { image = t, scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore, style = { scale = new Scale(new Vector2(1, -1)), flexShrink = 0 } }).ToList();
            foreach (var im in imgs) row.Add(im);
            void Fit()
            {
                if (pieces.Any(t => t == null)) return;   // released by the content source meanwhile
                var r = _stage != null ? _stage.layout : default;
                float maxH = r.height > 0 ? Mathf.Clamp(r.height * 0.24f, 80f, 320f) : 160f;
                float maxW = Mathf.Min(r.width > 0 ? r.width - 48f : 800f, 900f);
                float s = Mathf.Min(maxH / ah, maxW / aw);
                row.style.height = ah * s;
                for (int i = 0; i < imgs.Count; i++) { imgs[i].style.width = pieces[i].width * s; imgs[i].style.height = pieces[i].height * s; }
            }
            Fit();
            EventCallback<GeometryChangedEvent> onStage = _ => Fit();
            _stage.RegisterCallback(onStage);
            row.RegisterCallback<DetachFromPanelEvent>(_ => _stage.UnregisterCallback(onStage));
            return row;
        }
    }
}
