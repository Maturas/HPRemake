using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// kwGame.CutLogObj.CLog / CMAndLog (cut-scene debug log): not simulated. The lines are kept per world (capped) so
    /// tests and the Unity log can show what a scene did (H3.3).
    /// </summary>
    public static class CutLog
    {
        static readonly ConditionalWeakTable<World, List<string>> _lines = new ConditionalWeakTable<World, List<string>>();
        const int Max = 4000;

        /// <summary>The cut-scene log lines of a world so far (oldest dropped beyond 4000).</summary>
        public static List<string> Lines(World w) { lock (_lines) return _lines.GetValue(w, _ => new List<string>()); }

        public static void Add(World w, string s)
        {
            if (w == null) return;
            var l = Lines(w);
            lock (l)
            {
                if (l.Count >= Max) l.RemoveRange(0, Max / 4);
                l.Add(s);
            }
        }
    }

    /// <summary>kwGame.KWHelper (static string helpers of the cut-scene parser).</summary>
    public partial class KWHelper
    {
        /// <summary>
        /// kwGame.KWHelper.ParseDelimitedString: the Count-th field (1-based) of Text split at any character of Delimiter;
        /// with bToEndOfLine the rest of the line from that field on. Empty fields count (two spaces = an empty field).
        /// </summary>
        public static string ParseDelimitedString(string Text, string Delimiter, int Count, bool bToEndOfLine = false)
        {
            Text ??= "";
            var result = new System.Text.StringBuilder();
            int found = 1;
            for (int i = 0; i < Text.Length; i++)
            {
                char c = Text[i];
                if (Delimiter.IndexOf(c) != -1)
                {
                    if (found == Count) return bToEndOfLine ? result + Text.Substring(i) : result.ToString();
                    found++;
                }
                else if (found >= Count) result.Append(c);
            }
            return result.ToString();
        }
    }

    /// <summary>
    /// Hand port of kwGame.CutFactory (work/hp3/src/kwGame/CutFactory.uc): at level start (state Manufacturing) one
    /// KWCutScene is spawned per actor whose Event contains "CUT_" (script file = the text after it) and per
    /// CutSceneTrigger (file = its event; also its AlternateEvent), then the PlayerStart's event is sent — on
    /// HP3_Adv1Express that starts 0010Intro. bAlterPlayerPawnState parks the hero in StateStayInactive meanwhile.
    /// Not ported: sound enabling/disabling (no sound in the sim), the AllDialog preload.
    /// </summary>
    public partial class CutFactory
    {
        /// <summary>CutFactory.PostBeginPlay: GotoState('Manufacturing') (the duplicate-factory warning is log only).</summary>
        public override void Global_PostBeginPlay()
        {
            CLog("Factory started");
            GotoState("Manufacturing");
        }

        public virtual void CLog(string Str) => CutLog.Add(XLevel, "[CUTFACTORY]:" + Str);

        /// <summary>CutFactory.SendPlayerStartEvent: the first PlayerStart with an Event in the current game state
        /// (bInCurrentGameState, H3.5) triggers its event.</summary>
        public virtual void SendPlayerStartEvent()
        {
            // H3.5, not the original (labelled): UE2's persistent-data restore (PostPersistentDataRestored) is not ported;
            // the cut-scene triggers get the event here, after every actor began play, before the first scene starts.
            foreach (var t in AllActors<CutSceneTrigger>()) t.PostPersistentDataRestored();
            foreach (var cs in AllActors<HP.Game.HP3.HGame.ChallengeStar>()) cs.PostPersistentDataRestored();
            foreach (var hg in AllActors<HP.Game.HP3.HGame.HippoFlyGame>()) hg.PostPersistentDataRestored();   // hp3content4
            foreach (var vi in AllActors<HP.Game.HP3.HGame.VI_PortraitPassword>()) vi.PostPersistentDataRestored();   // H3.25
            foreach (var vi in AllActors<HP.Game.HP3.HGame.VI_WizardCard>().ToList()) vi.PostPersistentDataRestored();   // H3.27: the shop's cards, the final card
            foreach (var s in AllActors<PlayerStart>())
            {
                if (s.Event.IsNone || !s.bInCurrentGameState) continue;
                CLog("CutFactory sending PlayerStart event:" + s.Event);
                TriggerEvent(s.Event, s, null);
                break;
            }
        }

        /// <summary>CutFactory.BypassCutscene (exec): ForceFinish the last triggered cut scene.</summary>
        public virtual void BypassCutscene() => KWCutScene.GetLastTriggeredCutScene(XLevel)?.ForceFinish();

        /// <summary>The opening sequence has finished placing the local party.</summary>
        public bool StartupPartyPlaced;

        internal bool TryPlaceStartupParty()
        {
            if (StartupPartyPlaced) return true;
            if (!bFinishedManufacturing || XLevel.FrameCount < 8 || AllActors<KWCutScene>().Any(cs => cs.IsInState("Running")))
                return false;
            Hp3Coop.PlaceStartupParty(XLevel);
            StartupPartyPlaced = true;
            return true;
        }

        /// <summary>CutFactory.CreateDynamicCutscenes: see the class summary. Tag = the event; ScriptFileName upper-cased
        /// as the original (Caps of the event name; .int file lookup is case-insensitive).</summary>
        public virtual void CreateDynamicCutscenes()
        {
            var list = new List<Actor>(XLevel.Actors);
            foreach (var ta in list)
            {
                if (ta == null || ta.bDeleteMe) continue;
                string TS = Caps(ta.Event.IsNone ? "None" : ta.Event.Text);
                var cst = ta as CutSceneTrigger;
                if (InStr(TS, "CUT_") <= -1 && cst == null) continue;
                string cutname = InStr(TS, "CUT_") > -1 ? Mid(TS, InStr(TS, "CUT_") + 4) : TS;
                CLog(" Creating dynamic cutscene named:" + TS + "->" + cutname);
                var cs = Spawn<KWCutScene>(null, default, Location, Rotation);
                cs.Tag = ta.Event;
                cs.ScriptFileName = cutname;
                cs.MyFactory = this;
                if (cst != null)
                {
                    cutname = Caps(cst.AlternateEvent.IsNone ? "None" : cst.AlternateEvent.Text);
                    if (cutname != "" && cutname != "NONE")
                    {
                        cs = Spawn<KWCutScene>(null, default, Location, Rotation);
                        cs.Tag = cst.AlternateEvent;
                        cs.ScriptFileName = cutname;
                        cs.MyFactory = this;
                    }
                }
            }
        }

        public partial class Manufacturing
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Manufacturing code: park the hero, create the scenes, Sleep(0), send the PlayerStart event, release
            /// the hero (GotoState('')), bFinishedManufacturing.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CutFactory)a;
                switch (pc)
                {
                    case 0:
                        if (self.bAlterPlayerPawnState) self.Level.PlayerHeroActor?.GotoState("StateStayInactive");
                        self.CLog("CutFactory Manufacturing Cutscenes...");
                        self.CreateDynamicCutscenes();
                        self.Sleep(0f);
                        return 1;
                    case 1:
                        self.SendPlayerStartEvent();
                        if (self.bAlterPlayerPawnState) self.Level.PlayerHeroActor?.GotoState(Name.None);
                        self.bFinishedManufacturing = true;
                        // Network seats can arrive after the host has started the opening scene.
                        // Gather whoever is present when the scene finishes.
                        self.Sleep(0f);
                        return 2;
                    case 2:
                        if (self.TryPlaceStartupParty()) return Stop;
                        self.Sleep(0f);
                        return 2;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of kwGame.CutSceneTrigger: a KWTrigger whose activation sends its event (or AlternateEvent).</summary>
    public partial class CutSceneTrigger
    {
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly)
        {
            if (!bInitiallyActive || IsInState("StateNothing")) return CoopPartyKind.None;
            var destination = bDoAlternateEvent ? AlternateEvent : Event;
            if (destination.IsNone) return CoopPartyKind.None;
            foreach (var scene in AllActors<KWCutScene>(destination))
            {
                var kind = scene.CoopPartyEffect(false, bTriggerOnceOnly || onceOnly);
                if (kind != CoopPartyKind.None) return kind;
            }
            return CoopPartyKind.None;
        }

        /// <summary>CutSceneTrigger.Activate: TriggerEvent(AlternateEvent or Event, self, None).</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            TriggerEvent(bDoAlternateEvent ? AlternateEvent : Event, this, null);
        }

        /// <summary>CutSceneTrigger.PostPersistentDataRestored: out of the current game state → StateNothing (ignores
        /// Trigger, Touch, Bump). **Not the original (labelled):** UE2's persistent store is not ported; the event is sent
        /// once by the CutFactory before it sends the PlayerStart event (CutFactory.SendPlayerStartEvent).</summary>
        public virtual void PostPersistentDataRestored()
        {
            if (!bInCurrentGameState) GotoState("StateNothing");
        }
    }

    /// <summary>
    /// Hand port of kwGame.KWCutScene (work/hp3/src/kwGame/KWCutScene.uc): a cut scene read from
    /// <c>System\Cutscenes\&lt;ScriptFileName&gt;.int</c> — [CutScene] properties (NOBYPASS, DEBUG), [Sequence_N] threads
    /// (one KWCutControllerII per sequence possessing the pawn whose Tag is the PawnTag; "MAIN" runs without a pawn) and
    /// an ONEXIT sequence of commands sent to pawns when the scene ends (follow, WaitInCorral, SwitchControlToMe, GoHome,
    /// SaveGame, ChangeLevel …). Triggered by its Tag; ends when no controller is still Scripting; skippable unless
    /// NOBYPASS (ForceFinish).
    /// </summary>
    public partial class KWCutScene
    {
        static readonly ConditionalWeakTable<World, KWCutScene> _last = new ConditionalWeakTable<World, KWCutScene>();

        /// <summary>KWCutScene.GetLastTriggeredCutScene (class default LastTriggeredCutscene): kept per world here.</summary>
        public static KWCutScene GetLastTriggeredCutScene(World w)
        {
            if (w == null) return null;
            lock (_last) return _last.TryGetValue(w, out var cs) && cs != null && !cs.bDeleteMe ? cs : null;
        }

        static void SetLastTriggered(World w, KWCutScene cs)
        {
            lock (_last) { _last.Remove(w); _last.Add(w, cs); }
        }

        /// <summary>The scene currently playing in a world (bInCutScene), if any (presentation and tests).</summary>
        public static KWCutScene Playing(World w)
        {
            foreach (var cs in w.AllActors<KWCutScene>()) if (cs.bInCutScene) return cs;
            return null;
        }

        string File => "Cutscenes\\" + ScriptFileName;

        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly)
        {
            if (touched || bInCutScene || Level?.PlayerHeroActor == null) return CoopPartyKind.None;
            Name leaderTag = Level.PlayerHeroActor.Tag;
            for (int i = 0; ; i++)
            {
                string section = "Sequence_" + i;
                if (Localize(section, "line_0", File).Contains("<?")) return CoopPartyKind.None;
                string target = Localize(section, "PawnTag", File);
                if (!leaderTag.IsNone && EqI(target, leaderTag.Text)) return CoopPartyKind.CutScene;
                if (!EqI(target, "ONEXIT")) continue;
                for (int line = 0; ; line++)
                {
                    string command = Localize(section, "line_" + line, File);
                    if (command.Contains("<?")) break;
                    if (EqI(KWHelper.ParseDelimitedString(command, " ", 1, false), "ChangeLevel")) return CoopPartyKind.LevelChange;
                }
            }
        }

        public virtual bool IsInCutscene() => bInCutScene;

        /// <summary>KWCutScene.PawnIsInCutscene: one of the controllers drives P (or, with bAlsoCheckCamera, a camera).</summary>
        public virtual bool PawnIsInCutscene(Pawn P, bool bAlsoCheckCamera)
        {
            foreach (var cc in CutControllers)
                if (cc != null && (cc.Pawn == P || (bAlsoCheckCamera && cc.Pawn is BaseCam))) return true;
            return false;
        }

        /// <summary>KWCutScene.ForceFinish: skip — every controller ForceFinishes (not with NOBYPASS or when not playing).
        /// "stopsounds" and the bypass hourglass are presentation.</summary>
        public virtual void ForceFinish()
        {
            if (bNoBypass || !bInCutScene) return;
            Hp3Game.HudOf(Hp3Game.GetHeroController(XLevel))?.CutTextController?.ShowBypass();
            Hp3Game.StopSkippedSceneMusic(XLevel, this); // not the original (FB1119 T2): the scene's own song stops too
            foreach (var cc in CutControllers.ToArray())
                if (cc != null) { CLog("ForcingFinish on:" + cc); cc.ForceFinish(); }
        }

        public virtual void CLog(string Str) => CutLog.Add(XLevel, "[" + ScriptFileName + ".CutScene]:" + Str);

        /// <summary>KWCutScene.DeliverCue: remember the cue and pass it to every controller.</summary>
        public virtual void DeliverCue(string cue)
        {
            DeliveredCues.Add(cue);
            foreach (var cc in CutControllers.ToArray()) cc?.DeliverCue(cue);
        }

        /// <summary>KWCutScene.CueAlreadyDelivered (case-insensitive).</summary>
        public virtual bool CueAlreadyDelivered(string cue)
        {
            foreach (var c in DeliveredCues) if (EqI(cue, c)) return true;
            return false;
        }

        public override void Global_PostBeginPlay() { }

        /// <summary>
        /// KWCutScene.SetupControllers: one controller per [Sequence_N] with a line_0, in order, stopping at the first
        /// missing one; the ONEXIT sequence is loaded as exit commands instead (the decompiled "scriptIndex++; goto
        /// L0283" is the loop's own increment and jump back, i.e. `continue` — the files' camera sequence follows the
        /// ONEXIT one and plays). bUseOldCutscenes: KWCutController, else KWCutControllerII.
        /// </summary>
        public virtual void SetupControllers()
        {
            CLog("Starting Scripts");
            string TS = Caps(Localize("Sequence_0", "line_0", File));
            if (InStr(TS, "<?") > -1)
            {
                CLog("Error loading " + ScriptFileName + ". No thread found.");
                return;
            }
            for (int scriptIndex = 0; ; scriptIndex++)
            {
                TS = Caps(Localize("Sequence_" + scriptIndex, "line_0", File));
                if (InStr(TS, "<?") > -1) break;
                string SpawnTag = Caps(Localize("Sequence_" + scriptIndex, "PawnTag", File));
                if (InStr(SpawnTag, "ONEXIT") > -1)
                {
                    LoadOnExitScript("Sequence_" + scriptIndex);
                    continue;
                }
                CLog("Loading Sequence:" + ScriptFileName + ".Sequence_" + scriptIndex);
                KWCutController cc = MyFactory != null && MyFactory.bUseOldCutscenes
                    ? Spawn<KWCutController>(null, default, Location, Rotation)
                    : Spawn<KWCutControllerII>(null, default, Location, Rotation);
                cc.ScriptFileName = ScriptFileName;
                cc.ScriptSequenceName = "Sequence_" + scriptIndex;
                cc.refMyCutScene = this;
                cc.myControllerID = scriptIndex;
                CutControllers.Add(cc);
            }
        }

        string Localize(string section, string key, string file) => XLevel.Localize(section, key, file);

        /// <summary>KWCutScene.StartScripts: Start every controller; when the scene drives the camera but no player pawn,
        /// the previous hero's "GoHome" is prepended to the exit commands.</summary>
        public virtual void StartScripts()
        {
            var previousHeroActor = Level.PlayerHeroActor;
            foreach (var cc in CutControllers.ToArray()) cc.Start();
            if (PawnPlayerWillControl == null && CameraToBeControlled != null && previousHeroActor != null)
                ExitCommands.Insert(0, previousHeroActor.Label + " GoHome");
        }

        /// <summary>KWCutScene.LoadOnExitScript: the section's lines (upper-cased) become exit commands; a
        /// "&lt;label&gt; SwitchControlToMe" names the pawn the player will control afterwards.</summary>
        public virtual void LoadOnExitScript(string Section)
        {
            PawnPlayerWillControl = null;
            CameraToBeControlled = null;
            CLog("Loading OnExit script");
            for (int Index = 0; ; Index++)
            {
                string TS = Caps(Localize(Section, "line_" + Index, File));
                if (InStr(TS, "<?") > -1) break;
                string s = KWHelper.ParseDelimitedString(TS, " ", 2, false);
                if (EqI(s, "SwitchControlToMe"))
                {
                    s = KWHelper.ParseDelimitedString(TS, " ", 1, false);
                    if (s != "")
                        foreach (var P in AllActors<KWPawn>())
                            if (!P.bDeleteMe && EqI(P.Label, s)) PawnPlayerWillControl = P;
                }
                ExitCommands.Add(TS);
            }
        }

        /// <summary>KWCutScene.LoadProperties: [CutScene] line_N flags DEBUG, NOBYPASS (SAVEBOOKMARK obsolete).</summary>
        public virtual void LoadProperties()
        {
            for (int lineIndex = 0; ; lineIndex++)
            {
                string Line = Caps(Localize("CutScene", "line_" + lineIndex, File));
                if (InStr(Line, "<?") >= 0) break;
                if (InStr(Line, "DEBUG") > -1) bDebugMe = true;
                if (InStr(Line, "NOBYPASS") > -1) bNoBypass = true;
            }
        }

        /// <summary>KWCutScene.StartScene: once (not while playing): properties, the hero controller, state Running.</summary>
        public virtual void StartScene()
        {
            if (bInCutScene) return;
            CLog("SceneStarted");
            LoadProperties();
            PlayerController = Hp3Game.GetHeroController(XLevel);
            GotoState("Running");
        }

        /// <summary>
        /// KWCutScene.EndScene: not playing; exit commands; EndSceneEvent; every controller PreDestroy + Destroy; cues and
        /// exit commands cleared; the hero controller's FOV reset (ResetOnEnd).
        /// </summary>
        public virtual void EndScene()
        {
            CLog("SceneEnded");
            bInCutScene = false;
            GotoState(Name.None);
            DoExitCommands();
            if (!EndSceneEvent.IsNone && PlayerController != null) PlayerController.TriggerEvent(EndSceneEvent, this, null);
            foreach (var cc in CutControllers.ToArray())
            {
                cc.PreDestroy();
                cc.Destroy();
            }
            CutControllers.Clear();
            DeliveredCues.Clear();
            ExitCommands.Clear();
            ResetOnEnd();
            MyFactory?.TryPlaceStartupParty();
        }

        /// <summary>KWCutScene.ResetOnEnd: the hero controller's DesiredFOV/FovAngle back to DefaultFOV.</summary>
        public virtual void ResetOnEnd()
        {
            var Player = PlayerController ?? Hp3Game.GetHeroController(XLevel);
            if (Player == null) return;
            Player.DesiredFOV = Player.DefaultFOV;
            Player.FovAngle = Player.DesiredFOV;
        }

        /// <summary>
        /// KWCutScene.DoExitCommands: "&lt;tag&gt; &lt;command&gt;" — ChangeLevel (ServerTravel; ends the list), SaveGame
        /// (not ported: no save system for HP3 yet), else the pawn with that Tag gets OnCutExitCommand(command).
        /// </summary>
        public virtual void DoExitCommands()
        {
            CLog("Sending " + ExitCommands.Count + " OnExit commands.");
            foreach (var cmd in ExitCommands.ToArray())
            {
                string pawntag = KWHelper.ParseDelimitedString(cmd, " ", 1, false);
                string Command = KWHelper.ParseDelimitedString(cmd, " ", 2, true);
                CLog("ExitCommand: " + pawntag + " - " + Command);
                if (EqI(pawntag, "ChangeLevel"))
                {
                    string URL = KWHelper.ParseDelimitedString(Command, " ", 1, false);
                    Hp3Game.ServerTravel(XLevel, URL);
                    return;
                }
                if (EqI(pawntag, "SaveGame"))
                {
                    CLog("SaveGame not ported (H3.3)");
                    continue;
                }
                KWPawn tpawn = null;
                if (pawntag != "")
                    foreach (var p in AllActors<KWPawn>())
                        if (!p.bDeleteMe && EqI(p.Tag.IsNone ? "None" : p.Tag.Text, pawntag)) { tpawn = p; break; }
                if (tpawn != null)
                {
                    string err = "";
                    if (!tpawn.OnCutExitCommand(Command, ref err)) CLog("******** Error with ExitCommand '" + err + "'");
                }
                else CLog("******** Error ExitCommand can't find pawn: " + pawntag);
            }
        }

        /// <summary>KWCutScene.NotifyControllerFinished: the scene ends when no controller is still in Scripting.</summary>
        public virtual void NotifyControllerFinished()
        {
            foreach (var cc in CutControllers)
                if (cc != null && !cc.bDeleteMe && cc.GetStateName() == "Scripting") return;
            EndScene();
        }

        /// <summary>KWCutScene.Trigger: becomes the last triggered scene and starts (Super.Trigger: no-op for Info).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            CLog("Triggered " + Other + " " + EventInstigator);
            SetLastTriggered(XLevel, this);
            StartScene();
        }

        public partial class Running
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Running code: (DEBUG save: not ported) clear the comment text, SetupControllers, StartScripts,
            /// bInCutScene.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (KWCutScene)a;
                if (pc != 0) return Stop;
                self.CurComment = "";
                Hp3Game.HudOf(Hp3Game.GetHeroController(self.XLevel))?.CutTextController?.SetCutCommentText("");
                self.SetupControllers();
                // Missing scripts and exit-only scenes have nobody to report completion.
                if (self.CutControllers.Count == 0)
                {
                    self.EndScene();
                    return Stop;
                }
                self.StartScripts();
                self.bInCutScene = true;
                return Stop;
            }
        }
    }

    /// <summary>
    /// **Not the original (owner feedback N6, modern option "Skip cut scenes", as HP1's HP.Game.HP1.CutSceneSkip):** HP3's
    /// own skip is CutFactory.BypassCutscene (Enter: the last triggered scene ForceFinishes) and 17 of the Hogwarts
    /// Express scenes, the intro among them, are NOBYPASS. The remake's skip keys therefore act on the dialogue:
    /// <see cref="SkipLines"/> ends the current line of every playing scene — each controller's LastSayFinishesAt becomes
    /// now and a running KWACTION_WaitForSay finishes (its own ForceFinish), the subtitle is cleared; movements, sleeps,
    /// animations and cues keep their time, so the scene's end state is the one it produces itself. The session's long
    /// hold runs the simulation with neutral input and this line skip on every tick while <see cref="SequenceRunning"/>.
    /// </summary>
    public static class Hp3CutSceneSkip
    {
        /// <summary>A KWCutScene plays (player 1 is held by it).</summary>
        public static bool SequenceRunning(World w) => w != null && KWCutScene.Playing(w) != null;

        /// <summary>Ends the current line of every playing scene; returns the number of scenes touched.</summary>
        public static int SkipLines(World w)
        {
            if (w == null) return 0;
            int n = 0;
            float now = w.Level != null ? w.Level.TimeSeconds : 0f;
            foreach (var cs in w.AllActors<KWCutScene>())
            {
                if (cs.bDeleteMe || !cs.bInCutScene) continue;
                n++;
                foreach (var cc in cs.CutControllers.ToArray())
                {
                    if (cc == null || cc.bDeleteMe) continue;
                    if (cc.LastSayFinishesAt > now) cc.LastSayFinishesAt = now;
                    if (cc.CurrentAction is KWACTION_WaitForSay wfs && !wfs.bFinished) wfs.ForceFinish(cc);
                }
            }
            if (n > 0) Hp3Game.HudOf(Hp3Game.GetHeroController(w))?.SetSubtitleText("", 0f);
            return n;
        }

        /// <summary>
        /// The long hold: the playing scene runs its own skip, KWCutScene.ForceFinish (every controller's
        /// bDoForceFinish — moves end at their targets, waits and fades at once), also when it is marked NOBYPASS
        /// (the remake's option overrides that flag for this call only). Returns true when a scene was finished.
        /// </summary>
        public static bool ForceFinish(World w)
        {
            var cs = w != null ? KWCutScene.Playing(w) : null;
            if (cs == null) return false;
            bool nb = cs.bNoBypass;
            cs.bNoBypass = false;
            try { cs.ForceFinish(); }
            finally { cs.bNoBypass = nb; }
            return true;
        }

        /// <summary>Safety cap of the session's sequence run: 5 minutes of game time.</summary>
        public const int DefaultMaxTicks = 60 * 60 * 5;
    }
}
