using System.Linq;
using HP.Sim;
using HP.Sim.Engine;

// H3.5 (hp3dev6): logic actors the challenge levels wire their rooms with — GamePlay.Counter (work/hp3/src/GamePlay/
// Counter.uc) and kwGame.RoundRobin (kwGame/RoundRobin.uc). Not ported (labelled): the persistent store (Save/Restore
// PersistentData: no-ops), Counter's on-screen messages (CM: debug text).
namespace HP.Game.HP3.GamePlay
{
    public partial class Counter
    {
        /// <summary>GamePlay.Counter.BeginPlay: OriginalNum = NumToCount.</summary>
        public override void Global_BeginPlay() { OriginalNum = NumToCount; }
        public virtual void SavePersistentData() { }
        public virtual void RestorePersistentData() { }
        /// <summary>GamePlay.Counter.Reset.</summary>
        public virtual void Reset() { NumToCount = OriginalNum; }

        /// <summary>GamePlay.Counter.Trigger: count down; at zero the event (messages not shown).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (NumToCount > 0 && --NumToCount == 0) TriggerEvent(Event, Other, EventInstigator);
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public partial class MessageTrigger
    {
        System.Collections.Generic.IEnumerable<Actor> Recipients(Actor other)
        {
            if (bDoItToTouchingActor)
            {
                if (other != null && !other.bDeleteMe) yield return other;
                yield break;
            }
            foreach (var actor in XLevel.Actors.ToArray())
            {
                if (actor == null || actor.bStatic || actor.bDeleteMe) continue;
                if ((!Event.IsNone && actor.Tag == Event) ||
                    (!string.IsNullOrEmpty(DestActorLabel) && string.Equals(DestActorLabel, actor.Label, System.StringComparison.OrdinalIgnoreCase)))
                    yield return actor;
            }
        }

        public override void Activate(Actor other, Pawn instigator)
        {
            if (bAlsoDoNormalTrigger) base.Activate(other, instigator);
            if (nOnEvent.IsNone && string.IsNullOrEmpty(CutExitCommand)) return;
            foreach (var recipient in Recipients(other)) DoMessageTriggerAction(recipient);
        }

        public override void Deactivate(Actor other, Pawn instigator)
        {
            if (bAlsoDoNormalTrigger) base.Deactivate(other, instigator);
            if (nUntouchOnEvent.IsNone) return;
            foreach (var recipient in Recipients(other))
                if (recipient is KWPawn pawn) pawn.OnEvent(nUntouchOnEvent);
        }

        public virtual void DoMessageTriggerAction(Actor actor)
        {
            if (actor is not KWPawn pawn) return;
            if (!nOnEvent.IsNone) pawn.OnEvent(nOnEvent);
            if (!string.IsNullOrEmpty(CutExitCommand) && !pawn.bDeleteMe)
            {
                string error = "";
                if (!pawn.OnCutExitCommand(CutExitCommand, ref error)) CutLog.Add(XLevel, $"{ObjectName}: {error}");
            }
        }
    }

    public partial class RoundRobin
    {
        public virtual void SavePersistentData() { }
        public virtual void RestorePersistentData() { }

        /// <summary>kwGame.RoundRobin.Activate: trigger the actors tagged OutEvents[index]; advance; at the end loop or
        /// go inactive.</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (OutEvents[outEventIndex].IsNone) return;
            var tag = OutEvents[outEventIndex];
            foreach (var A in XLevel.Actors.ToArray())
                if (A != null && !A.bDeleteMe && A.Tag == tag) A.Trigger(this, Instigator);
            if (++outEventIndex >= 16 || OutEvents[outEventIndex].IsNone)
            {
                if (bLoop) outEventIndex = 0;
                else bInitiallyActive = false;
            }
        }
    }
    public partial class KWBlockingVolume
    {
        public override void Global_Trigger(Actor other, Pawn instigator)
        {
            if (!bTriggerToggles) return;
            if (bToggleBlockingCamera) bBlocksCamera = !bBlocksCamera;
            SetCollision(!bToggleCollideActors || !bCollideActors,
                bToggleBlockingActors ^ bBlockActors, bToggleBlockingPlayers ^ bBlockPlayers);
        }
    }
}
