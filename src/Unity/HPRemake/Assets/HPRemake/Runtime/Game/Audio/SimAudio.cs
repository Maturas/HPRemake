using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Audio presentation of the simulation (M3 §2.8): sim sound events and ambient sources go through the UE1 channel
    /// rules of <see cref="Ue1AudioMixer"/> (16 channels, actor+slot replacement, priorities) and play on 2D Unity
    /// AudioSources whose volume/pan/pitch the mixer computes against the viewer (player 1's view: the original has
    /// one viewport and hears from its camera, UGalaxyAudioSubsystem::PlaySound uses the viewport actor's ViewTarget).
    /// Music follows player 1's PlayerPawn music state (<see cref="MusicPlayer"/>). Never writes simulation state.
    /// Clips are decoded on worker threads; a sound whose clip is still decoding starts late at its elapsed position.
    /// </summary>
    public sealed class SimAudio : MonoBehaviour
    {
        public GameContentSource Content;
        public IPresentationSource State;
        public IPoseSource Poses;
        /// <summary>The listener: player 1's camera (null → no positional update; everything plays centred).</summary>
        public Transform Listener;
        public Ue1AudioMixer Mixer { get; private set; }
        public MusicPlayer Music { get; private set; }

        /// <summary>
        /// The player slot whose pawn's music this machine plays (the original: the viewport's PlayerPawn): 0 (player 1)
        /// on every machine, an online client without a player 1 in the session uses its first local player's.
        /// </summary>
        public int MusicSlot;

        /// <summary>Volumes (settings): master × effects / voice / music.</summary>
        public float Master = 1f, Effects = 1f, Voice = 1f, MusicVolume = 1f;

        /// <summary>Sounds started / dropped since creation (tests, tour log).</summary>
        public int Started { get; private set; }
        public int Dropped { get; private set; }
        public readonly List<string> RecentSounds = new List<string>();
        /// <summary>When set, every PlaySound event is appended as "tick,actor,sound,slot,nooverride,volume,radius,result" (tour).</summary>
        public List<string> EventLog;

        AudioSource[] _sources;
        int[] _generation;
        readonly List<AmbientSoundState> _ambient = new List<AmbientSoundState>();
        readonly Dictionary<string, AudioAsset> _clips = new Dictionary<string, AudioAsset>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Task<DecodedAudio>> _decoding = new Dictionary<string, Task<DecodedAudio>>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Sounds that could not be loaded (not found / failed to decode) since the last <see cref="ClearCache"/> (H2.15 audit, tests).</summary>
        public IReadOnlyCollection<string> MissingClips => _missing;

        /// <summary>The Unity source of mixer channel <paramref name="i"/> has a clip and is playing (H2.15 audit, tests; muted runs check the
        /// clip state, never the output).</summary>
        public bool SourcePlaying(int i) => _sources != null && i >= 0 && i < _sources.Length && _sources[i] != null && _sources[i].clip != null && _sources[i].isPlaying;

        /// <summary>Engine.Actor.ESoundSlot: SLOT_None, Misc, Pain, Interact, Ambient, Talk (5), Interface. Voice = SLOT_Talk.</summary>
        public const int SlotTalk = 5;
        bool UsesHp2Audio => Content?.Game.Game == Unreal.Formats.Core.GameId.HP2;

        bool UsesHp3Audio => Content?.Game.Game == Unreal.Formats.Core.GameId.HP3;

        /// <summary>
        /// H3.8: HP3's own device rules (HP.Sim.Ue2AudioDevice: UALAudioSubsystem of HP3's ALAudio.dll — OpenAL inverse
        /// distance with the radius as reference, priorities, SLOT_Talk 100, ambient sounds within 100 × SoundRadius, zone
        /// occlusion). Null for HP1/HP2. Its 32 sources are mirrored into <see cref="Mixer"/>'s channels every frame (the
        /// players, lip sync and tests read those).
        /// </summary>
        public HP.Sim.Ue2AudioDevice Ue2 { get; private set; }
        /// <summary>HP3: what the device needs to know about an actor (null: nothing known) — SoundOcclusion, whether it is
        /// a Mover (never occluded), and whether it is the viewer's pawn or owned by it (ClientHearSound / the own ambient).</summary>
        public Func<int, (byte occlusion, bool mover, bool ownedByViewer)?> Ue2ActorInfo;
        /// <summary>HP3: the BSP's zone of a point (UModel::PointRegion), the level's zone connectivity, and a line check
        /// (true = nothing blocks) of the BSP (and, with the second argument, static meshes: OCCLUSION_StaticMeshes).</summary>
        public Func<HP.Sim.Vector, int> Ue2ZoneOf;
        public Func<HP.Sim.Vector, HP.Sim.Vector, bool, bool> Ue2LineClear;
        /// <summary>HP3: the ViewTarget's location (SoundPriority / CanHearSound distances); null → the camera.</summary>
        public Func<HP.Sim.Vector?> Ue2ViewTarget;
        double _ue2Clock;
        int[] _ue2Gen;
        readonly List<HP.Sim.Ue2AudioDevice.Ambient> _ue2Ambient = new List<HP.Sim.Ue2AudioDevice.Ambient>();
        readonly Dictionary<int, HP.Sim.Ue2AudioDevice.Ambient> _ue2AmbientById = new Dictionary<int, HP.Sim.Ue2AudioDevice.Ambient>();

        /// <summary>HP3: sets the level's zone distance table (ULevel::ZoneDist from the BSP zones' Connectivity).</summary>
        public void SetUe2Zones(ulong[] connectivity)
        {
            if (Ue2 != null) Ue2.ZoneDist = connectivity != null && connectivity.Length > 0 ? HP.Sim.Ue2AudioDevice.ComputeZoneDist(connectivity) : null;
        }

        void Awake()
        {
            // HP2 Default.ini uses the 32-channel mixer. HP1 uses 16. HP3: ALAudio Channels=32 (H3.8).
            int channels = UsesHp2Audio || UsesHp3Audio ? 32 : Ue1AudioMixer.DefaultChannels;
            Mixer = new Ue1AudioMixer(channels) { AlAudioGain = UsesHp2Audio };   // FB1119 L65: HP2's ALAudio gain rule
            if (UsesHp3Audio)
            {
                Ue2 = new HP.Sim.Ue2AudioDevice(channels);
                _ue2Gen = new int[channels];
                Ue2.IsAudibleAt = Ue2Audible;
                Ue2.ZoneOf = p => Ue2ZoneOf != null ? Ue2ZoneOf(p) : 0;
                Ue2.ActorOcclusion = id => Ue2ActorInfo?.Invoke(id)?.occlusion ?? 0;
                Ue2.ActorLocation = id => { var p = ActorPosition(id); return (p.ok, new HP.Sim.Vector(p.x, p.y, p.z)); };
                Ue2.ActorAmbient = id => _ue2AmbientById.TryGetValue(id, out var a) ? a : (HP.Sim.Ue2AudioDevice.Ambient?)null;
            }
            _voices = new HP.Sim.SoundVoices(channels);
            _sources = new AudioSource[Mixer.Channels.Length];
            _generation = new int[_sources.Length];
            for (int i = 0; i < _sources.Length; i++)
            {
                var go = new GameObject($"Channel {i}");
                go.transform.SetParent(transform, false);
                var s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f; // the mixer computes UE1 attenuation and pan itself
                s.dopplerLevel = 0f;
                _sources[i] = s;
                _generation[i] = -1;
            }
            Music = gameObject.AddComponent<MusicPlayer>();
            Music.Audio = this;
        }

        /// <summary>Clip lookup with worker-thread decoding; null while decoding or when the sound does not exist.</summary>
        public AudioAsset Clip(string path)
        {
            if (string.IsNullOrEmpty(path) || Content == null || _missing.Contains(path)) return null;
            if (_clips.TryGetValue(path, out var a))
            {
                // O2: a clip released by the shared content cache (an in-process host's level change rebuilds it under
                // the guest's session) is decoded again instead of being played destroyed.
                if (a != null && a.Clip != null) return a;
                _clips.Remove(path);
            }
            // Not the original (option "HP2 spell voice lines", HP1): "hp2:"-prefixed paths come from the HP2 install.
            var src = Content;
            string key = path;
            if (path.StartsWith(Hp2SpellVoices.Prefix, StringComparison.Ordinal))
            {
                src = Hp2VoiceContent;
                key = path.Substring(Hp2SpellVoices.Prefix.Length);
                if (src == null) return null;
            }
            if (!_decoding.TryGetValue(path, out var t)) { _decoding[path] = t = src.Audio.DecodeAsync(key); }
            if (!t.IsCompleted) return null;
            _decoding.Remove(path);
            if (t.IsFaulted || t.Result == null) { _missing.Add(path); Debug.LogWarning($"[Audio] {path}: {(t.Exception?.InnerException?.Message ?? "not found")}"); return null; }
            try { a = src.Audio.Get(key); }
            catch (Exception ex) { _missing.Add(path); Debug.LogWarning($"[Audio] {path}: {ex.Message}"); return null; }
            _clips[path] = a;
            return a;
        }

        /// <summary>Starts decoding a clip now (cut-scene dialog is known a few ticks ahead).</summary>
        public void Prefetch(string path) => Clip(path);

        /// <summary>Feeds the events of one tick (called after every simulation tick).</summary>
        public void OnTick(IReadOnlyList<SimEvent> events)
        {
            if (events == null) return;
            var l = CurrentListener();
            foreach (var ev in events)
            {
                var e = ev;
                if (Ue2 == null && Hp2VoiceContent != null && e.Type == "PlaySound") e = SwapSpellVoice(e);
                if (Ue2 != null && (e.Type == "PlaySound" || e.Type == "StopSound"))
                {
                    Ue2Event(e);
                    continue;
                }
                if (e.Type == "PlaySound")
                {
                    if (string.IsNullOrEmpty(e.Data) || e.Data == "None") continue;
                    if (!Hears(e, l, out float heardVolume))
                    {
                        Dropped++; Unheard++;
                        EventLog?.Add($"{e.Tick},{e.ActorId},{e.Data},{e.Slot},{(e.NoOverride ? 1 : 0)},{e.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture)},{e.Radius.ToString(System.Globalization.CultureInfo.InvariantCulture)},unheard");
                        continue;
                    }
                    var clip = Clip(e.Data);
                    // A sound object that does not exist is None in the original: PlaySound returns before taking a
                    // channel (UGalaxyAudioSubsystem::PlaySoundW).
                    if (clip == null && _missing.Contains(e.Data)) { Dropped++; EventLog?.Add($"{e.Tick},{e.ActorId},{e.Data},{e.Slot},0,0,0,missing"); continue; }
                    double len = clip != null ? clip.Clip.length / Math.Max(0.05, e.Pitch > 0 ? e.Pitch : 1f) : (e.Duration > 0 ? e.Duration : 0);
                    bool loop = clip != null && clip.Data.Looping;
                    var heard = e;
                    heard.Volume = heardVolume;
                    int ch = PlayThroughVoices(heard, l, len, loop);
                    if (ch >= 0) Started++; else Dropped++;
                    if (EventLog != null) EventLog.Add($"{e.Tick},{e.ActorId},{e.Data},{e.Slot},{(e.NoOverride ? 1 : 0)},{e.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture)},{e.Radius.ToString(System.Globalization.CultureInfo.InvariantCulture)},{(ch >= 0 ? "started" : "dropped")}");
                    if (RecentSounds.Count >= 64) RecentSounds.RemoveAt(0);
                    RecentSounds.Add($"{e.Tick}:{e.Data}{(ch < 0 ? " (dropped)" : "")}");
                }
                else if (e.Type == "StopSound")
                {
                    if (e.SoundId != 0) Mixer.StopId(e.SoundId, string.IsNullOrEmpty(e.Data) || e.Data == "None" ? null : e.Data);
                    else Mixer.StopActor(e.ActorId, e.Slot > 0 ? e.Slot : -1);
                }
                else if (e.Type == "PlayMusic" && e.SourcePlayer == MusicSlot)
                    Music.OnPlayMusic(string.IsNullOrEmpty(e.Data) || e.Data == "None" ? null : e.Data, (byte)e.A, (MusicTransition)e.Slot, e.C != 0f);
            }
        }

        // ------------------------------------------------------------------------------------------ HP3 (UE2 device)

        HP.Sim.Ue2AudioDevice.Listener Ue2Listener()
        {
            var l = CurrentListener();
            var cam = new HP.Sim.Vector(l.X, l.Y, l.Z);
            var vt = Ue2ViewTarget?.Invoke() ?? cam;
            return new HP.Sim.Ue2AudioDevice.Listener
            {
                Location = cam, ViewTarget = vt,
                Forward = new HP.Sim.Vector(l.Fx, l.Fy, l.Fz), Right = new HP.Sim.Vector(l.Rx, l.Ry, l.Rz),
                Zone = Ue2ZoneOf != null ? Ue2ZoneOf(cam) : 0,
            };
        }

        /// <summary>ULevel::IsAudibleAt: no actor → BSP; a Mover → always; SoundOcclusion None → always, StaticMeshes → BSP
        /// and static meshes, Default/BSP → BSP.</summary>
        bool Ue2Audible(HP.Sim.Vector src, HP.Sim.Vector listener, int actorId, byte occlusion)
        {
            if (Ue2LineClear == null) return true;
            if (actorId != 0)
            {
                var info = Ue2ActorInfo?.Invoke(actorId);
                if (info.HasValue && info.Value.mover) return true;
                if (occlusion == 1) return true;
                if (occlusion == 3) return Ue2LineClear(src, listener, true);
            }
            return Ue2LineClear(src, listener, false);
        }

        /// <summary>
        /// HP3 sound events: PlaySound → APlayerController::CheckHearSound / ClientHearSound (flags 0x10 for a No3D or the
        /// viewer's own sound when not Attenuate'd; radius 0 → 80) → UALAudioSubsystem::PlaySound; StopSound →
        /// UALAudioSubsystem::StopSound(Actor, Sound).
        /// </summary>
        void Ue2Event(in SimEvent e)
        {
            string snd = string.IsNullOrEmpty(e.Data) || e.Data == "None" ? null : e.Data;
            if (e.Type == "StopSound")
            {
                if ((e.Flags & HP.Sim.SimEvent.FlagUe2) != 0 || e.SoundId == 0) Ue2.StopSound(e.ActorId, snd);
                else Ue2.StopSound(e.ActorId, snd);
                return;
            }
            if (snd == null) return;
            var l = Ue2Listener();
            bool ue2 = (e.Flags & HP.Sim.SimEvent.FlagUe2) != 0;
            bool attenuate = !ue2 || (e.Flags & HP.Sim.SimEvent.FlagAttenuate) != 0;
            bool no3D = (e.Flags & HP.Sim.SimEvent.FlagNo3D) != 0;
            var info = e.ActorId != 0 ? Ue2ActorInfo?.Invoke(e.ActorId) : null;
            var src = new HP.Sim.Vector(e.X, e.Y, e.Z);
            float radius = e.Radius == 0f ? HP.Sim.Ue2AudioDevice.DefaultRadius : e.Radius;
            if (!Ue2.CheckHearSound(l, src, e.ActorId, radius, attenuate, no3D, info?.occlusion ?? 0))
            {
                Dropped++; Unheard++;
                EventLog?.Add($"{e.Tick},{e.ActorId},{e.Data},{e.Slot},{(e.NoOverride ? 1 : 0)},{F(e.Volume)},{F(e.Radius)},unheard");
                return;
            }
            var clip = Clip(snd);
            if (clip == null && _missing.Contains(snd)) { Dropped++; EventLog?.Add($"{e.Tick},{e.ActorId},{e.Data},{e.Slot},0,0,0,missing"); return; }
            double len = clip != null ? clip.Clip.length : (e.Duration > 0 ? e.Duration : 0);
            int flags = HP.Sim.Ue2AudioDevice.HearFlags(attenuate, e.ActorId != 0, no3D, info?.ownedByViewer ?? false);
            int id = e.SoundId != 0 ? e.SoundId : HP.Sim.Ue2AudioDevice.SoundId(e.ActorId, e.Slot, e.NoOverride);
            int ch = Ue2.PlaySound(e.ActorId, id, snd, src, e.Volume, radius, e.Pitch > 0 ? e.Pitch : 1f, flags, 0f, 0f, l, _ue2Clock, len,
                                   clip != null && clip.Data.Looping);
            if (ch >= 0) { Started++; MirrorUe2(); } else Dropped++;
            EventLog?.Add($"{e.Tick},{e.ActorId},{e.Data},{e.Slot},{(e.NoOverride ? 1 : 0)},{F(e.Volume)},{F(e.Radius)},{(ch >= 0 ? "started" : "dropped")}");
            if (RecentSounds.Count >= 64) RecentSounds.RemoveAt(0);
            RecentSounds.Add($"{e.Tick}:{e.Data}{(ch < 0 ? " (dropped)" : "")}");
        }

        static string F(float v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The device's sources into the mixer's channels (same indices) for the players and readers.</summary>
        void MirrorUe2()
        {
            for (int i = 0; i < Ue2.Sources.Length && i < Mixer.Channels.Length; i++)
            {
                var s = Ue2.Sources[i];
                var c = Mixer.Channels[i];
                if (_ue2Gen[i] != s.Generation) { _ue2Gen[i] = s.Generation; c.Generation++; }
                if (!s.Active) { c.Sound = null; c.Gain = 0; c.Priority = 0; c.Ambient = false; continue; }
                c.Id = s.Id; c.ActorId = s.ActorId; c.Sound = s.Sound;
                c.X = s.X; c.Y = s.Y; c.Z = s.Z;
                c.Volume = s.Volume; c.Radius = s.Radius; c.Pitch = s.Pitch; c.Priority = s.Priority;
                c.Gain = s.Gain; c.Pan = s.Pan; c.Ambient = (s.Id & 0xe) == 8;
                c.Age = s.Age; c.Length = s.Length; c.Looping = s.Looping;
            }
        }

        void Ue2LateUpdate()
        {
            _ambient.Clear();
            State?.ReadAmbientSounds(_ambient);
            _ue2Ambient.Clear();
            _ue2AmbientById.Clear();
            foreach (var a in _ambient)
            {
                if (a.Sound == null) continue;
                var info = Ue2ActorInfo?.Invoke(a.ActorId);
                var clip = _clips.TryGetValue(a.Sound, out var ca) ? ca : null;
                var amb = new HP.Sim.Ue2AudioDevice.Ambient
                {
                    ActorId = a.ActorId, Sound = a.Sound, Location = new HP.Sim.Vector(a.X, a.Y, a.Z),
                    SoundRadius = a.RadiusUe2, SoundVolume = a.SoundVolume, SoundPitch = a.SoundPitch, SoundOcclusion = a.Occlusion,
                    FullVolume = a.FullVolume, LightScale = a.LightScale == 0f ? 1f : a.LightScale,
                    OwnedByViewer = info?.ownedByViewer ?? false,
                    Length = clip?.Clip != null ? clip.Clip.length : 0, DataLoops = clip?.Data != null && clip.Data.Looping,
                };
                Clip(a.Sound); // start decoding
                _ue2Ambient.Add(amb);
                _ue2AmbientById[a.ActorId] = amb;
            }
            _ue2Clock += Time.unscaledDeltaTime;
            Ue2.Update(Ue2Listener(), _ue2Ambient, _ue2Clock);
            MirrorUe2();
        }

        /// <summary>A sound the HUD plays while drawing (baseHud countdown ticks): at the listener, SLOT_None.</summary>
        public void PlayInterfaceSound(string sound, float volume)
        {
            if (string.IsNullOrEmpty(sound)) return;
            var l = CurrentListener();
            var clip = Clip(sound);
            int ch = Mixer.PlaySound(0, 0, false, sound, l.X, l.Y, l.Z, volume, Ue1AudioMixer.DefaultRadius, 1f, l, clip != null ? clip.Clip.length : 0);
            if (ch >= 0) Started++; else Dropped++;
        }

        /// <summary>
        /// HP1 hearing (K8, owner 2026-11-13: Peeves' laugh heard long after leaving his area): AActor::CheckHearSound
        /// (Engine.dll!0x1040a870) decides per hearer whether a PlaySound reaches the audio device at all, and behind BSP
        /// it cuts the range and the volume (<see cref="HP.Sim.SoundVoices.CheckHearSound"/>). Null (HP2/HP3, online clients
        /// without a world): every sound plays, as before.
        /// <see cref="LineOfSight"/>: the level BSP's FastLineCheck (listener, source) — true when nothing blocks.
        /// <see cref="OwnedByListener"/>: the source actor's Owner is the hearing player (its range is not cut).
        /// The hearer's ViewTarget location is taken as the listener (player 1's camera, **uncertain** when the camera is
        /// not Harry's ViewTarget).
        /// </summary>
        public Func<HP.Sim.Vector, HP.Sim.Vector, bool> LineOfSight;
        public Func<int, bool> OwnedByListener;
        /// <summary>PlaySound events not heard (out of CheckHearSound's range) since creation.</summary>
        public int Unheard { get; private set; }

        bool Hears(in SimEvent e, in Ue1AudioMixer.Listener l, out float volume)
        {
            volume = e.Volume;
            if (LineOfSight == null) return true;
            var lis = new HP.Sim.Vector(l.X, l.Y, l.Z);
            var src = new HP.Sim.Vector(e.X, e.Y, e.Z);
            bool los = LineOfSight(lis, src);
            bool owned = !los && OwnedByListener != null && OwnedByListener(e.ActorId);
            return HP.Sim.SoundVoices.CheckHearSound(lis, src, e.Radius, los, owned, ref volume);
        }

        HP.Sim.SoundVoices _voices;

        /// <summary>
        /// The slot rules through HP.Sim's <see cref="HP.Sim.SoundVoices"/> (the engine's shared port of
        /// UGalaxyAudioSubsystem::PlaySound): its voice table mirrors our channels (ambient sounds included, as Galaxy
        /// keeps them in the same 16 channels), it picks the channel, and the mixer plays the sound there.
        /// </summary>
        int PlayThroughVoices(in SimEvent e, in Ue1AudioMixer.Listener l, double len, bool loop)
        {
            for (int i = 0; i < Mixer.Channels.Length; i++)
            {
                var c = Mixer.Channels[i];
                _voices.Voices[i] = c.Active
                    ? new HP.Sim.SoundVoices.Voice { Id = c.Id, Sound = c.Sound, SourceActor = c.ActorId, Start = 0, End = double.PositiveInfinity, Priority = c.Priority, Active = true }
                    : default;
            }
            int id = e.SoundId != 0 ? e.SoundId : Ue1AudioMixer.SoundId(e.ActorId, e.Slot, e.NoOverride);
            var lis = new HP.Sim.Vector(l.X, l.Y, l.Z);
            var src = new HP.Sim.Vector(e.X, e.Y, e.Z);
            // HP2's dialog slot has elevated priority. Spell impacts can take an effects channel without cutting speech.
            float? fixedPriority = UsesHp2Audio && e.Slot == SlotTalk ? 100f : (float?)null;
            int ch = _voices.Play(id, e.Data, e.ActorId, e.Volume, e.Radius, (float)len, loop, lis, src, 0, out _, fixedPriority);
            if (ch < 0) return -1;
            var v = _voices.Voices[ch];
            Mixer.StartOn(ch, v.Id, e.ActorId, e.Data, e.X, e.Y, e.Z, e.Volume, e.Radius, e.Pitch > 0 ? e.Pitch : 1f, v.Priority, len, loop, fixedPriority);
            return ch;
        }

        Ue1AudioMixer.Listener CurrentListener()
        {
            var l = new Ue1AudioMixer.Listener { Fx = 1, Ry = 1 };
            if (Listener == null) return l;
            var p = UnrealSpace.ToUnreal(Listener.position);
            var f = Listener.forward;
            var r = Listener.right;
            // Unity (x, y, z) = Unreal (Y, Z, X).
            l.X = p.X; l.Y = p.Y; l.Z = p.Z;
            l.Fx = f.z; l.Fy = f.x; l.Fz = f.y;
            l.Rx = r.z; l.Ry = r.x; l.Rz = r.y;
            return l;
        }

        void LateUpdate()
        {
            if (Ue2 != null) Ue2LateUpdate();   // H3.8: HP3's own device rules
            else
            {
                _ambient.Clear();
                State?.ReadAmbientSounds(_ambient);
                var l = CurrentListener();
                Mixer.Update(l, _ambient, ActorPosition, Time.unscaledDeltaTime, Ue1AudioMixer.DefaultSoundVolume,
                             s => { var c = Clip(s); return c != null ? c.Clip.length : 0; });
            }
            for (int i = 0; i < _sources.Length; i++)
            {
                var c = Mixer.Channels[i];
                var src = _sources[i];
                if (!c.Active)
                {
                    if (src.isPlaying) src.Stop();
                    _generation[i] = c.Generation;
                    continue;
                }
                if (_generation[i] != c.Generation || (!src.isPlaying && src.clip == null))
                {
                    var clip = Clip(c.Sound);
                    if (clip == null)
                    {
                        if (_missing.Contains(c.Sound)) StopChannelBoth(i); // does not exist: free the channel
                        continue; // still decoding: try next frame
                    }
                    src.Stop();
                    src.clip = clip.Clip;
                    src.loop = c.Looping;
                    src.pitch = c.Pitch;
                    float start = (float)(c.Age * c.Pitch);
                    if (!c.Looping && start >= clip.Clip.length) { StopChannelBoth(i); continue; }
                    src.time = c.Looping && clip.Clip.length > 0 ? start % clip.Clip.length : start;
                    src.Play();
                    _generation[i] = c.Generation;
                }
                else if (!c.Looping && !src.isPlaying && src.clip != null && c.Age > 0.1)
                {
                    StopChannelBoth(i); // finished (length unknown at start)
                    continue;
                }
                src.pitch = c.Pitch;
                bool voice = ((c.Id >> 1) & 7) == SlotTalk;
                src.volume = c.Gain * Master * (voice ? Voice : Effects);
                src.panStereo = Mathf.Clamp(c.Pan, -1f, 1f);
            }
        }

        /// <summary>Stops a channel (and, for HP3, the device's source behind it).</summary>
        void StopChannelBoth(int i)
        {
            Mixer.StopChannel(i);
            if (Ue2 != null && i < Ue2.Sources.Length) { Ue2.StopSource(i); _ue2Gen[i] = Ue2.Sources[i].Generation; }
        }

        (bool ok, float x, float y, float z) ActorPosition(int id)
        {
            if (Poses != null && Poses.TryGetPose(id, out var s)) return (true, s.X, s.Y, s.Z);
            return (false, 0, 0, 0);
        }

        /// <summary>Forgets cached clips (the content source destroys its AudioClips on a level change).</summary>
        public void ClearCache()
        {
            StopAll();
            foreach (var src in _sources) if (src != null) src.clip = null;
            _clips.Clear();
            _decoding.Clear();
            _missing.Clear();
            _mouthRest.Clear();
            _derived.Clear();
            _visemes.Clear();
            PrefetchSpellVoices();   // Not the original (option "HP2 spell voice lines")
        }

        /// <summary>Stops every channel and the music (level change, restore).</summary>
        public void StopAll()
        {
            Mixer.StopAll();
            Ue2?.StopAll();
            foreach (var s in _sources) if (s != null) s.Stop();
        }

        /// <summary>
        /// Stops the spoken dialogue (sounds of the AllDialog package, which HPBase.baseDialog plays on Harry's
        /// SLOT_Interact, and SLOT_Talk channels): a skipped line (not the original, owner feedback F6).
        /// </summary>
        public int StopVoices()
        {
            int n = 0;
            for (int i = 0; i < _sources.Length; i++)
            {
                var c = Mixer.Channels[i];
                if (!c.Active) continue;
                bool dialog = c.Sound != null && c.Sound.StartsWith("AllDialog.", StringComparison.OrdinalIgnoreCase);
                if (!dialog && ((c.Id >> 1) & 7) != SlotTalk) continue;
                StopChannelBoth(i);
                if (_sources[i] != null) _sources[i].Stop();
                n++;
            }
            return n;
        }

        // ------------------------------------------------------------------------------------------ lip sync (HP2)

        /// <summary>
        /// HP2 lip sync (owner feedback L2, 2026-11-13): ALAudio's voice player (ALAudio.dll FUN_100075d0 / FUN_10007670 /
        /// FUN_10007580, called from UALAudioSubsystem::PlaySound, ::Update and ::OldStopSound) gives every actor that
        /// plays a sound with lip-sync data (USound flag 0x80) an AnimChannel on its 'mouth_root' bone playing
        /// 'mouth_anim', and at most every 0.05 s sets that channel's AnimFrame to FLipSyncData::GetMouthPos(seconds
        /// since the start) (Engine.dll!0x10388eb0: the interpolated amplitude / the line's largest amplitude · 0.9 · 0.7);
        /// when the sound stops the channel plays 'mouth_rest' and stays. Presentation only (the simulation never reads it).
        /// **uncertain**: GetInterpAmplitude's interpolation between the 20 ms samples (the decompile loses it: linear here);
        /// an AT_Replace animation of the speaker clears the original's channel until the next line (not followed here).
        /// </summary>
        public void ReadMouths(System.Collections.Generic.List<(int Owner, string Root, string Sequence, float Frame)> into)
        {
            _talking.Clear();
            for (int i = 0; i < Mixer.Channels.Length; i++)
            {
                var c = Mixer.Channels[i];
                if (!c.Active || c.ActorId <= 0 || string.IsNullOrEmpty(c.Sound) || !_clips.TryGetValue(c.Sound, out var a)) continue;
                byte[] amp = a.Data.LipSync;
                int owner = c.ActorId;
                if (amp == null || amp.Length == 0)
                {
                    // Not the original (HP1 + the HP2-models option): HP1's sounds carry no mouth data; the speaker's
                    // mouth follows an envelope derived from the decoded voice (DerivedLipSync).
                    owner = DerivedMouthOwner != null ? DerivedMouthOwner(c.ActorId, c.Sound) : 0;
                    if (owner <= 0) continue;
                    amp = DerivedLipSync(a);
                    if (amp == null) continue;
                }
                // Updated in 0.05 s steps of the line's time (FUN_10007670).
                double t = Math.Floor(c.Age / 0.05) * 0.05;
                _talking[owner] = MouthPos(amp, (float)t, (float)a.Data.StoredDuration);
            }
            foreach (var kv in _talking) { _mouthRest.Add(kv.Key); into.Add((kv.Key, "mouth_root", "mouth_anim", kv.Value)); }
            foreach (var id in _mouthRest) if (!_talking.ContainsKey(id)) into.Add((id, "mouth_root", "mouth_rest", 0f));
        }

        readonly Dictionary<int, float> _talking = new Dictionary<int, float>();
        readonly HashSet<int> _mouthRest = new HashSet<int>();

        // ------------------------------------------------------------------------------------------ lip sync (HP3)

        sealed class VisemeState
        {
            public Unreal.Formats.Audio.Hp3LipSyncPlayer Player;
            public int Channel, Generation;
            public float StoppedAt;
        }
        readonly Dictionary<int, VisemeState> _visemes = new Dictionary<int, VisemeState>();
        readonly List<int> _visemeGone = new List<int>();

        /// <summary>
        /// HP3 lip sync (H3.7 T1, owner feedback FB1119 T1): FLipGenLipSync (Engine.dll, Unreal.Formats
        /// <see cref="Unreal.Formats.Audio.Hp3LipSync"/>) on the actor a sound with viseme data plays on —
        /// UALAudioSubsystem::PlaySound calls its Init (blend alphas 0), ::Update its Update with the time since the start
        /// (a step every ≥ 0.033 s: UpdateBlendAlpha(stage, channel · 0.8, 0.2)), ::StopSound its Stop (BlendToAlpha 0 over
        /// 0.2 s). Fills (owner actor id, the 9 stages' alphas: AI, E, O, U, CDGKNRSthYZ, L, WQ, MBP, FV). Presentation
        /// only. **Not the original:** a second line on the same actor replaces the first one's state (the original keeps
        /// one object per sound; both would write the same stages).
        /// </summary>
        public void ReadVisemes(List<(int Owner, float[] Alpha)> into)
        {
            for (int i = 0; i < Mixer.Channels.Length; i++)
            {
                var c = Mixer.Channels[i];
                if (!c.Active || c.ActorId <= 0 || string.IsNullOrEmpty(c.Sound) || !_clips.TryGetValue(c.Sound, out var a)) continue;
                var data = a.Data?.Visemes;
                if (data == null) continue;
                if (!_visemes.TryGetValue(c.ActorId, out var st) || st.Channel != i || st.Generation != c.Generation || st.Player.Stopped)
                {
                    var prev = st;
                    st = new VisemeState { Player = new Unreal.Formats.Audio.Hp3LipSyncPlayer(data), Channel = i, Generation = c.Generation };
                    // Init sets the alphas to 0; the stages are shared, so a new line continues from the drawn alphas.
                    if (prev != null) Array.Copy(prev.Player.Alpha, st.Player.Alpha, st.Player.Alpha.Length);
                    _visemes[c.ActorId] = st;
                }
                st.Player.Update(c.Age);
            }
            _visemeGone.Clear();
            float now = UnityEngine.Time.time;
            foreach (var kv in _visemes)
            {
                var st = kv.Value;
                var c = st.Channel < Mixer.Channels.Length ? Mixer.Channels[st.Channel] : null;
                bool playing = c != null && c.Active && c.Generation == st.Generation && c.ActorId == kv.Key;
                if (!playing && !st.Player.Stopped) { st.Player.Stop(); st.StoppedAt = now; }
                if (st.Player.Stopped) st.Player.Fade(now - st.StoppedAt);
                into.Add((kv.Key, st.Player.Alpha));
                if (st.Player.Done) _visemeGone.Add(kv.Key);
            }
            foreach (var id in _visemeGone) _visemes.Remove(id);
        }

        // ------------------------------------------------------------------------------------------ HP2 spell voices (HP1)

        // Not the original (option "HP2 spell voice lines" in HP1, owner 2026-11-19; docs/specs/hp2-models-in-hp1.md §11).
        /// <summary>
        /// **Not the original (option "HP2 spell voice lines", HP1, default off):** the HP2 install whose incantation lines
        /// replace HP1's spoken takes of the spells both games have (<see cref="Hp2SpellVoices"/>). Null: option off, every
        /// sound as the simulation chose it.
        /// </summary>
        public GameContentSource Hp2VoiceContent;
        /// <summary>The actor that cast a spell (HP1 plays the incantation on the spell actor; HP2 on Harry): 0 = unknown.</summary>
        public Func<int, int> SpellCaster;
        /// <summary>Picks HP2's take (a/b/c) as HP2 does with Rand(3); a presentation RNG, never the simulation's.</summary>
        public Func<int, int> SpellVoiceRand;
        readonly System.Random _spellVoiceRandom = new System.Random();
        /// <summary>Swaps made since creation: "HP1 sound → HP2 sound @actor" (tests, logs).</summary>
        public readonly List<string> SpellVoiceSwaps = new List<string>();

        /// <summary>Starts decoding HP2's spell lines (the first cast then knows the line's length).</summary>
        public void PrefetchSpellVoices()
        {
            if (Hp2VoiceContent == null) return;
            foreach (var p in Hp2SpellVoices.AllHp2Lines()) Clip(p);
        }

        /// <summary>
        /// An HP1 PlaySound of a shared spell's spoken take becomes HP2's line, played as hgame.harry.PlayIncantationEmoteSound
        /// plays it: on the caster (the spell's owner chain; else the spell actor, e.g. online clients without a world),
        /// SLOT_Talk, volume 0.75, bNoOverride. The caster's HP2 mouth (HP2-models option) then follows the line's own
        /// lip-sync data. Every other sound passes unchanged.
        /// </summary>
        SimEvent SwapSpellVoice(SimEvent e)
        {
            string hp2 = Hp2SpellVoices.Swap(e.Data, SpellVoiceRand ?? (n => _spellVoiceRandom.Next(n)));
            if (hp2 == null) return e;
            string hp1 = e.Data;
            int caster = SpellCaster != null ? SpellCaster(e.ActorId) : 0;
            if (caster > 0)
            {
                e.ActorId = caster;
                var p = ActorPosition(caster);
                if (p.ok) { e.X = p.x; e.Y = p.y; e.Z = p.z; }
            }
            e.Data = hp2;
            e.Slot = Hp2SpellVoices.Hp2Slot;
            e.Volume = Hp2SpellVoices.Hp2Volume;
            e.NoOverride = true;
            e.SoundId = e.ActorId * 16 + Hp2SpellVoices.Hp2Slot * 2 + 1;
            var c = Clip(hp2);
            e.Duration = c != null ? c.Clip.length : 0f;
            if (SpellVoiceSwaps.Count >= 64) SpellVoiceSwaps.RemoveAt(0);
            SpellVoiceSwaps.Add($"{hp1} -> {hp2} @{e.ActorId}");
            return e;
        }

        // Not the original (experimental option "HP2 character models" in HP1; docs/specs/hp2-models-in-hp1.md §5).
        /// <summary>
        /// **Not the original (HP2-models option in HP1):** for a playing sound without lip-sync data, the actor whose mouth
        /// moves with it (arguments: the actor the sound plays on, the sound's path), or 0 for none. Null: no derived mouths.
        /// </summary>
        public Func<int, string, int> DerivedMouthOwner;
        readonly Dictionary<string, byte[]> _derived = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Not the original (derived, labelled): mouth amplitudes for a sound that has none, in HP2's format — one byte per
        /// 20 ms, ⌈duration·50⌉ entries — from the decoded PCM: each window's peak |sample| / 128, clamped to 255.
        /// Checked against HP2's own data (300 random English dialogue lines, work\hp2\sounds\AllDialog.uax\lipsync.json vs
        /// the decoded WAVs): the stored bytes follow the window peak with a median correlation of 0.93 (RMS 0.93, mean |x|
        /// 0.92, one window late 0.90) and byte ≈ peak · 0.0072 (≈ 1/128). The scale does not matter for the mouth
        /// (FLipSyncData::GetMouthPos divides by the line's maximum).
        /// </summary>
        public byte[] DerivedLipSync(AudioAsset a)
        {
            if (a?.Data?.Pcm == null) return null;
            if (_derived.TryGetValue(a.Data.Key ?? "", out var cached)) return cached;
            var env = DeriveLipSync(a.Data.Pcm.Samples, a.Data.Pcm.Channels, a.Data.Pcm.SampleRate);
            _derived[a.Data.Key ?? ""] = env;
            return env;
        }

        /// <summary>See <see cref="DerivedLipSync(AudioAsset)"/>: interleaved 16-bit PCM → one byte per 20 ms (first channel).</summary>
        public static byte[] DeriveLipSync(short[] samples, int channels, int rate)
        {
            if (samples == null || channels <= 0 || rate <= 0) return null;
            int frames = samples.Length / channels;
            int win = Math.Max(1, rate / 50);
            int n = (frames + win - 1) / win;
            var r = new byte[n];
            for (int i = 0; i < n; i++)
            {
                int peak = 0;
                int end = Math.Min(frames, (i + 1) * win);
                for (int f = i * win; f < end; f++) { int v = samples[f * channels]; if (v < 0) v = -v; if (v > peak) peak = v; }
                r[i] = (byte)Math.Min(255, peak / 128);
            }
            return r;
        }

        /// <summary>
        /// The dialogue lines playing now (AllDialog/AllEmote sounds: the line ID without the package), for the modern
        /// subtitles' speaker names (not the original).
        /// </summary>
        public void PlayingDialogIds(ICollection<string> into)
        {
            for (int i = 0; i < Mixer.Channels.Length; i++)
            {
                var c = Mixer.Channels[i];
                if (!c.Active || string.IsNullOrEmpty(c.Sound)) continue;
                if (c.Sound.StartsWith("AllDialog.", StringComparison.OrdinalIgnoreCase)) into.Add(c.Sound.Substring(10));
                else if (c.Sound.StartsWith("AllEmote.", StringComparison.OrdinalIgnoreCase)) into.Add(c.Sound.Substring(9));
            }
        }

        /// <summary>FLipSyncData::GetMouthPos: GetInterpAmplitude(t) / GetMaxAmplitude() · 0.9 · 0.7 (t clamped to [0, duration]).</summary>
        public static float MouthPos(byte[] amp, float t, float duration)
        {
            int max = 0;
            foreach (var b in amp) if (b > max) max = b;
            if (max == 0) return 0f;
            if (t < 0f) t = 0f;
            if (duration > 0f && t > duration) t = duration;
            float a;
            if (duration <= 0f || t + 0.02f <= duration)
            {
                int i = (int)(t / 0.02f);
                float f = t / 0.02f - i;
                int i0 = Math.Min(Math.Max(i, 0), amp.Length - 1), i1 = Math.Min(i0 + 1, amp.Length - 1);
                a = amp[i0] + (amp[i1] - amp[i0]) * f;
            }
            else a = amp[Math.Min(Math.Max((int)Math.Round(t / 0.02f), 0), amp.Length - 1)];
            return a / max * 0.9f * 0.7f;
        }

        /// <summary>Channels currently audible (tests, tour log): "sound@gain".</summary>
        public IEnumerable<string> Playing()
        {
            for (int i = 0; i < _sources.Length; i++)
                if (Mixer.Channels[i].Active) yield return $"{Mixer.Channels[i].Sound}@{_sources[i].volume:0.00}";
        }
    }
}
