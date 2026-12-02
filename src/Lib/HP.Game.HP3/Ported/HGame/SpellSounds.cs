using HP.Sim;
using HP.Sim.Engine;

// FB1126 T27 (agent hp3fb): HGame.baseSpell's sounds (work/hp3/src/HGame/baseSpell.uc), left out when HP3 audio was not
// wired (H3D3). The flying spell's AmbientSound (spell_loop_nl, SoundRadius 80) was already a class default.
// * StateFlying.BeginState ends with PlaySound(CastSound, SLOT_None, 1.0) (cast_Alohamora, cast_Rictusempra, cast_Lumos …).
// * CreateHitEffects starts with the hit sound: fxHitSounds[Rand(Length)] (s_spell_hit2..4) at SLOT_None, volume 1,
//   radius 2000, pitch 1 — unless the actor hit is an HPPawn / SpellTrigger / Hpgenericspawner with bStopSpellSound.
//   An Alohomora padlock opened from its AlohomoraTrigger is heard through this (the Express padlocks have no own
//   opening sound: their map Anims.Opening is None, so KWGenericSpawner's OpeningSnds never play).
// The calls sit at the original's places in SpellCasting.cs (one line each).
namespace HP.Game.HP3.HGame
{
    public partial class baseSpell
    {
        /// <summary>baseSpell.StateFlying.BeginState: PlaySound(CastSound, SLOT_None, 1.0).</summary>
        internal void PlayFlyingCastSound() => PlaySound(CastSound, SoundSlot.None, 1f);

        /// <summary>baseSpell.CreateHitEffects: the hit sound (see the file header). ActorHit None: IsA is false in the
        /// original (Accessed None), so the sound plays.</summary>
        internal void PlayHitSound(Actor ActorHit)
        {
            if (fxHitSounds == null || fxHitSounds.Count == 0) return;
            if (ActorHit is HPPawn hp && hp.bStopSpellSound || ActorHit is SpellTrigger st && st.bStopSpellSound
                || ActorHit is Hpgenericspawner gs && gs.bStopSpellSound) return;
            PlaySound(fxHitSounds[Rand(fxHitSounds.Count)], SoundSlot.None, 1f, false, 2000f, 1f);
        }
    }
}
