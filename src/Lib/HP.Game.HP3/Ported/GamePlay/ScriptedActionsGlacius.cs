using System;
using HP.Sim;
using HP.Sim.Engine;

// hp3content10 (H3.19): the scripted actions HP3_Ch3Glacius's sequences use beyond H3.5's set — GamePlay.ACTION_IfCondition
// (work/hp3/src/GamePlay/ACTION_IfCondition.uc), ACTION_PlayAmbientSound, ACTION_SetHidden. Unported, IfCondition never
// advanced the action number and the controller's action loop spun for ever (the fountain's RmC_StreamOn_Script).
namespace HP.Game.HP3.GamePlay
{
    public partial class ACTION_IfCondition
    {
        /// <summary>IfCondition.ProceedToNextAction: the TriggeredCondition tagged TriggeredConditionTag (found once); on to
        /// the next action; a disabled condition skips to the end of the section.</summary>
        public override void ProceedToNextAction(ScriptedController C)
        {
            if (t == null && !TriggeredConditionTag.IsNone)
                foreach (var tc in C.AllActors<TriggeredCondition>(TriggeredConditionTag)) { t = tc; break; }
            C.ActionNum += 1;
            if (t == null || !t.bEnabled) ProceedToSectionEnd(C);   // None.bEnabled reads false
        }

        public override bool StartsSection() => true;
        public override string GetActionString() => ActionString + " " + t?.ObjectName + " " + TriggeredConditionTag;
    }

    public partial class ACTION_PlayAmbientSound
    {
        /// <summary>PlayAmbientSound.InitActionFor: the sequence's ambient sound, volume, pitch and radius.</summary>
        public override bool InitActionFor(ScriptedController C)
        {
            if (!AmbientSound.IsNone && C.SequenceScript != null)
            {
                C.SequenceScript.AmbientSound = AmbientSound;
                C.SequenceScript.SoundVolume = SoundVolume;
                C.SequenceScript.SoundPitch = SoundPitch;
                C.SequenceScript.SoundRadius = (byte)Math.Clamp(UScript.Int(SoundRadius), 0, 255);   // a byte in Engine.Actor (UE2)
            }
            return false;
        }

        public override string GetActionString() => ActionString + " " + AmbientSound.Path;
    }

    public partial class ACTION_SetHidden
    {
        /// <summary>SetHidden.InitActionFor: every actor tagged HideActorTag (else the instigator) hidden or shown.</summary>
        public override bool InitActionFor(ScriptedController C)
        {
            if (!HideActorTag.IsNone)
            {
                foreach (var A in C.AllActors<Actor>(HideActorTag)) A.bHidden = bHidden;
            }
            else if (C.GetInstigator() is Actor I) I.bHidden = bHidden;
            return false;
        }
    }
}
