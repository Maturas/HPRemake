using HP.Sim;

namespace HP.Game.HP1.Hub2
{
    /// <summary>
    /// Hand port of Hub2.QuidditchCrowd (work/hp1/src/Hub2/QuidditchCrowd.uc) (M4.10): a stand of spectators; Cheer()
    /// plays one of the four hurrahs and passes the cheer down its team chain (NextCrowd, linked by the referee).
    /// </summary>
    public partial class QuidditchCrowd
    {
        /// <summary>Hub2.QuidditchCrowd.PreBeginPlay: the four cheer sounds.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            CheerSounds[0] = "HPSounds.Quidditch_sfx.Q_Hurrah1";
            CheerSounds[1] = "HPSounds.Quidditch_sfx.Q_Hurrah2";
            CheerSounds[2] = "HPSounds.Quidditch_sfx.Q_Hurrah3";
            CheerSounds[3] = "HPSounds.Quidditch_sfx.Q_Hurrah4";
        }

        /// <summary>
        /// Hub2.QuidditchCrowd.Cheer: a random hurrah (SLOT_Misc, volume CheerVolume/255, radius 25·(CheerRadius+1),
        /// pitch CheerPitch/64), then the next crowd of the chain.
        /// </summary>
        public virtual void Cheer()
        {
            PlaySound(CheerSounds[Rand(4)], Hp1Slot.Misc, CheerVolume / 255f, false, 25f * (CheerRadius + 1), CheerPitch / 64f);
            NextCrowd?.Cheer();
        }
    }
}
