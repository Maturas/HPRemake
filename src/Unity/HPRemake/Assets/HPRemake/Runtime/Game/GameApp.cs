using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace HPRemake.Game
{
    /// <summary>
    /// The M2 game shell: settings, UI, main menu and the current <see cref="GameSession"/>. Started from the
    /// Bootstrap scene when the command line has -game, -host or -join (else the M1 browser starts):
    ///   -game                      main menu
    ///   -host [port]               host online co-op (default port 7777) and start the -map level at once
    ///   -hostlobby [port]          host online co-op and stay on the lobby screen
    ///   -lobbystart seconds        with -hostlobby: press Start after that many seconds (automation)
    ///   -join address[:port]       join a host (its lobby, or its running level)
    ///   -ready                     with -join: set Ready in the lobby (automation)
    ///   -local                     start a local session directly
    ///   -map Lev_Tut1              level to play
    ///   -autoinput [n]             add n (1–3, default 1) virtual gamepad players that run in circles and jump (automation)
    ///   -autocast                  with -autoinput: the pads hold the right trigger (aim) 1 s of every 3 s, then cast
    ///   -hp3runthrough             HP3_Adv1Express: player 1 plays the shared run-through script (H3.3 part 6), with
    ///                              -screenshot a capture per beat (file_&lt;beat&gt;.png)
    ///   -autoskipcuts              host/offline automation: skip every cut scene's lines (free play for co-op checks)
    ///   -autoidle                  with -autoinput: the virtual pads stay neutral (a host player who does not wander
    ///                              into a lesson / player-1-only section during an online check)
    ///   -pvplocal arena            experimental PvP duel (H2.11, not the original): the HP2 arena (Duel01–Duel10, Arena) as a
    ///                              local split-screen duel, Harry against Ron
    ///   -pvphost arena [-port n]   the same online: host an HP2 lobby in PvP mode on that arena (with -lobbystart: Start after s seconds,
    ///                              else at once); guests join with -join as usual
    ///   -pvpscript                 PvP automation: every local player charges and casts in a loop (Pvp/PvpFlow.cs)
    ///   -engineclasses             real simulation without HP.Game.HP1 (Engine.PlayerPawn stands in for Harry; debugging)
    ///   -statuslog file            append a line of session state twice per second (automation evidence)
    ///   -exitafter seconds         quit after that time (automation)
    ///   -screenshot file.png       save a screenshot 1.5 s before -exitafter (automation evidence)
    ///   -shotat s1,s2,…            with -screenshot: also save file_&lt;s&gt;.png at those times (seconds since start)
    ///   -shotticks t1,t2,…         with -screenshot: save file_t&lt;t&gt;.png when the shown tick reaches t (host: network tick =
    ///                              simulation tick until a level change; client: its interpolated render tick) — same-tick pairs
    ///   -travelattick t            host/offline automation: change level (to the -travelafter map, default Lev_Tut1b) at tick t
    ///   -travelafter s [map]       host/offline automation: change level after s seconds (default Lev_Tut1b) as
    ///                              CHANGELEVEL would (online-client level-follow test; not a game path)
    ///   -capture                   render the views and the UI into textures (1280×720) instead of the screen; -screenshot /
    ///                              -shotat / -shotticks then write those (works in a -batchmode player, which has no
    ///                              window: nothing to take focus) — automation evidence of menus and levels
    ///   -settings file             settings file to use (default: persistentDataPath\settings.json)
    ///   -savedir dir               save slots directory (default: persistentDataPath\saves)
    ///   -debughud                  show the developer overlay (status line, per-player readout)
    ///   -book [page]               open the HP1 book at once (single player; page e.g. MAIN, SLOT, OPTIONS; default: splash)
    ///   -launcher screen           our launcher at a screen: grid | bottom | pick:&lt;id&gt; | modes:&lt;id&gt; | start:&lt;id&gt;[:n] |
    ///                              levels:&lt;id&gt;[:n] | data:&lt;id&gt; | quit (automation)
    ///   -nodata                    behave as if no game data were located (no HP1 search, saved locations ignored; automation)
    ///   -launcherart dir           the launcher's art folder (default: LauncherArt next to the player exe)
    ///   -mute                      no sound at all (AudioListener.volume held at 0, HPRemake.Content.AudioMute; whatever the
    ///                              settings' volumes). Owner rule: every automated run passes it; editor test runs mute themselves
    /// Start: our launcher (GameUi.ShowLauncher) → the original HP1 book (BookHost, docs/specs/front-end.md) → the game.
    /// Display: players launched by our tools always pass -screen-fullscreen 0 (owner rule: windowed only).
    /// </summary>
    public sealed partial class GameApp : MonoBehaviour
    {
        public GameSession Session { get; private set; }
        public GameUi Ui { get; private set; }
        /// <summary>The online session and its lobby (not the original).</summary>
        public NetLobby Lobby { get; private set; }
        /// <summary>The original HP1 book menu (front end).</summary>
        public BookHost Book { get; private set; }
        /// <summary>HP2's in-game and main menu pages (owner feedback L8).</summary>
        public Hp2MenuHost Hp2Menu { get; private set; }
        /// <summary>Experimental PvP duel flow (H2.11, not the original).</summary>
        public PvpFlow Pvp { get; private set; }
        /// <summary>The original's loading parchment (HPConsole.DrawLevelInfo) over everything but our menus.</summary>
        public LevelInfoScreen LevelInfo { get; private set; }
        /// <summary>The current game was started from the book (Esc opens its report page; its main page ends the game).</summary>
        public bool BookGame { get; private set; }
        /// <summary>Tests: render the UI into textures as with -capture (set before Start).</summary>
        public bool CaptureOverride;
        /// <summary>Tests: save slots in this directory instead of the user's (book and sessions).</summary>
        public string SaveDirOverride;
        int _pendingLoad = -1, _pendingSelected = int.MinValue;
        SaveStore _saves;

        /// <summary>The save slots (-savedir, else persistentDataPath\saves), as the sessions use them.</summary>
        public SaveStore Saves
        {
            get
            {
                if (Session != null) return Session.Saves;
                if (_saves != null) return _saves;
                var a = Environment.GetCommandLineArgs();
                string dir = null;
                for (int i = 0; i + 1 < a.Length; i++) if (a[i].Equals("-savedir", StringComparison.OrdinalIgnoreCase)) dir = a[i + 1];
                return _saves = new SaveStore(SaveDirOverride ?? dir ?? Path.Combine(Application.persistentDataPath, "saves"));
            }
        }
        float _lobbyStartAt = -1;
        bool _capture;
        const int CaptureW = 1280, CaptureH = 720;
        bool _autoReady;
        public string Map = "Lev_Tut1";

        readonly System.Collections.Generic.List<Gamepad> _autoPads = new System.Collections.Generic.List<Gamepad>();
        float _autoT;
        string _statusLog;
        float _nextLog;
        float _exitAt = -1;
        string _shot;
        string _shotBase;
        readonly System.Collections.Generic.List<float> _shotAt = new System.Collections.Generic.List<float>();
        readonly System.Collections.Generic.List<int> _shotTicks = new System.Collections.Generic.List<int>();
        float _travelAt = -1;
        int _travelAtTick = -1;

        /// <summary>The tick the screen shows: host/offline the simulation tick, client the interpolated network tick.</summary>
        int ShownTick => Session == null ? -1 : Session.Role == NetRole.Client
            ? (double.IsNaN(Session.ClientPoses.Buffer.RenderTick) ? -1 : (int)Math.Floor(Session.ClientPoses.Buffer.RenderTick))
            : Session.Role == NetRole.Host ? Session.NetTick : Session.Sim?.Tick ?? -1;
        string _travelMap = "Lev_Tut1b";
        readonly System.Collections.Generic.List<(float t, string map)> _travelChain = new System.Collections.Generic.List<(float t, string map)>();

        /// <summary>
        /// True when the game shell owns the session: -game/-host/-join/-local, or a standalone player started without
        /// a tool switch (-browser, -tour*, -sweep) — so double-clicking the build opens the game's main menu.
        /// </summary>
        public static bool HasGameArgs(string[] args)
        {
            static bool Has(string[] a, string n) => a.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (Has(args, "-game") || Has(args, "-host") || Has(args, "-join") || Has(args, "-local")) return true;
            if (Application.isEditor) return false;
            return !Has(args, "-browser") && !Has(args, "-sweep") && !args.Any(x => x.StartsWith("-tour", StringComparison.OrdinalIgnoreCase));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!HasGameArgs(Environment.GetCommandLineArgs())) return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.StartsWith("InitTestScene")) return;
            if (FindFirstObjectByType<GameApp>() != null) return;
            new GameObject("HP Remake Game").AddComponent<GameApp>();
        }

        static int _staleCodecsLogged;

        /// <summary>PERF round 4: names a generated snapshot codec found stale (its class's fields changed since it was
        /// generated: the class uses the compiled/reflection codec) once, with the class's field list.</summary>
        static void LogStaleCodecs()
        {
            var stale = HP.Sim.Snapshot.StaleGeneratedCodecs;
            for (; _staleCodecsLogged < stale.Count; _staleCodecsLogged++)
            {
                var t = stale[_staleCodecsLogged];
                Debug.LogWarning($"[Snapshot] generated codec of {t.FullName} is stale (regenerate SnapshotCodecs.g.cs); fields: " +
                    string.Join(" ", HP.Sim.Snapshot.LayoutFields(t).Select(f => f.DeclaringType.Name + "." + f.Name + ":" + f.FieldType.Name)));
            }
        }

        static string Arg(string[] a, string name)
        {
            for (int i = 0; i < a.Length; i++)
                if (a[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                    return i + 1 < a.Length && !a[i + 1].StartsWith("-") ? a[i + 1] : "";
            return null;
        }

        const string QuidUnlockedKey = "HP1.FEQuidMatchPage.unlocked";

        void Start()
        {
            var a = Environment.GetCommandLineArgs();
            Application.wantsToQuit += WantsToQuit;
            // Not the original (tooling, owner rule 2026-11-13): -mute (also applied before the first scene, AudioMute).
            if (Arg(a, "-mute") != null) HPRemake.Content.AudioMute.SetMuted(true);
            SettingsService.Ensure();
            _noMenuListenerFix = Arg(a, "-nomenulistenerfix") != null;   // K3 probe: reproduce the bug (automation only)
            EnsureMenuListener();
            // Not the original (launcher, owner 2026-11-13): the HP1 folder chosen on the launcher's data screen; -nodata
            // (automation) runs the launcher as on a machine without any game data.
            if (Arg(a, "-nodata") != null) { HPRemake.Content.GameContentSource.DisableDiscovery(); LauncherCatalog.NoData = true; }
            else if (SettingsService.Instance != null && LauncherCatalog.SavedPaths(SettingsService.Instance.Current).TryGetValue("hp1pc", out var hp1Dir))
                HPRemake.Content.GameContentSource.ConfiguredHp1Root = hp1Dir;
            if (Arg(a, "-nodata") == null && SettingsService.Instance != null && LauncherCatalog.SavedPaths(SettingsService.Instance.Current).TryGetValue("hp2pc", out var hp2Dir))
                HPRemake.Content.GameContentSource.ConfiguredHp2Root = hp2Dir;
            if (Arg(a, "-nodata") == null && SettingsService.Instance != null && LauncherCatalog.SavedPaths(SettingsService.Instance.Current).TryGetValue("hp3pc", out var hp3Dir))
                HPRemake.Content.GameContentSource.ConfiguredHp3Root = hp3Dir;
            // FEQuidMatchPage.unlocked is a globalconfig value (the original's user ini): kept in PlayerPrefs here.
            var league = HP.Game.HP1.Quidditch.QuidLeague.Default;
            league.Unlocked = Math.Max(league.Unlocked, PlayerPrefs.GetInt(QuidUnlockedKey, 0));
            league.SaveConfig = v => { PlayerPrefs.SetInt(QuidUnlockedKey, v); PlayerPrefs.Save(); };
            _capture =Arg(a, "-capture") != null || CaptureOverride;
            _autoSkipCuts = Array.Exists(a, x => string.Equals(x, "-autoskipcuts", StringComparison.OrdinalIgnoreCase));
            _autoIdle = Array.Exists(a, x => string.Equals(x, "-autoidle", StringComparison.OrdinalIgnoreCase));
            _autoStopGo = Array.Exists(a, x => string.Equals(x, "-autostopgo", StringComparison.OrdinalIgnoreCase));
            _autoCast = Array.Exists(a, x => string.Equals(x, "-autocast", StringComparison.OrdinalIgnoreCase));
            _autoStrafe = Array.Exists(a, x => string.Equals(x, "-autostrafe", StringComparison.OrdinalIgnoreCase));
            if (Arg(a, "-animlog") is string al && al.Length > 0)
            {
                _animLog = new StreamWriter(al, false);
                int lastFrame = -1;
                PlayerView.Placed += _ => { if (Time.frameCount != lastFrame) { lastFrame = Time.frameCount; LogAnimations(); } };
            }
            // H3.CHK tooling: -animlogall <file> (every drawn mesh actor's simulated and drawn animation, every 6th frame),
            // -soundlog <file> (every sound event the audio presenter handled, with its result), -hp3state <GStateNNN>
            // (an HP3 map started at that point of the story, as the route tests load it).
            if (Arg(a, "-animlogall") is string ala && ala.Length > 0)
            {
                _animLogAll = new StreamWriter(ala, false);
                _animLogAll.WriteLine("frame,tick,id,class,name,simseq,simframe,simrate,drawnseq,drawntime,source,x,y,z,hidden");
                int lastFrame = -1;
                PlayerView.Placed += _ => { if (Time.frameCount != lastFrame) { lastFrame = Time.frameCount; LogAllAnimations(); } };
            }
            _soundLog = Arg(a, "-soundlog");
            if (!string.IsNullOrEmpty(_soundLog)) File.WriteAllText(_soundLog, "tick,actor,sound,slot,nooverride,volume,radius,result" + Environment.NewLine);
            Hp3StateOverride = Arg(a, "-hp3state");
            // M4.7 test tooling: -predict on|off overrides the OnlinePrediction setting; -netsim oneway,jitter,loss% puts Unity
            // Transport's simulator on this process's end of the link.
            if (Arg(a, "-predict") is string pr && pr.Length > 0) GameSession.PredictionOverride = !pr.Equals("off", StringComparison.OrdinalIgnoreCase) && pr != "0";
            if (Arg(a, "-netsim") is string ns && LinkConditions.TryParse(ns, out var lc)) NetSession.DefaultLink = lc;
            // M4.11 (IL2CPP player): System.Linq.Expressions cannot generate code under IL2CPP and Compile() silently falls back
            // to its interpreter, which made every snapshot save/restore (prediction replay, seeds, sets, saves) slower than in
            // Mono. The IL2CPP player uses HP.Sim's reflection codec instead (same bytes). -snapcodec compiled|reflect overrides.
#if ENABLE_IL2CPP
            HP.Sim.Snapshot.UseCompiledCodecs = false;
#endif
            if (Arg(a, "-snapcodec") is string sc && sc.Length > 0) HP.Sim.Snapshot.UseCompiledCodecs = !sc.Equals("reflect", StringComparison.OrdinalIgnoreCase);
            // PERF round 4: the generated per-class codecs (HP.Sim, HP1) come first wherever they exist; -nogencodecs turns
            // them off (measurement, the pre-round-4 path).
            if (Array.IndexOf(a, "-nogencodecs") >= 0) HP.Sim.Snapshot.UseGeneratedCodecs = false;
            Debug.Log($"[GameApp] snapshot codecs: {(HP.Sim.Snapshot.UseGeneratedCodecs ? "generated where present, else " : "")}{(HP.Sim.Snapshot.UseCompiledCodecs ? "compiled" : "reflection")}");
            Ui = GameUi.Create(transform, _capture, CaptureW, CaptureH);
            Ui.DebugOverlay = Arg(a, "-debughud") != null;
            Ui.PlayLocal = () => StartSession(new SessionOptions { Map = Map });
            Ui.PlayMap = m => StartSession(new SessionOptions { Map = m });
            Ui.PlayChosenLevel = StartChosenLevel;
            Ui.PlayHp2Story = n => StartHp2Level("PrivetDr", n, false);
            Lobby = NetLobby.Create(transform);
            Lobby.LocalName = SettingsService.Instance != null ? SettingsService.Instance.Current.PlayerName : "";
            Lobby.ConfigureSession = ConfigureOnline;
            Lobby.SessionChanged += OnLobbySession;
            Lobby.Changed += OnLobbyChanged;
            Lobby.Failed += reason => { if (_wasClient) Ui.ShowJoin(reason); else Ui.ShowNotice(reason); };
            Ui.Lobby = Lobby;
            Ui.Host = (port, game) => HostLobby(port, false, game switch
            {
                "hp3pc" => Unreal.Formats.Core.GameId.HP3,
                "hp2pc" => Unreal.Formats.Core.GameId.HP2,
                _ => Unreal.Formats.Core.GameId.HP1
            });
            Ui.Join = (addr, port) => JoinLobby(addr, port);
            Ui.LeaveSession = () => { string game = _ps1 != null ? _ps1Game : SessionGame; Lobby.Leave(""); EndSession(); BookGame = false; Book?.CloseAll(); ReturnToLauncher(game); };
            Ui.Quit = Quit;
            Book = BookHost.Create(this, Ui);
            Hp2Menu = Hp2MenuHost.Create(this, Ui);
            // U1: the launcher's per-game start screens (slots, extras, title art and music) instead of the main menus.
            Games = new LauncherGames(this);
            Ui.FrontEnd = Games;
            Ui.OriginalMenuFlow = () => OriginalMainMenu;
            _forceOriginalMenu = Arg(a, "-book") != null || Arg(a, "-newgameprobe") != null;
            // Experimental PvP duel (H2.11, not the original): Pvp/PvpFlow.cs.
            Pvp = PvpFlow.Create(this);
            Ui.PlayHp2Menu = n => { Ui.CloseMenu(); if (Hp2Menu == null || !Hp2Menu.OpenMain(n)) StartHp2Level("PrivetDr", n, false); };
            Ui.BookOpen = () => Book != null && Book.IsOpen;
            Ui.PsxPlaying = () => _ps1 != null;
            LevelInfo = LevelInfoScreen.Create(this, Ui);
            Ui.PlayBook = PlayBook;
            // U1 (step 7): the host picks new game / a slot on the launcher's slot page, not in the book's main menu (the
            // book only plays story book 3 of a new game); the developer toggle keeps the original walk through the book.
            Ui.HostStart = () => { if (OriginalMainMenu) HostEnterBook(); else Ui.ShowLauncherSlots("hp1pc", Lobby.LocalSeats, GameUi.SlotMode.Online); };
            // Not the original (cheats, owner 2026-11-13): a cheat that changes the level closes the in-game book too.
            Ui.ResumeGame = () => { var bk = Book.Book; if (Book.IsOpen && bk != null && bk.bGamePlaying) bk.CloseBook(); };
            Ui.GameMenu = () =>
            {
                // HP2 (owner feedback L8): Esc opens HP2's own in-game page (FEBook.EscFromConsole → FEInGamePage).
                if (Session != null && Session.Options.IsHp2 && Session.Role != NetRole.Client && Hp2Menu != null)
                    return Hp2Menu.IsOpen || Hp2Menu.OpenInGame(Session);
                // H3.11 round 4: HP3's Esc opens its own in-game menu (Tab_Stats: the objective, Return to Game, Exit Game).
                if (Session != null && Session.Options.IsHp3 && Session.Role == NetRole.Offline) return Ui.ShowHp3Pause();
                if (!BookGame || Session == null || Session.Role == NetRole.Client || Book.Console == null) return false;
                Book.EscFromGame();
                return true;
            };

            Map = Arg(a, "-map") is string m && m.Length > 0 ? m : Map;
            _statusLog = Arg(a, "-statuslog");
            // PERF round 4 (measurement): step every animated texture, drawn or not (the pre-round-4 behaviour).
            if (Array.IndexOf(a, "-proctexall") >= 0) HPRemake.Content.ProceduralTextures.OnlyDrawn = false;
            // Test tooling (hp1net, host camera jitter): one line per rendered frame and local view — the camera's
            // position (UU) and the followed pawn's — so per-frame vertical jitter can be measured in a two-process run.
            if (Arg(a, "-camlog") is string cl && cl.Length > 0) { _camLog = new StreamWriter(cl, false) { AutoFlush = false }; PlayerView.Placed += LogCamera; }
            _shot = Arg(a, "-screenshot");
            _shotBase = _shot;
            if (Arg(a, "-exitafter") is string ex && float.TryParse(ex, NumberStyles.Float, CultureInfo.InvariantCulture, out var secs)) _exitAt = secs;
            if (Arg(a, "-travelattick") is string tat && int.TryParse(tat, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tatk)) _travelAtTick = tatk;
            if (Arg(a, "-shotticks") is string st)
                foreach (var t in st.Split(','))
                    if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tk)) _shotTicks.Add(tk);
            if (Arg(a, "-shotat") is string sa)
                foreach (var t in sa.Split(','))
                    if (float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var ts)) _shotAt.Add(ts);
            for (int i = 0; i < a.Length; i++)
                if (a[i].Equals("-travelafter", StringComparison.OrdinalIgnoreCase) && i + 1 < a.Length &&
                    float.TryParse(a[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var tt))
                {
                    // O2 round 3 (tooling): repeated -travelafter t map → a chain of host travels, earliest first.
                    string tm = i + 2 < a.Length && !a[i + 2].StartsWith("-") ? a[i + 2] : _travelMap;
                    if (_travelAt < 0) { _travelAt = tt; _travelMap = tm; }
                    else _travelChain.Add((tt, tm));
                }
            _travelChain.Sort((x, y) => x.t.CompareTo(y.t));

            string host = Arg(a, "-host"), hostLobby = Arg(a, "-hostlobby"), join = Arg(a, "-join");
            if (Arg(a, "-lobbystart") is string ls && float.TryParse(ls, NumberStyles.Float, CultureInfo.InvariantCulture, out var lsv)) _lobbyStartAt = lsv;
            _autoReady = Arg(a, "-ready") != null;
            Ui.HostMap = Map;
            if (host != null || hostLobby != null)
                HostLobby(ushort.TryParse(host ?? hostLobby, out var hp) ? hp : GameUi.DefaultPort, host != null,
                    IsHp3Arg(a) ? Unreal.Formats.Core.GameId.HP3
                    : IsHp2Arg(a) ? Unreal.Formats.Core.GameId.HP2 : Unreal.Formats.Core.GameId.HP1, Arg(a, "-map"));
            else if (join != null) JoinLobby(join.Length > 0 ? join : "127.0.0.1", GameUi.DefaultPort);
            else if (Arg(a, "-local") != null && IsPs1Arg(a)) StartPs1Level(Arg(a, "-map"), Arg(a, "-game").ToLowerInvariant());
            else if (Arg(a, "-local") != null && IsHp3Arg(a)) StartHp3Level(Map, Arg(a, "-players") is string pl3 && int.TryParse(pl3, out var pn3) ? pn3 : 1);
            // Automation (experimental PvP duel, H2.11): -pvplocal <arena> (local split-screen), -pvphost <arena> [-port n] (host).
            else if (Arg(a, "-pvplocal") is string pvl && pvl.Length > 0) Pvp.StartLocal(pvl);
            else if (Arg(a, "-pvphost") is string pvh && pvh.Length > 0) Pvp.HostOnline(pvh, Arg(a, "-port") is string pp && ushort.TryParse(pp, out var ppn) ? ppn : GameUi.DefaultPort, _lobbyStartAt > 0f ? false : true);
            else if (Arg(a, "-local") != null && IsHp2Arg(a)) StartHp2Level(Map, Arg(a, "-players") is string pl && int.TryParse(pl, out var pn) ? pn : 1, true);
            // Automation (M4.13 release pass, GameApp.Kbm.cs): -chooselevel <map> [-players n] starts a level exactly as our
            // level select does (StartChosenLevel); -listlevels <file> writes the HP1 level select's maps and quits.
            else if (Arg(a, "-chooselevel") is string chl && chl.Length > 0) { Ui.LevelGame = "hp1pc"; StartChosenLevel(chl, Arg(a, "-players") is string clp && int.TryParse(clp, out var cpn) ? cpn : 1); }
            else if (Arg(a, "-listlevels") is string lsf && lsf.Length > 0) { WriteLevelList(lsf); Quit(); }
            else if (Arg(a, "-local") != null) StartSession(new SessionOptions { Map = Map });
            else if (Arg(a, "-book") is string bp) { PlayBook(1); if (bp.Length > 0) Book.Book?.ChangePageNamed(bp); }
            else if (Arg(a, "-launcher") is string lp) Ui.ShowLauncherScreen(lp);
            else Ui.ShowLauncher();
            // Automation (K3): launcher → Enter main menu → New Game, logging the book's audio (NewGameAudioProbe).
            if (Arg(a, "-newgameprobe") is string ngp && ngp.Length > 0)
            {
                var probe = gameObject.AddComponent<NewGameAudioProbe>();
                probe.App = this;
                probe.LogFile = ngp;
                if (Arg(a, "-probeaftergame") != null) probe.AfterGame();
            }
        }

        bool _wasClient;

        /// <summary>Hosts online co-op: the lobby screen, or (<paramref name="startNow"/>) straight into the level.</summary>
        public void HostLobby(ushort port, bool startNow, Unreal.Formats.Core.GameId game = Unreal.Formats.Core.GameId.HP1, string map = null)
        {
            EndSession();
            _wasClient = false;
            BookGame = false;
            Book?.CloseAll();
            if (game == Unreal.Formats.Core.GameId.HP3 && GameContentSource.SharedHp3 == null)
            {
                Ui.ShowStart("hp3pc", 1, "Set the HP3 game data folder in the launcher before hosting.");
                return;
            }
            if (!Lobby.Host(port, string.IsNullOrEmpty(map) ? null : map, game)) { Ui.ShowMainMenu(); Ui.ShowNotice(Lobby.Notice); return; }
            if (startNow) Lobby.StartGame(); else Ui.ShowLobby();
        }

        /// <summary>Joins a host. A failure never starts a session: the join page comes back with the reason.</summary>
        public void JoinLobby(string address, ushort port)
        {
            EndSession();
            _wasClient = true;
            if (!Lobby.Join(address, port)) { Ui.ShowJoin(Lobby.Notice); return; }
            Ui.ShowConnecting(Lobby.Address);
        }

        void OnLobbySession(GameSession s)
        {
            Session = s;
            if (s != null && SaveDirOverride != null) s.Saves = new SaveStore(SaveDirOverride);
            Ui.AttachSession(s);
            if (s != null) Ui.CloseMenu();
        }

        LobbyPhase _shownPhase = LobbyPhase.Idle;
        string _shownNotice = "";

        void OnLobbyChanged()
        {
            var phase = Lobby.Phase;
            if (phase == LobbyPhase.Lobby)
            {
                // The host walking the book keeps the book on screen (the lobby page comes back when it leaves the book).
                if (!(Lobby.IsHost && Book != null && Book.IsOpen)) Ui.RefreshLobby();   // UI1: keeps a page the host opened from the lobby
                if (_autoReady && Lobby.IsClient && !Lobby.LocalReady) Lobby.SetReady(true);
            }
            else if (phase == LobbyPhase.InGame && _shownPhase != LobbyPhase.InGame && Ui.CurrentPage == GameUi.LobbyPage) Ui.CloseMenu();
            _shownPhase = phase;
            // In a level the lobby's notices ("… joined", "… left") use the session's message line.
            if (Session != null && Lobby.Notice != _shownNotice) Session.Message = Lobby.Notice;
            _shownNotice = Lobby.Notice;
        }

        /// <summary>Options of the online level sessions (the lobby creates them).</summary>
        void ConfigureOnline(SessionOptions opt)
        {
            ApplyAutomation(opt);
            opt.AutoSaves = true;
            Pvp?.ConfigureOnline(opt);   // experimental PvP duel (H2.11): the host's arena session
            if (_pendingSelected != int.MinValue && opt.Role == NetRole.Host) { opt.SelectedSlot = _pendingSelected; _pendingSelected = int.MinValue; }
        }

        // ============================================================================================ the HP1 book (front end)

        /// <summary>Launcher Play: the book with this many local players (1 = single player).</summary>
        public void PlayBook(int localPlayers)
        {
            Lobby.Leave("");
            EndSession();
            BookGame = false;
            Ui.CloseMenu();
            Book.LocalPlayers = Mathf.Clamp(localPlayers, 1, LocalPlayerManager.MaxPlayers);
            Book.OpenFromLauncher();
        }

        /// <summary>Host's lobby Start: the host walks the book; the guests wait (LobbyStateMessage.HostInBook).</summary>
        public void HostEnterBook()
        {
            if (!Lobby.IsHost) return;
            Lobby.SetHostInBook(true);
            Ui.CloseMenu();
            Book.LocalPlayers = Lobby.LocalSeats;
            Book.OpenFromLauncher();
        }

        /// <summary>
        /// The book runs a level (new game: Lev_Tut1 after story book 3; level select) or opens a slot (load: the save's
        /// level, then its snapshot). Offline a session with the launcher's local player count; online the lobby starts
        /// the level for everyone (late joiners follow as before). <paramref name="selectedSlot"/> = FESlotPage.nSelectedSlot.
        /// </summary>
        public void StartGameFromBook(string map, int selectedSlot, int loadSlot)
        {
            _pendingLoad = loadSlot;
            BookGame = true;
            if (Lobby.IsHost)
            {
                _pendingSelected = selectedSlot;
                if (Lobby.Phase == LobbyPhase.InGame) Lobby.BackToLobby();
                Lobby.SetHostInBook(false);
                Lobby.SetMap(map);
                Lobby.StartGame();
                return;
            }
            int n = Book.LocalPlayers;
            bool kb = Keyboard.current != null; // without a keyboard (e.g. a pad-only machine) the first gamepad is player 1
            var opt = new SessionOptions { Map = map, MaxLocalPlayers = n, ReservedLocalPlayers = n, SelectedSlot = selectedSlot, AutoJoinKeyboard = kb,
                                           JoinGamepads = Gamepad.all.Take(Mathf.Max(0, kb ? n - 1 : n)).ToArray() };
            StartSession(opt);
            BookGame = true;
            Book.Console?.LevelStarted();
        }

        // ============================================================================================ level overlay (G3)

        string _chosenLevel;
        float _chosenUntil;
        int _chosenApplied;

        /// <summary>
        /// **Not the original (modern option, owner G3):** F10 opens/closes our level overlay over the launcher, the book
        /// and the game (online clients: the host chooses). F10 is unbound in HP1 (DefUser.ini).
        /// </summary>
        void LevelOverlayKey()
        {
            var kb = Keyboard.current;
            if (kb == null || !kb.f10Key.wasPressedThisFrame) return;
            if (Ui.LevelOverlayOpen) { Ui.Back(); return; }
            if (Lobby.IsClient || (Session != null && Session.Role == NetRole.Client)) return;
            if (Ui.MenuVisible && !Ui.IsLauncherScreen && Ui.CurrentPage != GameUi.LobbyPage && Ui.CurrentPage != "") return; // another menu page is open
            int players = Lobby.IsHost ? Lobby.LocalSeats
                        : Session != null ? Mathf.Max(Book.LocalPlayers, Session.Locals.Players.Count) : Book.LocalPlayers;
            string from = Ui.CurrentPage, fromGame = Ui.LauncherGame;
            Ui.LevelGame = Lobby.IsHost ? GameUi.LobbyGameId(Lobby.State.Game)
                         : Session != null ? (Session.Options.IsHp3 ? "hp3pc" : Session.Options.IsHp2 ? "hp2pc" : "hp1pc")
                         : fromGame == "hp2pc" || fromGame == "hp3pc" ? fromGame : "hp1pc";
            bool fromLauncher = Ui.IsLauncherScreen;
            int startPlayers = Ui.LauncherStartPlayers;
            if (fromLauncher && from == GameUi.LauncherStartPage) players = startPlayers;
            Ui.ShowLevels(() =>
            {
                if (fromLauncher && from == GameUi.LauncherStartPage && fromGame != null) Ui.ShowStart(fromGame, startPlayers);
                else if (fromLauncher && from == GameUi.LauncherModesPage && fromGame != null) Ui.ShowGameModes(fromGame);
                else if (fromLauncher) Ui.ShowLauncher();
                else if (from == GameUi.LobbyPage) Ui.ShowLobby();
                else Ui.CloseMenu();
            }, players, Lobby.IsHost);
        }

        /// <summary>
        /// **Not the original (modern option, owner G3):** starts <paramref name="map"/> from our level overlay. Offline: a
        /// book game with <paramref name="players"/> local players (players 2/3 seated without devices if needed), selected
        /// slot 9 as the original's debug level select (HPMenu.FELevSelectPage.Notify → SetSelectedSlot(9)). Online host:
        /// the lobby starts the level for everyone. The travel values are set once the players are in
        /// (<see cref="ApplyChosenLevelTravel"/>).
        /// </summary>
        public void StartChosenLevel(string map, int players)
        {
            if (string.IsNullOrEmpty(map) || Lobby.IsClient) return;
            if (Lobby.IsHost && Lobby.State.Game != LobbyGame.HP1)
            {
                Ui.CloseMenu();
                if (Lobby.Phase == LobbyPhase.InGame) Lobby.BackToLobby();
                Lobby.SetMap(map);
                Lobby.StartGame();
                return;
            }
            if (Ui.LevelGame == "hp2pc") { StartHp2Level(map, players, true); return; }
            if (Ui.LevelGame == "hp3pc") { StartHp3Level(map, players); return; }
            if (Ui.LevelGame == "hp1ps1" || Ui.LevelGame == "hp2ps1") { StartPs1Level(map, Ui.LevelGame); return; }
            Ui.CloseMenu();
            _chosenLevel = map;
            _chosenUntil = float.MaxValue;
            _chosenApplied = 0;
            if (!Lobby.IsHost)
            {
                Book.LocalPlayers = Mathf.Clamp(players, 1, LocalPlayerManager.MaxPlayers);
                // The game's Esc opens the HP1 book's report page: a book console exists for the game (the book closed).
                if (Book.Console == null) Book.OpenFromLauncher("MAIN");
            }
            var b = Book.Book;
            if (b != null)
            {
                b.bCameFromStoryBook = false;
                if (Book.IsOpen) { b.ChangePageNamed("MAIN"); b.CloseBook(); }
                // After the page change: FEBook.ChangePage(MainPage) clears bGamePlaying, and without it Esc on the report
                // page went "back" to the main page, which ends the game (owner feedback 2026-11-13, 1: no way back into it).
                b.bCameFromStoryBook = false;
                b.bGamePlaying = true;
            }
            StartGameFromBook(map, 9, -1);
        }

        HPRemake.Psx.PsxScene _ps1;
        string _ps1AudioLog;
        float _ps1AudioLogAt;

        /// <summary>P1.3 round 6: -ps1audiolog, twice per second (time, tick, level, voice stats).</summary>
        void LogPs1Audio()
        {
            if (_ps1AudioLog == null || _ps1 == null || _ps1.Audio == null || Time.unscaledTime < _ps1AudioLogAt) return;
            _ps1AudioLogAt = Time.unscaledTime + 0.5f;
            try { System.IO.File.AppendAllText(_ps1AudioLog, $"{Time.unscaledTime:F1}s tick {_ps1.Vm?.Tick} {_ps1.WadName} {_ps1.Audio.Stats()}\n"); }
            catch (Exception e) { Debug.LogWarning("[Game] ps1audiolog: " + e.Message); _ps1AudioLog = null; }
        }

        /// <summary>Automation: -game hp1ps1 (with -local / -map T1L1M001) runs the PS1 Philosopher's Stone.</summary>
        static bool IsPs1Arg(string[] a) => Arg(a, "-game") is string g && (g.Equals("hp1ps1", StringComparison.OrdinalIgnoreCase) || g.Equals("hp2ps1", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// **Not the original (P1.1, PS1 groundwork):** plays a HP1 PS1 map (T?L?M???) from the owner's disc image on the
        /// strat VM (<see cref="HPRemake.Psx.PsxScene"/>). Esc opens the pause menu.
        /// </summary>
        public void StartPs1Level(string map, string game = "hp1ps1")
        {
            Lobby.Leave("");
            EndSession();
            Ui.CloseMenu();
            BookGame = false;
            Book?.CloseAll();
            if (_ps1 != null) Destroy(_ps1.gameObject);
            var g = HPRemake.Game.LauncherCatalog.Find(game);
            var go = new GameObject("PS1 level");
            go.transform.SetParent(transform, false);
            _ps1 = go.AddComponent<HPRemake.Psx.PsxScene>();
            _ps1.PauseActive = () => Ui.MenuVisible;
            _ps1.DiscPath = HPRemake.Game.LauncherCatalog.DataLocation(g, SettingsService.Instance?.Current);
            _ps1.Game = game == "hp2ps1" ? global::Psx.Formats.Strat.PsxGame.HP2 : global::Psx.Formats.Strat.PsxGame.HP1;
            string m = string.IsNullOrEmpty(map) || !map.StartsWith("T", StringComparison.OrdinalIgnoreCase) ? "T1L1M007" : map.ToUpperInvariant();
            _ps1.WadName = m + ".WAD";
            if (m.Length == 8) { _ps1.T = m[1] - '0'; _ps1.L = m[3] - '0'; _ps1.M = int.Parse(m.Substring(5)); }
            if (Arg(Environment.GetCommandLineArgs(), "-ps1pad") is string pad && uint.TryParse(pad, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits)) _ps1.AutoPad = bits;
            // U2: the game's own settings section: its render mode (kept between runs) and its pad bindings.
            var ps1Settings = SettingsService.Instance?.Current.Ps1(game);
            if (ps1Settings != null) _ps1.Mode = ps1Settings.RenderMode;
            _ps1.Controls = new HPRemake.Psx.PsxControls();
            _ps1.Controls.LoadOverrides(ps1Settings?.Controls.Player1);
            _ps1.Controls.Enable();
            _ps1.ModeChangedByKey = mode => SettingsService.Instance?.Set(x => { var sec = x.Ps1(game); if (sec != null) sec.RenderMode = mode; });
            if (Arg(Environment.GetCommandLineArgs(), "-ps1modern") != null) _ps1.Mode = HPRemake.Psx.PsxRenderMode.Modern;
            // P1.3 round 6 automation: -ps1autopilot "x,z[,w..][,p..];..." drives the player (PsxAutopilot, not the original);
            // -ps1audiolog file appends the voice stats (PsxAudio.Stats) twice per second
            if (Arg(Environment.GetCommandLineArgs(), "-ps1autopilot") is string apArg) _ps1.Autopilot = new global::Psx.Vm.PsxAutopilot(apArg.Split(';'));
            _ps1AudioLog = Arg(Environment.GetCommandLineArgs(), "-ps1audiolog");
            SettingsService.Instance?.Set(x => x.LastPlayedGame = game);
            _ps1Game = game;
            Games?.Ps1Started(_ps1);
        }

        void ExitPs1Level() => LeaveLevelForLauncher();

        /// <summary>U2: bindings changed in the PS1 game's controls page (or applied from another game) reach the running pad.</summary>
        void ApplyPs1Controls()
        {
            if (_ps1 == null || _ps1.Controls == null) return;
            string want = SettingsService.Instance?.Current.Ps1(_ps1Game)?.Controls.Player1 ?? "";
            if (want == _ps1Overrides) return;
            _ps1Overrides = want;
            _ps1.Controls.LoadOverrides(want);
        }

        string _ps1Overrides;

        /// <summary>The PS1 game running (hp1ps1 / hp2ps1).</summary>
        string _ps1Game = "hp1ps1";

        /// <summary>The running PS1 level (null: none).</summary>
        public HPRemake.Psx.PsxScene Ps1 => _ps1;

        /// <summary>Automation: -game hp3 (with -local / -map) runs Prisoner of Azkaban.</summary>
        static bool IsHp3Arg(string[] a) => Arg(a, "-game") is string g && (g.Equals("hp3", StringComparison.OrdinalIgnoreCase) || g.Equals("hp3pc", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// **Not the original (H3.3, the first playable HP3 level):** an offline HP3 session on <paramref name="map"/> with
        /// <paramref name="players"/> local players (co-op 2/3 take Ron/Hermione, H3D1). HP3's front end (GUI.u) is not
        /// ported (H3.9): Esc opens our pause menu.
        /// </summary>
        public void StartHp3Level(string map, int players, int selectedSlot = 0)
        {
            Lobby.Leave("");
            Ui.CloseMenu();
            BookGame = false;
            Book?.CloseAll();
            int n = Mathf.Clamp(players, 1, LocalPlayerManager.MaxPlayers);
            bool kb = Keyboard.current != null;
            var opt = new SessionOptions
            {
                Map = string.IsNullOrEmpty(map) || !map.StartsWith("HP3", StringComparison.OrdinalIgnoreCase) ? "HP3_Adv1Express" : map,
                Game = Unreal.Formats.Core.GameId.HP3,
                SelectedSlot = selectedSlot,
                MaxLocalPlayers = n, ReservedLocalPlayers = n, AutoJoinKeyboard = kb,
                JoinGamepads = Gamepad.all.Take(Mathf.Max(0, kb ? n - 1 : n)).ToArray(),
                Hp3GameState = Hp3StateOverride,   // H3.CHK tooling (-hp3state): the first level only
            };
            Hp3StateOverride = null;
            StartSession(opt);
            SettingsService.Instance?.Set(x => x.LastPlayedGame = "hp3pc");
        }

        /// <summary>Automation: -game hp2 (with -local / -map) runs Chamber of Secrets.</summary>
        static bool IsHp2Arg(string[] a) => Arg(a, "-game") is string g && (g.Equals("hp2", StringComparison.OrdinalIgnoreCase) || g.Equals("hp2pc", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// **Not the original (owner 2026-11-13: the partly ported HP2 playable):** an offline HP2 session on
        /// <paramref name="map"/> with <paramref name="players"/> local players (2/3 seated without devices if needed).
        /// <paramref name="storyValues"/>: the level select's travel values (the game state of the story at that map;
        /// Hp2Simulation.StoryTravelFor), else the map's own defaults (the start of the story). HP2's front end (the book)
        /// is not ported (H2.8): Esc opens our pause menu.
        /// </summary>
        public void StartHp2Level(string map, int players, bool storyValues) => StartHp2Level(map, players, storyValues, Hp2LevelSelectSlot);

        /// <summary>
        /// Not the original (H2 "UI and saves"): the HP2 slot level-select starts save into (as HP1's debug level select uses
        /// slot 9: FELevSelectPage → SetSelectedSlot(9)); the six game slots 0–5 are the slot page's.
        /// </summary>
        public const int Hp2LevelSelectSlot = 9;

        /// <summary>HP2's save slots (offline games): -savedir / the test override, else persistentDataPath\saves-hp2 (GameSession.Saves).</summary>
        public SaveStore Hp2Saves
        {
            get
            {
                if (SaveDirOverride != null) return new SaveStore(SaveDirOverride);
                string dir = Arg(Environment.GetCommandLineArgs(), "-savedir");
                return new SaveStore(!string.IsNullOrEmpty(dir) ? dir : Path.Combine(Application.persistentDataPath, "saves-hp2"));
            }
        }

        /// <summary>
        /// Starts an HP2 level; the game's automatic saves (level start, SavePoints, CutScript SaveGame) write
        /// <paramref name="selectedSlot"/> of HP2's own save folder.
        /// </summary>
        public void StartHp2Level(string map, int players, bool storyValues, int selectedSlot) => StartHp2Level(map, players, storyValues, selectedSlot, false);

        /// <summary>As above; <paramref name="pvp"/>: the arena as an experimental PvP duel (H2.11, not the original; no saves).</summary>
        public void StartHp2Level(string map, int players, bool storyValues, int selectedSlot, bool pvp)
        {
            Lobby.Leave("");
            Ui.CloseMenu();
            BookGame = false;
            Book?.CloseAll();
            int n = Mathf.Clamp(players, 1, LocalPlayerManager.MaxPlayers);
            bool kb = Keyboard.current != null;
            // A level-select entry "Map@GSTATEnnn" (a map visited at several points of the story).
            map = Hp2Simulation.SplitStoryEntry(map, out var storyState);
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, Hp2StoryValues = storyValues, Hp2StoryState = storyState,
                MaxLocalPlayers = n, ReservedLocalPlayers = n, AutoJoinKeyboard = kb, SelectedSlot = selectedSlot,
                JoinGamepads = Gamepad.all.Take(Mathf.Max(0, kb ? n - 1 : n)).ToArray(), Hp2Pvp = pvp,
            };
            StartSession(opt);
            if (pvp && Session != null) Session.Options.AutoSaves = false;
            SettingsService.Instance?.Set(x => x.LastPlayedGame = "hp2pc");
        }

        /// <summary>
        /// Not the original (H2 "UI and saves"; this build has no load page): loads HP2 save slot <paramref name="slot"/> —
        /// a session on the saved level (with the travel it was entered with), then the snapshot; the slot stays selected.
        /// False when the slot is empty or unreadable.
        /// </summary>
        public bool LoadHp2Slot(int slot, int players)
        {
            var head = Hp2Saves.Read(slot, true);
            if (head == null) return false;
            var st = GameSession.Hp2StateOf(head);
            Lobby.Leave("");
            Ui.CloseMenu();
            BookGame = false;
            Book?.CloseAll();
            int n = Mathf.Clamp(players, 1, LocalPlayerManager.MaxPlayers);
            bool kb = Keyboard.current != null;
            var opt = new SessionOptions
            {
                Map = head.Map, Game = Unreal.Formats.Core.GameId.HP2, Hp2StoryValues = false, Hp2Travel = st?.EntryTravel,
                MaxLocalPlayers = n, ReservedLocalPlayers = n, AutoJoinKeyboard = kb, SelectedSlot = slot,
                JoinGamepads = Gamepad.all.Take(Mathf.Max(0, kb ? n - 1 : n)).ToArray(),
            };
            StartSession(opt);
            SettingsService.Instance?.Set(x => x.LastPlayedGame = "hp2pc");
            // The players are seated and no tick has run: the load replaces the level start (no level-start save over the slot).
            return Session != null && Session.LoadFrom(slot);
        }

        /// <summary>
        /// Travel values for a level started from the overlay: what the original's travel carries at that point of the
        /// story (the reference recordings of each chapter set these before a directly loaded map: no stars or beans of the
        /// map yet, lifePotions 50, the house points of the chapter). Lev_Tut1 starts a new game (nothing set). Applied to
        /// every player pawn as players arrive (online guests join after the host), for the first seconds of the level.
        /// </summary>
        void ApplyChosenLevelTravel()
        {
            if (_chosenLevel == null) return;
            var s = Session;
            if (s == null || s.Role == NetRole.Client || s.HPSim == null) return;
            if (!string.Equals(s.Options.Map, _chosenLevel, StringComparison.OrdinalIgnoreCase)) { if (Time.unscaledTime > _chosenUntil) _chosenLevel = null; return; }
            if (_chosenUntil == float.MaxValue) _chosenUntil = Time.unscaledTime + 20f;
            if (Time.unscaledTime > _chosenUntil) { _chosenLevel = null; return; }
            int n = 0;
            for (int i = 0; i < s.Sim.MaxPlayers; i++) if (s.Sim.HasPlayer(i)) n++;
            if (n <= _chosenApplied) return;
            _chosenApplied = n;
            foreach (var cmd in ChosenLevelTravel(_chosenLevel)) s.HPSim.DebugExec(cmd);
            Debug.Log($"[Game] level overlay: {_chosenLevel} started, travel values set for {n} player(s)");
        }

        /// <summary>The overlay's travel values for a map (see <see cref="ApplyChosenLevelTravel"/>).</summary>
        public static List<string> ChosenLevelTravel(string map)
        {
            var c = new List<string>();
            if (string.Equals(map, "Lev_Tut1", StringComparison.OrdinalIgnoreCase)) return c;
            c.Add("set baseHarry numStars 0");
            c.Add("set baseHarry numBeans 0");
            c.Add("set baseHarry lifePotions 50");
            string ch = GameUi.ChapterOf(map);
            int[] hp = ch == "Chapter 2" ? new[] { 50, 50, 72, 30, 43 }
                     : ch == "Chapter 3" ? new[] { 117, 117, 161, 77, 95 }
                     : ch == "Chapter 4" || ch == "Chapter 5" ? new[] { 120, 120, 160, 77, 95 }
                     : null;
            if (hp != null)
            {
                c.Add($"set baseHarry numHousePointsGryffindor {hp[0]}");
                c.Add($"set baseHarry numHousePointsHarry {hp[1]}");
                c.Add($"set baseHarry numHousePointsSlytherin {hp[2]}");
                c.Add($"set baseHarry numHousePointsHufflepuff {hp[3]}");
                c.Add($"set baseHarry numHousePointsRavenclaw {hp[4]}");
            }
            return c;
        }

        /// <summary>WindowConsole.LaunchUWindow/CloseUWindow: a standalone game pauses while the book is open.</summary>
        public void SetGamePaused(bool paused)
        {
            if (Session != null && Session.Role == NetRole.Offline && Session.Runner != null) Session.Runner.Paused = paused;
        }

        /// <summary>HPConsole.DoLevelSave from the book (FESavePage, FESlotPage.SaveSelectedSlot).</summary>
        public void SaveFromBook(int slot)
        {
            if (Session == null || Session.Role == NetRole.Client) return;
            Session.SaveTo(slot, "book", true);
        }

        /// <summary>The book's main page while a game runs (report page → Quit): the game ends.</summary>
        public void EndGameFromBook()
        {
            BookGame = false;
            if (Lobby.IsHost && Lobby.Phase == LobbyPhase.InGame) { Lobby.BackToLobby(); Lobby.SetHostInBook(true); }
            else EndSession();
        }

        /// <summary>
        /// Root.DoQuitGame (main page Exit, report "Quit to launcher"). **Not the original**: the original exits the
        /// program; ours returns to our launcher (online host: to the lobby).
        /// </summary>
        public void QuitFromBook()
        {
            Book.CloseAll();
            BookGame = false;
            if (Lobby.IsHost)
            {
                if (Lobby.Phase == LobbyPhase.InGame) Lobby.BackToLobby();
                Lobby.SetHostInBook(false);
                Ui.ShowLobby();
                return;
            }
            EndSession();
            ReturnToLauncher("hp1pc");
        }

        // ============================================================================================ U1: launcher in place of the main menus

        /// <summary>Automation that drives the original front end (-book, -newgameprobe) keeps its main-menu flow.</summary>
        bool _forceOriginalMenu;

        /// <summary>
        /// U1 developer toggle (GameSettings.OriginalMainMenu, default off): true = the games' original main-menu flow (HP1
        /// book from its splash and main page, HP2's main page); false = the launcher's per-game start screen replaces them
        /// (not the original; docs/analysis/legacy-menus.md §7).
        /// </summary>
        public bool OriginalMainMenu => _forceOriginalMenu || (SettingsService.Instance != null && SettingsService.Instance.Current.OriginalMainMenu);

        /// <summary>The launcher's per-game screens (slots, extras, theming) over this app.</summary>
        public LauncherGames Games { get; private set; }

        /// <summary>
        /// U1: back to the launcher after a game or an extra — the game's start screen (its slots, extras, title art and
        /// music), or the grid in the original-flow developer mode or when the game is unknown.
        /// </summary>
        public void ReturnToLauncher(string game)
        {
            if (OriginalMainMenu || LauncherCatalog.Find(game) == null) { Ui.ShowLauncher(); return; }
            Ui.ShowStart(game, Ui.LauncherStartPlayers);
        }

        /// <summary>
        /// U1: before the launcher starts an HP1 game or extra through the book: offline, any game ends and the book gets
        /// the launcher's local player count; an online host keeps its lobby (the book's level start goes to the lobby).
        /// </summary>
        public void PrepareLauncherStart(int players)
        {
            Ui.CloseMenu();
            if (Lobby.IsHost) { Book.LocalPlayers = Lobby.LocalSeats; return; }
            Lobby.Leave("");
            EndSession();
            BookGame = false;
            Book.LocalPlayers = Mathf.Clamp(players, 1, LocalPlayerManager.MaxPlayers);
        }

        /// <summary>U1: a level asks for the front end (PS1 op 0x201, game-over Quit): the game ends, the launcher's start screen comes back.</summary>
        public void LeaveLevelForLauncher()
        {
            string game = _ps1 != null ? _ps1Game : SessionGame;
            if (_ps1 != null) { Destroy(_ps1.gameObject); _ps1 = null; }
            Lobby.Leave("");
            EndSession();
            BookGame = false;
            Book?.CloseAll();
            ReturnToLauncher(game);
        }

        /// <summary>The game id of the running session ("hp1pc" without one).</summary>
        public string SessionGame => Session == null ? "hp1pc" : Session.Options.IsHp3 ? "hp3pc" : Session.Options.IsHp2 ? "hp2pc" : "hp1pc";

        /// <summary>
        /// U1 step 3: the HP1 book reached its main page with no game running (report Quit, credits end, Quidditch quit, the
        /// splash's end): the game ends and the launcher's HP1 start screen comes back (online host: the lobby page).
        /// </summary>
        public void BookReachedMainPage()
        {
            Book.CloseAll();
            BookGame = false;
            if (Lobby.IsHost)
            {
                if (Lobby.Phase == LobbyPhase.InGame) Lobby.BackToLobby();
                Lobby.SetHostInBook(false);
                Ui.ShowLobby();
                return;
            }
            EndSession();
            ReturnToLauncher("hp1pc");
        }

        /// <summary>The book's main page with a notice (an empty slot was opened).</summary>
        public void ReturnToBookMain(string notice)
        {
            Book.Book?.ChangePageNamed("MAIN");
            if (Session != null) Session.Message = notice;
        }

        void ApplyAutomation(SessionOptions opt)
        {
            if (_capture) { opt.CaptureMode = true; opt.CaptureWidth = CaptureW; opt.CaptureHeight = CaptureH; }
            // Automation: a virtual gamepad is the only local player.
            if (Arg(Environment.GetCommandLineArgs(), "-autoinput") is string auto)
            {
                int n = int.TryParse(auto, out var k) ? Mathf.Clamp(k, 1, 3) : 1;
                // Automation drives virtual pads in windows that may not have focus (host + client side by side):
                // keep them enabled in the background (default: devices are reset/disabled when the app loses focus).
                Application.runInBackground = true;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                while (_autoPads.Count < n) _autoPads.Add(InputSystem.AddDevice<Gamepad>($"HPRemakeAutoPad{_autoPads.Count + 1}"));
                opt.AutoJoinKeyboard = false;
                opt.JoinGamepads = _autoPads.ToArray();
                opt.DisableCutSceneSkip = true; // the pads jump: no skipping (GameSession.Skip)
            }
            // Automation (-hp3runthrough, H3.3 part 6): player 1 plays the shared HP3_Adv1Express run-through script
            // (HP.Game.HP3.Automation.Hp3ExpressRunThrough: teleport to each beat's trigger, aim and cast with the input
            // path); with -screenshot a capture is written at every beat (file_<beat>.png next to it); -exitafter still applies.
            if (Arg(Environment.GetCommandLineArgs(), "-hp3runthrough") != null)
            {
                _runThrough = null;
                opt.ScriptedInput = (tick, slot) =>
                {
                    if (slot != 0 || Session?.Hp3Sim == null) return null;
                    // H3.11: -hp3byinput walks between the beats (Hp3Autopilot) instead of teleporting.
                    if (_runThrough == null) _runThrough = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(Session.Hp3Sim.World, Arg(Environment.GetCommandLineArgs(), "-hp3byinput") != null);
                    if (!(_runThrough.Next() is HP.Sim.DeviceInput d)) return PlayerInputFrame.Neutral;
                    return new PlayerInputFrame
                    {
                        aForward = d.aForward, aStrafe = d.aStrafe, aTurn = d.aTurn, aLookUp = d.aLookUp, aUp = d.aUp,
                        Buttons = (PlayerButtons)(uint)d.Buttons, Pressed = (PlayerButtons)(uint)d.Pressed,
                    };
                };
                opt.DisableCutSceneSkip = true;
            }
            // Automation (-script <file>): player 1 plays an input script (InputScript, the reference launcher's format; tick N
            // = frame fN). HP2 player captures use it to replay a golden recording's keys.
            if (Arg(Environment.GetCommandLineArgs(), "-script") is string sp && File.Exists(sp))
            {
                var script = InputScript.Load(sp);
                opt.ScriptedInput = (tick, slot) => slot == 0 ? script.FrameFor(tick + 1) : (PlayerInputFrame?)null;
                opt.DisableCutSceneSkip = true;
                Debug.Log($"[GameApp] input script {sp}: last frame {script.LastFrame}");
            }
            ApplyAutoKbm(opt);   // -autokbm (GameApp.Kbm.cs, N1)
        }

        /// <summary>Starts an offline session (an online one goes through the lobby: HostLobby / JoinLobby).</summary>
        public void StartSession(SessionOptions opt)
        {
            Lobby.Leave("");
            EndSession();
            ApplyAutomation(opt);
            opt.AutoSaves = true;
            Session = GameSession.Create(opt);
            if (SaveDirOverride != null) Session.Saves = new SaveStore(SaveDirOverride);
            Ui.AttachSession(Session);
        }

        /// <summary>Ends the offline session (the lobby ends its own).</summary>
        public void EndSession()
        {
            if (Session == null || Session == Lobby.Session) return;
            Ui.AttachSession(null);
            Destroy(Session.gameObject);
            Session = null;
        }

        bool _quitting, _quitReady;

        /// <summary>
        /// Quits: the session is ended first (its deferred Destroy and render-target releases run), the GPU is flushed and
        /// unused assets are unloaded, then the application quits a few frames later.
        /// L10 (crash dumps %LOCALAPPDATA%\CrashDumps\HPRemake.exe.*.dmp, 2026-11-13): -batchmode players on D3D12 crash
        /// intermittently (about half the runs) with an access violation inside D3D12Core.dll during Unity's own device
        /// teardown, after "CodeReloadManager destroyed" (managed code is gone by then): HP2 Ch1Rictusempra and HP1 lobby/net
        /// runs alike; the same runs with -force-d3d11 exit cleanly (4/4), and the ordered release alone does not stop it (3/5).
        /// <b>Not the original (tooling workaround for a Unity engine crash):</b> a -batchmode player therefore ends its process
        /// itself once everything is released and the log is written (<see cref="EndBatchProcess"/>, exit code 0), so
        /// automation sees a clean exit; windowed players quit through Application.Quit as before.
        /// </summary>
        void Quit()
        {
            if (_quitting) return;
            _quitting = true;
            if (_camLog != null) { PlayerView.Placed -= LogCamera; _camLog.Dispose(); _camLog = null; }
            if (_animLog != null) { _animLog.Dispose(); _animLog = null; }
            if (_animLogAll != null) { _animLogAll.Dispose(); _animLogAll = null; }
            FlushSoundLog();
            Lobby.Leave("");
            EndSession();
            StartCoroutine(QuitWhenReleased());
        }

        System.Collections.IEnumerator QuitWhenReleased()
        {
            yield return null; // the session's deferred Destroy (and its OnDestroy releases) run at the end of this frame
            RenderTexture.active = null;
            var unload = Resources.UnloadUnusedAssets();
            while (!unload.isDone) yield return null;
            GL.Flush();
            yield return null;
            yield return null;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            _quitReady = true;
            if (Application.isBatchMode) EndBatchProcess(0);
            Application.Quit();
#endif
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, uint exitCode);

        /// <summary>L10: ends a -batchmode Windows player's process without Unity's D3D12 device teardown (see <see cref="Quit"/>).</summary>
        static void EndBatchProcess(uint code)
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer) return;
            Debug.Log($"[GameApp] batch quit: session released, the process ends with exit code {code} (L10: no D3D12 device teardown in -batchmode)");
            TerminateProcess(GetCurrentProcess(), code);
        }

        bool _autoSkipCuts, _autoIdle, _autoStopGo, _autoCast, _autoStrafe;
        StreamWriter _animLog, _animLogAll;
        string _soundLog;

        /// <summary>H3.CHK tooling (-hp3state): the game state an HP3 map started from the command line loads with (null: the map's own).</summary>
        public static string Hp3StateOverride;

        /// <summary>-animlogall: every 6th rendered frame, each drawn mesh actor's simulated sequence/frame/rate next to what
        /// the presenter drew (sequence, time) and where it is — frozen or T-posed actors show as a drawn time that stops
        /// while the actor moves or the simulated frame advances (H3.CHK).</summary>
        void LogAllAnimations()
        {
            if (_animLogAll == null || Session?.Poses == null || Session.Presenter == null || Time.frameCount % 6 != 0) return;
            var ids = new List<int>();
            Session.Poses.CollectIds(ids);
            foreach (var id in ids)
            {
                if (!Session.Poses.TryGetPose(id, out var s) || string.IsNullOrEmpty(s.Mesh)) continue;
                var an = Session.Presenter.AnimatorOf(id);
                _animLogAll.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},{6:0.000},{7:0.000},{8},{9:0.000},{10},{11:0.0},{12:0.0},{13:0.0},{14}",
                    Time.frameCount, Session.Poses.CurrentTick, id, s.ClassName, s.Name, s.AnimSequence, s.AnimFrame, s.AnimRate,
                    an != null ? an.SequenceName : "-", an != null ? an.Time : 0f, Session.Presenter.AnimSource(id), s.X, s.Y, s.Z, s.Hidden ? 1 : 0));
            }
            if (Time.frameCount % 120 == 0) _animLogAll.Flush();
        }

        /// <summary>-soundlog: the audio presenter's sound events so far appended to the file (H3.CHK).</summary>
        void FlushSoundLog()
        {
            if (string.IsNullOrEmpty(_soundLog) || Session?.Audio == null) return;
            var log = Session.Audio.EventLog;
            if (log == null) { Session.Audio.EventLog = new List<string>(); return; }
            if (log.Count == 0) return;
            try { File.AppendAllLines(_soundLog, log); } catch (Exception e) { Debug.LogWarning($"[Game] sound log: {e.Message}"); }
            log.Clear();
        }

        /// <summary>Test tooling (hp1net item 3, -animlog): per rendered frame, every player pawn's simulated sequence and
        /// frame next to the sequence and time the presenter drew (HP2-models option: the resolved HP2 sequence).</summary>
        void LogAnimations()
        {
            if (_animLog == null || Session?.Poses == null || Session.Presenter == null) return;
            var ids = new List<int>();
            Session.Poses.CollectIds(ids);
            foreach (var id in ids)
            {
                if (!Session.Poses.TryGetPose(id, out var s) || s.PlayerSlot < 0) continue;
                var an = Session.Presenter.AnimatorOf(id);
                _animLog.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5:0.000},{6},{7:0.000},{8},{9:0.0},{10:0.0}",
                    Time.frameCount, Session.Role, Session.Poses.CurrentTick, s.PlayerSlot, s.AnimSequence, s.AnimFrame,
                    an != null ? an.SequenceName : "-", an != null ? an.Time : 0f, Session.Presenter.AnimSource(id), s.VelX, s.VelY));
            }
            if (Time.frameCount % 60 == 0) _animLog.Flush();
        }
        float _autoSkipNext;

        /// <summary>
        /// Automation (-autoskipcuts, host/offline only): skips the running cut scene's lines (HPSim.SkipCutSceneLines,
        /// the owner's F6 skip) every 0.25 s, so automated co-op runs get free play (the autoinput pads cannot skip).
        /// </summary>
        void AutoSkipCutScenes()
        {
            // O2 (tooling): an HP2 host's automation pads press HP2's own skip key while player 1 watches a scene.
            if (_autoSkipCuts && Session != null && Session.Role != NetRole.Client && Session.Hp2Sim != null) Session.AutoSkipHp2 = true;
            AutoReloadAndKill();
            Hp3Triggers();
            DumpTextures();
            SimProfile();
            AutoProvoke();   // -provokeat (GameApp.Coop.cs, O2 round 3b)
            AutoLevitate();   // -levat (GameApp.Coop.cs)
            if (!_autoSkipCuts || Session == null || Session.Role == NetRole.Client || Session.HPSim == null) return;
            if (Time.unscaledTime < _autoSkipNext) return;
            _autoSkipNext = Time.unscaledTime + 0.25f;
            if (Session.HPSim.InCutScene(0)) Session.HPSim.SkipCutSceneLines();
        }

        float _reloadAt = ArgFloat("-reloadafter");
        readonly List<(float at, int slot)> _killAt = ArgKills();
        readonly List<(float at, string ev)> _hp3Triggers = ArgHp3Triggers();

        /// <summary>-dumptex Package.Group.Name@file.png[,…] (H3.CHK round 3 diagnostics, test only): once the level is loaded,
        /// the uploaded texture as the GPU has it (blitted to a render target and read back) is written as PNG.</summary>
        string _dumpTex = Arg(Environment.GetCommandLineArgs(), "-dumptex");

        void DumpTextures()
        {
            if (_dumpTex == null || Session?.Level?.Source == null || Time.timeSinceLevelLoad < 3f) return;
            string spec = _dumpTex;
            _dumpTex = null;
            foreach (var part in spec.Split(','))
            {
                int at = part.LastIndexOf('@');
                if (at <= 0) continue;
                try
                {
                    var t = Session.Level.Source.Textures.Get(part.Substring(0, at));
                    if (t?.Texture == null) { Debug.LogWarning($"[GameApp] -dumptex {part}: no texture"); continue; }
                    var rt = RenderTexture.GetTemporary(t.Texture.width, t.Texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(t.Texture, rt);
                    File.WriteAllBytes(part.Substring(at + 1), CaptureUtil.ReadPng(rt));
                    RenderTexture.ReleaseTemporary(rt);
                    Debug.Log($"[GameApp] -dumptex {part}: {t.Texture.width}x{t.Texture.height} {t.Texture.format} (decoded {t.Data?.Format})");
                }
                catch (Exception ex) { Debug.LogWarning($"[GameApp] -dumptex {part}: {ex.Message}"); }
            }
        }

        /// <summary>-hp3trigger Event@s[,Event@s…] (H3.CHK2 test tooling, not the original): at s seconds of simulation the HP3 hero
        /// triggers that event (e.g. a cut scene's tag, 8700ADV5AtShack) inside a sim tick.</summary>
        static List<(float, string)> ArgHp3Triggers()
        {
            var r = new List<(float, string)>();
            if (Arg(Environment.GetCommandLineArgs(), "-hp3trigger") is string s)
                foreach (var part in s.Split(','))
                {
                    int at = part.LastIndexOf('@');
                    if (at > 0 && float.TryParse(part.Substring(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) r.Add((t, part.Substring(0, at)));
                }
            return r;
        }

        void Hp3Triggers()
        {
            if (_hp3Triggers.Count == 0 || Session?.Hp3Sim == null || Session.Role == NetRole.Client) return;
            // Installed once the HP3 world exists; each fires inside the first sim tick at or after its time (s × 60 ticks of
            // the world: reproducible whatever the loading time).
            for (int i = _hp3Triggers.Count - 1; i >= 0; i--)
            {
                string ev = _hp3Triggers[i].ev;
                long atTick = (long)(_hp3Triggers[i].at * 60f);
                _hp3Triggers.RemoveAt(i);
                var w = Session.Hp3Sim.World;
                var prev = w.TickTimer;
                bool done = false;
                Action<HP.Sim.Engine.Actor, long> hook = null;
                hook = (a, t) =>
                {
                    prev?.Invoke(a, t);
                    if (done || w.FrameCount < atTick) return;
                    done = true;
                    if (w.TickTimer == hook) w.TickTimer = prev;
                    var hero = w.Level?.PlayerHeroActor;
                    if (hero == null) { Debug.LogWarning($"[GameApp] -hp3trigger {ev}: no hero"); return; }
                    hero.TriggerEvent(new HP.Sim.Name(ev), hero, hero);
                    Debug.Log($"[GameApp] -hp3trigger {ev} at tick {w.FrameCount}");
                };
                w.TickTimer = hook;
            }
        }

        // PERF round 3 (diagnostics only; off unless -simprofile <seconds>): the level tick per actor class in this player
        // (World.TickTimer, as PerfDiagTests.Hp2TickByClass in .NET), logged every <seconds> s ("[SimProfile]").
        readonly float _simProfileEvery = ArgFloat("-simprofile");
        float _simProfileNext = -1f;
        readonly Dictionary<string, (long t, int n)> _simProfile = new Dictionary<string, (long, int)>();
        Action<HP.Sim.Engine.Actor, long> _simProfileTimer;
        HP.Sim.World _simProfileWorld;
        long _simProfileTicks0;

        void SimProfile()
        {
            if (_simProfileEvery <= 0 || Session == null || Session.Role == NetRole.Client) return;
            var w = Session.Hp2Sim?.World ?? Session.HPSim?.World ?? Session.Hp3Sim?.World;
            if (w == null) return;
            _simProfileTimer ??= (a, t) =>
            {
                string k = a.GetType().Name;
                _simProfile.TryGetValue(k, out var v);
                _simProfile[k] = (v.t + t, v.n + 1);
            };
            if (w != _simProfileWorld) { _simProfileWorld = w; _simProfile.Clear(); _simProfileNext = Time.unscaledTime + _simProfileEvery; _simProfileTicks0 = w.FrameCount; }
            if (w.TickTimer == null) w.TickTimer = _simProfileTimer;
            if (Time.unscaledTime < _simProfileNext) return;
            long ticks = Math.Max(1, w.FrameCount - _simProfileTicks0);
            double total = 0;
            foreach (var v in _simProfile.Values) total += v.t;
            var sb = new System.Text.StringBuilder();
            sb.Append($"[SimProfile] {Session.Options.Map}: {ticks} ticks, actor ticks {total * 1000.0 / System.Diagnostics.Stopwatch.Frequency / ticks:0.000} ms/tick;");
            var list = new List<KeyValuePair<string, (long t, int n)>>(_simProfile);
            list.Sort((x, y) => y.Value.t.CompareTo(x.Value.t));
            for (int i = 0; i < list.Count && i < 15; i++)
                sb.Append($" {list[i].Key} {list[i].Value.t * 1000.0 / System.Diagnostics.Stopwatch.Frequency / ticks:0.000}/{list[i].Value.n / ticks}");
            Debug.Log(sb.ToString());
            _simProfile.Clear();
            _simProfileTicks0 = w.FrameCount;
            _simProfileNext = Time.unscaledTime + _simProfileEvery;
        }

        static float ArgFloat(string name) =>
            Arg(Environment.GetCommandLineArgs(), name) is string s && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : -1f;

        /// <summary>-killat t:slot[,t:slot…] (seconds since start : player slot).</summary>
        static List<(float, int)> ArgKills()
        {
            var r = new List<(float, int)>();
            if (Arg(Environment.GetCommandLineArgs(), "-killat") is string s)
                foreach (var part in s.Split(','))
                {
                    var kv = part.Split(':');
                    if (kv.Length == 2 && float.TryParse(kv[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && int.TryParse(kv[1], out var slot)) r.Add((t, slot));
                }
            return r;
        }

        /// <summary>
        /// Automation (O2 standalone co-op runs, host only; not the original): -reloadafter s loads the selected checkpoint
        /// slot (HPConsole.LoadSelectedSlot, as after a death) at s seconds; -killat t:slot gives that player's HP2 Harry a
        /// lethal hit at t seconds (the game's own faint and "LoadGame 0" follow).
        /// </summary>
        void AutoReloadAndKill()
        {
            if (Session == null || Session.Role == NetRole.Client || Session.Sim == null) return;
            float now = Time.unscaledTime;
            if (_reloadAt > 0 && now >= _reloadAt)
            {
                _reloadAt = -1;
                Debug.Log($"[GameApp] -reloadafter: loading slot {Session.SelectedSlot} on {Session.Options.Map}");
                Session.LoadSelectedSlot();
            }
            for (int i = _killAt.Count - 1; i >= 0; i--)
            {
                if (now < _killAt[i].at || (Session.Hp2Sim == null && Session.HPSim == null)) continue;
                int slot = _killAt[i].slot;
                _killAt.RemoveAt(i);
                if (Session.HPSim != null)
                {
                    // HP1 (hp1net item 4): the same lethal hit on that player's Harry (the game's own death and reload follow).
                    var w1 = Session.HPSim.World;
                    bool done1 = false;
                    w1.TickTimer = (_, _) =>
                    {
                        if (done1) return;
                        done1 = true;
                        w1.TickTimer = null;
                        if (Session?.HPSim?.Host.PawnOf(slot) is HP.Game.HP1.HPBase.baseHarry h1)
                        {
                            Debug.Log($"[GameApp] -killat: slot {slot} ({h1.ObjectName}) on {Session.Options.Map}");
                            h1.TakeDamage(1000, h1, h1.Location, HP.Sim.Vector.Zero, new HP.Sim.Name("Fell"));
                        }
                    };
                    continue;
                }
                var w = Session.Hp2Sim.World;
                bool done = false;
                w.TickTimer = (_, _) =>
                {
                    // the level loop calls it after each actor of this tick: once only
                    if (done) return;
                    done = true;
                    w.TickTimer = null;
                    if (Session?.Hp2Sim?.Host.PawnOf(slot) is HP.Game.HP2.hgame.harry h)
                    {
                        Debug.Log($"[GameApp] -killat: slot {slot} ({h.ObjectName}) on {Session.Options.Map}");
                        h.TakeDamage(1000, h, h.Location, HP.Sim.Vector.Zero, new HP.Sim.Name("Hurt"));
                    }
                };
            }
        }

        /// <summary>Automation (-aimat &lt;actor&gt;, HP2): while player 1 aims, the camera turns to that actor (stands in for a mouse aim).</summary>
        void AutoAim()
        {
            if (_aimAt == null || Session?.Hp2Sim == null || !Session.Hp2Sim.IsAiming(0)) return;
            Session.Hp2Sim.AimCameraAt(0, _aimAt);
        }

        string _aimAt = Arg(Environment.GetCommandLineArgs(), "-aimat");

        AudioListener _menuListener;

        /// <summary>
        /// K3 (owner 2026-11-13): the launcher and the HP1 book (title, story book music and narration) are heard through a
        /// listener outside any session (the Bootstrap scene's camera, else one on this object). A GameSession disables
        /// every listener outside it (player 1's view carries its own) and nothing re-enabled it when the session ended:
        /// after any game (level select, a quit back to the launcher) the menus and the New Game story book were silent.
        /// While no session runs, the menu listener is enabled again.
        /// </summary>
        bool _noMenuListenerFix;

        void EnsureMenuListener()
        {
            if (_noMenuListenerFix) return;
            if (_menuListener == null)
            {
                foreach (var al in FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (al.GetComponentInParent<GameSession>() == null) { _menuListener = al; break; }
                if (_menuListener == null) _menuListener = gameObject.AddComponent<AudioListener>();
            }
            bool want = Session == null;
            if (_menuListener.enabled != want) _menuListener.enabled = want;
            if (want && !_menuListener.gameObject.activeInHierarchy) _menuListener.gameObject.SetActive(true);
        }

        /// <summary>K3 regression tests: whether the menus are audible (an enabled listener outside any session, no session).</summary>
        public bool MenuListenerActive => Session == null && _menuListener != null && _menuListener.isActiveAndEnabled;

        void Update()
        {
            EnsureMenuListener();
            if (_ps1 != null && !Ui.MenuVisible && !Ui.MenuClosedThisFrame
                && Keyboard.current?.escapeKey.wasPressedThisFrame == true)
                Ui.ShowPsxPause(_ps1, ExitPs1Level);
            ApplyPs1Controls();
            LogPs1Audio();
            AutoAim();
            AutoSkipCutScenes();
            LevelOverlayKey();
            ApplyChosenLevelTravel();
            // Story-book interludes of the game go to the HP1 book (HarryPotter.TriggerGotoStoryBook → FEBook).
            if (Session != null && Session.StoryInterlude == null && Book != null)
            {
                Session.StoryInterlude = (idx, done) => Book.ShowInterlude(idx, done);
                Session.StoryInterludeOpen = () => Book.InterludeOpen;
                Session.LeaguePage = () => Book.ShowLeaguePage();
                Session.QuidditchBoard = () => Hp2Menu != null && Hp2Menu.OpenQuidditchFromBoard(Session);
                Session.CreditsBook = () => Hp2Menu != null && Hp2Menu.OpenCreditsFromGame(Session);
                Session.DuelBoard = () => Hp2Menu != null && Hp2Menu.OpenDuelFromBoard(Session);
                Session.LevelInfoScreen = LevelInfo != null;
            }
            if (_pendingLoad >= 0 && Session != null && Session.Sim != null && Session.Role != NetRole.Client)
            {
                int slot = _pendingLoad;
                _pendingLoad = -1;
                if (Session.LoadFrom(slot)) Session.SelectedSlot = slot;
            }
            DriveAutoKbm();   // -autokbm (GameApp.Kbm.cs, N1)
            if (_autoPads.Count > 0 && !_autoIdle)
            {
                // Run forward while turning slowly (circles of different sizes per pad), jump every 2 s (staggered).
                _autoT += Time.unscaledDeltaTime;
                for (int i = 0; i < _autoPads.Count; i++)
                {
                    bool jump = ((_autoT + 0.6f * i) % 2f) < 0.1f;
                    // -autostopgo (M4.7 latency test): the stick is released 0.5 s of every 2 s, so walks start from rest.
                    bool stop = _autoStopGo && ((_autoT + 0.6f * i) % 2f) >= 1.2f && ((_autoT + 0.6f * i) % 2f) < 1.7f;
                    var st = new GamepadState { leftStick = new Vector2(0, stop ? 0f : 1f), rightStick = new Vector2(0.3f - 0.25f * i, 0) };
                    // -autostrafe (hp1net item 3): strafe right 1.5 s, left 1.5 s, no forward, no turning, no jumps.
                    if (_autoStrafe) { st.leftStick = new Vector2(((_autoT + 0.6f * i) % 3f) < 1.5f ? 1f : -1f, 0f); st.rightStick = Vector2.zero; jump = false; }
                    // -autocast (modern-controls captures, K12/K13): the right trigger (AltFire: aim, release = cast) is held
                    // 1 s of every 3 s; no jump meanwhile.
                    bool aim = _autoCast && ((_autoT + 0.6f * i) % 3f) >= 1.5f && ((_autoT + 0.6f * i) % 3f) < 2.5f;
                    if (aim) { st.rightTrigger = 1f; jump = false; }
                    if (_autoSteer) { st = AutoSteerState(i); jump = false; }   // -autosteer (GameApp.Coop.cs)
                    // -autostraight (O2 round 3): straight ahead, no turning, no jumps (a corridor walk into a level's arena).
                    if (_autoStraight) { st.leftStick = new Vector2(0, AutoStraightDone() ? 0f : 1f); st.rightStick = Vector2.zero; jump = false; }
                    if (jump) st = st.WithButton(GamepadButton.South);
                    // -autoteleport (O2 round 3): the left shoulder (co-op teleport to a waiting player) 0.1 s of every 1 s.
                    if (_autoTeleport && ((_autoT + 0.3f * i) % 1f) < 0.1f) st = st.WithButton(GamepadButton.LeftShoulder);
                    InputSystem.QueueStateEvent(_autoPads[i], st);
                }
            }
            if (_lobbyStartAt >= 0 && Time.unscaledTime >= _lobbyStartAt && Lobby.IsHost && Lobby.Phase == LobbyPhase.Lobby) { _lobbyStartAt = -1; Lobby.StartGame(); }
            if (_soundLog != null && Time.frameCount % 30 == 0) FlushSoundLog();
            if (_statusLog != null && Time.unscaledTime >= _nextLog)
            {
                _nextLog = Time.unscaledTime + 0.5f;
                WriteStatus();
            }
            if (!string.IsNullOrEmpty(_shot) && _exitAt > 0 && Time.unscaledTime >= _exitAt - 1.5f) { Shot(_shot); _shot = null; }
            for (int i = _shotAt.Count - 1; i >= 0; i--)
                if (!string.IsNullOrEmpty(_shotBase) && Time.unscaledTime >= _shotAt[i])
                {
                    string f = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_shotBase)) ?? ".",
                                            $"{Path.GetFileNameWithoutExtension(_shotBase)}_{_shotAt[i].ToString("0", CultureInfo.InvariantCulture)}s.png");
                    Shot(f);
                    WriteStatus();
                    _shotAt.RemoveAt(i);
                }
            RunThroughShots();
            int shown = ShownTick;
            for (int i = _shotTicks.Count - 1; i >= 0; i--)
                if (!string.IsNullOrEmpty(_shotBase) && shown >= _shotTicks[i])
                {
                    string f = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_shotBase)) ?? ".",
                                            $"{Path.GetFileNameWithoutExtension(_shotBase)}_t{_shotTicks[i]}.png");
                    Shot(f);
                    WriteStatus();
                    _shotTicks.RemoveAt(i);
                }
            if (_travelAtTick > 0 && shown >= _travelAtTick && Session != null && Session.Role != NetRole.Client)
            {
                _travelAtTick = -1;
                Session.Travel(_travelMap);
            }
            if (_travelAt > 0 && Time.unscaledTime >= _travelAt && Session != null && Session.Role != NetRole.Client)
            {
                _travelAt = -1;
                Session.Travel(_travelMap);
                if (_travelChain.Count > 0) { (_travelAt, _travelMap) = _travelChain[0]; _travelChain.RemoveAt(0); }
            }
            if (_exitAt > 0 && Time.unscaledTime >= _exitAt) { _exitAt = -1; WriteStatus(); Quit(); }
        }

        HP.Game.HP3.Automation.Hp3ExpressRunThrough _runThrough;
        bool _runThroughLogged;

        /// <summary>-hp3runthrough: the beat captures the script asks for (with -screenshot), and its log once it is done.</summary>
        void RunThroughShots()
        {
            if (_runThrough == null) return;
            for (string s; (s = _runThrough.TakeShot()) != null;)
                if (!string.IsNullOrEmpty(_shotBase))
                    Shot(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_shotBase)) ?? ".", $"{Path.GetFileNameWithoutExtension(_shotBase)}_{s}.png"));
            if (_runThrough.Done && !_runThroughLogged)
            {
                _runThroughLogged = true;
                Debug.Log($"[GameApp] hp3 run-through done after {_runThrough.Ticks} ticks, failure {_runThrough.Failure ?? "none"}, travel {_runThrough.Travel}\n{_runThrough.Log}");
            }
        }

        readonly List<string> _lateShots = new List<string>();
        LateShotTaker _lateShotTaker;

        /// <summary>
        /// H3.CHK round 3 (capture tooling): a -batchmode player renders its views for a shot with Camera.Render. Taken in
        /// Update, that render missed everything the presenters draw with Graphics.RenderMesh in their LateUpdate (the HP3
        /// emitters — the DungeonHUB wall torches' flames, spell effects, sparkles —, HP1 particles, blob shadows): those
        /// batches are submitted for the frame's cameras and were gone by the next Update. The shot now waits for the end
        /// of the frame's LateUpdates (a helper ordered after every presenter).
        /// </summary>
        [DefaultExecutionOrder(32000)]
        sealed class LateShotTaker : MonoBehaviour
        {
            public GameApp App;
            void LateUpdate()
            {
                if (App == null || App._lateShots.Count == 0) return;
                var files = App._lateShots.ToArray();
                App._lateShots.Clear();
                foreach (var f in files) App.ShotNow(f);
            }
        }

        /// <summary>A screenshot: the screen, or with -capture the composed view/UI textures.</summary>
        public void Shot(string file)
        {
            if (_capture && Application.isBatchMode && Session != null)
            {
                if (_lateShotTaker == null) { _lateShotTaker = gameObject.AddComponent<LateShotTaker>(); _lateShotTaker.App = this; }
                _lateShots.Add(file);
                return;
            }
            ShotNow(file);
        }

        void ShotNow(string file)
        {
            if (!_capture) { ScreenCapture.CaptureScreenshot(file); return; }
            try
            {
                byte[] png;
                if (Session != null)
                {
                    // A -batchmode player has no window and does not run its cameras: render the views once for the shot.
                    if (Application.isBatchMode)
                        foreach (var lp in Session.Locals.Players)
                            if (lp.View != null && lp.View.Camera != null && lp.View.Camera.targetTexture != null)
                            {
                                // H3.4: the sky zone view first (its camera does not run in -batchmode either), so the
                                // PF_FakeBackdrop surfaces show the sky in captures (was black / stale).
                                var rig = lp.View.Camera.GetComponent<HPRemake.Content.SkyZoneRig>();
                                if (rig != null) rig.RenderNow(lp.View.Camera.targetTexture.width, lp.View.Camera.targetTexture.height);
                                lp.View.Camera.Render();
                            }
                    png = Session.CapturePng(Ui.UiTexture);
                }
                else
                {
                    var scenePixels = _ps1 != null ? _ps1.CaptureFrame(CaptureW, CaptureH) : null;
                    var prev = RenderTexture.active;
                    RenderTexture.active = Ui.UiTexture;
                    var t = new Texture2D(CaptureW, CaptureH, TextureFormat.RGBA32, false);
                    t.ReadPixels(new Rect(0, 0, CaptureW, CaptureH), 0, 0);
                    t.Apply();
                    RenderTexture.active = prev;
                    var px = t.GetPixels32();
                    for (int i = 0; i < px.Length; i++)
                    {
                        var background = scenePixels != null ? scenePixels[i] : default;
                        int a = px[i].a, b = 255 - a;
                        px[i] = new Color32((byte)((px[i].r * a + background.r * b) / 255),
                            (byte)((px[i].g * a + background.g * b) / 255), (byte)((px[i].b * a + background.b * b) / 255), 255);
                    }
                    t.SetPixels32(px);
                    png = t.EncodeToPNG();
                    Destroy(t);
                }
                File.WriteAllBytes(file, png);
            }
            catch (Exception e) { Debug.LogWarning($"[Game] capture {file}: {e.Message}"); }
        }

        StreamWriter _camLog;

        void LogCamera(PlayerView v)
        {
            if (_camLog == null || Session == null || v.Slot < 0) return;
            var c = HPRemake.Content.UnrealSpace.ToUnreal(v.transform.position);
            var r = Session.Runner;
            _camLog.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:0.000},{5},{6:0.00},{7:0.00},{8:0.00},{9:0.00},{10},{11:0.000},{12:0.000},{13},{14}",
                Time.frameCount, Session.Role, v.Slot, Session.Poses?.CurrentTick ?? 0, Session.Role == NetRole.Client ? 0f : r != null ? r.Alpha : 0f,
                Session.Role == NetRole.Client ? 0 : r != null ? r.TicksLastFrame : 0, c.X, c.Y, c.Z, v.HasTarget ? v.Target.Z : 0f, v.CameraSource, Time.unscaledDeltaTime,
                Mathf.DeltaAngle(0f, v.transform.eulerAngles.x), v.HasTarget ? v.Target.ViewPitch : 0, _kbmNote));
            if (Time.frameCount % 60 == 0) _camLog.Flush();
        }

        void WriteStatus()
        {
            if (string.IsNullOrEmpty(_statusLog)) return;
            if (Session == null)
            {
                // No level: the lobby (or a failed join) is what there is to report.
                string line = Time.unscaledTime.ToString("0.00", CultureInfo.InvariantCulture) + $",Lobby,{Lobby.Phase},{(Lobby.Net != null ? Lobby.Net.Status : "").Replace(',', ';')}," +
                              $"members={Lobby.State.Members.Length},seats={Lobby.State.Members.Sum(m => m.Seats)},map={Lobby.State.Map},page={Ui.CurrentPage.Replace(',', ';')},notice={Lobby.Notice.Replace(',', ';')}";
                try { File.AppendAllText(_statusLog, line + Environment.NewLine); }
                catch (Exception e) { Debug.LogWarning($"[Game] status log: {e.Message}"); }
                return;
            }
            LogStaleCodecs();
            var sb = new StringBuilder();
            sb.Append(Time.unscaledTime.ToString("0.00", CultureInfo.InvariantCulture)).Append(',').Append(Session.Role).Append(',')
              .Append(Session.Poses?.CurrentTick ?? 0).Append(',').Append(Session.Net.Status.Replace(',', ';')).Append(',')
              .Append(Session.Net.SnapshotsReceived).Append(',').Append(Session.Locals.Players.Count).Append(',')
              .Append(Session.HPSim != null ? "HP.Sim" : Session.Role == NetRole.Client ? "client" : "stub").Append(',')
              .Append("step_ms=").Append((Session.Runner != null ? Session.Runner.AvgStepMs : 0).ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
              .Append("fps=").Append((1f / Mathf.Max(1e-4f, Time.smoothDeltaTime)).ToString("0", CultureInfo.InvariantCulture)).Append(',')
              .Append("rx=").Append(Session.Net.BytesReceived).Append(",tx=").Append(Session.Net.BytesSent).Append(',')
              .Append("snapB=").Append(Session.LastBroadcastBytes).Append(',')
              .Append("map=").Append(Session.Options.Map).Append(',')
              .Append("epoch=").Append(Session.Role == NetRole.Client ? Session.ClientEpoch : Session.NetEpoch).Append(',')
              .Append("snd=").Append(Session.Audio != null ? Session.Audio.Started : 0).Append('/').Append(Session.Audio != null ? Session.Audio.Dropped : 0).Append(',')
              .Append("music=").Append(Session.Audio != null ? Session.Audio.Music.CurrentSong ?? "-" : "-").Append(',')
              .Append("playing=").Append(Session.Audio != null ? Session.Audio.Mixer.Channels.Count(c => c.Active) : 0).Append(',')
              .Append("pfx=").Append(Session.Particles != null ? Session.Particles.LiveSystems : 0).Append('/').Append(Session.Particles != null ? Session.Particles.LiveParticles : 0).Append(',')
              .Append("shadows=").Append(Session.Shadows != null ? Session.Shadows.Drawn : 0).Append(',')
              .Append("hud=").Append(string.Join("|", Session.Locals.Players.Select(p =>
                  (Session.Hud?.FrameForView(p.Slot, p.View != null ? p.View.FollowSlot : -1)?.Items.Count ?? 0) + (p.View != null && p.View.FollowSlot >= 0 ? "f" : "")))).Append(',')
              .Append("cut=").Append(Session.Presentation != null && Session.Presentation.InCutScene(0) ? 1 : 0).Append(',')
              .Append("in=").Append(string.Join("|", Session.Locals.Players.Select(p => (p.LastSuppressed ? "S" : "") + p.LastForward.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "@" + p.Slot))).Append(',')
              .Append("solo=").Append(Session.Presentation is HPRemake.Simulation.IPresentationSource ips && ips.InPlayer1OnlySection() ? 1 : 0).Append(',')
              .Append("rq=").Append(Session.RemoteInputStats()).Append(',')
              .Append("menu=").Append(Ui != null && Ui.MenuVisible ? (Ui.CurrentPage ?? "").Replace(',', ';') : "-").Append(',')
              .Append("ev=").Append(Session.Role == NetRole.Client ? Session.ClientEventsPlayed : Session.EventMessagesSent).Append(',')
              .Append("pred=").Append(PredictionStatus()).Append(',')
              .Append("held=").Append(Session.Net.SnapshotsHeldBack).Append(',')
              .Append("cost=").Append(Session.Role == NetRole.Client ? "-" : Session.Cost.ToString().Replace(',', ';')).Append(',')
              .Append("frame=").Append(Session.Cost.FrameString().Replace(',', ';')).Append(',')
              .Append("perf=").Append(Session.Cost.DetailString().Replace(',', ';')).Append(',')   // PERF round 2
              // PERF round 4: animated (procedural) textures — live / stepped per frame / uploads per frame / ms per frame
              .Append("ptex=").Append(HPRemake.Content.ProceduralTextures.TakeStats()).Append(',')
              // PERF round 4: generated snapshot codecs registered / found stale (ignored) so far
              .Append("gcodec=").Append(HP.Sim.Snapshot.GeneratedCodecCount).Append('/').Append(HP.Sim.Snapshot.StaleGeneratedCodecs.Count).Append(',')
              // O2: the network tick of the poses below (host: its current net tick; client: the newest snapshot's), so
              // host and guest lines can be paired across level epochs
              .Append("nt=").Append(Session.Role == NetRole.Client ? (Session.Poses?.CurrentTick ?? 0) : Session.NetTick);
            // O2 round 2: the HP2 counters each player's HUD and menu read (Hp2Simulation.ReadHud: the party's beans, cards,
            // points and stars; the Harry's own health) — "slot:beans/bronze/silver/gold/points/stars/health".
            if (Session.Hp2Sim != null)
            {
                var hs = new System.Collections.Generic.List<string>();
                for (int s = 0; s < 3; s++)
                {
                    if (Session.Hp2Sim.Host.PawnOf(s) == null) continue;
                    var h = Session.Hp2Sim.ReadHud(s);
                    hs.Add($"{s}:{h.Beans}/{h.BronzeCards}/{h.SilverCards}/{h.GoldCards}/{h.Gryffindor}/{h.Stars}/{h.Health}");
                }
                sb.Append(",hp2hud=").Append(string.Join("|", hs));
                // O2 round 3: the visible boss, its state and the slot it attacks (baseBoss.Victim): "class:state:slot".
                foreach (var a in Session.Hp2Sim.World.Actors)
                {
                    if (!(a is HP.Game.HP2.hgame.baseBoss boss) || boss.bDeleteMe || boss.bHidden) continue;
                    int vs = -1;
                    var victim = boss.Victim;
                    for (int s = 0; s < 3; s++) if (victim != null && Session.Hp2Sim.Host.PawnOf(s) == victim) vs = s;
                    sb.Append(",boss=").Append(boss.GetType().Name).Append(':').Append(boss.GetStateName().Text).Append(':').Append(vs);
                    break;
                }
            }
            AppendCoopWingStatus(sb);   // wb= / lev= (GameApp.Coop.cs)
            // H3.CHK round 3 (diagnostics): HP3 emitters — live systems / particles drawn last frame / the classes drawn most.
            if (Session.Ue2Emitters != null && Session.Ue2Emitters.LiveEmitters > 0)
                sb.Append(",ue2fx=").Append(Session.Ue2Emitters.LiveEmitters).Append('/').Append(Session.Ue2Emitters.LiveParticles).Append('/')
                  .Append(string.Join("|", Session.Ue2Emitters.DrawnByClass.Where(kv => kv.Key.IndexOf('#') < 0).OrderByDescending(kv => kv.Value).Take(4).Select(kv => kv.Key + ":" + kv.Value)));
            Session.Cost.Reset();
            var ids = new System.Collections.Generic.List<int>();
            Session.Poses?.CollectIds(ids);
            foreach (var id in ids.OrderBy(i => i))
                if (Session.Poses.TryGetPose(id, out var s))
                    if (s.PlayerSlot >= 0)
                        sb.Append(',').Append($"slot{s.PlayerSlot}:({s.X.ToString("0.0", CultureInfo.InvariantCulture)} {s.Y.ToString("0.0", CultureInfo.InvariantCulture)} {s.Z.ToString("0.0", CultureInfo.InvariantCulture)} phys{s.Physics} {s.AnimSequence}{(s.Hidden ? " H" : "")})");
            try { File.AppendAllText(_statusLog, sb.ToString() + Environment.NewLine); }
            catch (Exception e) { Debug.LogWarning($"[Game] status log: {e.Message}"); }
        }

        /// <summary>Status log (M4.7): client "seeded/predicting/tick/lead/corrections/excess", host "seeds/sets/buffers".</summary>
        string PredictionStatus()
        {
            if (Session.Role == NetRole.Host) return $"host:{Session.SeedsSent}/{Session.SetsSent}/{Session.PredictionHostStats()}";
            var pc = Session.Prediction;
            if (pc == null) return "-";
            return string.Format(CultureInfo.InvariantCulture, "{0}/{1}/t{2}/lead{3}/m{4:0.0}/corr{5}of{6}/x{7:0.00}/xh{8:0.00}/press{9}late{10}/snap{11}/sets{12}",
                pc.Seeded ? "S" : "-", pc.Predictor.Predicting ? "P" : "h", pc.Tick, pc.Tick - pc.Predictor.AuthoritativeTick, pc.Lead.Margin,
                pc.Corrections, pc.Reconciles, pc.Shown.MaxExcess, pc.Shown.MaxExcessHandOver, pc.Shown.Presses, pc.Shown.PressesLate,
                pc.Predictor.Smoother.Snaps, Session.Net.SetsReceived);
        }

        /// <summary>L10: a quit from outside (the window's close button, Alt+F4) also ends the session first (<see cref="Quit"/>).</summary>
        bool WantsToQuit()
        {
            if (_quitReady || (Session == null && (Lobby == null || Lobby.Session == null))) return true;
            Quit();
            return false;
        }

        void OnDestroy()
        {
            Application.wantsToQuit -= WantsToQuit;
            foreach (var p in _autoPads) if (p != null && p.added) InputSystem.RemoveDevice(p);
        }
    }
}
