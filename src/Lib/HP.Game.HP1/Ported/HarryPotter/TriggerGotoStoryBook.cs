using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.TriggerGotoStoryBook (work/hp1/src/HarryPotter/TriggerGotoStoryBook.uc): triggered or
    /// touched, the front end shows storybook page StoryBookIdx (HPMenu.FEBook.DoStoryBookInterlude; 16 = the end-game
    /// book) and, when it is closed, the viewport player triggers TriggerToSendWhenDone (FEStoryBookPage).
    /// The book itself is front end (chunk 4.6): the simulation emits "StoryBook:&lt;idx&gt;:&lt;event&gt;" and the host calls
    /// <see cref="Hp1LevelFlow.StoryBookDone"/> when the page closes.
    /// </summary>
    public partial class TriggerGotoStoryBook
    {
        /// <summary>HarryPotter.TriggerGotoStoryBook.Trigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HarryPotter.TriggerGotoStoryBook.Touch: Engine.Trigger's Touch, then the interlude.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            ProcessTrigger();
        }

        /// <summary>
        /// HarryPotter.TriggerGotoStoryBook.ProcessTrigger: with a baseHarry in the level, hpconsole(p.player.console)
        /// .menuBook.DoStoryBookInterlude(StoryBookIdx, TriggerToSendWhenDone).
        /// Not the original (temporary until chunk 4.6, Hp1LevelFlow.SkipStoryBooks): the page is skipped and the
        /// done-event is triggered at once.
        /// </summary>
        public virtual void ProcessTrigger()
        {
            baseHarry p = null;
            foreach (var h in AllActors<baseHarry>()) { p = h; break; }
            if (p == null) return;
            XLevel.Emit(new SimEvent(SimEventKind.Custom, p, Hp1LevelFlow.StoryBookEvent + ":" + StoryBookIdx + ":" + TriggerToSendWhenDone.Text, 0f));
            var flow = Hp1LevelFlow.Of(XLevel);
            if (flow == null || flow.SkipStoryBooks) Hp1LevelFlow.StoryBookDone(XLevel, TriggerToSendWhenDone);
        }
    }
}
