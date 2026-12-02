using System;
using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>
    /// The channel rules of HP1's audio subsystem (Galaxy.dll, UGalaxyAudioSubsystem), engine-free so EditMode tests can
    /// check them; <c>SimAudio</c> (Unity) plays what the channels hold. Presentation only: nothing here feeds back into
    /// the simulation.
    ///
    /// • Sound id (AActor::execPlaySound, Engine.dll!0x10ace0): <c>bNoOverride + ActorIndex·16 + Slot·2</c>. We use the
    ///   simulation's stable ActorId for the actor index.
    /// • PlaySound (Galaxy.dll!0x11a4 UGalaxyAudioSubsystem::PlaySoundW): a sound without a slot ((id &amp; 0xE) == 0) gets a
    ///   fresh decreasing id (never matches another). Priority = (1 − dist/Radius)·Volume (dist from the viewer). The
    ///   channels are scanned in order: a channel with the same id (bit 0 ignored) is taken — unless the new sound has
    ///   bNoOverride, then the new sound is dropped (the "dialog channel" rule: a line on SLOT_Talk replaces the actor's
    ///   previous line); otherwise the channel with the lowest priority ≤ the new priority is taken (an empty channel has
    ///   priority 0). No such channel: the sound is dropped. The taken channel is stopped and restarted.
    /// • Channel count: Default.ini [Galaxy.GalaxyAudioSubsystem] EffectsChannels=16.
    /// • Ambient sounds (UGalaxyAudioSubsystem::Update, Galaxy.dll!0x81f0): every actor with an AmbientSound within
    ///   (SoundRadius+1)·25 UU of the viewer plays it on id ActorIndex·16+8 (SLOT_Ambient) with volume
    ///   2·SoundVolume·AmbientFactor/255 (AmbientFactor 0.7, Default.ini) and pitch SoundPitch/64; it stops when the
    ///   actor leaves that radius or changes its AmbientSound.
    /// • Playback volume each frame: Volume·max(0, 1 − dist/Radius)·SoundVolume/255 (Default.ini SoundVolume=200),
    ///   clamped to 1. **Uncertain**: Galaxy's mixer receives a 0..0x7FFF volume through calls whose arguments the
    ///   decompile lost; the linear roll-off is the priority formula the same function computes.
    /// • Pan: atan2(right, |forward|) of the source in the viewer's frame, mapped linearly to [−1, 1] (**uncertain**: the
    ///   angle is computed there, its mapping to the 0..0x7FFF pan is in the lost arguments). No Doppler (UseSpatial=False).
    /// </summary>
    public sealed class Ue1AudioMixer
    {
        public const int DefaultChannels = 16;
        public const float AmbientFactor = 0.7f;
        public const float DefaultSoundVolume = 200f / 255f;
        public const float DefaultRadius = 1600f;
        public const int SlotAmbient = 4;

        public sealed class Channel
        {
            public int Id;
            public int ActorId;
            public string Sound;
            public float X, Y, Z;
            public float Volume, Radius, Pitch;
            public float Priority;
            public float? FixedPriority;
            /// <summary>Playback state written by <see cref="Update"/>: gain 0..1 and pan −1..1.</summary>
            public float Gain, Pan;
            public bool Ambient;
            /// <summary>Incremented each time the channel starts a new sound (the player restarts its source).</summary>
            public int Generation;
            /// <summary>Seconds the sound has played (presentation clock); a non-looping sound ends at its length.</summary>
            public double Age;
            public double Length;
            public bool Looping;
            public bool Active => Sound != null;
        }

        public readonly Channel[] Channels;
        int _nextUniqueId = 0;

        /// <summary>
        /// FB1119 L65 (owner feedback: Harry's footsteps silent in HP2): HP2 plays through ALAudio (UALAudioSubsystem,
        /// ALAudio.dll), not Galaxy. Its PlaySound (!0x40f0) sets the OpenAL source gain to Volume·SoundVolume (Default.ini
        /// [ALAudio.ALAudioSubsystem] SoundVolume=0.9) and the reference distance to the sound's Radius (·0.0127 m, rolloff
        /// RollOff=1.0): OpenAL's inverse-distance model keeps full gain within the radius and falls off as R/(R + (d−R))
        /// beyond it. With Galaxy's linear roll-off (and SoundVolume 200/255) a footstep (volume 1, radius 1000, a quiet clip:
        /// peak 0.04) seen from the camera played at gain ~0.2: inaudible. True: non-ambient sounds take the ALAudio gain
        /// (ambient sounds keep the Galaxy rule — **Not the original (labelled)** for HP2's ambient sounds, not changed here).
        /// </summary>
        public bool AlAudioGain;
        public const float AlSoundVolume = 0.9f, AlRollOff = 1f;

        /// <summary>OpenAL inverse distance (clamped): 1 within <paramref name="radius"/>, R/(R + rolloff·(d−R)) beyond.</summary>
        public static float AlInverseDistance(float d, float radius) =>
            radius <= 0f || d <= radius ? 1f : radius / (radius + AlRollOff * (d - radius));

        public Ue1AudioMixer(int channels = DefaultChannels)
        {
            Channels = new Channel[channels];
            for (int i = 0; i < channels; i++) Channels[i] = new Channel();
        }

        /// <summary>Viewer (listener) location and orientation in UU: forward and right unit vectors.</summary>
        public struct Listener
        {
            public float X, Y, Z;
            public float Fx, Fy, Fz, Rx, Ry, Rz;
        }

        public static int SoundId(int actorId, int slot, bool noOverride) => (noOverride ? 1 : 0) + actorId * 16 + (slot & 7) * 2;

        static float Dist(float x, float y, float z, in Listener l)
        {
            float dx = x - l.X, dy = y - l.Y, dz = z - l.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// UGalaxyAudioSubsystem::PlaySound. Returns the channel index, or −1 when the sound is dropped. <paramref name="length"/>
        /// is the clip length in seconds (0 = unknown: the channel ends when the player reports it finished).
        /// </summary>
        public int PlaySound(int actorId, int slot, bool noOverride, string sound, float x, float y, float z, float volume, float radius, float pitch,
                             in Listener listener, double length = 0, bool looping = false)
        {
            if (sound == null) return -1;
            if (radius <= 0f) radius = DefaultRadius;
            int id = SoundId(actorId, slot, noOverride);
            if ((id & 0xE) == 0) id = --_nextUniqueId * 16;
            float priority = looping ? volume : (1f - Dist(x, y, z, listener) / radius) * volume;
            int found = -1;
            float best = priority;
            for (int i = 0; i < Channels.Length; i++)
            {
                var c = Channels[i];
                if (c.Active && ((c.Id ^ id) & ~1) == 0)
                {
                    if ((id & 1) != 0) return -1; // bNoOverride: the playing sound keeps its channel
                    found = i;
                    break;
                }
                float p = c.Active ? c.Priority : 0f;
                if (p <= best) { best = p; found = i; }
            }
            if (found < 0) return -1;
            Start(Channels[found], id, actorId, sound, x, y, z, volume, radius, pitch, priority, length, looping, false);
            return found;
        }

        /// <summary>Starts a sound on channel <paramref name="index"/> chosen elsewhere (HP.Sim SoundVoices decides the slot rules).</summary>
        public void StartOn(int index, int id, int actorId, string sound, float x, float y, float z, float volume, float radius, float pitch,
                            float priority, double length, bool looping, float? fixedPriority = null)
        {
            if (radius <= 0f) radius = DefaultRadius;
            Start(Channels[index], id, actorId, sound, x, y, z, volume, radius, pitch, priority, length, looping, false);
            Channels[index].FixedPriority = fixedPriority;
        }

        /// <summary>StopSound by sound id (bit 0 ignored) and optionally sound path; returns how many channels stopped.</summary>
        public int StopId(int id, string sound)
        {
            int n = 0;
            for (int i = 0; i < Channels.Length; i++)
            {
                var c = Channels[i];
                if (c.Active && ((c.Id ^ id) & ~1) == 0 && (sound == null || string.Equals(c.Sound, sound, StringComparison.OrdinalIgnoreCase))) { StopChannel(i); n++; }
            }
            return n;
        }

        void Start(Channel c, int id, int actorId, string sound, float x, float y, float z, float volume, float radius, float pitch, float priority,
                   double length, bool looping, bool ambient)
        {
            c.Id = id; c.ActorId = actorId; c.Sound = sound; c.X = x; c.Y = y; c.Z = z;
            c.Volume = volume; c.Radius = radius; c.Pitch = pitch; c.Priority = priority;
            c.FixedPriority = null;
            c.Length = length; c.Looping = looping; c.Ambient = ambient; c.Age = 0; c.Generation++;
        }

        public void StopChannel(int i)
        {
            var c = Channels[i];
            c.Sound = null; c.Priority = 0; c.Gain = 0; c.Ambient = false; c.Generation++;
        }

        /// <summary>Engine.Actor.StopSound-like: stops every channel of an actor (optionally one slot).</summary>
        public void StopActor(int actorId, int slot = -1)
        {
            for (int i = 0; i < Channels.Length; i++)
            {
                var c = Channels[i];
                if (c.Active && c.ActorId == actorId && (slot < 0 || ((c.Id >> 1) & 7) == slot)) StopChannel(i);
            }
        }

        public void StopAll() { for (int i = 0; i < Channels.Length; i++) StopChannel(i); }

        public static float AmbientRadius(byte soundRadius) => (soundRadius + 1) * 25f;
        public static float AmbientVolume(byte soundVolume) => 2f * soundVolume * AmbientFactor / 255f;
        public static float AmbientPitch(byte soundPitch) => soundPitch / 64f;

        readonly HashSet<int> _ambientPlaying = new HashSet<int>();

        /// <summary>
        /// One audio update (per rendered frame): ambient sources in/out of range, positions of sounds that follow
        /// their actor (<paramref name="actorPosition"/> returns false for a destroyed actor), priorities, gains and pans,
        /// and the end of non-looping sounds after <paramref name="dt"/> seconds of play.
        /// </summary>
        public void Update(in Listener l, IReadOnlyList<AmbientSoundState> ambient, Func<int, (bool ok, float x, float y, float z)> actorPosition,
                           double dt, float soundVolume = DefaultSoundVolume, Func<string, double> ambientLength = null)
        {
            // Ambient: stop channels whose actor left the radius or changed its sound.
            _ambientPlaying.Clear();
            if (ambient != null)
                for (int i = 0; i < Channels.Length; i++)
                {
                    var c = Channels[i];
                    if (!c.Active || !c.Ambient) continue;
                    int k = FindAmbient(ambient, c.ActorId);
                    if (k < 0) { StopChannel(i); continue; }
                    var a = ambient[k];
                    float r = AmbientRadius(a.SoundRadius);
                    if (a.Sound != c.Sound || Dist(a.X, a.Y, a.Z, l) > r) { StopChannel(i); continue; }
                    c.X = a.X; c.Y = a.Y; c.Z = a.Z;
                    c.Volume = AmbientVolume(a.SoundVolume); c.Radius = r; c.Pitch = AmbientPitch(a.SoundPitch);
                    _ambientPlaying.Add(c.ActorId);
                }
            if (ambient != null)
                foreach (var a in ambient)
                {
                    if (a.Sound == null || _ambientPlaying.Contains(a.ActorId)) continue;
                    float r = AmbientRadius(a.SoundRadius);
                    if (Dist(a.X, a.Y, a.Z, l) > r) continue;
                    int ch = PlaySound(a.ActorId, SlotAmbient, false, a.Sound, a.X, a.Y, a.Z, AmbientVolume(a.SoundVolume), r, AmbientPitch(a.SoundPitch), l,
                                       ambientLength?.Invoke(a.Sound) ?? 0, true);
                    if (ch >= 0) Channels[ch].Ambient = true;
                }

            for (int i = 0; i < Channels.Length; i++)
            {
                var c = Channels[i];
                if (!c.Active) continue;
                c.Age += dt;
                if (!c.Looping && c.Length > 0 && c.Age >= c.Length) { StopChannel(i); continue; }
                if (!c.Ambient && actorPosition != null && c.ActorId != 0)
                {
                    var p = actorPosition(c.ActorId);
                    if (p.ok) { c.X = p.x; c.Y = p.y; c.Z = p.z; }
                }
                float d = Dist(c.X, c.Y, c.Z, l);
                c.Priority = c.FixedPriority ?? (1f - d / c.Radius) * c.Volume;
                if (AlAudioGain && !c.Ambient) c.Gain = Math.Min(1f, c.Volume * AlInverseDistance(d, c.Radius) * AlSoundVolume);
                else
                {
                    float att = Math.Max(0f, 1f - d / c.Radius);
                    c.Gain = Math.Min(1f, c.Volume * att * soundVolume);
                }
                float dx = c.X - l.X, dy = c.Y - l.Y, dz = c.Z - l.Z;
                float fwd = dx * l.Fx + dy * l.Fy + dz * l.Fz;
                float right = dx * l.Rx + dy * l.Ry + dz * l.Rz;
                c.Pan = d < 1e-3f ? 0f : (float)(Math.Atan2(right, Math.Abs(fwd)) / (Math.PI / 2));
            }
        }

        static int FindAmbient(IReadOnlyList<AmbientSoundState> list, int actorId)
        {
            for (int i = 0; i < list.Count; i++) if (list[i].ActorId == actorId) return i;
            return -1;
        }
    }
}
