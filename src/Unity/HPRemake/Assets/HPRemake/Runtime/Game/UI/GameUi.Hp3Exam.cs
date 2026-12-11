using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// H3.22 (hp3content13): the final exam's page — HGame.HPPageFinalExam (work/hp3/src/HGame/HPPageFinalExam.uc), opened
    /// by FinalExamGame's Menu state (the simulation side: Ported/HGame/FinalExam.cs). Laid out at the original fractions:
    /// the page (0.18, 0.28667, 0.64, 0.42667) on HP3_Menu.A_Misc.PopUpHalf, the title lblTitle (0.18, 0.3, 0.64, 0.10667:
    /// HPMenu challshieldmenu_3/4/5 by the level's ID rf / hfe / other), the five shields imgShield0-4 (left 0.21 + 0.08 k,
    /// top 0.42, 0.08 × 0.10667: Challenge_In for each shield found, Challenge_No for the others), the score btnScore
    /// (0.62, 0.44667, 0.16, 0.0533: found × 20 %), btnNo "Replay Final Exam?" (0.25, 0.65, 0.32, 0.04: ExamPopup_1 →
    /// LevelRepeatEvent) and btnYes "Exit Final Exam?" (0.25, 0.78, 0.32, 0.04: ExamPopup_2 → LevelExitEvent).
    /// The click goes to the simulation between ticks (Hp3Simulation.ChooseFinalExam). Only the host / offline game shows
    /// it (player 1's page, H3D4); a guest sees the host's choice through the level change.
    /// **Not the original (labelled):** text buttons (the page's GUIButton styles are not read).
    /// </summary>
    public sealed partial class GameUi
    {
        VisualElement _hp3Exam;
        /// <summary>The exam page is shown (tests).</summary>
        public bool Hp3ExamPageOpen => _hp3Exam != null && _hp3Exam.parent != null;

        void UpdateHp3ExamPage()
        {
            var sim = Session?.Hp3Sim;
            int found = sim != null && Session.Role != NetRole.Client ? sim.FinalExamPageShields : -1;
            if (found < 0) { if (_hp3Exam != null) CloseHp3Exam(); return; }
            if (Hp3ExamPageOpen) return;
            OpenPage("", () => { });
            _page.style.display = DisplayStyle.None;
            CurrentPage = "HP3 exam";
            var root = new VisualElement { name = "hp3-exam" };
            Frac(root, 0, 0, 1, 1);
            var box = new VisualElement { name = "hp3-exam-box" };
            Frac(box, 0.18f, 0.28667f, 0.64f, 0.42667f);
            var pop = Hp3MenuTexture("HP3_Menu.A_Misc.PopUpHalf");
            if (pop != null) { box.style.backgroundImage = new StyleBackground(pop); box.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; }
            else box.style.backgroundColor = new Color(0.1f, 0.08f, 0.06f, 0.97f);
            root.Add(box);
            string id = sim.World.Level?.ID ?? "";
            string titleKey = string.Equals(id, "rf", System.StringComparison.OrdinalIgnoreCase) ? "challshieldmenu_3"
                : string.Equals(id, "hfe", System.StringComparison.OrdinalIgnoreCase) ? "challshieldmenu_5" : "challshieldmenu_4";
            var title = new Label(Hp3Text(titleKey)) { name = "hp3-exam-title", pickingMode = PickingMode.Ignore };
            Frac(title, 0.18f, 0.3f, 0.64f, 0.10667f);
            title.style.fontSize = 24; title.style.color = Ink; title.style.unityTextAlign = TextAnchor.MiddleCenter;
            root.Add(title);
            var yes = Hp3MenuTexture("HP3_Menu.A_Menu.Challenge_In");
            var no = Hp3MenuTexture("HP3_Menu.A_Menu.Challenge_No");
            for (int k = 0; k < 5; k++)
            {
                var img = new VisualElement { name = $"hp3-exam-shield{k}", pickingMode = PickingMode.Ignore };
                Frac(img, 0.21f + 0.08f * k, 0.42f, 0.08f, 0.10667f);
                var t = k < found ? yes : no;
                if (t != null) { img.style.backgroundImage = new StyleBackground(t); img.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit; }
                root.Add(img);
            }
            var score = new Label((found * 20) + "%") { name = "hp3-exam-score", pickingMode = PickingMode.Ignore };
            Frac(score, 0.62f, 0.44667f, 0.16f, 0.0533f);
            score.style.fontSize = 22; score.style.color = Ink; score.style.unityTextAlign = TextAnchor.MiddleCenter;
            root.Add(score);
            Button Btn(string key, float top, bool exit, string name)
            {
                var b = new Button(() => { sim.ChooseFinalExam(exit); CloseHp3Exam(); }) { text = Hp3Text(key), name = name, focusable = true };
                Frac(b, 0.25f, top, 0.32f, 0.04f);
                b.style.fontSize = 16; b.style.backgroundColor = BtnBg; b.style.color = Ink;
                Border(b, Line, 1, 3);
                Highlight(b, Line);
                root.Add(b);
                return b;
            }
            Btn("ExamPopup_1", 0.65f, false, "hp3-exam-replay");
            var exitBtn = Btn("ExamPopup_2", 0.78f, true, "hp3-exam-exit");
            _hp3Exam = root;
            _menu.Add(root);
            exitBtn.schedule.Execute(() => exitBtn.Focus());
        }

        void CloseHp3Exam()
        {
            if (_hp3Exam != null) { _hp3Exam.RemoveFromHierarchy(); _hp3Exam = null; }
            if (CurrentPage == "HP3 exam") CloseMenu();
        }
    }
}
