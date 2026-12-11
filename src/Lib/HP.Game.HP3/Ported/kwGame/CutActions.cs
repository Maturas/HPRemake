using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using MoveType = HP.Game.HP3.Core.Object.enumMoveType;

namespace HP.Game.HP3.kwGame
{
    // Hand ports of the cut-scene actions (work/hp3/src/kwGame/KWACTION_*.uc, KWAction_*.uc, HGame/HPAction_*.uc) used by
    // HP3's cut-scene files. Each line of a [Sequence_N] becomes one action object (SerializeFrom parses its arguments);
    // KWCutControllerII.Scripting runs them (Init → InitActionFor; latent actions finish through OnTimer/OnCue/OnTick/
    // OnAnimEnd or the controller's move/turn). CLog lines go to CutLog.

    public partial class KWScriptedAction
    {
        /// <summary>KWScriptedAction.Init: InitActionFor, then finished (instant actions).</summary>
        public virtual void Init(KWCutController C)
        {
            MyController = C;
            InitActionFor(C);
            bFinished = true;
        }

        public virtual void ForceFinish(KWCutController C) { }
        public virtual void OnTick(float DeltaTime) { }
        public virtual void OnTimer() { }
        public virtual void OnTrigger(Actor Other) { }
        public virtual void OnCue(string cue) { }
        public virtual void OnAnimEnd(int Channel) { }
        public virtual void PostFinish() { }
        public virtual bool MoveToGoal() => false;
        public virtual bool TurnToGoal() => false;
        public virtual Actor GetMoveTargetFor(KWCutController C) => null;
        public virtual void ActionFinished(KWCutController C) { }
        public virtual void CLog(string Str) { if (MyController != null) CutLog.Add(MyController.XLevel, "[" + GetActionString() + "]:" + Str); }
        public virtual bool InitActionFor(KWCutController C) => false;
        public virtual bool EndsSection() => false;
        public virtual bool StartsSection() => false;

        /// <summary>KWScriptedAction.ProceedToNextAction: ActionNum + 1.</summary>
        public virtual void ProceedToNextAction(KWCutController C) { C.ActionNum += 1; }

        /// <summary>KWScriptedAction.ProceedToSectionEnd: skip to the matching section end (nesting counted).</summary>
        public virtual void ProceedToSectionEnd(KWCutController C)
        {
            int Nesting = 0;
            while (C.ActionNum < C.Actions.Count)
            {
                var A = C.Actions[C.ActionNum];
                if (A != null && A.StartsSection()) Nesting++;
                else if (A != null && A.EndsSection())
                {
                    Nesting--;
                    if (Nesting < 0) return;
                }
                C.ActionNum += 1;
            }
        }

        public virtual string GetActionString() => ActionString;
        public virtual void SerializeFrom(string arg) { }

        /// <summary>Actor lookup by Tag (foreach AllActors(class'Actor', A, Tag) break).</summary>
        internal static Actor FindByTag(KWCutController C, Name tag)
        {
            if (tag.IsNone) return null;
            var camera = C.refMyCutScene?.PlayerController?.Camera;
            if (camera != null && !camera.bDeleteMe && camera.Tag == tag) return camera;
            foreach (var a in C.AllActors<Actor>(tag)) if (!a.bDeleteMe) return a;
            return null;
        }

        /// <summary>Core.Object.EaseFunction (KW script): t clamped to 0..1, then ease-from/to/between or linear.</summary>
        internal static float EaseFunction(float t, MoveType EaseType)
        {
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            switch (EaseType)
            {
                case MoveType.MOVE_TYPE_EASE_FROM:
                    if (t <= 0f) return 0f;
                    if (t < 0.29289323f) return 2f * t * t;
                    if (t < 1f) return 1.171573f * t + -0.171573f;
                    return 1f;
                case MoveType.MOVE_TYPE_EASE_TO:
                    if (t <= 0f) return 0f;
                    if (t < 1f - 0.29289323f) return 1.171573f * t;
                    if (t < 1f) return 1f - 2f * (1f - t) * (1f - t);
                    return 1f;
                case MoveType.MOVE_TYPE_EASE_FROM_AND_TO: return BaseCam.EaseBetween(t);
                default: return t;
            }
        }

        internal static bool ParseBool(string s) => EqI(s, "true") || EqI(s, "1");
    }

    public partial class KWLatentScriptedAction
    {
        /// <summary>KWLatentScriptedAction.Init: finished when InitActionFor says it has nothing to wait for.</summary>
        public override void Init(KWCutController C)
        {
            MyController = C;
            bFinished = !InitActionFor(C);
        }

        public virtual void DisplayDebug(Engine.Canvas Canvas, ref float YL, ref float YPos) { }

        public override bool InitActionFor(KWCutController C)
        {
            C.CurrentAction = this;
            return true;
        }

        public virtual bool CompleteWhenTriggered() => false;
        public virtual bool CompleteOnAnim(int Channel) => false;
        public virtual bool CompleteWhenTimer() => false;
        public virtual bool WaitForPlayer() => false;
        public virtual bool CompleteWhenCued() => false;
        public virtual bool TickedAction() => false;
        public virtual bool StillTicking(KWCutController C, float DeltaTime) => false;
        public override bool MoveToGoal() => false;
        public override bool TurnToGoal() => false;
        public override Actor GetMoveTargetFor(KWCutController C) => C.MoveTarget;
        public virtual float GetDistance() => 0f;
        public override void ActionFinished(KWCutController C) { }
    }

    // ---------------------------------------------------------------------------------------------------- timing / cues

    /// <summary>KWACTION_Sleep: wait PauseTime seconds (the controller's timer); skipped when force-finishing.</summary>
    public partial class KWACTION_Sleep
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.bDoForceFinish) return false;
            C.CurrentAction = this;
            C.SetTimer(PauseTime, false);
            return true;
        }
        public override void ForceFinish(KWCutController C) { C.SetTimer(0f, false); bFinished = true; }
        public override void OnTimer() { bFinished = true; }
        public override bool CompleteWhenTriggered() => true;
        public override bool CompleteWhenTimer() => true;
        public override string GetActionString() => ActionString + " " + PauseTime;
        public override void SerializeFrom(string args) { PauseTime = ToFloat(KWHelper.ParseDelimitedString(args, " ", 1, true)); }
    }

    /// <summary>KWACTION_Cue: deliver a cue to every thread of the scene.</summary>
    public partial class KWACTION_Cue
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.refMyCutScene != null) C.refMyCutScene.DeliverCue(CueName);
            else CLog("Error:No parent cutscene while trying to deliver cue");
            return false;
        }
        public override string GetActionString() => ActionString + " " + CueName;
        public override void SerializeFrom(string args) { CueName = args; }
    }

    /// <summary>KWACTION_WaitForCue: wait until the cue is delivered (at once if it already was).</summary>
    public partial class KWACTION_WaitForCue
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.refMyCutScene.CueAlreadyDelivered(CueName)) return false;
            PendingCueName = CueName;
            C.CurrentAction = this;
            return true;
        }
        public override void SerializeFrom(string args) { CueName = args; }
        public override void OnCue(string cue) { if (EqI(cue, CueName)) bFinished = true; }
        public override bool CompleteWhenCued() => true;
        public override string GetActionString() => ActionString + " " + CueName;
    }

    /// <summary>KWACTION_Trigger: TriggerEvent(Event, controller, instigator).</summary>
    public partial class KWACTION_Trigger
    {
        public override bool InitActionFor(KWCutController C)
        {
            C.TriggerEvent(Event, C, C.GetInstigator());
            return false;
        }
        public override void SerializeFrom(string args)
        {
            Event = ToName(args?.Trim() ?? "");
        }
        public override string GetActionString() => ActionString + " " + Event;
    }

    /// <summary>KWACTION_OnEvent: Pawn.OnEvent(EventName).</summary>
    public partial class KWACTION_OnEvent
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (!EventName.IsNone && C.Pawn is KWPawn kp) kp.OnEvent(EventName);
            return false;
        }
        public override void SerializeFrom(string args) { EventName = ToName(args?.Trim() ?? ""); }
    }

    // ---------------------------------------------------------------------------------------------------- dialogue

    /// <summary>
    /// KWACTION_PlaySound: plays a sound (soundeffects.X or hpdialog.X) on the thread's sound source and records when it
    /// finishes. The sound is a presentation event only (no sound in the sim; HP3 audio: H3D3).
    /// </summary>
    public partial class KWACTION_PlaySound
    {
        public string SoundName;
        public override bool InitActionFor(KWCutController C)
        {
            if (C.bDoForceFinish) return false;
            if (!Sound.IsNone)
            {
                float Duration = Hp3Game.SoundDuration(C.XLevel, Sound.Path);
                C.LastSoundFinishesAt = C.Level.TimeSeconds + Duration;
                // H3.8: C.GetSoundSource().PlaySound(Sound, SLOT_None, Volume, false, Pitch, bAttenuate, bNo3D) — the
                // radius is the source's TransientSoundRadius. The DynamicLoadObject fallback (soundeffects.X missing →
                // hpdialog.X) resolves here, when the world's packages are known.
                string path = Sound.Path;
                if (C.XLevel?.GameText != null && !C.XLevel.GameText.TryGetSound(path, out _, out _) && !string.IsNullOrEmpty(SoundName)
                    && C.XLevel.GameText.TryGetSound("hpdialog." + SoundName, out _, out _))
                    path = "hpdialog." + SoundName;
                C.GetSoundSource()?.PlaySound(new ObjRef(path), SoundSlot.None, Volume, false, null, Pitch, bAttenuate, bNo3D);
            }
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string soundname = KWHelper.ParseDelimitedString(args, " ", 1, false);
            SoundName = soundname;
            if (soundname != "") Sound = Hp3Game.FindSound("soundeffects." + soundname, "hpdialog." + soundname);
            for (int i = 2; i < 15; i++)
            {
                string s = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (s == "") break;
                if (EqI(UStr.Left(s, 7), "volume=")) Volume = ToFloat(UStr.Mid(s, 7));
                else if (EqI(UStr.Left(s, 6), "pitch=")) Pitch = ToFloat(UStr.Mid(s, 6));
                else if (EqI(s, "attenuate=true")) bAttenuate = true;
                else if (EqI(s, "attenuate=false")) bAttenuate = false;
                else if (EqI(s, "no3d=true")) bNo3D = true;
                else if (EqI(s, "no3d=false")) bNo3D = false;
            }
        }
        public override string GetActionString() => ActionString + " " + SoundName;
    }

    /// <summary>
    /// KWACTION_Say: a dialogue line — the speaker is the pawn named by the line's character code (GameData.int
    /// [CharInfo], e.g. pc_hry_… → HARRY) or PAWN=; the subtitle and its duration come from DeliverLocalizedDialog;
    /// LastSayFinishesAt for WaitForSay. Then PlaySound's part (no sound object for a Say line).
    /// </summary>
    public partial class KWACTION_Say
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.bDoForceFinish) return false;
            string pawntag = "";
            if (UStr.Mid(DialogString, 2, 1) == "_" && UStr.Mid(DialogString, 6, 1) == "_")
            {
                string tstr = UStr.Mid(DialogString, 3, 3);
                pawntag = C.XLevel.Localize("CharInfo", tstr, "GameData");
                if (UStr.InStr(pawntag, "?") > -1) pawntag = "";
            }
            if (ForcedPawnTag != "" && ForcedPawnTag != null) pawntag = ForcedPawnTag;
            KWPawn soundSource = null;
            if (pawntag != "")
            {
                VarTempName = pawntag;
                foreach (var p in C.AllActors<KWPawn>(VarTempName)) { if (!p.bDeleteMe) { soundSource = p; break; } }
            }
            float Duration = C.DeliverLocalizedDialog(DialogString, true, 0f, null, true, soundSource, NoEmote, bNoSubtitleText);
            C.LastSayFinishesAt = C.Level.TimeSeconds + Duration;
            return base.InitActionFor(C);
        }
        public override string GetActionString() => ActionString + " " + DialogString;
        public override void SerializeFrom(string args)
        {
            NoEmote = false;
            for (int i = 1; i < 5; i++)
            {
                string arg1 = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (arg1 == "") break;
                arg1 = UStr.Caps(arg1);
                if (UStr.InStr(arg1, "PAWN=") > -1) ForcedPawnTag = UStr.Mid(arg1, 5, UStr.Len(arg1));
                else if (UStr.InStr(arg1, "NOEMOTE") > -1) NoEmote = true;
                else if (arg1 == "NOSUBTITLETEXT") bNoSubtitleText = true;
                else DialogString = arg1;
            }
        }
    }

    /// <summary>KWACTION_WaitForSay: wait until the thread's last Say line has finished (a timer).</summary>
    public partial class KWACTION_WaitForSay
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.bDoForceFinish) return false;
            if (C.Level.TimeSeconds >= C.LastSayFinishesAt) return false;
            C.CurrentAction = this;
            C.SetTimer(C.LastSayFinishesAt - C.Level.TimeSeconds, false);
            return true;
        }
        public override void ForceFinish(KWCutController C) { C.SetTimer(0f, false); bFinished = true; }
        public override void OnTimer() { bFinished = true; }
        public override bool CompleteWhenTriggered() => true;
        public override bool CompleteWhenTimer() => true;
    }

    /// <summary>KWACTION_WaitForSound: wait until the thread's last PlaySound has finished.</summary>
    public partial class KWACTION_WaitForSound
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.bDoForceFinish) return false;
            if (C.Level.TimeSeconds >= C.LastSoundFinishesAt) return false;
            C.CurrentAction = this;
            C.SetTimer(C.LastSoundFinishesAt - C.Level.TimeSeconds, false);
            return true;
        }
        public override void ForceFinish(KWCutController C) { C.SetTimer(0f, false); bFinished = true; }
        public override void OnTimer() { bFinished = true; }
        public override bool CompleteWhenTimer() => true;
    }

    /// <summary>KWAction_PlayMusic / StopMusic: music is presentation (an event; no sound in the sim).</summary>
    public partial class KWAction_PlayMusic
    {
        public override bool InitActionFor(KWCutController C)
        {
            // Not the original (FB1119 T2, H3.7): while the scene is being skipped (ForceFinish), a non-looping song or a
            // stab it would start now is not started — a non-looping, non-stab one stops the music as it would (it stops
            // every song) but plays nothing after (Hp3Game.StopSkippedSceneMusic); looping songs start as in the original.
            if (C.bDoForceFinish && (!Loop || Stab))
            {
                if (!Stab) Hp3Game.MusicEvent(C.XLevel, null, Hp3Game.SkippedMusicFade, false);
                C.CLog("skipping: not started " + Song);
                return false;
            }
            Hp3Game.MusicEvent(C.XLevel, Song, TransitionTime, Loop, Stab, C.refMyCutScene);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            Song = KWHelper.ParseDelimitedString(args, " ", 1, false);
            for (int i = 2; i < 15; i++)
            {
                string s = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (s == "") break;
                if (EqI(UStr.Left(s, 5), "Fade=")) TransitionTime = ToFloat(UStr.Mid(s, 5));
                else if (EqI(s, "Loop=true")) Loop = true;
                else if (EqI(s, "Loop=false")) Loop = false;
                else if (EqI(s, "stab")) Stab = true;
            }
        }
    }

    public partial class KWAction_StopMusic
    {
        public override bool InitActionFor(KWCutController C)
        {
            Hp3Game.MusicEvent(C.XLevel, null, TransitionTime, false);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string s = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (EqI(UStr.Left(s, 5), "Fade=")) TransitionTime = ToFloat(UStr.Mid(s, 5));
        }
    }

    // ---------------------------------------------------------------------------------------------------- movement

    /// <summary>KWACTION_MoveTo / RunTo (and WalkTo): move the pawn to the actor with DestinationTag (the controller's
    /// MoveToward; "Direct" skips path finding).</summary>
    public partial class KWACTION_MoveTo
    {
        public override bool MoveToGoal() => true;
        public override bool TickedAction() => true;
        public override void OnTick(float DeltaTime) { bFinished = !StillTicking(MyController, DeltaTime); }
        /// <summary>StillTicking: the pawn's movement animation stays on (H3.CHK: bPhysicsAnimUpdate = true was not ported).</summary>
        public override bool StillTicking(KWCutController C, float dtime)
        {
            if (C.Pawn != null) C.Pawn.bPhysicsAnimUpdate = true;
            return true;
        }
        /// <summary>InitActionFor: running, the movement animation on (H3.CHK: bPhysicsAnimUpdate = true was not ported, so
        /// a pawn whose class turns it off — BlackDog, Dementor, Poxie … — slid to its goal in a frozen pose), the cut
        /// animation cleared, the destination found.</summary>
        public override bool InitActionFor(KWCutController C)
        {
            if (C.Pawn == null) return false;
            C.Pawn.Ue2SetWalking(false);
            C.Pawn.bPhysicsAnimUpdate = true;
            C.CurrentAction = this;
            C.ClearAnimation();
            if (!DestinationTag.IsNone) MoveTarget = FindByTag(C, DestinationTag);
            if (MoveTarget == null)
            {
                CLog(" could not find destination actor with tag:" + DestinationTag);
                return false;
            }
            C.lastMoveTarget = null;
            bRequiresTick = true;
            return true;
        }
        public override void ForceFinish(KWCutController C) { }
        public override Actor GetMoveTargetFor(KWCutController C) => MoveTarget;
        public override string GetActionString() => ActionString + " " + DestinationTag;
        public override void SerializeFrom(string args)
        {
            DestTagString = KWHelper.ParseDelimitedString(args, " ", 1);
            if (DestTagString != "") DestinationTag = DestTagString;
            for (int i = 2; i < 15; i++)
            {
                string s = KWHelper.ParseDelimitedString(args, " ", i);
                if (s == "") break;
                if (EqI(s, "Direct")) bMoveDirect = true;
            }
        }
    }

    /// <summary>KWAction_WalkTo: MoveTo, walking.</summary>
    public partial class KWAction_WalkTo
    {
        public override bool InitActionFor(KWCutController C)
        {
            bool Result = base.InitActionFor(C);
            C.Pawn?.Ue2SetWalking(true);
            return Result;
        }
    }

    /// <summary>KWAction_TurnTo (and KWACTION_Face, timed): turn the pawn toward the actor with DestinationTag (follow:
    /// keep facing it; time=: turn in that time; rate=: rotation rate × factor).</summary>
    public partial class KWAction_TurnTo
    {
        public override bool InitActionFor(KWCutController C)
        {
            C.CurrentAction = this;
            if (C.Pawn == null) return false;
            C.Pawn.bPhysicsAnimUpdate = true;   // H3.CHK: was not ported (the turn-in-place movement update)
            rSavedRotSpeed = C.Pawn.RotationRate;
            rSavedRotAccel = C.Pawn.RotationalAcceleration;
            var target = GetMoveTargetFor(C);
            if (bFollow) C.Focus = target;
            else
            {
                C.ScriptedFocus = null;
                C.Focus = null;
                if (target != null) C.FocalPoint = target.Location;
            }
            if (fRate > 0f)
            {
                int r = (int)(fRate * 65536f / 360f);
                C.Pawn.RotationRate = new HP.Sim.Rotator(r, r, r);
            }
            if (fRateMag > 0f)
            {
                C.Pawn.RotationalAcceleration = Scale(C.Pawn.RotationalAcceleration, fRateMag);
                C.Pawn.RotationRate = Scale(C.Pawn.RotationRate, fRateMag);
            }
            bRequiresTick = bUsingTime;
            if (C.Pawn.Physics == EPhysics.PHYS_None) C.Pawn.SetPhysics(EPhysics.PHYS_Rotating);
            return true;
        }

        static HP.Sim.Rotator Scale(HP.Sim.Rotator r, float f) => new HP.Sim.Rotator((int)(r.Pitch * f), (int)(r.Yaw * f), (int)(r.Roll * f));

        public override void ActionFinished(KWCutController C)
        {
            if (C.Pawn == null) return;
            C.Pawn.RotationRate = rSavedRotSpeed;
            C.Pawn.RotationalAcceleration = rSavedRotAccel;
        }

        public override bool TurnToGoal() => true;
        public override bool TickedAction() => bUsingTime;
        public override void OnTick(float DeltaTime) { bFinished = !StillTicking(MyController, DeltaTime); }

        /// <summary>TurnTo.StillTicking (timed turns): at the end snap to the target (2D), before that the rotation rate
        /// is set so the remaining turn takes the remaining time.</summary>
        public override bool StillTicking(KWCutController C, float DeltaTime)
        {
            fTimeSoFar += DeltaTime;
            var A = GetMoveTargetFor(C);
            var TargetLoc = A != null ? A.Location : C.FocalPoint;
            if (C.Pawn == null) return false;
            if (fTimeToTake - fTimeSoFar <= 0f)
            {
                var d = TargetLoc - C.Pawn.Location; d.Z = 0f;
                C.Pawn.SetRotation(d.Rotation());
            }
            else
            {
                float rate = Math.Max(0f, Math.Min(fTimeToTake - fTimeSoFar, fTimeToTake));
                var rotDiff = KWHeroController.RotationDiff((TargetLoc - C.Pawn.Location).Rotation(), C.Pawn.Rotation);
                C.Pawn.RotationRate = new HP.Sim.Rotator((int)(rotDiff.Pitch / rate), (int)(rotDiff.Yaw / rate), (int)(rotDiff.Roll / rate));
            }
            return true;
        }

        public override void ForceFinish(KWCutController C)
        {
            bFinished = true;
            if (C.Pawn == null) return;
            var TargetLoc = C.ScriptedFocus != null ? C.ScriptedFocus.Location : C.FocalPoint;
            var d = TargetLoc - C.Pawn.Location; d.Z = 0f;
            C.Pawn.SetRotation(d.Rotation());
        }

        public override Actor GetMoveTargetFor(KWCutController C)
        {
            var d = FindByTag(C, DestinationTag);
            if (d == null) CLog("****** ERROR TurnTo: couldn't find actor with tag:" + DestinationTag);
            return d;
        }

        public override void SerializeFrom(string args)
        {
            DestTagString = KWHelper.ParseDelimitedString(args, " ", 1, true);
            if (DestTagString != "") DestinationTag = KWHelper.ParseDelimitedString(args, " ", 1, false);
            for (int i = 2; i < 6; i++)
            {
                string s = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (EqI(UStr.Left(s, 7), "follow=")) bFollow = ParseBool(UStr.Mid(s, 7));
                else if (EqI(UStr.Left(s, 5), "time=")) { bUsingTime = true; fTimeToTake = ToFloat(UStr.Mid(s, 5)); }
                else if (EqI(UStr.Left(s, 5), "rate=")) fRateMag = ToFloat(UStr.Mid(s, 5));
                else if (EqI(s, "follow")) bFollow = true;
            }
        }
        public override string GetActionString() => ActionString + " " + DestinationTag;
    }

    /// <summary>KWACTION_Teleport: put the pawn at the destination (FancySetLocation, Z only) with its rotation.</summary>
    public partial class KWACTION_Teleport
    {
        public override bool InitActionFor(KWCutController C)
        {
            Dest = C.MoveTarget;
            if (!DestinationTag.IsNone) Dest = FindByTag(C, DestinationTag);
            var P = C.GetInstigator();
            if (Dest == null || P == null) { CLog("Teleport: no destination " + DestinationTag); return false; }
            Hp3Game.FancySetLocation(P, Dest.Location, true);
            P.SetRotation(Dest.Rotation);
            if (bStopMovement) { P.Velocity = HP.Sim.Vector.Zero; P.Acceleration = HP.Sim.Vector.Zero; }
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string d = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (d != "") DestinationTag = d;
            for (int i = 2; i < 18; i++)
            {
                string s = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (s == "") break;
                if (EqI(UStr.Left(s, 13), "StopMovement=")) bStopMovement = ParseBool(UStr.Mid(s, 13));
            }
        }
    }

    /// <summary>KWACTION_Jump: the pawn jumps (toward the tagged actor at ground speed).</summary>
    public partial class KWACTION_Jump
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.Pawn == null) return false;
            var A = FindByTag(C, DestinationTag);
            if (A != null)
            {
                var d = A.Location - C.Pawn.Location; d.Z = 0f;
                C.Pawn.Velocity = new HP.Sim.Vector(0f, 0f, C.Pawn.Velocity.Z) + d.SafeNormal() * C.Pawn.GroundSpeed;
            }
            (C.Pawn as KWPawn)?.DoJump(false);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            DestTagString = KWHelper.ParseDelimitedString(args, " ", 1, true);
            DestinationTag = ToName(DestTagString);
        }
    }

    // ---------------------------------------------------------------------------------------------------- animation

    /// <summary>
    /// KWACTION_PlayAnim: plays BaseAnim on the cut-scene channel (loop / hold last frame / rate / tween / frame);
    /// the thread keeps it as CurrentAnimation (replayed when it ends if looping or held). Single-channel stand-in
    /// for the UE2 blend channels (H3.3 step 2, labelled in KWPawn.CutPlayAnim).
    /// </summary>
    public partial class KWACTION_PlayAnim
    {
        public override bool InitActionFor(KWCutController C)
        {
            C.AnimsRemaining = AnimIterations;
            if (PawnPlayBaseAnim(C, true)) C.CurrentAnimation = this;
            return false;
        }

        public virtual void SetCurrentAnimationFor(KWCutController C)
        {
            C.CurrentAnimation = C.Pawn != null && C.Pawn.IsAnimating() ? this : null;
        }

        public virtual bool PawnPlayBaseAnim(KWCutController C, bool bFirstPlay)
        {
            if (BaseAnim.IsNone || C.Pawn == null) return false;
            if (!C.Pawn.HasAnim(BaseAnim)) return false;
            C.bControlAnimations = true;
            if (bFirstPlay) Channel = C.PlayCutsceneAnim(BaseAnim, AnimRate, BlendInTime, bLoopAnim);
            else if (bLoopAnim || bHoldLastFrame) return true;
            else return false;
            if (StartFrame > 0f && C.Pawn is KWPawn kp) kp.CutSetAnimFrame(StartFrame);
            return true;
        }

        public override string GetActionString() => ActionString + " " + BaseAnim + " loop=" + bLoopAnim;

        public override void SerializeFrom(string args)
        {
            string s = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (s != "") BaseAnim = s;
            for (int i = 2; i < 10; i++)
            {
                s = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (s == "") break;
                if (EqI(s, "Loop")) bLoopAnim = true;
                else if (EqI(s, "HoldLastFrame")) { bLoopAnim = false; bHoldLastFrame = true; }
                else if (EqI(UStr.Left(s, 14), "HoldLastFrame=")) { bHoldLastFrame = ParseBool(UStr.Mid(s, 14)); if (bHoldLastFrame) bLoopAnim = false; }
                else if (EqI(UStr.Left(s, 5), "rate=")) AnimRate = ToFloat(UStr.Mid(s, 5));
                else if (EqI(UStr.Left(s, 5), "loop=")) bLoopAnim = ParseBool(UStr.Mid(s, 5));
                else if (EqI(UStr.Left(s, 6), "tween=")) BlendInTime = ToFloat(UStr.Mid(s, 6));
                else if (EqI(UStr.Left(s, 6), "frame=")) StartFrame = ToFloat(UStr.Mid(s, 6));
                else if (EqI(UStr.Left(s, 8), "channel=")) { bChannelChanged = true; Channel = (int)ToFloat(UStr.Mid(s, 8)); }
            }
        }
    }

    /// <summary>KWACTION_WaitForAnim: wait for the cut-scene animation to end (AnimEnd on the thread's channel).</summary>
    public partial class KWACTION_WaitForAnim
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.bDoForceFinish) return false;
            // Not the original (H3.3): without a playing animation (no such sequence on the mesh) nothing would end the
            // wait; the original's PlayAnim fails the same way, but its HasAnim knows every sequence. Do not wait then.
            if (C.Pawn == null || !C.Pawn.IsAnimating() || C.CurrentAnimation == null) return false;
            return base.InitActionFor(C);
        }
        public override void ForceFinish(KWCutController C) { bFinished = true; }
        public override void OnAnimEnd(int Num) { if (Num == MyController.FullBodyAnimChannel) bFinished = true; }
        public override bool CompleteOnAnim(int Num) => MyController.FullBodyAnimChannel == Num;
    }

    /// <summary>KWAction_SetIdle: the pawn's idle animation (played now unless DontPlayNow).</summary>
    public partial class KWAction_SetIdle
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.Pawn is KWPawn kp)
            {
                kp.SetIdleAnimName(AnimName);
                if (bPlayNow && kp.HasAnim(AnimName)) kp.LoopAnim(AnimName);
            }
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string TS = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (TS != "") AnimName = TS;
            for (int i = 2; i < 10; i++)
            {
                TS = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (TS == "") break;
                if (EqI(TS, "DontPlayNow")) bPlayNow = false;
            }
        }
    }

    /// <summary>KWAction_ShowWeapon: show/hide the pawn's wand (KWPawn.ShowWeapon).</summary>
    public partial class KWAction_ShowWeapon
    {
        public override bool InitActionFor(KWCutController C)
        {
            (C.Pawn as KWPawn)?.ShowWeapon(bShow);
            return false;
        }
        public override void SerializeFrom(string args) { if (UStr.InStr(UStr.Caps(args), "FALSE") > -1) bShow = false; }   // H3.CHK3: UStr.Caps — the unqualified Caps bound to the Core.Object stub (null): "ShowWeapon false" never hid the wand
    }

    /// <summary>KWAction_LookAt: head look at the tagged actor ("None" disables). Head look is presentation-side bone
    /// control (KWPawn.HeadLook*, not simulated in H3.3).</summary>
    public partial class KWAction_LookAt
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (!(C.Pawn is KWPawn kp)) return false;
            if (TargetTag.IsNone || EqI(TargetTag.Text, "None")) { kp.HeadLookEnable(false); return false; }
            var Target = FindByTag(C, TargetTag);
            if (Target == null) CLog("ERROR: Can't find LookAt target: " + TargetTag);
            else
            {
                kp.HeadLookEnable(true);
                kp.HeadLookSetParameters(bTrack, false);
                kp.HeadLookLockOnActor(Target);
            }
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string t = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (t != "") TargetTag = t;
            bTrack = EqI(KWHelper.ParseDelimitedString(args, " ", 2, true), "STAYLOCKED");
        }
    }

    // ---------------------------------------------------------------------------------------------------- camera / view

    /// <summary>KWACTION_FlyTo: fly the thread's pawn (usually the camera) to the tagged actor (+offset; time, ease,
    /// spline point); blocking unless "*"/DontBlock or no time.</summary>
    public partial class KWACTION_FlyTo
    {
        public override bool InitActionFor(KWCutController C)
        {
            base.InitActionFor(C);
            var Dest = FindByTag(C, DestinationTag);
            if (Dest == null)
            {
                CLog("CutError: could not find destination " + DestinationTag + " just waiting for: " + MoveTime + " seconds");
                C.SetTimer(MoveTime, false);
                return true;
            }
            var vSplinePoint = HP.Sim.Vector.Zero;
            if (!SplinePointTag.IsNone)
            {
                var sp = FindByTag(C, SplinePointTag);
                if (sp == null) CLog("CutError: no SplinePoint actor with tag '" + SplinePointTag + "'");
                else vSplinePoint = sp.Location;
            }
            if (C.Pawn != null)
            {
                if (bCalcTimeFromSpeed) MoveTime = (Dest.Location - C.Pawn.Location).Size() / Speed;
                UltimateDest = Dest;
                if (C.bDoForceFinish)
                {
                    Hp3Game.FancySetLocation(C.Pawn, Dest.Location - new HP.Sim.Vector(0f, 0f, 25f), true);
                    C.Pawn.Velocity = HP.Sim.Vector.Zero;
                    C.Pawn.Acceleration = HP.Sim.Vector.Zero;
                    return false;
                }
                if (MoveTime > 0f) C.SetTimer(MoveTime, false);
                (C.Pawn as KWPawn)?.DoFlyTo_Actor(Dest, vDestOffset, MoveType, MoveTime, bTurnWithChar, bRelativeToChar, bStayLockedToActor, Name.None, vSplinePoint, RotStep);
            }
            if (MoveTime == 0f || bNonBlocking) return false;
            return true;
        }
        public override void OnTimer() { bFinished = true; }
        public override void ForceFinish(KWCutController C)
        {
            if (C.Pawn != null && UltimateDest != null)
            {
                Hp3Game.FancySetLocation(C.Pawn, UltimateDest.Location, true);
                C.Pawn.Velocity = HP.Sim.Vector.Zero;
                C.Pawn.Acceleration = HP.Sim.Vector.Zero;
            }
            C.SetTimer(0f, false);
            bFinished = true;
        }
        public override bool CompleteWhenTimer() => true;
        public override bool CompleteWhenTriggered() => false;
        public override string GetActionString() => ActionString + " " + DestinationTag;

        public override void SerializeFrom(string args)
        {
            bool bTimeSupplied = false;
            string sCutName = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (sCutName != "") DestinationTag = sCutName;
            MoveType = MoveType.MOVE_TYPE_EASE_FROM_AND_TO;
            for (int i = 2; i < 18; i++)
            {
                string s = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (s == "") break;
                if (EqI(s, "Linear")) MoveType = MoveType.MOVE_TYPE_LINEAR;
                else if (EqI(s, "EaseFrom")) MoveType = MoveType.MOVE_TYPE_EASE_FROM;
                else if (EqI(s, "EaseTo")) MoveType = MoveType.MOVE_TYPE_EASE_TO;
                else if (EqI(s, "EaseBetween")) MoveType = MoveType.MOVE_TYPE_EASE_FROM_AND_TO;
                else if (EqI(s, "Absolute")) bRelativeToChar = false;
                else if (EqI(s, "Relative")) bRelativeToChar = true;
                else if (EqI(s, "TurnWithActor")) bTurnWithChar = true;
                else if (EqI(s, "DontTurnWithActor")) bTurnWithChar = false;
                else if (EqI(UStr.Left(s, 2), "x=")) vDestOffset.X = ToFloat(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 2), "y=")) vDestOffset.Y = ToFloat(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 2), "z=")) vDestOffset.Z = ToFloat(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 8), "YawStep=")) RotStep.Yaw = (int)(ToInt(UStr.Mid(s, 8)) * 65536.0f / 360.0f);
                else if (EqI(UStr.Left(s, 10), "PitchStep=")) RotStep.Pitch = (int)(ToInt(UStr.Mid(s, 10)) * 65536.0f / 360.0f);
                else if (EqI(UStr.Left(s, 9), "RollStep=")) RotStep.Roll = (int)(ToInt(UStr.Mid(s, 9)) * 65536.0f / 360.0f);
                else if (EqI(UStr.Left(s, 5), "time=")) { MoveTime = ToFloat(UStr.Mid(s, 5)); bTimeSupplied = true; }
                else if (EqI(UStr.Left(s, 6), "speed=")) { Speed = ToFloat(UStr.Mid(s, 6)); bCalcTimeFromSpeed = true; bTimeSupplied = true; }
                else if (EqI(s, "StayLocked")) bStayLockedToActor = true;
                else if (EqI(s, "DontStayLocked")) bStayLockedToActor = false;
                else if (EqI(s, "*") || EqI(s, "DontBlock")) bNonBlocking = true;
                else if (EqI(UStr.Left(s, 12), "splinepoint=")) SplinePointTag = ToName(UStr.Mid(s, 12));
            }
            if (!bTimeSupplied || MoveTime == 0f) MoveType = MoveType.MOVE_SNAP;
        }
    }

    /// <summary>KWACTION_TargetFlyTo: fly the camera's look-at target (BaseCam.CamTarget) to the tagged actor; never
    /// blocks.</summary>
    public partial class KWACTION_TargetFlyTo
    {
        public override bool InitActionFor(KWCutController C)
        {
            var Dest = FindByTag(C, DestinationTag);
            if (Dest == null) { CLog("CutError: could not find destination " + DestinationTag); return false; }
            if (!(C.Pawn is BaseCam cam)) { CLog("CutError: Pawn isn't a BaseCam"); return false; }
            if (bCalcTimeFromSpeed) MoveTime = (Dest.Location - cam.CamTarget.Location).Size() / Speed;
            cam.CamTarget.DoFlyTo_Actor(Dest, vDestOffset, MoveType, MoveTime, bTurnWithChar, bRelativeToChar, bStayLockedToActor);
            return false;
        }
    }

    /// <summary>KWACTION_WaitForFlyTo: wait until the pawn's fly-to is done (or skipping).</summary>
    public partial class KWACTION_WaitForFlyTo
    {
        public override bool InitActionFor(KWCutController C)
        {
            C.CurrentAction = this;
            bRequiresTick = true;
            return true;
        }
        public override bool TickedAction() => true;
        public override void OnTick(float DeltaTime)
        {
            bFinished = !StillTicking(MyController, DeltaTime);
            if (MyController.bDoForceFinish) bFinished = true;
        }
        public override bool StillTicking(KWCutController C, float DeltaTime)
        {
            var kwp = C.Pawn as KWPawn;
            if (kwp == null || kwp.FlyToDel == null || kwp.FlyToDel.bDeleteMe || kwp.FlyToDel.IsInactive()) return false;
            return !kwp.FlyToDel.FlyToDone();
        }
    }

    /// <summary>KWACTION_FOV: an FOVController eases the hero controller's FOV to Angle over Time.</summary>
    public partial class KWACTION_FOV
    {
        public override bool InitActionFor(KWCutController C)
        {
            var fader = C.Spawn<FOVController>(C.Level.PlayerHeroActor);
            if (C.bDoForceFinish) ChangeTime = 0f;
            fader?.Init(NewFOV, ChangeTime, MoveType);
            return false;
        }
        public override void ForceFinish(KWCutController C)
        {
            foreach (var A in C.AllActors<FOVController>()) if (!A.bDeleteMe) A.Finish();
        }
        public override void SerializeFrom(string args)
        {
            string s = KWHelper.ParseDelimitedString(args, " ", 1, false);
            for (int i = 1; i < 7 && s != ""; i++)
            {
                if (EqI(UStr.Left(s, 6), "angle=")) { NewFOV = ToFloat(UStr.Mid(s, 6)); if (NewFOV > 0f) bResetFOV = false; }
                else if (EqI(UStr.Left(s, 5), "Time=")) ChangeTime = ToFloat(UStr.Mid(s, 5));
                else if (EqI(s, "Linear")) MoveType = MoveType.MOVE_TYPE_LINEAR;
                else if (EqI(s, "EaseFrom")) MoveType = MoveType.MOVE_TYPE_EASE_FROM;
                else if (EqI(s, "EaseTo")) MoveType = MoveType.MOVE_TYPE_EASE_TO;
                else if (EqI(s, "EaseBetween")) MoveType = MoveType.MOVE_TYPE_EASE_FROM_AND_TO;
                s = KWHelper.ParseDelimitedString(args, " ", i + 1, false);
            }
        }
    }

    /// <summary>KWACTION_Fade (FadeTo, FadeIn): a FadeViewDelegate fades the hero controller's view to colour R,G,B with
    /// alpha A (FadeTo default black, FadeIn: A=0) over FadeTime.</summary>
    public partial class KWACTION_Fade
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.bDoForceFinish) FadeTime = 0f;
            var fader = C.Spawn<FadeViewDelegate>((Actor)C.refMyCutScene?.PlayerController ?? C.Level.PlayerHeroActor);
            fader?.Init(A / 255f, R / 255f, G / 255f, B / 255f, FadeTime, MoveType, bFlash);
            return false;
        }
        public override void ForceFinish(KWCutController C)
        {
            foreach (var f in C.AllActors<FadeViewDelegate>()) if (!f.bDeleteMe) f.Finish();
        }
        public override void SerializeFrom(string args)
        {
            string s = KWHelper.ParseDelimitedString(args, " ", 1, false);
            for (int i = 1; i < 7 && s != ""; i++)
            {
                if (EqI(UStr.Left(s, 5), "time=")) FadeTime = ToFloat(UStr.Mid(s, 5));
                else if (EqI(UStr.Left(s, 2), "R=")) R = (byte)ToInt(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 2), "G=")) G = (byte)ToInt(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 2), "B=")) B = (byte)ToInt(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 2), "A=")) A = (byte)ToInt(UStr.Mid(s, 2));
                else if (EqI(UStr.Left(s, 7), "bFlash=")) bFlash = ParseBool(UStr.Mid(s, 7));
                else if (EqI(s, "Linear")) MoveType = MoveType.MOVE_TYPE_LINEAR;
                else if (EqI(s, "EaseFrom")) MoveType = MoveType.MOVE_TYPE_EASE_FROM;
                else if (EqI(s, "EaseTo")) MoveType = MoveType.MOVE_TYPE_EASE_TO;
                else if (EqI(s, "EaseBetween")) MoveType = MoveType.MOVE_TYPE_EASE_FROM_AND_TO;
                s = KWHelper.ParseDelimitedString(args, " ", i + 1, false);
            }
        }
    }

    /// <summary>KWAction_Shake: shake the hero controller's view (KWHeroController.SimpleShakeView → its BaseCam).</summary>
    public partial class KWAction_Shake
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (C.bDoForceFinish) Time = 0f;
            var pc = Hp3Game.GetHeroController(C.XLevel);
            pc?.Camera?.SimpleShakeView(Time, magnitude, decay);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            for (int i = 1; i < 15; i++)
            {
                string s = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (s == "") break;
                if (EqI(UStr.Left(s, 10), "magnitude=")) magnitude = ToFloat(UStr.Mid(s, 10));
                else if (EqI(UStr.Left(s, 5), "time=")) Time = ToFloat(UStr.Mid(s, 5));
                else if (EqI(UStr.Left(s, 6), "decay=")) decay = ToFloat(UStr.Mid(s, 6));
            }
        }
    }

    /// <summary>KWAction_GoHome: the camera transitions back to the tagged actor (usually Harry) over time= (default 1 s);
    /// blocks for 90 % of it unless "*".</summary>
    public partial class KWAction_GoHome
    {
        public override bool InitActionFor(KWCutController C)
        {
            base.InitActionFor(C);
            if (homeActorTag.IsNone) return false;
            homeActor = FindByTag(C, homeActorTag);
            if (!(C.Pawn is BaseCam cam)) return false;
            if (homeActor == null) return false;
            cam.DestroyDelegates(false);
            cam.TransitionTo(homeActor, fTimeToTrans);
            if (bNoBlock) return false;
            bRequiresTick = true;
            return true;
        }
        public override void OnTick(float DeltaTime) { bFinished = !StillTicking(MyController, DeltaTime); }
        public override void ForceFinish(KWCutController C)
        {
            (C.Pawn as BaseCam)?.TransitionTo(homeActor, 0f);
            bFinished = true;
        }
        public override bool TickedAction() => true;
        public override bool StillTicking(KWCutController C, float DeltaTime)
        {
            fTimeSoFar += DeltaTime;
            if (homeActor == null || homeActor.bDeleteMe) { (C.Pawn as BaseCam)?.TransitionTo(null, 0f); return false; }
            return !(fTimeSoFar > fTimeToTrans * 0.9f);
        }
        public override void SerializeFrom(string args)
        {
            string s = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (s != "") homeActorTag = s;
            for (int i = 2; i < 4; i++)
            {
                s = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (s == "") break;
                if (EqI(UStr.Left(s, 5), "time=")) fTimeToTrans = ToFloat(UStr.Mid(s, 5));
                else if (s == "*") bNoBlock = true;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------- properties / HUD

    /// <summary>KWAction_OnExit: run this pawn's command after its cut controller releases it.</summary>
    public partial class KWAction_OnExit
    {
        public override bool InitActionFor(KWCutController controller)
        {
            controller.OnExitCommand = OnExitCommand;
            return false;
        }

        public override void SerializeFrom(string args) => OnExitCommand = KWHelper.ParseDelimitedString(args, " ", 1, true);

        public override string GetActionString() => ActionString + " " + OnExitCommand;
    }

    /// <summary>KWACTION_SetProp: set a property on the thread's pawn (or Actor=Tag) by name (SetPropertyText).</summary>
    public partial class KWACTION_SetProp
    {
        public override bool InitActionFor(KWCutController C)
        {
            if (!ActorTag.IsNone) TargetActor = FindByTag(C, ActorTag);
            object target = EqI(PropName, "bDoTrainShake") || EqI(PropName, "bNoLightTransitionEffect") || TargetActor == null ? C.Pawn : TargetActor;
            if (target != null && !Hp3Game.SetPropertyText(target, PropName, PropValue)) CLog("SetProp: no property " + PropName + " on " + target);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            for (int i = 1; i < 3; i++)
            {
                string S = KWHelper.ParseDelimitedString(args, " ", i, false);
                if (EqI(UStr.Left(S, 6), "Actor=")) ActorTag = ToName(UStr.Mid(S, 6));
                else if (UStr.InStr(S, "=") != -1) { PropName = UStr.Left(S, UStr.InStr(S, "=")); PropValue = UStr.Mid(S, UStr.InStr(S, "=") + 1); }
            }
        }
    }

    /// <summary>KWAction_SetObjective: the first player's HUD objective (dialogue tag).</summary>
    public partial class KWAction_SetObjective
    {
        public override bool InitActionFor(KWCutController C)
        {
            Hp3Game.HudOf(Hp3Game.GetHeroController(C.XLevel))?.SetObjective(DialogTag);
            return false;
        }
        public override void SerializeFrom(string args) { DialogTag = KWHelper.ParseDelimitedString(args, " ", 1, true); }
    }

    /// <summary>KWAction_HideHUDItem: hide a HUD item by tag (HUD items: later chunk; recorded on the HUD).</summary>
    public partial class KWAction_HideHUDItem
    {
        public override bool InitActionFor(KWCutController C)
        {
            Hp3Game.HudOf(Hp3Game.GetHeroController(C.XLevel))?.HideHUDItem(ActorTag);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string TS = KWHelper.ParseDelimitedString(args, " ", 1, true);
            if (TS != "") ActorTag = TS;
        }
    }

    /// <summary>KWAction_SetGameState: Level.Game.SetGameState (H3.5: KWGame's state kept on the LevelInfo; the actors are
    /// filtered for it when the next map loads).</summary>
    /// <summary>H3.22 (hp3content13): kwGame.KWACTION_ChangeLevel (KWACTION_ChangeLevel.uc) — "ChangeLevel &lt;url&gt;" as a
    /// scene line (RonExamExitDONE / RonExamExitReplay): Level.ServerTravel(URL, true), with "?quiet" unless the loading
    /// message is shown (the remake's loading screen is the front end's; the option is kept in the URL as the original).</summary>
    public partial class KWACTION_ChangeLevel
    {
        public override bool InitActionFor(KWCutController C)
        {
            Hp3Game.ServerTravel(C.XLevel, bShowLoadingMessage ? URL : URL + "?quiet");
            return false;
        }

        public override void SerializeFrom(string args)
        {
            URL = KWHelper.ParseDelimitedString(args, " ", 1, false);
            string s = KWHelper.ParseDelimitedString(args, " ", 2, false).ToUpperInvariant();
            if (s.IndexOf("SHOWLOADINGSCREEN", StringComparison.Ordinal) > 1 && s.IndexOf("FALSE", StringComparison.Ordinal) > -1) bShowLoadingMessage = false;
        }

        public override string GetActionString() => ActionString;
    }

    public partial class KWAction_SetGameState
    {
        public override bool InitActionFor(KWCutController C)
        {
            CLog("Setting CurrentGameState to: " + NewState);
            C.Level?.SetGameState(NewState);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string TS = KWHelper.ParseDelimitedString(args, " ", 1, true);
            if (TS != "") NewState = TS;
        }
    }
}

namespace HP.Game.HP3.HGame
{
    using HP.Game.HP3.kwGame;

    /// <summary>The first actor tagged <paramref name="tag"/> that is vulnerable to a spell, for the cast actions below
    /// (their original error checks and logs).</summary>
    static class CastActionTarget
    {
        // The Express cutscene already plays Lupin's full charge and release animation on the body channel.
        internal static bool UsesScriptedCastPose(HPCharacter caster, Type spell) =>
            caster is Lupin && caster.AnimSequence == "SpellCast" && typeof(PatronumSpell).IsAssignableFrom(spell);

        internal static Actor Find(KWCutController C, Name tag, out HPCharacter caster)
        {
            caster = null;
            if (tag.IsNone) { C.CLog("******** ERROR: No TargetActorTag supplied."); return null; }
            Actor A = null;
            foreach (var x in C.Pawn.AllActors<Actor>(tag)) { A = x; break; }
            if (A == null) { C.CLog("******** ERROR: Cant find cast target with tag:" + tag); return null; }
            caster = C.Pawn as HPCharacter;
            if (caster == null) { C.CLog("******** ERROR: Pawn isn't a HPCharacter"); return null; }
            if (A.vulnerableToClass == null) { C.CLog("******** ERROR: Target actor isn't vulnerable to any kind of spell."); return null; }
            return A;
        }
    }

    /// <summary>HPAction_StartCasting (FB1126 T33, ported — was logged only): the pawn (an HPCharacter) stops casting and
    /// starts charging the target's vulnerable spell (Lupin's Expecto Patronum in 0180 DemExit: PatronumSpell's charge
    /// effects and sound; Hermione's at the door lock in 0160 DemIntro).</summary>
    public partial class HPAction_StartCasting
    {
        public override bool InitActionFor(KWCutController C)
        {
            var A = CastActionTarget.Find(C, TargetActorTag, out var caster);
            if (A == null) return false;
            caster.StopCasting();
            if (CastActionTarget.UsesScriptedCastPose(caster, A.vulnerableToClass))
            {
                var wand = caster.EnsureWand();
                caster.ShowWeapon(true);
                wand?.StartCasting(A.vulnerableToClass);
            }
            else caster.StartCasting(A.vulnerableToClass);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string s = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (s != "") TargetActorTag = s;
        }
    }

    /// <summary>HPAction_CastAtTarget (FB1126 T33, ported — was logged only): the pawn casts the target's vulnerable spell
    /// at it (HPCharacter.castSpell(target, 0, class)).</summary>
    public partial class HPAction_CastAtTarget
    {
        public override bool InitActionFor(KWCutController C)
        {
            var A = CastActionTarget.Find(C, TargetActorTag, out var caster);
            if (A == null) return false;
            if (CastActionTarget.UsesScriptedCastPose(caster, A.vulnerableToClass))
                caster.EnsureWand()?.castSpell(A, default, A.vulnerableToClass);
            else caster.castSpell(A, default, A.vulnerableToClass);
            return false;
        }
        public override void SerializeFrom(string args)
        {
            string s = KWHelper.ParseDelimitedString(args, " ", 1, false);
            if (s != "") TargetActorTag = s;
        }
    }
}
