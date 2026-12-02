using System;
using HPRemake.Content;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HPRemake.Game
{
    /// <summary>Volume categories (PLAN.md §4.6 audio). Sources multiply their volume by <see cref="Volume"/>.</summary>
    public enum AudioCategory { Music, Effects, Voice }

    /// <summary>Category volumes for audio sources (the master volume is AudioListener.volume, via HPRemake.Content.AudioMute).</summary>
    public static class AudioBus
    {
        static readonly float[] _v = { 1f, 1f, 1f };
        public static float Volume(AudioCategory c) => _v[(int)c];
        public static void Set(AudioCategory c, float v) => _v[(int)c] = Mathf.Clamp01(v);
        /// <summary>Dialogue text in the HUD (faithful default on; HudPresenter hides it when off).</summary>
        public static bool Subtitles = true;
    }

    /// <summary>
    /// Holds the current <see cref="GameSettings"/>, persists them and applies the machine-wide ones live
    /// (display, VSync, frame limit, render scale, filtering, masking rule, bloom, SSAO, audio). Per-view settings
    /// (FOV/aspect, AA, splitscreen layout, lighting mode, game speed, bindings) are applied by the game session,
    /// which listens to <see cref="Changed"/>.
    ///
    /// Window mode and resolution are only applied in a player that is not in batch mode — the editor and our
    /// automated runs never change the display mode (owner rule: windowed only; exclusive fullscreen is offered
    /// to players but never selected by tests).
    /// </summary>
    public sealed class SettingsService : MonoBehaviour
    {
        public static SettingsService Instance { get; private set; }

        public GameSettings Current { get; private set; } = GameSettings.Defaults();
        public string FilePath { get; private set; }
        /// <summary>Persist on every change (false in tests that must not touch the disk).</summary>
        public bool AutoSave = true;
        public event Action<GameSettings> Changed;

        /// <summary>Display-mode changes allowed (player builds outside batch mode only).</summary>
        public static bool AllowDisplayModeChanges => !Application.isEditor && !Application.isBatchMode;

        /// <summary>The last display mode requested (for tests and the HUD; also recorded when not applied).</summary>
        public FullScreenMode RequestedScreenMode { get; private set; } = FullScreenMode.Windowed;

        float? _originalRenderScale;
        bool? _originalSsaoActive;
        ScriptableRendererFeature _ssao;
        Volume _volume;
        VolumeProfile _profile;
        Bloom _bloom;

        public static SettingsService Ensure(string path = null, bool autoSave = true)
        {
            if (Instance != null) return Instance;
            var go = new GameObject("HP Remake Settings");
            DontDestroyOnLoad(go);
            var s = go.AddComponent<SettingsService>();
            s.AutoSave = autoSave;
            s.FilePath = path ?? SettingsStore.DefaultPath;
            s.Current = SettingsStore.Load(s.FilePath);
            s.Apply();
            return s;
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            // Assets edited at runtime (render scale on the URP asset, SSAO feature state) are put back so the editor
            // never saves our runtime values into Assets/ (no settings churn in the repository).
            var urp = UniversalRenderPipeline.asset;
            if (urp != null && _originalRenderScale.HasValue) urp.renderScale = _originalRenderScale.Value;
            if (_ssao != null && _originalSsaoActive.HasValue) _ssao.SetActive(_originalSsaoActive.Value);
            if (_profile != null) Destroy(_profile);
        }

        /// <summary>Edits the settings, applies them live, saves and notifies.</summary>
        public void Set(Action<GameSettings> edit)
        {
            edit(Current);
            Current.Sanitize();
            Apply();
            if (AutoSave && !string.IsNullOrEmpty(FilePath))
            {
                try { SettingsStore.Save(Current, FilePath); }
                catch (Exception ex) { Debug.LogWarning($"[Settings] save failed: {ex.Message}"); }
            }
            Changed?.Invoke(Current);
        }

        public void Replace(GameSettings s) => Set(c => JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(s), c));

        /// <summary>Applies every machine-wide setting now.</summary>
        public void Apply()
        {
            var s = Current;
            ApplyDisplay(s);
            QualitySettings.vSyncCount = s.VSync ? 1 : 0;
            Application.targetFrameRate = s.FrameLimit > 0 ? s.FrameLimit : -1;

            var urp = UniversalRenderPipeline.asset;
            if (urp != null)
            {
                _originalRenderScale ??= urp.renderScale;
                urp.renderScale = s.RenderScale;
            }

            var src = GameContentSource.Shared;
            if (src != null) src.Textures.Filtering = s.TextureFiltering;
            MaterialLibrary.Masking = s.MaskedTextures; // existing materials are rebuilt by the session (level reload)

            ApplyBloom(s.Bloom);
            ApplySsao(s.Ssao);

            AudioMute.Master = s.MasterVolume; // AudioListener.volume, 0 while muted (-mute, test runs)
            AudioBus.Set(AudioCategory.Music, s.MusicVolume);
            AudioBus.Set(AudioCategory.Effects, s.EffectsVolume);
            AudioBus.Set(AudioCategory.Voice, s.VoiceVolume);
            AudioBus.Subtitles = s.Subtitles;
        }

        void ApplyDisplay(GameSettings s)
        {
            var mode = s.WindowMode switch
            {
                WindowMode.BorderlessWindow => FullScreenMode.FullScreenWindow,
                WindowMode.ExclusiveFullscreen => FullScreenMode.ExclusiveFullScreen,
                _ => FullScreenMode.Windowed,
            };
            RequestedScreenMode = mode;
            if (!AllowDisplayModeChanges) return;
            int w = s.ResolutionWidth > 0 ? s.ResolutionWidth : Screen.width;
            int h = s.ResolutionHeight > 0 ? s.ResolutionHeight : Screen.height;
            if (mode == FullScreenMode.FullScreenWindow && s.ResolutionWidth <= 0)
            {
                w = Screen.currentResolution.width;
                h = Screen.currentResolution.height;
            }
            if (Screen.width != w || Screen.height != h || Screen.fullScreenMode != mode)
                Screen.SetResolution(w, h, mode);
        }

        void ApplyBloom(bool on)
        {
            if (!on && _volume == null) return;
            if (_volume == null)
            {
                var go = new GameObject("HP Remake post-process volume");
                go.transform.SetParent(transform, false);
                _volume = go.AddComponent<Volume>();
                _volume.isGlobal = true;
                _volume.priority = 10;
                _profile = ScriptableObject.CreateInstance<VolumeProfile>();
                _profile.name = "HP Remake runtime profile";
                _bloom = _profile.Add<Bloom>(true);
                _bloom.intensity.Override(0.6f);
                _bloom.threshold.Override(1.0f);
                _bloom.scatter.Override(0.6f);
                _volume.sharedProfile = _profile;
            }
            _bloom.active = on;
            _volume.enabled = on;
        }

        void ApplySsao(bool on)
        {
            if (_ssao == null)
            {
                var urp = UniversalRenderPipeline.asset;
                if (urp == null) return;
                foreach (var data in urp.rendererDataList)
                {
                    if (data == null) continue;
                    foreach (var f in data.rendererFeatures)
                        if (f is ScreenSpaceAmbientOcclusion) { _ssao = f; break; }
                    if (_ssao != null) break;
                }
                if (_ssao == null) return; // renderer without the feature (run HP Remake/M2 Setup)
                _originalSsaoActive = _ssao.isActive;
            }
            _ssao.SetActive(on);
        }

        /// <summary>True when the SSAO renderer feature exists and is active (tests).</summary>
        public bool SsaoActive => _ssao != null && _ssao.isActive;
        public bool BloomActive => _volume != null && _volume.enabled && _bloom != null && _bloom.active;
    }
}
