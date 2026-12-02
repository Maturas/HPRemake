using System;
using HP.Sim;
using HP.Sim.Engine;

// H3.8: kwGame.AmbientSoundTrigger (work/hp3/src/kwGame/AmbientSoundTrigger.uc) — the random positional ambience of
// HP3's levels (28 in HP3_Adv1Express): while active (touched) and not shut up (Trigger toggles), every sound slot
// plays its sound every RepeatTime seconds from a KWSpeaker placed fromCamera away from the hero's camera, in the
// slot's direction (front/back/right/left of the camera→hero line, a fixed direction, or random). Ported 1:1,
// including its Rand draws.
namespace HP.Game.HP3.kwGame
{
    public partial class AmbientSoundTrigger
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        /// <summary>Setup: a KWSpeaker per slot (SoundOcclusion None) up to and including the first empty slot.</summary>
        public virtual void Setup()
        {
            int i;
            HowManySounds = 0;
            for (i = 0; i < 8; i++)
            {
                Speaker[i] = Spawn<KWSpeaker>();
                if (Speaker[i] != null) Speaker[i].Ue2SoundOcclusion = 1; // OCCLUSION_None
                if (snd[i].IsNone) break;
            }
            HowManySounds = i;
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) { bShutUp = !bShutUp; }

        public virtual void SetRandomLocation(int SoundIndex)
        {
            Pawn hero = Hp3Game.GetHeroController(XLevel)?.Pawn;
            if (hero == null) hero = Level.PlayerHeroActor as Pawn;
            if (hero == null) return;
            if (!(hero.Controller is PlayerController)) return;
            var cam = (hero.Controller as KWHeroController)?.Camera;
            if (cam == null) return;
            var vv = hero.Location - cam.Location;
            vv.Z = 0f;
            var R = vv.Rotation();
            float dist = RandRange(fromCamera.Min, fromCamera.Max);
            float Angle;
            switch (SoundDir[SoundIndex])
            {
                case ESoundDir.SD_Front: Angle = R.Yaw * 3.1415927f / 32768; break;
                case ESoundDir.SD_Back: Angle = -R.Yaw * 3.1415927f / 32768; break;
                case ESoundDir.SD_Right: Angle = (R.Yaw + 16384) * 3.1415927f / 32768; break;
                case ESoundDir.SD_Left: Angle = (R.Yaw - 16384) * 3.1415927f / 32768; break;
                case ESoundDir.SD_Directional:
                    R = direction[SoundIndex].Rotation();
                    Angle = R.Yaw * 3.1415927f / 32768;
                    break;
                default: Angle = RandRange(0f, 6.2832f); break;
            }
            var V = new Vector(cam.Location.X + dist * (float)Math.Cos(Angle), cam.Location.Y + dist * (float)Math.Sin(Angle), cam.Location.Z);
            Speaker[SoundIndex]?.SetLocation(V);
        }

        public override void Global_Tick(float t)
        {
            base.Global_Tick(t);
            if (bShutUp || !bIsActive || HowManySounds == 0) return;
            if (!bOneSoundInARow)
            {
                for (int Index = 0; Index < HowManySounds; Index++)
                {
                    if (fCurrTime[Index] <= 0f)
                    {
                        fCurrTime[Index] = RandRange(RepeatTime[Index].Min, RepeatTime[Index].Max);
                        float vol = RandRange(Volume[Index].Min, Volume[Index].Max);
                        float ptch = RandRange(Pitch[Index].Min, Pitch[Index].Max);
                        SetRandomLocation(Index);
                        Speaker[Index]?.PlaySound(snd[Index], SoundSlot.None, vol, false, fromCamera.Max, ptch);
                    }
                    else fCurrTime[Index] -= t;
                }
            }
            else if (fCurrTime[0] <= 0f)
            {
                int ind = Rand(HowManySounds);
                fCurrTime[0] = RandRange(RepeatTime[ind].Min, RepeatTime[ind].Max);
                float vol = RandRange(Volume[ind].Min, Volume[ind].Max);
                float ptch = RandRange(Pitch[ind].Min, Pitch[ind].Max);
                SetRandomLocation(ind);
                Speaker[ind]?.PlaySound(snd[ind], SoundSlot.None, vol, false, fromCamera.Max, ptch);
            }
            else fCurrTime[0] -= t;
        }

        public override void Activate(Actor Other, Pawn Instigator)
        {
            bIsActive = true;
            for (int i = 0; i < HowManySounds; i++) fCurrTime[i] = RandRange(RepeatTime[i].Min, RepeatTime[i].Max);
        }

        public override void Deactivate(Actor Other, Pawn Instigator) { bIsActive = false; }

        public partial class StateStartup
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            /// <summary>StateStartup (extends NormalTrigger: touch → ProcessTrigger → Activate): Begin: Setup().</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) ((AmbientSoundTrigger)a).Setup();
                return Stop;
            }
        }
    }
}
