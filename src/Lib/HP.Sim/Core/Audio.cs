using System;
using System.Collections.Generic;

namespace HP.Sim
{
    /// <summary>Engine.Actor.ESoundSlot values (Actor.uc). The PlaySound default slot in HP1 is SLOT_Misc.</summary>
    public static class SoundSlot
    {
        public const byte None = 0, Misc = 1, Pain = 2, Interact = 3, Ambient = 4, Talk = 5, Interface = 6;
    }

    /// <summary>Engine.Actor.EMusicTransition values (Actor.uc).</summary>
    public static class MusicTransition
    {
        public const byte None = 0, Instant = 1, Segue = 2, Fade = 3, FastFade = 4, SlowFade = 5;
    }

    /// <summary>
    /// Durations of sound and music objects as the engine computes them without decoding: AActor::execGetSoundDuration
    /// (Engine.dll!0x10baa0) → USound+0x60, filled by FSoundData::GetPeriod (!0x7ec40) — Unreal.Formats
    /// Sound.StoredDuration / Music.StoredDuration. Content, not state: the same for every machine (handover §4.4).
    /// </summary>
    public interface ISoundData
    {
        /// <summary>Duration in seconds as the float the native returns; 0 when unknown.</summary>
        float GetSoundDuration(ObjRef sound);
        /// <summary>Length of a Music object in seconds (non-looping playback end); 0 when unknown.</summary>
        float GetMusicDuration(ObjRef music);
    }

    /// <summary>Dictionary-backed <see cref="ISoundData"/> (tests, tools).</summary>
    public sealed class SoundTable : ISoundData
    {
        public readonly Dictionary<ObjRef, float> Sounds = new Dictionary<ObjRef, float>();
        public readonly Dictionary<ObjRef, float> Music = new Dictionary<ObjRef, float>();
        public float GetSoundDuration(ObjRef sound) => Sounds.TryGetValue(sound, out var d) ? d : 0f;
        public float GetMusicDuration(ObjRef music) => Music.TryGetValue(music, out var d) ? d : 0f;
    }

    /// <summary>
    /// Presentation-side voice table of the original audio device (UGalaxyAudioSubsystem::PlaySound, Galaxy.dll!0x7730;
    /// EffectsChannels=16 in HP1 Default.ini) driven by the simulation's PlaySound events. Engine-free and
    /// deterministic so every presentation (Unity, tests) applies the same slot rules:
    /// <list type="bullet">
    /// <item>Sound id = owner*16 + slot*2 + bNoOverride (AActor::execPlaySound, Engine.dll!0x10ace0); SLOT_None gets a
    /// fresh id per play (a decrementing counter ×16), so SLOT_None sounds never replace each other.</item>
    /// <item>A voice playing the same id (ignoring the no-override bit) is taken over: the old sound stops and the new
    /// one starts — unless the new request has bNoOverride, then the request is dropped. This is the dialog rule:
    /// a new line on an actor's SLOT_Talk cuts the previous one.</item>
    /// <item>Otherwise the voice with the lowest priority ≤ the new priority is stolen; priority =
    /// (1 − distance/Radius)·Volume measured from the listener; no voice → the sound is not played.</item>
    /// <item>Hearing (AActor::CheckHearSound, Engine.dll!0x10a870): a player hears a sound when the distance² from its
    /// view actor is below Radius²/1.3; behind BSP (FastLineCheck) the limit is ×0.6 and the volume ×0.35
    /// (<see cref="CheckHearSound"/>, K8).</item>
    /// </list>
    /// A voice ends at start + duration (looping sounds and unknown durations never end by themselves).
    /// </summary>
    public sealed class SoundVoices
    {
        public struct Voice
        {
            public int Id;
            public string Sound;
            public int SourceActor;
            public double Start, End;
            public float Priority;
            public bool Active;
        }

        public readonly Voice[] Voices;
        int _freeSlot;

        public SoundVoices(int effectsChannels = 16) { Voices = new Voice[effectsChannels]; }

        /// <summary>AActor::CheckHearSound distance test: dist² &lt; Radius² · 0.7692308.</summary>
        public static bool IsAudible(Vector listener, Vector source, float radius)
        {
            var d = source - listener;
            float r = radius == 0f ? 1600f : radius;
            return d.X * d.X + d.Y * d.Y + d.Z * d.Z < r * r * 0.7692308f;
        }

        /// <summary>
        /// AActor::CheckHearSound (Engine.dll!0x1040a870) for one hearer, occlusion included (K8, 2026-11-14): heard when
        /// dist² &lt; Radius²/1.3 (from the hearer's ViewTarget); when the BSP blocks the line between them
        /// (UModel::FastLineCheck, <paramref name="lineOfSight"/> false) the limit is multiplied by 0.6 — unless the source's
        /// Owner is the hearer (<paramref name="ownedByHearer"/>) — and the volume (Parameters.X) by 0.35, then
        /// dist² &gt; limit drops the sound. The device then attenuates the voice linearly, (1 − d/Radius)·Volume, every update
        /// (UGalaxyAudioSubsystem::Update, Galaxy.dll!0x106081f0; 2D: Use3dHardware=False). Returns false when not heard.
        /// </summary>
        public static bool CheckHearSound(Vector listener, Vector source, float radius, bool lineOfSight, bool ownedByHearer, ref float volume)
        {
            var d = source - listener;
            float r = radius == 0f ? 1600f : radius;
            float limit = r * r * 0.7692308f;
            float distSq = d.X * d.X + d.Y * d.Y + d.Z * d.Z;
            if (!(distSq < limit)) return false;
            if (lineOfSight) return true;
            if (!ownedByHearer) limit *= 0.6f;
            volume *= 0.35f;
            return !(distSq > limit);
        }

        /// <summary>Frees voices whose sound has ended at time <paramref name="now"/> (seconds).</summary>
        public void Update(double now)
        {
            for (int i = 0; i < Voices.Length; i++)
                if (Voices[i].Active && Voices[i].End <= now) Voices[i] = default;
        }

        /// <summary>
        /// Applies one PlaySound request. Returns the voice index used (−1 = dropped); <paramref name="stopped"/> is the
        /// voice that was cut (its previous content), if any.
        /// </summary>
        public int Play(int id, string sound, int sourceActor, float volume, float radius, float duration, bool looping,
                        Vector listener, Vector source, double now, out Voice stopped, float? fixedPriority = null)
        {
            stopped = default;
            if (sound == null) return -1;
            if ((id & 0xe) == 0) id = --_freeSlot * 16;
            float r = radius == 0f ? 1600f : radius;
            var d = source - listener;
            float dist = (float)Math.Sqrt((double)d.X * d.X + (double)d.Y * d.Y + (double)d.Z * d.Z);
            float priority = fixedPriority ?? (1f - dist / r) * volume;
            int pick = -1;
            float best = priority;
            for (int i = 0; i < Voices.Length; i++)
            {
                var v = Voices[i];
                if (v.Active && ((v.Id ^ id) & ~1) == 0)
                {
                    if ((id & 1) != 0) return -1; // bNoOverride: the playing sound wins
                    pick = i;
                    break;
                }
                float vp = v.Active ? v.Priority : 0f;
                if (vp <= best) { best = vp; pick = i; }
            }
            if (pick < 0) return -1;
            if (Voices[pick].Active) stopped = Voices[pick];
            Voices[pick] = new Voice
            {
                Id = id,
                Sound = sound,
                SourceActor = sourceActor,
                Start = now,
                End = looping || duration <= 0f ? double.PositiveInfinity : now + duration,
                Priority = priority,
                Active = true,
            };
            return pick;
        }

        /// <summary>StopSound(Sound, Slot) of an actor: stops voices with that id (and sound, when given).</summary>
        public int Stop(int id, string sound)
        {
            int n = 0;
            for (int i = 0; i < Voices.Length; i++)
                if (Voices[i].Active && ((Voices[i].Id ^ id) & ~1) == 0 && (sound == null || string.Equals(Voices[i].Sound, sound, StringComparison.OrdinalIgnoreCase)))
                { Voices[i] = default; n++; }
            return n;
        }
    }
}
