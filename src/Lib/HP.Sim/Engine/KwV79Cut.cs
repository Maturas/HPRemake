using System;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.2: the KnowWonder v79 (HP2) cut-scene interface of Engine.Actor and Engine.Pawn (docs/milestones/H2.2.md §2.1). Every
// member is [KwV79]: HP1 code and HP1's scaffold never see it. Sources: work\hp2\src\Engine\Actor.uc / Pawn.uc / TimedCue.uc /
// TurnToController.uc (the HP2 Engine.u, decompiled; the original Engine source of HP2 survives and agrees).
//
// The cut-scene protocol: a hgame.CutScript thread captures actors (CutNotifyActor = the thread) and sends them commands
// (CutCommand(command, cue, bFast)). A command that finishes at once calls CutCue(cue) (passes the cue up to the thread);
// a command that takes time stores the cue in sCutNotifyCue and sends it when done (DoCutCueNotify). Waiting commands
// spawn a TimedCue. Fast-forward (the skip key) calls CutBypass/GlobalCutBypass on every captured actor.
namespace HP.Sim.Engine
{
    public partial class Actor
    {
        public partial class ActorState
        {
            [KwV79] public virtual bool CutCommand(Actor self, string Command, string cue, bool bFastFlag) => Super is ActorState s ? s.CutCommand(self, Command, cue, bFastFlag) : self.Global_CutCommand(Command, cue, bFastFlag);
            [KwV79] public virtual void CutCue(Actor self, string cue) { if (Super is ActorState s) s.CutCue(self, cue); else self.Global_CutCue(cue); }
            [KwV79] public virtual void CutBypass(Actor self) { if (Super is ActorState s) s.CutBypass(self); else self.Global_CutBypass(); }
        }

        /// <summary>Engine.Actor.CutCommand (state-dispatched).</summary>
        [KwV79] public bool CutCommand(string Command, string cue = "", bool bFastFlag = false) => AS.CutCommand(this, Command, cue ?? "", bFastFlag);
        /// <summary>Engine.Actor.CutCue (state-dispatched).</summary>
        [KwV79] public void CutCue(string cue) => AS.CutCue(this, cue ?? "");
        /// <summary>Engine.Actor.CutBypass (state-dispatched; empty in Actor).</summary>
        [KwV79] public void CutBypass() => AS.CutBypass(this);

        /// <summary>
        /// Engine.Actor.CutCommand: Say (CutCommand_Say), Teleport &lt;CutName&gt; (SetLocation2 there; cue at once, also when
        /// no actor has that CutName), SetAmbientSound &lt;sound path&gt;, Destroy, ShadowOn/ShadowOff; anything else is an
        /// error (CutErrorString) that still cues. The error text keeps the original's wording style (no script text).
        /// </summary>
        [KwV79] public virtual bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string sActualCommand = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(sActualCommand, "Say")) return CutCommand_Say(Command, cue, bFastFlag);
            if (EqI(sActualCommand, "Teleport"))
            {
                string targetName = ParseDelimitedString(Command, " ", 2, false);
                var target = FindByCutName(targetName);
                if (target != null)
                {
                    SetLocation2(target.Location);
                    CutCue(cue);
                    return true;
                }
                CutErrorString = "Can't find Teleport location:" + targetName;
                CutCue(cue);
                return false;
            }
            if (EqI(sActualCommand, "SetAmbientSound"))
            {
                string targetName = ParseDelimitedString(Command, " ", 2, false);
                if (XLevel?.GameText == null || !XLevel.GameText.TryGetSound(targetName, out var snd, out _))
                {
                    CutErrorString = "Can't SetAmbientSound. Can't find sound:" + targetName;
                    CutCue(cue);
                    return false;
                }
                AmbientSound = snd;
                CutCue(cue);
                return true;
            }
            if (EqI(sActualCommand, "Destroy"))
            {
                Destroy();
                return true;
            }
            if (EqI(sActualCommand, "ShadowOn")) { bShadowCast = true; CutCue(cue); return true; }
            if (EqI(sActualCommand, "ShadowOff")) { bShadowCast = false; CutCue(cue); return true; }
            CutErrorString = ObjectName + "->CutCommand not supported:" + Command;
            CutCue(cue);
            return false;
        }

        /// <summary>Engine.Actor.CutCue: pass the cue to whoever captured this actor (not to itself).</summary>
        [KwV79] public virtual void Global_CutCue(string cue)
        {
            if (CutNotifyActor != null && CutNotifyActor != this) CutNotifyActor.CutCue(cue);
        }

        /// <summary>Engine.Actor.CutBypass (empty).</summary>
        [KwV79] public virtual void Global_CutBypass() { }

        /// <summary>Engine.Actor.GlobalCutBypass: fire this actor's pending TimedCues now, stop its talk sound.</summary>
        [KwV79] public virtual void GlobalCutBypass()
        {
            foreach (var tc in AllActors<TimedCue>())
                if (tc.CutNotifyActor == this) tc.Timer();
            StopSound(ObjRef.None, SoundSlot.Talk);
        }

        /// <summary>Engine.Actor.CutQuestion: an actor without answers (CutErrorString set, false).</summary>
        [KwV79] public virtual bool CutQuestion(string question)
        {
            CutErrorString = ObjectName + " Doesn't know the answer to the question:" + question;
            return false;
        }

        /// <summary>Engine.Actor.DoCutCueNotify: send the stored cue to the capturing thread, clear it.</summary>
        [KwV79] public virtual void DoCutCueNotify()
        {
            if (CutNotifyActor != null && !string.IsNullOrEmpty(sCutNotifyCue)) CutNotifyActor.CutCue(sCutNotifyCue);
            sCutNotifyCue = "";
        }

        /// <summary>
        /// Engine.Actor.CutCommand_Say: fast → cue at once. Else the line's text (Localize all/ID/HPdialog) and voice
        /// (AllDialog.ID: PlaySound SLOT_Talk, volume 1.4, radius 100000, 2D); the duration = the sound's length, else
        /// Len(text)·0.01 + 3; a TimedCue fires the cue 0.5 s after the line; the subtitle goes to player 1's HUD (with an
        /// IndefiniteText option: no timeout).
        /// </summary>
        [KwV79] public virtual bool CutCommand_Say(string Command, string cue, bool bFastFlag)
        {
            if (bFastFlag)
            {
                CutNotifyActor?.CutCue(cue);
                return true;
            }
            string sSayTextID = ParseDelimitedString(Command, " ", 2, false);
            string sSayText = XLevel != null ? XLevel.Localize("all", sSayTextID, "HPdialog") : "";
            float sndLen;
            if (XLevel?.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + sSayTextID, out var dlgSound, out float dur))
            {
                sndLen = dur;
                // Not the original: Disable3D (KW PlaySound option) is not modelled by the sound event (presentation).
                PlaySound(dlgSound, SoundSlot.Talk, 1.4f, false, 100000f);
            }
            else sndLen = Len(sSayText) * 0.01f + 3.0f;
            bool bIndefiniteText = false;
            for (int i = 0; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(Left(s, Len("IndefiniteText")), "IndefiniteText")) bIndefiniteText = true;
            }
            sSayText = HandleFacialExpression(sSayText, UMath.Ftol(sndLen));
            var tcue = Spawn<TimedCue>();
            if (tcue != null)
            {
                tcue.CutNotifyActor = this;
                tcue.SetupTimer(sndLen + 0.5f, cue);
            }
            Level?.PlayerHarryActor?.HudSetSubtitleText(sSayText, bIndefiniteText ? 0f : sndLen);
            return true;
        }

        /// <summary>
        /// Engine.Actor.DeliverLocalizedDialog (H2.8, Adv7 watchers): the line's text (Localize all/ID/HPdialog, or the
        /// given file) and, with bPlaySound, its voice (AllDialog.ID: PlaySound SLOT_Talk, volume 1.4, radius 10000, 2D);
        /// the duration = the sound's length, else Len(text)·0.01 + 3, replaced by fDisplayDuration when > 0; the subtitle
        /// goes to player 1's HUD; returns the duration.
        /// </summary>
        [KwV79] public virtual float DeliverLocalizedDialog(string dlgId, bool bPlaySound, float fDisplayDuration, string intFileName = "")
        {
            string dlgString = XLevel != null ? XLevel.Localize("all", dlgId, string.IsNullOrEmpty(intFileName) ? "HPdialog" : intFileName) : "";
            float sndLen;
            if (bPlaySound && XLevel?.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + dlgId, out var dlgSound, out float dur))
            {
                sndLen = dur;
                // Not the original: Disable3D (KW PlaySound option) is not modelled by the sound event (presentation).
                PlaySound(dlgSound, SoundSlot.Talk, 1.4f, false, 10000f);
            }
            else sndLen = Len(dlgString) * 0.01f + 3.0f;
            if (fDisplayDuration > 0f) sndLen = fDisplayDuration;
            dlgString = HandleFacialExpression(dlgString, UMath.Ftol(sndLen));
            Level?.PlayerHarryActor?.HudSetSubtitleText(dlgString, sndLen);
            return sndLen;
        }

        /// <summary>Engine.Actor.HandleFacialExpression: a leading "[Mood]" tag starts the pawn's facial animation and is
        /// cut from the text (sndLen is an int parameter in the original).</summary>
        [KwV79] public virtual string HandleFacialExpression(string dlgString, int sndLen, bool bDONTdoFacialAnim = false)
        {
            if (Left(dlgString, 1) == "[")
            {
                int i = InStr(dlgString, "]");
                if (i != -1)
                {
                    if (!bDONTdoFacialAnim && this is Pawn p) p.PlayFacialAnim(ToName(Mid(dlgString, 1, i - 1)), false, 0f, sndLen);
                    dlgString = Mid(dlgString, i + 1);
                }
            }
            return dlgString;
        }

        /// <summary>
        /// Engine.Actor.FancySpawn: spawn at the location (or here), else retry at growing offsets (2.5 uu steps up to 70:
        /// +X, −X, +Y, −Y, −Z, then +Z; only +Z with bZOnly) until one fits.
        /// </summary>
        [KwV79] public virtual Actor FancySpawn(Type Type, Actor SpawnOwner = null, Name SpawnTag = default, Vector SpawnLocation = default, Rotator SpawnRotation = default, bool bZOnly = false)
        {
            if (Type == null) return null;
            var v = SpawnLocation;
            if (v.IsZero()) v = Location;
            for (float r = 0f; r < 70f; r += 2.5f)
            {
                Actor a;
                if (!bZOnly)
                {
                    if ((a = Spawn(Type, SpawnOwner, SpawnTag, v + new Vector(r, 0f, 0f), SpawnRotation)) != null) return a;
                    if ((a = Spawn(Type, SpawnOwner, SpawnTag, v + new Vector(-r, 0f, 0f), SpawnRotation)) != null) return a;
                    if ((a = Spawn(Type, SpawnOwner, SpawnTag, v + new Vector(0f, r, 0f), SpawnRotation)) != null) return a;
                    if ((a = Spawn(Type, SpawnOwner, SpawnTag, v + new Vector(0f, -r, 0f), SpawnRotation)) != null) return a;
                    if ((a = Spawn(Type, SpawnOwner, SpawnTag, v + new Vector(0f, 0f, -r), SpawnRotation)) != null) return a;
                }
                if ((a = Spawn(Type, SpawnOwner, SpawnTag, v + new Vector(0f, 0f, r), SpawnRotation)) != null) return a;
            }
            return null;
        }

        /// <summary>Engine.Actor.cm: a console message to player 1 (debug output; not simulated).</summary>
        [KwV79] public virtual void cm(string S) { }

        /// <summary>
        /// The first actor (list order) whose CutName equals <paramref name="cutName"/> ignoring case — the cut-scene code's
        /// <c>foreach AllActors(class'Actor', A) if (A.CutName ~= name) break;</c> (None when none matches).
        /// </summary>
        [KwV79] public Actor FindByCutName(string cutName)
        {
            if (XLevel == null) return null;
            foreach (var a in XLevel.AllActors<Actor>())
                if (EqI(a.CutName, cutName)) return a;
            return null;
        }
    }

    /// <summary>
    /// Hand port of Engine.TimedCue (HP2): a hidden timer actor that sends its cue to the actor that spawned it
    /// (CutNotifyActor) after a delay, once, then destroys itself.
    /// </summary>
    [KwV79]
    public partial class TimedCue : Actor
    {
        public bool bAlreadyDestroyed;

        public TimedCue() { bHidden = true; } // Engine.TimedCue.default.bHidden

        /// <summary>Engine.TimedCue.Timer.</summary>
        public override void Global_Timer()
        {
            if (bAlreadyDestroyed) return;
            DoCutCueNotify();
            bAlreadyDestroyed = true;
            Destroy();
        }

        /// <summary>Engine.TimedCue.SetupTimer: ≤ 0.01 s fires at once.</summary>
        public virtual void SetupTimer(float Delay, string cue)
        {
            sCutNotifyCue = cue ?? "";
            if (Delay <= 0.01f) { Timer(); return; }
            SetTimer(Delay, false);
        }
    }

    /// <summary>Hand port of Engine.TurnToController (HP2): keeps its owner pawn's desired yaw on its TurnTo target.</summary>
    [KwV79]
    public partial class TurnToController : Info
    {
        /// <summary>Engine.TurnToController.Init.</summary>
        public virtual void Init(Pawn Parent) => SetOwner(Parent);

        /// <summary>Engine.TurnToController.Tick.</summary>
        public override void Global_Tick(float dtime)
        {
            if (Owner is Pawn p && p.TurnTo_TargetActor != null)
                p.DesiredRotation.Yaw = (p.TurnTo_TargetActor.Location - p.Location).Rotation().Yaw;
        }
    }

    /// <summary>
    /// The HP2 spline following that Engine.Pawn's functions use (FollowSplinePath, the spline bypass, stateSplinePause):
    /// it needs HP2's Engine.InterpolationManager/SplineManager/InterpolationPoint, which HP.Game.HP2 ports (HP1 has its own
    /// InterpolationManager port, untouched). Attached per world by the HP2 level loader (<see cref="World.KwSplines"/>).
    /// </summary>
    [KwV79]
    public interface IKwV79Splines
    {
        /// <summary>Engine.Pawn.FollowSplinePath.</summary>
        void FollowSplinePath(Pawn p, Name PathTagName, float Speed, float Accel, Name StartPointName, Name EndPointName, bool bSnapToStartLoc, enumMoveType MoveType, bool bDontAlignAlongPath, float Time);
        /// <summary>The spline part of Engine.Pawn.GlobalCutBypass (jump to DestSplinePoint and finish).</summary>
        void BypassSpline(Pawn p);
        /// <summary>CutCommand_FollowSpline with bFastFlag: put the pawn on the named point; true when found.</summary>
        bool PlaceOnPoint(Pawn p, Name pointName);
        /// <summary>State code of Engine.Pawn.stateSplinePause (returns the next pc as sim-core §5).</summary>
        int SplinePauseCode(Pawn p, int pc);
    }

    public partial class PlayerPawn
    {
        /// <summary>
        /// Engine.HUD.SetSubtitleText on player 1's HUD (<c>Level.PlayerHarryActor.myHUD.SetSubtitleText</c>). HP.Sim does not
        /// model the HUD; HP2's harry forwards to its HPHud. Port seam, not an original function.
        /// </summary>
        [KwV79] public virtual void HudSetSubtitleText(string Text, float Duration) { }
    }

    public partial class Pawn
    {
        public partial class PawnState
        {
            [KwV79] public virtual void DoneWithMoveTo(Pawn self) { if (Super is PawnState s) s.DoneWithMoveTo(self); else self.Global_DoneWithMoveTo(); }
            [KwV79] public virtual void OnEvent(Pawn self, Name EventName) { if (Super is PawnState s) s.OnEvent(self, EventName); else self.Global_OnEvent(EventName); }
            [KwV79] public virtual bool ShouldPlayIdleOnRelease(Pawn self) => Super is PawnState s ? s.ShouldPlayIdleOnRelease(self) : self.Global_ShouldPlayIdleOnRelease();
        }

        PawnState PSv79 => (PawnState)StateNode;
        /// <summary>Engine.Pawn.DoneWithMoveTo (state-dispatched; empty globally).</summary>
        [KwV79] public void DoneWithMoveTo() => PSv79.DoneWithMoveTo(this);
        [KwV79] public virtual void Global_DoneWithMoveTo() { }
        /// <summary>Engine.Pawn.OnEvent (state-dispatched; nothing for 'ActionDone' in Pawn).</summary>
        [KwV79] public void OnEvent(Name EventName) => PSv79.OnEvent(this, EventName);
        [KwV79] public virtual void Global_OnEvent(Name EventName) { }
        /// <summary>ShouldPlayIdleOnRelease (state-dispatched; declared globally by hgame.HPawn, overridden in
        /// Engine.Pawn.patrolFollowSpline). Pawn's global body: false (no Engine pawn plays idle on release).</summary>
        [KwV79] public bool ShouldPlayIdleOnRelease() => PSv79.ShouldPlayIdleOnRelease(this);
        [KwV79] public virtual bool Global_ShouldPlayIdleOnRelease() => false;

        /// <summary>
        /// Engine.Pawn.PlayFacialAnim: maps a mood name to a brow animation and plays it on the facial channel. Not the
        /// original: the facial/eye-blink/head-look channels (cFacialAnimChannel etc.) are presentation-only here and are not
        /// spawned in the simulation (**uncertain** whether their blinking draws from the shared RNG).
        /// </summary>
        [KwV79] public virtual void PlayFacialAnim(Name AnimName, bool bDefaultAnim, float TweenTime, float HoldTime) { }

        // ---- move-to / turn-to (Engine.Pawn, v79) ----

        /// <summary>Engine.Pawn.DoMoveTo: up to five destinations (a zero vector ends the list), state stateMovingToLoc.</summary>
        [KwV79] public virtual void DoMoveTo(Vector v0, bool in_bSnapToLocIfYouDontMakeIt = false, float Speed = 0f, Vector v1 = default, Vector v2 = default, Vector v3 = default, Vector v4 = default)
        {
            GotoState("stateMovingToLoc");
            vMoveToLoc[0] = v0; vMoveToLoc[1] = v1; vMoveToLoc[2] = v2; vMoveToLoc[3] = v3; vMoveToLoc[4] = v4;
            fMoveToSpeed = Speed;
            MoveToLocIdx = 0;
            bSnapToLocIfYouDontMakeIt = in_bSnapToLocIfYouDontMakeIt;
        }

        /// <summary>Engine.Pawn.DoWalkTo.</summary>
        [KwV79] public virtual void DoWalkTo(Vector v0, bool in_bSnapToLocIfYouDontMakeIt = false, float Speed = 0f, Vector v1 = default, Vector v2 = default, Vector v3 = default, Vector v4 = default)
        {
            bDoingWalk = true;
            DoMoveTo(v0, in_bSnapToLocIfYouDontMakeIt, Speed, v1, v2, v3, v4);
        }

        /// <summary>Engine.Pawn.DoRunTo.</summary>
        [KwV79] public virtual void DoRunTo(Vector v0, bool in_bSnapToLocIfYouDontMakeIt = false, float Speed = 0f, Vector v1 = default, Vector v2 = default, Vector v3 = default, Vector v4 = default)
        {
            bDoingWalk = false;
            DoMoveTo(v0, in_bSnapToLocIfYouDontMakeIt, Speed, v1, v2, v3, v4);
        }

        /// <summary>Engine.Pawn.DoTurnTo: optional snap of the yaw, then stateTurningTo (or a permanent TurnToController).</summary>
        [KwV79] public virtual void DoTurnTo(Actor A, bool bDoSnap = false, bool bFollowActor = false, bool bFollowActorPermanent = false, bool in_bSendQWhenDone = false)
        {
            if (bDoSnap && A != null)
            {
                var r = Rotation;
                r.Yaw = (A.Location - Location).Rotation().Yaw;
                SetRotation(r);
                DesiredRotation = r;
            }
            TurnTo_TargetActor = A;
            bTurnTo_FollowActor = bFollowActor;
            bSendQWhenDone = in_bSendQWhenDone;
            if (bFollowActorPermanent) MakeTurnToPermanentController();
            else GotoState("stateTurningTo");
        }

        /// <summary>Engine.Pawn.MakeTurnToPermanentController.</summary>
        [KwV79] public virtual void MakeTurnToPermanentController()
        {
            var a = Spawn<TurnToController>();
            a?.Init(this);
        }

        /// <summary>Engine.Pawn.DestroyTurnToPermanentController.</summary>
        [KwV79] public virtual void DestroyTurnToPermanentController()
        {
            foreach (var a in AllActors<TurnToController>())
                if (a.Owner == this) a.Destroy();
        }

        /// <summary>Engine.Pawn.PlayIdleAnim.</summary>
        [KwV79] public virtual void PlayIdleAnim() => LoopAnim(IdleAnimName, 1f, 0.75f);

        /// <summary>Engine.Pawn.MovingToInit: walk or run speed (the move's own speed scales the animation), loop the anim.</summary>
        [KwV79] public virtual void MovingToInit()
        {
            float AnimScale = 1.0f;
            Name AnimName;
            if (bDoingWalk)
            {
                if (fMoveToSpeed != 0f)
                {
                    GroundSpeed = fMoveToSpeed;
                    if (GroundWalkSpeed != 0f) AnimScale = fMoveToSpeed / GroundWalkSpeed;
                }
                else if (GroundWalkSpeed != 0f) GroundSpeed = GroundWalkSpeed;
                AnimName = WalkAnimName;
            }
            else
            {
                if (fMoveToSpeed != 0f)
                {
                    GroundSpeed = fMoveToSpeed;
                    if (GroundRunSpeed != 0f) AnimScale = fMoveToSpeed / GroundRunSpeed;
                }
                else if (GroundRunSpeed != 0f) GroundSpeed = GroundRunSpeed;
                AnimName = RunAnimName;
            }
            AirSpeed = GroundSpeed;
            LoopAnim(AnimName, AnimScale, 1.0f);
        }

        /// <summary>Engine.Pawn.RestoreNormalMovementSpeed.</summary>
        [KwV79] public virtual void RestoreNormalMovementSpeed()
        {
            if (GroundRunSpeed != 0f) GroundSpeed = GroundRunSpeed;
        }

        /// <summary>Engine.Pawn.DestroyControllers: drop the spline manager.</summary>
        [KwV79] public virtual void DestroyControllers()
        {
            if (SplineManager != null)
            {
                TickParent = null;
                SplineManager.SetOwner(null);
                SplineManager.Destroy();
                SplineManager = null;
                IPSpeed = 0f;
            }
        }

        /// <summary>Engine.Pawn.GlobalCutBypass: a running spline jumps to its destination point, then Actor's bypass.</summary>
        public override void GlobalCutBypass()
        {
            if (SplineManager != null && !DestSplinePoint.IsNone) XLevel?.KwSplines?.BypassSpline(this);
            base.GlobalCutBypass();
        }

        /// <summary>Engine.Pawn.FollowSplinePath (through the world's HP2 spline support).</summary>
        [KwV79] public virtual void FollowSplinePath(Name PathTagName = default, float Speed = 0f, float Accel = 0f, Name StartPointName = default, Name EndPointName = default, bool bSnapToStartLoc = false, enumMoveType MoveType = enumMoveType.MOVE_TYPE_LINEAR, bool bDontAlignAlongPath = false, float Time = 0f)
            => XLevel?.KwSplines?.FollowSplinePath(this, PathTagName, Speed, Accel, StartPointName, EndPointName, bSnapToStartLoc, MoveType, bDontAlignAlongPath, Time);

        // ---- Engine.Pawn.CutCommand ----

        /// <summary>
        /// Engine.Pawn.CutCommand: WalkTo/RunTo, SetIdle, ReallySetIdle, Animate, Face/TurnTo, StopTurnToFollowing,
        /// SetRotateRate, AttachActorToBone, UnAttachActor, Talk, PlayFacialAnim, FacialAnimsOff/On (channels not modelled:
        /// Accessed None in effect), FollowSpline, PlayMusic, DestroyControllers; else Actor's.
        /// </summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "WalkTo")) return CutCommand_WalkTo(Command, cue, bFastFlag, false);
            if (EqI(c, "SetIdle"))
            {
                IdleAnimName = ToName(ParseDelimitedString(Command, " ", 2, false));
                CutCue(cue);
                return true;
            }
            if (EqI(c, "ReallySetIdle"))
            {
                IdleAnimName = ToName(ParseDelimitedString(Command, " ", 2, false));
                LoopAnim(IdleAnimName);
                CutCue(cue);
                return true;
            }
            if (EqI(c, "Animate")) return CutCommand_Animate(Command, cue, bFastFlag);
            if (EqI(c, "RunTo")) return CutCommand_WalkTo(Command, cue, bFastFlag, true);
            if (EqI(c, "Face") || EqI(c, "TurnTo")) return CutCommand_TurnTo(Command, cue, bFastFlag);
            if (EqI(c, "StopTurnToFollowing"))
            {
                DestroyTurnToPermanentController();
                CutCue(cue);
                return true;
            }
            if (EqI(c, "SetRotateRate"))
            {
                // float / 360 * 65536 assigned to an int component (truncation); no cue, as the original.
                RotationRate.Yaw = UMath.Ftol(ToFloat(ParseDelimitedString(Command, " ", 2, false)) / 360f * 65536f);
                return true;
            }
            if (EqI(c, "AttachActorToBone")) return CutCommand_AttachActorToBone(Command, cue, bFastFlag);
            if (EqI(c, "UnAttachActor")) return CutCommand_UnAttachActor(Command, cue, bFastFlag);
            if (EqI(c, "Talk")) return CutCommand_Talk(Command, cue, bFastFlag);
            if (EqI(c, "PlayFacialAnim")) return CutCommand_PlayFacialAnim(Command, cue, bFastFlag);
            if (EqI(c, "FacialAnimsOff") || EqI(c, "FacialAnimsOn"))
            {
                // The channel actors are not modelled (PlayFacialAnim): the original's field writes on them have no
                // simulation effect.
                CutCue(cue);
                return true;
            }
            if (EqI(c, "FollowSpline")) return CutCommand_FollowSpline(Command, cue, bFastFlag);
            if (EqI(c, "PlayMusic")) return CutCommand_PlayMusic(Command, cue, bFastFlag);
            if (EqI(c, "DestroyControllers"))
            {
                DestroyControllers();
                CutCue(cue);
                return true;
            }
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>Engine.Pawn.CutCommand_PlayMusic: PlayMusic &lt;song&gt; [fade=t] or StopMusic (StopAllMusic).</summary>
        [KwV79] public virtual bool CutCommand_PlayMusic(string Command, string cue, bool bFastFlag)
        {
            float fadetime = 1.0f;
            int i = 2;
            string Song = ParseDelimitedString(Command, " ", i, false);
            for (i = 3; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(Left(s, Len("fade=")), "fade=")) fadetime = ToFloat(Mid(s, Len("fade=")));
            }
            if (EqI(Song, "StopMusic")) StopAllMusic(fadetime);
            else PlayMusic(Song, fadetime);
            CutCue(cue);
            return true;
        }

        /// <summary>Engine.Pawn.CutCommand_PlayFacialAnim (channels not modelled, see PlayFacialAnim).</summary>
        [KwV79] public virtual bool CutCommand_PlayFacialAnim(string Command, string cue, bool bFastFlag)
        {
            var AnimName = ToName(ParseDelimitedString(Command, " ", 2, false));
            if (AnimName == "Default") AnimName = Name.None;
            if (bFastFlag) { CutCue(cue); return true; }
            float TweenTime = 0f, HoldTime = 0f;
            bool bDefaultAnim = false;
            for (int i = 3; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(Left(s, Len("TweenTime=")), "TweenTime=")) TweenTime = ToFloat(Mid(s, Len("TweenTime=")));
                else if (EqI(Left(s, Len("HoldTime=")), "HoldTime=")) HoldTime = ToFloat(Mid(s, Len("HoldTime=")));
                else if (EqI(s, "default")) bDefaultAnim = true;
            }
            PlayFacialAnim(AnimName, bDefaultAnim, TweenTime, HoldTime);
            CutCue(cue);
            return true;
        }

        /// <summary>Engine.Pawn.CutCommand_Talk: STARTANIM=/LOOPANIM=/ENDANIM= options, then Say and state DoingTalk.</summary>
        [KwV79] public virtual bool CutCommand_Talk(string Command, string cue, bool bFastFlag)
        {
            if (bFastFlag) { CutCue(cue); return true; }
            for (int i = 0; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(Left(s, Len("STARTANIM=")), "STARTANIM="))
                {
                    var n = StringToAnimName(Mid(s, Len("STARTANIM=")));
                    if (!n.IsNone) TalkStartAnimName = n;
                }
                else if (EqI(Left(s, Len("LOOPANIM=")), "LOOPANIM="))
                {
                    var n = StringToAnimName(Mid(s, Len("LOOPANIM=")));
                    if (!n.IsNone) TalkLoopAnimName = n;
                }
                if (EqI(Left(s, Len("ENDANIM=")), "ENDANIM="))
                {
                    var n = StringToAnimName(Mid(s, Len("ENDANIM=")));
                    if (!n.IsNone) TalkEndAnimName = n;
                }
            }
            if (CutCommand_Say(Command, cue, bFastFlag))
            {
                GotoState("DoingTalk");
                return true;
            }
            return false;
        }

        /// <summary>
        /// Engine.Pawn.CutCommand_WalkTo: up to five CutName destinations (the arguments before the first "x=y" option),
        /// speed=; fast → SetLocation2 at the last one; else DoRunTo/DoWalkTo (snap if not made) and cue on arrival.
        /// </summary>
        [KwV79] public virtual bool CutCommand_WalkTo(string Command, string cue, bool bFastFlag, bool bRun = false)
        {
            var v = new Vector[5];
            float Speed = 0f;
            int count = 0, i = 2;
            Actor a = null;
            while (true)
            {
                string sCutName = ParseDelimitedString(Command, " ", i, false);
                if (InStr(sCutName, "=") != -1 || sCutName == "") break;
                a = FindByCutName(sCutName);
                if (a == null)
                {
                    CutErrorString = "No actor with CutName '" + sCutName + "'";
                    CutNotifyActor?.CutCue(cue);
                    return false;
                }
                if (count >= 5)
                {
                    CutErrorString = "Too many runto/walkto locations.";
                    CutNotifyActor?.CutCue(cue);
                    return false;
                }
                v[count] = a.Location;
                count++;
                i++;
            }
            if (count == 0)
            {
                CutErrorString = "No runto/walkto locations defined.";
                CutNotifyActor?.CutCue(cue);
                return false;
            }
            for (; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(Left(s, 6), "speed=")) Speed = ToFloat(Mid(s, 6));
            }
            if (bFastFlag)
            {
                SetLocation2(v[count - 1]);
                CutNotifyActor?.CutCue(cue);
                return true;
            }
            if (a != null)
            {
                if (bRun) DoRunTo(v[0], true, Speed, v[1], v[2], v[3], v[4]);
                else DoWalkTo(v[0], true, Speed, v[1], v[2], v[3], v[4]);
                sCutNotifyCue = cue;
            }
            return true;
        }

        /// <summary>
        /// Engine.Pawn.CutCommand_TurnTo: Face snaps (cue at once), TurnTo turns (cue when done) unless Follow/
        /// FollowPermanent (keep facing; cue at once); rate= sets the yaw rotation rate (degrees per second).
        /// </summary>
        [KwV79] public virtual bool CutCommand_TurnTo(string Command, string cue, bool bFastFlag)
        {
            bool bDoSnap = EqI(ParseDelimitedString(Command, " ", 1, false), "Face");
            string sCutName = ParseDelimitedString(Command, " ", 2, false);
            var a = FindByCutName(sCutName);
            if (a == null)
            {
                CutErrorString = "No Actor with CutName '" + sCutName + "'";
                CutNotifyActor?.CutCue(cue);
                return false;
            }
            if (bFastFlag)
            {
                var r = Rotation;
                r.Yaw = (a.Location - Location).Rotation().Yaw;
                r.Pitch = 0;
                SetRotation(r);
                DesiredRotation = r;
                CutNotifyActor?.CutCue(cue);
                return true;
            }
            bool bDoFollow = false, bDoFollowPermanent = false;
            for (int i = 3; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(s, "Follow")) bDoFollow = true;
                if (EqI(s, "FollowPermanent")) { bDoFollow = true; bDoFollowPermanent = true; }
                else if (EqI(Left(s, 5), "rate=")) RotationRate.Yaw = UMath.Ftol(ToFloat(Mid(s, 5)) / 360f * 65536f);
            }
            bool bSendQ = !bDoSnap && !bDoFollow;
            if (bDoFollow || !bDoSnap) DoTurnTo(a, bDoSnap, bDoFollow, bDoFollowPermanent, bSendQ);
            else
            {
                var r = Rotation;
                r.Yaw = (a.Location - Location).Rotation().Yaw;
                SetRotation(r);
                DesiredRotation = r;
            }
            if (bSendQ) sCutNotifyCue = cue;
            else CutNotifyActor?.CutCue(cue);
            return true;
        }

        /// <summary>
        /// Engine.Pawn.CutCommand_Animate: loop / rate= / tween= / bone= options; a looping or partial-body anim cues at
        /// once, a one-shot plays in state DoingCutAnimate and cues when finished; an unknown anim cues with an error.
        /// </summary>
        [KwV79] public virtual bool CutCommand_Animate(string Command, string cue, bool bFastFlag)
        {
            if (bFastFlag) { CutCue(cue); return true; }
            string sAnimName = ParseDelimitedString(Command, " ", 2, false);
            var AnimName = StringToAnimName(sAnimName);
            if (!AnimName.IsNone) CutAnimName = AnimName;
            bCutAnimLoop = false;
            fCutAnimRate = 1.0f;
            fCutAnimTween = 1.0f;
            nCutAnimBone = Name.None;
            for (int i = 0; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(Left(s, Len("LOOP")), "LOOP")) bCutAnimLoop = true;
                else if (EqI(Left(s, Len("rate=")), "rate=")) fCutAnimRate = ToFloat(Mid(s, Len("rate=")));
                else if (EqI(Left(s, Len("tween=")), "tween=")) fCutAnimTween = ToFloat(Mid(s, Len("tween=")));
                else if (EqI(Left(s, Len("bone=")), "bone=")) nCutAnimBone = ToName(Mid(s, Len("bone=")));
            }
            if (!AnimName.IsNone)
            {
                if (bCutAnimLoop)
                {
                    if (nCutAnimBone.IsNone) LoopAnim(CutAnimName, fCutAnimRate, fCutAnimTween);
                    else LoopAnim(CutAnimName, fCutAnimRate, fCutAnimTween, 0f, EAnimType.AT_Combine, nCutAnimBone);
                    CutCue(cue);
                    return true;
                }
                if (!nCutAnimBone.IsNone)
                {
                    PlayAnim(CutAnimName, fCutAnimRate, fCutAnimTween, EAnimType.AT_Combine, nCutAnimBone);
                    CutCue(cue);
                    return true;
                }
                sCutNotifyCue = cue;
                GotoState("DoingCutAnimate");
                return true;
            }
            CutCue(cue);
            CutErrorString = "Cant find Animation named:" + sAnimName;
            return false;
        }

        /// <summary>Engine.Pawn.CutCommand_AttachActorToBone: owner = this, weapon bone or AttachToOwner (H2.8: the bone
        /// trailer, physTrailerKwV79), no collision.</summary>
        [KwV79] public virtual bool CutCommand_AttachActorToBone(string Command, string cue, bool bFastFlag)
        {
            string s = ParseDelimitedString(Command, " ", 2, false);
            var a = FindByCutName(s);
            if (a == null)
            {
                CutErrorString = "No Actor with CutName '" + s + "'";
                CutCue(cue);
                return false;
            }
            s = ParseDelimitedString(Command, " ", 3, false);
            if (s == "")
            {
                CutErrorString = "No Bone name specified";
                CutCue(cue);
                return false;
            }
            var BoneName = ToName(s);
            a.SetOwner(this);
            if (BoneName == "Weapon") AttachActorToWeaponBone(a);
            else a.AttachToOwner(BoneName);
            a.SetCollision(false, false, false);
            CutCue(cue);
            return true;
        }

        /// <summary>Engine.Pawn.AttachActorToWeaponBone (empty; HPawn overrides).</summary>
        [KwV79] public virtual void AttachActorToWeaponBone(Actor A) { }
        /// <summary>Engine.Pawn.UnAttachActorFromWeaponBone (empty; HPawn overrides).</summary>
        [KwV79] public virtual void UnAttachActorFromWeaponBone() { }

        /// <summary>Engine.Pawn.CutCommand_UnAttachActor: drop it (falling, pushed away and up at 75 uu/s).</summary>
        [KwV79] public virtual bool CutCommand_UnAttachActor(string Command, string cue, bool bFastFlag)
        {
            string s = ParseDelimitedString(Command, " ", 2, false);
            var a = FindByCutName(s);
            if (a == null)
            {
                CutErrorString = "No Actor with CutName '" + s + "'";
                CutCue(cue);
                return false;
            }
            a.SetPhysics(EPhysics.PHYS_Falling);
            a.AnimBone = 0;
            a.SetCollision(bCollideActors, a.bBlockActors, a.bBlockPlayers);
            a.bCollideWorld = true;
            var d = a.Location - Location;
            a.Velocity = (Normal(new Vector(d.X, d.Y, 0f)) + new Vector(0f, 0f, 1.5f)) * 75f;
            a.SetOwner(null);
            UnAttachActorFromWeaponBone();
            CutCue(cue);
            return true;
        }

        /// <summary>
        /// Engine.Pawn.CutCommand_FollowSpline: &lt;path tag&gt; start=/dest= (CutNames of InterpolationPoints) speed=/time=/
        /// accel=, EaseFrom/EaseTo/EaseBetween, Align. With a dest point the cue waits for the arrival; fast → placed on it.
        /// </summary>
        [KwV79] public virtual bool CutCommand_FollowSpline(string Command, string cue, bool bFastFlag)
        {
            var MoveType = enumMoveType.MOVE_TYPE_LINEAR;
            var SplineTag = ToName(ParseDelimitedString(Command, " ", 2, false));
            Name StartActorName = Name.None, DestActorName = Name.None;
            float Speed = 0f, Time = 0f, Accel = 0f;
            bool bAlign = false;
            for (int i = 3; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (EqI(Left(s, Len("start=")), "start="))
                {
                    s = Mid(s, Len("start="));
                    var a = FindByCutName(s);
                    if (a == null) { CutErrorString = "No Actor with CutName '" + s + "'"; CutNotifyActor?.CutCue(cue); return false; }
                    StartActorName = a.ObjectName;
                }
                else if (EqI(Left(s, 5), "dest="))
                {
                    s = Mid(s, 5);
                    var a = FindByCutName(s);
                    if (a == null) { CutErrorString = "No Actor with CutName '" + s + "'"; CutNotifyActor?.CutCue(cue); return false; }
                    DestActorName = a.ObjectName;
                }
                else if (EqI(Left(s, Len("speed=")), "speed=")) Speed = ToFloat(Mid(s, Len("speed=")));
                else if (EqI(Left(s, Len("time=")), "time=")) Time = ToFloat(Mid(s, Len("time=")));
                else if (EqI(Left(s, Len("accel=")), "accel=")) Accel = ToFloat(Mid(s, Len("accel=")));
                else if (EqI(s, "EaseFrom")) MoveType = enumMoveType.MOVE_TYPE_EASE_FROM;
                else if (EqI(s, "EaseTo")) MoveType = enumMoveType.MOVE_TYPE_EASE_TO;
                else if (EqI(s, "EaseBetween")) MoveType = enumMoveType.MOVE_TYPE_EASE_FROM_AND_TO;
                else if (EqI(s, "Align")) bAlign = true;
            }
            if (DestActorName.IsNone && Time != 0f) Time = 0f;
            if (bFastFlag)
            {
                if (!DestActorName.IsNone && XLevel?.KwSplines != null && XLevel.KwSplines.PlaceOnPoint(this, DestActorName))
                    CutNotifyActor?.CutCue(cue);
            }
            else FollowSplinePath(SplineTag, Speed, Accel, StartActorName, DestActorName, false, MoveType, !bAlign, Time);
            if (!DestActorName.IsNone) sCutNotifyCue = cue;
            else CutNotifyActor?.CutCue(cue);
            return true;
        }

        // ---- states (Engine.Pawn, v79) ----

        /// <summary>state Engine.Pawn.stateInactive (empty; where a pawn waits after a scripted move).</summary>
        [KwV79, State] public class stateInactive : PawnState { }

        /// <summary>state Engine.Pawn.stateMovingToLoc: MoveTo each destination in turn (snapping if not reached).</summary>
        [KwV79, State]
        public class stateMovingToLoc : PawnState
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>Engine.Pawn.stateMovingToLoc.EndState.</summary>
            public override void EndState(Actor a)
            {
                var self = (Pawn)a;
                if (self.bDoingWalk)
                {
                    self.RestoreNormalMovementSpeed();
                    self.bDoingWalk = false;
                }
                self.bNoZoneFriction = false;
            }

            /// <summary>Engine.Pawn.stateMovingToLoc.CutBypass: jump to the last destination and finish.</summary>
            public override void CutBypass(Actor a)
            {
                var self = (Pawn)a;
                while (self.MoveToLocIdx < 5 && !self.vMoveToLoc[self.MoveToLocIdx].IsZero()) self.MoveToLocIdx++;
                self.MoveToLocIdx--;
                if (self.MoveToLocIdx >= 0) self.SetLocation2(self.vMoveToLoc[self.MoveToLocIdx]);
                self.DoneWithMoveTo();
                self.DesiredRotation.Pitch = 0;
            }

            /// <summary>Engine.Pawn.stateMovingToLoc.DoneWithMoveTo: stop, idle, stateInactive, cue.</summary>
            public override void DoneWithMoveTo(Pawn self)
            {
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                self.AirSpeed = 0f;
                self.LoopAnim(self.IdleAnimName, 1.0f, 1.0f);
                if (self.bDoingWalk) self.RestoreNormalMovementSpeed();
                self.bDoingWalk = false;
                self.GotoState("stateInactive");
                self.OnEvent("ActionDone");
                self.DoCutCueNotify();
            }

            public override int Code(Actor a, int pc)
            {
                var self = (Pawn)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.bNoZoneFriction = true;
                        self.MovingToInit();
                        goto case 1;
                    case 1: // Loop:
                        self.MoveTo(self.vMoveToLoc[self.MoveToLocIdx]);
                        return 100;
                    case 100:
                    {
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        var v = self.vMoveToLoc[self.MoveToLocIdx];
                        if (self.bSnapToLocIfYouDontMakeIt && VSize2D(self.Location - v) > 16f) self.SetLocation2(v);
                        self.MoveToLocIdx++;
                        if (self.MoveToLocIdx < 5 && !self.vMoveToLoc[self.MoveToLocIdx].IsZero()) goto case 1;
                        self.DoneWithMoveTo();
                        return Stop;
                    }
                }
                return Stop;
            }
        }

        /// <summary>state Engine.Pawn.stateTurningTo: TurnToward the target (repeatedly while following), then cue.</summary>
        [KwV79, State]
        public class stateTurningTo : PawnState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Engine.Pawn.stateTurningTo.CutBypass: face the target now.</summary>
            public override void CutBypass(Actor a)
            {
                var self = (Pawn)a;
                if (self.TurnTo_TargetActor != null)
                {
                    var r = (self.TurnTo_TargetActor.Location - self.Location).Rotation();
                    r.Pitch = 0;
                    self.SetRotation(r);
                }
                if (self.bSendQWhenDone) self.DoCutCueNotify();
                self.OnEvent("ActionDone");
            }

            public override int Code(Actor a, int pc)
            {
                var self = (Pawn)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.MoveTarget = null;
                        // Not the original: a None target would loop forever (TurnToward returns at once); stop instead.
                        if (self.TurnTo_TargetActor == null) return Stop;
                        self.TurnToward(self.TurnTo_TargetActor);
                        return 100;
                    case 100:
                        if (self.bTurnTo_FollowActor) goto case 0;
                        if (self.bSendQWhenDone) self.DoCutCueNotify();
                        self.OnEvent("ActionDone");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Engine.Pawn.DoingTalk: talk start anim, then the talk loop (or idle) until the line's cue.</summary>
        [KwV79, State]
        public class DoingTalk : PawnState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Engine.Pawn.DoingTalk.CutCue: play the talk end anim, then pass the cue on.</summary>
            public override void CutCue(Actor a, string cue)
            {
                var self = (Pawn)a;
                if (!self.TalkEndAnimName.IsNone) self.PlayAnim(self.TalkEndAnimName, 1f, 0.75f, EAnimType.AT_Combine);
                base.CutCue(a, cue);
            }

            /// <summary>Engine.Pawn.DoingTalk.AnimEnd: back to idle after the end anim.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (Pawn)a;
                if (self.AnimSequence == self.TalkEndAnimName) self.PlayIdleAnim();
            }

            public override int Code(Actor a, int pc)
            {
                var self = (Pawn)a;
                switch (pc)
                {
                    case 0:
                        if (!self.TalkStartAnimName.IsNone)
                        {
                            self.PlayAnim(self.TalkStartAnimName, 1f, 0.75f, EAnimType.AT_Combine);
                            self.FinishAnim();
                            return 100;
                        }
                        goto case 100;
                    case 100:
                        if (!self.TalkLoopAnimName.IsNone) self.LoopAnim(self.TalkLoopAnimName, 1f, 0.75f, 0f, EAnimType.AT_Combine);
                        else self.PlayIdleAnim();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Engine.Pawn.DoingCutAnimate: play the one-shot (cue when done) or start the loop (cue at once).</summary>
        [KwV79, State]
        public class DoingCutAnimate : PawnState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Engine.Pawn.DoingCutAnimate.CutBypass.</summary>
            public override void CutBypass(Actor a)
            {
                var self = (Pawn)a;
                if (!self.bCutAnimLoop) self.PlayIdleAnim();
                self.DoCutCueNotify();
                self.GotoState("stateInactive");
            }

            public override int Code(Actor a, int pc)
            {
                var self = (Pawn)a;
                switch (pc)
                {
                    case 0:
                        if (self.CutAnimName.IsNone) goto case 200;
                        if (!self.bCutAnimLoop)
                        {
                            if (self.nCutAnimBone.IsNone) self.PlayAnim(self.CutAnimName, self.fCutAnimRate, self.fCutAnimTween);
                            else self.PlayAnim(self.CutAnimName, self.fCutAnimRate, self.fCutAnimTween, EAnimType.AT_Combine, self.nCutAnimBone);
                            self.FinishAnim();
                            return 100;
                        }
                        self.DoCutCueNotify();
                        if (self.nCutAnimBone.IsNone) self.LoopAnim(self.CutAnimName, self.fCutAnimRate, self.fCutAnimTween);
                        else self.LoopAnim(self.CutAnimName, self.fCutAnimRate, self.fCutAnimTween, 0f, EAnimType.AT_Combine, self.nCutAnimBone);
                        goto case 200;
                    case 100:
                        self.DoCutCueNotify();
                        goto case 200;
                    case 200:
                        if (!self.bCutAnimLoop) self.PlayIdleAnim();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Engine.Pawn.stateSplinePause: pause at a spline point (look direction, pause anim), then go on.</summary>
        [KwV79, State]
        public class stateSplinePause : PawnState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Pawn)a;
                var s = self.XLevel?.KwSplines;
                return s != null ? s.SplinePauseCode(self, pc) : Stop;
            }
        }

        /// <summary>state Engine.Pawn.patrolFollowSpline: follow the stored spline path.</summary>
        [KwV79, State]
        public class patrolFollowSpline : PawnState
        {
            static readonly string[] _labels = { "Begin", "Begin_ParmsSet" };
            public override string[] Labels => _labels;

            public override bool ShouldPlayIdleOnRelease(Pawn self) => false;

            /// <summary>Engine.Pawn.patrolFollowSpline.EndState: drop the spline manager.</summary>
            public override void EndState(Actor a)
            {
                var self = (Pawn)a;
                if (self.SplineManager != null)
                {
                    self.SplineManager.Destroy();
                    self.SplineManager = null;
                    self.IPSpeed = 0f;
                }
            }

            public override int Code(Actor a, int pc)
            {
                var self = (Pawn)a;
                if (pc == 0) self.FollowSplinePath(self.SplinePathName, self.SplineSpeed, 0f, self.FirstSplinePoint, self.DestSplinePoint);
                return Stop;
            }
        }
    }
}
