using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.TriggerChangeActorMesh (work/hp1/src/HPBase/TriggerChangeActorMesh.uc) (M4.2: Norbert's egg in
    /// Hagrid's hut): triggered or touched, the first actor tagged Event gets NewMesh / NewSkelAnim; the trigger itself
    /// (not that actor — as written) loops AnimToPlay when a mesh was given.
    /// </summary>
    public partial class TriggerChangeActorMesh
    {
        /// <summary>HPBase.TriggerChangeActorMesh.Trigger: ProcessTrigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPBase.TriggerChangeActorMesh.Touch: Engine.Trigger's touch, then ProcessTrigger.</summary>
        public override void Global_Touch(Actor other)
        {
            base.Global_Touch(other);
            ProcessTrigger();
        }

        /// <summary>HPBase.TriggerChangeActorMesh.ProcessTrigger: the first actor tagged Event takes the new mesh/anim.</summary>
        public virtual void ProcessTrigger()
        {
            Actor a = null;
            foreach (var x in AllActors<Actor>(Event)) { a = x; break; }
            if (a == null) return;
            if (!NewMesh.IsNone) a.Mesh = NewMesh;
            // a.SkelAnim = NewSkelAnim: HP.Sim takes a skeletal mesh's animation from the mesh (no SkelAnim field); the
            // presentation reads NewSkelAnim from this trigger when it swaps the mesh (**uncertain** for meshes whose
            // default animation differs).
            if (!NewMesh.IsNone && !AnimToPlay.IsNone) LoopAnim(AnimToPlay);
        }
    }

    /// <summary>
    /// Hand port of HPBase.TriggeredViewFlash (work/hp1/src/HPBase/TriggeredViewFlash.uc): triggered, the first
    /// PlayerPawn's view flashes (ClientFlash(1, (980, 808, 300))). Not the original (co-op): every player Harry's view.
    /// </summary>
    public partial class TriggeredViewFlash
    {
        /// <summary>HPBase.TriggeredViewFlash.FIndPlayer: the first PlayerPawn.</summary>
        public virtual void FIndPlayer()
        {
            Player = null;
            foreach (var p in AllActors<PlayerPawn>()) { Player = p; break; }
        }

        /// <summary>HPBase.TriggeredViewFlash.Trigger: find the player once; flash its view.</summary>
        public override void Global_Trigger(Actor Other, Pawn Instigator)
        {
            if (Player == null) FIndPlayer();
            if (Player != null) Player.ClientFlash(1f, new Vector(980f, 808f, 300f));
            // Not the original (co-op): the other players' views flash too.
            foreach (var h in CoopTargets.PlayerHarrys(this))
                if (h != Player) h.ClientFlash(1f, new Vector(980f, 808f, 300f));
        }
    }

    /// <summary>
    /// Hand port of HPBase.TriggerSetBaseCharOnPatrolPath (work/hp1/src/HPBase/TriggerSetBaseCharOnPatrolPath.uc):
    /// triggered or touched (touch also fires Engine.Trigger's event with bAlsoTriggerBaseChar), every baseChar tagged
    /// Event is put on the patrol chain starting at the PatrolPoint named DestPatrolPoint_ObjectName (Inc_A CutScene6
    /// sends the doxies off).
    /// </summary>
    public partial class TriggerSetBaseCharOnPatrolPath
    {
        /// <summary>HPBase.TriggerSetBaseCharOnPatrolPath.Trigger: ProcessTrigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPBase.TriggerSetBaseCharOnPatrolPath.Touch: (bAlsoTriggerBaseChar: Engine.Trigger's touch) ProcessTrigger.</summary>
        public override void Global_Touch(Actor other)
        {
            if (bAlsoTriggerBaseChar) base.Global_Touch(other);
            ProcessTrigger();
        }

        /// <summary>
        /// HPBase.TriggerSetBaseCharOnPatrolPath.ProcessTrigger: when the patrol point exists, each baseChar tagged Event
        /// follows patrol points from it (bGoBackToLastNavPoint off, its nav points cleared) and patrols.
        /// </summary>
        public virtual void ProcessTrigger()
        {
            PatrolPoint dp = null;
            foreach (var p in AllActors<PatrolPoint>()) if (p.ObjectName == DestPatrolPoint_ObjectName) { dp = p; break; }
            if (dp == null) return;
            foreach (var a in AllActors<baseChar>(Event))
            {
                a.firstPatrolPointObjectName = DestPatrolPoint_ObjectName;
                a.bFollowPatrolPoints = true;
                a.bGoBackToLastNavPoint = false;
                a.navP = null;
                a.tempNavP = null;
                a.LastNavP = null;
                a.GotoState("patrol");
            }
        }
    }
}

namespace HP.Game.HP1.HPMenu
{
    /// <summary>
    /// Hand port of HPMenu.TriggerReportCard (work/hp1/src/HPMenu/TriggerReportCard.uc) (M4.2, Lev2_Inc_B): the report
    /// card popup is disabled in the original; triggered or touched (after Engine.Trigger's touch) it only sends
    /// TriggerToSendWhenDone from the first baseHarry. (Kept out of Ported/HPMenu/, which the frontend agent owns.)
    /// </summary>
    public partial class TriggerReportCard
    {
        /// <summary>HPMenu.TriggerReportCard.Trigger: ProcessTrigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPMenu.TriggerReportCard.Touch: Engine.Trigger's touch, then ProcessTrigger.</summary>
        public override void Global_Touch(Actor other)
        {
            base.Global_Touch(other);
            ProcessTrigger();
        }

        /// <summary>HPMenu.TriggerReportCard.ProcessTrigger: the first baseHarry sends TriggerToSendWhenDone (no instigator).</summary>
        public virtual void ProcessTrigger()
        {
            HPBase.baseHarry p = null;
            foreach (var h in AllActors<HPBase.baseHarry>()) { p = h; break; }
            if (p != null) p.TriggerEvent(TriggerToSendWhenDone, null, null);
        }
    }
}

namespace HP.Game.HP1.Engine
{
    /// <summary>
    /// Hand port of Engine.ParticleTrigger (work/hp1/src/Engine/ParticleTrigger.uc), a Dispatcher whose OutEvents switch
    /// particle systems: each ParticleFX tagged with an out event toggles its emission (or, with bParticleInstant, its
    /// visibility) after the event's delay.
    /// </summary>
    public partial class ParticleTrigger : Dispatcher
    {
        /// <summary>Engine.ParticleTrigger var(Dispatcher) bParticleInstant.</summary>
        public bool bParticleInstant;

        public ParticleTrigger() { }

        /// <summary>Engine.ParticleTrigger.Dispatch.Activate: toggle each ParticleFX tagged Event.</summary>
        public void Activate(Name Event)
        {
            foreach (var P in AllActors<ParticleFX>(Event))
            {
                if (bParticleInstant) P.bHidden = !P.bHidden;
                else P.EnableEmission(!P.bEmit);
            }
        }

        /// <summary>state Engine.ParticleTrigger.Dispatch: triggers off; per set out event its delay, then Activate; triggers on.</summary>
        [State]
        public new class Dispatch : ActorState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (ParticleTrigger)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Trigger");
                        self.i = 0;
                        goto case 100;
                    case 100:
                        while (self.i < self.OutEvents.Length && self.OutEvents[self.i].IsNone) self.i++;
                        if (self.i >= self.OutEvents.Length) { self.Enable("Trigger"); return Stop; }
                        self.Sleep(self.OutDelays[self.i]);
                        return 101;
                    case 101:
                        self.Activate(self.OutEvents[self.i]);
                        self.i++;
                        return 100;
                }
                return Stop;
            }
        }
    }
}
