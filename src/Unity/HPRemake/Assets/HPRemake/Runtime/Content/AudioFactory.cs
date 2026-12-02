using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unreal.Formats.Audio;
using Unreal.Formats.Core;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>Decoded sound or music track plus the facts the browser shows.</summary>
    public sealed class DecodedAudio
    {
        public string Key;
        public bool IsMusic;
        public string Format;
        public SoundCodec Codec;
        public PcmAudio Pcm;
        /// <summary>The engine's looping flag (Sound.IsLooping); music: false (looping decided by script, uncertain).</summary>
        public bool Looping;
        /// <summary>Duration the game computes without decoding (FSoundData::GetPeriod, Engine.dll!0x7ec40).</summary>
        public double StoredDuration;
        public double DecodedDuration => Pcm?.Duration ?? 0;
        /// <summary>HP2 lip-sync amplitudes (50 per second, Sound.LipSync; USound flag 0x80), null when none.</summary>
        public byte[] LipSync;
        /// <summary>HP3 viseme lip sync (USound kind 2, FLipGenLipSync; H3.7 T1), null when none.</summary>
        public Hp3LipSync Visemes;
    }

    public sealed class AudioAsset
    {
        public DecodedAudio Data;
        public AudioClip Clip;
        /// <summary>Loop region in sample frames (-1 when none); AudioClip has no loop points, players use these.</summary>
        public int LoopStart => Data.Pcm?.LoopStart ?? -1;
        public int LoopEnd => Data.Pcm?.LoopEnd ?? -1;
    }

    /// <summary>Sound/Music exports → <see cref="PcmAudio"/> (worker thread, own MP2 decoder) → AudioClip (main thread).</summary>
    public sealed class AudioFactory
    {
        readonly GameContentSource _src;
        readonly ConcurrentDictionary<string, Lazy<Task<DecodedAudio>>> _decoded = new ConcurrentDictionary<string, Lazy<Task<DecodedAudio>>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, AudioAsset> _clips = new Dictionary<string, AudioAsset>(StringComparer.OrdinalIgnoreCase);

        internal AudioFactory(GameContentSource src) { _src = src; }

        public Task<DecodedAudio> DecodeAsync(AssetEntry entry) =>
            _decoded.GetOrAdd(entry.Key, k => new Lazy<Task<DecodedAudio>>(() => Task.Run(() =>
            {
                var (pkg, e) = _src.Open(entry);
                return Decode(pkg, e, entry.Key);
            }))).Value;

        /// <summary>Decodes by full path "Package.Group.Name" (sound or music).</summary>
        public Task<DecodedAudio> DecodeAsync(string fullPath) =>
            _decoded.GetOrAdd(fullPath, p => new Lazy<Task<DecodedAudio>>(() => Task.Run(() =>
                _src.TryResolve(p, null, out var pkg, out var e) ? Decode(pkg, e, p) : null))).Value;

        public static DecodedAudio Decode(Package pkg, ExportEntry e, string key)
        {
            if (e.ClassName == "Music")
            {
                var m = Music.Read(pkg, e);
                return new DecodedAudio { Key = key, IsMusic = true, Format = m.Format, Codec = m.Codec, Pcm = m.Decode(), StoredDuration = m.StoredDuration };
            }
            var s = Sound.Read(pkg, e);
            return new DecodedAudio { Key = key, Format = s.Format, Codec = s.Codec, Pcm = s.Decode(), Looping = s.IsLooping, StoredDuration = s.StoredDuration, LipSync = s.LipSync,
                                     Visemes = s.Hp3LipSyncKind == 2 ? Hp3LipSync.Parse(s.Hp3LipSyncData) : null };
        }

        public AudioAsset Get(AssetEntry entry) => Get(entry.Key, () => DecodeAsync(entry));
        public AudioAsset Get(string fullPath) => Get(fullPath, () => DecodeAsync(fullPath));

        AudioAsset Get(string key, Func<Task<DecodedAudio>> decode)
        {
            if (_clips.TryGetValue(key, out var a)) return a;
            DecodedAudio d;
            try { d = decode().Result; }
            catch (AggregateException ex) { throw ex.InnerException ?? ex; }
            if (d == null) return null;
            a = new AudioAsset { Data = d, Clip = ToClip(d.Pcm, key) };
            _clips[key] = a;
            return a;
        }

        /// <summary>PcmAudio → AudioClip (s16 / 32768 floats, interleaved, as PcmAudio.ToFloat).</summary>
        public static AudioClip ToClip(PcmAudio pcm, string name)
        {
            int frames = Math.Max(1, pcm.Frames);
            var clip = AudioClip.Create(name, frames, pcm.Channels, Math.Max(1, pcm.SampleRate), false);
            if (pcm.Frames > 0) clip.SetData(pcm.ToFloat(), 0);
            return clip;
        }

        public void Clear()
        {
            foreach (var a in _clips.Values) UnityObjects.Destroy(a.Clip);
            _clips.Clear();
            _decoded.Clear();
        }
    }
}
