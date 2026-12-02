using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.TriggerChangeLevel (work/hp1/src/HPBase/TriggerChangeLevel.uc): triggered or touched, it asks the
    /// console of the first baseHarry to change to NewMapName with items (Hp1LevelFlow.ChangeLevel = HPConsole.ChangeLevel
    /// → Level.ServerTravel; the broom-level skip applies there).
    /// </summary>
    public partial class TriggerChangeLevel
    {
        /// <summary>HPBase.TriggerChangeLevel.Trigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPBase.TriggerChangeLevel.Touch: Engine.Trigger's Touch, then the level change (for any toucher).</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            ProcessTrigger();
        }

        /// <summary>
        /// HPBase.TriggerChangeLevel.ProcessTrigger: the first baseHarry in the actor list; none → logged, nothing.
        /// <c>baseConsole(a.player.console).ChangeLevel(NewMapName, true)</c>.
        /// </summary>
        public virtual void ProcessTrigger()
        {
            baseHarry a = null;
            foreach (var h in AllActors<baseHarry>()) { a = h; break; }
            if (a == null) return;   // "TriggerChangeLevel: Couldn't find baseHarry, and that ain't right!"
            Hp1LevelFlow.ChangeLevel(a, NewMapName, true);
        }
    }
}
