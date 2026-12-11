using System;
using System.Collections.Generic;
using System.Linq;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// UI Toolkit layer of the game (M2): one HUD root per local player (positioned at its viewport), a status
    /// line, and the menus (main, pause, settings, controls/rebinding) — all keyboard/mouse and gamepad navigable
    /// through the EventSystem's InputSystemUIInputModule. Placeholder look; the original's menus (HPMenu) come later.
    /// </summary>
    public sealed partial class GameUi : MonoBehaviour
    {
        public GameSession Session;
        public SettingsService Settings => SettingsService.Instance;

        /// <summary>Main-menu actions (set by GameApp).</summary>
        public Action PlayLocal, Quit;
        /// <summary>Start a local session on the given map (main menu "Choose level").</summary>
        public Action<string> PlayMap;
        /// <summary>The map the Host button starts (last one picked on the level page).</summary>
        public string HostMap = "Lev_Tut1";
        public Action<ushort, string> Host;
        public Action<string, ushort> Join;
        public Action LeaveSession;
        /// <summary>The online lobby (GameApp's); the lobby pages read it and call it.</summary>
        public NetLobby Lobby;
        public const ushort DefaultPort = 7777;
        public const string LobbyPage = "Online co-op lobby (not part of the original game)";
        public const string LauncherPage = "Harry Potter remake — launcher";
        /// <summary>Launcher "Play": opens the HP1 book with this many local players (GameApp.PlayBook).</summary>
        public Action<int> PlayBook;
        /// <summary>Host opens the front end for a new game or a save. Guests follow once the game starts.</summary>
        public Action HostStart;
        /// <summary>The game's Esc: true when the game handled it (the HP1 book's report page), else the pause menu opens.</summary>
        public Func<bool> GameMenu;
        /// <summary>Launcher: local co-op player count (1–3).</summary>
        public int LocalCoopPlayers = 2;
        public const string JoinPage = "Join online co-op";
        public const string ConnectingPage = "Connecting…";

        public UIDocument Document { get; private set; }
        public VisualElement Root { get; private set; }
        public RenderTexture UiTexture { get; private set; }
        public bool MenuVisible => _menu != null && _menu.style.display == DisplayStyle.Flex;
        public string CurrentPage { get; private set; } = "";
        /// <summary>Rows of the current menu page by label (tests drive the settings menu through these).</summary>
        public readonly Dictionary<string, OptionRow> Rows = new Dictionary<string, OptionRow>();

        VisualElement _hud, _menu, _page;
        Label _status, _joinHint, _message, _notice;
        string _lastMessage;
        float _messageSince;
        /// <summary>Seconds a new session message stays on screen without the debug overlay.</summary>
        public float MessageSeconds = 4f;
        readonly Dictionary<LocalPlayer, (VisualElement root, Label title, Label info, CanvasView canvas, VisualElement flash)> _huds = new Dictionary<LocalPlayer, (VisualElement, Label, Label, CanvasView, VisualElement)>();
        /// <summary>The M2 developer overlay (status line, per-player readout, viewport borders). The game's own HUD
        /// (CanvasView) is drawn regardless. GameApp turns it off unless -debughud.</summary>
        public bool DebugOverlay = true;
        readonly Dictionary<LocalPlayer, Label> _spectate = new Dictionary<LocalPlayer, Label>();
        /// <summary>Not the original (modern option, owner 2026-11-13): each view's modern subtitle (GameSettings.ModernSubtitles).</summary>
        readonly Dictionary<LocalPlayer, Label> _subtitles = new Dictionary<LocalPlayer, Label>();
        static Font _subtitleFont;
        ControlLayout _bindingMaster;
        int _lastHudRenders = -1;
        InputActionRebindingExtensions.RebindingOperation _rebind;
        float _fps;

        public static GameUi Create(Transform parent, bool captureMode, int w, int h)
        {
            var go = new GameObject("Game UI");
            go.transform.SetParent(parent, false);
            var ui = go.AddComponent<GameUi>();
            ui.Setup(captureMode, w, h);
            return ui;
        }

        void Setup(bool captureMode, int w, int h)
        {
            if (FindFirstObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }
            var ps = UiPanels.Create();
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1600, 900);
            if (captureMode)
            {
                UiTexture = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "game UI" };
                ps.targetTexture = UiTexture;
                ps.clearColor = true;
                ps.colorClearValue = new Color(0, 0, 0, 0);
            }
            Document = gameObject.AddComponent<UIDocument>();
            Document.panelSettings = ps;
            Root = Document.rootVisualElement;
            Root.style.flexGrow = 1;

            _hud = new VisualElement { pickingMode = PickingMode.Ignore, style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0 } };
            Root.Add(_hud);
            _status = new Label { pickingMode = PickingMode.Ignore, style = { position = Position.Absolute, top = 4, left = 0, right = 0, unityTextAlign = TextAnchor.UpperCenter,
                                                                              color = new Color(1, 1, 1, 0.9f), fontSize = 13 } };
            Root.Add(_status);
            _joinHint = new Label { pickingMode = PickingMode.Ignore, style = { position = Position.Absolute, bottom = 6, left = 0, right = 0, unityTextAlign = TextAnchor.LowerCenter,
                                                                                color = new Color(1, 0.9f, 0.5f, 0.85f), fontSize = 13 } };
            Root.Add(_joinHint);
            _message = new Label { pickingMode = PickingMode.Ignore, style = { position = Position.Absolute, top = 24, left = 0, right = 0, unityTextAlign = TextAnchor.UpperCenter,
                                                                               color = new Color(1, 0.6f, 0.5f), fontSize = 15 } };
            Root.Add(_message);
            // Not the original (M4 AD4, temporary): the broom-level skip notice.
            _notice = new Label { name = "flow-notice", pickingMode = PickingMode.Ignore, style = { position = Position.Absolute, bottom = 40, left = 0, right = 0, unityTextAlign = TextAnchor.LowerCenter,
                                                                                                    color = new Color(1f, 0.92f, 0.6f), fontSize = 18, display = DisplayStyle.None } };
            Root.Add(_notice);

            _menu = new VisualElement { style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0, backgroundColor = new Color(0, 0, 0, 0.6f),
                                                  alignItems = Align.Center, justifyContent = Justify.Center, display = DisplayStyle.None } };
            // Not the original (launcher, owner 2026-11-13): our pages in the launcher's panel colours (navy, gold hairline).
            _page = new ScrollView(ScrollViewMode.Vertical) { style = { width = 760, maxHeight = Length.Percent(92), backgroundColor = new Color(15 / 255f, 22 / 255f, 38 / 255f, 0.96f),
                                                                         paddingLeft = 14, paddingRight = 14, paddingTop = 10, paddingBottom = 10 } };
            Border(_page, Line, 1, 4);
            ((ScrollView)_page).horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            StyleScroller(((ScrollView)_page).verticalScroller);   // UI1: the launcher's gold scrollbar, not Unity's grey one
            _menu.Add(_page);
            _menu.RegisterCallback<NavigationCancelEvent>(e => { BackFromInput(); e.StopPropagation(); });
            Root.Add(_menu);
            BuildStage();
        }

        /// <summary>Adds an element above the HUD and below the menus (the HP1 book: our settings can open over it).</summary>
        public void AddBelowMenu(VisualElement e) => Root.Insert(Root.IndexOf(_menu), e);

        void OnDestroy()
        {
            UnbindSession();
            _rebind?.Dispose();
            _bindingMaster?.Dispose();
            // L10: the panel lets go of its target before the texture is released.
            if (Document != null && Document.panelSettings != null && Document.panelSettings.targetTexture == UiTexture) Document.panelSettings.targetTexture = null;
            if (UiTexture != null) { if (RenderTexture.active == UiTexture) RenderTexture.active = null; UiTexture.Release(); Destroy(UiTexture); }
        }

        // ============================================================================================ HUD

        public void AttachSession(GameSession s)
        {
            UnbindSession();
            _pausePausedRunner = false;   // the pause page's runner belonged to the session before
            Session = s;
            if (s != null)
            {
                s.LayoutChanged += RebuildHuds;
                s.MenuRequested += OpenSessionMenu;
            }
            RebuildHuds();
        }

        void UnbindSession()
        {
            if (Session == null) return;
            Session.LayoutChanged -= RebuildHuds;
            Session.MenuRequested -= OpenSessionMenu;
        }

        void OpenSessionMenu()
        {
            // Not the original (owner feedback 2026-11-13, 1): the Esc/Start press that closed one of our pages must not
            // open the menu again in the same frame (the UI and the session read the same key in either order).
            if (MenuClosedThisFrame) return;
            if (GameMenu == null || !GameMenu()) ShowPause();
        }

        readonly List<VisualElement> _emptyCells = new List<VisualElement>();

        void RebuildHuds()
        {
            foreach (var h in _huds.Values) h.root.RemoveFromHierarchy();
            _huds.Clear();
            _spectate.Clear();
            _subtitles.Clear();
            _teleportPrompts.Clear();
            foreach (var e in _emptyCells) e.RemoveFromHierarchy();
            _emptyCells.Clear();
            if (Session == null || Session.Locals == null) return;
            // Not the original (co-op, owner 2026-11-13): screen areas no view covers (three players in the 2x2 grid) are black.
            // Not the original (co-op, owner 2026-11-13): views hidden for player 1's cut scene have no HUD (GameSession.SingleCutSceneView).
            int views = Session.Locals.Players.Count(p => p.View != null && p.View.Shown);
            foreach (var er in SplitscreenLayout.Empty(views, Settings != null ? Settings.Current.SplitLayout3 : SplitLayout3.OneBig))
            {
                var ur = SplitscreenLayout.ToUiPercent(er);
                var cell = new VisualElement { name = "split-empty", pickingMode = PickingMode.Ignore,
                    style = { position = Position.Absolute, left = Length.Percent(ur.x), top = Length.Percent(ur.y), width = Length.Percent(ur.width), height = Length.Percent(ur.height),
                              backgroundColor = Color.black } };
                _hud.Add(cell);
                _emptyCells.Add(cell);
            }
            foreach (var p in Session.Locals.Players)
            {
                if (p.View == null || !p.View.Shown) continue;
                var r = SplitscreenLayout.ToUiPercent(p.View.ViewportRect);
                var root = new VisualElement
                {
                    pickingMode = PickingMode.Ignore,
                    name = $"hud-p{p.LocalIndex + 1}",
                    style =
                    {
                        position = Position.Absolute, left = Length.Percent(r.x), top = Length.Percent(r.y), width = Length.Percent(r.width), height = Length.Percent(r.height),
                        borderLeftWidth = 1, borderRightWidth = 1, borderTopWidth = 1, borderBottomWidth = 1,
                        borderLeftColor = new Color(0, 0, 0, 0.8f), borderRightColor = new Color(0, 0, 0, 0.8f),
                        borderTopColor = new Color(0, 0, 0, 0.8f), borderBottomColor = new Color(0, 0, 0, 0.8f),
                        paddingLeft = 8, paddingTop = 24, // below the status line
                    },
                };
                // The view's screen flash/fade (PlayerPawn.FlashFog) under the HUD: UE1 applies it to the 3D scene only.
                var flash = new VisualElement { name = $"flash-p{p.LocalIndex + 1}", pickingMode = PickingMode.Ignore,
                                                style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0 } };
                root.Add(flash);
                var canvas = new CanvasView { name = $"canvas-p{p.LocalIndex + 1}", Content = Session.Level != null ? Session.Level.Source : null };
                root.Add(canvas);
                var c = p.Slot >= 0 && p.Slot < ActorPresenter.SlotColors.Length ? ActorPresenter.SlotColors[p.Slot] : Color.white;
                var title = new Label { pickingMode = PickingMode.Ignore, style = { color = c, fontSize = 16, unityFontStyleAndWeight = FontStyle.Bold } };
                var info = new Label { pickingMode = PickingMode.Ignore, style = { color = new Color(1, 1, 1, 0.85f), fontSize = 12 } };
                root.Add(title);
                root.Add(info);
                // Not the original (co-op, M4 AD1): a spectating view says so (the original has one viewport).
                var spect = new Label("Watching player 1") { name = $"spectate-p{p.LocalIndex + 1}", pickingMode = PickingMode.Ignore,
                    style = { position = Position.Absolute, right = 10, top = 8, color = new Color(1f, 0.95f, 0.75f, 0.9f), fontSize = 14,
                              backgroundColor = new Color(0, 0, 0, 0.45f), paddingLeft = 6, paddingRight = 6, paddingTop = 2, paddingBottom = 2,
                              display = DisplayStyle.None } };
                root.Add(spect);
                _spectate[p] = spect;
                var sub = ModernSubtitleLabel($"subtitle-p{p.LocalIndex + 1}");
                root.Add(sub);
                _subtitles[p] = sub;
                _hud.Add(root);
                _huds[p] = (root, title, info, canvas, flash);
            }
        }

        // Not the original (modern option, owner 2026-11-13): modern subtitles.
        /// <summary>
        /// **Not the original (modern option "Modern subtitles", owner 2026-11-13):** the subtitle of a view drawn over the
        /// full picture: bottom-centre, Cinzel (OFL, the launcher's title font; K1) in white with a dark outline and a soft
        /// shadow, sized to the view height, in a centred block of ≤ 42 characters per line and ≤ 65 % of the view width
        /// (K2), wrapped to at most about two lines (smaller type for long lines). The text and
        /// timing are the original's (HPBase.baseHud.curIconMessage, HudPresenter.SubtitleForView); a leading "Name:" (the
        /// only speaker the original's text gives) is tinted the original's subtitle blue (127/127/255).
        /// </summary>
        /// <summary>K2: characters per subtitle line (film practice ~42) and Cinzel's average advance per em (measured roughly; caps-heavy face).</summary>
        const float SubtitleCharsPerLine = 42f, SubtitleCharWidth = 0.62f;

        static Label ModernSubtitleLabel(string name)
        {
            // K1 (owner 2026-11-13): the launcher's Cinzel (OFL) instead of the plain Alegreya Sans.
            if (_subtitleFont == null) _subtitleFont = Resources.Load<Font>("HPRemake/LauncherFonts/Cinzel-VariableFont_wght");
            if (_subtitleFont == null) _subtitleFont = Resources.Load<Font>("HPRemake/LauncherFonts/AlegreyaSans-Medium");
            var l = new Label { name = name, pickingMode = PickingMode.Ignore, enableRichText = true,
                style = { position = Position.Absolute, left = Length.Percent(7), right = Length.Percent(7), bottom = Length.Percent(5),
                          unityTextAlign = TextAnchor.LowerCenter, whiteSpace = WhiteSpace.Normal, color = Color.white,
                          unityTextOutlineWidth = 0.18f, unityTextOutlineColor = new Color(0.05f, 0.05f, 0.08f, 0.95f),
                          textShadow = new TextShadow { offset = new Vector2(0f, 2f), blurRadius = 4f, color = new Color(0, 0, 0, 0.75f) },
                          display = DisplayStyle.None } };
            if (_subtitleFont != null) l.style.unityFontDefinition = FontDefinition.FromFont(_subtitleFont);
            return l;
        }

        static readonly System.Text.RegularExpressions.Regex Speaker = new System.Text.RegularExpressions.Regex(@"^([A-Z][A-Za-z.'& ]{0,20}):\s");

        /// <summary>Last text per label (the label is only re-laid out when its line changes).</summary>
        readonly Dictionary<Label, (string text, float h)> _subtitleShown = new Dictionary<Label, (string, float)>();

        void ShowModernSubtitle(Label l, VisualElement view, string text)
        {
            if (string.IsNullOrEmpty(text)) { l.style.display = DisplayStyle.None; _subtitleShown.Remove(l); return; }
            float h = view.resolvedStyle.height, w = view.resolvedStyle.width;
            if (float.IsNaN(h) || h <= 0f) return;
            if (_subtitleShown.TryGetValue(l, out var last) && last.text == text && Mathf.Approximately(last.h, h)) { l.style.display = DisplayStyle.Flex; return; }
            _subtitleShown[l] = (text, h);
            // K2 (owner 2026-11-13): film/game subtitle practice — a centred block of at most about 42 characters per line
            // and at most 65 % of the view width (ultrawide included), at most about two lines (long lines shrink to 60 %).
            float size = Mathf.Clamp(h * 0.045f, 12f, 48f);
            float block = Mathf.Min(w * 0.65f, SubtitleCharsPerLine * SubtitleCharWidth * size);
            float lines = text.Length * SubtitleCharWidth * size / Mathf.Max(1f, block);
            if (lines > 2f) { size = Mathf.Max(size * 0.6f, size * 2f / lines); block = Mathf.Min(w * 0.65f, SubtitleCharsPerLine * SubtitleCharWidth * size); }
            float side = Mathf.Max(0f, (w - block) * 0.5f);
            l.style.left = side; l.style.right = side;
            l.style.fontSize = size;
            bool rich = text.IndexOf('<') < 0;
            l.enableRichText = rich;
            var m = rich ? Speaker.Match(text) : null;
            l.text = m != null && m.Success ? $"<color=#8080FF>{m.Groups[1].Value}:</color> {text.Substring(m.Length)}" : text;
            l.style.display = DisplayStyle.Flex;
        }

        /// <summary>
        /// Overlay colour for a view's FlashFog: UE1 draws scene·W + XYZ (Render.dll, **uncertain** exact blend). An
        /// alpha-blended overlay gives scene·(1−A) + C·A, so A = 1 − W and C = XYZ / A; with W ≥ 1 an additive flash is
        /// approximated by A = max(XYZ), C = XYZ / A (UI Toolkit has no additive blend).
        /// </summary>
        readonly HashSet<int> _flashLive = new HashSet<int>();

        Color FlashColor(int slot)
        {
            if (slot < 0 || !(Session?.Presentation is HPRemake.Simulation.IPresentationSource ps) || !ps.TryReadViewFlash(slot, out float r, out float g, out float b, out float w))
                return new Color(0, 0, 0, 0);
            // Until the simulation has updated the flash once (PlayerPawn.ViewFlash, called by the engine every tick) an
            // all-zero default plane would read as a black screen: ignore it.
            if (w > 1e-3f || r > 0f || g > 0f || b > 0f) _flashLive.Add(slot);
            if (!_flashLive.Contains(slot)) return new Color(0, 0, 0, 0);
            float a = Mathf.Clamp01(1f - w);
            if (a < 1e-3f) a = Mathf.Clamp01(Mathf.Max(r, Mathf.Max(g, b)));
            if (a < 1e-3f) return new Color(0, 0, 0, 0);
            return new Color(Mathf.Clamp01(r / a), Mathf.Clamp01(g / a), Mathf.Clamp01(b / a), a);
        }

        /// <summary>The co-op notice over a view (null: none). hp1net item 2: only "Watching player 1" while spectating a
        /// player-1-only section; no "Waiting for other players" (removed at the owner's request), whatever the party gates say.</summary>
        public static string PartyNotice(bool spectating) => spectating ? "Watching player 1" : null;

        void Update()
        {
            UpdateLauncherMusic();
            // Not the original (owner feedback 2026-11-13, 1): in a session the game's Menu key (Esc / Start) also goes
            // back on our pages, whichever element has the UI focus (the cancel event needs one inside the page).
            if (MenuVisible && _rebind == null && Time.frameCount != _pageFrame && MenuKeyPressed()) BackFromInput();
            // U13 (owner feedback FB1119 round 3; not the original): on the launcher (its game screens and our pages over
            // its sky) Esc or the right mouse button goes back, whatever has the UI focus (the cancel event needs one).
            else if (MenuVisible && _rebind == null && Time.frameCount != _pageFrame && CurrentPage != LauncherPage && LauncherBackPressed()) BackFromInput();
            _fps = Mathf.Lerp(_fps, 1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime), 0.05f);
            if (Session == null) { _status.text = ""; _joinHint.text = ""; _message.text = ""; return; }
            UpdateHp3ExamPage();   // H3.22: the final exam's page (GameUi.Hp3Exam.cs)
            UpdateHp3LastDay();    // H3.25: the last day's achievements page and the final credits (GameUi.Hp3LastDay.cs)
            UpdateHp3VendorPage(); // H3.25: Fred and George's vendor page (GameUi.Hp3Vendor.cs)
            UpdateHp3HippoMenu();  // H3.26: Buckbeak's track menu (GameUi.Hp3HippoMenu.cs)
            foreach (var kv in _huds)
            {
                var p = kv.Key;
                var cv = kv.Value.canvas;
                kv.Value.flash.style.backgroundColor = FlashColor(p.View != null && p.View.FollowSlot >= 0 ? p.View.FollowSlot : p.Slot);
                var frame = Session.LoadingTravel != null ? LoadingFrame(p) : Session.Hud?.FrameForView(p.Slot, p.View != null ? p.View.FollowSlot : -1);
                if (cv.Frame != frame || (frame != null && Session.Hud?.Renders != _lastHudRenders)) { cv.Frame = frame; cv.Refresh(); }
                if (_spectate.TryGetValue(p, out var sp))
                {
                    // hp1net item 2 (owner feedback, HP1 online): the "Waiting for other players" label (O8) is gone — the
                    // owner finds it redundant (the host kept seeing it with the clients connected). Only the spectator
                    // notice remains. The party-gate rules themselves are unchanged (WaitingForParty still feeds them).
                    bool spectating = Session.IsSpectating(p.Slot);
                    string partyNotice = spectating && Session.Hp3Sim != null ? "Watching Ron" : PartyNotice(spectating);
                    if (partyNotice != null) sp.text = partyNotice;
                    sp.style.display = partyNotice != null ? DisplayStyle.Flex : DisplayStyle.None;
                }
                UpdateTeleportPrompt(p, kv.Value.root);   // co-op gather triggers (GameUi.Coop.cs)
                if (_subtitles.TryGetValue(p, out var sub))
                    ShowModernSubtitle(sub, kv.Value.root, Session.LoadingTravel != null ? null : Session.Hud?.SubtitleForView(p.Slot, p.View != null ? p.View.FollowSlot : -1));
                kv.Value.title.style.display = DebugOverlay ? DisplayStyle.Flex : DisplayStyle.None;
                kv.Value.info.style.display = DebugOverlay ? DisplayStyle.Flex : DisplayStyle.None;
                float bw = DebugOverlay ? 1 : 0;
                kv.Value.root.style.borderLeftWidth = bw; kv.Value.root.style.borderRightWidth = bw; kv.Value.root.style.borderTopWidth = bw; kv.Value.root.style.borderBottomWidth = bw;
                string who = p.Slot >= 0 ? $"P{p.Slot + 1}" : "P?";
                kv.Value.title.text = $"{who} · {p.DeviceLabel}";
                var v = p.View;
                if (v != null && v.HasTarget)
                {
                    var t = v.Target;
                    float speed = Mathf.Sqrt(t.VelX * t.VelX + t.VelY * t.VelY);
                    string phys = t.Physics switch { 1 => "walking", 2 => "falling", 3 => "swimming", 4 => "flying", _ => $"phys {t.Physics}" };
                    kv.Value.info.text = $"{t.ClassName}  ({t.X:0}, {t.Y:0}, {t.Z:0})  yaw {t.Yaw & 0xFFFF}  speed {speed:0}  {phys}  anim {t.AnimSequence ?? "-"}  cam {v.CameraSource}";
                }
                else kv.Value.info.text = p.Slot < 0 ? "waiting for a player slot…" : "";
            }
            _lastHudRenders = Session.Hud?.Renders ?? 0;
            _status.style.display = DebugOverlay ? DisplayStyle.Flex : DisplayStyle.None;
            var s = Session;
            string role = s.Role switch
            {
                NetRole.Host => $"Host · {s.Net.Status}",
                NetRole.Client => $"Client · {s.Net.Status} · snapshots {s.Net.SnapshotsReceived}",
                _ => "Local",
            };
            string simName = s.Role == NetRole.Client ? "host sim" : s.HPSim != null ? "HP.Sim" : "stub sim";
            string tick = s.Runner != null ? $"{simName} tick {s.Runner.CurrentTick} ({s.Runner.AvgStepMs:0.00} ms) · {s.Runner.TicksLastFrame} tick(s)/frame · speed {s.Runner.GameSpeed:0.##}×"
                                           : $"{simName} tick {s.Poses?.CurrentTick ?? 0}";
            _status.text = $"{s.Options.Map} · {role} · {tick} · {_fps:0} fps";
            _joinHint.text = s.Locals != null && (DebugOverlay || s.Locals.Players.Count == 0) && s.Locals.HasRoom && !MenuVisible
                ? "Press Start (gamepad) or any key (keyboard) to join · Select leaves · Esc/Start: menu" : "";
            // Session messages ("Loaded slot 1 …" after the game's own slot reload, save results) are shown for a few
            // seconds after they change, then only with the debug overlay (the original shows no text there).
            if (s.Message != _lastMessage) { _lastMessage = s.Message; _messageSince = Time.realtimeSinceStartup; }
            _message.text = DebugOverlay || Time.realtimeSinceStartup - _messageSince < MessageSeconds ? s.Message : "";
            bool notice = !string.IsNullOrEmpty(s.FlowNotice) && Time.realtimeSinceStartup < s.FlowNoticeUntil;
            _notice.text = notice ? s.FlowNotice : "";
            _notice.style.display = notice ? DisplayStyle.Flex : DisplayStyle.None;
        }

        readonly Dictionary<int, HPRemake.Simulation.CanvasFrame> _loading = new Dictionary<int, HPRemake.Simulation.CanvasFrame>();

        /// <summary>The original's loading picture for a view (HPRemake.Simulation.LoadingScreen), cached by canvas width.</summary>
        HPRemake.Simulation.CanvasFrame LoadingFrame(LocalPlayer p)
        {
            if (Session?.Hud?.Content == null || p.View == null) return null;
            var px = p.View.Camera.pixelRect;
            float aspect = px.height > 0 ? px.width / px.height : 4f / 3f;
            int sizeX = Mathf.Max(1, Mathf.RoundToInt(HudPresenter.CanvasHeight * aspect));
            if (_loading.TryGetValue(sizeX, out var f)) return f;
            try { f = HPRemake.Simulation.LoadingScreen.Draw(Session.Hud.Content, Session.HPSim?.Game, sizeX, HudPresenter.CanvasHeight); }
            catch (Exception ex) { Debug.LogWarning("[Game] loading screen: " + ex.Message); f = null; }
            _loading[sizeX] = f;
            return f;
        }

        // ============================================================================================ menus

        Action _back;
        int _pageFrame = -1, _closedFrame = -1, _inputBackFrame = -1;

        /// <summary>One of our pages was closed this frame (the key that closed it must not reach the game or the book).</summary>
        public bool MenuClosedThisFrame => _closedFrame == Time.frameCount;

        /// <summary>GameApp: back to the game from our pages opened over the in-game book (cheats that change the level).</summary>
        public Action ResumeGame;
        public Func<bool> PsxPlaying;

        void OpenPage(string name, Action back)
        {
            _pageFrame = Time.frameCount;
            CurrentPage = name;
            _back = back;
            Rows.Clear();
            _page.Clear();
            _menu.style.display = DisplayStyle.Flex;
            if (Session != null) Session.MenuOpen = true;
            LauncherGame = null;
            UpdateStage(false);
            // UI1: "Title (not part of the original game)" is shown as the title and a small dim line under it (the page
            // name, CurrentPage, stays the whole string: tests and GameApp compare it).
            string shown = name, sub = null;
            int paren = name.LastIndexOf(" (", StringComparison.Ordinal);
            if (paren > 0 && name.EndsWith(")") && name.IndexOf("original", paren, StringComparison.OrdinalIgnoreCase) > 0) { shown = name.Substring(0, paren); sub = name.Substring(paren + 2, name.Length - paren - 3); }
            // UI2 (owner 2026-12-10: no over-explaining labels in the launcher): the pages reached from the launcher (level
            // list, lobby, PvP picker) show the title only; the whole launcher is not the original (docs/specs/front-end.md §4).
            if (name == LevelOverlayPage || name == LobbyPage || name == PvpPage) sub = null;
            var title = new Label(shown) { name = "page-title", style = { fontSize = 22, color = GoldHi, marginBottom = sub != null ? 0 : 8, unityFontStyleAndWeight = FontStyle.Bold, whiteSpace = WhiteSpace.Normal } };
            Head(title);
            _page.Add(title);
            if (sub != null)
            {
                var s = new Label(char.ToUpperInvariant(sub[0]) + sub.Substring(1)) { name = "page-subtitle", style = { fontSize = 12, color = InkDim, marginBottom = 8, whiteSpace = WhiteSpace.Normal } };
                _page.Add(s);
            }
        }

        void FocusFirst()
        {
            var first = _page.Query<VisualElement>().Where(e => e.focusable && e.canGrabFocus && e != _page && !(e is ScrollView)).First();
            first?.schedule.Execute(() => first.Focus());
            first?.Focus();
        }

        public void CloseMenu()
        {
            if (MenuVisible) _closedFrame = Time.frameCount;
            _menu.style.display = DisplayStyle.None;
            CloseHp3Pause();   // H3.11: HP3's in-game menu (GameUi.Hp3Pause.cs)
            if (_hp3Ach != null) { _hp3Ach.RemoveFromHierarchy(); _hp3Ach = null; }   // H3.25: reopened while the sim's page is open
            if (_hp3Vendor != null) { _hp3Vendor.RemoveFromHierarchy(); _hp3Vendor = null; }
            if (_pausePausedRunner) { _pausePausedRunner = false; if (Session?.Runner != null) Session.Runner.Paused = false; }
            _lobbyChild = false;
            CurrentPage = "";
            LauncherGame = null;
            Rows.Clear();
            if (Session != null) Session.MenuOpen = false;
        }

        public void Back()
        {
            if (_rebind != null) return;
            var b = _back;
            if (b != null) b(); else CloseMenu();
        }

        /// <summary>
        /// The game's Menu key this frame where our pages sit over the game or the book: the session's Menu action
        /// (Esc / Start of any local player), else — the book open without a level — Esc or a gamepad's Start.
        /// </summary>
        bool MenuKeyPressed()
        {
            if (Session != null) return Session.Locals != null && Session.Locals.MenuPressed();
            if (BookOpen?.Invoke() != true && PsxPlaying?.Invoke() != true) return false;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) return true;
            foreach (var pad in Gamepad.all) if (pad.startButton.wasPressedThisFrame) return true;
            return false;
        }

        /// <summary>U13: Esc or the right mouse button this frame while the launcher's sky is the backdrop (no game, no book).</summary>
        bool LauncherBackPressed()
        {
            if (Session != null || BookOpen?.Invoke() == true || PsxPlaying?.Invoke() == true) return false;
            if (_stage == null || _stage.style.display != DisplayStyle.Flex) return false;
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) return true;
            var mouse = Mouse.current;
            return mouse != null && mouse.rightButton.wasPressedThisFrame;
        }

        /// <summary>Back from a key (cancel event, Menu action): once per frame, whichever of the two arrives first.</summary>
        void BackFromInput()
        {
            if (_inputBackFrame == Time.frameCount) return;
            _inputBackFrame = Time.frameCount;
            Back();
        }

        Button MenuButton(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text, focusable = true };
            b.style.height = 34;
            b.style.fontSize = 16;
            b.style.marginBottom = 4;
            b.style.backgroundColor = BtnBg;
            b.style.color = Ink;
            Border(b, Line, 1, 3);
            Highlight(b, Line);
            _page.Add(b);
            return b;
        }

        /// <summary>UI1: a level of the level select — its name on the left, the map (and a "how far it plays" note) dimmed
        /// on the right; the whole button is the target (submit starts the level).</summary>
        Button LevelButton(LevelEntry e, Action onClick)
        {
            var b = MenuButton("", onClick);
            b.style.flexDirection = FlexDirection.Row;
            b.style.justifyContent = Justify.SpaceBetween;
            b.style.alignItems = Align.Center;
            b.style.paddingLeft = 12; b.style.paddingRight = 12;
            b.tooltip = e.Map;
            var left = new VisualElement { pickingMode = PickingMode.Ignore, style = { flexGrow = 1, flexShrink = 1, alignItems = Align.FlexStart } };
            left.Add(new Label(e.Skipped ? e.Name + " (skipped for now)" : e.Name) { pickingMode = PickingMode.Ignore, style = { fontSize = 16, color = Ink, unityTextAlign = TextAnchor.MiddleLeft } });
            if (e.Note != null)
            {
                // A second line (it overlapped long names on the right).
                b.style.height = StyleKeyword.Auto;
                b.style.minHeight = 34;
                b.style.paddingTop = 4; b.style.paddingBottom = 4;
                left.Add(new Label(e.Note) { name = "level-note", pickingMode = PickingMode.Ignore, style = { fontSize = 12, color = StWip, unityTextAlign = TextAnchor.MiddleLeft, whiteSpace = WhiteSpace.Normal } });
            }
            b.Add(left);
            b.Add(new Label(e.Map) { pickingMode = PickingMode.Ignore, style = { fontSize = 12, color = InkDim, unityTextAlign = TextAnchor.MiddleRight, marginLeft = 12, flexShrink = 0 } });
            return b;
        }

        /// <summary>The first level of the list (not the players row) gets the focus.</summary>
        void FocusFirstLevel()
        {
            var first = _page.Query<Button>().Where(x => x.name != null && x.name.StartsWith("level-") && x.name != "level-back" && x.enabledSelf).First();
            if (first == null) { FocusFirst(); return; }
            first.schedule.Execute(() => first.Focus());
            first.Focus();
        }

        /// <summary>UI1: text fields in the launcher's colours (they were Unity's white default boxes).</summary>
        static void StyleField(TextField f)
        {
            f.style.marginBottom = 6;
            f.labelElement.style.color = new Color(0.9f, 0.9f, 0.92f);
            f.labelElement.style.minWidth = 140;
            var input = f.Q(className: TextField.inputUssClassName);
            if (input == null) return;
            input.style.backgroundColor = Hex(0x0b111c);
            input.style.color = Ink;
            Border(input, Line, 1, 3);
            Pad(input, 6, 8);
        }

        /// <summary>
        /// UI1: a yes/no question on our page style (quit to the launcher, leave the lobby, remove a player). Esc / B is
        /// No. The question is its page title (<see cref="CurrentPage"/>).
        /// </summary>
        public void ShowQuestion(string title, string text, string yesText, Action yes, Action no)
        {
            OpenPage(title, no);
            if (!string.IsNullOrEmpty(text)) Text(text, null, 15).name = "confirm-text";
            var y = MenuButton(yesText, () => yes?.Invoke());
            y.name = "confirm-yes";
            var n = MenuButton("Cancel", Back);
            n.name = "confirm-no";
            n.schedule.Execute(() => n.Focus());
            n.Focus();
        }

        OptionRow Row(string label, Func<string> display, Action<int> step, string tooltip = null)
        {
            var r = new OptionRow(label, display, step, tooltip);
            _page.Add(r);
            Rows[label] = r;
            return r;
        }

        void Header(string text) => _page.Add(new Label(text) { style = { fontSize = 14, color = new Color(0.7f, 0.75f, 0.9f), marginTop = 10, marginBottom = 3 } });

        /// <summary>The start page: our launcher (game, play mode, settings).</summary>
        public void ShowMainMenu() => ShowLauncher();

        /// <summary>The M2–M4 development menu (direct level start without the book).</summary>
        public void ShowDeveloperMenu()
        {
            OpenPage("Harry Potter remake — development build", null);
            _back = () => { };
            MenuButton("New game (Lev_Tut1, local, up to 3 players)", () => { CloseMenu(); PlayLocal?.Invoke(); });
            MenuButton("Choose level…", () => ShowLevels(ShowMainMenu, LocalCoopPlayers));
            MenuButton("Host online co-op…", () => Host?.Invoke(DefaultPort, "hp1pc"));
            MenuButton("Join online co-op…", () => ShowJoin(null));
            MenuButton("Settings", () => ShowSettings(ShowMainMenu));
            MenuButton("Quit", () => Quit?.Invoke());
            FocusFirst();
        }

        // ============================================================================================ level overlay (G3)
        // Not the original (modern option, owner G3 2026-11-12): our level-select overlay, hidden by default. Opened from
        // the launcher ("Choose level…"), and with F10 in the book and in the game (F10 is unbound in HP1's DefUser.ini).
        // Every HP1 map in play order (System\Dobby.int via Hp1LevelFlow), grouped by chapter, named as the original's
        // debug page names them (HPMenu.FELevSelectPage defaults); broom and Quidditch maps are playable (K19).

        public const string LevelOverlayPage = "Choose level (our overlay — not part of the original game)";
        /// <summary>Start a chosen level with this many local players (GameApp.StartChosenLevel).</summary>
        public Action<string, int> PlayChosenLevel;
        /// <summary>The game whose levels the overlay lists ("hp1pc", "hp2pc"); set by the launcher's start page.</summary>
        public string LevelGame = "hp1pc";
        /// <summary>HP2 "Start of the story" (Privet Drive with the map's own defaults) with this many local players.</summary>
        public Action<int> PlayHp2Story;
        /// <summary>HP2 "Enter main menu": HP2's own main page (Hp2MenuHost, owner feedback L8).</summary>
        public Action<int> PlayHp2Menu;
        /// <summary>Local players the overlay starts with (set when it opens; the row changes it).</summary>
        public int OverlayPlayers = 1;
        public bool LevelOverlayOpen => MenuVisible && CurrentPage == LevelOverlayPage;

        /// <summary>One map of the overlay.</summary>
        public struct LevelEntry { public string Map, Name, Group; public bool Skipped; /** UI1: a short "how far it plays" note (HP3), null when none. */ public string Note; }

        /// <summary>Every HP1 map in play order with its chapter group (the overlay's list; tests read it).</summary>
        public static List<LevelEntry> LevelCatalog(string game)
        {
            if (game == "hp2pc")
            {
                var l2 = new List<LevelEntry>();
                foreach (var (map, name, group) in LauncherCatalog.Hp2Levels) l2.Add(new LevelEntry { Map = map, Name = name, Group = group });
                return l2;
            }
            if (game == "hp1ps1" || game == "hp2ps1")
            {
                var lp = new List<LevelEntry>();
                foreach (var (map, name, group) in game == "hp1ps1" ? LauncherCatalog.Hp1Ps1Levels : LauncherCatalog.Hp2Ps1Levels) lp.Add(new LevelEntry { Map = map, Name = name, Group = group });
                return lp;
            }
            if (game == "hp3pc")
            {
                // UI1 (owner 2026-12-02): playable first, then partly playable, then the previews (story order within each).
                var l3 = new List<LevelEntry>();
                foreach (var st in new[] { LauncherCatalog.LevelState.Playable, LauncherCatalog.LevelState.Partly, LauncherCatalog.LevelState.Preview })
                    foreach (var (map, name, _) in LauncherCatalog.Hp3Levels)
                    {
                        var (s, _) = LauncherCatalog.Hp3State(map);
                        if (s != st) continue;
                        // UI2 (owner 2026-12-10: no level-list notes written for developers): the group says how far a
                        // map plays; the per-map notes (Hp3State) stay in the catalog for the docs and the logs.
                        string group = s == LauncherCatalog.LevelState.Playable ? "Playable" : s == LauncherCatalog.LevelState.Partly ? "Partly playable"
                                     : "Preview (not playable yet)";
                        l3.Add(new LevelEntry { Map = map, Name = name, Group = group });
                    }
                return l3;
            }
            return LevelCatalog();
        }

        public static List<LevelEntry> LevelCatalog()
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var d = new HP.Game.HP1.HPMenu.FELevSelectPage();
                foreach (var b in d.levSelectButtonsDef)
                    if (!string.IsNullOrEmpty(b.levURL) && !string.IsNullOrEmpty(b.Name))
                    {
                        string m = HPRemake.Simulation.HPSimulation.MapOfUrl(b.levURL);
                        if (!string.IsNullOrEmpty(m) && !names.ContainsKey(m)) names[m] = b.Name;
                    }
            }
            catch (Exception ex) { Debug.LogWarning("[Game] level names: " + ex.Message); }
            var list = new List<LevelEntry>();
            var game = HPRemake.Content.GameContentSource.Shared?.Game;
            var flow = game != null ? HP.Game.HP1.Hp1LevelFlow.For(game) : null;
            IEnumerable<(string map, bool league)> maps = flow != null && flow.Levels.Count > 0
                ? flow.Levels.Select(l => (l.Map, l.IsLeague))
                : names.Keys.Select(m => (m, m.StartsWith("Quid", StringComparison.OrdinalIgnoreCase)));
            foreach (var (map, league) in maps)
            {
                string g = league ? "Quidditch league" : ChapterOf(map);
                // K19 (owner 2026-11-13): broom flights (M4.8/4.9) and Quidditch (M4.10, league M4.12) are ported and played
                // in the story flow, so the overlay no longer disables them (they were listed as "skipped" since AD4).
                bool skipped = false;
                list.Add(new LevelEntry { Map = map, Name = names.TryGetValue(map, out var n) ? n : map, Group = g, Skipped = skipped });
            }
            return list;
        }

        static (string map, string name)[] _lobbyLevels;

        /// <summary>The lobby's level row: the playable maps of the overlay's catalog (cached once data is there).</summary>
        internal static string LobbyGameId(LobbyGame game) => game switch
        {
            LobbyGame.HP3 => "hp3pc",
            LobbyGame.HP2 => "hp2pc",
            _ => "hp1pc"
        };

        static (string map, string name)[] LobbyLevels(LobbyGame game)
        {
            if (game == LobbyGame.HP3) return LauncherCatalog.Hp3Levels.Select(e => (e.map, e.name)).ToArray();
            if (game == LobbyGame.HP2) return LauncherCatalog.Hp2Levels.Select(e => (e.map, e.name)).ToArray();
            if (_lobbyLevels != null) return _lobbyLevels;
            var all = LevelCatalog().Where(e => !e.Skipped).Select(e => (e.Map, e.Name)).ToArray();
            if (all.Length == 0) return new[] { ("Lev_Tut1", "Hogwarts Entrance") };
            return _lobbyLevels = all;
        }

        /// <summary>The chapter of a story map by its name (Lev_ = 1, Lev2_ … Lev5_; Snapes_Office ends chapter 5).</summary>
        public static string ChapterOf(string map)
        {
            if (map.StartsWith("Lev_", StringComparison.OrdinalIgnoreCase)) return "Chapter 1";
            for (int c = 2; c <= 5; c++) if (map.StartsWith($"Lev{c}_", StringComparison.OrdinalIgnoreCase)) return $"Chapter {c}";
            if (map.StartsWith("Snapes", StringComparison.OrdinalIgnoreCase)) return "Chapter 5";
            return "Other";
        }

        /// <summary>
        /// Opens the level overlay. <paramref name="players"/>: the local players it starts with (online host: the lobby's
        /// seats decide, the row is not shown). Back/Esc/F10 close it (<paramref name="back"/>).
        /// </summary>
        public void ShowLevels(Action back, int players = 1, bool onlineHost = false, bool fixedPlayers = false)
        {
            OpenPage(LevelOverlayPage, back ?? CloseMenu);
            OverlayPlayers = Mathf.Clamp(players, 1, LocalPlayerManager.MaxPlayers);
            // UI1: one context line (game · players) and one short explanation instead of three notes.
            var game = LauncherCatalog.Find(LevelGame);
            // UI2 (owner 2026-12-10): the context line only (game · players); the help and HP2 notes are gone. A level starts
            // with the story state it has at that point (HP3: its default state); F10 opens this list in a game.
            string who = onlineHost ? "online, everyone follows"
                       : OverlayPlayers == 1 ? "single player" : $"local co-op, {OverlayPlayers} players";
            var ctx = Text($"{(game != null ? game.Title : LevelGame)} · {who}", GoldHi, 15);
            ctx.name = fixedPlayers && !onlineHost ? "overlay-players-fixed" : "overlay-context";
            Head(ctx);
            if (!onlineHost && !fixedPlayers)
                Row("Local players", () => OverlayPlayers.ToString(), d => OverlayPlayers = Mathf.Clamp(OverlayPlayers + (d >= 0 ? 1 : -1), 1, LocalPlayerManager.MaxPlayers),
                    "Players 2 and 3 play Ron and Hermione (Harry's properties); without a gamepad they stand idle until one is plugged in.").name = "overlay-players";
            string group = null;
            foreach (var e in LevelCatalog(LevelGame))
            {
                if (e.Group != group) { group = e.Group; Header(group); }
                var entry = e;
                var b = LevelButton(e, () => { HostMap = entry.Map; CloseMenu(); PlayChosenLevel?.Invoke(entry.Map, OverlayPlayers); });
                b.name = "level-" + e.Map;
                b.SetEnabled(!e.Skipped);
            }
            MenuButton("Back", Back).name = "level-back";
            FocusFirstLevel();
        }

        /// <summary>The main menu with a notice line (why hosting failed, why the session ended).</summary>
        public void ShowNotice(string notice)
        {
            // UI1: an online failure (hosting, a session that ended) is shown on the online tab it started from.
            if (_onlineGame != null && LauncherCatalog.Find(_onlineGame) is LauncherCatalog.Game g && g.Playable) ShowStart(_onlineGame, 0, notice);
            else ShowLauncher(notice);
        }

        public void ShowPsxPause(HPRemake.Psx.PsxScene scene, Action exit)
        {
            OpenPage("Paused", CloseMenu);
            MenuButton("Resume", CloseMenu);
            Row("Render mode", () => scene.Mode.ToString(),
                _ =>
                {
                    scene.Mode = scene.Mode == HPRemake.Psx.PsxRenderMode.Faithful ? HPRemake.Psx.PsxRenderMode.Modern : HPRemake.Psx.PsxRenderMode.Faithful;
                    var mode = scene.Mode;
                    string id = PsxGameId(scene); // U2: kept in the game's own settings section
                    Settings?.Set(x => { var sec = x.Ps1(id); if (sec != null) sec.RenderMode = mode; });
                });
            MenuButton("Settings…", () => ShowGameSettings(PsxGameId(scene), () => ShowPsxPause(scene, exit))).name = "psx-pause-settings";
            // UI1: asks first, as the other in-game menus' quit.
            MenuButton("Quit to the launcher…", () => ShowQuestion("Quit to the launcher?", "Progress since the last save is lost.", "Quit", exit, () => ShowPsxPause(scene, exit))).name = "psx-pause-exit";
            FocusFirst();
        }

        /// <summary>The remake's pause page paused the offline game (UI1); CloseMenu resumes it.</summary>
        bool _pausePausedRunner;

        /// <summary>
        /// The remake's own in-game menu (the games' own menus — HP1's book, HP2's FEInGamePage, HP3's Tab_Stats — open
        /// instead where they are ported; this one is the online client's, the developer sessions' and the fallback).
        /// UI1: offline it really pauses (it used to say "Paused" while the game ran on); quitting and removing a player
        /// ask first; Cheats is here and in Settings once (tab), not three times.
        /// </summary>
        public void ShowPause()
        {
            bool online = Session != null && Session.Role != NetRole.Offline;
            OpenPage(online ? "Paused (online play keeps running)" : "Paused", CloseMenu);
            if (!online && Session?.Runner != null && !Session.Runner.Paused) { Session.Runner.Paused = true; _pausePausedRunner = true; }
            MenuButton("Resume", CloseMenu).name = "pause-resume";
            if (Session != null && Session.Role != NetRole.Client && Session.Sim != null)
            {
                MenuButton("Load game…", () => ShowSlots(false, ShowPause)).name = "pause-load";
                MenuButton("Save game… (not in the original)", () => ShowSlots(true, ShowPause)).name = "pause-save";
            }
            MenuButton("Settings…", () => { if (Session != null) ShowGameSettings(Session.SettingsGameId, ShowPause); else ShowSettings(ShowPause); }).name = "pause-settings";
            if (Session != null && Session.CanCheat) MenuButton("Cheats… (not in the original)", () => ShowCheats(ShowPause)).name = "pause-cheats";
            if (Session != null && Session.Locals.Players.Count > 1)
                MenuButton("Remove the last local player…", () => ShowQuestion("Remove the last local player?", $"Player {Session.Locals.Players.Count} leaves the game; they can join again with Start.",
                    "Remove", () => { var p = Session.Locals.Players.Last(); Session.Locals.Leave(p); ShowPause(); }, ShowPause)).name = "pause-remove-player";
            if (Lobby != null && Lobby.IsHost && Lobby.Phase == LobbyPhase.InGame)
                MenuButton("Back to the lobby (everyone)", () => { CloseMenu(); Lobby.BackToLobby(); }).name = "pause-lobby";
            // L9 (owner 2026-11-13, HP1 and HP2): quitting a game returns to the launcher; only the launcher's own Quit
            // closes the application.
            if (online)
            {
                bool host = Lobby != null && Lobby.IsHost && Lobby.Phase == LobbyPhase.InGame;
                MenuButton(host ? "End the online session…" : "Leave the session…",
                           () => ShowQuestion(host ? "End the online session?" : "Leave the session?", host ? "Every guest returns to their launcher." : "You return to the launcher; the others play on.",
                                              host ? "End session" : "Leave", () => { CloseMenu(); LeaveSession?.Invoke(); }, ShowPause)).name = "pause-quit";
            }
            else
                MenuButton("Quit to the launcher…", () => ShowQuestion("Quit to the launcher?", "Progress since the last save is lost.", "Quit",
                                                                     () => { CloseMenu(); LeaveSession?.Invoke(); }, ShowPause)).name = "pause-quit";
            FocusFirst();
        }

        // ============================================================================================ online lobby
        // Not the original: the original game has no network play. Design: docs/specs/net-lobby.md.

        Label Text(string text, Color? color = null, int size = 14)
        {
            var l = new Label(text) { style = { fontSize = size, color = color ?? new Color(0.9f, 0.9f, 0.92f), whiteSpace = WhiteSpace.Normal, marginBottom = 3 } };
            _page.Add(l);
            return l;
        }

        static readonly Color NoticeColor = new Color(1f, 0.62f, 0.5f);

        /// <summary>The join page: address and port, Connect. <paramref name="notice"/> = why the last attempt failed.</summary>
        public void ShowJoin(string notice)
        {
            // UI1: Back returns to the online tab of the game it was opened from (it went to the grid).
            OpenPage(JoinPage, BackToOnline);
            if (!string.IsNullOrEmpty(notice)) Text(notice, NoticeColor, 15).name = "join-notice";
            string last = Lobby != null && !string.IsNullOrEmpty(Lobby.TypedAddress) ? Lobby.TypedAddress : Settings != null ? Settings.Current.LastJoinAddress : "";
            var address = new TextField("Host address") { name = "join-address", value = string.IsNullOrEmpty(last) ? "" : last };
            StyleField(address);
            _page.Add(address);
            var port = new TextField("Port (UDP)") { name = "join-port", value = DefaultPort.ToString() };
            StyleField(port);
            _page.Add(port);
            Text("The host's lobby screen shows its address.", new Color(0.7f, 0.75f, 0.9f), 13);   // UI2: one short hint
            MenuButton("Connect", () =>
            {
                if (!ushort.TryParse(port.value.Trim(), out ushort p) || p == 0) { ShowJoin($"'{port.value}' is not a valid port (1–65535)."); return; }
                Settings?.Set(s => s.LastJoinAddress = address.value.Trim());
                Join?.Invoke(address.value, p);
            }).name = "join-connect";
            MenuButton("Back", Back).name = "join-back";
            FocusFirst();
        }

        /// <summary>UI1: the game whose online tab opened the lobby or the join page (null: none, e.g. automation).</summary>
        string _onlineGame;

        /// <summary>UI1: back to the online tab of <see cref="_onlineGame"/>, else the grid.</summary>
        void BackToOnline()
        {
            if (_onlineGame != null && LauncherCatalog.Find(_onlineGame) != null) ShowStart(_onlineGame, 0);
            else ShowLauncher();
        }

        public void ShowConnecting(string address)
        {
            OpenPage(ConnectingPage, null);
            _back = () => { Lobby?.Leave(""); ShowJoin(null); };
            Text($"Connecting to {address} …");
            MenuButton("Cancel", Back).name = "join-cancel";
            FocusFirst();
        }

        /// <summary>
        /// The lobby screen (no level loaded): addresses and port (host), the three seats, this machine's local player
        /// count and name, the level (host chooses), Start (host) / Ready (client), Leave. Rebuilt whenever the lobby changes.
        /// </summary>
        public void ShowLobby()
        {
            if (Lobby == null) return;
            // Keep the focused control over rebuilds (the page is rebuilt on every lobby change).
            string focused = CurrentPage == LobbyPage ? (_page.focusController?.focusedElement as VisualElement)?.name : null;
            OpenPage(LobbyPage, null);
            var lobby = Lobby;
            // UI1: Esc / B asks to leave (it did nothing: the lobby was the one page Back could not leave).
            _back = () => { _lobbyChild = true; ShowQuestion(lobby.IsHost ? "End the online session?" : "Leave the lobby?",
                                       lobby.IsHost ? "Every guest is disconnected." : "You return to the launcher.",
                                       lobby.IsHost ? "End session" : "Leave", LeaveLobby, ShowLobby); };
            if (lobby.IsHost)
            {
                var ips = HPRemake.Simulation.NetAddress.LocalAddresses();
                Text($"Hosting on UDP port {lobby.Port}. Guests join with one of this PC's addresses: {(ips.Count > 0 ? string.Join("   ", ips) : "(no network adapter found)")}", null, 15).name = "lobby-address";
                // UI2: the firewall hint in one line (Windows asks the first time the game hosts; private networks must be allowed).
                Text($"Guest can't connect? Allow the game through the firewall (UDP {lobby.Port}); over the internet, forward that port to this PC.",
                     new Color(0.7f, 0.75f, 0.9f), 13).name = "lobby-firewall";
            }
            else Text($"Connected to {lobby.Address} (UDP port {lobby.Port}).", null, 15).name = "lobby-address";

            Header("Players (up to 3)");
            int n = 0;
            foreach (var line in lobby.SeatLines()) Text(line, null, 15).name = "lobby-seat-" + n++;

            Header("This machine");
            Row("Local players here", () => lobby.LocalSeats.ToString(), d => lobby.SetSeats(lobby.LocalSeats + (d >= 0 ? 1 : -1)),
                "Keyboard and mouse is the first; each further player needs a gamepad. More can join inside the level while a slot is free.").name = "lobby-seats";
            var name = new TextField("Name") { name = "lobby-name", value = lobby.LocalName ?? "", isDelayed = true };
            StyleField(name);
            name.RegisterValueChangedCallback(e => { Settings?.Set(s => s.PlayerName = e.newValue.Trim()); lobby.SetName(e.newValue); });
            _page.Add(name);

            // Experimental, not the original (H2.11, owner feedback 2026-11-19 (1)): an HP2 lobby is story co-op or a PvP duel.
            bool hp2 = lobby.State.Game == LobbyGame.HP2;
            if (hp2)
            {
                Header("Mode");
                if (lobby.IsHost)
                    Row("Mode", () => lobby.State.Pvp ? PvpModeName : "Story co-op", d => lobby.SetPvp(!lobby.State.Pvp)).name = "lobby-mode";
                else Text("Mode: " + (lobby.State.Pvp ? PvpModeName : "Story co-op"), null, 15).name = "lobby-mode";
            }
            if (hp2 && lobby.State.Pvp)
            {
                Text(PvpRules + " Seat 1 plays Harry, seat 2 Ron; a third seat watches.", new Color(0.8f, 0.82f, 0.9f), 13).name = "lobby-pvp-rules";
                Header("Arena");
                if (lobby.IsHost)
                {
                    ArenaButtons("lobby-arena-", lobby.State.Map, arena => { lobby.SetPvp(true, arena); FocusArena("lobby-arena-", arena); });
                    int waiting = lobby.State.Members.Count(m => !m.IsHost && !m.Ready);
                    int seats = lobby.State.Members.Sum(m => m.Seats);
                    string start = "Start the PvP duel" + (seats < 2 ? " (waiting for player 2: Ron can join in the arena)" : waiting > 0 ? $" ({waiting} machine(s) not ready)" : "");
                    MenuButton(start, () => lobby.StartGame()).name = "lobby-start";
                }
                else
                {
                    Text($"{HP.Game.HP2.hgame.PvpDuel.ArenaTitle(lobby.State.Map)} ({lobby.State.Map})   (the host chooses and starts)", null, 15).name = "lobby-level";
                    Row("Ready", () => OnOff(lobby.LocalReady), d => lobby.SetReady(!lobby.LocalReady)).name = "lobby-ready";
                }
            }
            else
            {
                Header("Level");
                if (lobby.IsHost)
                {
                    LevelGame = LobbyGameId(lobby.State.Game);
                    var all = LobbyLevels(lobby.State.Game);
                    // UI1 owner decision AD4 (2026-12-02): no cycling Level row (40+ maps); the level list button below picks.
                    var curLevel = all.FirstOrDefault(x => x.map == lobby.State.Map);
                    Text(curLevel.map != null ? $"{curLevel.map} — {curLevel.name}" : lobby.State.Map, null, 15).name = "lobby-level";
                    int waiting = lobby.State.Members.Count(m => !m.IsHost && !m.Ready);
                    string start = "Start " + (curLevel.name ?? lobby.State.Map);
                    MenuButton(waiting > 0 ? $"{start} ({waiting} machine(s) not ready)" : start, () =>
                    {
                        if (PlayChosenLevel != null) PlayChosenLevel(lobby.State.Map, lobby.LocalSeats);
                        else lobby.StartGame();
                    }).name = "lobby-start";
                    MenuButton("Choose level…", () => { _lobbyChild = true; ShowLevels(ShowLobby, lobby.LocalSeats, true); }).name = "lobby-levels";
                    if (lobby.State.Game == LobbyGame.HP1 && HostStart != null) MenuButton("New game or load…", () => { _lobbyChild = true; HostStart(); }).name = "lobby-book";
                }
                else
                {
                    var all = LobbyLevels(lobby.State.Game);
                    var cur = all.FirstOrDefault(x => x.map == lobby.State.Map);
                    Text(lobby.State.HostInBook ? "The host is choosing a new game or a save. You follow when it starts."
                                                : $"{(cur.map != null ? $"{cur.map} — {cur.name}" : lobby.State.Map)}   (the host chooses and starts)", null, 15).name = "lobby-level";
                    Row("Ready", () => OnOff(lobby.LocalReady), d => lobby.SetReady(!lobby.LocalReady)).name = "lobby-ready";
                }
            }
            MenuButton(lobby.IsHost ? "End the session" : "Leave the lobby", LeaveLobby).name = "lobby-leave";
            if (!string.IsNullOrEmpty(lobby.Notice)) Text(lobby.Notice, NoticeColor, 14).name = "lobby-notice";

            var again = focused != null ? _page.Q<VisualElement>(focused) : null;
            if (again != null && again.focusable) again.Focus(); else FocusFirst();
            _lobbyChild = false;
        }

        /// <summary>UI1: a page opened from the lobby (its leave question, the level list) is on screen.</summary>
        bool _lobbyChild;

        /// <summary>
        /// UI1: GameApp's refresh on every lobby change. It rebuilt the lobby page over the leave question or the level list
        /// the host had opened (a guest joining closed them); now those stay until they are answered or left.
        /// </summary>
        public void RefreshLobby()
        {
            if (_lobbyChild && MenuVisible && CurrentPage != LobbyPage) return;
            ShowLobby();
        }

        /// <summary>UI1: leave or end the online session and return to the game's online tab (it went to HP1's start screen
        /// for every game: the launcher's return used the session's game, and in the lobby there is none).</summary>
        void LeaveLobby()
        {
            if (Lobby != null && Lobby.Phase != LobbyPhase.Idle) _onlineGame = LobbyGameId(Lobby.State.Game);
            CloseMenu();
            LeaveSession?.Invoke();
            BackToOnline();
        }

        /// <summary>
        /// Save-slot page (HP1's FESlotPage has 6 slots showing level, beans, stars and points from GameSaveInfo). Loading
        /// or saving a slot also selects it: savepoints and level starts write the selected slot (FESlotPage.nSelectedSlot).
        /// </summary>
        public void ShowSlots(bool save, Action back)
        {
            OpenPage(save ? "Save game" : "Load game", back);
            if (Session == null) { MenuButton("Back", Back); return; }
            var list = Session.Saves.List();
            for (int i = 0; i < list.Count; i++)
            {
                int slot = i;
                var h = list[i];
                string text = h == null ? $"Slot {i + 1}: empty"
                    : $"Slot {i + 1}: {h.Info.CurrentLevel ?? h.Map} · beans {h.Info.NumBeans} · stars {h.Info.NumStars} · points {h.Info.NumPoints} · {h.SavedUtc.ToLocalTime():g} ({h.Reason})";
                if (slot == Session.SelectedSlot) text += "  ◂ selected";
                var b = MenuButton(text, () =>
                {
                    bool ok = save ? Session.SaveTo(slot, "manual") : Session.LoadFrom(slot);
                    if (ok) Session.SelectedSlot = slot;
                    if (ok && !save) CloseMenu(); else ShowSlots(save, back);
                });
                b.SetEnabled(save || h != null);
            }
            MenuButton("Back", Back);
            FocusFirst();
        }

        static readonly float[] Scales = { 0.5f, 0.6f, 0.7f, 0.75f, 0.8f, 0.9f, 1f, 1.25f, 1.5f, 1.75f, 2f };
        static readonly float[] Fovs = { 60, 65, 70, 75, 80, 85, 90, 95, 100, 105, 110, 115, 120, 125, 130 };
        static readonly float[] Volumes = { 0, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1f };
        static readonly float[] Speeds = { 0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f, 3f, 4f };
        static readonly int[] Limits = { 0, 30, 60, 75, 120, 144, 165, 240 };
        static readonly float[] ShoulderDistances = { 60, 80, 100, 120, 140, 160, 180, 200, 220, 240 };
        static readonly float[] LookSensitivities = { 0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f, 2.5f, 3f };

        static string OnOff(bool b) => b ? "On" : "Off";
        static string Pct(float v) => $"{Mathf.RoundToInt(v * 100)} %";

        List<Vector2Int> Resolutions()
        {
            var l = new List<Vector2Int> { new Vector2Int(0, 0) };
            foreach (var r in Screen.resolutions) { var v = new Vector2Int(r.width, r.height); if (!l.Contains(v)) l.Add(v); }
            foreach (var v in new[] { new Vector2Int(1280, 720), new Vector2Int(1600, 900), new Vector2Int(1920, 1080), new Vector2Int(1024, 768) })
                if (!l.Contains(v)) l.Add(v);
            return l;
        }

        // The settings pages (global "Remake" section, per-game sections, controls): GameUi.Settings.cs (U2).

        // ============================================================================================ cheats
        // Not the original (cheats, owner 2026-11-13): GameSession.Cheats.cs / HP.Game.HP1 Hp1Cheats do the work.

        public const string CheatsPage = "Cheats (not part of the original game)";
        /// <summary>The last cheat's result line (tests read it).</summary>
        public string CheatResult { get; private set; } = "";

        /// <summary>The cheats page (a running level on this machine: offline or the online host).</summary>
        public void ShowCheats(Action back) => ShowCheats(back, false);

        /// <summary><paramref name="settingsTab"/>: shown as the Cheats tab of the settings (UI1), with the tab bar.</summary>
        void ShowCheats(Action back, bool settingsTab)
        {
            OpenPage(CheatsPage, back);
            if (settingsTab) SettingsTabs("cheats", back);
            var s = Session;
            if (s == null || !s.CanCheat)
            {
                Text("Cheats work in a running level on the machine that runs the game (offline, or the online host).", NoticeColor);
                MenuButton("Back", Back);
                FocusFirstRow();
                return;
            }
            Text("Not part of the original. They act on every player's Harry; online, the host's cheats apply to everyone.", new Color(0.7f, 0.75f, 0.9f), 13);
            Label result = null;
            void Do(Func<string> cheat, bool leave = false)
            {
                string r = cheat() ?? "Not available here.";
                CheatResult = r;
                if (leave) { CloseMenu(); ResumeGame?.Invoke(); s.Message = r; return; }
                if (result != null) result.text = r;
            }
            MenuButton("Heal (full health)", () => Do(s.CheatHeal)).name = "cheat-heal";
            MenuButton("Add 50 beans", () => Do(() => s.CheatBeans(50))).name = "cheat-beans";
            MenuButton("Add 50 house points", () => Do(() => s.CheatHousePoints(50))).name = "cheat-points";
            if (s.Hp2Sim != null) MenuButton("Learn every spell", () => Do(s.CheatAllSpells)).name = "cheat-spells";
            else MenuButton("Spawn a wizard card not collected yet", () => Do(s.CheatWizardCard, true)).name = "cheat-card";
            string next = s.NextLevelMap();
            var nb = MenuButton(next != null ? $"Skip to the next level ({next})" : "Skip to the next level (this is the last one)", () => Do(s.CheatNextLevel, true));
            nb.name = "cheat-next";
            nb.SetEnabled(next != null);
            MenuButton($"Restart the level ({s.Options.Map})", () => Do(s.CheatRestartLevel, true)).name = "cheat-restart";
            result = Text(CheatResult, new Color(0.75f, 0.95f, 0.7f), 14);
            result.name = "cheat-result";
            MenuButton("Back", Back);
            FocusFirstRow();
        }

        System.Collections.IEnumerator EnableNextFrame(Behaviour b)
        {
            yield return null;
            if (b != null) b.enabled = true;
        }
    }
}
