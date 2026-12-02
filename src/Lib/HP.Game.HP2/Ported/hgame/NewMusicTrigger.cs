using HP.Sim.Engine;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.NewMusicTrigger (hp2unity agent, 2026-11-13: the level music of the Unity HP2 path; minimal,
    /// for the HP2 port's owner to review). Activated (Engine.Trigger) → ProcessTrigger: FadeOutAllSongs clears every
    /// NewMusicTrigger's Triggered and stops all streamed music; otherwise the first activation streams Song
    /// (Actor.PlayMusic → SimEventKind.StreamMusic).
    /// </summary>
    public partial class NewMusicTrigger
    {
        /// <summary>hgame.NewMusicTrigger.PostBeginPlay: the first harry.</summary>
        public override void Global_PostBeginPlay()
        {
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; break; }
        }

        /// <summary>hgame.NewMusicTrigger.Activate.</summary>
        public override void Activate(Actor Other, Pawn Instigator) => ProcessTrigger();

        /// <summary>hgame.NewMusicTrigger.ProcessTrigger.</summary>
        public virtual void ProcessTrigger()
        {
            if (FadeOutAllSongs)
            {
                foreach (var nmt in AllActors<NewMusicTrigger>()) nmt.Triggered = false;
                StopAllMusic(FadeOutTime);
            }
            else if (!Triggered)
            {
                Triggered = true;
                SongHandle = PlayMusic(Song, FadeInTime);
            }
        }
    }
}
