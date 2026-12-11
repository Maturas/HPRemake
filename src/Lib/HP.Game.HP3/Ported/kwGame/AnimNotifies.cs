using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using SoundGroup = HP.Game.HP3.Core.Object.SoundGroup;

// H3.CHK: the AnimNotify objects of Actor.AnimNotifys (HP.Sim.IAnimNotifyObject; LevelLoader.NotifyObjectData reads them,
// AActor::SetAnimNotifys / AddNotifyObj puts them on the animation, the mesh instance calls Notify(owner) when the animation
// passes them). Before, Actor.AnimNotifys was not modelled at all ("no C# field"), so none of these sounds played: the
// heroes' climbing scrapes, the transfigured rabbit's hops/chews/digs and the bird's fidget calls, the salamanders',
// fire crabs' and bundimuns' attack/hit sounds, Buckbeak's hooves/wings/squawks, the Express luggage and intro scene, the
// boggart wardrobe's thumps, the ice crashes, the Whomping Willow's creaks, the tapestries, the well and the cauldron.
namespace HP.Game.HP3.Engine
{
    public partial class AnimNotify : IAnimNotifyObject
    {
        Name IAnimNotifyObject.NotifyAnimName => AnimName;
        float IAnimNotifyObject.NotifyTime => Time;
        float IAnimNotifyObject.NotifyFrame => frame;
        void IAnimNotifyObject.Notify(Actor owner) => NativeNotify(owner);

        /// <summary>UAnimNotify::Notify (native, virtual): nothing on the base class.</summary>
        protected virtual void NativeNotify(Actor owner) { }
    }

    public partial class AnimNotify_Scripted
    {
        /// <summary>UAnimNotify_Scripted::Notify (Engine.dll!0x104e95b0): the script event Notify(Owner).</summary>
        protected override void NativeNotify(Actor owner) => Notify(owner);
    }

    /// <summary>
    /// Engine.AnimNotify_Sound (native class with no script; Engine/AnimNotify_Sound.uc: Sound, Volume = 1, int Radius).
    /// UAnimNotify_Sound::Notify (Engine.dll!0x104e9440): the audio device plays the sound at the owner — volume Volume,
    /// radius Radius (0 → the device default), pitch 1, no slot. **Not the original (labelled):** sent as the owner's
    /// PlaySound event (SLOT_None), which also applies the owner's SoundDampening (an Instigator rule of execPlaySound
    /// the direct device call skips; no placed AnimNotify_Sound owner has an Instigator).
    /// </summary>
    public class AnimNotify_Sound : AnimNotify
    {
        public ObjRef Sound;
        public float Volume = 1f;   // Engine.AnimNotify_Sound.default.Volume
        public int Radius;

        protected override void NativeNotify(Actor owner)
        {
            if (Sound.IsNone || owner == null) return;
            owner.PlaySound(Sound, SoundSlot.None, Volume, false, Radius, 1f);
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public partial class AnimNotify_KWSound
    {
        /// <summary>
        /// kwGame.AnimNotify_KWSound.Notify (event): the owner plays Sound (SLOT_None, Volume, bNoOverride, Radius,
        /// Pitch × RandRange(PitchRandRange), bAttenuate, No3D) when set, then PlayFX of RandSounds (one random group:
        /// Actor.PlayFX's sound part, after KWPawn.PlayFX's own group pick on a pawn). The draws: <see cref="FxRandom"/>
        /// (labelled), salted by the notify's animation and time.
        /// </summary>
        public override void Notify(Actor Owner)
        {
            if (Owner == null) return;
            var r = new FxRandom(Owner, FxRandom.Salt(AnimName.Text) ^ System.BitConverter.SingleToInt32Bits(frame + Time));
            if (!Sound.IsNone)
                Owner.PlaySound(Sound, SoundSlot.None, Volume, bNoOverride, Radius, Pitch * r.RandRange(PitchRandRange.Min, PitchRandRange.Max), bAttenuate, No3D);
            if (RandSounds != null && RandSounds.Count > 0) ActorFx.PlayFXSounds(Owner, RandSounds, ref r);
        }
    }

    /// <summary>Engine.Actor.PlayFX / kwGame.KWPawn.PlayFX for the calls H3.CHK ported, with <see cref="FxRandom"/> draws.</summary>
    public static class ActorFx
    {
        /// <summary>
        /// The sound part of PlayFX(, sounds): on a KW pawn first KWPawn.PlayFX's own pick (GetRandSoundGrp: its
        /// LocalizedSound line — none in the groups these calls play), then Actor.PlayFX's: GetRandSoundGrp (a random group),
        /// the group's volume/radius/pitch (each ≤ 0 → TransientSoundVolume/Radius/Pitch), pitch range (both ≤ 0 → 0.8–1.2),
        /// PlaySound(Sound, slot, volume, Radius, Pitch × RandRange(range)).
        /// </summary>
        public static void PlayFXSounds(Actor a, List<SoundGroup> sounds, ref FxRandom rnd)
        {
            if (a == null || sounds == null || sounds.Count == 0) return;
            if (a is KWPawn) rnd.Rand(sounds.Count);
            var g = sounds[rnd.Rand(sounds.Count)];
            float vol = g.Volume <= 0f ? a.TransientSoundVolume : g.Volume;
            float rad = g.Radius <= 0f ? a.TransientSoundRadius : g.Radius;
            float pitch = g.Pitch <= 0f ? a.TransientSoundPitch : g.Pitch;
            var r = g.PitchRange;
            if (r.Min <= 0f && r.Max <= 0f) { r.Min = 0.8f; r.Max = 1.2f; }
            float p = pitch * rnd.RandRange(r.Min, r.Max);
            if (!g.Sound.IsNone) a.PlaySound(g.Sound, (byte)g.slot, vol, false, rad, p);
        }

        /// <summary>PlayFX(anim, sounds) on a KW pawn with <see cref="FxRandom"/> draws for the sound (salt
        /// <paramref name="salt"/>); the animation part is KWPawn.PlayFX's (no draws).</summary>
        public static int PlayFX(KWPawn p, Core.Object.AnimGroup anim, List<SoundGroup> sounds, int salt)
        {
            if (p == null) return 0;
            var r = new FxRandom(p, salt);
            PlayFXSounds(p, sounds, ref r);
            // No animation: nothing else happens in PlayFX (the port's LastPlayFXAnim bookkeeping is left alone).
            return anim.anim.IsNone ? 0 : p.PlayFX(anim, null);
        }
    }
}