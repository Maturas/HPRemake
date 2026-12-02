using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.5: sounds that draw from the engine's random stream. The sounds themselves are presentation, but their FRand /
// RandRange / Rand draws advance the one random stream every later choice of the level uses (crowd spawns, house points,
// prices, creature moves), so they are simulated with their draws in the original order (the H2.3 / H2.4 random-stream
// gap, together with the eye-blink channels, Engine/EyeBlink.cs).

namespace HP.Game.HP2.hgame
{
    public partial class HChar
    {
        /// <summary>
        /// hgame.HChar.PlayFootStep (the walk animations' notify): in water the splash, else one of three steps for the
        /// surface under the feet (one FRand) at a random volume and pitch (two RandRange). The surface (TraceTexture's
        /// FootstepSound) only picks the sound set: not simulated (presentation).
        /// </summary>
        public virtual void PlayFootStep()
        {
            if (FootRegion.Zone != null && FootRegion.Zone.bWaterZone)
            {
                PlaySound(WaterStep, SoundSlot.Interact, 1f, false, 1000f, 1f);
                return;
            }
            float decision = FRand();
            string step = decision < 0.34f ? "HPSounds.FootSteps.HAR_foot_stone1" : decision < 0.67f ? "HPSounds.FootSteps.HAR_foot_stone2" : "HPSounds.FootSteps.HAR_foot_stone3";
            float vol = GetFootStepVol() * RandRange(0.7f, 1.0f);
            float pitch = RandRange(0.7f, 1.3f);
            PlaySound(new ObjRef(step), SoundSlot.Interact, vol, false, 1000f, pitch);
        }

        public virtual float GetFootStepVol() => 0.5f;

        /// <summary>hgame.HChar.GetRandomFallSound: one of the soundFalling entries (one Rand draw).</summary>
        public virtual ObjRef GetRandomFallSound()
        {
            int n = 0;
            while (n < 10 && !soundFalling[n].IsNone) n++;
            return n > 0 ? soundFalling[Rand(n)] : default;
        }

        /// <summary>hgame.HChar.HandleFallSounds: falling with nothing within fFallSoundDist below → a random fall sound
        /// (once per fall); on the ground it stops.</summary>
        public virtual void HandleFallSounds()
        {
            if (soundFalling[0].IsNone) return;
            if (Physics == EPhysics.PHYS_Falling)
            {
                if (soundCurrFalling.IsNone && FastTrace(Location + new Vector(0f, 0f, -fFallSoundDist), Location))
                {
                    soundCurrFalling = GetRandomFallSound();
                    PlaySound(soundCurrFalling, SoundSlot.None);
                }
            }
            else if (!soundCurrFalling.IsNone)
            {
                StopSound(soundCurrFalling, SoundSlot.None);
                soundCurrFalling = default;
            }
        }
    }

    public partial class harry
    {
        /// <summary>
        /// hgame.harry.PlayFootStep (from PlayerTick on the walk/run frames): in water the splash; a heavy Harry (Fatness
        /// &gt; 200) thumps (two RandRange) and shakes the view; else one of three steps (one FRand) of the set for what he
        /// walks on: ectoplasm or web while stuck in them, else the floor texture's FootstepSound 128 uu below (wood when
        /// the trace finds no BSP surface). Not simulated: the noise Harry makes on hard floors
        /// (HearHarryRecipient.PawnHearHarryNoise, MakeNoise; no HP2 hearer is ported yet).
        /// L6 (owner feedback, 2026-11-13): the surface sets (before: always stone).
        /// </summary>
        public virtual void PlayFootStep()
        {
            if (FootRegion.Zone != null && FootRegion.Zone.bWaterZone)
            {
                PlaySound(WaterStep, SoundSlot.Interact, 1f, false, 1000f, 1f);
                return;
            }
            if (Fatness > 200)
            {
                float v = RandRange(0.4f, 0.7f), p = RandRange(0.5f, 1.0f);
                PlaySound(new ObjRef("HPSounds.Adv1Willow.Big_whomp2"), SoundSlot.None, v, false, 500f, p);
                Unported.Call("hgame.harry.PlayFootStep(ShakeView)");
                return;
            }
            string set;
            if (iEctoRefCount > 0 || iWebAnimRefCount > 0) set = "ecto";
            else
            {
                var tex = TraceTexture(Location + new Vector(0f, 0f, -128f), Location, out _);
                set = tex.IsNone ? "wood" : FootstepSet(TextureFootstepSound(tex));
            }
            float decision = FRand();
            int n = decision < 0.34f ? 1 : decision < 0.67f ? 2 : 3;
            PlaySound(new ObjRef("HPSounds.FootSteps.HAR_foot_" + set + n), SoundSlot.None, 1f, false, 1000f, 0.9f);
            // H2.10: bMakeNoise (hard floors: wood, stone, cave, metal) tells the listening boss (the Basilisk's
            // PawnHearHarryNoise); Accessed None without one. MakeNoise (Pawn hearing) is not modelled.
            if (set == "wood" || set == "stone" || set == "cave" || set == "metal") HearHarryRecipient?.PawnHearHarryNoise();
        }

        /// <summary>The HAR_foot_* sound set of a floor surface (hgame.harry.PlayFootStep's switch).</summary>
        static string FootstepSet(EFootstepSound s)
        {
            switch (s)
            {
                case EFootstepSound.FOOTSTEP_Rug: return "rug";
                case EFootstepSound.FOOTSTEP_Wood: return "wood";
                case EFootstepSound.FOOTSTEP_Stone: return "stone";
                case EFootstepSound.FOOTSTEP_cave: return "cave";
                case EFootstepSound.FOOTSTEP_cloud: return "cloud";
                case EFootstepSound.FOOTSTEP_wet: return "wet";
                case EFootstepSound.FOOTSTEP_grass: return "grass";
                case EFootstepSound.FOOTSTEP_metal: return "metal";
                default: return "wood";
            }
        }

        /// <summary>
        /// hgame.harry.PlayJumpEmoteSound: Harry as Goyle grunts one of three Goyle emotes (one Rand(3)); Harry plays his
        /// JumpSound (SLOT_Talk, 1.5, radius 1200). L6 (owner feedback 2026-11-13; before: an inert stub).
        /// </summary>
        void TalkSound(string name) => PlaySound(new ObjRef("HPSounds.Har_Emotes." + name), SoundSlot.Talk);

        /// <summary>hgame.harry.PlayLandedEmoteSound: one of five landing gasps (Goyle: his five; one Rand(5)). L18.</summary>
        public virtual void PlayLandedEmoteSound()
        {
            int r = Rand(5);
            if (bIsGoyle) TalkSound(r == 0 ? "PC_AsG_Adv7aSlyth_24" : "PC_AsG_Adv7aSlyth_24" + (char)('a' + r - 1));
            else TalkSound("landing" + (r + 1));
        }

        /// <summary>hgame.harry.PlayFallingPullupEmoteSound (Goyle: one of three, Rand(3)). L18.</summary>
        public virtual void PlayFallingPullupEmoteSound()
        {
            if (bIsGoyle) { switch (Rand(3)) { case 0: TalkSound("AsG_pullup_3"); break; case 1: TalkSound("AsG_pullup_4"); break; default: TalkSound("AsG_pullup_6"); break; } }
            else TalkSound("pull_up3");
        }

        /// <summary>hgame.harry.PlayEasyPullupEmoteSound (climb32). L18.</summary>
        public virtual void PlayEasyPullupEmoteSound()
        {
            if (bIsGoyle) { switch (Rand(3)) { case 0: TalkSound("AsG_pullup_1"); break; case 1: TalkSound("AsG_pullup_2"); break; default: TalkSound("AsG_pullup_5"); break; } }
            else TalkSound("EmotiveHarry5_b_pullup6");
        }

        /// <summary>hgame.harry.PlayHardPullupEmoteSound (climb64 / climb96). L18.</summary>
        public virtual void PlayHardPullupEmoteSound()
        {
            if (bIsGoyle) { switch (Rand(3)) { case 0: TalkSound("AsG_pullup_3"); break; case 1: TalkSound("AsG_pullup_4"); break; default: TalkSound("AsG_pullup_6"); break; } }
            else TalkSound("EmotiveHarry5_a_pullup5");
        }

        /// <summary>hgame.harry.PlayFallDeepEmoteSound: after 1.5 s in the air (Goyle: Rand(5), the fifth case silent). L18.</summary>
        public virtual void PlayFallDeepEmoteSound()
        {
            if (bIsGoyle)
            {
                switch (Rand(5))
                {
                    case 0: TalkSound("PC_AsG_Adv7aSlyth_29"); break;
                    case 1: TalkSound("PC_AsG_Emote_19"); break;
                    case 2: TalkSound("PC_AsG_Emote_19a"); break;
                    case 3: TalkSound("PC_AsG_Emote_19b"); break;
                }
            }
            else TalkSound("falldeep2");
        }

        public virtual void PlayJumpEmoteSound()
        {
            if (bIsGoyle)
            {
                switch (Rand(3))
                {
                    case 0: PlaySound(new ObjRef("HPSounds.Har_Emotes.PC_AsG_Emote_20"), SoundSlot.Talk); break;
                    case 1: PlaySound(new ObjRef("HPSounds.Har_Emotes.PC_AsG_Emote_20a"), SoundSlot.Talk); break;
                    case 2: PlaySound(new ObjRef("HPSounds.Har_Emotes.PC_AsG_Emote_20b"), SoundSlot.Talk); break;
                }
            }
            else PlayOwnedSound(JumpSound, SoundSlot.Talk, 1.5f, false, 1200f, 1f);
        }

        /// <summary>
        /// hgame.harry.PlayLandedSound: in water the splash; else the landing sound of the floor texture 128 uu below
        /// (stone, also for no surface: the original reads FootstepSound of None as 0; rug for rug/cloud/grass; wet;
        /// metal; wood keeps stone), louder the longer Harry was in the air (0.3·t up to 1 s, then +0.7 per 0.5 s), doubled
        /// after a drop of more than 40 uu below where the fall began (SLOT_Interact, radius 1000, pitch 0.9). Not
        /// simulated: the noise (PawnHearHarryNoise, MakeNoise). L6 (owner feedback 2026-11-13; before: silent).
        /// </summary>
        public virtual void PlayLandedSound()
        {
            if (FootRegion.Zone != null && FootRegion.Zone.bWaterZone)
            {
                PlaySound(WaterStep, SoundSlot.Interact, 1f, false, 1000f, 1f);
                return;
            }
            var tex = TraceTexture(Location + new Vector(0f, 0f, -128f), Location, out _);
            string step = "stone";
            switch (TextureFootstepSound(tex))
            {
                case EFootstepSound.FOOTSTEP_cloud:
                case EFootstepSound.FOOTSTEP_grass:
                case EFootstepSound.FOOTSTEP_Rug: step = "rug"; break;
                case EFootstepSound.FOOTSTEP_wet: step = "wet"; break;
                case EFootstepSound.FOOTSTEP_metal: step = "metal"; break;
            }
            float vol = fTimeInAir < 1f ? 0.3f * fTimeInAir : 0.3f + (fTimeInAir - 1f) * 0.7f / 0.5f;
            if (Location.Z < fFallingZ - 40f) vol *= 2f;
            PlaySound(new ObjRef("HPSounds.FootSteps.HAR_landing_" + step), SoundSlot.Interact, vol, false, 1000f, 0.9f);
            HearHarryRecipient?.PawnHearHarryNoise();   // H2.10: the listening boss hears every landing
        }
    }
}
