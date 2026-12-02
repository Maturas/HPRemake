using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.TriggerSpwnBsChrOnPPnt (work/hp1/src/HPBase/TriggerSpwnBsChrOnPPnt.uc): spawns one of up to
    /// 8 baseChar classes (Rand) on a PatrolPoint and sends it along the patrol chain (the Lev_Tut1 students).
    /// </summary>
    public partial class TriggerSpwnBsChrOnPPnt
    {
        /// <summary>HPBase.TriggerSpwnBsChrOnPPnt.Trigger: ProcessTrigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPBase.TriggerSpwnBsChrOnPPnt.Touch: Engine.Trigger.Touch, then ProcessTrigger (always).</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            ProcessTrigger();
        }

        /// <summary>
        /// HPBase.TriggerSpwnBsChrOnPPnt.ProcessTrigger: start point by tag or object name; i = Rand(count of set
        /// classes); spawn at the point facing the next one; bFollowPatrolPoints from this point, optional GroundSpeed;
        /// GotoState('patrol').
        /// </summary>
        public virtual void ProcessTrigger()
        {
            PatrolPoint sp = null;
            if (!StartPatrolPoint_Tag.IsNone)
            {
                foreach (var p in AllActors<PatrolPoint>(StartPatrolPoint_Tag)) { sp = p; break; }
            }
            else
            {
                foreach (var p in AllActors<PatrolPoint>()) if (p.ObjectName == StartPatrolPoint_ObjectName) { sp = p; break; }
            }
            if (sp == null) return; // "Couldn't find Source patrol point"
            int n;
            for (n = 0; n < NUM_BASE_CHARS; n++) if (BaseCharToSpawn[n] == null) break;
            if (n == 0) return; // "BaseCharToSpawn not set to a baseChar"
            int i = Rand(n);
            Vector next = sp.NextPatrolPoint != null ? sp.NextPatrolPoint.Location : Vector.Zero; // Accessed None → zero
            var a = (baseChar)Spawn(BaseCharToSpawn[i], null, default, sp.Location, ToRotator(next - sp.Location));
            if (a == null) return; // "couldn't spawn the baseChar"
            a.bFollowPatrolPoints = true;
            a.firstPatrolPointObjectName = sp.ObjectName;
            if (BaseCharGroundSpeed[i] != 0f) a.GroundSpeed = BaseCharGroundSpeed[i];
            a.GotoState("patrol");
        }
    }

    /// <summary>
    /// Hand port of HPBase.ReroutePatrolPointTrigger (work/hp1/src/HPBase/ReroutePatrolPointTrigger.uc): relinks a
    /// PatrolPoint's next point.
    /// </summary>
    public partial class ReroutePatrolPointTrigger
    {
        /// <summary>HPBase.ReroutePatrolPointTrigger.Trigger: ProcessTrigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPBase.ReroutePatrolPointTrigger.Touch: ProcessTrigger (Trigger.Touch is not called).</summary>
        public override void Global_Touch(Actor Other) => ProcessTrigger();

        /// <summary>HPBase.ReroutePatrolPointTrigger.ProcessTrigger: source.NextPatrolPoint = dest (by tag or object name).</summary>
        public virtual void ProcessTrigger()
        {
            PatrolPoint sp = Find(SourcePatrolPoint_Tag, SourcePatrolPoint_ObjectName);
            PatrolPoint dp = Find(DestPatrolPoint_Tag, DestPatrolPoint_ObjectName);
            if (sp == null || dp == null) return;
            sp.NextPatrolPoint = dp;
        }

        PatrolPoint Find(Name tag, Name objectName)
        {
            if (!tag.IsNone)
            {
                foreach (var p in AllActors<PatrolPoint>(tag)) return p;
                return null;
            }
            foreach (var p in AllActors<PatrolPoint>()) if (p.ObjectName == objectName) return p;
            return null;
        }
    }

    /// <summary>
    /// Hand port of HPBase.Conversation (work/hp1/src/HPBase/Conversation.uc): up to 10 timed subtitle lines with
    /// optional sounds, started by touch (Harry) or trigger. Not placed in Lev_Tut1.
    /// </summary>
    public partial class Conversation
    {
        /// <summary>HPBase.Conversation.PostBeginPlay: idle at line 0.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            bPlaying = false;
            fNextLineTime = 0f;
            nCurLine = 0;
        }

        /// <summary>
        /// HPBase.Conversation.Tick: when the line time runs out show the next line (and its sound) for its duration;
        /// an empty message after it ends the conversation.
        /// </summary>
        public override void Global_Tick(float fDeltaTime)
        {
            base.Global_Tick(fDeltaTime);
            if (!bPlaying) return;
            fNextLineTime -= fDeltaTime;
            if (fNextLineTime <= 0.0f)
            {
                PlayerHarry.ReceiveIconMessage(ObjRef.None, Lines[nCurLine].Message, Lines[nCurLine].duration);
                if (!Lines[nCurLine].Sound.IsNone) PlaySound(Lines[nCurLine].Sound, Hp1Slot.Interact, 3.2f, false, 2000.0f, 1.0f);
                fNextLineTime = Lines[nCurLine].duration;
                nCurLine++;
                if (nCurLine >= Lines.Length || string.IsNullOrEmpty(Lines[nCurLine].Message))
                {
                    bPlaying = false;
                    nCurLine = 0;
                }
            }
        }

        /// <summary>HPBase.Conversation.Touch: Harry starts it (once with playOnce).</summary>
        public override void Global_Touch(Actor Other)
        {
            if (!bPlaying && bCanPlay && Other is baseHarry) Start();
        }

        /// <summary>HPBase.Conversation.Trigger: starts it (once with playOnce).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (!bPlaying && bCanPlay) Start();
        }

        void Start()
        {
            if (playOnce) bCanPlay = false;
            bPlaying = true;
            fNextLineTime = 0f;
            nCurLine = 0;
        }
    }
}
