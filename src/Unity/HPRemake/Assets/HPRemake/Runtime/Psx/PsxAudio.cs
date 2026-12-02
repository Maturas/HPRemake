using System.Collections.Generic;
using Psx.Vm;
using UnityEngine;

namespace HPRemake.Psx
{
    /// <summary>
    /// P1.2: plays the VM's sound voices (<see cref="PsxSound"/>) through Unity AudioSources: each voice = one 2D
    /// AudioSource (the PS1 pans by left/right volume, no 3D spatialisation), clip = the decoded SPU ADPCM sample /
    /// speech stream at its own rate, pitch = ratio / 4096, volume = vol/127 x the louder side, pan from left vs right.
    /// Looping samples (ADPCM loop flags) loop. Muting (-mute, test runs) is the master volume (AudioListener.volume),
    /// so everything here stays silent in automated runs while the AudioSource state remains inspectable.
    /// P1.3 (p1next): each voice runs the SPU ADSR envelope and keeps the phase-inverted "behind" side (PsxVoiceFilter);
    /// Stop is a key off (release). Reverb: neither game enables it on any voice (the EON register is only cleared by
    /// SpuInit, HP1 !0x69038 / HP2 !0x6E138), so there is none to reproduce. P1.3: a looping voice repeats from its ADPCM loop-start block (the SPU repeat address).
    /// </summary>
    public sealed class PsxAudio : MonoBehaviour, IPsxSoundOut
    {
        public PsxSound Sound;
        readonly Dictionary<int, AudioSource> _voices = new Dictionary<int, AudioSource>();
        readonly Stack<AudioSource> _free = new Stack<AudioSource>();
        readonly Dictionary<string, (AudioClip clip, bool loops)> _clips = new Dictionary<string, (AudioClip, bool)>();
        /// <summary>Voices started / currently playing (for logs and tests).</summary>
        public int Started { get; private set; }
        public int Playing { get { int n = 0; foreach (var s in _voices.Values) if (s.isPlaying) n++; return n; } }

        /// <summary>P1.3 round 6 (FB1119 P4 check, automation log): the driver's live voices and what Unity does with them:
        /// playing, virtual (dropped by Unity's voice manager), audible (volume &gt; 0) and audible-but-virtual (the cut-outs
        /// P4 is about), the stream voices (priority 32) and the releasing (key-off) voices.</summary>
        public string Stats()
        {
            int live = _voices.Count, playing = 0, virt = 0, audible = 0, audibleVirtual = 0, streams = 0, streamsVirtual = 0, rel = 0, relVirtual = 0;
            foreach (var s in _voices.Values)
            {
                if (!s.isPlaying) continue;
                playing++;
                bool v = s.isVirtual, a = s.volume > 0.001f;
                if (v) virt++;
                if (a) audible++;
                if (a && v) audibleVirtual++;
                if (s.priority < 128) { streams++; if (v) streamsVirtual++; }
            }
            foreach (var (_, s) in _releasing) if (s.isPlaying) { rel++; if (s.isVirtual) relVirtual++; }
            return $"started {Started} live {live} playing {playing} virtual {virt} audible {audible} audibleVirtual {audibleVirtual} streams {streams} streamsVirtual {streamsVirtual} releasing {rel} releasingVirtual {relVirtual} realVoices {AudioSettings.GetConfiguration().numRealVoices}";
        }

        readonly Dictionary<string, (short[] pcm, int rate, int loopStart)> _loopPcm = new Dictionary<string, (short[], int, int)>();
        readonly Dictionary<int, AudioClip> _voiceClips = new Dictionary<int, AudioClip>();

        (AudioClip clip, bool loops) Clip(PsxSoundRef r)
        {
            string key = r.ToString();
            if (_clips.TryGetValue(key, out var e)) return e;
            var pcm = Sound.Pcm(r, out int rate, out bool loops, out int loopStart);
            int ch = Sound.Channels(r);   // FB1119 P5: stereo streams (the music) are 2-channel clips
            if (pcm.Length == 0 || rate <= 0) { _clips[key] = (null, false); return _clips[key]; }
            if (loops && loopStart > 0)
            {
                // P1.3: the voice loops from its repeat address, not the start: played through a per-voice reader
                _loopPcm[key] = (pcm, Mathf.Clamp(rate, 1000, 96000), loopStart);
                _clips[key] = (null, true);
                return _clips[key];
            }
            var f = new float[pcm.Length];
            for (int i = 0; i < pcm.Length; i++) f[i] = pcm[i] / 32768f;
            var c = AudioClip.Create("psx " + key, pcm.Length / ch, ch, Mathf.Clamp(rate, 1000, 96000), false);
            c.SetData(f, 0);
            _clips[key] = (c, loops);
            return _clips[key];
        }

        /// <summary>P1.3: a streamed clip whose reader walks the samples like the SPU voice (intro once, then the loop region).</summary>
        AudioClip LoopClip(string key, int ch)
        {
            var (pcm, rate, loopStart) = _loopPcm[key];
            var reader = new global::Psx.Formats.Audio.SpuVoiceReader(pcm, true, loopStart, ch);
            // Unity re-positions a looping streamed clip at its end; the reader keeps its own position (set position = restart only at 0 before any read)
            bool started = false;
            return AudioClip.Create("psx loop " + key, pcm.Length / ch, ch, rate, true,
                data => { started = true; reader.Read(data); },
                pos => { if (!started && pos == 0) reader.Restart(); });
        }

        AudioSource Source()
        {
            if (_free.Count > 0) return _free.Pop();
            var go = new GameObject("psx voice");
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false; s.spatialBlend = 0f; s.dopplerLevel = 0f;
            go.AddComponent<PsxVoiceFilter>();
            return s;
        }

        /// <summary>P1.3 (p1next): volume and pan go to the voice's filter as signed left / right gains (phase-inverted
        /// "behind" side kept); the AudioSource plays centred.
        /// FB1119 P4: the AudioSource volume is the louder side's gain and the filter gets the gains normalised by it, so
        /// Unity's voice manager sees each voice's real loudness. With every source at volume 1 (P1.3), the many silent
        /// positional loops of a level (out of range: gains 0) looked as loud as the footsteps and casts; beyond the 32
        /// real voices (Dungeon hub: up to 30 driver voices, 140 started silent in 600 frames) Unity virtualised voices
        /// arbitrarily and the audible effects cut in and out.</summary>
        static void Mix(AudioSource s, int vol, int pitch, int left, int right)
        {
            var (gl, gr) = PsxSound.ChannelGains(vol, left, right);
            float m = Mathf.Max(Mathf.Abs(gl), Mathf.Abs(gr));
            s.volume = m;
            s.panStereo = 0f;
            s.GetComponent<PsxVoiceFilter>().SetGains(m > 0 ? gl / m : 0, m > 0 ? gr / m : 0);
            s.pitch = Mathf.Clamp(pitch / 4096f, 0.05f, 3f);
        }

        void IPsxSoundOut.Start(int voice, PsxSoundRef r, int vol, int pitch, int left, int right)
        {
            StopVoice(voice);
            var (clip, loops) = Clip(r);
            string key = r.ToString();
            if (clip == null && _loopPcm.ContainsKey(key)) { clip = LoopClip(key, Sound.Channels(r)); _voiceClips[voice] = clip; }
            if (clip == null) return;
            var s = Source();
            s.priority = r.Kind == 4 ? 32 : 128;   // FB1119: streams (music, speech, ambience) before effects when Unity must drop voices
            s.clip = clip;
            s.loop = loops;
            var (a1, a2) = Sound.Adsr(r);
            var (gl, gr) = PsxSound.ChannelGains(vol, left, right);
            s.GetComponent<PsxVoiceFilter>().Begin(a1, a2, gl, gr);
            Mix(s, vol, pitch, left, right);
            s.Play();
            _voices[voice] = s;
            Started++;
        }

        void IPsxSoundOut.Stop(int voice) => ReleaseVoice(voice);

        /// <summary>P1.3 (p1next): key off — the voice runs its ADSR release, then its source is recycled.</summary>
        void ReleaseVoice(int voice)
        {
            if (!_voices.TryGetValue(voice, out var s)) return;
            _voices.Remove(voice);
            s.GetComponent<PsxVoiceFilter>().KeyOff();
            _voiceClips.TryGetValue(voice, out var clip);
            _voiceClips.Remove(voice);
            _releasing.Add((clip, s));
        }

        readonly List<(AudioClip clip, AudioSource s)> _releasing = new List<(AudioClip, AudioSource)>();

        void Update()
        {
            for (int i = _releasing.Count - 1; i >= 0; i--)
            {
                var (v, s) = _releasing[i];
                if (s.GetComponent<PsxVoiceFilter>().Finished || !s.isPlaying && !_paused) { _releasing.RemoveAt(i); Recycle(v, s); }
            }
        }

        void Recycle(AudioClip vc, AudioSource s)
        {
            s.Stop();
            s.clip = null;
            if (vc != null) { if (Application.isPlaying) Destroy(vc); else DestroyImmediate(vc); }
            _free.Push(s);
        }

        public void StopVoice(int voice)
        {
            if (!_voices.TryGetValue(voice, out var s)) return;
            s.Stop();
            s.clip = null;
            if (_voiceClips.TryGetValue(voice, out var vc)) { _voiceClips.Remove(voice); if (vc != null) { if (Application.isPlaying) Destroy(vc); else DestroyImmediate(vc); } }
            _voices.Remove(voice);
            _free.Push(s);
        }

        void IPsxSoundOut.Update(int voice, int vol, int pitch, int left, int right)
        {
            if (_voices.TryGetValue(voice, out var s)) Mix(s, vol, pitch, left, right);
        }

        public void StopAll()
        {
            foreach (var (v, s) in _releasing) Recycle(v, s);
            _releasing.Clear();
            foreach (var v in new List<int>(_voices.Keys)) StopVoice(v);
        }

        bool _paused;

        public void SetPaused(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            foreach (var source in _voices.Values)
            {
                if (paused) source.Pause();
                else source.UnPause();
            }
        }

        void OnDestroy()
        {
            foreach (var c in _clips.Values) if (c.clip != null) Destroy(c.clip);
        }
    }
}


