using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1.HPBase
{
    /// <summary>Hand port of HPBase.baseScript (work/hp1/src/HPBase/baseScript.uc): base of the cut-scene scripts.</summary>
    public partial class baseScript
    {
        /// <summary>
        /// HPBase.baseScript.PreBeginPlay: playerHarry = the first player baseHarry (bIsPlayer and not self). A foreach
        /// that runs out leaves its variable None (UE1 iterators clear *OutActor before each step).
        /// </summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            PlayerHarry = StoryEngine.FirstPlayerHarry(this);
        }

        /// <summary>HPBase.baseScript.CutSkip: empty.</summary>
        public virtual void CutSkip() { }

        /// <summary>HPBase.baseScript.CutCue: empty.</summary>
        public virtual void CutCue(string cue) { }

        /// <summary>HPBase.baseScript.BroadcastTrigger: Trigger(self, None) on every actor tagged name(Event).</summary>
        public virtual void BroadcastTrigger(string Event)
        {
            Name eventName = UStr.ToName(Event);
            if (!eventName.IsNone)
                foreach (var A in AllActors<Actor>(eventName)) A.Trigger(this, null);
        }
    }
}
