using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1.Engine
{
    /// <summary>
    /// Hand port of Engine.GradualMover (work/hp1/src/Engine/GradualMover.uc) (M4.2: Lev2_HogFront and later maps): a
    /// mover that opens one key per trigger, each step with its own time (OpenTimes/CloseTimes) and, between steps, its
    /// own Tag and Event (Tags/Events). States GradualTriggerOpenTimed (opens step by step, closes all after
    /// StayOpenTime at the last key), GradualTriggerPound and GradualTriggerToggle. The doors' path-finding hook
    /// HandleDoor is not ported (AI path finding is not; as Engine.Mover in HP.Sim).
    /// </summary>
    public partial class GradualMover : Mover
    {
        public float[] OpenTimes = new float[6];
        public float[] CloseTimes = new float[6];
        public Name[] Tags = new Name[6];
        public Name[] Events = new Name[6];
        public int LastKeyNum;
        public bool bIsFullyOpen;

        public GradualMover() { }

        /// <summary>Engine.GradualMover.BeginPlay: tag/event of step 0, key 0, not fully open; Mover.BeginPlay.</summary>
        public override void Global_BeginPlay()
        {
            Tag = Tags[0];
            Event = Events[0];
            KeyNum = 0;
            bIsFullyOpen = false;
            base.Global_BeginPlay();
        }

        /// <summary>Engine.GradualMover.DoOpen: to the next key in OpenTimes[KeyNum] (opening sound, default slot).</summary>
        public override void DoOpen()
        {
            bOpening = true;
            bDelaying = false;
            LastKeyNum = KeyNum;
            InterpolateTo((byte)(KeyNum + 1), OpenTimes[Clamp6(KeyNum)]);
            PlaySound(OpeningSound);
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>Engine.GradualMover.DoClose: to the previous key in CloseTimes[KeyNum - 1] (closing sound).</summary>
        public override void DoClose()
        {
            bOpening = false;
            bDelaying = false;
            LastKeyNum = KeyNum;
            InterpolateTo((byte)(KeyNum - 1), CloseTimes[Clamp6(KeyNum - 1)]);
            PlaySound(ClosingSound);
            AmbientSound = MoveAmbientSound;
        }

        /// <summary>Out-of-range static array indices clamp (UnrealScript logs and clamps).</summary>
        static int Clamp6(int i) => i < 0 ? 0 : (i > 5 ? 5 : i);

        /// <summary>
        /// The states GradualTriggerOpenTimed and GradualTriggerToggle override InterpolateEnd with nothing; HP.Sim's
        /// Mover.InterpolateEnd is not state-dispatched, so the override tests the state (as LoopMover).
        /// </summary>
        public override void InterpolateEnd(Actor Other)
        {
            if (IsInState("GradualTriggerOpenTimed") || IsInState("GradualTriggerToggle")) return;
            base.InterpolateEnd(Other);
        }

        /// <summary>state() Engine.GradualMover.GradualTriggerOpenTimed.</summary>
        [State]
        public class GradualTriggerOpenTimed : ActorState
        {
            /// <summary>Engine.GradualMover.GradualTriggerOpenTimed.Trigger: remember the trigger (BeginEvent), open the next step.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (GradualMover)a;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                self.SavedTrigger?.BeginEvent();
                self.GotoState("GradualTriggerOpenTimed", "Open");
            }

            /// <summary>Engine.GradualMover.GradualTriggerOpenTimed.BeginState: not opening.</summary>
            public override void BeginState(Actor a) => ((GradualMover)a).bOpening = false;

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Open: one step; at the last key stay StayOpenTime and close (or stop for good with bTriggerOnceOnly); a step
            /// with the same tag opens on at once; else the next step's tag/event, triggers on, stop. Close: step back to
            /// key 0, then the first tag/event, triggers on.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (GradualMover)a;
                switch (pc)
                {
                    case 0: // Open:
                        self.Disable("Trigger");
                        self.DoOpen();
                        self.FinishInterpolation();
                        return 100;
                    case 100:
                        self.FinishedOpening();
                        if (self.KeyNum == self.NumKeys - 1) { self.Sleep(self.StayOpenTime); return 101; }
                        goto case 102;
                    case 101:
                        self.AmbientSound = ObjRef.None;
                        if (self.bTriggerOnceOnly) self.GotoState(Name.None);
                        else self.GotoState("GradualTriggerOpenTimed", "Close");
                        return Stop;
                    case 102:
                        if (self.Tags[Clamp6(self.KeyNum)] == self.Tags[Clamp6(self.LastKeyNum)]) { self.GotoState("GradualTriggerOpenTimed", "Open"); return Stop; }
                        self.Tag = self.Tags[Clamp6(self.KeyNum)];
                        self.Event = self.Events[Clamp6(self.KeyNum)];
                        self.Enable("Trigger");
                        return Stop;
                    case 1: // Close:
                        self.Disable("Trigger");
                        self.DoClose();
                        self.FinishInterpolation();
                        return 110;
                    case 110:
                        self.FinishedClosing();
                        if (self.KeyNum > 0) { self.GotoState("GradualTriggerOpenTimed", "Close"); return Stop; }
                        self.Tag = self.Tags[0];
                        self.Event = self.Events[0];
                        self.AmbientSound = ObjRef.None;
                        self.Enable("Trigger");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state() Engine.GradualMover.GradualTriggerPound.</summary>
        [State]
        public class GradualTriggerPound : ActorState
        {
            /// <summary>Engine.GradualMover.GradualTriggerPound.Trigger: open.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (GradualMover)a;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                self.GotoState("GradualTriggerPound", "Open");
            }

            /// <summary>Engine.GradualMover.GradualTriggerPound.UnTrigger: close.</summary>
            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (GradualMover)a;
                self.SavedTrigger = null;
                self.Instigator = null;
                self.GotoState("GradualTriggerPound", "Close");
            }

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;

            /// <summary>Open a step (more keys: on in GradualTriggerOpenTimed's Open, as written); Close back to 0, pause, open again while triggered.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (GradualMover)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Trigger");
                        self.DoOpen();
                        self.FinishInterpolation();
                        return 100;
                    case 100:
                        self.FinishedOpening();
                        if (self.KeyNum < self.NumKeys - 1) { self.GotoState("GradualTriggerOpenTimed", "Open"); return Stop; }
                        goto case 1;
                    case 1:
                        self.Disable("Trigger");
                        self.DoClose();
                        self.FinishInterpolation();
                        return 110;
                    case 110:
                        self.FinishedClosing();
                        if (self.KeyNum > 0) { self.GotoState("GradualTriggerOpenTimed", "Close"); return Stop; }
                        self.Sleep(self.StayOpenTime);
                        return 111;
                    case 111:
                        if (self.bTriggerOnceOnly)
                        {
                            self.AmbientSound = ObjRef.None;
                            self.GotoState(Name.None);
                            return Stop;
                        }
                        if (self.SavedTrigger != null) goto case 0;
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state() Engine.GradualMover.GradualTriggerToggle.</summary>
        [State]
        public class GradualTriggerToggle : ActorState
        {
            /// <summary>Engine.GradualMover.GradualTriggerToggle.Trigger: close when fully open, else open.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (GradualMover)a;
                self.SavedTrigger = Other;
                self.Instigator = EventInstigator;
                self.SavedTrigger?.BeginEvent();
                self.GotoState("GradualTriggerToggle", self.bIsFullyOpen ? "Close" : "Open");
            }

            static readonly string[] _labels = { "Open", "Close" };
            public override string[] Labels => _labels;

            /// <summary>Open step by step to the last key (fully open, triggers on); Close step by step to key 0.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (GradualMover)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Trigger");
                        self.DoOpen();
                        self.FinishInterpolation();
                        return 100;
                    case 100:
                        self.FinishedOpening();
                        if (self.KeyNum == self.NumKeys - 1)
                        {
                            self.bIsFullyOpen = true;
                            self.AmbientSound = ObjRef.None;
                            self.Enable("Trigger");
                            return Stop;
                        }
                        self.GotoState("GradualTriggerToggle", "Open");
                        return Stop;
                    case 1:
                        self.Disable("Trigger");
                        self.DoClose();
                        self.FinishInterpolation();
                        return 110;
                    case 110:
                        self.FinishedClosing();
                        if (self.KeyNum > 0) { self.GotoState("GradualTriggerToggle", "Close"); return Stop; }
                        self.bIsFullyOpen = false;
                        self.AmbientSound = ObjRef.None;
                        self.Enable("Trigger");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
