using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.3 step 4: hand port of kwGame.Dispatcher (work/hp3/src/kwGame/Dispatcher.uc), the KW-UE2 dispatcher (a Trigger
    /// with 32 out events): Activate (from ProcessTrigger) remembers the instigator and enters Dispatch, whose state code
    /// sleeps OutDelays[i] and triggers OutEvents[i] (TriggerEvent: every actor tagged so, Trigger(self, Instigator)),
    /// then leaves the state. Trigger is ignored while dispatching.
    /// </summary>
    public partial class Dispatcher
    {
        public override void Activate(Actor Other, Pawn EventInstigator)
        {
            Instigator = EventInstigator;
            GotoState("Dispatch");
        }

        public partial class Dispatch
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (Dispatcher)a;
                switch (pc)
                {
                    case 0:   // Begin: for (outEventIndex = 0; outEventIndex < 32; outEventIndex++)
                        self.outEventIndex = 0;
                        goto case 100;
                    case 100:
                        while (self.outEventIndex < 32 && self.OutEvents[self.outEventIndex].IsNone) self.outEventIndex++;
                        if (self.outEventIndex >= 32) { self.GotoState(Name.None); return Stop; }
                        self.Sleep(self.OutDelays[self.outEventIndex]);
                        return 101;
                    case 101:
                        foreach (var t in self.AllActors<Actor>(self.OutEvents[self.outEventIndex])) t.Trigger(self, self.Instigator);
                        self.outEventIndex++;
                        return 100;
                }
                return Stop;
            }
        }
    }
}
