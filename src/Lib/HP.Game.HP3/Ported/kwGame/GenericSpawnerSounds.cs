using HP.Sim;
using HP.Sim.Engine;

// FB1126 T27 (agent hp3fb): kwGame.KWGenericSpawner's sounds (work/hp3/src/kwGame/KWGenericSpawner.uc), left out by H3.4
// when HP3 audio was not wired: stateHitBySpell plays OpeningSnds (the AlohomoraPadLock's padlock01..03 as it opens),
// SpawningSound, ClosingSound and EndSound, SpawnObject one SingleSound per goodie — each
// PlaySound(sound, SLOT_None, SoundVolume / 255, Radius SoundRadius, Pitch SoundPitch / 64) with the original's Rand
// draws (Rand(Length) only for a non-empty list, Rand(3) always for SingleSound). The calls sit at the original's places
// in GenericSpawner.cs (one line each).
namespace HP.Game.HP3.kwGame
{
    public partial class KWGenericSpawner
    {
        void PlaySpawnerSound(ObjRef snd)
            => PlaySound(snd, SoundSlot.None, SoundVolume / 255f, false, Ue2SoundRadius, SoundPitch / 64f);

        /// <summary>stateHitBySpell, Anims.Opening set: PlaySound(OpeningSnds[Rand(Length)]) when the list is not empty.</summary>
        internal void PlayOpeningSound()
        {
            if (OpeningSnds != null && OpeningSnds.Count > 0) PlaySpawnerSound(OpeningSnds[Rand(OpeningSnds.Count)]);
        }

        /// <summary>stateHitBySpell: PlaySound(GetRandSound(SpawningSound / ClosingSound / EndSound)).</summary>
        internal void PlaySpawningSound() => PlaySpawnerSound(GetRandSound(SpawningSound));
        internal void PlayClosingSound() => PlaySpawnerSound(GetRandSound(ClosingSound));
        internal void PlayEndSound() => PlaySpawnerSound(GetRandSound(EndSound));

        /// <summary>SpawnObject: PlaySound(SingleSound[Rand(3)]) after the spawn flash.</summary>
        internal void PlaySingleSound() => PlaySpawnerSound(SingleSound[Rand(3)]);
    }
}
