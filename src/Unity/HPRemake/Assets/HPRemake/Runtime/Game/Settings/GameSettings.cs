using System;
using System.IO;
using HPRemake.Content;
using UnityEngine;

namespace HPRemake.Game
{
    public enum WindowMode
    {
        Windowed,
        BorderlessWindow,
        /// <summary>Offered to players; never selected by our tests or tools (owner rule: windowed only).</summary>
        ExclusiveFullscreen,
    }

    /// <summary>How the 4:3 view of the original is fitted to other aspect ratios.</summary>
    public enum AspectMode
    {
        /// <summary>UE1: the horizontal FOV is kept at every aspect (Vert−: 16:9 crops top and bottom).</summary>
        Original,
        /// <summary>
        /// Not the original: the 4:3 vertical FOV is kept and wider screens see more to the sides (Hor+, lead decision
        /// 2026-11-08, PLAN.md §7). Views narrower than 4:3 (vertical splitscreen halves, portrait) keep the
        /// horizontal FOV instead, so nothing is lost sideways.
        /// </summary>
        HorPlus,
    }

    /// <summary>Not the original (modern options): URP post-process anti-aliasing per camera.</summary>
    public enum AntiAliasingMode { None, FXAA, SMAA, TAA }

    /// <summary>How two players share the screen (three players: <see cref="SplitLayout3"/>).</summary>
    public enum SplitLayout
    {
        /// <summary>Side by side (the divider is vertical). Default.</summary>
        Vertical,
        /// <summary>One above the other (the divider is horizontal).</summary>
        Horizontal,
    }

    /// <summary>
    /// Not the original (co-op, owner 2026-11-13): how three players share the screen (SplitscreenLayout.Rects).
    /// </summary>
    public enum SplitLayout3
    {
        /// <summary>Player 1 across the top half, players 2 and 3 bottom left/right (one big, two small). Default.</summary>
        OneBig,
        /// <summary>Three columns side by side.</summary>
        Vertical,
        /// <summary>Three rows one above the other.</summary>
        Horizontal,
        /// <summary>A 2×2 grid, players 1–3 in reading order, the bottom-right cell empty (black).</summary>
        Grid,
    }

    public enum SettingsPreset { Original, Enhanced }

    /// <summary>
    /// Per-machine settings (PLAN.md §4.6): persisted as JSON outside the simulation, never sent over the network
    /// (except that the host's game speed drives the shared simulation). Every item is a switch; the "Original"
    /// preset turns every modern option off. Field defaults = <see cref="Defaults"/>.
    /// </summary>
    [Serializable]
    public sealed class GameSettings
    {
        /// <summary>2 (U2): per-game sections; files of version 1 are migrated by <see cref="SettingsStore.FromJson"/>.</summary>
        public const int CurrentVersion = 2;
        public int Version = CurrentVersion;

        // ---- Display
        /// <summary>Window/fullscreen resolution; 0 = keep the current one.</summary>
        public int ResolutionWidth = 1280, ResolutionHeight = 720;
        public WindowMode WindowMode = WindowMode.Windowed;
        public bool VSync;
        /// <summary>Frames per second cap, 0 = uncapped (the simulation runs at 60 Hz regardless).</summary>
        public int FrameLimit;
        /// <summary>URP render scale (1 = native).</summary>
        public float RenderScale = 1f;
        /// <summary>UE1 FovAngle: horizontal field of view at 4:3 (PlayerPawn default DesiredFOV/DefaultFOV 90).</summary>
        public float FieldOfView = 90f;
        public AspectMode Aspect = AspectMode.HorPlus;

        // ---- Graphics
        public TextureFiltering TextureFiltering = TextureFiltering.Original;
        /// <summary>Index-0 masking: PerPolygon = see-through (owner's default), D3D = HP1's D3D driver look.</summary>
        public MaskingRule MaskedTextures = MaskingRule.PerPolygon;
        public LightingMode Lighting = LightingMode.Faithful;
        public AntiAliasingMode AntiAliasing = AntiAliasingMode.None;
        public bool Bloom;
        public bool Ssao;

        // ---- Audio (0..1)
        public float MasterVolume = 1f, MusicVolume = 1f, EffectsVolume = 1f, VoiceVolume = 1f;
        /// <summary>
        /// Dialogue text on screen. Faithful default: on — HP1 draws the spoken line in the cut-scene border
        /// (HPBase.baseHud.DrawIconMessages, default bDrawDialogText = True, toggled by the ToggleDialog exec). Off hides
        /// it for this machine's views only (presentation filter; the simulation is not touched).
        /// </summary>
        public bool Subtitles = true;
        // Not the original (modern option, owner 2026-11-13): modern subtitles.
        /// <summary>
        /// **Not the original (modern option, owner 2026-11-13):** no cut-scene/dialogue letterbox; the subtitle (same text
        /// and timing as the original's icon message) is drawn bottom-centre over the full view in an outlined modern
        /// font, per view. Default off (the original border and subtitle).
        /// </summary>
        public bool ModernSubtitles;
        // Not the original (modern option, owner feedback L16, 2026-11-14): speaker names in the modern subtitles.
        /// <summary>
        /// **Not the original (owner feedback L16):** with modern subtitles, the line starts with the speaker's name when
        /// the line's ID names one (HPRemake.Game.DialogSpeakers; neither game stores a speaker). Default on (it only shows
        /// with modern subtitles, themselves off by default).
        /// </summary>
        public bool SubtitleSpeakers = true;
        // HP1-only options (HP2 character models, HP2 spell voice lines): Hp1PcSettings (U2).
        /// <summary>Developer option: the HP1 book's debug mode (HPConsole.bDebugMode: level select, credits, page skipping).</summary>
        public bool BookDebugMode;

        // ---- Input (global; per-game control options and bindings: the per-game sections below, U2)
        /// <summary>Not the original (modern controls): mouse look sensitivity multiplier (every game).</summary>
        public float MouseLookSensitivity = 1f;
        /// <summary>Not the original (modern controls): look up/down inverted, mouse and right stick (every game).</summary>
        public bool InvertLook;

        // ---- Per-game sections (U2, owner 2026-11-19: a global "Remake" section + one section per game)
        /// <summary>Philosopher's Stone (PC): its modern camera, its two HP2 options and its controls.</summary>
        public Hp1PcSettings Hp1Pc = new Hp1PcSettings();
        /// <summary>Chamber of Secrets (PC).</summary>
        public Hp2PcSettings Hp2Pc = new Hp2PcSettings();
        /// <summary>Prisoner of Azkaban (PC).</summary>
        public PcGameSettings Hp3Pc = new PcGameSettings();
        /// <summary>Philosopher's Stone (PS1): rendering mode and pad controls.</summary>
        public Ps1GameSettings Hp1Ps1 = new Ps1GameSettings();
        /// <summary>Chamber of Secrets (PS1).</summary>
        public Ps1GameSettings Hp2Ps1 = new Ps1GameSettings();

        /// <summary>The launcher's game ids that have a settings section, in menu order.</summary>
        public static readonly string[] GameIds = { "hp1pc", "hp2pc", "hp3pc", "hp1ps1", "hp2ps1" };
        public static bool IsPs1Game(string id) => id == "hp1ps1" || id == "hp2ps1";

        /// <summary>A PC game's section (hp1pc, hp2pc, hp3pc); null for the PS1 games and unknown ids.</summary>
        public PcGameSettings Pc(string id) => id switch { "hp1pc" => Hp1Pc, "hp2pc" => Hp2Pc, "hp3pc" => Hp3Pc, _ => null };
        /// <summary>A PS1 game's section (hp1ps1, hp2ps1); null otherwise.</summary>
        public Ps1GameSettings Ps1(string id) => id switch { "hp1ps1" => Hp1Ps1, "hp2ps1" => Hp2Ps1, _ => null };
        /// <summary>A game's bindings (null for unknown ids).</summary>
        public ControlSet ControlsOf(string id) => Pc(id)?.Controls ?? Ps1(id)?.Controls;

        /// <summary>The launcher id of a PC game (GameSession.Options.Game).</summary>
        public static string PcGameId(Unreal.Formats.Core.GameId g) =>
            g == Unreal.Formats.Core.GameId.HP2 ? "hp2pc" : g == Unreal.Formats.Core.GameId.HP3 ? "hp3pc" : "hp1pc";

        public static string GameTitle(string id) => id switch
        {
            "hp1pc" => "Philosopher's Stone (PC)",
            "hp2pc" => "Chamber of Secrets (PC)",
            "hp3pc" => "Prisoner of Azkaban (PC)",
            "hp1ps1" => "Philosopher's Stone (PS1)",
            "hp2ps1" => "Chamber of Secrets (PS1)",
            _ => id,
        };

        // ---- Splitscreen / QoL
        public SplitLayout SplitLayout = SplitLayout.Vertical;
        /// <summary>Not the original (co-op, owner 2026-11-13): the three-player layout (default: one big, two small, as before).</summary>
        public SplitLayout3 SplitLayout3 = SplitLayout3.OneBig;
        /// <summary>Not the original: simulation speed multiplier (QoL; 1 = original).</summary>
        public float GameSpeed = 1f;
        /// <summary>
        /// Not the original (owner's option, hp1-tut3-sim.md §4f): a spell lesson ends after the first passed draw
        /// (points graded against the round pass marks). Default off = the original's rounds. A host setting: online,
        /// the host's value drives the shared simulation.
        /// </summary>
        public bool LessonOneAttempt;
        /// <summary>
        /// Not the original (owner feedback F6, 2026-11-13): in cut-scene mode Space / LMB (pad A / RT) skips the current
        /// line (press) or the whole cut scene (hold 3 s, run to its own end state); see GameSession.Skip. Default on (owner's request; it acts only while the player has
        /// no control, where the key does nothing else in the release build). Like subtitles and bindings it is a control
        /// option, not a fidelity one: the presets leave it as it is. Online, the host's setting rules.
        /// </summary>
        public bool CutSceneSkip = true;

        // ---- Online co-op (not the original)
        /// <summary>
        /// Not the original (M4.7, docs/milestones/M4.7.md): an online client predicts its own Harrys on a mirror world
        /// (HP1Prediction.cs) instead of waiting a round trip for the host. Default OFF (experimental, not yet reliable
        /// under load). Not the original (co-op, owner 2026-11-13): host-ruled — the host's value is sent in every snapshot
        /// header and decides for the whole session, changes included; a client's own value is ignored while connected
        /// (the options row shows the host's value read-only). -predict on|off overrides it on either side (tests).
        /// </summary>
        public bool OnlinePrediction;
        /// <summary>The name this machine shows in the lobby ("" = "Host" / "Guest n").</summary>
        public string PlayerName = "";
        /// <summary>The last address typed on the join page.</summary>
        public string LastJoinAddress = "";

        // ---- Launcher (not the original, owner 2026-11-13)
        /// <summary>The game last started from the launcher (its menu music plays on the launcher; "" = none yet).</summary>
        public string LastPlayedGame = "";
        /// <summary>Game data locations chosen on the launcher's data screen: "id=path" lines (e.g. hp1pc=D:\Games\HP1).</summary>
        public string GameDataPaths = "";
        /// <summary>
        /// Developer option (U1, docs/analysis/legacy-menus.md §7): the original games' own main-menu flow (the HP1 book
        /// from its splash and main page, HP2's main page) instead of the launcher's per-game start screen. Default off:
        /// the launcher replaces the legacy main menus (not the original). On: reference comparisons and goldens.
        /// </summary>
        public bool OriginalMainMenu;
        /// <summary>
        /// Not the original (U1): the games' intro logos (HP1's EA/legal splash screens) play the first time a game's start
        /// screen is opened in a run. Default off (the launcher replaces the front end and its logos).
        /// </summary>
        public bool ShowIntroLogos;

        /// <summary>Defaults: the Original preset, except Hor+ widescreen (lead decision 2026-11-08, PLAN.md §7).</summary>
        public static GameSettings Defaults() => new GameSettings();

        public GameSettings Clone() => JsonUtility.FromJson<GameSettings>(JsonUtility.ToJson(this));

        /// <summary>
        /// Presets touch the fidelity options only (display mode, resolution, audio, bindings and layout stay).
        /// Original: every modern option off — UE1 FOV rule, original filtering, see-through masking (the faithful
        /// software-renderer look, owner's call), faithful lighting, no AA/bloom/SSAO, render scale 1, speed 1,
        /// no subtitles. Enhanced: Hor+, anisotropic filtering, SMAA, bloom, SSAO; lighting stays Faithful because
        /// Modern lighting is a different look, not an upgrade (switch it separately).
        /// </summary>
        public void ApplyPreset(SettingsPreset preset)
        {
            FieldOfView = 90f;
            RenderScale = 1f;
            GameSpeed = 1f;
            LessonOneAttempt = false;
            MaskedTextures = MaskingRule.PerPolygon;
            Lighting = LightingMode.Faithful;
            if (preset == SettingsPreset.Original)
            {
                Aspect = AspectMode.Original;
                TextureFiltering = TextureFiltering.Original;
                AntiAliasing = AntiAliasingMode.None;
                Bloom = false;
                Ssao = false;
            }
            else
            {
                Aspect = AspectMode.HorPlus;
                TextureFiltering = TextureFiltering.Anisotropic;
                AntiAliasing = AntiAliasingMode.SMAA;
                Bloom = true;
                Ssao = true;
            }
        }

        /// <summary>Which preset the fidelity options currently match (null = custom).</summary>
        public SettingsPreset? MatchingPreset()
        {
            foreach (SettingsPreset p in Enum.GetValues(typeof(SettingsPreset)))
            {
                var c = Clone();
                c.ApplyPreset(p);
                if (JsonUtility.ToJson(c) == JsonUtility.ToJson(this)) return p;
            }
            return null;
        }

        /// <summary>Clamps values loaded from disk into their valid ranges.</summary>
        public void Sanitize()
        {
            RenderScale = Mathf.Clamp(RenderScale, 0.25f, 2f);
            FieldOfView = Mathf.Clamp(FieldOfView, 60f, 130f);
            FrameLimit = Mathf.Clamp(FrameLimit, 0, 1000);
            MasterVolume = Mathf.Clamp01(MasterVolume);
            MusicVolume = Mathf.Clamp01(MusicVolume);
            EffectsVolume = Mathf.Clamp01(EffectsVolume);
            VoiceVolume = Mathf.Clamp01(VoiceVolume);
            GameSpeed = Mathf.Clamp(GameSpeed, 0.25f, 4f);
            // K15 (owner 2026-11-13): the Lighting option is gone; Faithful only (F3). Older settings files may hold Modern/Unlit.
            Lighting = LightingMode.Faithful;
            if (ResolutionWidth < 0 || ResolutionHeight < 0) ResolutionWidth = ResolutionHeight = 0;
            Hp1Pc ??= new Hp1PcSettings();
            Hp2Pc ??= new Hp2PcSettings();
            Hp3Pc ??= new PcGameSettings();
            Hp1Ps1 ??= new Ps1GameSettings();
            Hp2Ps1 ??= new Ps1GameSettings();
            foreach (var id in GameIds) { Pc(id)?.Sanitize(); Ps1(id)?.Sanitize(); }
            MouseLookSensitivity = Mathf.Clamp(MouseLookSensitivity, 0.25f, 3f);
            Version = CurrentVersion;
        }
    }

    /// <summary>JSON persistence of <see cref="GameSettings"/> (per machine: Application.persistentDataPath, or -settings &lt;file&gt;).</summary>
    public static class SettingsStore
    {
        public static string DefaultPath
        {
            get
            {
                var a = Environment.GetCommandLineArgs();
                for (int i = 0; i < a.Length - 1; i++)
                    if (string.Equals(a[i], "-settings", StringComparison.OrdinalIgnoreCase)) return Path.GetFullPath(a[i + 1]);
                return Path.Combine(Application.persistentDataPath, "settings.json");
            }
        }

        public static GameSettings Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var s = FromJson(File.ReadAllText(path));
                    if (s != null) return s;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Settings] {path}: {ex.Message}; using defaults");
            }
            return GameSettings.Defaults();
        }

        /// <summary>
        /// Reads a settings file's JSON, migrating older versions (U2): version 1 (and unversioned files) kept the modern
        /// camera, the HP1 HP2 options and one set of bindings for every game at the top level; they move to every game
        /// section that used them (the camera and the bindings to each PC game, so nothing changes for the player; the PS1
        /// games had no stored bindings or render mode). Null when the JSON is not a settings object.
        /// </summary>
        public static GameSettings FromJson(string json)
        {
            var s = JsonUtility.FromJson<GameSettings>(json);
            if (s == null) return null;
            var old = JsonUtility.FromJson<LegacySettingsV1>(json);
            if (old != null && old.Version < 2)
            {
                s.Hp1Pc = new Hp1PcSettings { Hp2CharacterModels = old.Hp2CharacterModels, Hp2SpellVoices = old.Hp2SpellVoices };
                s.Hp2Pc = new Hp2PcSettings();
                s.Hp3Pc = new PcGameSettings();
                foreach (var id in new[] { "hp1pc", "hp2pc", "hp3pc" })
                {
                    var g = s.Pc(id);
                    g.ModernControls = old.ModernControls;   // U16: the old ModernShoulderCamera is not carried over
                    g.ShoulderDistance = old.ShoulderDistance;
                    g.Controls = new ControlSet { Player1 = old.BindingOverrides ?? "" };
                }
                s.Hp1Ps1 = new Ps1GameSettings();
                s.Hp2Ps1 = new Ps1GameSettings();
                Debug.Log($"[Settings] migrated version {old.Version} settings to version {GameSettings.CurrentVersion} (per-game sections)");
            }
            s.Sanitize();
            return s;
        }

        public static void Save(GameSettings s, string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonUtility.ToJson(s, true));
        }
    }

    /// <summary>The top-level fields of version-1 settings files that moved into the per-game sections (migration only).</summary>
    [Serializable]
    sealed class LegacySettingsV1
    {
        public int Version; // 0: a file from before versioning
        public string BindingOverrides = "";
        public bool ModernControls;
        public float ShoulderDistance = 120f;
        public bool Hp2CharacterModels, Hp2SpellVoices;
    }
}
