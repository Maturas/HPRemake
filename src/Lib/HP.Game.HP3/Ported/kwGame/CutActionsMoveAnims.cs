using System;
using System.Collections.Generic;
using HP.Sim;
using static HP.Sim.UStr;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.CHK2: KWAction_SetWalkAnims / KWAction_SetRunAnims (work/hp3/src/kwGame/KWAction_SetWalkAnims.uc,
    /// KWAction_SetRunAnims.uc) — a cut-scene thread swaps its pawn's walk/run animations (8180BuckExecuted: the dog drags
    /// Ron, "SetWalkAnims Drag" then WalkTo; unported, Ron was moved in the frozen last frame of 'Drag'). The overrides
    /// are reset when the thread leaves state Scripting unless "persistent=true" (KWCutController Scripting.EndState).
    /// </summary>
    static class CutMoveAnims
    {
        /// <summary>The shared SerializeFrom of both actions: tokens 1..5 (each to the end of the line, as the original
        /// passes bToEndOfLine), forward=/backward=/left=/right=/persistent=, else positional slots 0..3.</summary>
        internal static void Serialize(string args, Name[] slots, ref bool bPersistent, ref Name tempName)
        {
            for (int i = 1; i < 6; i++)
            {
                string s = KWHelper.ParseDelimitedString(args, " ", i, true);
                tempName = ToName(s);   // SetPropertyText("tempName", sString)
                if (EqI(Left(s, 8), "forward=")) { tempName = ToName(Mid(s, 8)); slots[0] = tempName; }
                else if (EqI(Left(s, 9), "backward=")) { tempName = ToName(Mid(s, 9)); slots[1] = tempName; }
                else if (EqI(Left(s, 5), "left=")) { tempName = ToName(Mid(s, 5)); slots[2] = tempName; }
                else if (EqI(Left(s, 6), "right=")) { tempName = ToName(Mid(s, 6)); slots[3] = tempName; }
                else if (EqI(Left(s, 11), "persistent=")) bPersistent = KWScriptedAction.ParseBool(Mid(s, 11));
                else if (i < 5) slots[i - 1] = tempName;
            }
        }

        static readonly Dictionary<Type, Name[]> _walkDefaults = new Dictionary<Type, Name[]>();

        /// <summary>KWPawn.Default.WalkAnims of the pawn's class (the generated constructor carries the defaults).</summary>
        internal static Name[] DefaultWalkAnims(KWPawn p)
        {
            lock (_walkDefaults)
            {
                if (_walkDefaults.TryGetValue(p.GetType(), out var d)) return d;
                var fresh = (KWPawn)Activator.CreateInstance(p.GetType());
                d = (Name[])fresh.WalkAnims.Clone();
                _walkDefaults[p.GetType()] = d;
                return d;
            }
        }
    }

    public partial class KWAction_SetWalkAnims
    {
        /// <summary>Each new walk animation the mesh has replaces the pawn's (else a log line); reset at the end of the
        /// script unless persistent; ChangeAnimation picks them up now.</summary>
        public override bool InitActionFor(KWCutController C)
        {
            if (!(C.Pawn is KWPawn kp)) return false;
            for (int i = 0; i < 4; i++)
            {
                if (kp.HasAnim(NewWalkAnims[i])) kp.WalkAnims[i] = NewWalkAnims[i];
                else CLog("ERROR: ****** " + GetType().Name + " -> " + kp.ObjectName + " doesn't have Anim:" + NewWalkAnims[i]);
            }
            C.bResetWalkAnims = !bPersistent;
            kp.ChangeAnimation();
            return false;
        }

        public override void SerializeFrom(string arg) => CutMoveAnims.Serialize(arg, NewWalkAnims, ref bPersistent, ref TempName);

        public override string GetActionString() =>
            ActionString + " RunAnims: Forward=" + NewWalkAnims[0] + " Backward=" + NewWalkAnims[1] + " Left=" + NewWalkAnims[2] +
            " Right= " + NewWalkAnims[3] + " persistent=" + (bPersistent ? "True" : "False");
    }

    public partial class KWAction_SetRunAnims
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (!(C.Pawn is KWPawn kp)) return false;
            for (int i = 0; i < 4; i++)
            {
                if (kp.HasAnim(NewRunAnims[i])) kp.RunAnims[i] = NewRunAnims[i];
                else CLog("ERROR: ****** " + GetType().Name + " -> " + kp.ObjectName + " doesn't have Anim:" + NewRunAnims[i]);
            }
            C.bResetRunAnims = !bPersistent;
            kp.ChangeAnimation();
            return false;
        }

        public override void SerializeFrom(string arg) => CutMoveAnims.Serialize(arg, NewRunAnims, ref bPersistent, ref TempName);

        public override string GetActionString() =>
            ActionString + " RunAnims: Forward=" + NewRunAnims[0] + " Backward=" + NewRunAnims[1] + " Left=" + NewRunAnims[2] +
            " Right= " + NewRunAnims[3] + " persistent=" + (bPersistent ? "True" : "False");
    }
}
