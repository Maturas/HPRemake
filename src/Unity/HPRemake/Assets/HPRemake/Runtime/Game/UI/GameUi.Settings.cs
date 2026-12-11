using System;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    // U2 (owner 2026-11-19, docs/milestones/U2.md): the settings pages. A global "Remake" section (display, graphics,
    // audio and subtitles, look, players, host rules) and one section per game (HP1/HP2/HP3 PC, HP1/HP2 PS1) for the
    // options only that game has, each with its own controls page (keyboard and mouse, gamepad; per local co-op player;
    // conflicts; reset; apply to all games). The launcher's Settings opens the global section, a game's start screen and
    // every in-game shortcut (pause, the HP1 book's and HP2's options icons) open that game's section.
    // Not the original: the games' own option pages are replaced (FB1119 L68).
    public sealed partial class GameUi
    {
        public const string SettingsPage = "Settings";
        public static string GameSettingsPage(string id) => $"Settings — {GameSettings.GameTitle(id)}";
        public static string ControlsPage(string id) => $"Controls — {GameSettings.GameTitle(id)}";

        /// <summary>The game the open settings/controls page belongs to (null: the global section).</summary>
        public string SettingsGame { get; private set; }
        /// <summary>The local co-op player (0-based) whose bindings the controls page shows.</summary>
        public int ControlsPlayer { get; private set; }
        /// <summary>The conflicts the controls page shows (tests).</summary>
        public List<ControlLayout.Conflict> ControlConflicts { get; private set; } = new List<ControlLayout.Conflict>();

        static string PsxGameId(HPRemake.Psx.PsxScene scene) =>
            scene != null && scene.Game == global::Psx.Formats.Strat.PsxGame.HP2 ? "hp2ps1" : "hp1ps1";

        /// <summary>The launcher's "Game settings" (the game's settings tab); <paramref name="back"/>: the screen it returns to.</summary>
        Button GameSettingsButton(string id, Action back)
        {
            var b = StyledButton("Game settings", () => ShowGameSettings(id, back));
            b.name = "launcher-game-settings";
            return b;
        }

        static string ShortGameName(string id) => id switch
        {
            "hp1pc" => "HP1 PC", "hp2pc" => "HP2 PC", "hp3pc" => "HP3 PC", "hp1ps1" => "HP1 PS1", "hp2ps1" => "HP2 PS1", _ => id,
        };

        /// <summary>
        /// UI1 (owner 2026-12-02: too many submenus): the settings are one page with tabs — All games, one per game, and
        /// Cheats in a running level. A tab replaces the page's content; Back always returns to where the settings were
        /// opened (the launcher, a game's screen, the pause page, the book), however many tabs were visited. It was a
        /// chain of pages (global → game → "Remake settings" → game …) whose Back walked every step again.
        /// <paramref name="selected"/>: null = All games, a game id, or "cheats".
        /// </summary>
        void SettingsTabs(string selected, Action back)
        {
            var bar = new VisualElement { name = "settings-tabs", style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap, marginBottom = 10 } };
            void Tab(string name, string text, bool on, Action open)
            {
                var b = new Button(open) { name = name, text = text, focusable = true };
                b.style.fontSize = 14;
                b.style.height = 30;
                b.style.marginLeft = 0; b.style.marginRight = 6; b.style.marginBottom = 4;
                b.style.paddingLeft = 10; b.style.paddingRight = 10;
                b.style.backgroundColor = on ? BtnPrimary : BtnBg;
                b.style.color = on ? GoldHi : Ink;
                Border(b, on ? Gold : Line, 1, 3);
                Highlight(b, on ? Gold : Line);
                bar.Add(b);
            }
            Tab("settings-global", "All games", selected == null, () => ShowSettings(back));
            foreach (var id in GameSettings.GameIds)
            {
                var gid = id;
                Tab("settings-game-" + gid, ShortGameName(gid), selected == gid, () => ShowGameSettings(gid, back));
            }
            if (Session != null && Session.CanCheat) Tab("settings-cheats", "Cheats", selected == "cheats", () => ShowCheats(back, true));
            _page.Add(bar);
        }

        /// <summary>Focus the selected tab's first row (not the tab bar) when the page opens.</summary>
        void FocusFirstRow()
        {
            var first = _page.Query<VisualElement>().Where(e => e.focusable && e.canGrabFocus && e != _page && !(e is ScrollView) && e.parent?.name != "settings-tabs").First();
            if (first == null) { FocusFirst(); return; }
            first.schedule.Execute(() => first.Focus());
            first.Focus();
        }

        /// <summary>The global "Remake" section (the All games tab): every item a switch, applied live (SettingsService.Set).</summary>
        public void ShowSettings(Action back)
        {
            OpenPage(SettingsPage, back);
            SettingsGame = null;
            var svc = Settings;
            if (svc == null) { _page.Add(new Label("Settings service missing")); return; }
            GameSettings S() => svc.Current;
            void Set(Action<GameSettings> e) { svc.Set(e); foreach (var r in Rows.Values) r.Refresh(); }
            SettingsTabs(null, back);
            Text("These apply to every game. Each game's own options and its controls are on its tab.", new Color(0.7f, 0.75f, 0.9f), 13).name = "settings-global-note";

            Row("Preset", () => S().MatchingPreset()?.ToString() ?? "Custom",
                d => Set(s => s.ApplyPreset(Cycle.Enum(S().MatchingPreset() ?? (d > 0 ? SettingsPreset.Enhanced : SettingsPreset.Original), d))),
                "Original: every modern option off. Enhanced: Hor+, anisotropic, SMAA, bloom, SSAO.");

            Header("Display");
            var res = Resolutions();
            Row("Resolution", () => S().ResolutionWidth > 0 ? $"{S().ResolutionWidth} × {S().ResolutionHeight}" : "Current",
                d =>
                {
                    int i = res.IndexOf(new Vector2Int(S().ResolutionWidth, S().ResolutionHeight));
                    var v = res[Cycle.Index(Mathf.Max(0, i), d, res.Count)];
                    Set(s => { s.ResolutionWidth = v.x; s.ResolutionHeight = v.y; });
                });
            Row("Window mode", () => S().WindowMode switch { WindowMode.BorderlessWindow => "Borderless window", WindowMode.ExclusiveFullscreen => "Exclusive fullscreen", _ => "Windowed" },
                d => Set(s => s.WindowMode = Cycle.Enum(s.WindowMode, d)));
            Row("VSync", () => OnOff(S().VSync), d => Set(s => s.VSync = !s.VSync));
            Row("Frame limit", () => S().FrameLimit > 0 ? $"{S().FrameLimit} fps" : "Uncapped",
                d => Set(s => s.FrameLimit = Limits[Cycle.Index(Mathf.Max(0, Array.IndexOf(Limits, s.FrameLimit)), d, Limits.Length)]));
            Row("Render scale", () => Pct(S().RenderScale), d => Set(s => s.RenderScale = Cycle.Step(s.RenderScale, d, Scales)));
            Row("Field of view (4:3 horizontal)", () => $"{S().FieldOfView:0}°", d => Set(s => s.FieldOfView = Cycle.Step(s.FieldOfView, d, Fovs)));
            Row("Aspect handling", () => S().Aspect == AspectMode.HorPlus ? "Hor+ (wider sees more)" : "Original (Vert−)", d => Set(s => s.Aspect = Cycle.Enum(s.Aspect, d)));

            Header("Graphics");
            Row("Texture filtering", () => S().TextureFiltering.ToString(), d => Set(s => s.TextureFiltering = Cycle.Enum(s.TextureFiltering, d)));
            Row("Masked textures", () => S().MaskedTextures == MaskingRule.PerPolygon ? "See-through (software)" : "Opaque (D3D)",
                d => Set(s => s.MaskedTextures = Cycle.Enum(s.MaskedTextures, d)), "Rebuilds the level presentation; the simulation is not affected.");
            // K15 (owner 2026-11-13): no Lighting row any more — Faithful lighting only (F3; GameSettings.Sanitize).
            Row("Anti-aliasing", () => S().AntiAliasing.ToString(), d => Set(s => s.AntiAliasing = Cycle.Enum(s.AntiAliasing, d)));
            Row("Bloom", () => OnOff(S().Bloom), d => Set(s => s.Bloom = !s.Bloom));
            Row("SSAO", () => OnOff(S().Ssao), d => Set(s => s.Ssao = !s.Ssao));

            Header("Audio and subtitles");
            Row("Master volume", () => Pct(S().MasterVolume), d => Set(s => s.MasterVolume = Cycle.Step(s.MasterVolume, d, Volumes)));
            Row("Music volume", () => Pct(S().MusicVolume), d => Set(s => s.MusicVolume = Cycle.Step(s.MusicVolume, d, Volumes)));
            Row("Effects volume", () => Pct(S().EffectsVolume), d => Set(s => s.EffectsVolume = Cycle.Step(s.EffectsVolume, d, Volumes)));
            Row("Voice volume", () => Pct(S().VoiceVolume), d => Set(s => s.VoiceVolume = Cycle.Step(s.VoiceVolume, d, Volumes)));
            Row("Subtitles", () => OnOff(S().Subtitles), d => Set(s => s.Subtitles = !s.Subtitles));
            // Not the original (modern option, owner 2026-11-13): modern subtitles.
            Row("Modern subtitles", () => S().ModernSubtitles ? "On (not the original)" : "Off (original)",
                d => Set(s => s.ModernSubtitles = !s.ModernSubtitles),
                "Not the original: no black cut-scene bars; the spoken line is drawn at the bottom of the full picture in a modern outlined font (same text and timing). Each split-screen view shows its own player's lines.").name = "settings-modern-subtitles";
            // Not the original (owner feedback L16): speaker names in the modern subtitles.
            Row("Speaker names", () => S().SubtitleSpeakers ? "On (not the original)" : "Off",
                d => Set(s => s.SubtitleSpeakers = !s.SubtitleSpeakers),
                "Not the original: with modern subtitles, the line starts with who says it, when the line's name in the game data tells (the games store no speaker; some lines stay unnamed).").name = "settings-subtitle-speakers";
            Text("Language: English only (owner decision H2.md; dialogue timing always uses the English data).", new Color(0.7f, 0.75f, 0.9f), 13).name = "settings-language";

            // Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §4). Each game's modern
            // controls and camera are in its own section (U2); the look options apply to all.
            Header("Look (modern controls, every game)");
            Row("Mouse look sensitivity", () => $"{S().MouseLookSensitivity:0.##}×",
                d => Set(s => s.MouseLookSensitivity = Cycle.Step(s.MouseLookSensitivity, d, LookSensitivities))).name = "settings-modern-sensitivity";
            Row("Invert look", () => OnOff(S().InvertLook), d => Set(s => s.InvertLook = !s.InvertLook)).name = "settings-modern-invert";

            Header("Players");
            Row("Two-player split", () => S().SplitLayout == SplitLayout.Vertical ? "Vertical (side by side)" : "Horizontal (top / bottom)",
                d => Set(s => s.SplitLayout = Cycle.Enum(s.SplitLayout, d)));
            Row("Three-player split", () => S().SplitLayout3 switch
                {
                    SplitLayout3.Vertical => "Vertical (three side by side)",
                    SplitLayout3.Horizontal => "Horizontal (three rows)",
                    SplitLayout3.Grid => "Four frames, one empty (2 x 2)",
                    _ => "One big (player 1 on top), two small",
                },
                d => Set(s => s.SplitLayout3 = Cycle.Enum(s.SplitLayout3, d)), "Not the original (co-op): how three local players share the screen.");
            Row("Game speed", () => $"{S().GameSpeed:0.##}×", d => Set(s => s.GameSpeed = Cycle.Step(s.GameSpeed, d, Speeds)),
                "Not the original (QoL). Online, the host's value drives everyone.");
            Row("Skip cut scenes", () => S().CutSceneSkip ? "On (not the original)" : "Off",
                d => Set(s => s.CutSceneSkip = !s.CutSceneSkip),
                "Not the original: in cut scenes, Space or the left mouse button (A / RT) skips the line; hold 3 s to skip the whole cut scene. Online, the host decides.");
            Row("Lesson attempts", () => S().LessonOneAttempt ? "One (not the original)" : "Original rounds",
                d => Set(s => s.LessonOneAttempt = !s.LessonOneAttempt),
                "Not the original (owner's option): one: the first passed spell drawing ends the lesson. Online, the host's setting rules.");
            // Not the original (co-op, owner 2026-11-13): host-ruled. On an online client the row shows the host's value
            // read-only (the client's own stored value is not used while connected).
            bool onlineClient = Session != null && Session.Role == NetRole.Client;
            Row("Online prediction (host)",
                () => (onlineClient ? Session.HostPredictionOn : S().OnlinePrediction) ? "On (experimental, not the original)" : "Off",
                d => { if (!onlineClient) Set(s => s.OnlinePrediction = !s.OnlinePrediction); },
                onlineClient ? "Set by the host (read-only here)."
                             : "Not the original: online guests predict their own players instead of waiting a round trip. Experimental; the host's setting rules the whole session.");

            // UI1: the developer switches of the launcher's game screens moved here (they sat between New game and Back).
            Header("Developer (reference comparisons)");
            Row("Original main menu (developer)", () => OnOff(S().OriginalMainMenu), d => Set(s => s.OriginalMainMenu = !s.OriginalMainMenu),
                "The games' own main-menu flow (the HP1 book from its splash, HP2's main page) instead of the launcher's start screen.").name = "launcher-originalmenu";
            Row("Show intro logos", () => OnOff(S().ShowIntroLogos), d => Set(s => s.ShowIntroLogos = !s.ShowIntroLogos),
                "The game's intro logos the first time its start screen opens (HP1: the EA and legal splash screens). Off by default.").name = "launcher-introlores";
            MenuButton("Back", Back).name = "settings-back";
            FocusFirstRow();
        }

        /// <summary>One game's own section: its options, its controls page and a way to the global section.</summary>
        public void ShowGameSettings(string id, Action back)
        {
            if (Array.IndexOf(GameSettings.GameIds, id) < 0) { ShowSettings(back); return; }
            OpenPage(GameSettingsPage(id), back);
            SettingsGame = id;
            var svc = Settings;
            if (svc == null) { _page.Add(new Label("Settings service missing")); return; }
            GameSettings S() => svc.Current;
            void Set(Action<GameSettings> e) { svc.Set(e); foreach (var r in Rows.Values) r.Refresh(); }
            SettingsTabs(id, back);
            Text($"Only {GameSettings.GameTitle(id)}. Display, audio, subtitles and the other shared options are on the All games tab.", new Color(0.7f, 0.75f, 0.9f), 13).name = "settings-game-note";

            if (GameSettings.IsPs1Game(id))
            {
                Header("Rendering");
                Row("Render mode", () => S().Ps1(id).RenderMode == HPRemake.Psx.PsxRenderMode.Faithful ? "Faithful (PS1 resolution)" : "Modern (not the original)",
                    d => Set(s => s.Ps1(id).RenderMode = Cycle.Enum(s.Ps1(id).RenderMode, d)),
                    "Faithful: the PS1's low-resolution picture, its texels and dither. Modern (not the original): native resolution and the full window. F2 in the game switches it too.").name = "settings-ps1-render";
            }
            else
            {
                // Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §4). Per game since U2.
                Header("Controls and camera");
                Row("Modern controls", () => S().Pc(id).ModernControls ? "On (not the original)" : "Off (original)",
                    d => Set(s => s.Pc(id).ModernControls = !s.Pc(id).ModernControls),
                    "Not the original: WSAD strafe, the mouse turns and looks, cast while moving; aiming uses an over-the-shoulder camera with a crosshair. Pad: left stick moves, right stick looks, hold RT to aim, release to cast. Each machine sets it for its own players.").name = "settings-modern-controls";
                // U16 (owner feedback FB1119 round 3): the "Movement camera" row is gone: walking always uses the original
                // camera; only aiming (modern controls) goes over the shoulder.
                Row("Shoulder camera distance", () => $"{S().Pc(id).ShoulderDistance:0}",
                    d => Set(s => s.Pc(id).ShoulderDistance = Cycle.Step(s.Pc(id).ShoulderDistance, d, ShoulderDistances)),
                    "With modern controls: how far behind Harry's shoulder the aiming camera sits (Unreal units; it uses 0.65 of this, at least 50).").name = "settings-modern-distance";
                if (id == "hp1pc")
                {
                    Header("Experimental (not the original)");
                    // Not the original (experimental, owner 2026-11-13; docs/specs/hp2-models-in-hp1.md).
                    Row("HP2 character models", () => S().Hp1Pc.Hp2CharacterModels ? "On (not the original)" : "Off (original)",
                        d => Set(s => s.Hp1Pc.Hp2CharacterModels = !s.Hp1Pc.Hp2CharacterModels),
                        "Not the original, experimental: Harry is drawn with his Chamber of Secrets model and animations, and his mouth moves with his voice (derived from the sound). Needs the HP2 install.").name = "settings-hp2-models";
                    // Not the original (experimental, owner 2026-11-19; docs/specs/hp2-models-in-hp1.md §11).
                    Row("HP2 spell voice lines", () => S().Hp1Pc.Hp2SpellVoices ? "On (not the original)" : "Off (original)",
                        d => Set(s => s.Hp1Pc.Hp2SpellVoices = !s.Hp1Pc.Hp2SpellVoices),
                        "Not the original, experimental: Harry says Flipendo, Alohomora and Lumos with his calmer Chamber of Secrets lines; Incendio and Wingardium Leviosa (no Chamber of Secrets line) and the whispered sneaking lines stay as they were. Needs the HP2 install.").name = "settings-hp2-spell-voices";
                }
                if (id == "hp2pc")
                {
                    Header("Music (not the original)");
                    // Not the original (owner feedback FB1119 L74, 2026-11-19).
                    Row("Basilisk: final music throughout", () => S().Hp2Pc.BasiliskFinalMusic ? "On (not the original)" : "Off (original)",
                        d => Set(s => s.Hp2Pc.BasiliskFinalMusic = !s.Hp2Pc.BasiliskFinalMusic),
                        "Not the original: the Basilisk fight plays its final stage's music from the start (the original plays another fight track in the first stage).").name = "settings-hp2-basilisk-music";
                }
            }
            if (id == "hp1pc")
            {
                Header("Developer (reference comparisons)");
                // UI1: moved from the launcher's HP1 start screen.
                Row("Book debug mode (developer)", () => OnOff(S().BookDebugMode), d => Set(x => x.BookDebugMode = !x.BookDebugMode),
                    "The original's debug mode in the HP1 book: level select and credits on the main page, story-book page skipping.").name = "launcher-bookdebug";
            }
            Header("Controls");
            MenuButton($"Keys and gamepad for {GameSettings.GameTitle(id)}…", () => ShowControls(id, () => ShowGameSettings(id, back))).name = "settings-controls";
            MenuButton("Back", Back).name = "settings-back";
            FocusFirstRow();
        }

        /// <summary>Kept for callers of the old single bindings page: the running game's controls (HP1 outside a game).</summary>
        public void ShowBindings(Action back) => ShowControls(Session != null ? Session.SettingsGameId : "hp1pc", back);

        /// <summary>
        /// A game's controls page: every binding of both schemes for one local player (PS1: player 1 only), conflicts,
        /// reset to the defaults, apply to all games. Submit on a row starts an interactive rebind (Esc cancels).
        /// </summary>
        public void ShowControls(string id, Action back, int player = -1)
        {
            if (Array.IndexOf(GameSettings.GameIds, id) < 0) id = "hp1pc";
            bool ps1 = GameSettings.IsPs1Game(id);
            ControlsPlayer = ps1 ? 0 : Mathf.Clamp(player, 0, ControlSet.MaxPlayers - 1);
            OpenPage(ControlsPage(id), back);
            SettingsGame = id;
            int pl = ControlsPlayer;
            ControlSet Set0() => Settings?.Current.ControlsOf(id) ?? new ControlSet();
            if (_bindingMaster == null || _bindingMaster.GameId != id) { _bindingMaster?.Dispose(); _bindingMaster = new ControlLayout(id); }
            _bindingMaster.Load(Set0().For(pl));
            void Again() => ShowControls(id, back, pl);

            Text(ps1 ? "The PS1 pad: each button of the original pad on the keyboard and on a gamepad (single player). Not the original: the PS1 had no remapping."
                     : "Keyboard and mouse is player 1; gamepads are players 2 and 3 in local co-op (player 1 may use a gamepad too). Not the original: the games' own key pages are replaced.",
                 new Color(0.7f, 0.75f, 0.9f), 13);
            if (!ps1)
            {
                Row("Player", () => $"Player {pl + 1}", d => ShowControls(id, back, Cycle.Index(pl, d, ControlSet.MaxPlayers)),
                    "Local co-op: each player can have own bindings (players 2 and 3 use player 1's unless switched below).").name = "controls-player";
                if (pl > 0)
                    Row("Bindings", () => Set0().Own(pl) ? "Own" : "Same as player 1",
                        d => { Settings?.Set(s => s.ControlsOf(id).SetOwn(pl, !s.ControlsOf(id).Own(pl))); Again(); },
                        "Own: this player's bindings differ from player 1's (they start as a copy). Changing a binding below makes them own.").name = "controls-own";
            }

            ControlConflicts = _bindingMaster.AllConflicts();
            var warn = Text(ControlConflicts.Count == 0 ? "No conflicts."
                                                       : "Conflicts (two actions on one key or button): " + string.Join("; ", ControlConflicts.Select(c => $"{c.Scheme}: {c}")),
                            ControlConflicts.Count == 0 ? new Color(0.75f, 0.95f, 0.7f) : NoticeColor, 13);
            warn.name = "controls-conflicts";

            foreach (var scheme in _bindingMaster.Schemes)
            {
                Header(scheme == GameplayControls.KeyboardMouseScheme ? "Keyboard & mouse" : "Gamepad");
                foreach (var slot in _bindingMaster.Slots(scheme))
                {
                    var sl = slot;
                    OptionRow row = null;
                    row = Row($"{scheme}: {sl.Label} #{sl.Index}", () =>
                    {
                        string shown = sl.Action.GetBindingDisplayString(sl.Index);
                        if (string.IsNullOrEmpty(shown)) shown = "(none)";
                        var partners = ControlLayout.PartnersOf(sl, ControlConflicts);
                        return partners.Count == 0 ? shown : $"{shown}  ⚠ also {string.Join(", ", partners)}";
                    }, d => StartRebind(id, pl, sl.Action, sl.Index, scheme, back));
                    row.name = $"controls-{scheme}-{sl.Action.name}-{sl.Index}";
                }
            }
            MenuButton(pl == 0 ? "Reset to defaults" : $"Reset player {pl + 1} to defaults", () => { Settings?.Set(s => s.ControlsOf(id).Reset(pl)); Again(); }).name = "controls-reset";
            string others = string.Join(", ", GameSettings.GameIds.Where(g => g != id && GameSettings.IsPs1Game(g) == ps1).Select(GameSettings.GameTitle));
            MenuButton($"Apply these controls to all games ({others})", () => { Settings?.Set(s => s.ApplyControlsToAll(id)); Again(); }).name = "controls-apply-all";
            MenuButton("Back", Back);
            FocusFirst();
        }

        void StartRebind(string id, int player, InputAction action, int index, string scheme, Action back)
        {
            if (_rebind != null) return;
            var module = FindFirstObjectByType<InputSystemUIInputModule>();
            if (module != null) module.enabled = false; // the press being bound must not also navigate the menu
            var op = action.PerformInteractiveRebinding(index)
                .WithCancelingThrough("<Keyboard>/escape")
                .WithControlsExcluding("<Mouse>/position")
                .WithControlsExcluding("<Mouse>/delta")
                .OnMatchWaitForAnother(0.1f);
            op = scheme == GameplayControls.GamepadScheme ? op.WithControlsHavingToMatchPath("<Gamepad>") : op.WithControlsExcluding("<Gamepad>");
            _rebind = op.OnComplete(o => FinishRebind(id, player, module, true, back)).OnCancel(o => FinishRebind(id, player, module, false, back)).Start();
        }

        /// <summary>Stores a binding as an interactive rebind would (tests; also the end of a rebind).</summary>
        public void SaveBinding(string id, int player, InputAction action, int index, string path)
        {
            action.ApplyBindingOverride(index, path);
            string json = _bindingMaster.Save();
            Settings?.Set(s => s.ControlsOf(id).Set(player, json));
        }

        /// <summary>The controls page's action map (tests rebind through it).</summary>
        public ControlLayout ControlsLayout => _bindingMaster;

        void FinishRebind(string id, int player, InputSystemUIInputModule module, bool done, Action back)
        {
            _rebind?.Dispose();
            _rebind = null;
            if (done) { string json = _bindingMaster.Save(); Settings?.Set(s => s.ControlsOf(id).Set(player, json)); }
            if (module != null) StartCoroutine(EnableNextFrame(module));
            ShowControls(id, back, player); // conflicts and the "own" row change with the binding
        }
    }
}
