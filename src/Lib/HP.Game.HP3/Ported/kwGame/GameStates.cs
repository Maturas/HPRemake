// H3.5 (hp3dev5): the two script overrides of Engine.Actor.FilterForCurrentGameState (HP.Sim KwUe2Engine.cs: the HP3
// game-state filter that World.BeginPlay runs for every actor before BeginPlay).
namespace HP.Game.HP3.kwGame
{
    public partial class GenericMobileSpawner
    {
        /// <summary>kwGame.GenericMobileSpawner.FilterForCurrentGameState: Super; out of the state → SpawnMode_DoNotSpawn.</summary>
        public override void FilterForCurrentGameState()
        {
            base.FilterForCurrentGameState();
            if (!bInCurrentGameState) SpawnMode = eSpawnMode.SpawnMode_DoNotSpawn;
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class Peeves
    {
        /// <summary>HGame.Peeves.FilterForCurrentGameState: Super; out of the state or already defeated → hidden.</summary>
        public override void FilterForCurrentGameState()
        {
            base.FilterForCurrentGameState();
            if (!bInCurrentGameState || bHasBeenDefeated) HideAndDisableActor();
        }

        /// <summary>HGame.Peeves.HideAndDisableActor: hidden; his spell triggers are no projectile targets (Accessed None
        /// in the original when they are not spawned yet — skipped here).</summary>
        public virtual void HideAndDisableActor()
        {
            bHidden = true;
            if (aCompanionSpellTrigger != null) aCompanionSpellTrigger.bProjTarget = false;
            if (aSpellTrigger != null) aSpellTrigger.bProjTarget = false;
        }
    }
}
