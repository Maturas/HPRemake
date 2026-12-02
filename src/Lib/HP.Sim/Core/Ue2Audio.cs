using System;
using System.Collections.Generic;

namespace HP.Sim
{
    /// <summary>
    /// H3.8: HP3's own (UE2) audio device rules — UALAudioSubsystem of HP3's ALAudio.dll (OpenAL) plus the Engine side
    /// that feeds it (AActor::execPlaySound → APlayerController::CheckHearSound/CanHearSound → execClientHearSound,
    /// AActor::GetAmbientVolume, ULevel::IsAudibleAt / CalculateRadiusMultiplier). Engine-free and deterministic: the
    /// presentation (Unity SimAudio for HP3) owns one, feeds it the simulation's sound events and the level's ambient
    /// actors, and plays what its sources hold. Nothing here feeds back into the simulation.
    ///
    /// Sources (Default.ini [ALAudio.ALAudioSubsystem] Channels=32; Init !0x10008ed0 allocates min(Channels, 32)). Per
    /// source the fields of the 0x58-byte record (offsets in brackets).
    ///
    /// <b>PlaySound</b> (!0x100098c0): volume ×SoundVolume (ini 1.0) unless flag 8 (music), clamped 0..1; pitch clamped
    /// 0.5..2. Priority: SLOT_Talk ((Id &amp; 0xE) == 10) 100; else <see cref="SoundPriority"/> with the radius — when the
    /// source is not heard directly (flag 0x10 off, an actor, ULevel::IsAudibleAt false) the radius × the zone
    /// multiplier × 0.35. SLOT_None gets a fresh id (a decreasing counter ×16). Source choice: the first source with the
    /// same id (bit 0 ignored) — bailing when the new id has bNoOverride — else the source with the lowest priority
    /// strictly below the new one (a free source has priority 0). Reference distance (AL_REFERENCE_DISTANCE) = radius,
    /// occluded: radius·multiplier·0.35. Flag 0x10 (no 3D): the source sits on the listener (AL_SOURCE_RELATIVE).
    /// <b>Update</b> (!0x1000aab0): finished sources are freed; ambient candidates (<see cref="UpdateAmbientSounds"/>)
    /// sorted by priority and started until one fails; ambient sources out of 100 × radius or whose actor changed its
    /// AmbientSound stop; then per source: position follows the actor (unless 0x40), flag 0x20 → pitch SoundPitch/64,
    /// ambient volume GetAmbientVolume × SoundVolume and × LightBrightness/255 for an actor with a LightType, fade-in,
    /// the reference distance glides linearly over 1 s to a new value, priority recomputed.
    /// <b>Distance model</b>: alDistanceModel(AL_INVERSE_DISTANCE_CLAMPED = 0xD002, Init) with AL_ROLLOFF_FACTOR =
    /// RollOff (ini 1.0) and the default AL_MAX_DISTANCE: gain = ref / (ref + rolloff · (max(d, ref) − ref)) (the OpenAL
    /// 1.0 formula; positions and ref are both scaled by 0.0127, which cancels).
    ///
    /// Not the original (labelled): pan is atan2(right, |forward|) mapped to −1..1 (the OpenAL driver's own panning;
    /// Default.ini Use3DSound=false → the plain DirectSound device), no Doppler (AL velocities are set in the original,
    /// DopplerFactor 1, only for actors slower than 300 UU/s), no EAX (UseEAX=false). Streams (flag 4) are not handled
    /// here (HP3 music has its own player).
    /// </summary>
    public sealed class Ue2AudioDevice
    {
        /// <summary>Core.dll ?GAudioMaxRadiusMultiplier@@3MA (!0x1019791c) = 100.0 (only the console can change it).</summary>
        public const float MaxRadiusMultiplier = 100f;
        /// <summary>Core.dll ?GAudioDefaultRadius@@3MA (!0x10197920) = 80.0: a PlaySound / ambient radius of 0.</summary>
        public const float DefaultRadius = 80f;

        public const int FlagLoop = 2, FlagStream = 4, FlagMusic = 8, FlagNo3D = 0x10, FlagUpdatePitch = 0x20, FlagNoMove = 0x40;
        /// <summary>The flags UpdateAmbientSounds gives an ambient sound: looping + pitch update; +no 3D when the sound
        /// belongs to the viewer's pawn (or something it owns).</summary>
        public const int AmbientFlags = 0x22, AmbientOwnFlags = 0x32;
        public const int SlotAmbient = 4, SlotTalk = 5;

        // Default.ini [ALAudio.ALAudioSubsystem]
        public float SoundVolume = 1f, AmbientVolume = 1f, RollOff = 1f;
        public bool DisablePitch;

        public sealed class Source
        {
            /// <summary>[+0x4c] sound id (0 = free).</summary>
            public int Id;
            /// <summary>[+8] the actor (0 = none / destroyed: NoteDestroy clears it, the sound plays on in place).</summary>
            public int ActorId;
            public string Sound;
            /// <summary>[+0xc] location in UU (listener-relative (0,0,0) for flag 0x10).</summary>
            public float X, Y, Z;
            /// <summary>[+0x18] priority.</summary>
            public float Priority;
            /// <summary>[+0x1c] the radius asked for (0 → 10).</summary>
            public float Radius;
            /// <summary>[+0x20] the radius in effect (× zone multiplier when occluded): ambient range and priority.</summary>
            public float EffectiveRadius;
            /// <summary>[+0x24] the reference distance the glide starts from, [+0x28] its target, [+0x2c] when it changed.</summary>
            public float RefFrom, RefTarget;
            public double RefChangedAt;
            /// <summary>[+0x34] the volume asked for, [+0x38] after ×SoundVolume and clamping (ambient: recomputed).</summary>
            public float AskedVolume, Volume;
            /// <summary>[+0x3c] fade time, [+0x40] elapsed, [+0x44] state (0 none, 1 in, 2 out).</summary>
            public float FadeTime, FadeElapsed;
            public int FadeState;
            /// <summary>[+0x48] flags: the sound buffer's (2 = looping data) | the PlaySound flags.</summary>
            public int Flags;
            public float Pitch;
            /// <summary>The reference distance set this update (UU) and the resulting gains.</summary>
            public float Reference;
            /// <summary>AL_GAIN of the source (volume, fade, light) and the gain heard after the distance model.</summary>
            public float SourceGain, Gain, Pan, Distance;
            /// <summary>Presentation clock: seconds played, clip length (0 unknown) and a restart counter.</summary>
            public double Age, Length;
            public int Generation;
            public bool Active => Id != 0 && Sound != null;
            public bool Looping => (Flags & FlagLoop) != 0;
            public int Slot => (Id >> 1) & 7;
        }

        /// <summary>Listener: the camera (OpenAL listener, ambient ranges) and the ViewTarget (SoundPriority distances).</summary>
        public struct Listener
        {
            public Vector Location;
            public Vector ViewTarget;
            /// <summary>Forward and right unit vectors (UU frame) for the pan.</summary>
            public Vector Forward, Right;
            public int Zone;
        }

        /// <summary>An actor with an AmbientSound (Actor.AmbientSound/SoundRadius/SoundVolume/SoundPitch/bFullVolume/
        /// SoundOcclusion; LightType != LT_None → LightScale = LightBrightness/255).</summary>
        public struct Ambient
        {
            public int ActorId;
            public string Sound;
            public Vector Location;
            public float SoundRadius;
            public byte SoundVolume, SoundPitch, SoundOcclusion;
            public bool FullVolume;
            /// <summary>The actor is the viewer's pawn or owned by it (UpdateAmbientSounds' Owner chain test).</summary>
            public bool OwnedByViewer;
            public float LightScale;
            public double Length;
            public bool DataLoops;
        }

        /// <summary>
        /// ULevel::IsAudibleAt (HP3 Engine.dll!0x1043bba0) of a source location for the listener: no actor → the BSP
        /// (UModel::FastLineCheck); a Mover → always; else by SoundOcclusion (Default/BSP → FastLineCheck, None →
        /// always, StaticMeshes → a full trace). Null: always audible.
        /// </summary>
        public Func<Vector, Vector, int, byte, bool> IsAudibleAt;
        /// <summary>UModel::PointRegion zone number of a point (0 when unknown).</summary>
        public Func<Vector, int> ZoneOf;
        /// <summary>ULevel::ZoneDist[64][64] (UGameEngine::LoadMap, <see cref="ComputeZoneDist"/>); null → multiplier 1.</summary>
        public byte[,] ZoneDist;
        /// <summary>The actor's current location (false: no such actor any more).</summary>
        public Func<int, (bool ok, Vector loc)> ActorLocation;
        /// <summary>Actor state read each update: AmbientSound, SoundPitch, ambient volume inputs (null: unknown actor).</summary>
        public Func<int, Ambient?> ActorAmbient;
        /// <summary>The actor's SoundOcclusion (0 = OCCLUSION_Default).</summary>
        public Func<int, byte> ActorOcclusion;

        public readonly Source[] Sources;
        int _counter;
        double _lastTime = double.NaN;

        public Ue2AudioDevice(int channels = 32)
        {
            Sources = new Source[Math.Min(Math.Max(channels, 1), 32)];
            for (int i = 0; i < Sources.Length; i++) Sources[i] = new Source();
        }

        /// <summary>The sound id of AActor::execPlaySound: (ActorIndex·8 + Slot)·2 + bNoOverride.</summary>
        public static int SoundId(int actorId, int slot, bool noOverride) => ((actorId * 8 + (slot & 0xff)) * 2) + (noOverride ? 1 : 0);

        /// <summary>
        /// ULevel::CalculateRadiusMultiplier (HP3 Engine.dll!0x1043b5e0): 0.85^(ZoneDist[a][b]²) — the decompile passes the
        /// zone distance squared to appPow; zone 0 / unknown zones → 1.
        /// </summary>
        public float RadiusMultiplier(int zoneA, int zoneB)
        {
            if (ZoneDist == null || zoneA < 0 || zoneB < 0 || zoneA >= 64 || zoneB >= 64) return 1f;
            int d = ZoneDist[zoneA, zoneB];
            return (float)Math.Pow(0.85, (double)(d * d));
        }

        /// <summary>
        /// UGameEngine::LoadMap's zone distance table (HP3 Engine.dll!0x1041c7f0): D[i][i] = 0, else 255; Reach = the BSP
        /// zones' Connectivity masks; for p = 1..63: D[i][j] = p where D[i][j] &gt; p and bit j of Reach[i]; then
        /// Reach'[i] = OR of Reach[j] for every j in Reach[i] (each step squares the reach, as the original does).
        /// </summary>
        public static byte[,] ComputeZoneDist(ulong[] connectivity)
        {
            var d = new byte[64, 64];
            var reach = new ulong[64];
            for (int i = 0; i < 64; i++)
            {
                reach[i] = connectivity != null && i < connectivity.Length ? connectivity[i] : 0UL;
                for (int j = 0; j < 64; j++) d[i, j] = (byte)(i == j ? 0 : 0xff);
            }
            var next = new ulong[64];
            for (int p = 1; p < 64; p++)
            {
                for (int i = 0; i < 64; i++)
                    for (int j = 0; j < 64; j++)
                        if (p < d[i, j] && (reach[i] & (1UL << j)) != 0) d[i, j] = (byte)p;
                for (int i = 0; i < 64; i++)
                {
                    ulong r = 0;
                    for (int j = 0; j < 64; j++) if ((reach[i] & (1UL << j)) != 0) r |= reach[j];
                    next[i] = r;
                }
                Array.Copy(next, reach, 64);
            }
            return d;
        }

        /// <summary>
        /// UALAudioSubsystem::SoundPriority (!0x10008730): distance factor 1 − dist/(radius·100) clamped to 0.01..1
        /// (1 when radius is 0; dist from the ViewTarget), volume factor 0.85 + 0.15·min(volume, 1) (0 for volume ≤ 0),
        /// plus 1 for flag 0x10, 2 for flag 8, 1 for flag 4.
        /// </summary>
        public static float SoundPriority(in Listener l, Vector loc, float volume, float radius, int flags)
        {
            float dist = 1f;
            if (radius != 0f)
            {
                var d = l.ViewTarget - loc;
                float size = (float)Math.Sqrt((double)d.X * d.X + (double)d.Y * d.Y + (double)d.Z * d.Z);
                dist = 1f - size / (radius * MaxRadiusMultiplier);
                if (dist < 0.01f) dist = 0.01f;
                else if (dist >= 1f) dist = 1f;
            }
            float v;
            if (volume >= 1f) v = 1f * 0.15f + 0.85f;
            else if (volume > 0f) v = volume * 0.15f + 0.85f;
            else v = 0f;
            return v * dist + ((flags >> 4) & 1) + ((flags >> 2) & 2) + ((flags >> 2) & 1);
        }

        /// <summary>
        /// The flags APlayerController::execClientHearSound (HP3 Engine.dll!0x104d3800) passes: 0x10 (no 3D) when the
        /// sound is not Attenuate'd, has an actor, and either No3D is set or the actor is owned by the viewer's pawn.
        /// </summary>
        public static int HearFlags(bool attenuate, bool hasActor, bool no3D, bool ownedByViewer)
            => !attenuate && hasActor && (no3D || ownedByViewer) ? FlagNo3D : 0;

        /// <summary>
        /// AController::CanHearSound (HP3 Engine.dll!0x104d4e80) for an Attenuate'd sound: heard when dist² from the
        /// hearer's ViewTarget &lt; (radius·mult·100)², mult = 1 with a clear line (IsAudibleAt) else the zone multiplier.
        /// APlayerController::CheckHearSound (!0x104db410) plays the sound when CanHearSound, or when not Attenuate, or No3D.
        /// </summary>
        public bool CheckHearSound(in Listener l, Vector loc, int actorId, float radius, bool attenuate, bool no3D, byte occlusion)
        {
            if (!attenuate || no3D) return true;
            float r = radius == 0f ? DefaultRadius : radius;
            float mult = Audible(loc, l.ViewTarget, actorId, occlusion) ? 1f : RadiusMultiplier(Zone(loc), Zone(l.ViewTarget));
            var d = l.ViewTarget - loc;
            float sq = d.X * d.X + d.Y * d.Y + d.Z * d.Z;
            float lim = r * mult * MaxRadiusMultiplier;
            return sq < lim * lim;
        }

        bool Audible(Vector src, Vector listener, int actorId, byte occlusion)
            => IsAudibleAt == null || IsAudibleAt(src, listener, actorId, occlusion);

        int Zone(Vector p) => ZoneOf != null ? ZoneOf(p) : 0;

        /// <summary>
        /// UALAudioSubsystem::PlaySound. Returns the source index or −1 (dropped / bNoOverride bail / no source).
        /// <paramref name="dataLoops"/>: the sound buffer's own loop flag (RegisterSound: a WAVE with loop info).
        /// </summary>
        public int PlaySound(int actorId, int id, string sound, Vector loc, float volume, float radius, float pitch, int flags,
                             float fadeIn, float priorityOverride, in Listener l, double now, double length = 0, bool dataLoops = false)
        {
            if (sound == null) return -1;
            if (radius == 0f) radius = DefaultRadius; // assert in the original; ClientHearSound passes the default
            float asked = volume;
            if ((flags & FlagMusic) == 0) volume *= SoundVolume;
            pitch = Clamp(pitch, 0.5f, 2f);
            volume = Clamp(volume, 0f, 1f);
            byte occlusion = actorId != 0 && ActorOcclusion != null ? ActorOcclusion(actorId) : (byte)0;
            float priority;
            if ((id & 0xe) == 10) priority = 100f;
            else if (priorityOverride != 0f && (id & 0xe) == 8) priority = priorityOverride;
            else
            {
                float r = radius;
                if ((flags & FlagNo3D) == 0 && actorId != 0 && !Audible(loc, l.Location, actorId, occlusion))
                    r = RadiusMultiplier(Zone(loc), l.Zone) * radius * 0.35f;
                priority = SoundPriority(l, loc, volume, r, flags);
            }
            if ((id & 0xe) == 0) id = --_counter * 16;
            int pick = -1;
            float best = priority;
            for (int i = 0; i < Sources.Length; i++)
            {
                var s = Sources[i];
                if (((s.Id ^ id) & ~1) == 0)
                {
                    if ((id & 1) != 0) return -1; // "bailing - current sound uninterruptable"
                    pick = i;
                    break;
                }
                if (s.Priority < best) { best = s.Priority; pick = i; }
            }
            if (pick < 0) return -1;
            StopSource(pick);
            var c = Sources[pick];
            c.EffectiveRadius = radius;
            c.RefFrom = Math.Max(radius, 1f);
            c.RefTarget = radius;
            if ((flags & FlagNo3D) == 0 && actorId != 0 && !Audible(loc, l.Location, actorId, occlusion))
            {
                float m = RadiusMultiplier(Zone(loc), l.Zone);
                c.EffectiveRadius = m * radius;
                c.RefFrom = c.RefTarget = m * radius * 0.35f;
            }
            c.Sound = sound; c.Id = id; c.ActorId = actorId; c.Priority = priority;
            if ((flags & FlagNo3D) != 0) { c.X = 0; c.Y = 0; c.Z = 0; } else { c.X = loc.X; c.Y = loc.Y; c.Z = loc.Z; }
            c.Radius = radius == 0f ? 10f : radius;
            c.RefChangedAt = now;
            c.FadeTime = fadeIn; c.FadeElapsed = 0; c.FadeState = fadeIn > 0f ? 1 : 0;
            c.Volume = volume; c.AskedVolume = asked;
            c.Flags = (dataLoops ? FlagLoop : 0) | flags;
            c.Pitch = pitch;
            c.SourceGain = c.FadeState == 1 ? 0f : Clamp(c.Volume, 0f, 1f);
            c.Reference = Math.Max(c.RefFrom, 1f);
            c.Age = 0; c.Length = length;
            Output(c, l);
            return pick;
        }

        /// <summary>UALAudioSubsystem::StopSound(index) (!0x10006c20): the source is freed (id, actor, flags, priority 0).</summary>
        public void StopSource(int i)
        {
            var c = Sources[i];
            c.Id = 0; c.ActorId = 0; c.Sound = null; c.Flags = 0; c.Priority = 0; c.Gain = 0; c.SourceGain = 0; c.FadeState = 0;
            c.Generation++;
        }

        /// <summary>
        /// UALAudioSubsystem::StopSound(Actor, Sound) (!0x100081b0, from AActor::execStopSound): every source of the actor
        /// (and that sound, when given); both null → every source except music (flag 8, "stopsounds").
        /// </summary>
        public int StopSound(int actorId, string sound)
        {
            int n = 0;
            for (int i = 0; i < Sources.Length; i++)
            {
                var s = Sources[i];
                if (!s.Active) continue;
                bool hit;
                if (actorId == 0 && sound == null) hit = (s.Flags & FlagMusic) == 0;
                else if (sound == null) hit = s.ActorId == actorId;
                else if (actorId == 0) hit = string.Equals(s.Sound, sound, StringComparison.OrdinalIgnoreCase);
                else hit = s.ActorId == actorId && string.Equals(s.Sound, sound, StringComparison.OrdinalIgnoreCase);
                if (hit) { StopSource(i); n++; }
            }
            return n;
        }

        /// <summary>UALAudioSubsystem::NoteDestroy (!0x100082c0): an ambient source of the actor stops, others play on in place.</summary>
        public void NoteDestroy(int actorId)
        {
            for (int i = 0; i < Sources.Length; i++)
            {
                var s = Sources[i];
                if (!s.Active || s.ActorId != actorId) continue;
                if ((s.Id & 0xe) == 8) StopSource(i);
                else s.ActorId = 0;
            }
        }

        public void StopAll() { for (int i = 0; i < Sources.Length; i++) StopSource(i); }

        /// <summary>AActor::GetAmbientVolume (HP3 Engine.dll!0x103da2b0): SoundVolume/255, × AmbientVolume unless bFullVolume.</summary>
        public float GetAmbientVolume(in Ambient a) => a.FullVolume ? a.SoundVolume * 0.003921569f : a.SoundVolume * AmbientVolume * 0.003921569f;

        public static float AmbientPitch(byte soundPitch) => Clamp(soundPitch * 0.015625f, 0.5f, 2f);

        struct Candidate { public Ambient A; public float Priority; public int Flags; public int Id; public int Order; }
        readonly List<Candidate> _candidates = new List<Candidate>();

        /// <summary>
        /// UALAudioSubsystem::UpdateAmbientSounds (!0x1000a680) for one actor: skipped when a source plays its id
        /// (ActorIndex·16 + 8); the viewer's own → candidate with flags 0x32; else heard when dist² from the listener ≤
        /// (SoundRadius·100·mult)² (mult 1 with a clear line, else the zone multiplier) → flags 0x22, priority with
        /// mult·SoundRadius.
        /// </summary>
        void UpdateAmbientSounds(in Ambient a, in Listener l, int order)
        {
            int id = a.ActorId * 16 + 8;
            for (int i = 0; i < Sources.Length; i++) if (Sources[i].Id == id) return;
            float vol = GetAmbientVolume(a);
            if (a.OwnedByViewer)
            {
                _candidates.Add(new Candidate { A = a, Flags = AmbientOwnFlags, Id = id, Order = order, Priority = SoundPriority(l, a.Location, vol, a.SoundRadius, AmbientOwnFlags) });
                return;
            }
            float mult = Audible(a.Location, l.Location, a.ActorId, a.SoundOcclusion) ? 1f : RadiusMultiplier(Zone(a.Location), l.Zone);
            float lim = a.SoundRadius * MaxRadiusMultiplier * mult;
            var d = a.Location - l.Location;
            if (d.X * d.X + d.Y * d.Y + d.Z * d.Z <= lim * lim)
                _candidates.Add(new Candidate { A = a, Flags = AmbientFlags, Id = id, Order = order, Priority = SoundPriority(l, a.Location, vol, mult * a.SoundRadius, AmbientFlags) });
        }

        /// <summary>
        /// UALAudioSubsystem::Update (!0x1000aab0) at presentation time <paramref name="now"/> (seconds). Returns the
        /// clamped step (0.0001..1 s).
        /// </summary>
        public float Update(in Listener l, IReadOnlyList<Ambient> ambient, double now)
        {
            float dt = double.IsNaN(_lastTime) ? 0.0001f : (float)(now - _lastTime);
            _lastTime = now;
            if (dt < 0.0001f) dt = 0.0001f; else if (dt >= 1f) dt = 1f;

            // Sources that stopped playing (AL_SOURCE_STATE == AL_STOPPED) are freed: non-looping ones past their length.
            for (int i = 0; i < Sources.Length; i++)
            {
                var s = Sources[i];
                if (!s.Active) continue;
                s.Age += dt;
                if (!s.Looping && s.Length > 0 && s.Age * s.Pitch >= s.Length) StopSource(i);
            }

            // Ambient sounds: candidates sorted by priority (highest first), played until one is refused.
            _candidates.Clear();
            if (ambient != null)
                for (int k = 0; k < ambient.Count; k++)
                    if (ambient[k].Sound != null) UpdateAmbientSounds(ambient[k], l, k);
            if (_candidates.Count > 0)
            {
                _candidates.Sort((x, y) => y.Priority != x.Priority ? y.Priority.CompareTo(x.Priority) : x.Order.CompareTo(y.Order));
                foreach (var c in _candidates)
                {
                    float radius = c.A.SoundRadius == 0f ? DefaultRadius : c.A.SoundRadius;
                    if (PlaySound(c.A.ActorId, c.Id, c.A.Sound, c.A.Location, GetAmbientVolume(c.A), radius, AmbientPitch(c.A.SoundPitch),
                                  c.Flags, 0f, 0f, l, now, c.A.Length, c.A.DataLoops) < 0) break;
                }
            }

            // Ambient sources out of range or whose actor changed its AmbientSound stop.
            for (int i = 0; i < Sources.Length; i++)
            {
                var s = Sources[i];
                if (!s.Active || (s.Id & 0xe) != 8 || s.ActorId == 0) continue;
                Ambient? a = ActorAmbient?.Invoke(s.ActorId);
                var loc = a.HasValue ? a.Value.Location : new Vector(s.X, s.Y, s.Z);
                var d = loc - l.Location;
                float lim = s.EffectiveRadius * MaxRadiusMultiplier;
                if (lim * lim < d.X * d.X + d.Y * d.Y + d.Z * d.Z || !a.HasValue
                    || !string.Equals(a.Value.Sound, s.Sound, StringComparison.OrdinalIgnoreCase))
                    StopSource(i);
            }

            for (int i = 0; i < Sources.Length; i++)
            {
                var s = Sources[i];
                if (!s.Active) continue;
                float gain = s.Volume;
                Ambient? amb = null;
                if (s.ActorId != 0 && (s.Flags & FlagNoMove) == 0)
                {
                    var p = ActorLocation?.Invoke(s.ActorId) ?? (false, default(Vector));
                    if (p.ok && (s.Flags & FlagNo3D) == 0) { s.X = p.loc.X; s.Y = p.loc.Y; s.Z = p.loc.Z; }
                    if ((s.Flags & FlagUpdatePitch) != 0 || (s.Id & 0xe) == 8) amb = ActorAmbient?.Invoke(s.ActorId);
                    if ((s.Flags & FlagUpdatePitch) != 0 && amb.HasValue && !DisablePitch) s.Pitch = AmbientPitch(amb.Value.SoundPitch);
                    if ((s.Id & 0xe) == 8 && amb.HasValue)
                    {
                        float v = GetAmbientVolume(amb.Value) * SoundVolume;
                        s.Volume = v;
                        gain = v;
                        if (amb.Value.LightScale != 1f) gain *= amb.Value.LightScale;
                    }
                }
                if (s.FadeState == 1)
                {
                    if (dt < 1f) s.FadeElapsed += dt;
                    if (s.FadeElapsed < s.FadeTime) gain = s.FadeElapsed / s.FadeTime * gain;
                    else s.FadeState = 0;
                }
                if (s.FadeState == 2)
                {
                    if (dt < 1f) s.FadeElapsed += dt;
                    if (s.FadeTime <= s.FadeElapsed) { StopSource(i); continue; }
                    gain = (1f - s.FadeElapsed / s.FadeTime) * gain;
                }
                s.SourceGain = Clamp(gain, 0f, 1f);
                var src = new Vector(s.X, s.Y, s.Z);
                if ((s.Flags & FlagNo3D) == 0)
                {
                    float target = s.Radius;
                    byte occ = s.ActorId != 0 && ActorOcclusion != null ? ActorOcclusion(s.ActorId) : (byte)0;
                    if (!Audible(src, l.Location, s.ActorId, occ))
                    {
                        float m = RadiusMultiplier(Zone(src), l.Zone);
                        s.EffectiveRadius = m * target;
                        target = m * target * 0.35f;
                    }
                    else s.EffectiveRadius = target;
                    if (s.RefTarget != target) { s.RefChangedAt = now; s.RefTarget = target; }
                    double t = now - s.RefChangedAt;
                    float r;
                    if (t >= 1.0) { s.RefFrom = target; r = target; }
                    else r = (float)((target - s.RefFrom) * t + s.RefFrom);
                    s.Reference = r < 1f ? 1f : r;
                }
                s.Priority = SoundPriority(l, src, s.Volume, s.EffectiveRadius, s.Flags);
                Output(s, l);
            }
            return dt;
        }

        /// <summary>The OpenAL inverse-distance-clamped gain and the pan of a source for the listener.</summary>
        void Output(Source s, in Listener l)
        {
            if ((s.Flags & FlagNo3D) != 0) { s.Distance = 0; s.Gain = s.SourceGain; s.Pan = 0; return; }
            var d = new Vector(s.X, s.Y, s.Z) - l.Location;
            float dist = (float)Math.Sqrt((double)d.X * d.X + (double)d.Y * d.Y + (double)d.Z * d.Z);
            s.Distance = dist;
            s.Gain = Clamp(s.SourceGain * InverseDistanceClamped(dist, s.Reference, RollOff), 0f, 1f);
            float fwd = d.X * l.Forward.X + d.Y * l.Forward.Y + d.Z * l.Forward.Z;
            float right = d.X * l.Right.X + d.Y * l.Right.Y + d.Z * l.Right.Z;
            s.Pan = dist < 1e-3f ? 0f : (float)(Math.Atan2(right, Math.Abs(fwd)) / (Math.PI / 2));
        }

        /// <summary>AL_INVERSE_DISTANCE_CLAMPED (OpenAL 1.0): ref / (ref + rolloff·(clamp(d, ref, ∞) − ref)).</summary>
        public static float InverseDistanceClamped(float dist, float reference, float rolloff)
        {
            if (reference <= 0f) return 1f;
            if (dist < reference) dist = reference;
            float den = reference + rolloff * (dist - reference);
            return den <= 0f ? 1f : reference / den;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
