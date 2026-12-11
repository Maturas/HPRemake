using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

// H3.24 (hp3content16): the end of HP3's story path.
// * HGame.MenuObject (work/hp3/src/HGame/MenuObject.uc): HP3_GroundsHub at GState100 — the last-day scenes
//   (10510TaskedLastDay, its bumps, 10529EndLastDayRetrn) end with "Harry Trigger MenuObject_FinalDay": Waiting → Menu,
//   which shows the HUD and opens its MenuName page (HGame.HPPageAchievements). The page's Back button
//   (HPPageAchievements.InternalOnClick) calls TriggerMenuExitEvent(0) — MenuExitEvent[0] = 10530EndLastDayYes (→
//   ChangeLevel HP3_Final) — when every achievement of the list is done (or HPHeroController.bLastDayCheat), else
//   TriggerMenuExitEvent(1) (10531EndLastDayNO: McGonagall sends Harry back to finish them).
// * HGame.HPAction_RunFinalCredits (HPAction_RunFinalCredits.uc): HP3_Final's 10530EndLastDayYes_EndGame —
//   HPHeroController.bFinalCredits, ClientOpenMenu("HGame.HPPageCredits").
// **Not the original (labelled):** as the exam page (FinalExam.cs) the GUI pages are not simulated: an open page is a
// remake field (MenuObject.bPageOpen, HPHeroController.bFinalCredits), the Back click arrives from the front end as
// Hp3Game.CloseAchievements (out of tick, player 1's), and the pages' SetPause has no counterpart (the world ticks under
// them). The achievements list is computed from the ported managers; the portrait passwords (PortraitPasswordManager,
// not ported) count 0 of 8 — the achievement "Portrait Passwords" cannot be done yet, so the Back click takes the
// 10531EndLastDayNO path unless bLastDayCheat (as in the original with any achievement missing). H3.25: the passwords
// are counted from the ported PortraitPasswordManager (PortraitPasswords.cs).
namespace HP.Game.HP3.HGame
{
    public partial class MenuObject
    {
        /// <summary>Not the original (see the file note): this object's page (MenuName) is open.</summary>
        public bool bPageOpen;

        public virtual void TriggerMenuExitEvent(int ID)
        {
            var n = ID >= 0 && ID < MenuExitEvent.Length ? MenuExitEvent[ID] : Name.None;
            CutLog.Add(XLevel, $"{ObjectName} TriggerEvent {ID} {n}");
            if (!n.IsNone) Hp3Game.GetHeroController(XLevel)?.TriggerEvent(n, this, null);
            GotoState("Waiting");
        }

        public partial class Waiting
        {
            public override void BeginState(Actor self) => CutLog.Add(self.XLevel, $"{self.ObjectName}->Waiting");

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                CutLog.Add(self.XLevel, $"{self.ObjectName}->Waiting Trigger from: {Other?.ObjectName}");
                self.GotoState("Menu");
            }
        }

        public partial class Menu
        {
            public override void BeginState(Actor self)
            {
                var m = (MenuObject)self;
                CutLog.Add(self.XLevel, $"{self.ObjectName}->Menu");
                Hp3Game.HudOf(Hp3Game.GetHeroController(self.XLevel))?.SetHideHUD(false);
                CutLog.Add(self.XLevel, $"{self.ObjectName} ClientOpenMenu {m.MenuName}");
                m.bPageOpen = true;
            }

            public override void EndState(Actor self)
            {
                ((MenuObject)self).bPageOpen = false;
                Hp3Game.HudOf(Hp3Game.GetHeroController(self.XLevel))?.SetHideHUD(false);
            }
        }
    }

    public partial class HPAction_RunFinalCredits
    {
        /// <summary>InitActionFor: the hero controller's bFinalCredits, the credits page opened (see the file note); the
        /// action does not block (returns false).</summary>
        public override bool InitActionFor(KWCutController C)
        {
            if (Hp3Game.GetHeroController(C.XLevel) is HPHeroController hc) hc.bFinalCredits = true;
            CutLog.Add(C.XLevel, "RunFinalCredits ClientOpenMenu HGame.HPPageCredits");
            // HPPageCredits.InitComponent (H3.25): StopMusic(MenuSongHandle), ConsoleCommand PAUSESOUNDS,
            // PlayMusic("cue5_hogwarts_intro", 1.0, true, true). **Not the original (labelled):** PAUSESOUNDS (pause
            // every playing sound) is a stop of every song; the page's own song is a looping stab, as in the script.
            Hp3Game.MusicEvent(C.XLevel, null, 0f, false);
            Hp3Game.MusicEvent(C.XLevel, CreditsRoll.Song, 1f, true, stab: true);
            CutLog.Add(C.XLevel, "HPPageCredits PAUSESOUNDS, PlayMusic " + CreditsRoll.Song);
            return false;
        }

        public override string GetActionString() => ActionString;
    }

    /// <summary>
    /// The credits roll of HGame.HPPageCredits (work/hp3/src/HGame/HPPageCredits.uc; the generated HPPageCredits GUI class stays an inert stub) the final credits open (H3.25): a
    /// presentation-side model (not an actor, not in snapshots: the original's GUI page runs on real time, Timer every
    /// 0.02 s), driven and drawn by the front end. InitComponent: ..\System\credits.txt read line by line
    /// (LoadStringArray); 18 line slots LS[i].Y = 0.1 + i · (0.9 − 0.1) / 18, valid, empty. Timer: every slot moves up
    /// 0.004; one above 0.1 wraps to 0.9 and takes the file's next line (GetString: "**" → font 0, "*" → font 1, else
    /// font 2; the marker's 2 / 1 first characters dropped). OnDraw: Active = any slot valid; the first frame with none
    /// (the file read past its end) sets ShuttingDown and a 2 s one-shot timer, whose Timer finds !Active → ExitCredits.
    /// GetString's bound is the script's (StringIndex &gt; Length): reading at Length gives "" (UnrealScript's
    /// out-of-bounds read of a dynamic array).
    /// </summary>
    public sealed class CreditsRoll
    {
        public const string Song = "cue5_hogwarts_intro";
        public const float High = 0.1f, Low = 0.9f, Increment = 0.004f, Interval = 0.02f;
        public const int LineMax = 18;

        public struct LineStruct { public string Text; public bool Valid; public int FontSize; public float Y; }

        public readonly LineStruct[] LS = new LineStruct[LineMax];
        public readonly System.Collections.Generic.List<string> FileString;
        public int StringIndex;
        public bool Active = true, ShuttingDown;
        /// <summary>ExitCredits has run (the roll ended or Esc).</summary>
        public bool Exited;
        float _timerRate = Interval, _timerCounter;
        bool _timerLoop = true;

        public CreditsRoll(System.Collections.Generic.IEnumerable<string> lines)
        {
            FileString = new System.Collections.Generic.List<string>(lines ?? Array.Empty<string>());
            float offsetY = (Low - High) / LineMax;
            for (int i = 0; i < LineMax; i++) LS[i] = new LineStruct { Y = High + i * offsetY, Valid = true, Text = "" };
        }

        /// <summary>LoadStringArray(FileString, "..\System\credits.txt") from the install's System folder (UTF-16 with
        /// its BOM, or UTF-8/ANSI); null when the file is missing.</summary>
        public static CreditsRoll Load(string systemDir)
        {
            if (string.IsNullOrEmpty(systemDir) || !System.IO.Directory.Exists(systemDir)) return null;
            var f = System.IO.Directory.GetFiles(systemDir).FirstOrDefault(p => string.Equals(System.IO.Path.GetFileName(p), "credits.txt", StringComparison.OrdinalIgnoreCase));
            if (f == null) return null;
            string text;
            using (var r = new System.IO.StreamReader(f, System.Text.Encoding.Default, true)) text = r.ReadToEnd();
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
            return new CreditsRoll(lines);
        }

        /// <summary>Real time passes (seconds): the page's timer fires every 0.02 s (then once after 2 s while
        /// shutting down), and each frame's OnDraw bookkeeping runs after the timers. Returns <see cref="Exited"/>.</summary>
        public bool Advance(float dt)
        {
            if (Exited) return true;
            _timerCounter += dt;
            while (!Exited && _timerRate > 0f && _timerCounter >= _timerRate)
            {
                _timerCounter -= _timerRate;
                if (!_timerLoop) _timerRate = 0f;
                Timer();
            }
            if (!Exited) OnDrawState();
            return Exited;
        }

        void Timer()
        {
            if (!Active) { ExitCredits(); return; }
            for (int i = 0; i < LineMax; i++)
            {
                LS[i].Y -= Increment;
                if (LS[i].Y >= High) continue;
                LS[i].Y = Low;
                LS[i].Valid = GetString(out LS[i].Text, out LS[i].FontSize);
            }
        }

        /// <summary>Credits_OnDraw's state: Active (any valid line), and the 2 s shut-down timer once none is.</summary>
        void OnDrawState()
        {
            Active = LS.Any(l => l.Valid);
            if (!Active && !ShuttingDown)
            {
                ShuttingDown = true;
                _timerRate = 2f; _timerLoop = false; _timerCounter = 0f;
            }
        }

        bool GetString(out string dst, out int fontSize)
        {
            dst = ""; fontSize = 2;
            if (StringIndex > FileString.Count) return false;
            string src = StringIndex < FileString.Count ? FileString[StringIndex] : "";
            StringIndex++;
            if (src.IndexOf("**", StringComparison.Ordinal) != -1) { dst = src.Length >= 2 ? src.Substring(2) : ""; fontSize = 0; }
            else if (src.IndexOf('*') != -1) { dst = src.Substring(1); fontSize = 1; }
            else dst = src;
            return true;
        }

        /// <summary>ExitCredits (the page side; the game side is Hp3Game.EndFinalCredits).</summary>
        public void ExitCredits() => Exited = true;
    }
}

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>The level's MenuObject whose page is open (the last day's HPPageAchievements), or null.</summary>
        public static HP.Game.HP3.HGame.MenuObject AchievementsPage(World w) =>
            w?.Actors.OfType<HP.Game.HP3.HGame.MenuObject>().FirstOrDefault(m => m != null && !m.bDeleteMe && m.bPageOpen);

        static readonly string[][] AchievementCards =
        {
            new[] { "WC_Babayaga", "WC_MalodoraGrymm", "WC_LeticiaSomnolens", "WC_OldMotherHubbard", "WC_CordeliaMisericordia" },
            new[] { "WC_JoscelindWadcock", "WC_GwenogJones", "WC_CyprianYoudle", "WC_RoderickPlumpton", "WC_BowmanWright" },
            new[] { "WC_BrantheBloodthirsty", "WC_Cyclops", "WC_Goliath", "WC_Morholt", "WC_HengistofUpperBarnton" },
        };

        /// <summary>
        /// HPPageAchievements.InitTotals: the list's counts — [0..2] the Carpe Retractum, Draconifors-Lapifors and Glacius
        /// challenge shields (done at 10), [3..5] the Monster Book, Hippogriff and Pixie card sets (done at 5), [6] the
        /// portrait passwords (done at 8), [7] the collector's cards (of 80, not required).
        /// </summary>
        public static (int count, int of, bool done)[] Achievements(World w)
        {
            var csm = ChallengeStarManagerOf(w);
            var wcm = WizardCardManagerOf(w);
            var res = new (int, int, bool)[8];
            string[] ids = { "CR", "DL", "GL" };
            for (int i = 0; i < 3; i++)
            {
                int n = csm?.NumFound(ids[i]) ?? 0;
                res[i] = (n, csm?.TotalInLevel(ids[i]) ?? 10, n == 10);
            }
            for (int s = 0; s < 3; s++)
            {
                int n = AchievementCards[s].Count(c => Type.GetType($"HP.Game.HP3.HGame.{c}") is Type t && wcm?.HasWizardCardBeenFound(t) == true);
                res[3 + s] = (n, 5, n == 5);
            }
            // The eight passwords PP_HesperStarkley … PP_LeopoldinaSmethwyck (EPortraitPassword 0..7), H3.25.
            var ppm = PortraitPasswordManagerOf(w);
            int pp = 0;
            for (int i = 0; i < 8; i++) if (ppm?.OwnsPortraitPassword(i) == true) pp++;
            res[6] = (pp, 8, pp == 8);
            res[7] = (wcm?.GetFoundCardCount() ?? 0, 80, false);
            return res;
        }

        /// <summary>
        /// HPPageAchievements.InternalOnClick(ButtonBack) from the last day's menu: every achievement 0..6 done (or
        /// HPHeroController.bLastDayCheat) → the MenuObject's exit event 0 (10530EndLastDayYes), else 1
        /// (10531EndLastDayNO); the page closes. False when no page is open. Called by the front end (see LastDay.cs).
        /// </summary>
        public static bool CloseAchievements(World w)
        {
            var m = AchievementsPage(w);
            if (m == null) return false;
            var hc = GetHeroController(w) as HP.Game.HP3.HGame.HPHeroController;
            bool all = Achievements(w).Take(7).All(a => a.done) || hc?.bLastDayCheat == true;
            CutLog.Add(w, $"HPPageAchievements Back: all done {all}");
            m.bPageOpen = false;
            m.TriggerMenuExitEvent(all ? 0 : 1);
            return true;
        }

        /// <summary>HPAction_RunFinalCredits has run: the credits page (HGame.HPPageCredits) is up.</summary>
        public static bool FinalCredits(World w) => (GetHeroController(w) as HP.Game.HP3.HGame.HPHeroController)?.bFinalCredits == true;

        /// <summary>
        /// HPPageCredits.ExitCredits, the game side (H3.25): StopMusic(MenuSongHandle); with bFinalCredits set it is
        /// cleared and the page replaced by HGame.HPPageFrontEnd (the front end: the remake's caller returns to the
        /// launcher — labelled there). False when the credits were not the final ones. Called by the front end.
        /// </summary>
        public static bool EndFinalCredits(World w)
        {
            if (!(GetHeroController(w) is HP.Game.HP3.HGame.HPHeroController hc) || !hc.bFinalCredits) return false;
            MusicEvent(w, null, 0f, false);
            hc.MenuSongHandle = 0;
            hc.bFinalCredits = false;
            CutLog.Add(w, "HPPageCredits ExitCredits: ReplaceMenu HGame.HPPageFrontEnd");
            return true;
        }
    }
}
