using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.Networking;

namespace HPRemake.Game
{
    /// <summary>
    /// HP2's streamed music (KW v79 Actor.PlayMusic / StopMusic / StopAllMusic → UALAudioSubsystem; HP.Sim events
    /// "StreamMusic" (Data = song, A = fade-in seconds, SoundId = handle) and "StopStreamMusic" (SoundId = handle, 0 = all;
    /// A = fade-out seconds)). The songs are the install's Music\&lt;song&gt;.ogg files (Ogg Vorbis), decoded by Unity's own
    /// Ogg support from the local file (no third-party decoder in the player).
    /// **Not the original / uncertain:** songs loop (UALAudioSubsystem's loop flag is not read yet); a level change stops
    /// every song (the engine's audio cleanup on LoadMap is assumed); the volume is the remake's master × music setting.
    /// Muted runs (-mute / tests) hold the listener at 0 (AudioMute): <see cref="Log"/> and <see cref="Playing"/> are the evidence.
    /// </summary>
    public sealed class Hp2StreamMusic : MonoBehaviour
    {
        sealed class Song
        {
            public int Handle;
            public string Name;
            /// <summary>The song the simulation asked for (Name may differ by a setting, <see cref="SongFor"/>).</summary>
            public string Asked;
            public AudioSource Source;
            public float Fade, FadeTarget, FadeRate;
            public float StartSeconds;
            public bool Loading;
            public bool Loop = true;
        }

        /// <summary>The HP2 install folder (its Music\ holds the songs).</summary>
        public string Root;
        /// <summary>
        /// H3.3, HP3 (Actor.PlayMusic(Song, FadeInTime, bLoop, bStab) → UALAudioSubsystem::PlayMusic, HP3 ALAudio.dll!0x10006120):
        /// a non-stab song first stops every song with its fade time (event B = 1: stab), and loops only when asked (C = 1).
        /// HP3's songs are the install's music\&lt;song&gt;.ogg (the same Ogg Vorbis path as HP2).
        /// </summary>
        public bool Hp3Rules;
        public SimAudio Audio;
        const string ResumeStreamMusic = "ResumeStreamMusic";
        readonly List<Song> _songs = new List<Song>();
        /// <summary>"tick:start song #handle", "tick:playing song (len s)", "tick:stop #handle", … (tests, logs).</summary>
        public readonly List<string> Log = new List<string>();

        /// <summary>Names of the songs whose clip is loaded and playing now.</summary>
        public List<string> Playing
        {
            get
            {
                var l = new List<string>();
                foreach (var s in _songs) if (s.Source != null && s.Source.isPlaying) l.Add(s.Name);
                return l;
            }
        }

        public void OnEvents(IReadOnlyList<SimEvent> events)
        {
            if (events == null) return;
            foreach (var e in events)
            {
                if (e.Type == ResumeStreamMusic)
                {
                    if (!_songs.Exists(s => s.Handle == e.SoundId)) Play(e.Tick, e.Data, 0f, e.SoundId, e.C != 0f, e.B);
                }
                else if (e.Type == "StreamMusic")
                {
                    if (Hp3Rules && e.B == 0f) Stop(e.Tick, 0, e.A);
                    bool joiningTrack = !Hp3Rules && e.C != 0f;
                    // Ready can repeat the current tracks already sent on connect.
                    if (joiningTrack && _songs.Exists(s => s.Handle == e.SoundId)) continue;
                    Play(e.Tick, e.Data, e.A, e.SoundId, !Hp3Rules || e.C != 0f, joiningTrack ? e.B : 0f);
                }
                else if (e.Type == "StopStreamMusic") Stop(e.Tick, e.SoundId, e.A);
            }
        }

        /// <summary>Current tracks for a joining guest, with playback position in seconds (B).</summary>
        public void ReadJoiningTracks(List<SimEvent> events)
        {
            foreach (var s in _songs)
            {
                if (s.FadeTarget <= 0f || Hp3Rules && !s.Loading && (s.Source == null || !s.Source.isPlaying)) continue;
                events.Add(new SimEvent
                {
                    Type = Hp3Rules ? ResumeStreamMusic : "StreamMusic",
                    Data = s.Asked ?? s.Name, SoundId = s.Handle,
                    B = s.Source != null ? s.Source.time : s.StartSeconds,
                    C = s.Loop ? 1f : 0f,
                });
            }
        }

        string FileOf(string song)
        {
            if (string.IsNullOrEmpty(song) || string.IsNullOrEmpty(Root)) return null;
            string dir = Path.Combine(Root, "Music");
            foreach (var c in new[] { song, song + ".ogg" })
            {
                string f = Path.Combine(dir, c);
                if (File.Exists(f)) return f;
            }
            return null;
        }

        /// <summary>Not the original (setting "Basilisk: final music throughout", FB1119 L74, default off): HP2's Basilisk
        /// fight plays its final stage's track in every stage.</summary>
        public bool BasiliskFinalMusic;

        /// <summary>The first Basilisk stage's track (17150BasiliskIntroV2 line 307) and the final stage's
        /// (17170VoldRevealedV2 line 31).</summary>
        public const string BasiliskStage1Song = "Basil_fight_phase1", BasiliskFinalSong = "Basil_fight_phase2";

        /// <summary>
        /// The song played for the simulation's <paramref name="song"/>. Not the original (setting, default off): with
        /// <see cref="BasiliskFinalMusic"/> the first stage's Basil_fight_phase1 is replaced by Basil_fight_phase2.
        /// Everything else (and the setting off) as the simulation asks.
        /// </summary>
        public string SongFor(string song) =>
            BasiliskFinalMusic && !Hp3Rules && string.Equals(song, BasiliskStage1Song, StringComparison.OrdinalIgnoreCase) ? BasiliskFinalSong : song;

        void Play(int tick, string song, float fadeIn, int handle, bool loop, float startSeconds)
        {
            string asked = song;
            song = SongFor(song);
            if (!string.Equals(asked, song, StringComparison.Ordinal)) Note($"{tick}:setting: {asked} -> {song}");
            string file = FileOf(song);
            if (file == null) { Note($"{tick}:missing {song} #{handle}"); Debug.LogWarning($"[HP2 music] song '{song}' not found in {Root}\\Music"); return; }
            var s = new Song { Handle = handle, Name = song, Asked = asked, Fade = fadeIn > 0f ? 0f : 1f, FadeTarget = 1f, FadeRate = fadeIn > 0f ? 1f / fadeIn : 0f, Loading = true, Loop = loop, StartSeconds = startSeconds };
            _songs.Add(s);
            Note($"{tick}:start {song} #{handle} fade {fadeIn:0.##}{(loop ? "" : " once")}");
            Debug.Log($"[HP2 music] stream {song} (handle {handle}, fade-in {fadeIn:0.##} s)");
            StartCoroutine(Load(s, file));
        }

        IEnumerator Load(Song s, string file)
        {
            using (var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(file).AbsoluteUri, AudioType.OGGVORBIS))
            {
                yield return req.SendWebRequest();
                s.Loading = false;
                if (!_songs.Contains(s)) yield break; // stopped while loading
                if (req.result != UnityWebRequest.Result.Success) { Debug.LogWarning($"[HP2 music] {s.Name}: {req.error}"); _songs.Remove(s); yield break; }
                var clip = DownloadHandlerAudioClip.GetContent(req);
                clip.name = s.Name;
                s.Source = gameObject.AddComponent<AudioSource>();
                s.Source.clip = clip;
                s.Source.loop = s.Loop;
                s.Source.spatialBlend = 0f;
                s.Source.playOnAwake = false;
                ApplyVolume(s);
                if (s.StartSeconds > 0f && clip.length > 0f) s.Source.time = s.StartSeconds % clip.length;
                s.Source.Play();
                Note($"{Time.frameCount}f:playing {s.Name} ({clip.length:0.0} s)");
                Debug.Log($"[HP2 music] playing {s.Name}: {clip.length:0.0} s, {clip.channels} ch, {clip.frequency} Hz");
            }
        }

        void Stop(int tick, int handle, float fadeOut)
        {
            Note($"{tick}:stop #{handle} fade {fadeOut:0.##}");
            foreach (var s in _songs)
                if (handle == 0 || s.Handle == handle)
                {
                    s.FadeTarget = 0f;
                    s.FadeRate = fadeOut > 0f ? 1f / fadeOut : 0f;
                    if (s.FadeRate == 0f) s.Fade = 0f;
                }
        }

        /// <summary>Every song stops at once (level change, session end).</summary>
        public void StopAll()
        {
            foreach (var s in _songs) if (s.Source != null) { s.Source.Stop(); Destroy(s.Source.clip); Destroy(s.Source); }
            if (_songs.Count > 0) Note("stop all (level change)");
            _songs.Clear();
        }

        void ApplyVolume(Song s)
        {
            if (s.Source == null) return;
            float master = Audio != null ? Audio.Master * Audio.MusicVolume : 1f;
            s.Source.volume = Mathf.Clamp01(s.Fade) * master * (MusicPlayer.OriginalMusicVolume / 255f);
        }

        void Update()
        {
            for (int i = _songs.Count - 1; i >= 0; i--)
            {
                var s = _songs[i];
                if (s.FadeRate > 0f) s.Fade = Mathf.MoveTowards(s.Fade, s.FadeTarget, s.FadeRate * Time.unscaledDeltaTime);
                else s.Fade = s.FadeTarget;
                ApplyVolume(s);
                if (s.FadeTarget <= 0f && s.Fade <= 0f && !s.Loading)
                {
                    if (s.Source != null) { s.Source.Stop(); Destroy(s.Source.clip); Destroy(s.Source); }
                    _songs.RemoveAt(i);
                }
            }
        }

        void Note(string s) { if (Log.Count < 200) Log.Add(s); }

        void OnDestroy() => StopAll();
    }
}
