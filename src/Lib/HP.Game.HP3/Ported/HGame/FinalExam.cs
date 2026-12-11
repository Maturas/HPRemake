using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

// H3.22 (hp3content13): the final exams' end — HGame.FinalExamGame (work/hp3/src/HGame/FinalExamGame.uc) and the
// simulation side of its page HGame.HPPageFinalExam (HPPageFinalExam.uc). The exam's last scene (e.g. 10100RonExamExitWIN /
// 10101RonExamExitLOSE: "Ron Trigger FinalExamGame") triggers the game: Waiting → Menu, which shows the HUD and opens
// the page — the exam's challenge shields (Challenge_In per shield found of the level, Challenge_No for the others),
// the score (found × 20 %), "Replay Final Exam?" (btnNo, HPMenu ExamPopup_1) and "Exit Final Exam?" (btnYes,
// ExamPopup_2). A click triggers LevelExitEvent (Yes) or LevelRepeatEvent (No) with the game as instigator (the
// level's cut-scene triggers: RonExamExitDONE → ChangeLevel HP3_FA2Hermione, RonExamExitReplay → ChangeLevel
// HP3_FA1Ron) and closes the page.
// **Not the original (labelled):** the GUI page is not simulated: the open page is FinalExamGame.bPageOpen (a remake
// field, kept in snapshots) and the click arrives from the front end as Hp3Game.ChooseFinalExam (the host's player 1,
// out of tick — as the HP2 book pages; H3D4: the exam's menu is player 1's). The page's SetPause(false) has no
// counterpart: the GUI controller does not pause for this page (GUIPage.bPauseIfPossible is false by default), and the
// world ticks under it as it does in the original.
namespace HP.Game.HP3.HGame
{
    public partial class FinalExamGame
    {
        /// <summary>Not the original (see the file note): HGame.HPPageFinalExam is open for this game.</summary>
        public bool bPageOpen;

        public virtual Name GetLevelExitEventName() => LevelExitEvent;
        public virtual Name GetLevelRepeatEventName() => LevelRepeatEvent;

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
            /// <summary>Menu.BeginState: the HUD shown, ClientOpenMenu("HGame.HPPageFinalExam").</summary>
            public override void BeginState(Actor self)
            {
                CutLog.Add(self.XLevel, $"{self.ObjectName}->Menu");
                var hc = Hp3Game.GetHeroController(self.XLevel);
                Hp3Game.HudOf(hc)?.SetHideHUD(false);
                ((FinalExamGame)self).bPageOpen = true;
            }

            public override void EndState(Actor self) => Hp3Game.HudOf(Hp3Game.GetHeroController(self.XLevel))?.SetHideHUD(false);
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>The level's FinalExamGame whose page is open (HPPageFinalExam), or null.</summary>
        public static HP.Game.HP3.HGame.FinalExamGame FinalExamPage(World w) =>
            w?.Actors.OfType<HP.Game.HP3.HGame.FinalExamGame>().FirstOrDefault(g => g != null && !g.bDeleteMe && g.bPageOpen);

        /// <summary>HPPageFinalExam.InitComponent's count: the shields found of the level (ChallengeStarManager.NumFound);
        /// the page shows Count × 20 %.</summary>
        public static int FinalExamShields(World w) => ChallengeStarManagerOf(w)?.NumFound() ?? 0;

        /// <summary>
        /// HPPageFinalExam.InternalOnClick: Yes (<paramref name="exit"/>, "Exit Final Exam?") triggers the game's
        /// LevelExitEvent, No ("Replay Final Exam?") its LevelRepeatEvent, instigated by the game; the page closes.
        /// False when no page is open. Called by the front end (see the file note of FinalExam.cs).
        /// </summary>
        public static bool ChooseFinalExam(World w, bool exit)
        {
            var g = FinalExamPage(w);
            if (g == null) return false;
            var ev = exit ? g.GetLevelExitEventName() : g.GetLevelRepeatEventName();
            CutLog.Add(w, $"HPPageFinalExam Trigger {g.ObjectName} {ev}");
            g.bPageOpen = false;
            var pc = GetHeroController(w);
            if (pc != null) pc.TriggerEvent(ev, g, null);
            else g.TriggerEvent(ev, g, null);
            return true;
        }
    }
}
