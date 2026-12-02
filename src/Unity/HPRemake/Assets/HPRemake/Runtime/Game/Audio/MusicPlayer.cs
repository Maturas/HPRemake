using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Music presentation: plays player 1's PlayerPawn music state (Song, SongSection, Transition, PercentMusicVolume,
    /// bDontLoopSong — set by PlayerPawn.ClientSetMusic / ClientSetPercentMusicVolume from Engine.MusicEvent). Read every
    /// frame, so a load or rewind restores the right track (it restarts from its beginning: the play position is not
    /// simulation state).
    ///
    /// From UGalaxyAudioSubsystem::Update (Galaxy.dll!0x81f0), music part:
    /// • A change of Song/section is applied after the old track fades out: MTRAN_Fade 1/s, MTRAN_FastFade 3/s,
    ///   MTRAN_SlowFade 0.2/s from 1 down to −MusicVolume·0.002 (MusicVolume = the 0..255 setting); MTRAN_None/Instant/
    ///   Segue switch at once. The new track starts at full volume.
    /// • SongSection 255 = silence (MusicEvent.bSilence).
    /// • Whole-track loops (M3 plan; KnowWonder MP2 music); bDontLoopSong plays once.
    /// Gain = MusicVolume/255 (Default.ini MusicVolume=128) × PercentMusicVolume/100 (KnowWonder boost; PlayerPawn
    /// default 100, MusicEvents use up to 255) × our music/master volume settings, clamped to 1. **Uncertain**: the
    /// boost scaling happens in SetVolumes whose arguments the decompile lost; percent/100 matches the default of 100.
    /// </summary>
    public sealed class MusicPlayer : MonoBehaviour
    {
        public SimAudio Audio;
        /// <summary>UE1 MusicVolume setting (Default.ini: 128 of 255).</summary>
        public const float OriginalMusicVolume = 128f;

        public string CurrentSong { get; private set; }
        public string PendingSong { get; private set; }
        public float Fade { get; private set; } = 1f;
        public bool IsPlaying => _src != null && _src.isPlaying;

        AudioSource _src;
        MusicState _want;
        bool _haveWant;
        MusicTransition _pendingTransition;

        void Awake()
        {
            _src = gameObject.AddComponent<AudioSource>();
            _src.playOnAwake = false;
            _src.spatialBlend = 0f;
        }

        bool _forceRestart;
        string _forcedSong;

        /// <summary>
        /// The PlayMusic event of player 1 (PlayerPawn.ClientSetMusic): the audio device restarts the song even when it
        /// is the one already playing (its transition flag is set by every ClientSetMusic).
        /// </summary>
        public void OnPlayMusic(string song, byte section, MusicTransition transition, bool dontLoop)
        {
            string key = song == null || section == 255 ? null : song;
            if (key != null && key == CurrentSong) { _forceRestart = true; _forcedSong = key; _pendingTransition = transition; }
        }

        static string Key(in MusicState m) => m.Song == null || m.SongSection == 255 ? null : m.Song;

        /// <summary>
        /// K14 (owner 2026-11-13): while the in-game book (the pause menu) is open over a game, the game's music is paused
        /// and the book plays its own; it resumes where it was when the book closes (BookHost.Update sets this).
        /// </summary>
        public bool Suspended
        {
            get => _suspended;
            set
            {
                if (value == _suspended) return;
                _suspended = value;
                if (_src == null) return;
                if (value) _src.Pause(); else _src.UnPause();
            }
        }
        bool _suspended;

        void LateUpdate()
        {
            if (_suspended) return;
            if (Audio == null) return;
            if (Audio.State != null && Audio.State.TryReadMusic(Audio.MusicSlot, out var m)) { _want = m; _haveWant = true; }
            else if (!_haveWant) return;

            string want = Key(_want);
            float end = -OriginalMusicVolume * 0.002f;
            if (_forceRestart && want == _forcedSong && want == CurrentSong)
            {
                // Same song set again: fade out and restart it.
                _forceRestart = false;
                CurrentSong = null;
                _fading = true;
                PendingSong = want;
            }
            if (want != CurrentSong)
            {
                if (!_fading || want != PendingSong)
                {
                    PendingSong = want;
                    _fading = true;
                    _pendingTransition = _want.Transition;
                    if (CurrentSong == null || !IsPlaying) Fade = end; // nothing to fade out
                }
                float rate = _pendingTransition switch { MusicTransition.Fade => 1f, MusicTransition.FastFade => 3f, MusicTransition.SlowFade => 0.2f, _ => 0f };
                if (rate > 0f && Fade > end) Fade -= Time.unscaledDeltaTime * rate;
                if (rate <= 0f || Fade <= end) Switch();
            }
            else if (_fading) { _fading = false; PendingSong = CurrentSong; Fade = 1f; }
            if (CurrentSong != null && _src.clip == null) TryStart();
            float pct = _want.PercentMusicVolume / 100f;
            _src.volume = Mathf.Clamp01(OriginalMusicVolume / 255f * pct) * Mathf.Clamp01(Fade) * Audio.Master * Audio.MusicVolume;
        }

        bool _fading;

        void Switch()
        {
            _fading = false;
            _src.Stop();
            _src.clip = null;
            CurrentSong = PendingSong;
            Fade = 1f;
            TryStart();
        }

        void TryStart()
        {
            if (CurrentSong == null) return;
            var clip = Audio.Clip(CurrentSong);
            if (clip == null) return; // decoding
            _src.clip = clip.Clip;
            _src.loop = !_want.DontLoop;
            _src.time = 0f;
            _src.Play();
        }

        public void Stop()
        {
            _src.Stop();
            _src.clip = null;
            CurrentSong = PendingSong = null;
            _fading = false;
            Fade = 1f;
        }
    }
}
