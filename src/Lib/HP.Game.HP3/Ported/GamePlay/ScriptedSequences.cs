using System;
using HP.Sim;
using HP.Sim.Engine;

// H3.5 (hp3dev7): UE2 scripted sequences — GamePlay.ScriptedSequence/ScriptedController/ScriptedAction/
// LatentScriptedAction, HGame.HPScriptedSequence/HPScriptedController, GamePlay.TriggeredCondition and the actions the
// challenge levels use first (WaitForEvent, PlaySound, GotoAction, TriggerEvent, WaitForTimer, EndSection). The action
// lists are the map's inline ScriptedAction subobjects (LevelLoader, UE2 subobjects).
// Sources: work/hp3/src/GamePlay/ScriptedSequence.uc, ScriptedController.uc, ScriptedAction.uc,
// LatentScriptedAction.uc, TriggeredCondition.uc, ACTION_*.uc; HGame/HPScriptedSequence.uc, HPScriptedController.uc.
// Not ported (labelled): weapons (bShootTarget/WeaponFireAgain's firing path — no HP3 pawn carries a Weapon in the sim),
// Action_PLAYANIM (animation actions), DisplayDebug, AIScript.SpawnControllerFor/ScriptedSequence.SpawnControllerFor
// (Engine.Controller.MyScript lives on ScriptedController here), the log lines.
namespace HP.Game.HP3.GamePlay
{
    public partial class ScriptedAction
    {
        public virtual bool InitActionFor(ScriptedController C) => false;
        public virtual bool EndsSection() => false;
        public virtual bool StartsSection() => false;
        public virtual ScriptedSequence GetScript(ScriptedSequence S) => S;
        public virtual void ProceedToNextAction(ScriptedController C) { C.ActionNum += 1; }

        /// <summary>ScriptedAction.ProceedToSectionEnd: skip to the action that ends the current (nested) section.</summary>
        public virtual void ProceedToSectionEnd(ScriptedController C)
        {
            int Nesting = 0;
            var acts = C.SequenceScript.Actions;
            while (C.ActionNum < acts.Count)
            {
                var A = acts[C.ActionNum];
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
    }

    public partial class LatentScriptedAction
    {
        /// <summary>DisplayDebug: canvas debug text — not ported (no debug canvas).</summary>
        public virtual void DisplayDebug(Engine.Canvas Canvas, ref float YL, ref float YPos) { }
        public override bool InitActionFor(ScriptedController C) { C.CurrentAction = this; return true; }
        public virtual bool CompleteWhenTriggered() => false;
        public virtual bool CompleteOnAnim(int Channel) => false;
        public virtual bool CompleteWhenTimer() => false;
        public virtual bool WaitForPlayer() => false;
        public virtual bool TickedAction() => false;
        public virtual bool StillTicking(ScriptedController C, float DeltaTime) => false;
        public virtual bool MoveToGoal() => false;
        public virtual bool TurnToGoal() => false;
        public virtual Actor GetMoveTargetFor(ScriptedController C) => C.SequenceScript.GetMoveTarget();
        public virtual float GetDistance() => 0f;
    }

    public partial class ACTION_WaitForEvent
    {
        /// <summary>WaitForEvent.InitActionFor: an enabled TriggeredCondition tagged ExternalEvent passes at once; else
        /// the controller takes ExternalEvent as its Tag and waits to be triggered.</summary>
        public override bool InitActionFor(ScriptedController C)
        {
            if (t == null)
                foreach (var tc in C.AllActors<TriggeredCondition>(ExternalEvent)) { t = tc; break; }
            if (t != null && t.bEnabled) return false;
            C.CurrentAction = this;
            C.Tag = ExternalEvent;
            return true;
        }
        public override bool CompleteWhenTriggered() => true;
        public override string GetActionString() => ActionString + " " + ExternalEvent;
    }

    public partial class ACTION_PlaySound
    {
        /// <summary>PlaySound.InitActionFor: the sound source (the pawn, else the sequence) plays Sound in SLOT_None.
        /// Not the original (labelled): bAttenuate/bNo3D are not carried by HP.Sim's PlaySound event.</summary>
        public override bool InitActionFor(ScriptedController C)
        {
            if (!Sound.IsNone) C.GetSoundSource()?.PlaySound(Sound, SoundSlot.None, Volume, false, null, Pitch);
            return false;
        }
        public override string GetActionString() => ActionString + " " + Sound.Path;
    }

    public partial class ACTION_GotoAction
    {
        public override void ProceedToNextAction(ScriptedController C) { C.ActionNum = Math.Max(0, ActionNumber); }
        public override string GetActionString() => ActionString + " " + ActionNumber;
    }

    public partial class ACTION_TriggerEvent
    {
        public override bool InitActionFor(ScriptedController C)
        {
            C.TriggerEvent(Event, C.SequenceScript, C.GetInstigator());
            return false;
        }
        public override string GetActionString() => ActionString + " " + Event;
    }

    public partial class ACTION_WaitForTimer
    {
        public override bool InitActionFor(ScriptedController C)
        {
            C.CurrentAction = this;
            C.SetTimer(PauseTime, false);
            return true;
        }
        public override bool CompleteWhenTriggered() => true;
        public override bool CompleteWhenTimer() => true;
        public override string GetActionString() => ActionString + " " + PauseTime;
    }

    public partial class ACTION_EndSection
    {
        public override void ProceedToNextAction(ScriptedController C)
        {
            if (C.IterationCounter > 0)
            {
                C.ActionNum = C.IterationSectionStart;
                C.IterationCounter--;
            }
            else
            {
                C.ActionNum += 1;
                C.IterationSectionStart = -1;
            }
        }
        public override bool EndsSection() => true;
    }

    public partial class TriggeredCondition
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            bInitialValue = bEnabled;
        }
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bToggled) bEnabled = !bEnabled;
            else bEnabled = !bInitialValue;
        }
        public override void Global_UnTrigger(Actor Other, Pawn EventInstigator)
        {
            if (bTriggerControlled) bEnabled = bInitialValue;
        }
    }

    public partial class ScriptedSequence
    {
        /// <summary>ScriptedSequence.TakeOver: the pawn's ScriptedController, or a new one (the pawn's controller pends
        /// in stasis), runs this script.</summary>
        public override void TakeOver(Pawn P)
        {
            ScriptedController S;
            if (P.Controller is ScriptedController sc) S = sc;
            else
            {
                S = (ScriptedController)Spawn(ScriptControllerClass);
                if (S == null) return;
                S.PendingController = P.Controller;
                if (S.PendingController != null)
                {
                    // Engine.Controller.PendingStasis
                    S.PendingController.bStasis = true;
                    S.PendingController.Pawn = null;
                }
            }
            S.MyScript = this;
            S.TakeControlOf(P);
            S.SetNewScript(this);
        }

        public virtual bool ValidAction(int N) => true;

        ScriptedAction ActionAt(int n) => n >= 0 && n < Actions.Count ? Actions[n] : null;

        /// <summary>
        /// ScriptedSequence.SetActions: from C.ActionNum, Init every immediate action and proceed until a latent one
        /// waits (returns true), the list ends (CurrentAction None) or an action hands over to another script.
        /// <paramref name="hp"/>: HPScriptedSequence's variant also stores the latent action as C.CurrentAction.
        /// </summary>
        protected void SetActionsImpl(ScriptedController C, bool hp)
        {
            if (C.CurrentAnimation != null) C.CurrentAnimation.SetCurrentAnimationFor(C);
            while (true)
            {
                ScriptedSequence NewScript;
                if (C.ActionNum < Actions.Count)
                    NewScript = ValidAction(C.ActionNum) ? ActionAt(C.ActionNum)?.GetScript(this) : null;
                else NewScript = null;
                if (NewScript == null) { C.CurrentAction = null; return; }
                if (NewScript != this) { C.SetNewScript(NewScript); return; }
                var act = ActionAt(C.ActionNum);
                if (act == null) { C.CurrentAction = null; return; }
                bool bDone = act.InitActionFor(C);
                if (hp && bDone) C.CurrentAction = act as LatentScriptedAction;
                if (bDone) return;
                act = ActionAt(C.ActionNum);
                if (act == null) { C.CurrentAction = null; return; }
                act.ProceedToNextAction(C);
            }
        }

        public virtual void SetActions(ScriptedController C) => SetActionsImpl(C, false);
    }

    public partial class ScriptedController
    {
        /// <summary>
        /// H3.11 (hp3next), not the original (snapshot keeping): CurrentAction is a reference into the sequence's Actions
        /// (map subobjects, outside the snapshot). After a restore it is the latent action at ActionNum again (every
        /// latent action makes itself CurrentAction in InitActionFor while it waits).
        /// </summary>
        public override void Ue2SnapshotRestored()
        {
            base.Ue2SnapshotRestored();
            CurrentAction = SequenceScript != null && ActionNum >= 0 && ActionNum < SequenceScript.Actions.Count
                ? SequenceScript.Actions[ActionNum] as LatentScriptedAction : null;
        }

        /// <summary>Engine.Controller.MyScript (UE2). Not the original (labelled): declared here, HP.Sim's Controller has
        /// no AIScript type.</summary>
        public Engine.AIScript MyScript;

        public virtual void Global_CompleteAction() { }
        public virtual bool Global_WeaponFireAgain(float RefireRate, bool bFinishedFire) => false;
        public virtual void Global_LeaveScripting() { }
        public virtual void SetEnemyReaction(int AlertnessLevel) { }

        public virtual void TakeControlOf(Pawn aPawn)
        {
            if (Pawn != aPawn)
            {
                aPawn.Ue2PossessedBy(this);
                Pawn = aPawn;
            }
            GotoState("Scripting");
        }

        public virtual void DestroyPawn()
        {
            Pawn?.Destroy();
            Destroy();
        }

        public virtual Pawn GetMyPlayer()
        {
            if (MyPlayerController == null || MyPlayerController.Pawn == null)
                foreach (var pc in XLevel.AllActors<PlayerController>())
                {
                    MyPlayerController = pc;
                    if (pc.Pawn != null) break;
                }
            return MyPlayerController?.Pawn;
        }

        public virtual Pawn GetInstigator() => Pawn ?? Instigator;

        public virtual Actor GetSoundSource() => (Actor)Pawn ?? SequenceScript;

        public virtual bool CheckIfNearPlayer(float Distance)
        {
            var MyPlayer = GetMyPlayer();
            return MyPlayer != null && Pawn != null
                && (Pawn.Location - MyPlayer.Location).Size() < Distance + CollisionRadius + MyPlayer.CollisionRadius
                && Pawn.PlayerCanSeeMe();
        }

        public virtual void ClearScript()
        {
            ActionNum = 0;
            CurrentAction = null;
            CurrentAnimation = null;
            ScriptedFocus = null;
            if (Pawn != null)
            {
                Pawn.Ue2SetWalking(false);
                Pawn.Ue2ShouldCrouch(false);
            }
        }

        public virtual void SetNewScript(ScriptedSequence NewScript)
        {
            MyScript = NewScript;
            SequenceScript = NewScript;
            Focus = null;
            ClearScript();
            SetEnemyReaction(3);
            SequenceScript.SetActions(this);
        }

        public virtual void ClearAnimation()
        {
            AnimsRemaining = 0;
            bControlAnimations = false;
            CurrentAnimation = null;
            Pawn?.PlayWaiting();
        }

        public virtual int SetFireYaw(int FireYaw)
        {
            FireYaw &= 65535;
            int d = Math.Abs(FireYaw - (Rotation.Yaw & 65535));
            if (d > 8192 && d < 57343)
                FireYaw = ClockwiseFrom(FireYaw, Rotation.Yaw) ? Rotation.Yaw + 8192 : Rotation.Yaw - 8192;
            return FireYaw;
        }

        /// <summary>Core.Object ClockwiseFrom (int A, int B): (A - B) &amp; 65535 &lt; 32768.</summary>
        static bool ClockwiseFrom(int A, int B) => ((A - B) & 65535) < 32768;

        /// <summary>
        /// APawn::ReachedDestination(Goal) for the scripted moves. Not the original (labelled approximation): within the
        /// pawn's collision radius in 2D and its collision height vertically (the native's goal-specific slack is not
        /// ported).
        /// </summary>
        static bool PawnReachedDestination(Pawn P, Actor Goal)
        {
            if (P == null || Goal == null) return true;
            var d = Goal.Location - P.Location;
            float d2 = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y);
            return d2 < P.CollisionRadius + Math.Max(Goal.CollisionRadius, 16f) && Math.Abs(d.Z) < P.CollisionHeight + Math.Max(Goal.CollisionHeight, 16f);
        }

        void StopFiringUe2() { bFire = 0; bAltFire = 0; }

        public partial class Scripting
        {
            public override void DisplayDebug(ScriptedController self, Engine.Canvas Canvas, ref float YL, ref float YPos) { }

            public override void UnPossess(Controller c)
            {
                var self = (ScriptedController)c;
                self.Pawn?.Ue2UnPossessed();
                if (self.Pawn != null && self.PendingController != null)
                {
                    self.PendingController.bStasis = false;
                    self.PendingController.Possess(self.Pawn);
                }
                self.Pawn = null;
                self.Destroy();
            }

            public override void LeaveScripting(ScriptedController self) => self.UnPossess();

            /// <summary>Scripting.InitForNextAction: run the script from ActionNum; no latent action left → leave.</summary>
            public override void InitForNextAction(ScriptedController self)
            {
                self.SequenceScript.SetActions(self);
                if (self.CurrentAction == null)
                {
                    self.LeaveScripting();
                    return;
                }
                self.MyScript = self.SequenceScript;
                if (self.CurrentAnimation == null) self.ClearAnimation();
            }

            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (ScriptedController)a;
                if (self.CurrentAction != null && self.CurrentAction.CompleteWhenTriggered()) self.CompleteAction();
            }

            public override void Timer(Actor a)
            {
                var self = (ScriptedController)a;
                var ca = self.CurrentAction;
                if (ca == null) return;
                if (ca.WaitForPlayer() && self.CheckIfNearPlayer(ca.GetDistance())) self.CompleteAction();
                else if (ca.CompleteWhenTimer()) self.CompleteAction();
            }

            /// <summary>Scripting.AnimEnd(Channel). HP.Sim's AnimEnd has no channel: channel 0 (the base channel).</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (ScriptedController)a;
                const int Channel = 0;
                if (self.CurrentAction != null && self.CurrentAction.CompleteOnAnim(Channel))
                {
                    self.CompleteAction();
                    return;
                }
                if (self.CurrentAnimation == null || !self.CurrentAnimation.PawnPlayBaseAnim(self, false)) self.ClearAnimation();
            }

            public override void CompleteAction(ScriptedController self)
            {
                self.ActionNum++;
                self.GotoState("Scripting", "Begin");
            }

            /// <summary>Scripting.SetMoveTarget: the action's move target (Broken without one), focus on it; when it is not
            /// directly reachable — not ported (no UE2 path network): the target itself is used.</summary>
            public override void SetMoveTarget(ScriptedController self)
            {
                self.Focus = self.ScriptedFocus;
                var NextMoveTarget = self.CurrentAction?.GetMoveTargetFor(self);
                if (NextMoveTarget == null)
                {
                    self.GotoState("Broken");
                    return;
                }
                if (self.Focus == null) self.Focus = NextMoveTarget;
                self.MoveTarget = NextMoveTarget;
            }

            public override void AbortScript(ScriptedController self) => self.LeaveScripting();

            /// <summary>Scripting.WeaponFireAgain. Not ported (labelled): the firing path (no HP3 weapons in the sim) —
            /// a scripted controller stops firing.</summary>
            public override bool WeaponFireAgain(ScriptedController self, float RefireRate, bool bFinishedFire)
            {
                if (self.NumShots < 0)
                {
                    self.bShootTarget = false;
                    self.bShootSpray = false;
                }
                self.StopFiringUe2();
                return false;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (ScriptedController)a;
                if (self.bPendingShoot)
                {
                    self.bPendingShoot = false;
                    self.MayShootTarget();
                }
                if (!self.bPendingShoot && (self.CurrentAction == null || !self.CurrentAction.StillTicking(self, DeltaTime))) self.Disable("Tick");
            }

            public override void MayShootTarget(ScriptedController self) => self.WeaponFireAgain(0f, false);

            public override void EndState(Actor a)
            {
                var self = (ScriptedController)a;
                self.bUseScriptFacing = true;
                self.bFakeShot = false;
            }

            // Labels: Begin 0, KeepMoving 1; resume points ≥ 100.
            static readonly string[] _labels = { "Begin", "KeepMoving" };
            public override string[] Labels => _labels;

            /// <summary>ScriptedController.Scripting state code: next action; move to its goal, turn to it, or wait
            /// (facing the script's direction) until an event completes it.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ScriptedController)a;
                var state = self.StateNode;
                switch (pc)
                {
                    case 0: // Begin:
                        self.InitForNextAction();
                        if (self.bDeleteMe || self.StateNode != state) return Stop;
                        if (self.bBroken)
                        {
                            self.GotoState("Broken");
                            return Stop;
                        }
                        if (self.CurrentAction.TickedAction()) self.Enable("Tick");
                        if (!self.bFineWeaponControl)
                        {
                            if (!self.bShootTarget) { self.bFire = 0; self.bAltFire = 0; }
                            else if (self.bShootSpray) self.MayShootTarget();   // Pawn.Weapon.RateSelf: no weapons (not ported)
                        }
                        if (self.CurrentAction.MoveToGoal())
                        {
                            self.Pawn?.SetMovementPhysics();
                            self.Ue2WaitForLanding();
                            return 1;
                        }
                        if (self.CurrentAction.TurnToGoal())
                        {
                            self.Pawn?.SetMovementPhysics();
                            self.Focus = self.CurrentAction.GetMoveTargetFor(self);
                            if (self.Focus == null)
                                self.FocalPoint = (self.Pawn != null ? self.Pawn.Location : Vector.Zero) + self.SequenceScript.Rotation.Vector() * 1000f;
                            self.FinishRotation();
                            return 110;
                        }
                        if (self.Pawn != null) self.Pawn.Acceleration = Vector.Zero;
                        self.Focus = self.ScriptedFocus;
                        var at = self.Pawn != null ? self.Pawn.Location : Vector.Zero;
                        if (!self.bUseScriptFacing)
                            self.FocalPoint = at + (self.Pawn != null ? self.Pawn.Rotation : new Rotator(0, 0, 0)).Vector() * 1000f;
                        else if (self.Focus == null)
                        {
                            self.MayShootAtEnemy();
                            self.FocalPoint = at + self.SequenceScript.Rotation.Vector() * 1000f;
                        }
                        self.FinishRotation();
                        return 120;

                    case 1: // KeepMoving:
                        self.SetMoveTarget();
                        if (self.bDeleteMe || self.StateNode != state) return Stop;
                        self.MayShootTarget();
                        self.MoveToward(self.MoveTarget, self.Focus, false, self.Pawn != null && self.Pawn.bIsWalking);
                        return 101;
                    case 101:
                    {
                        var goal = self.CurrentAction?.GetMoveTargetFor(self);
                        if (self.MoveTarget != goal || !PawnReachedDestination(self.Pawn, goal)) goto case 1;
                        self.CompleteAction();
                        return Stop;
                    }
                    case 110:
                        self.CompleteAction();
                        return Stop;
                    case 120:
                        self.MayShootTarget();
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class Broken
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Broken: warn, freeze the pawn (bPhysicsAnimUpdate off). Not ported (labelled): the log line,
            /// StopAnimating and the player's SetViewTarget(Pawn) (a debug aid; HP.Sim has neither native).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ScriptedController)a;
                if (pc != 0) return Stop;
                if (self.Pawn != null) self.Pawn.bPhysicsAnimUpdate = false;
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP3.Engine
{
    public partial class AIScript
    {
        /// <summary>Engine.AIScript.GetMoveTarget: its AIMarker, else itself.</summary>
        public virtual HP.Sim.Engine.Actor GetMoveTarget() => (HP.Sim.Engine.Actor)myMarker ?? this;
    }
}

namespace HP.Game.HP3.HGame
{
    using HP.Game.HP3.GamePlay;

    public partial class HPScriptedSequence
    {
        /// <summary>HPScriptedSequence.SetActions: as ScriptedSequence's, the latent action becomes C.CurrentAction.</summary>
        public override void SetActions(ScriptedController C) => SetActionsImpl(C, true);

        /// <summary>HPScriptedSequence.PostBeginPlay: bStartInitialized → a controller (ControllerClass) starts the
        /// script with no pawn.</summary>
        public override void Global_PostBeginPlay()
        {
            if (!bStartInitialized) return;
            var S = Spawn(ControllerClass) as ScriptedController;
            if (S == null) return;
            S.SetNewScript(this);
            S.GotoState("Scripting");
        }
    }

    public partial class HPScriptedController
    {
        public new partial class Scripting
        {
            /// <summary>HPScriptedController.Scripting.UnPossess: as ScriptedController's, but the controller stays.</summary>
            public override void UnPossess(Controller c)
            {
                var self = (ScriptedController)c;
                self.Pawn?.Ue2UnPossessed();
                if (self.Pawn != null && self.PendingController != null)
                {
                    self.PendingController.bStasis = false;
                    self.PendingController.Possess(self.Pawn);
                }
                self.Pawn = null;
            }

            /// <summary>HPScriptedController.Scripting.CompleteAction: the action proceeds (GotoAction jumps) and Begin
            /// runs again.</summary>
            public override void CompleteAction(ScriptedController self)
            {
                if (self.CurrentAction != null) self.CurrentAction.ProceedToNextAction(self);
                else self.ActionNum++;
                self.GotoState("Scripting", "Begin");
            }

            public override void LeaveScripting(ScriptedController self)
            {
                self.UnPossess();
                self.GotoState(Name.None);
            }

            public override void Timer(Actor a)
            {
                // Super(ScriptedController).Timer
                var self = (ScriptedController)a;
                var ca = self.CurrentAction;
                if (ca == null) return;
                if (ca.WaitForPlayer() && self.CheckIfNearPlayer(ca.GetDistance())) self.CompleteAction();
                else if (ca.CompleteWhenTimer()) self.CompleteAction();
            }

            static ScriptedAction CurrentListAction(ScriptedController s)
                => s.SequenceScript != null && s.ActionNum >= 0 && s.ActionNum < s.SequenceScript.Actions.Count ? s.SequenceScript.Actions[s.ActionNum] : null;

            public override void PawnDied(HPScriptedController self, Pawn P)
            {
                if (self.Pawn != P) return;
                if (self.Pawn != null)
                {
                    self.SetLocation(self.Pawn.Location);
                    self.Pawn.Ue2UnPossessed();
                }
                self.Pawn = null;
                if (CurrentListAction(self) != null) return;
                // CM("... gonna kill pawn"): log not ported. bIsPlayer → Dead: a scripted controller is never a player.
            }

            public override void Destroyed(Actor a)
            {
                if (CurrentListAction((ScriptedController)a) != null) return;
                base.Destroyed(a);
            }
        }
    }
}
