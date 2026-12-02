using HP.Sim;
using HP.Sim.Engine;

// FB1126 T20 (hp3next, "the Lumos wall SFX plays before Lumos is cast"): kwGame.AmbientSoundActor
// (work/hp3/src/kwGame/AmbientSoundActor.uc) was unported, so its state code never silenced it: the Lumos wall's glow loop
// (AmbientSoundActor0, tag LW1, Lumos_glow_loop) played from the level start. Begin: SoundVolume = AmbientSoundVolume
// with bPlayAlways or bPlayFromStart, else 0; Trigger toggles it (not with bPlayAlways).
namespace HP.Game.HP3.kwGame
{
    public partial class AmbientSoundActor
    {
        public partial class AmbientSoundActor_State
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var s = (AmbientSoundActor)a;
                if (s.bPlayAlways) return;
                s.SoundVolume = s.SoundVolume == 0 ? s.AmbientSoundVolume : (byte)0;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var s = (AmbientSoundActor)a;
                s.SoundVolume = s.bPlayAlways || s.bPlayFromStart ? s.AmbientSoundVolume : (byte)0;
                return Stop;
            }
        }
    }
}
