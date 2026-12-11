using System;
using System.Reflection;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using MoveType = HP.Game.HP3.Core.Object.enumMoveType;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.3: the cut-scene side of kwGame.KWPawn (work/hp3/src/kwGame/KWPawn.uc) — possession hooks (Pre/PostCutPossess,
    /// Pre/PostCutUnPossess), the OnExit commands (OnCutExitCommand), fly-to delegates (DoFlyTo/DoFlyTo_Actor,
    /// OnFlyToDone, DestroyDelegates), SnapRotToActor, the idle animation name and the cut-scene animation stand-ins.
    /// Head look (HeadLookManager bone control) is presentation: recorded, not simulated.
    /// </summary>
    public partial class KWPawn
    {
        public virtual void Global_PreCutPossess() { }
        public virtual void PostCutPossess() { }
        /// <summary>KWPawn.PreCutUnPossess: DestroyDelegates.</summary>
        public virtual void PreCutUnPossess() => DestroyDelegates();
        public virtual void Global_PostCutUnPossess() { }

        /// <summary>KWPawn.SnapRotToActor: face the actor at once (walking: yaw only); the controller turns too.</summary>
        public virtual void SnapRotToActor(Actor aDest)
        {
            if (aDest == null) return;
            Rotator R;
            if (Physics == EPhysics.PHYS_Walking) { R = Rotation; R.Yaw = (aDest.Location - Location).Rotation().Yaw; }
            else R = (aDest.Location - Location).Rotation();
            Controller?.TurnToRot(R);
            DesiredRotation = R;
            SetRotation(R);
        }

        /// <summary>KWPawn.DoFlyTo: a new FlyToDelegate flies the pawn to DestLoc.</summary>
        public virtual void DoFlyTo(Vector DestLoc, MoveType MoveType, float TimeSpan, Name StateToGoToWhenDone = default, Vector SplinePoint = default)
        {
            DestroyFlyTo();
            FlyToDel = Spawn<FlyToDelegate>();
            FlyToDel?.SetOwner(null);   // Spawn(class'FlyToDelegate'): no owner
            if (FlyToDel == null) return;
            FlyToDel.Init(this);
            FlyToDel.DoFlyTo(DestLoc, MoveType, TimeSpan, SplinePoint, StateToGoToWhenDone);
        }

        /// <summary>KWPawn.DoFlyTo_Actor: a new FlyToDelegate flies the pawn to an actor (+offset).</summary>
        public virtual void DoFlyTo_Actor(Actor A, Vector VOffset, MoveType MoveType, float TimeSpan, bool bTurnWithChar = default, bool bRelativeToChar = default, bool bStayLockedToActor = default, Name StateToGoToWhenDone = default, Vector SplinePoint = default, Rotator rRotStepSize = default)
        {
            DestroyFlyTo();
            FlyToDel = Spawn<FlyToDelegate>();
            FlyToDel?.SetOwner(null);   // Spawn(class'FlyToDelegate'): no owner
            if (FlyToDel == null) return;
            FlyToDel.Init(this);
            FlyToDel.DoFlyTo_Actor(A, VOffset, MoveType, TimeSpan, bTurnWithChar, bRelativeToChar, bStayLockedToActor, SplinePoint, rRotStepSize, StateToGoToWhenDone);
        }

        void DestroyFlyTo()
        {
            if (FlyToDel == null) return;
            FlyToDel.GotoState("StateInactive");
            FlyToDel.Destroy();
            FlyToDel = null;
        }

        /// <summary>KWPawn.OnFlyToDone: tell the AI controller; go to the delegate's after-state if any.</summary>
        public virtual void Global_OnFlyToDone()
        {
            KWAIController?.NotifyOnFlyToDone();
            if (FlyToDel != null && !FlyToDel.StateToGotoAfterInactive.IsNone) GotoState(FlyToDel.StateToGotoAfterInactive);
        }

        /// <summary>KWPawn.DestroyDelegates: the fly-to delegate goes inactive and is destroyed.</summary>
        public virtual void DestroyDelegates(bool bOnlyMoveDelegates = default)
        {
            if (FlyToDel == null) return;
            FlyToDel.GoInactive();
            FlyToDel.Destroy();
            FlyToDel = null;
        }

        public virtual void SetIdleAnimName(Name AnimName) { IdleAnimName = AnimName; }
        public virtual void ShowWeapon(bool bShow) { }

        // Head look (KWPawn.HeadLook*): HeadLook.cs (H3.11 round 4).

        // ---- cut-scene animation (H3.3 step 2 stand-in)

        /// <summary>
        /// The cut-scene animation of KWCutController.PlayCutsceneAnim. **Not the original:** UE2 plays it on blend channel
        /// 20/21 over the movement animation (AnimBlendParams/AnimBlendToAlpha); HP.Sim has one animation channel, so the
        /// sequence replaces the pawn's animation (AnimEnd then reaches the cut controller).
        /// </summary>
        public void CutPlayAnim(Name seq, float rate, float tween, bool loop)
        {
            if (seq.IsNone || !HasAnim(seq)) return;
            if (loop) LoopAnim(seq, rate, tween); else PlayAnim(seq, rate, tween);
        }

        /// <summary>SetAnimFrame(StartFrame, channel) on the single channel (step 2 stand-in).</summary>
        public void CutSetAnimFrame(float frame) { AnimFrame = frame; }

        /// <summary>KWCutController.ClearAnimation's pawn part: the cut-scene channel blends out; a non-idle animation is
        /// replaced by the idle (single-channel stand-in: the idle animation loops if the mesh has it).</summary>
        public void CutAnimClear()
        {
            var idle = IdleAnimName;
            if (!idle.IsNone && HasAnim(idle) && AnimSequence != idle) LoopAnim(idle, 1f, 0.2f);
        }

        /// <summary>
        /// KWPawn.OnCutExitCommand: the OnExit commands — CompanionStates, Follow &lt;tag&gt; (trail that pawn),
        /// StopFollowing, WaitInCorral &lt;tag&gt;, SwitchControlToMe, GoHome (the hero camera transitions here over 1 s),
        /// FightWithLeadChar (TrailingCharFightWithHero, H3.3 part 6), Trigger/TriggerActor &lt;event&gt;, OnEvent, LeadActor
        /// &lt;tag&gt; &lt;route tag&gt; [bump set] (KWAIController.LeadActor, LeadActor.cs).
        /// </summary>
        public virtual bool OnCutExitCommand(string Command, ref string sError)
        {
            int i = 1;
            string s = KWHelper.ParseDelimitedString(Command, " ", i, false);
            i++;
            if (EqI(s, "CompanionStates"))
            {
                Command = KWHelper.ParseDelimitedString(Command, " ", i, true);
                for (int i2 = 1; i2 < 6; i2++)
                {
                    string S = KWHelper.ParseDelimitedString(Command, ",", i2, false);
                    if (S == "") break;
                    S = S.Trim(' ');
                    string lbl = KWHelper.ParseDelimitedString(S, " ", 1, false);
                    KWPawn P = null;
                    foreach (var p in AllActors<KWPawn>()) if (!p.bDeleteMe && EqI(p.Label, lbl)) { P = p; break; }
                    if (P == null) { sError = "Couldn't find kid with label '" + lbl + "'"; return false; }
                    string sub = KWHelper.ParseDelimitedString(S, " ", 2, true);
                    if (P.Controller is KWCutController) { sError = "Kid " + P.ObjectName + "'s controller is a kwCutController."; return false; }
                    if (!P.OnCutExitCommand(sub, ref sError)) return false;
                }
                return true;
            }
            if (EqI(s, "Follow"))
            {
                s = KWHelper.ParseDelimitedString(Command, " ", i, false);
                KWPawn P = null;
                foreach (var p in AllActors<KWPawn>()) if (!p.bDeleteMe && EqI(p.Tag.IsNone ? "None" : p.Tag.Text, s)) { P = p; break; }
                if (P == null) { sError = "OnCutExitCommand: couldn't find actor with Label:" + s; return false; }
                P.AddTrailingChar(this);
                return true;
            }
            if (EqI(s, "StopFollowing"))
            {
                if (KWAIController == null) { sError = "WARNING: kid " + ObjectName + " doesn't have a kwaicontroller. controller:" + Controller; return false; }
                KWAIController.StopTrailingLeadChar();
                return true;
            }
            if (EqI(s, "WaitInCorral"))
            {
                s = KWHelper.ParseDelimitedString(Command, " ", i, false);
                CompanionCorral cc = null;
                foreach (var c in AllActors<CompanionCorral>()) if (!c.bDeleteMe && EqI(c.Tag.IsNone ? "None" : c.Tag.Text, s)) { cc = c; break; }
                if (cc == null) { sError = "OnCutExitCommand: couldn't find corral with Tag:" + s; return false; }
                if (KWAIController == null) { sError = "OnCutExitCommand: pawn's controller isn't a kwaicontroller"; return false; }
                KWAIController.WaitInCorralActor(cc);
                return true;
            }
            if (EqI(s, "SwitchControlToMe"))
            {
                if (!(Level.PlayerHeroActor?.Controller is KWHeroController))
                {
                    sError = "OnCutExitCommand:SwitchControlToMe: main player pawn doesn't have a kwHeroController";
                    return false;
                }
                ((KWPawn)Level.PlayerHeroActor).SwitchControlToPawn(Label);
                return true;
            }
            if (EqI(s, "GoHome"))
            {
                var hc = Hp3Game.GetHeroController(XLevel);
                if (hc?.Camera != null)
                {
                    hc.Camera.TransitionTo(this, 1f);
                    sError = "OnCutExitCommand:GoHome: Proceeding with gohome to: " + ObjectName;
                    return true;
                }
                sError = "OnCutExitCommand:GoHome: Can't find HeroController for game";
                return false;
            }
            if (EqI(s, "FightWithLeadChar"))
            {
                // H3.3 part 6: the trailing char joins the lead char's fight (TrailingCharFightWithHero <label> <rest>).
                if (!IsTrailingChar()) { sError = "Kid isn't a trailing char"; return false; }
                KWAIController.LeadChar.TrailingCharFightWithHero("TrailingCharFightWithHero " + Label + " " + KWHelper.ParseDelimitedString(Command, " ", i, true));
                return true;
            }
            if (EqI(s, "TriggerActor") || EqI(s, "Trigger"))
            {
                s = KWHelper.ParseDelimitedString(Command, " ", i, false);
                TriggerEvent(ToName(s), this, this);
                return true;
            }
            if (EqI(s, "OnEvent"))
            {
                s = KWHelper.ParseDelimitedString(Command, " ", i, false);
                OnEvent(ToName(s));
                return true;
            }
            if (EqI(s, "LeadActor"))
            {
                // hp3content3: LeadActor <actor tag> <route tag> [bump-line set] (KWPawn.uc 4695).
                if (KWAIController == null) { sError = "OnCutExitCommand: pawn " + ObjectName + "'s controller isn't a kwaicontroller"; return false; }
                s = KWHelper.ParseDelimitedString(Command, " ", i++, false);
                var tag = ToName(s);
                Actor A = null;
                foreach (var a in AllActors<Actor>()) if (a.Tag == tag) { A = a; break; }
                if (A == null) { sError = "OnCutExitCommand: couldn't find actor with Tag:" + s; return false; }
                s = KWHelper.ParseDelimitedString(Command, " ", i++, false);
                tag = ToName(s);
                Route aRoute = null;
                foreach (var r in AllActors<Route>()) if (r.Tag == tag) { aRoute = r; break; }
                if (aRoute == null) { sError = "OnCutExitCommand: couldn't find route actor with Tag:" + s; return false; }
                s = KWHelper.ParseDelimitedString(Command, " ", i++, false);
                KWAIController.LeadActor(A, aRoute, s);
                return true;
            }
            sError = "OnCutExitCommand: command not ported: " + Command;
            return false;
        }
    }

    /// <summary>H3.3: kwGame.BaseCam's cut-scene part (work/hp3/src/kwGame/BaseCam.uc).</summary>
    public partial class BaseCam
    {
        /// <summary>BaseCam.PreCutPossess: CutScene mode; the look-at target enters its cut-scene state 200 UU ahead.</summary>
        public override void Global_PreCutPossess()
        {
            SetModeByString("CutScene");
            CamTarget.PreCutPossess();
            CamTarget.SetLocation(Location + Rotation.Vector() * 200f);
        }

        /// <summary>BaseCam.PostCutPossess: the cut controller turns the camera toward its target.</summary>
        public override void PostCutPossess() { Controller?.TurnToActor(CamTarget); }

        /// <summary>BaseCam.PostCutUnPossess: Super; the target leaves its cut-scene state.</summary>
        public override void Global_PostCutUnPossess() { CamTarget?.PostCutUnPossess(); }

        public partial class StateCutSceneCam
        {
            /// <summary>StateCutSceneCam.BeginState: distance scalar 1, no rotation step, PHYS_None, cut-scene settings.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.fDistanceScalar = 1f;
                self.rRotationStep = default;
                self.SetPhysics(EPhysics.PHYS_None);
                self.CurrentSet = self.CamSetCutScene;
            }

            /// <summary>StateCutSceneCam.EndState: the target leaves its cut-scene state.</summary>
            public override void EndState(Actor a) { ((BaseCam)a).CamTarget?.PostCutUnPossess(); }

            /// <summary>StateCutSceneCam.Tick: Global.Tick; PHYS_None; UpdatePosition (the shake offset); face the
            /// controller's focus when it is a BaseCamTarget (the cut-scene camera always looks at its target).</summary>
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (BaseCam)a;
                self.Global_Tick(fTimeDelta);
                self.SetPhysics(EPhysics.PHYS_None);
                self.UpdatePosition(fTimeDelta, false);
                var c = self.Controller;
                if (c != null && c.Focus is BaseCamTarget)
                {
                    self.SetRotation((c.Focus.Location - self.Location).Rotation());
                    self.DesiredRotation = self.Rotation;
                    c.DesiredRotation = self.DesiredRotation;
                }
            }

            /// <summary>StateCutSceneCam.UpdatePosition: SetLocation(Location + ShakeOffset).</summary>
            public override void UpdatePosition(BaseCam self, float fTimeDelta, bool bSkipWorldCheck)
            {
                self.SetLocation(self.Location + self.ShakeOffset);
            }
        }
    }

    public partial class BaseCamTarget
    {
        /// <summary>BaseCamTarget.PreCutPossess: Super (KWPawn: nothing), state StateCutScene.</summary>
        public override void Global_PreCutPossess() { GotoState("StateCutScene"); }

        public partial class StateCutScene
        {
            /// <summary>StateCutScene.Tick: PHYS_Rotating (the fly-to delegate moves it).</summary>
            public override void Tick(Actor self, float DeltaTime) { ((BaseCamTarget)self).SetPhysics(EPhysics.PHYS_Rotating); }
        }
    }

    /// <summary>
    /// Hand port of kwGame.FlyToDelegate (work/hp3/src/kwGame/FlyToDelegate.uc): moves its pawn from where it is to a
    /// point or an actor (+offset, turning with it or not) over TimeSpan with an ease, optionally through a spline point
    /// (a quadratic through it); snaps when the time is 0; stays locked to the actor afterwards unless told otherwise.
    /// </summary>
    public partial class FlyToDelegate
    {
        public virtual void Init(KWPawn Parent) { Controlled = Parent; }
        public virtual float GetFlyToPercent() => fFlyToTimeSpan != 0f ? fFlyToTime / fFlyToTimeSpan : 1f;
        public virtual bool FlyToDone() => GetFlyToPercent() >= 1f;
        public virtual bool Global_IsInactive() => true;
        public virtual void GoInactive() { GotoState("StateInactive"); Controlled = null; }
        public override void Global_Destroyed() { GoInactive(); }

        public virtual void DoFlyTo(Vector DestLoc, MoveType MoveType, float TimeSpan, Vector SplinePoint = default, Name StateToGoToWhenDone = default)
        {
            aFlyToActor = null;
            vFlyToDest = DestLoc;
            StateToGotoAfterInactive = StateToGoToWhenDone;
            SetOwnershipForFlyto(true);
            StartFlyTo(MoveType, TimeSpan, SplinePoint);
        }

        public virtual void DoFlyTo_Actor(Actor A, Vector VOffset, MoveType MoveType, float TimeSpan, bool bTurnWithChar = default, bool bRelativeToChar = default, bool bStayLockedToActor = default, Vector SplinePoint = default, Rotator rRotStepSize = default, Name StateToGoToWhenDone = default)
        {
            if (A != null && !VOffset.IsZero())
            {
                if (bRelativeToChar && !bTurnWithChar) VOffset = UScript.Rot(VOffset, A.Rotation);
                else if (!bRelativeToChar && bTurnWithChar) VOffset = UScript.Unrot(VOffset, A.Rotation);
            }
            aFlyToActor = A;
            vFlyToDest = GetVDest(0f);
            bFlyToTurnWithChar = bTurnWithChar;
            bFlyToStayLockedToActor = bStayLockedToActor;
            vFlyToDestOffset = VOffset;
            rFlyToOffsetRotOffset = default;
            rFlyToRotStepSize = rRotStepSize;
            StateToGotoAfterInactive = StateToGoToWhenDone;
            if (Controlled.Controller != null && Controlled.Controller.Focus != null) A = Controlled.Controller.Focus;
            SetOwnershipForFlyto(true, A);
            StartFlyTo(MoveType, TimeSpan, SplinePoint);
        }

        public virtual void StartFlyTo(MoveType MoveType, float TimeSpan, Vector SplinePoint)
        {
            float div = Math.Max(TimeSpan, 0.001f);
            EstimatedAvgSpeed = aFlyToActor != null ? (aFlyToActor.Location - Controlled.Location).Size() / div : (vFlyToDest - Controlled.Location).Size() / div;
            eFlyMoveType = MoveType;
            vFlyToStart = Controlled.Location;
            fFlyToTimeSpan = TimeSpan;
            fFlyToTime = 0f;
            vSplinePoint = SplinePoint;
            bUseSplinePoint = !vSplinePoint.IsZero();
            if (bUseSplinePoint)
            {
                if (vSplinePoint.X == 1f && vSplinePoint.Y == 1f) SetSpecialSplinePoint(vSplinePoint.Z);
                else
                {
                    float f = vSplinePoint.Size();
                    if (f == 0.5f || f == 1f || f == 1.5f || f == 2f || f == 2.5f || f == 3f) SetSpecialSplinePoint(0f);
                }
            }
            GotoState("StateFlyTo");
        }

        /// <summary>FlyToDelegate.SetSpecialSplinePoint (offset spline points given as small vectors).</summary>
        public virtual void SetSpecialSplinePoint(float f)
        {
            var vDir = vFlyToDest - vFlyToStart;
            Vector V;
            if (f == 0f)
            {
                var X = new Vector(vDir.X, vDir.Y, 0f).SafeNormal();
                var rx = X.Rotation();
                if (vSplinePoint.X == 0f && vSplinePoint.Z == 0f) V = UScript.Rot(vSplinePoint, rx);
                else if (vSplinePoint.Y == 0f && vSplinePoint.Z == 0f)
                {
                    V = UScript.Rot(vSplinePoint, rx);
                    V = -Vector.Cross(vDir, Vector.Cross(vDir, V)).SafeNormal();
                }
                else
                {
                    V = UScript.Rot(new Vector(0f, vSplinePoint.Z, 0f), rx);
                    V = Vector.Cross(vDir, V).SafeNormal();
                }
                f = vSplinePoint.Size();
            }
            else V = (Level.PlayerHeroActor.Location - (vFlyToStart + vDir * 0.5f)).SafeNormal();
            vSplinePoint = vFlyToStart + vDir * 0.5f + V * vDir.Size() * 0.5f * f;
        }

        public virtual void SetOwnershipForFlyto(bool bUseFlyToOrder, Actor newOwnerForDelegate = default)
        {
            if (newOwnerForDelegate != null && !newOwnerForDelegate.bStatic && !newOwnerForDelegate.bStasis) SetOwner(newOwnerForDelegate);
            if (Controlled == null) return;
            if (bUseFlyToOrder)
            {
                if (!(Controlled.Owner is FlyToDelegate)) ControlledPrevOwner = Controlled.Owner;
                Controlled.SetOwner(this);
            }
            else if (ControlledPrevOwner != null && !(ControlledPrevOwner is FlyToDelegate) && Controlled.Owner == this)
                Controlled.SetOwner(ControlledPrevOwner);
        }

        public virtual void OnFlyToDone() => ForceFinish();

        /// <summary>FlyToDelegate.GetVDest: the actor's location + the offset (stepped by rFlyToRotStepSize·dt; turned
        /// with the actor when bFlyToTurnWithChar), else the fixed destination.</summary>
        public virtual Vector GetVDest(float DeltaTime)
        {
            if (aFlyToActor == null) return vFlyToDest;
            var vDest = aFlyToActor.Location;
            var step = new Rotator((int)(rFlyToRotStepSize.Pitch * DeltaTime), (int)(rFlyToRotStepSize.Yaw * DeltaTime), (int)(rFlyToRotStepSize.Roll * DeltaTime));
            vFlyToDestOffset = UScript.Rot(vFlyToDestOffset, step);
            vDest += bFlyToTurnWithChar ? UScript.Rot(vFlyToDestOffset, aFlyToActor.Rotation) : vFlyToDestOffset;
            return vDest;
        }

        /// <summary>FlyToDelegate.ForceFinish: jump to the end; inactive unless locked to the actor; tell the pawn.</summary>
        public virtual void ForceFinish()
        {
            if (Controlled == null) return;
            fFlyToTime = fFlyToTimeSpan;
            vFlyToDest = GetVDest(0f);
            if (bUseMoveSmoothInsteadOfSetLocation) Controlled.MoveSmooth(vFlyToDest - Controlled.Location);
            else Controlled.SetLocation(vFlyToDest);
            var c = Controlled;
            if (!bFlyToStayLockedToActor) GotoState("StateInactive");
            // hp3content18: the move can end the pawn (a pixie hit while flying: Controlled cleared) — UnrealScript's
            // "Accessed None" skips the call instead of failing.
            c?.OnFlyToDone();
        }

        public partial class StateFlyTo
        {
            public override bool IsInactive(FlyToDelegate self) => false;

            /// <summary>StateFlyTo.Tick: advance the time; past the end ForceFinish (a locked delegate then keeps the
            /// pawn on the moving destination every tick); else place the pawn on the eased (spline) path.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (FlyToDelegate)a;
                if (self.Controlled == null || self.Controlled.bDeleteMe) return;
                self.fFlyToTime += dtime;
                self.vFlyToDest = self.GetVDest(dtime);
                if (self.fFlyToTime >= self.fFlyToTimeSpan) { self.ForceFinish(); return; }
                float t = self.fFlyToTime / self.fFlyToTimeSpan;
                Vector v1;
                if (self.bUseSplinePoint)
                {
                    float e = KWScriptedAction.EaseFunction(t, self.eFlyMoveType);
                    var p1 = self.vFlyToStart + (self.vSplinePoint - self.vFlyToStart) * e;
                    var p2 = self.vSplinePoint + (self.vFlyToDest - self.vSplinePoint) * e;
                    v1 = p1 + (p2 - p1) * KWScriptedAction.EaseFunction(t, MoveType.MOVE_TYPE_EASE_FROM_AND_TO);
                }
                else v1 = self.vFlyToStart + (self.vFlyToDest - self.vFlyToStart) * KWScriptedAction.EaseFunction(t, self.eFlyMoveType);
                if (self.bUseMoveSmoothInsteadOfSetLocation)
                {
                    float max = self.EstimatedAvgSpeed * dtime * 3f;
                    if ((v1 - self.Controlled.Location).Size() > max) v1 = self.Controlled.Location + (v1 - self.Controlled.Location).SafeNormal() * max;
                    self.Controlled.MoveSmooth(v1 - self.Controlled.Location);
                }
                else self.Controlled?.SetLocation(v1);
            }

            /// <summary>StateFlyTo.BeginState: save the pawn's physics, rotate-only physics while flying; no time: finish.</summary>
            public override void BeginState(Actor a)
            {
                var self = (FlyToDelegate)a;
                if (self.Controlled == null) return;
                self.SavedPhysics = self.Controlled.Physics;
                if (self.Controlled.Physics != EPhysics.PHYS_None || self.Controlled.bAllowPitch) self.Controlled.SetPhysics(EPhysics.PHYS_Rotating);
                if (self.fFlyToTimeSpan <= 0f) self.ForceFinish();
            }

            /// <summary>StateFlyTo.EndState: restore physics and ownership.</summary>
            public override void EndState(Actor a)
            {
                var self = (FlyToDelegate)a;
                if (self.Controlled == null) return;
                self.Controlled.SetPhysics(self.SavedPhysics);
                self.SetOwnershipForFlyto(false);
            }
        }
    }

    /// <summary>Hand port of kwGame.FOVController: eases the hero controller's FOV (DesiredFOV and FovAngle) to FOVEnd.</summary>
    public partial class FOVController
    {
        public override void Global_BeginPlay()
        {
            Player = Hp3Game.GetHeroController(XLevel);
            DestroyAllFOVControllers();
            FOVStart = Player != null ? Player.FovAngle : 0f;
        }

        public virtual void Init(float SetFOVEnd, float SetTime, MoveType mtype = default)
        {
            FOVTime = SetTime;
            FOVEnd = SetFOVEnd;
            MoveType = mtype;
            if (FOVStart <= 0f && Player != null) FOVStart = Player.DefaultFOV;
        }

        public virtual void DestroyAllFOVControllers()
        {
            foreach (var A in AllActors<FOVController>()) if (A != this && !A.bDeleteMe) A.Finish();
        }

        public virtual void cutBypass() => Finish();

        public virtual void Finish()
        {
            if (Player != null) { Player.DesiredFOV = FOVEnd; Player.FovAngle = Player.DesiredFOV; }
            Destroy();
        }

        public partial class stateUpdateFOV
        {
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (FOVController)a;
                self.CurTime += fTimeDelta;
                if (self.CurTime < self.FOVTime && self.Player != null)
                {
                    self.Player.DesiredFOV = self.FOVStart + (self.FOVEnd - self.FOVStart) * KWScriptedAction.EaseFunction(Math.Min(self.CurTime / self.FOVTime, 1f), self.MoveType);
                    self.Player.FovAngle = self.Player.DesiredFOV;
                }
                else self.Finish();
            }
        }
    }

    /// <summary>Hand port of kwGame.FadeViewDelegate: fades the hero controller's FlashFog (colour) and FlashScale.X
    /// (scene brightness) to the target over FadeTime (a flash returns to the start).</summary>
    public partial class FadeViewDelegate
    {
        public override void Global_BeginPlay()
        {
            Player = Owner as PlayerController ?? Hp3Game.GetHeroController(XLevel);
            if (Player == null) { Destroy(); return; }
            DestroyAllFadeViewDelegates();
        }

        /// <summary>Carries the scripted view fade across a co-op handoff to another controller.</summary>
        internal static void Transfer(PlayerController from, PlayerController to)
        {
            to.FlashScale = from.FlashScale;
            to.FlashFog = from.FlashFog;
            from.FlashScale = new Vector(1f, 1f, 1f);
            from.FlashFog = Vector.Zero;
            foreach (var fader in from.AllActors<FadeViewDelegate>())
                if (fader.Player == from) fader.Player = to;
        }

        public virtual void Init(float A, float R, float G, float B, float fTime, MoveType mtype = default, bool bFlash = default)
        {
            FadeEndAlpha = Clamp01(1f - A);
            FadeEnd = new Vector(Clamp01(R), Clamp01(G), Clamp01(B));
            fTimeSoFar = 0f;
            FadeTime = fTime;
            bFadeFlash = bFlash;
            MoveType = mtype;
            bIsFading = true;
            CurTime = 0f;
            if (bFadeFlash) FadeTime /= 2f;
            if (Player != null) { FadeStart = Player.FlashFog; FadeStartAlpha = Player.FlashScale.X; }
            GotoState("stateFlash");
        }

        static float Clamp01(float f) => f < 0f ? 0f : f > 1f ? 1f : f;

        public virtual void DestroyAllFadeViewDelegates()
        {
            foreach (var f in AllActors<FadeViewDelegate>()) if (f != this && !f.bDeleteMe && f.Player == Player) f.Finish();
        }

        public virtual void Global_Finish() => Destroy();

        public partial class stateFlash
        {
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (FadeViewDelegate)a;
                var P = self.Player;
                if (P == null) return;
                if (self.FadeTime <= 0f) { self.Finish(); return; }
                self.fTimeSoFar = 0f;
                if (self.CurTime <= self.FadeTime)
                {
                    if (self.bFadeFlash) { P.FlashFog = self.FadeEnd; P.FlashScale.X = self.FadeEndAlpha; }
                    else
                    {
                        float k = KWScriptedAction.EaseFunction(self.CurTime / self.FadeTime, self.MoveType);
                        P.FlashFog = new Vector((self.FadeEnd.X - self.FadeStart.X) * k + self.FadeStart.X,
                            (self.FadeEnd.Y - self.FadeStart.Y) * k + self.FadeStart.Y, (self.FadeEnd.Z - self.FadeStart.Z) * k + self.FadeStart.Z);
                        P.FlashScale.X = (self.FadeEndAlpha - self.FadeStartAlpha) * k + self.FadeStartAlpha;
                    }
                }
                else
                {
                    self.bIsFading = false;
                    self.Finish();
                    return;
                }
                self.CurTime += fTimeDelta;
            }

            public override void Finish(FadeViewDelegate self)
            {
                var P = self.Player;
                if (P != null)
                {
                    if (self.bFadeFlash) { P.FlashFog = self.FadeStart; P.FlashScale.X = self.FadeStartAlpha; }
                    else { P.FlashFog = self.FadeEnd; P.FlashScale.X = self.FadeEndAlpha; }
                }
                self.Destroy();
            }
        }
    }

    /// <summary>
    /// kwGame.KWHud — H3.3 subset: the cut-scene text controller (subtitles, letterbox borders, comment line), the
    /// objective tag and hidden HUD items. Drawing is the presentation's (Unity reads these fields). Not the original:
    /// HP.Sim has no Engine.HUD; the hero controller's HUD is spawned on first use (Hp3Game.HudOf).
    /// </summary>
    public partial class KWHud
    {
        public System.Collections.Generic.List<string> HiddenItems = new System.Collections.Generic.List<string>();

        /// <summary>KWHud.PreBeginPlay: spawn the cut-text controller.</summary>
        public override void Global_PreBeginPlay()
        {
            if (CutTextController == null)
            {
                CutTextController = Spawn<KWCutTextController>(this);
                CutTextController?.SetParentHud(this);
            }
        }

        public virtual void SetObjective(string DialogTag) { PlayerObjectiveDialogTag = DialogTag; }
        public virtual void StartCutScene(bool bMiniDialogue = default) => CutTextController?.StartCutScene(bMiniDialogue);
        public virtual void EndCutScene() => CutTextController?.EndCutScene();
        public virtual void ShowCutBorders(bool bShow) { if (bShow) CutTextController?.SlideBordersIn(); else CutTextController?.SlideBordersOut(); }
        public virtual void SetSubtitleText(string Text, float Duration) => CutTextController?.SetText(Text, Duration);
        public virtual void ClearSubtitleText() => CutTextController?.ClearText();
    }

    /// <summary>
    /// kwGame.KWCutTextController (work/hp3/src/kwGame/KWCutTextController.uc): subtitle text with its timer, cut-scene
    /// mode, the letterbox border states and their slide (SlideBorder). The drawing (DrawBorder / DrawText through
    /// Engine.Canvas.DrawWrappedText) is the presentation's (Unity Hp3HudRenderer reads Border[].fHeight, strText,
    /// strCutCommentText, colorCutText and the fonts).
    /// **Not the original (labelled):** RenderHud's SlideBorder runs once per simulation tick (KWHud.Tick) instead of once
    /// per rendered frame (at 60 fps the same steps), so the simulation stays the only writer; SplitText (canvas text
    /// measurement) is not run — as decompiled it returns at once after SetText (bSplitString is set there), so the
    /// whole line stays one entry and DrawWrappedText fits it; the Hourglass state (ShowBypass) is not ported.
    /// </summary>
    public partial class KWCutTextController
    {
        public virtual void SetParentHud(KWHud SetParent) { parentHUD = SetParent; }
        public virtual void SetFont(ObjRef fBig, ObjRef fMed, ObjRef fSmall, ObjRef fTiny) { fontBig = fBig; fontMed = fMed; fontSmall = fSmall; fontTiny = fTiny; }
        public virtual void SetFontColor(int R, int G, int B, int A) => colorCutText = new HP.Game.HP3.Core.Object.Color { R = (byte)R, G = (byte)G, B = (byte)B, A = (byte)A };
        public virtual void SetSlideDivisor(float S) { fSlideDivisor = S; }
        public virtual void StartCutScene(bool bMiniDialogue = default) { bCutSceneInProgress = !bMiniDialogue; SlideBordersIn(); }
        public virtual void EndCutScene()
        {
            bCutSceneInProgress = false;
            strCutCommentText = "";
            GotoState(Name.None);
            SlideBordersOut();
        }
        /// <summary>Not the original: the Hourglass state is not ported (no-op).</summary>
        public virtual void ShowBypass() { }

        /// <summary>KWCutTextController.SetText: the text for Duration seconds (a timer clears it), borders in.</summary>
        public virtual void SetText(string strSetText, float fSetTextDuration)
        {
            SetTimer(0f, false);
            strText = strSetText;
            bSplitString = true;
            Duration = fSetTextDuration;
            if (fSetTextDuration > 0f) SetTimer(fSetTextDuration, false);
            SlideBordersIn();
        }

        public virtual void ClearText()
        {
            strText = "";
            strCutCommentText = "";
            if (!bCutSceneInProgress) SlideBordersOut();
        }

        /// <summary>KWCutTextController.SetCutCommentText: a comment line at the top for 4 s.</summary>
        public virtual void SetCutCommentText(string strText)
        {
            SetTimer(0f, false);
            strCutCommentText = strText;
            bCommentOnly = true;
            SetTimer(4f, false);
            SlideBordersIn();
        }

        /// <summary>KWCutTextController.Timer: the next split part, else the text is over (borders out outside a cut scene).</summary>
        public override void Global_Timer()
        {
            if (++Index < strArr.Count)
            {
                strText = strArr[Index];
                SetTimer(Duration / strArr.Count, false);
                return;
            }
            strText = "";
            if (!bCutSceneInProgress) SlideBordersOut();
        }

        /// <summary>KWCutTextController.SlideBordersIn (not while in Hourglass).</summary>
        public virtual void SlideBordersIn()
        {
            if (IsInState("Hourglass")) return;
            for (int i = 0; i < 2; i++)
                if (Border[i].iState != eBorderState.STATE_SLIDEIN && Border[i].iState != eBorderState.STATE_HOLD)
                {
                    Border[i].fHeight = 0f;
                    Border[i].iState = eBorderState.STATE_SLIDEIN;
                }
        }

        /// <summary>KWCutTextController.SlideBordersOut: the top border slides out; the bottom one stays (STATE_OUT, full
        /// height) while a subtitle is still shown.</summary>
        public virtual void SlideBordersOut()
        {
            if (Border[0].iState != eBorderState.STATE_SLIDEOUT && Border[0].iState != eBorderState.STATE_IDLE)
            {
                Border[0].iState = eBorderState.STATE_SLIDEOUT;
                Border[0].bResetBorderHeightToMax = true;
            }
            if (!string.IsNullOrEmpty(strText)) { Border[1].iState = eBorderState.STATE_OUT; return; }
            if (Border[1].iState != eBorderState.STATE_SLIDEOUT && Border[1].iState != eBorderState.STATE_IDLE)
            {
                Border[1].iState = eBorderState.STATE_SLIDEOUT;
                Border[1].bResetBorderHeightToMax = true;
            }
        }

        /// <summary>KWCutTextController.GetMaxBorderHeightFromCanvasHeight: 1/8 of the canvas.</summary>
        public const float MaxBorderHeight = 1f / 8f;

        /// <summary>KWCutTextController.SlideBorder (one step; see the class remarks for the per-tick rule).</summary>
        public virtual void SlideBorderStep(int i)
        {
            float fMax = MaxBorderHeight;
            switch (Border[i].iState)
            {
                case eBorderState.STATE_SLIDEIN:
                    if (Border[i].fHeight < fMax) Border[i].fHeight += fMax / fSlideDivisor;
                    if (Border[i].fHeight >= fMax) { Border[i].fHeight = fMax; Border[i].iState = eBorderState.STATE_HOLD; }
                    break;
                case eBorderState.STATE_SLIDEOUT:
                    if (Border[i].bResetBorderHeightToMax) { Border[i].bResetBorderHeightToMax = false; Border[i].fHeight = fMax; }
                    if (Border[i].fHeight > 0f) Border[i].fHeight -= fMax / fSlideDivisor;
                    if (Border[i].fHeight <= 0f)
                    {
                        Border[i].fHeight = 0f;
                        bCutSceneInProgress = false;
                        bCommentOnly = false;
                        strCutCommentText = "";
                        Border[i].iState = eBorderState.STATE_IDLE;
                    }
                    break;
                case eBorderState.STATE_OUT:
                    Border[i].fHeight = fMax;
                    Border[i].iState = eBorderState.STATE_HOLD;
                    break;
            }
        }

        /// <summary>RenderHud's state part: both borders slide (KWHud.Tick calls it while the HUD is not hidden).</summary>
        public void TickBorders() { SlideBorderStep(0); SlideBorderStep(1); }

        /// <summary>DrawBorder's conditions: the top border is drawn in a cut scene or with a comment.</summary>
        public bool DrawsTopBorder => bCutSceneInProgress || !string.IsNullOrEmpty(strCutCommentText);
        /// <summary>DrawBorder's conditions: the bottom border is skipped for a comment alone.</summary>
        public bool DrawsBottomBorder => !(bCommentOnly && !(bCutSceneInProgress || !string.IsNullOrEmpty(strText)));
        /// <summary>RenderHud returns early when both borders are idle.</summary>
        public bool RendersAnything => !(Border[0].iState == eBorderState.STATE_IDLE && Border[1].iState == eBorderState.STATE_IDLE);
    }

    public static partial class Hp3Game
    {
        /// <summary>
        /// The HUD of a player controller (Engine.PlayerController.myHUD). Not the original: spawned on first use (UE2:
        /// GameInfo.PostLogin → ClientSetHUD(HUDType = HGame.HPHud)), kept per controller.
        /// </summary>
        public static KWHud HudOf(PlayerController pc)
        {
            if (pc == null || pc.bDeleteMe) return null;
            if (pc is KWHeroController k)
            {
                if (k.myHUD == null || k.myHUD.bDeleteMe)
                {
                    k.myHUD = k.Spawn<HP.Game.HP3.HGame.HPHud>(k);

                }
                return k.myHUD;
            }
            return null;
        }

        /// <summary>DynamicLoadObject(path, class'Sound'): the first of the paths that exists in the packages.</summary>
        public static ObjRef FindSound(params string[] paths)
        {
            // Resolution needs the world's GameText; actions parse before they run, so the path is kept and checked
            // when played (SoundDuration). The first path is the one the original tries first.
            return paths.Length > 0 ? new ObjRef(paths[0]) : ObjRef.None;
        }

        /// <summary>GetSoundDuration of a sound by path (0 when unknown).</summary>
        public static float SoundDuration(World w, string path)
        {
            if (w?.GameText == null || string.IsNullOrEmpty(path)) return 0f;
            if (w.GameText.TryGetSound(path, out _, out float d)) return d;
            // soundeffects.X missing → hpdialog.X (KWACTION_PlaySound.SerializeFrom's fallback)
            int dot = path.IndexOf('.');
            if (dot > 0 && w.GameText.TryGetSound("hpdialog" + path.Substring(dot), out _, out d)) return d;
            return 0f;
        }

        /// <summary>A sound played by the script: a presentation event (Not the original: HP3 sounds are not played in
        /// the sim; Unity drops them until Bink/audio is decided, H3D3).</summary>
        public static void SoundEvent(World w, Actor source, string path)
        {
            source?.XLevel?.Events.Add(new SimEvent(SimEventKind.PlaySound, source, path));
        }

        /// <summary>
        /// Actor.PlayMusic(Song, FadeInTime, bLoop, bStab) / StopAllMusic(FadeOutTime) (HP3 natives → UALAudioSubsystem::
        /// PlayMusic, ALAudio.dll!0x10006120: ..\Music\&lt;Song&gt;.ogg streamed; a non-stab song first stops every song
        /// with the fade time; bLoop → looping source). Presentation events: <see cref="SimEventKind.StreamMusic"/>
        /// (Asset = song, A = fade, B = 1 for a stab, C = 1 to loop) and <see cref="SimEventKind.StopStreamMusic"/>
        /// (Id 0 = all, A = fade). Stream handles distinguish overlapping tracks when syncing to a joining client.
        /// </summary>
        public static void MusicEvent(World w, string song, float fade, bool loop, bool stab = false, KWCutScene scene = null)
        {
            if (w?.Level == null) return;
            if (string.IsNullOrEmpty(song)) w.Events.Add(new SimEvent(SimEventKind.StopStreamMusic, w.Level, null, fade));
            else w.Events.Add(new SimEvent(SimEventKind.StreamMusic, w.Level, song, fade, stab ? 1f : 0f, loop ? 1f : 0f,
                slot: 0, id: ++w.Level.KwMusicHandles, duration: 0f, noOverride: false));
            // The song now heard (a non-stab song stops every other one; a stop ends it) and the scene that started it.
            if (string.IsNullOrEmpty(song) || !stab)
                lock (_song) { _song.Remove(w); if (!string.IsNullOrEmpty(song)) _song.Add(w, new SongState { Song = song, Loop = loop, Scene = scene }); }
        }

        sealed class SongState { public string Song; public bool Loop; public KWCutScene Scene; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, SongState> _song = new System.Runtime.CompilerServices.ConditionalWeakTable<World, SongState>();

        /// <summary>The non-stab song started last and not stopped since (null when none; tests).</summary>
        public static string CurrentSong(World w)
        {
            if (w == null) return null;
            lock (_song) return _song.TryGetValue(w, out var s) ? s.Song : null;
        }

        /// <summary>Fade (seconds) of the remake's stop of a skipped scene's music (<see cref="StopSkippedSceneMusic"/>).</summary>
        public const float SkippedMusicFade = 1f;

        /// <summary>
        /// **Not the original (owner feedback FB1119 T2, H3.7):** a skipped cut scene's own song does not play on into the
        /// gameplay. The original's skip (KWCutScene.ForceFinish → ConsoleCommand "stopsounds" → UALAudioSubsystem::Exec
        /// STOPSOUNDS, HP3 ALAudio.dll!0x10001109) stops every source except those flagged 8 — PlayMusic (!0x10006120)
        /// plays songs with flags 0x1c — so there the intro's hogwarts_intro (Loop=False, 93 s) keeps playing for the
        /// rest of its length. Here: when <paramref name="cs"/> is skipped and the song heard now is one it started with
        /// Loop=False, every song fades out over <see cref="SkippedMusicFade"/> s (a looping song the scene started is
        /// the following gameplay's music and stays). Returns true when it stopped one.
        /// </summary>
        public static bool StopSkippedSceneMusic(World w, KWCutScene cs)
        {
            if (w == null || cs == null) return false;
            SongState s;
            lock (_song) { if (!_song.TryGetValue(w, out s)) return false; }
            if (s.Loop || !ReferenceEquals(s.Scene, cs)) return false;
            MusicEvent(w, null, SkippedMusicFade, false);
            CutLog.Add(w, "[" + cs.ScriptFileName + ".CutScene]:skip stops its song " + s.Song);
            return true;
        }

        static readonly System.Collections.Generic.Dictionary<Type, Name> _defaultTags = new System.Collections.Generic.Dictionary<Type, Name>();

        /// <summary>Class'X'.default.Tag of an actor class (its constructor's value).</summary>
        public static Name DefaultTag(Type t)
        {
            lock (_defaultTags)
            {
                if (!_defaultTags.TryGetValue(t, out var n)) _defaultTags[t] = n = ((Actor)Activator.CreateInstance(t)).Tag;
                return n;
            }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, string> _travel = new System.Runtime.CompilerServices.ConditionalWeakTable<World, string>();

        /// <summary>The URL a script asked to travel to (Level.ServerTravel), null when none. The session loads it.</summary>
        public static string PendingTravel(World w)
        {
            if (w == null) return null;
            lock (_travel) return _travel.TryGetValue(w, out var u) ? u : null;
        }

        /// <summary>Level.ServerTravel(URL): the next level (presentation/session does the load). Recorded on the world.</summary>
        public static void ServerTravel(World w, string url)
        {
            if (w == null) return;
            lock (_travel) { _travel.Remove(w); _travel.Add(w, url); }
            CutLog.Add(w, "[ServerTravel]: " + url);
        }

        /// <summary>
        /// Engine.Actor.FancySetLocation (work/hp3/src/Engine/Actor.uc): SetLocation at the point, else at growing offsets
        /// (2.5 UU steps up to 70: ±X, ±Y unless bZOnly, ±Z).
        /// </summary>
        public static bool FancySetLocation(Actor a, Vector NewLocation, bool bZOnly = false, bool XYOnly = false, float AlternateDist = 0f)
        {
            var V = NewLocation.IsZero() ? a.Location : NewLocation;
            if (AlternateDist == 0f) AlternateDist = 70f;
            for (float R = 0f; R < AlternateDist; R += 2.5f)
            {
                if (!bZOnly)
                {
                    if (a.SetLocation(V + new Vector(R, 0f, 0f))) return true;
                    if (a.SetLocation(V + new Vector(-R, 0f, 0f))) return true;
                    if (a.SetLocation(V + new Vector(0f, R, 0f))) return true;
                    if (a.SetLocation(V + new Vector(0f, -R, 0f))) return true;
                }
                if (!XYOnly && a.SetLocation(V + new Vector(0f, 0f, R))) return true;
                if (!XYOnly && a.SetLocation(V + new Vector(0f, 0f, -R))) return true;
            }
            return false;
        }

        /// <summary>Core.Object.SetPropertyText: set a field by name (case-insensitive) from text (bool/int/float/byte/
        /// Name/string). False when there is no such field.</summary>
        public static bool SetPropertyText(object target, string prop, string value)
        {
            if (target == null || string.IsNullOrEmpty(prop)) return false;
            var f = target.GetType().GetField(prop, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (f == null) return false;
            var t = f.FieldType;
            if (t == typeof(bool)) f.SetValue(target, EqI(value, "true") || value == "1");
            else if (t == typeof(int)) f.SetValue(target, ToInt(value));
            else if (t == typeof(float)) f.SetValue(target, ToFloat(value));
            else if (t == typeof(byte)) f.SetValue(target, (byte)ToInt(value));
            else if (t == typeof(Name)) f.SetValue(target, ToName(value));
            else if (t == typeof(string)) f.SetValue(target, value);
            else return false;
            return true;
        }
    }
}

namespace HP.Game.HP3.HGame
{
    using HP.Game.HP3.kwGame;

    public partial class HPCharacter
    {
        /// <summary>HPCharacter.PreCutPossess: Super, StopCasting.</summary>
        public override void Global_PreCutPossess() { base.Global_PreCutPossess(); StopCasting(); }
        /// <summary>HPCharacter.PostCutUnPossess: Super, StopCasting.</summary>
        public override void Global_PostCutUnPossess() { base.Global_PostCutUnPossess(); StopCasting(); }
    }

    public partial class HPHud
    {
        /// <summary>HPHud.PreBeginPlay: Super (the cut-text controller); its colour (255,204,102) and slide divisor 4.
        /// Fonts, the loading shader, HUD items and overlay pages: presentation, not ported.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (Level?.PlayerHeroActor == null) return;
            if (CutTextController != null)
            {
                CutTextController.SetFont(HPBigFont, HPMedFont, HPSmallFont, HPTinyFont);
                CutTextController.SetFontColor(255, 204, 102, 255);
                CutTextController.SetSlideDivisor(4f);
            }
            InitHudItems();   // H3.3 part 6 (Hud.cs); InitOverlayPages (hippogriff / credits pages): not ported
        }
    }

    public partial class HPHeroPawn
    {
        /// <summary>HPHeroPawn.PostCutUnPossess: Super, show the wand, run (not walk).</summary>
        public override void Global_PostCutUnPossess()
        {
            base.Global_PostCutUnPossess();
            ShowWeapon(true);
            Ue2SetWalking(false);
        }

        /// <summary>HPHeroPawn.PreCutPossess: Super, AnimNotifyBlendOutLanding (animation: step 2, unported stub).</summary>
        public override void Global_PreCutPossess()
        {
            base.Global_PreCutPossess();
            AnimNotifyBlendOutLanding();
        }
    }
}
