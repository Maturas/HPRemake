using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// Hand port of kwGame.KWCutController (work/hp3/src/kwGame/KWCutController.uc): one thread of a KWCutScene. It loads
    /// its [Sequence_N] lines as KWScriptedAction objects (class "KWACTION_&lt;verb&gt;" in kwGame, else
    /// "HPACTION_&lt;verb&gt;" in HGame), possesses the pawn whose Tag is the PawnTag (the previous controller is kept as
    /// PendingController, in stasis, and gets the pawn back when the thread ends) and runs the actions (state Scripting,
    /// whose code is KWCutControllerII's in HP3: CutFactory.bUseOldCutscenes is false). Animation channels: H3.3 step 2.
    /// </summary>
    public partial class KWCutController : ISnapshotActorExtension
    {
        bool ISnapshotActorExtension.HasSnapshotExtension => Actions.Count > 0;

        void ISnapshotActorExtension.WriteSnapshotExtension(Snapshot.SnapWriter writer)
        {
            writer.I32(Actions.Count);
            foreach (var action in Actions)
            {
                writer.TypeRef(action?.GetType());
                if (action == null) continue;
                foreach (var field in Snapshot.Layout.For(action.GetType()).Fields)
                    writer.Value(field.FieldType, field.GetValue(action));
            }
            int IndexOf(KWScriptedAction action) => action == null ? -1 : Actions.IndexOf(action);
            writer.I32(IndexOf(CurrentAction));
            writer.I32(IndexOf(CurrentAnimation));
            if (this is KWCutControllerII modern) writer.I32(IndexOf(modern.CurrentAction));
        }

        void ISnapshotActorExtension.ReadSnapshotExtension(Snapshot.SnapReader reader)
        {
            int count = reader.I32();
            if (count < 1 || count > reader.Remaining / 4) throw new System.IO.InvalidDataException("invalid cutscene action count");
            for (int i = 0; i < count; i++)
            {
                var type = reader.TypeRef();
                KWScriptedAction action = null;
                if (type != null)
                {
                    if (!typeof(KWScriptedAction).IsAssignableFrom(type) || type.IsAbstract)
                        throw new System.IO.InvalidDataException("invalid cutscene action type");
                    action = (KWScriptedAction)Activator.CreateInstance(type);
                    foreach (var field in Snapshot.Layout.For(type).Fields)
                        field.SetValue(action, reader.Value(field.FieldType));
                }
                Actions.Add(action);
            }
            KWScriptedAction ReadAction()
            {
                int index = reader.I32();
                if (index == -1) return null;
                if ((uint)index >= (uint)Actions.Count) throw new System.IO.InvalidDataException("invalid cutscene action index");
                return Actions[index];
            }
            CurrentAction = ReadAction() as KWLatentScriptedAction;
            CurrentAnimation = ReadAction() as KWACTION_PlayAnim;
            if (this is KWCutControllerII modern) modern.CurrentAction = ReadAction();
        }

        public override void Ue2SnapshotRestored()
        {
            base.Ue2SnapshotRestored();
            // Older saves skipped the action objects. Resume their current action from its entry point.
            if (!bScriptLoaded || Actions.Count != 0 || !IsInState("Scripting")) return;
            LoadScript();
            GotoLabel("Begin");
        }

        public override void Global_BeginPlay() { FullBodyAnimChannel = 0; }

        public virtual void CLog(string Str) => CutLog.Add(XLevel, "[" + ScriptFileName + "." + pawntag + "]:" + Str);

        /// <summary>KWCutController.ClearScript: drop the actions; the pawn runs again (SetWalking(false); crouch: n/a).</summary>
        public virtual void ClearScript()
        {
            if (Actions.Count <= 0) return;
            Actions.Clear();
            ActionNum = 0;
            CurrentAction = null;
            CurrentAnimation = null;
            ScriptedFocus = null;
            if (Pawn != null) Pawn.Ue2SetWalking(false);
        }

        public virtual void PreDestroy() => ClearScript();

        /// <summary>KWCutController.ClearAnimation: stop controlling the pawn's animation (the cut-scene blend channels
        /// 20/21 fade out; the pawn plays its waiting animation unless it is idling) — channel blending: H3.3 step 2.</summary>
        public virtual void ClearAnimation()
        {
            AnimsRemaining = 0;
            bControlAnimations = false;
            CurrentAnimation = null;
            if (Pawn is KWPawn kp)
            {
                kp.CutAnimClear();
                if (FullBodyAnimChannel != 0) FullBodyAnimChannel = 21;
            }
        }

        public virtual void Global_DeliverCue(string cue) { }

        static Dictionary<string, Type> _actionTypes;

        /// <summary>DynamicLoadObject("KWGame.KWACTION_" + verb) or (ProjectActionString) "HGame.HPACTION_" + verb, by
        /// class name (case-insensitive).</summary>
        internal static Type FindActionClass(string verb)
        {
            if (_actionTypes == null)
            {
                var d = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in typeof(KWScriptedAction).Assembly.GetTypes())
                    if (typeof(KWScriptedAction).IsAssignableFrom(t) && !t.IsAbstract)
                        d[(t.Namespace?.EndsWith(".kwGame") == true ? "KWGame." : "HGame.") + t.Name] = t;
                _actionTypes = d;
            }
            if (string.IsNullOrEmpty(verb)) return null;
            if (_actionTypes.TryGetValue("KWGame.KWACTION_" + verb, out var c)) return c;
            if (_actionTypes.TryGetValue("HGame.HPACTION_" + verb, out c)) return c;
            return null;
        }

        /// <summary>
        /// KWCutController.LoadScript: PawnTag, then line_0.. until the first missing line; each line's first word picks
        /// the action class, the rest is passed to SerializeFrom. An unknown verb leaves a None action (the thread ends
        /// there, as in the original).
        /// </summary>
        public virtual void LoadScript()
        {
            ClearScript();
            string file = "Cutscenes\\" + ScriptFileName;
            CLog("Loading ScriptedSequence:" + ScriptFileName + "." + ScriptSequenceName);
            pawntag = XLevel.Localize(ScriptSequenceName, "PawnTag", file);
            for (int lineIndex = 0; ; lineIndex++)
            {
                string Line = XLevel.Localize(ScriptSequenceName, "line_" + lineIndex, file);
                if (InStr(Line, "<?") >= 0) break;
                string actionName = KWHelper.ParseDelimitedString(Line, " ", 1, false);
                var cls = FindActionClass(actionName);
                KWScriptedAction curAction = cls != null ? (KWScriptedAction)Activator.CreateInstance(cls) : null;
                if (curAction == null) CLog("Error. Invalid action name at line:" + (lineIndex + 1) + " " + actionName);
                string args = KWHelper.ParseDelimitedString(Line, " ", 2, true);
                if (curAction != null)
                {

                    curAction.DebugLineNumber = lineIndex;
                    if (Len(args) > 0) curAction.SerializeFrom(args);
                }
                Actions.Add(curAction);
            }
            bScriptLoaded = true;
        }

        /// <summary>
        /// KWCutController.Start: load; find the pawn by Tag (not found and not MAIN: error, the thread never runs); a
        /// player-controlled pawn is the one the player keeps (unless a switch names another); a BaseCam is the camera
        /// the scene drives; PreCutPossess; the current controller goes to stasis as PendingController (a pawn still
        /// held by another scene's controller is taken over with that one's pending controller); the HUD enters cut-scene
        /// mode; Possess; PostCutPossess; state Scripting.
        /// </summary>
        public virtual void Start()
        {
            if (!bScriptLoaded) LoadScript();
            Focus = null;
            var leadCamera = refMyCutScene.PlayerController?.Camera;
            KWPawn myPawn = leadCamera != null && !leadCamera.bDeleteMe && EqI(leadCamera.Tag.Text, pawntag) ? leadCamera : null;
            if (myPawn == null)
                foreach (var p in AllActors<KWPawn>())
                    if (!p.bDeleteMe && EqI(p.Tag.IsNone ? "None" : p.Tag.Text, pawntag)) { myPawn = p; break; }
            if (myPawn == null && !EqI(pawntag, "MAIN"))
            {
                CLog("ERROR: Cant find pawn with tag:" + pawntag);
                return;
            }
            Controller pc = null;
            if (myPawn != null)
            {
                if (myPawn.Controller is PlayerController && refMyCutScene.PawnPlayerWillControl == null)
                    refMyCutScene.PawnPlayerWillControl = myPawn;
                if (myPawn is BaseCam bc) refMyCutScene.CameraToBeControlled = bc;
                CLog("Possessing pawn:" + myPawn + ". Existing controller:" + myPawn.Controller + "  New:" + ObjectName);
                if (myPawn.Controller is KWCutController other)
                {
                    CLog("******ERROR:" + myPawn + " is already possessed by KWCutController:" + other);
                    pc = other.PendingController;
                    other.Pawn = null;
                    other.bStasis = true;
                }
                myPawn.PreCutPossess();
                PendingController = pc ?? myPawn.Controller;
                if (PendingController != null)
                {
                    PendingController.bStasis = true;
                    PendingController.Pawn = null;
                }
                if (PendingController is PlayerController ppc) Hp3Game.HudOf(ppc)?.StartCutScene();
                Possess(myPawn);
                myPawn.PostCutPossess();
            }
            GotoState("Scripting");
        }

        public virtual void Stop() { }

        public virtual Pawn GetInstigator() => Pawn ?? Instigator;

        public virtual Actor GetSoundSource() => (Actor)Pawn ?? Level.PlayerHeroActor;

        /// <summary>KWCutController.PlayCutsceneAnim: plays BaseAnim on the free cut-scene channel (20/21, cross-faded)
        /// and returns it. Channel blending is H3.3 step 2: here the pawn's animation is set directly.</summary>
        public virtual int PlayCutsceneAnim(Name BaseAnim, float AnimRate, float fTweenTime, bool bLoop)
        {
            FullBodyAnimChannel = FullBodyAnimChannel == 21 || FullBodyAnimChannel == 0 ? 20 : 21;
            if (Pawn is KWPawn kp) kp.CutPlayAnim(BaseAnim, AnimRate, fTweenTime, bLoop);
            return FullBodyAnimChannel;
        }

        public virtual void Global_LeaveScripting() { }
        public virtual void Global_CompleteAction() { }
        public virtual void Global_ForceFinish() { }
        public virtual bool Global_StillScripting() => false;
        public override void Global_UnPossess() { }
        public virtual void TakeControlOf(Pawn aPawn = default) { }

        /// <summary>
        /// KWCutController.DeliverLocalizedDialog: the subtitle text from HPdialog.int ([all] DlgID, a leading
        /// "[emotion]" stripped) and its duration — ScriptTimes.int's value when the voice exists in AllDialog, else the
        /// sound's duration, without a voice 3 s + 0.01 s per character; fDisplayDuration overrides. The subtitle goes to
        /// the hero controller's HUD (empty while skipping). The voice itself is not played (no sound in the sim; HP3
        /// audio is presentation, H3D3). Not ported: bump-line interruption, facial animation (HandleFacialExpression).
        /// </summary>
        public virtual float DeliverLocalizedDialog(string DlgID, bool bPlaySound, float fDisplayDuration, string IntFileName = default, bool No3D = default, Actor soundSource = default, bool bDefeatFacialAnim = default, bool bNoSubtitle = default)
        {
            var HeroController = Hp3Game.GetHeroController(XLevel);
            string dlgString = XLevel.Localize("all", DlgID, string.IsNullOrEmpty(IntFileName) ? "HPdialog" : IntFileName);
            float sndLen;
            bool haveSound = bPlaySound && XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + DlgID, out _, out float dur) && (sndLen = dur) >= 0f;
            if (haveSound)
            {
                string tstr = XLevel.Localize("all", DlgID, "scripttimes");
                sndLen = InStr(tstr, "<?") > -1 ? Hp3Game.SoundDuration(XLevel, "AllDialog." + DlgID) : ToFloat(tstr);
                // H3.8: soundSource (else the hero's camera).PlaySound(dlgSound, SLOT_Talk, 1.4, Radius 10000,
                // Attenuate false, No3D) as the original.
                var src = soundSource ?? (Actor)HeroController?.Camera;
                src?.PlaySound(new ObjRef("AllDialog." + DlgID), SoundSlot.Talk, 1.4f, false, 10000f, null, false, No3D);
            }
            else sndLen = Len(dlgString) * 0.01f + 3f;
            if (fDisplayDuration > 0f) sndLen = fDisplayDuration;
            if (InStr(dlgString, "]") > -1) dlgString = Mid(dlgString, InStr(dlgString, "]") + 1);
            if (!bNoSubtitle)
            {
                var hud = Hp3Game.HudOf(HeroController);
                if (hud != null) hud.SetSubtitleText(bDoForceFinish ? "" : dlgString, bDoForceFinish ? 0f : sndLen);
            }
            return sndLen;
        }

        // ------------------------------------------------------------------------------------------------
        // KWCutController.Scripting functions, shared with KWCutControllerII.Scripting (in UnrealScript a subclass's
        // state of the same name extends the parent's; the scaffold models the states separately, so II's state calls
        // these for the functions it does not override).

        /// <summary>Scripting.UnPossess: stop animating; PreCutUnPossess; the pawn is unpossessed; the pending
        /// controller leaves stasis and gets the pawn back (a hero controller through SwitchToPawn) and its HUD leaves
        /// cut-scene mode; PostCutUnPossess; the per-thread OnExit command; Pawn = None.</summary>
        internal void Scripting_UnPossess()
        {
            CLog("Unpossessing pawn:" + Pawn + ". Pending controller:" + PendingController);
            ClearAnimation();
            var p = Pawn;
            if (p == null) return;
            if (p is KWPawn kp0) kp0.PreCutUnPossess();
            p.Ue2UnPossessed();
            if (PendingController != null && !PendingController.bDeleteMe)
            {
                if (PendingController is PlayerController ppc) Hp3Game.HudOf(ppc)?.EndCutScene();
                PendingController.bStasis = false;
                if (PendingController is KWHeroController hc && p is KWPawn kp1) hc.SwitchToPawn(kp1, 0f);
                else PendingController.Possess(p);
            }
            if (p is KWPawn kp2)
            {
                kp2.PostCutUnPossess();
                string err = "";
                if (!string.IsNullOrEmpty(OnExitCommand) && !kp2.OnCutExitCommand(OnExitCommand, ref err)) CLog("******** Error with ExitCommand '" + err + "'");
            }
            Pawn = null;
        }

        /// <summary>Scripting.LeaveScripting: UnPossess, SloMo reset (not modelled), state Finished.</summary>
        internal void Scripting_LeaveScripting()
        {
            CLog("Ending Script.");
            UnPossess();
            GotoState("Finished");
        }

        /// <summary>
        /// Scripting.SetMoveTarget: Focus = ScriptedFocus; the action's target; MoveTarget = it (Focus too when none).
        /// **Not the original:** actorReachable/FindPathToward (UE2 path network: reach specs are not ported) — the move
        /// always goes straight for the target; a blocked move fails on its MoveTimer and KWCutControllerII then
        /// teleports the pawn there (bTeleportOnMoveFail, as the original does on failure).
        /// </summary>
        internal bool Scripting_SetMoveTarget(KWScriptedAction action)
        {
            Focus = ScriptedFocus;
            var NextMoveTarget = action?.GetMoveTargetFor(this);
            if (NextMoveTarget == null)
            {
                CLog("ERROR: " + Pawn + " GetMoveTargetFor failed");
                MoveTarget = null;
                return false;
            }
            if (Focus == null) Focus = NextMoveTarget;
            MoveTarget = NextMoveTarget;
            return true;
        }

        /// <summary>Scripting.EndState: reset run/walk animation overrides (KWAction_SetRunAnims/SetWalkAnims): RunAnims
        /// cleared, WalkAnims back to the class defaults (H3.CHK2: was empty).</summary>
        internal void Scripting_EndState()
        {
            if (!(Pawn is KWPawn kp)) return;   // KWPawn = KWPawn(Pawn): None for other pawns (accessed-none in the original)
            if (bResetRunAnims)
                for (int i = 0; i < 4; i++) kp.RunAnims[i] = Name.None;
            if (bResetWalkAnims)
            {
                var d = CutMoveAnims.DefaultWalkAnims(kp);
                for (int i = 0; i < 4; i++) kp.WalkAnims[i] = d[i];
            }
        }

        public partial class Scripting
        {
            public override bool StillScripting(KWCutController self) => true;
            public override void UnPossess(Controller self) => ((KWCutController)self).Scripting_UnPossess();
            public override void LeaveScripting(KWCutController self) => self.Scripting_LeaveScripting();
            public override bool SetMoveTarget(KWCutController self) => self.Scripting_SetMoveTarget(self.CurrentAction);
            public override void AbortScript(KWCutController self) => self.LeaveScripting();
            public override void EndState(Actor self) => ((KWCutController)self).Scripting_EndState();
        }

        public partial class Finished
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Finished code: tell the scene (it ends when every thread has finished).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (KWCutController)a;
                if (pc == 0)
                {
                    self.CLog("Finished");
                    self.refMyCutScene?.NotifyControllerFinished();
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of kwGame.KWCutControllerII (work/hp3/src/kwGame/KWCutControllerII.uc), HP3's cut-scene thread: each
    /// action is Init'ed; actions that move (MoveTo/RunTo/WalkTo) drive the pawn with MoveToward (a failed move
    /// teleports), turning actions FinishRotation, the rest wait until the action reports bFinished (polled every
    /// 0.01 s); events (Trigger, Timer, AnimEnd, cues, Tick for ticked actions) go to the current action.
    /// </summary>
    public partial class KWCutControllerII
    {
        public virtual bool StillHaveActions() => ActionNum < Actions.Count;

        public virtual KWScriptedAction GetCurrentAction() => ActionNum >= 0 && ActionNum < Actions.Count ? Actions[ActionNum] : null;

        public override void Init() { }

        /// <summary>The movement target of the current action (Scripting.SetMoveTarget through II's CurrentAction).</summary>
        bool SetMoveTargetII() => Scripting_SetMoveTarget(CurrentAction);

        public new partial class Scripting
        {
            public override bool StillScripting(KWCutController self) => true;
            public override void UnPossess(Controller self) => ((KWCutController)self).Scripting_UnPossess();
            public override void LeaveScripting(KWCutController self) => self.Scripting_LeaveScripting();
            public override bool SetMoveTarget(KWCutController self) => ((KWCutControllerII)self).SetMoveTargetII();
            public override void AbortScript(KWCutController self) => self.LeaveScripting();
            public override void EndState(Actor self) => ((KWCutController)self).Scripting_EndState();

            /// <summary>II.Scripting.ForceFinish: bDoForceFinish; the current action skips to its end.</summary>
            public override void ForceFinish(KWCutController self)
            {
                var me = (KWCutControllerII)self;
                me.bDoForceFinish = true;
                me.CurrentAction?.ForceFinish(me);
            }

            /// <summary>II.Scripting.Tick: ticked actions get OnTick, else Tick is disabled.</summary>
            public override void Tick(Actor self, float DeltaTime)
            {
                var me = (KWCutControllerII)self;
                if (me.CurrentAction == null || !me.CurrentAction.bRequiresTick) me.Disable("Tick");
                else me.CurrentAction.OnTick(DeltaTime);
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => ((KWCutControllerII)self).CurrentAction?.OnTrigger(Other);

            public override void Timer(Actor self) => ((KWCutControllerII)self).CurrentAction?.OnTimer();

            /// <summary>II.Scripting.AnimEnd(Channel): the action hears it; the cut-scene channel ending replays a looping/
            /// held animation or clears (channels: step 2 — channel 0 is passed).</summary>
            public override void AnimEnd(Actor self)
            {
                var me = (KWCutControllerII)self;
                int Channel = me.FullBodyAnimChannel;
                me.CurrentAction?.OnAnimEnd(Channel);
                if (me.CurrentAnimation == null || !me.CurrentAnimation.PawnPlayBaseAnim(me, false)) me.ClearAnimation();
            }

            public override void DeliverCue(KWCutController self, string cue) => ((KWCutControllerII)self).CurrentAction?.OnCue(cue);

            /// <summary>II.Scripting.CompleteAction: ActionFinished, then ProceedToNextAction (or just the next index).</summary>
            public override void CompleteAction(KWCutController self)
            {
                var me = (KWCutControllerII)self;
                var a = me.CurrentAction;
                if (a != null)
                {
                    a.ActionFinished(me);
                    a.ProceedToNextAction(me);
                }
                else me.ActionNum++;
            }

            // Labels: Begin/Loop share pc 0; KeepMoving 1; NextAction 2. Internal resume points ≥ 100.
            static readonly string[] _labels = { "Begin", "KeepMoving", "NextAction", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>KWCutControllerII.Scripting state code (see the class summary).</summary>
            public override int Code(Actor a, int pc)
            {
                var me = (KWCutControllerII)a;
                switch (pc)
                {
                    case 0:   // Begin: / Loop:
                    case 3:
                        me.CurrentAction = me.GetCurrentAction();
                        if (me.CurrentAction == null)
                        {
                            me.LeaveScripting();
                            return Stop;   // state changed (Finished)
                        }
                        me.CurrentAction.Init(me);
                        if (me.CurrentAnimation != null) me.CurrentAnimation.SetCurrentAnimationFor(me);
                        me.CLog("[" + me.ActionNum + "]" + me.CurrentAction.GetActionString());
                        if (me.CurrentAction.bFinished) goto case 2;
                        if (me.CurrentAnimation == null) me.ClearAnimation();
                        if (me.CurrentAction.bRequiresTick) me.Enable("Tick"); else me.Disable("Tick");
                        if (me.CurrentAction.MoveToGoal())
                        {
                            me.Pawn?.SetMovementPhysics();
                            me.Ue2WaitForLanding();
                            return 1;
                        }
                        if (me.CurrentAction.TurnToGoal())
                        {
                            me.Focus = me.CurrentAction.GetMoveTargetFor(me);
                            me.FinishRotation();
                            return 110;
                        }
                        if (me.Pawn != null) me.Pawn.Acceleration = Vector.Zero;
                        goto case 120;

                    case 1:   // KeepMoving:
                        me.SetMoveTargetII();
                        if (me.MoveTarget == null)
                        {
                            me.CLog(me.ObjectName + " ERROR: no MoveTarget");
                            goto case 2;
                        }
                        if (me.bDoForceFinish)
                        {
                            (me.Pawn as KWPawn)?.SnapRotToActor(me.MoveTarget);
                            me.Sleep(0f);
                            me.bMoveToSuccess = false;
                            return 101;
                        }
                        me.MoveToward(me.MoveTarget, me.Focus, false, me.Pawn != null && me.Pawn.bIsWalking);
                        return 101;

                    case 101:   // after the move
                        if (!me.bMoveToSuccess)
                        {
                            if (me.bDoForceFinish)
                            {
                                if (me.MoveTarget == me.lastMoveTarget) me.MoveTarget = me.CurrentAction.GetMoveTargetFor(me);
                                else me.lastMoveTarget = me.MoveTarget;
                            }
                            if (me.bTeleportOnMoveFail && me.Pawn != null && me.MoveTarget != null)
                            {
                                if (!Hp3Game.FancySetLocation(me.Pawn, me.MoveTarget.Location, true))
                                    Hp3Game.FancySetLocation(me.Pawn, me.MoveTarget.Location, false);
                                me.CLog("Cutscene MoveTo fail for " + me.Pawn.ObjectName + ". Had to teleport to:" + me.MoveTarget.ObjectName);
                                me.bMoveToSuccess = true;
                            }
                            if (me.Pawn != null) { me.Pawn.Velocity = Vector.Zero; me.Pawn.Acceleration = Vector.Zero; }
                        }
                        if (me.MoveTarget != me.CurrentAction.GetMoveTargetFor(me) || !me.bMoveToSuccess)
                        {
                            me.Sleep(0f);
                            return 1;
                        }
                        me.CurrentAction.bFinished = true;
                        goto case 120;

                    case 110:   // after FinishRotation
                        me.CurrentAction.bFinished = true;
                        goto case 120;

                    case 120:   // while (!CurrentAction.bFinished) Sleep(0.01)
                        if (me.CurrentAction != null && !me.CurrentAction.bFinished)
                        {
                            me.Sleep(0.01f);
                            return 120;
                        }
                        goto case 2;

                    case 2:   // NextAction:
                        me.CompleteAction();
                        if (me.GetStateName() != "Scripting") return Stop;
                        if (me.StillHaveActions()) goto case 3;
                        me.LeaveScripting();
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
