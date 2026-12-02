using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;
using static HP.Game.HP1.UStr;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.CutScene (work/hp1/src/HPBase/CutScene.uc), the cut-scene command interpreter: up to 7
    /// cast members run their own 40-line scripts in parallel, one command per member per tick, synchronised by cues.
    /// Spec: docs/specs/hp1-cutscenes.md.
    /// <para>UnrealScript out-parameters are copy-in/copy-out (UObject::CallFunction copies them back when the callee
    /// returns), so <see cref="runActors"/> passes each CutCast as a copy and writes it back afterwards, exactly like the
    /// original's <c>handleCast(cast[i], ...)</c>: a CutCue issued for the same member during its own command is
    /// overwritten by the copy-back.</para>
    /// </summary>
    public partial class CutScene
    {
        /// <summary>HPBase.CutScene.DebugPrint: PlayerHarry.ClientMessage (no visible effect, StoryEngine.ClientMessage).</summary>
        public virtual void DebugPrint(string Str) => PlayerHarry.ClientMessage(Str);

        /// <summary>HPBase.CutScene.UpdateHistory: one debug line per tick that ran a command (console only).</summary>
        public virtual void UpdateHistory()
        {
            if (!bHistoryUpdate) return;
            bHistoryUpdate = false;
            string tstr = nHistory + ":";
            nHistory++;
            for (int i = 0; i < 7; i++)
                if (Cast[i].actorName != null) tstr = tstr + CastStates[i].op + " " + CastStates[i].Arg + "|";
            DebugPrint(tstr);
        }

        /// <summary>HPBase.CutScene.PaddString: left(str, ln) padded with spaces to ln.</summary>
        public virtual string PaddString(string Str, int ln)
        {
            string tstr = Left(Str, ln);
            while (Len(tstr) < ln) tstr = tstr + " ";
            return tstr;
        }

        /// <summary>HPBase.CutScene.RecordCommand: debug history of the current cast member's last command.</summary>
        public virtual void RecordCommand(CUT_COMMAND Command, string op, string var1)
        {
            if (Command == CUT_COMMAND.CUT_NONE) return;
            CastStates[iCurCast].lastCommand = Command;
            CastStates[iCurCast].op = PaddString(Left(op, 6), 6);
            CastStates[iCurCast].Arg = PaddString(Left(var1, 12), 12);
            bHistoryUpdate = true;
        }

        /// <summary>HPBase.CutScene.CutSkip: every member's wait time to 0.</summary>
        public override void CutSkip()
        {
            for (int i = 0; i < 7; i++) Cast[i].fNextActionTime = 0f;
        }

        /// <summary>HPBase.CutScene.PostBeginPlay: not playing; bDelayLevelFadeIn holds the level fade; bLevelLoadStarts plays.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            bPlaying = false;
            if (bDelayLevelFadeIn && PlayerHarry != null) PlayerHarry.FadeRate = 0f;
            if (bLevelLoadStarts) StartPlaying();
        }

        /// <summary>
        /// HPBase.CutScene.parseCutLine: caps the line, splits at the first space into op and var1, maps op to a
        /// command (unknown → CUT_ERROR) and records it.
        /// </summary>
        public virtual void parseCutLine(string Line, ref CUT_COMMAND Command, ref string var1)
        {
            string op;
            Line = Caps(Line);
            int p = InStr(Line, " ");
            if (p != -1)
            {
                op = Left(Line, p);
                var1 = Right(Line, Len(Line) - (p + 1));
            }
            else
            {
                op = Line;
                var1 = "";
            }
            switch (op)
            {
                case "": case "NONE": Command = CUT_COMMAND.CUT_NONE; break;
                case "GOTO": case "TELEPORT": Command = CUT_COMMAND.CUT_GOTO; break;
                case "MOVETO": Command = CUT_COMMAND.CUT_MOVETO; break;
                case "FACE": Command = CUT_COMMAND.CUT_FACE; break;
                case "TURNTO": Command = CUT_COMMAND.CUT_TURNTO; break;
                case "ANIMATE": Command = CUT_COMMAND.CUT_ANIMATE; break;
                case "SAY": Command = CUT_COMMAND.CUT_SAY; break;
                case "TEXT": Command = CUT_COMMAND.CUT_TEXT; break;
                case "SOUND": Command = CUT_COMMAND.CUT_SOUND; break;
                case "CUE": Command = CUT_COMMAND.CUT_CUE; break;
                case "WAITFOR": Command = CUT_COMMAND.CUT_WAITFOR; break;
                case "SLEEP": Command = CUT_COMMAND.CUT_SLEEP; break;
                case "CAPTURE": Command = CUT_COMMAND.CUT_CAPTURE; break;
                case "RELEASE": Command = CUT_COMMAND.CUT_RELEASE; break;
                case "CHANGELEVEL": Command = CUT_COMMAND.CUT_CHANGELEVEL; break;
                case "TRIGGER": Command = CUT_COMMAND.CUT_TRIGGER; break;
                case "PREFACE": Command = CUT_COMMAND.CUT_PREFACE; break;
                case "SETIDLE": Command = CUT_COMMAND.CUT_SETIDLE; break;
                case "SETWALK": Command = CUT_COMMAND.CUT_SETWALK; break;
                case "TALK": case "TALK0": case "TALK1": case "TALK2": case "TALK3": case "TALK4": case "TALK5": case "TALK6":
                    Command = CUT_COMMAND.CUT_TALK; break;
                case "CAMRESTORE": Command = CUT_COMMAND.CUT_CAMRESTORE; break;
                case "CAMSPEED": Command = CUT_COMMAND.CUT_CAMSPEED; break;
                case "CAMPROX": Command = CUT_COMMAND.CUT_CAMPROX; break;
                case "EMOTE": case "EMOTE0": case "EMOTE1": case "EMOTE2": case "EMOTE3": case "EMOTE4": case "EMOTE5": case "EMOTE6":
                    Command = CUT_COMMAND.CUT_EMOTE; break;
                case "FADEIN": Command = CUT_COMMAND.CUT_FADEIN; break;
                case "FADEOUT": Command = CUT_COMMAND.CUT_FADEOUT; break;
                default: Command = CUT_COMMAND.CUT_ERROR; break;
            }
            if (Command != CUT_COMMAND.CUT_NONE) RecordCommand(Command, op, var1);
        }

        /// <summary>
        /// An actor reference as script reads it after the actor was destroyed: None (ULevel::CleanupDestroyed clears
        /// every reference to a destroyed actor). E.g. Lev2_fire1's NorbertHatchCutscene "turnto flute" after Harry
        /// picked the flute up: the original skips the turn at once (f1_card_hatch).
        /// </summary>
        static Actor Live(Actor a) => a != null && a.bDeleteMe ? null : a;

        /// <summary>
        /// HPBase.CutScene.lookupTarget: "HARRY" = playerHarry; then cast aliases (members 0..6), location aliases,
        /// "CAST&lt;n&gt;" (n &lt; 6) and "LOC&lt;n&gt;" (n &lt; 40); else None (with an error message).
        /// </summary>
        public virtual Actor lookupTarget(string Str)
        {
            int n;
            Str = Caps(Str);
            if (Str == "HARRY") return PlayerHarry;
            for (int i = 0; i < 7; i++)
                if (Caps(Cast[i].alias) == Str) return Live(Cast[i].actorName);
            for (int i = 0; i < 40; i++)
                if (Locs[i].locName != null && Caps(Locs[i].alias) == Str) return Live(Locs[i].locName);
            if (InStr(Str, "CAST") != -1 && Left(Str, 4) == "CAST")
            {
                n = ToInt(Mid(Str, 4, 4));
                if (n < 6) return n >= 0 ? Live(Cast[n].actorName) : null;
            }
            if (InStr(Str, "LOC") != -1 && Left(Str, 3) == "LOC")
            {
                n = ToInt(Mid(Str, 3, 3));
                if (n < 40) return n >= 0 ? Live(Locs[n].locName) : null;
            }
            PlayerHarry.ClientMessage("Failed to lookup target:" + Str);
            return null;
        }

        /// <summary>HPBase.CutScene.findDelimText: text between the first startToken and the first endToken.</summary>
        public virtual bool findDelimText(string Line, ref string Text, string startToken, string endToken)
        {
            int start = InStr(Line, startToken);
            if (start < 0) return false;
            int end = InStr(Line, endToken);
            if (end > 0 && end > start)
            {
                Text = Mid(Line, start + 1, (end - start) - 1);
                return true;
            }
            return false;
        }

        /// <summary>HPBase.CutScene.handleCamSpeed: "CamSpeed &lt;speed&gt; [&lt;rotspeed&gt;]" on a camera member.</summary>
        public virtual void handleCamSpeed(ref CutCast me, string Line)
        {
            var cam = me.actorName as BaseCam;
            if (cam == null) return;
            if (InStr(Line, " ") < 0)
            {
                cam.SetCameraSpeed(ToFloat(Line));
            }
            else
            {
                string var1 = Left(Line, InStr(Line, " "));
                string var2 = Mid(Line, InStr(Line, " ") + 1);
                cam.SetCameraSpeed(ToFloat(var1));
                cam.SetCameraRotSpeed(ToFloat(var2));
            }
        }

        /// <summary>HPBase.CutScene.handleCamProx: "CamProx &lt;distance&gt;" on a camera member.</summary>
        public virtual void handleCamProx(ref CutCast me, string Line)
        {
            var cam = me.actorName as BaseCam;
            if (cam == null)
            {
                if (bDebugScript) PlayerHarry.ClientMessage("CamProx called on non camera actor");
                return;
            }
            if (bDebugScript) PlayerHarry.ClientMessage("Setting CamProx to:" + ToFloat(Line));
            cam.SetCutCameraProx(ToFloat(Line));
        }

        /// <summary>
        /// HPBase.CutScene.handleCast: one step of one cast member — clear a satisfied wait (cue already issued), count
        /// down the wait time, then parse and execute the member's current line and advance to the next (finished after
        /// line 39). Commands: docs/specs/hp1-cutscenes.md §2.
        /// </summary>
        public virtual void handleCast(ref CutCast me, string Line, float fDeltaTime)
        {
            Rotator newHeading;
            CUT_COMMAND command = CUT_COMMAND.CUT_NONE;
            string var1 = "";
            Actor target;
            float delay;
            Actor tempActor;
            int tempNum;
            string AutoCue;

            if (me.actorName == null)
            {
                me.bFinished = true;
                return;
            }
            if (me.bWaiting)
            {
                for (int i = 0; i < numOldCues; i++)
                {
                    if (EqI(OldCues[i], me.strWaitingFor))
                    {
                        me.bWaiting = false;
                        me.strWaitingFor = "";
                    }
                }
            }
            if (me.bWaiting || me.bFinished) return;

            me.fNextActionTime -= fDeltaTime;
            if (me.fNextActionTime > 0.0f) return;

            parseCutLine(Line, ref command, ref var1);
            if (command == CUT_COMMAND.CUT_ERROR) PlayerHarry.ClientMessage("CutScene:Error parsing:" + Line);

            if (command == CUT_COMMAND.CUT_CAMSPEED) handleCamSpeed(ref me, var1);
            else if (command == CUT_COMMAND.CUT_CAMPROX) handleCamProx(ref me, var1);

            switch (command)
            {
                case CUT_COMMAND.CUT_NONE:
                    break;
                case CUT_COMMAND.CUT_TRIGGER:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutTrigger:Event name=" + var1);
                    BroadcastTrigger(var1);
                    break;
                case CUT_COMMAND.CUT_GOTO:
                    target = lookupTarget(var1);
                    if (target == null) PlayerHarry.ClientMessage("CutGoto: Invalid Target->" + var1);
                    if (me.actorName is BaseCam gcam)
                    {
                        if (preFaceActor != null)
                        {
                            // Accessed None on a bad target: the original logs and continues with zero vectors.
                            newHeading = ToRotator(Normal(preFaceActor.Location - LocationOf(target)));
                            gcam.DirectionActor = preFaceActor;
                            me.actorName.DesiredRotation = newHeading;
                            me.actorName.SetRotation(newHeading);
                            preFaceActor = null;
                        }
                        gcam.PositionActor = target;
                        gcam.SetLocation(LocationOf(target));
                    }
                    else me.actorName.SetLocation(LocationOf(target));
                    break;
                case CUT_COMMAND.CUT_MOVETO:
                    target = lookupTarget(var1);
                    if (target == null) PlayerHarry.ClientMessage("CutMoveTo: Invalid Target" + me.actorName + "->" + var1);
                    // The cue the MoveTo callbacks will issue: string(nCurAction) $ string(actorName).
                    AutoCue = me.nCurAction + me.actorName.ObjectName.Text;
                    if (me.actorName is baseChar mchar) mchar.CutMoveTo(target, this, AutoCue);
                    else if (me.actorName is baseHarry mharry) mharry.CutMoveTo(target, this, AutoCue);
                    else if (me.actorName is BaseCam mcam)
                    {
                        mcam.CutMoveTo(target, this, AutoCue);
                        if (preFaceActor != null)
                        {
                            mcam.DirectionActor = preFaceActor;
                            preFaceActor = null;
                        }
                    }
                    me.bWaiting = true;
                    me.strWaitingFor = AutoCue;
                    break;
                case CUT_COMMAND.CUT_TURNTO:
                    target = lookupTarget(var1);
                    if (target == null) PlayerHarry.ClientMessage("CutTurnTo: Invalid Target" + me.actorName + "->" + var1);
                    AutoCue = me.nCurAction + me.actorName.ObjectName.Text;
                    if (me.actorName is BaseCam tcam) tcam.DirectionActor = target;
                    else if (me.actorName is baseChar tchar)
                    {
                        tchar.CutTurnTo(target, this, AutoCue);
                        me.bWaiting = true;
                        me.strWaitingFor = AutoCue;
                    }
                    else if (me.actorName is baseHarry tharry)
                    {
                        tharry.CutTurnTo(target, this, AutoCue);
                        me.bWaiting = true;
                        me.strWaitingFor = AutoCue;
                    }
                    break;
                case CUT_COMMAND.CUT_CHANGELEVEL:
                    // baseConsole(playerHarry.player.console).ChangeLevel(var1, true) = HPConsole.ChangeLevel →
                    // Level.ServerTravel; the host travels (event + Level.NextURL; broom-level skip in Hp1LevelFlow).
                    Hp1LevelFlow.ChangeLevel((Actor)PlayerHarry ?? this, var1, true);
                    break;
                case CUT_COMMAND.CUT_ANIMATE:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutAnimate:Animation Name=" + var1);
                    if (me.actorName is baseChar achar) achar.CutAnimate(ToName(var1), this, "Ignore");
                    else if (me.actorName is baseHarry aharry) aharry.CutAnimate(ToName(var1), this, "Ignore");
                    break;
                case CUT_COMMAND.CUT_SOUND:
                    break;
                case CUT_COMMAND.CUT_CUE:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutCue:" + var1);
                    CutCue(var1);
                    break;
                case CUT_COMMAND.CUT_PREFACE:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutPreFace:" + me.actorName + "->" + var1);
                    target = lookupTarget(var1);
                    if (target == null) PlayerHarry.ClientMessage("CutPreFace: Invalid Target" + me.actorName + "->" + var1);
                    if (!(me.actorName is BaseCam)) PlayerHarry.ClientMessage("CutPreFace ERROR:Actor is not a Camera:" + me.actorName);
                    preFaceActor = target;
                    break;
                case CUT_COMMAND.CUT_FACE:
                    target = lookupTarget(var1);
                    if (target == null) PlayerHarry.ClientMessage("CutFace: Invalid Target" + me.actorName + "->" + var1);
                    newHeading = ToRotator(Normal(LocationOf(target) - me.actorName.Location));
                    if (me.actorName is BaseCam fcam)
                    {
                        fcam.DirectionActor = target;
                        me.actorName.DesiredRotation = newHeading;
                        me.actorName.SetRotation(newHeading);
                    }
                    else
                    {
                        newHeading.Pitch = 0;
                        me.actorName.DesiredRotation = newHeading;
                        me.actorName.SetRotation(newHeading);
                    }
                    break;
                case CUT_COMMAND.CUT_CAPTURE:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutFreeze:");
                    if (me.actorName is baseHarry)
                    {
                        var hud = PlayerHarry.CutHud();
                        if (hud != null) { hud.bCutSceneMode = true; hud.curCutScene = this; }
                        PlayerHarry.CutDoIdle();
                        CoopCutScene.Capture(this);
                    }
                    else if (me.actorName is BaseCam ccam) ccam.EnterCutState(null, null);
                    else if (me.actorName is baseChar cchar) cchar.CutCapture();
                    break;
                case CUT_COMMAND.CUT_RELEASE:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutUnFreeze:");
                    if (me.actorName is baseHarry)
                    {
                        var hud = PlayerHarry.CutHud();
                        if (hud != null) { hud.bCutSceneMode = false; hud.curCutScene = null; }
                        PlayerHarry.CutRelease();
                        CoopCutScene.Release(this);
                    }
                    else if (me.actorName is BaseCam rcam) rcam.ExitCutState();
                    else if (me.actorName is baseChar rchar) rchar.CutRelease();
                    break;
                case CUT_COMMAND.CUT_SAY:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutSay:" + var1);
                    me.fNextActionTime = NarratorSay(var1);
                    break;
                case CUT_COMMAND.CUT_TALK:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutSay:" + var1);
                    // Which member talks: "TALK<n>" names cast n, plain "TALK" the member itself (Line keeps its case).
                    tempNum = Asc(Mid(Line, 4, 4));
                    if (tempNum >= '0' && tempNum <= '9') tempActor = CastActor(ToInt(Mid(Line, 4, 4)));
                    else tempActor = me.actorName;
                    theNarrator?.NoteTalker(tempActor, var1); // Not the original: presentation only (speaker names)
                    delay = NarratorSay(var1);
                    if (tempActor is baseChar talker) talker.CutDoTalk(delay);
                    me.fNextActionTime = delay;
                    break;
                case CUT_COMMAND.CUT_EMOTE:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutEmote:" + var1);
                    tempNum = Asc(Mid(Line, 5, 5));
                    if (tempNum >= '0' && tempNum <= '9') tempActor = CastActor(ToInt(Mid(Line, 5, 5)));
                    else tempActor = me.actorName;
                    if (tempActor is baseChar emoter)
                    {
                        delay = emoter.DoEmoteLine(Line);
                        me.fNextActionTime = delay;
                    }
                    else PlayerHarry.ClientMessage("ERROR:Emote on non-baseChar:" + tempActor);
                    break;
                case CUT_COMMAND.CUT_TEXT:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutText:" + var1);
                    PlayerHarry.ReceiveIconMessage(ObjRef.None, var1, 4.0f);
                    break;
                case CUT_COMMAND.CUT_WAITFOR:
                    if (bDebugScript) PlayerHarry.ClientMessage("Waiting for Cue:" + var1);
                    me.bWaiting = true;
                    me.strWaitingFor = Caps(var1);
                    break;
                case CUT_COMMAND.CUT_SLEEP:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutSleep for:" + var1);
                    me.fNextActionTime = ToFloat(var1);
                    break;
                case CUT_COMMAND.CUT_SETIDLE:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutSetIdle:Animation Name=" + var1);
                    if (me.actorName is baseChar ichar) ichar.CutSetIdleAnim(ToName(var1));
                    else PlayerHarry.ClientMessage("Error CutSetIdle:Doesnt work on none BaseChar");
                    break;
                case CUT_COMMAND.CUT_SETWALK:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutSetWalk:Animation Name=" + var1);
                    if (me.actorName is baseChar wchar) wchar.CutSetWalkAnim(ToName(var1));
                    else PlayerHarry.ClientMessage("Error CutSetWalk:Doesnt work on non BaseChars");
                    break;
                case CUT_COMMAND.CUT_CAMRESTORE:
                    if (bDebugScript) PlayerHarry.ClientMessage("CutCamRestore:");
                    if (me.actorName is BaseCam rscam) rscam.RestoreStateWithoutPop(true);
                    else PlayerHarry.ClientMessage("CutCamRestore:Error. Called on non-Camera");
                    break;
                case CUT_COMMAND.CUT_FADEIN:
                    PlayerHarry.ClientFadeIn(Vec(0, 0, 0), ToFloat(var1));
                    break;
                case CUT_COMMAND.CUT_FADEOUT:
                    PlayerHarry.ClientFadeOut(Vec(0, 0, 0), ToFloat(var1));
                    break;
            }

            me.nCurAction++;
            if (me.nCurAction >= 40) me.bFinished = true;
        }

        /// <summary>cast[n].actorName with UnrealScript's out-of-range array read (logged, returns the default: None).</summary>
        Actor CastActor(int n) => n >= 0 && n < Cast.Length ? Cast[n].actorName : null;

        /// <summary>target.location where target may be None (Accessed None: the original reads a zero vector).</summary>
        static Vector LocationOf(Actor a) => a != null ? a.Location : Vector.Zero;

        /// <summary>
        /// HPBase.CutScene.CutCue: remember the cue (caps) in OldCues and release every member waiting for it.
        /// More than MAX_OLD_CUES cues only log (the array index then writes past the end, which UnrealScript ignores).
        /// </summary>
        public override void CutCue(string cue)
        {
            cue = Caps(cue);
            if (numOldCues < OldCues.Length) OldCues[numOldCues] = cue;
            numOldCues++;
            for (int i = 0; i < 7; i++)
            {
                if (Cast[i].bWaiting && Cast[i].strWaitingFor == cue)
                {
                    Cast[i].bWaiting = false;
                    Cast[i].strWaitingFor = "";
                }
            }
        }

        /// <summary>
        /// HPBase.CutScene.runActors: members 0..6 in order (each as a copy-in/copy-out out-parameter), then
        /// FinishPlaying when none is left, then the debug history.
        /// </summary>
        public virtual void runActors(float fDeltaTime)
        {
            bool bAllFinished = true;
            for (int i = 0; i < 7; i++)
            {
                if (Cast[i].bFinished) continue;
                iCurCast = i;
                var me = Cast[i];
                handleCast(ref me, ScriptOf(i)[me.nCurAction] ?? "", fDeltaTime);
                Cast[i] = me;
                bAllFinished = false;
            }
            if (bAllFinished) FinishPlaying();
            UpdateHistory();
        }

        string[] ScriptOf(int i)
        {
            switch (i)
            {
                case 0: return Cast0Script;
                case 1: return Cast1Script;
                case 2: return Cast2Script;
                case 3: return Cast3Script;
                case 4: return Cast4Script;
                case 5: return Cast5Script;
                default: return Cast6Script;
            }
        }

        /// <summary>HPBase.CutScene.Tick: run the cast while playing.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (!bPlaying) return;
            runActors(DeltaTime);
        }

        /// <summary>HPBase.CutScene.Touch: a baseHarry touching starts it when bTouchStarts.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (bTouchStarts && Other is baseHarry) StartPlaying();
        }

        /// <summary>HPBase.CutScene.Trigger: starts it when bTriggerStarts.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bTriggerStarts) StartPlaying();
        }

        /// <summary>
        /// <c>theNarrator.DeliverDialog(id)</c> (CUT_SAY / CUT_TALK). A map without a baseNarrator (the Quidditch maps)
        /// gets None from StartPlaying ("Cant find narrator"): the call is Accessed None in the original — nothing is said
        /// and the result reads 0.
        /// </summary>
        float NarratorSay(string id) => theNarrator != null ? theNarrator.DeliverDialog(id) : 0f;

        /// <summary>HPBase.CutScene.StartPlaying: find the narrator; start once (bPlayOnce) or again after a reset.</summary>
        public virtual void StartPlaying()
        {
            if (theNarrator == null)
            {
                foreach (var n in AllActors<baseNarrator>()) { theNarrator = n; break; }
            }
            if (!bPlaying && bCanPlay)
            {
                if (bPlayOnce) bCanPlay = false;
                bPlaying = true;
                DebugPrint("CutScene start:" + ObjectName.Text);
            }
        }

        /// <summary>HPBase.CutScene.Reset: rewind every member and forget the cues; normal game speed.</summary>
        public virtual void Reset()
        {
            bCanPlay = true;
            bPlaying = false;
            for (int i = 0; i < 7; i++)
            {
                Cast[i].nCurAction = 0;
                Cast[i].fNextActionTime = 0f;
                Cast[i].bWaiting = false;
                Cast[i].strWaitingFor = "";
                Cast[i].bFinished = false;
            }
            for (int i = 0; i < MAX_OLD_CUES; i++) OldCues[i] = "";
            numOldCues = 0;
            PlayerHarry.NormalSpeed();
        }

        /// <summary>HPBase.CutScene.FinishPlaying: normal speed, stop (and reset unless bPlayOnce), report others still playing.</summary>
        public virtual void FinishPlaying()
        {
            PlayerHarry.NormalSpeed();
            DebugPrint("CutScene finish:" + ObjectName.Text);
            bPlaying = false;
            if (!bPlayOnce) Reset();
            foreach (var cs in AllActors<CutScene>())
            {
                if (cs.bPlaying)
                {
                    DebugPrint(" CutScene '" + cs.ObjectName.Text + "' still playing");
                    cs.ReportRunningCastMembers();
                }
            }
        }

        /// <summary>HPBase.CutScene.ReportRunningCastMembers: debug lines for unfinished members.</summary>
        public virtual void ReportRunningCastMembers()
        {
            for (int i = 0; i < 7; i++)
                if (!Cast[i].bFinished) DebugPrint("  Cast " + i + " not finished.  nCurAction:" + Cast[i].nCurAction);
        }
    }
}
