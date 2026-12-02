using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Debug output of the HP2 cut-scene interpreter (CutScene.CutSceneLog, CutScript.CutLog/CutError: ClientMessage + log
    /// lines in the original). Not simulated; errors are kept per world so tests can assert a scene ran clean.
    /// </summary>
    public static class CutDiagnostics
    {
        static readonly ConditionalWeakTable<World, List<string>> _errors = new ConditionalWeakTable<World, List<string>>();

        /// <summary>The CutError lines of a world so far (thread name + message).</summary>
        public static List<string> Errors(World w)
        {
            lock (_errors) return _errors.GetValue(w, _ => new List<string>());
        }

        internal static void Error(World w, string s)
        {
            if (w == null) return;
            var l = Errors(w);
            lock (l) l.Add(s);
        }
    }

    /// <summary>
    /// Hand port of hgame.CutScene (work/hp2/src/hgame/CutScene.uc): a cut scene of up to 20 parallel threads read from
    /// <c>System\CUTSCENES\&lt;FileName&gt;.int</c> ([thread_N] line_M=...) or from aThreadScripts. Started by level load
    /// (bLevelLoadStarts, 0.2 s after Idle begins), Harry's touch (bBumpStarts) or a trigger (bTriggerStarts); finished when
    /// every thread has; skippable (FastForward). Enabled only in its GState (OnResolveGameState). Spec: docs/milestones/H2.2.md.
    /// </summary>
    public partial class CutScene
    {
        /// <summary>
        /// Not the original: the class default numScriptsPlaying (<c>Default.numScriptsPlaying++</c>) is a process-wide
        /// counter in the original; nothing in HP2's script reads it. Kept per process here, outside snapshots.
        /// </summary>
        public static int DefaultNumScriptsPlaying;

        /// <summary>hgame.CutScene.CutSceneLog (debug output).</summary>
        public virtual void CutSceneLog(string Str) { }

        /// <summary>hgame.CutScene.OpenCutConsole (debug console).</summary>
        public virtual void OpenCutConsole() { }

        /// <summary>hgame.CutScene.CutCue: every thread receives the cue.</summary>
        public override void Global_CutCue(string cue)
        {
            for (int i = 0; i < 20; i++) aThreads[i]?.CutCue(cue);
        }

        /// <summary>
        /// hgame.CutScene.OnResolveGameState: out of the GState → disabled; else Idle, and a level-load scene that delays
        /// the level fade-in stops player 1's fade (FadeRate 0) unless it already played once.
        /// </summary>
        public override void Global_OnResolveGameState()
        {
            if (!bInCurrentGameState)
            {
                GotoState("disabled");
                return;
            }
            GotoState("Idle");
            if (bDelayLevelFadeIn && bLevelLoadStarts)
            {
                if (bPlayOnce && nPlayedCount > 0) return;
                if (Level?.PlayerHarryActor != null) Level.PlayerHarryActor.FadeRate = 0f;
            }
        }

        /// <summary>hgame.CutScene.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay()
        {
            if (bLevelLoadStarts) bDoImmediateStart = true;
        }

        /// <summary>
        /// hgame.CutScene.CreateThreads: one CutScriptDisk per [thread_N] section that has a line_0, else one CutScript per
        /// non-empty aThreadScripts entry. (The original's second branch sets <c>aThreads[t].threadNum</c> with t never
        /// assigned there, i.e. aThreads[0]; kept.)
        /// </summary>
        public virtual void CreateThreads()
        {
            if (!string.IsNullOrEmpty(FileName))
            {
                string file = "Cutscenes\\" + FileName;
                for (int t = 0; t < 20; t++)
                {
                    string line = XLevel.Localize("thread_" + t, "line_0", file);
                    if (InStr(line, "<?") != -1) continue;
                    var th = Spawn<CutScriptDisk>();
                    aThreads[t] = th;
                    if (th == null) continue;
                    th.load("thread_" + t, file);
                    th.parentCutScene = this;
                    th.threadNum = t;
                    th.Play();
                }
            }
            else
            {
                int t = 0;
                for (int i = 0; i < 20; i++)
                {
                    if (Len(aThreadScripts[i]) <= 0) continue;
                    var th = Spawn<CutScript>();
                    aThreads[i] = th;
                    if (th == null) continue;
                    th.Script = aThreadScripts[i];
                    th.parentCutScene = this;
                    if (aThreads[t] != null) aThreads[t].threadNum = t;
                    th.Play();
                }
            }
        }

        /// <summary>hgame.CutScene.DeleteThreads.</summary>
        public virtual void DeleteThreads()
        {
            for (int i = 0; i < 20; i++) aThreads[i]?.Destroy();
        }

        /// <summary>hgame.CutScene.ForceFinish: every playing thread → Finished.</summary>
        public virtual void ForceFinish()
        {
            for (int i = 0; i < 20; i++)
                if (aThreads[i] != null && aThreads[i].bPlaying) aThreads[i].GotoState("Finished");
        }

        /// <summary>hgame.CutScene.CheckFinished: no thread still playing.</summary>
        public virtual bool CheckFinished()
        {
            for (int i = 0; i < 20; i++)
                if (aThreads[i] != null && aThreads[i].bPlaying) return false;
            return true;
        }

        /// <summary>hgame.CutScene.CheckAdvancing: some playing thread ran a command this tick.</summary>
        public virtual bool CheckAdvancing()
        {
            for (int i = 0; i < 20; i++)
                if (aThreads[i] != null && aThreads[i].bPlaying && aThreads[i].bScriptAdvancing) return true;
            return false;
        }

        /// <summary>hgame.CutScene.FastForward (global: an error case — force the end).</summary>
        public virtual void Global_FastForward()
        {
            if (bPlaying || bFastForwarding)
            {
                ForceFinish();
                bPlaying = false;
                bFastForwarding = false;
            }
        }

        /// <summary>hgame.CutScene.DumpCurState (debug output).</summary>
        public virtual void DumpCurState() { }

        /// <summary>hgame.CutScene.Play: once (bPlayOnce) or again when not playing; threads, then state Running.</summary>
        public virtual void Global_Play()
        {
            if (bPlaying) return;
            if (bPlayOnce && nPlayedCount > 0) return;
            nPlayedCount++;
            CreateThreads();
            GotoState("Running");
        }

        /// <summary>hgame.CutScene.CutCommand: Capture/Release accepted, else Actor's.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture") || EqI(c, "Release")) return true;
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>state hgame.CutScene.disabled (auto): ignores Touch/Trigger/Play; goes to Idle when in the GState.</summary>
        public partial class disabled
        {
            public override void BeginState(Actor a)
            {
                var self = (CutScene)a;
                if (self.bPlaying || self.bFastForwarding)
                {
                    self.ForceFinish();
                    self.bPlaying = false;
                    self.bFastForwarding = false;
                }
                if (self.bInCurrentGameState) self.GotoState("Idle");
            }
            public override void Touch(Actor self, Actor Other) { }
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) { }
            public override void Play(CutScene self) { }
        }

        /// <summary>state hgame.CutScene.Idle: waits for a touch/trigger; a level-load scene starts 0.2 s in.</summary>
        public partial class Idle
        {
            public override void BeginState(Actor a)
            {
                var self = (CutScene)a;
                if (!self.bInCurrentGameState) self.GotoState("disabled");
            }

            /// <summary>hgame.CutScene.Idle.Touch: Harry (alive) touching a bump-start scene plays it.</summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (CutScene)a;
                // Not the original (co-op, owner 2026-11-12): only player 1's Harry (the script's PlayerHarryActor) starts a
                // scene by touch — a partner spawned or standing in a scene's cylinder must not start it on its own; player
                // 1's touch is still held for the whole party (World.CoopTouchGate). Single player: unchanged.
                if (Other is harry h && h.PlayerIndex >= 1) return;
                if (Other is harry h1 && self.bBumpStarts && !h1.HarryIsDead()) self.Play();
            }

            /// <summary>hgame.CutScene.Idle.Trigger: (dead Harry → nothing) toggle bump start; trigger-start scenes play.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (CutScene)a;
                // harry(Other).HarryIsDead() on a non-harry Other is Accessed None → false.
                if (Other is harry h && h.HarryIsDead()) return;
                if (self.bTriggerTogglesBumpStart) self.bBumpStarts = !self.bBumpStarts;
                if (self.bInCurrentGameState && self.bTriggerStarts)
                {
                    if (self.bPlayOnce) self.bTriggerStarts = false;
                    self.Play();
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (CutScene)a;
                switch (pc)
                {
                    case 0:
                        self.bPlaying = false;
                        if (!self.bDoImmediateStart) return Stop;
                        self.bDoImmediateStart = false;
                        self.Sleep(0.2f);
                        return 100;
                    case 100:
                        self.Play();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state hgame.CutScene.Running: poll every 0.5 s until all threads finished.</summary>
        public partial class Running
        {
            public override void Tick(Actor self, float DeltaTime) { }

            /// <summary>hgame.CutScene.Running.FastForward: skip if allowed.</summary>
            public override void FastForward(CutScene self)
            {
                if (self.bSkipAllowed) self.GotoState("FastForwarding");
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (CutScene)a;
                switch (pc)
                {
                    case 0:
                        self.bPlaying = true;
                        DefaultNumScriptsPlaying++;
                        goto case 1;
                    case 1:
                        if (self.CheckFinished())
                        {
                            self.GotoState("Finished");
                            return Stop;
                        }
                        self.Sleep(0.5f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state hgame.CutScene.FastForwarding: fast-forward every thread, finish when done (or stuck 15 polls).</summary>
        public partial class FastForwarding
        {
            public override void BeginState(Actor a)
            {
                var self = (CutScene)a;
                self.safetyLoopCount = 0;
                self.bFastForwarding = true;
            }

            /// <summary>hgame.CutScene.FastForwarding.StartThreadsFF.</summary>
            public override void StartThreadsFF(CutScene self)
            {
                for (int i = 0; i < 20; i++)
                    if (self.aThreads[i] != null && self.aThreads[i].bPlaying) self.aThreads[i].FastForward();
            }

            public override void FastForward(CutScene self) { }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (CutScene)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(0.2f);
                        return 100;
                    case 100:
                        self.StartThreadsFF();
                        goto case 1;
                    case 1:
                        if (!self.CheckAdvancing()) self.safetyLoopCount++;
                        if (self.CheckFinished() || self.safetyLoopCount > 15)
                        {
                            if (self.safetyLoopCount > 15) CutDiagnostics.Error(self.XLevel, "<" + self.FileName + "> skip failed to advance");
                            self.bFastForwarding = false;
                            self.GotoState("Finished");
                            return Stop;
                        }
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state hgame.CutScene.Finished: threads deleted; a repeatable scene goes back to Idle.</summary>
        public partial class Finished
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (CutScene)a;
                switch (pc)
                {
                    case 0:
                        self.bPlaying = false;
                        DefaultNumScriptsPlaying--;
                        self.DeleteThreads();
                        goto case 1;
                    case 1:
                        if (!self.bPlayOnce) self.GotoState("Idle");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.CutScript (work/hp2/src/hgame/CutScript.uc), one cut-scene thread: reads its script line by line
    /// in its Tick while no cue is pending. Commands: IF/IFNOT &lt;question&gt; (asked of player 1), CUE, WAITFOR, SLEEP (a
    /// TimedCue), CAPTURE/RECAPTURE/RELEASE, TRIGGER, CAMERASHAKE, Disable/EnablePlayerInput, MESSAGE, COMMENT, SLOMO, SAVEGAME,
    /// FORCEFINISH, CHANGEGAMESTATE, SetObjectiveId, else "&lt;subject&gt; &lt;command&gt; [*[cue]]" sent to a captured actor:
    /// without '*' the thread waits for the actor's cue; with '*' it goes on ('*Name' names the cue for a later WAITFOR).
    /// </summary>
    public partial class CutScript
    {
        /// <summary>Not the original (labelled): the class default lastCueNum (<c>Default.lastCueNum++</c>) is a process-wide
        /// counter in the original; here it is kept per world (in <see cref="World.ClassUnique"/> under a key no class name
        /// can take), so it is part of the snapshot and a restored world generates the same cue names (H2.12: the Quidditch
        /// snapshot round trip). Only uniqueness among a level's cue names matters.</summary>
        public const string LastCueNumKey = "Default.CutScript.lastCueNum";

        /// <summary>hgame.CutScript.CaptureActor: the first actor with that CutName, not captured by anyone else (a bump line
        /// is cut short), accepting CAPTURE; a BaseCam ticks after this thread (TickParent2).</summary>
        public virtual bool CaptureActor(string actName)
        {
            var act = FindByCutName(actName);
            if (act == null) { CutError("Can't Capture " + actName + ". Actor not found."); return false; }
            if (act.CutNotifyActor != null)
            {
                if (act.CutNotifyActor == act && act.IsInState("DoingBumpLine"))
                {
                    act.CutCue("");
                    if (act.CutNotifyActor != null) { CutError("Bump/Capture failed: " + actName); return false; }
                }
                else { CutError("Can't Capture " + actName + ". Already captured."); return false; }
            }
            for (int i = 0; i < 30; i++)
            {
                if (aCapturedActors[i] != null) continue;
                if (act.CutCommand("CAPTURE"))
                {
                    act.CutNotifyActor = this;
                    aCapturedActors[i] = act;
                    if (act.IsA("BaseCam")) act.TickParent2 = this;
                    return true;
                }
                CutError("Failed to Capture " + actName + ". Actor refused capture.");
                return false;
            }
            CutError("Failed to Capture " + actName + ". Too many captured actors.");
            return false;
        }

        /// <summary>hgame.CutScript.ReCaptureActor: take over an actor another thread captured (no CAPTURE command).</summary>
        public virtual bool ReCaptureActor(string actName)
        {
            var act = FindByCutName(actName);
            if (act == null) { CutError("Can't ReCapture " + actName + ". Actor not found."); return false; }
            if (act.CutNotifyActor == null) { CutError("Can't ReCapture " + actName + ". Not captured."); return false; }
            for (int i = 0; i < 30; i++)
            {
                if (aCapturedActors[i] != null) continue;
                act.CutNotifyActor = this;
                aCapturedActors[i] = act;
                if (act.IsA("BaseCam")) act.TickParent2 = this;
                return true;
            }
            CutError("Failed to ReCapture " + actName + ". Too many captured actors.");
            return false;
        }

        /// <summary>hgame.CutScript.ReleaseActor: RELEASE to the captured actor with that CutName.</summary>
        public virtual bool ReleaseActor(string actName)
        {
            for (int i = 0; i < 30; i++)
            {
                var a = aCapturedActors[i];
                if (a == null || !EqI(a.CutName, actName)) continue;
                if (a.CutCommand("RELEASE"))
                {
                    if (a.CutNotifyActor != this) { CutError("Failed to Release " + actName + ". Notify doesn't match."); return false; }
                    a.CutNotifyActor = null;
                    aCapturedActors[i] = null;
                    return true;
                }
                CutError("Failed to Release " + actName + ". Actor refused Release.");
                return false;
            }
            CutError("Failed to Release " + actName + ". Actor not captured.");
            return false;
        }

        /// <summary>hgame.CutScript.FindCutSubject: "baseCam" = player 1's camera; else a captured actor by CutName.</summary>
        public virtual Actor FindCutSubject(string subjectName)
        {
            if (EqI(subjectName, "baseCam"))
            {
                bUsingBaseCam = true;
                return (Level?.PlayerHarryActor as harry)?.Cam;
            }
            for (int i = 0; i < 30; i++)
                if (aCapturedActors[i] != null && EqI(aCapturedActors[i].CutName, subjectName)) return aCapturedActors[i];
            CutError("Failed to find " + subjectName + ". Actor not captured.");
            return null;
        }

        /// <summary>hgame.CutScript.CutLog (debug output).</summary>
        public virtual void CutLog(string Str) { }

        /// <summary>hgame.CutScript.CutError (debug output; recorded in <see cref="CutDiagnostics"/>).</summary>
        public virtual void CutError(string Str) => CutDiagnostics.Error(XLevel, sThreadName + ": " + Str);

        /// <summary>hgame.CutScript.GetNextLine: from Script, lines split at CR (CR LF skipped as two characters).</summary>
        public virtual bool GetNextLine(ref string Line)
        {
            if (curScriptPosition >= Len(Script)) return false;
            string tmp = Mid(Script, curScriptPosition);
            int eol = InStr(tmp, "\r");
            if (eol < 0) eol = Len(tmp);
            curScriptPosition += eol + 2;
            Line = Left(tmp, eol);
            return true;
        }

        /// <summary>hgame.CutScript.GetNextCommand: the next line up to a ';' or '/' comment.</summary>
        public virtual bool GetNextCommand(ref string Command)
        {
            string line = "";
            if (!GetNextLine(ref line)) return false;
            int comment = InStr(line, ";");
            int other = InStr(line, "/");
            if (other > -1 && (comment < 0 || other < comment)) comment = other;
            Command = comment > -1 ? Left(line, comment) : line;
            return true;
        }

        /// <summary>hgame.CutScript.CutCue: remember the cue; it satisfies pending WAITFORs.</summary>
        public override void Global_CutCue(string cue)
        {
            if (cue == "") CutError("Error blank cue");
            if (nCues < 210) aCues[nCues] = cue;   // the original writes past the end with an error beyond 210
            nCues++;
            if (nCues > 210) CutError("Failed to CutCue. Exceeded MAX_CUES");
            if (nPendingCues > 0)
            {
                for (int i = 0; i < nPendingCues; i++)
                {
                    if (!EqI(aPendingCues[i], cue)) continue;
                    if (nPendingCues - 1 == i)
                    {
                        aPendingCues[i] = "";
                        nPendingCues--;
                    }
                    else
                    {
                        aPendingCues[i] = aPendingCues[nPendingCues - 1];
                        nPendingCues--;
                    }
                }
            }
        }

        /// <summary>hgame.CutScript.AddPendingCue: wait for a cue unless it already came.</summary>
        public virtual void AddPendingCue(string cue)
        {
            if (cue == "") CutError("Error blank Pending cue");
            for (int i = 0; i < nCues && i < 210; i++)
                if (EqI(aCues[i], cue)) return;
            if (nPendingCues < 210) aPendingCues[nPendingCues] = cue;
            nPendingCues++;
            if (nPendingCues > 210) CutError("Failed to AddPendingCue. Exceeded Pending MAX_CUES");
        }

        /// <summary>hgame.CutScript.GenerateUniqueCue.</summary>
        public virtual string GenerateUniqueCue()
        {
            var u = XLevel.ClassUnique;
            u.TryGetValue(LastCueNumKey, out int n);
            u[LastCueNumKey] = ++n;
            return "_" + n + "UniqueCue";
        }

        /// <summary>hgame.CutScript.ParseCommand (see the class summary).</summary>
        public virtual bool ParseCommand(string Command)
        {
            string subjectPart = ParseDelimitedString(Command, " ", 1, false);
            if (Len(subjectPart) == 0) return true;
            var player = Level?.PlayerHarryActor;
            if (EqI(subjectPart, "IF"))
            {
                string q = ParseDelimitedString(Command, " ", 2, false);
                if (player == null || !player.CutQuestion(q))
                {
                    if (player != null && player.CutErrorString != "") CutError(player.CutErrorString);
                    return true;
                }
                Command = Mid(Command, InStr(Command, q) + Len(q) + 1);
                subjectPart = ParseDelimitedString(Command, " ", 1, false);
            }
            if (EqI(subjectPart, "IFNOT"))
            {
                string q = ParseDelimitedString(Command, " ", 2, false);
                if (player != null && player.CutQuestion(q))
                {
                    if (player.CutErrorString != "") CutError(player.CutErrorString);
                    return true;
                }
                Command = Mid(Command, InStr(Command, q) + Len(q) + 1);
                subjectPart = ParseDelimitedString(Command, " ", 1, false);
            }
            // A string switch compares case-insensitively (UObject::execSwitch, HP2 Core.dll!0x33a60: appStricmp) — the
            // scripts write "sleep"/"Sleep"/"SLEEP" alike.
            switch (Caps(subjectPart))
            {
                case "CUE":
                    parentCutScene?.CutCue(ParseDelimitedString(Command, " ", 2, false));
                    return true;
                case "WAITFOR":
                    AddPendingCue(ParseDelimitedString(Command, " ", 2, false));
                    return true;
                case "SLEEP":
                {
                    if (bFastForward) return true;
                    pendingTimerCue = GenerateUniqueCue();
                    float d = ToFloat(ParseDelimitedString(Command, " ", 2, false));
                    if (d > 0f && d < 100f)
                    {
                        var tcue = Spawn<TimedCue>();
                        if (tcue != null)
                        {
                            tcue.CutNotifyActor = this;
                            tcue.SetupTimer(d, pendingTimerCue);
                        }
                        AddPendingCue(pendingTimerCue);
                    }
                    else CutError("Invalid SLEEP duration:" + d);
                    return true;
                }
                case "CAPTURE":
                    CaptureActor(ParseDelimitedString(Command, " ", 2, false));
                    return true;
                case "RECAPTURE":
                    ReCaptureActor(ParseDelimitedString(Command, " ", 2, false));
                    return true;
                case "RELEASE":
                    ReleaseActor(ParseDelimitedString(Command, " ", 2, false));
                    return true;
                case "TRIGGER":
                    TriggerEvent(ToName(ParseDelimitedString(Command, " ", 2, false)), this, player as harry);
                    return true;
                case "CAMERASHAKE":
                    CutCommand_CameraShake(ParseDelimitedString(Command, " ", 2, false));
                    return true;
                case "DISABLEPLAYERINPUT":
                    (player as harry)?.DisablePlayerInput();
                    return true;
                case "ENABLEPLAYERINPUT":
                    (player as harry)?.EnablePlayerInput();
                    return true;
                case "MESSAGE":
                    return true;
                case "COMMENT":
                {
                    string s = XLevel.Localize("all", ParseDelimitedString(Command, " ", 2, true), "HPMenu");
                    ((player as harry)?.myHUD as HPHud)?.managerCutScene?.SetCutCommentText(s);
                    return true;
                }
                case "SLOMO":
                    (player as harry)?.SloMo(ToFloat(ParseDelimitedString(Command, " ", 2, true)));
                    return true;
                case "SAVEGAME":
                    (player as harry)?.SaveGame();
                    return true;
                case "FORCEFINISH":
                    parentCutScene?.ForceFinish();
                    return true;
                case "CHANGEGAMESTATE":
                {
                    string gs = ParseDelimitedString(Command, " ", 2, true);
                    if (player is harry h && !h.SetGameState(gs)) CutError("GameState " + gs + " is not in the master list");
                    return true;
                }
            }
            if (EqI(subjectPart, "SetObjectiveId"))
            {
                (player as harry)?.SetObjectiveTextId(ParseDelimitedString(Command, " ", 2, false));
                return true;
            }
            var subject = FindCutSubject(subjectPart);
            if (subject == null)
            {
                CutError("Failed to Parse Command:" + Command + ". Can't find subject");
                return false;
            }
            string actionPart = ParseDelimitedString(Command, " ", 2, true);
            string untilCue;
            int index = InStr(actionPart, "*");
            if (index < 0)
            {
                untilCue = GenerateUniqueCue();
                AddPendingCue(untilCue);
            }
            else
            {
                untilCue = ParseDelimitedString(Mid(actionPart, index + 1), " ", 1, false);
                if (Len(untilCue) == 0) untilCue = GenerateUniqueCue();
                actionPart = Left(actionPart, index);
            }
            while (Asc(Right(actionPart, 1)) == 32 || Asc(Right(actionPart, 1)) == 9) actionPart = Left(actionPart, Len(actionPart) - 1);
            while (Asc(Right(untilCue, 1)) == 32 || Asc(Right(untilCue, 1)) == 9) untilCue = Left(untilCue, Len(untilCue) - 1);
            if (subject.sCutNotifyCue != "" && !subject.IsA("BaseCam"))
                CutError("Command to " + subject.ObjectName + " before its previous one finished. Previous cue:" + subject.sCutNotifyCue);
            if (subject.CutNotifyActor != this) CutError("Command to " + subject.ObjectName + " captured by " + subject.CutNotifyActor?.ObjectName);
            if (!subject.CutCommand(actionPart, untilCue, bFastForward))
            {
                CutError("Command Error:" + subject.CutErrorString + " From:" + subject.ObjectName);
                subject.CutErrorString = "";
            }
            return false;   // the original falls off the end (returns false); the caller ignores the value
        }

        /// <summary>hgame.CutScript.CutCommand_CameraShake: [magnitude] [time=t] → player 1's ShakeView.</summary>
        public virtual bool CutCommand_CameraShake(string Command)
        {
            float magnitude = 100f, time = 0.5f;
            for (int i = 2; i < 20; i++)
            {
                string s = ParseDelimitedString(Command, " ", i, false);
                if (s == "") break;
                if (ToFloat(s) > 0f) magnitude = ToFloat(s);
                else if (EqI(Left(s, Len("time=")), "time=")) time = ToFloat(Mid(s, Len("time=")));
            }
            Level?.PlayerHarryActor?.ShakeView(time, magnitude, magnitude);
            return true;
        }

        /// <summary>hgame.CutScript.Play.</summary>
        public virtual void Play() => GotoState("Running");
        /// <summary>hgame.CutScript.Pause.</summary>
        public virtual void Pause() => GotoState("Idle");

        /// <summary>hgame.CutScript.FastForward: fire its TimedCues, bypass every captured actor, then run fast.</summary>
        public virtual void FastForward()
        {
            foreach (var tc in AllActors<TimedCue>())
                if (tc.CutNotifyActor == this) tc.Timer();
            for (int i = 0; i < 30; i++)
            {
                if (aCapturedActors[i] == null) continue;
                aCapturedActors[i].CutBypass();
                aCapturedActors[i]?.GlobalCutBypass();
            }
            bFastForward = true;
        }

        /// <summary>hgame.CutScript.Reset (empty).</summary>
        public virtual void Reset() { }
        /// <summary>hgame.CutScript.DumpCurState (debug output).</summary>
        public virtual void DumpCurState() { }

        /// <summary>state hgame.CutScript.Idle (auto).</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                ((CutScript)a).bPlaying = false;
                return Stop;
            }
        }

        /// <summary>state hgame.CutScript.Running: runs commands each tick until one waits for a cue.</summary>
        public partial class Running
        {
            public override void BeginState(Actor a)
            {
                var self = (CutScript)a;
                self.bPlaying = true;
                self.bFastForward = false;
                self.bUsingBaseCam = false;
                var p = self.parentCutScene;
                self.sThreadName = p != null && !string.IsNullOrEmpty(p.FileName) ? "<" + p.FileName + ">." + self.threadNum : p?.ObjectName + "." + self.threadNum;
            }

            /// <summary>hgame.CutScript.Running.Tick: while nothing is pending, parse the next command (fast-forward: one per tick).</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (CutScript)a;
                self.bScriptAdvancing = false;
                while (self.nPendingCues == 0)
                {
                    string command = "";
                    if (!self.GetNextCommand(ref command))
                    {
                        self.GotoState("Finished");
                        return;
                    }
                    self.lastCommand = command;
                    self.bScriptAdvancing = true;
                    int v = self.FrameVersion;
                    self.ParseCommand(command);
                    // UnrealScript leaves the loop's function when the state changed under it (FORCEFINISH / Finished).
                    if (self.FrameVersion != v || self.bDeleteMe) return;
                    if (self.bFastForward) return;
                }
            }
        }

        /// <summary>state hgame.CutScript.Finished.</summary>
        public partial class Finished
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                ((CutScript)a).bPlaying = false;
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.CutScriptDisk (work/hp2/src/hgame/CutScriptDisk.uc): a thread whose lines come from a cut-scene
    /// .int file ([thread_N] line_0..), read once at load (up to the first missing or empty line).
    /// </summary>
    public partial class CutScriptDisk
    {
        /// <summary>hgame.CutScriptDisk.GetNextLine: the next stored line; an empty one ends the thread.</summary>
        public override bool GetNextLine(ref string Line)
        {
            Line = curScriptLine < lineArray.Length ? lineArray[curScriptLine] ?? "" : "";
            curScriptLine++;
            return Line != "";
        }

        /// <summary>hgame.CutScriptDisk.load: Localize(thread, "line_N", file) for N = 0.. until "" or a missing key.</summary>
        public virtual void load(string threadName, string FileName)
        {
            for (int i = 0; i < 9999 && i < lineArray.Length; i++)
            {
                string line = XLevel.Localize(threadName, "line_" + i, FileName);
                if (line == "" || InStr(line, "<?") > -1) break;
                lineArray[i] = line;
            }
        }
    }
}
