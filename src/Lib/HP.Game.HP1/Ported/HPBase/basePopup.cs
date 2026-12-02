using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.basePopup (work/hp1/src/HPBase/basePopup.uc): a HUD popup actor; it removes itself when Harry
    /// raises clearMessages (set by the aiming state) after its first half second.
    /// </summary>
    public partial class basePopup
    {
        /// <summary>
        /// HPBase.basePopup.PostBeginPlay: finds Harry (the first baseHarry). Not the original (co-op): when the popup's
        /// owner is a player's HUD, that player's Harry is used, so each player's lesson popup reads its own scores.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = FindPopupHarry(this);
        }

        internal static baseHarry FindPopupHarry(Actor popup)
        {
            if (popup.Owner is HUD hud && hud.Owner is baseHarry own) return own;
            foreach (var h in popup.AllActors<baseHarry>()) return h;
            return null;
        }

        /// <summary>HPBase.basePopup.Draw: nothing.</summary>
        public virtual void Draw(Canvas Canvas) { }

        /// <summary>HPBase.basePopup auto state popstate: Begin: Sleep(0.5); clear the flag; poll it every 0.03 s.</summary>
        public partial class popstate
        {
            static readonly string[] _labels = { "Begin", "poploop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (basePopup)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.Sleep(0.5f);
                        return 100;
                    case 100:
                        if (self.PlayerHarry != null) self.PlayerHarry.ClearMessages = false;
                        goto case 1;
                    case 1: // poploop:
                        if (self.PlayerHarry != null && self.PlayerHarry.ClearMessages)
                        {
                            self.PlayerHarry.ClearMessages = false;
                            self.Destroy();
                            return Stop;
                        }
                        self.Sleep(0.03f);
                        return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.SpellLessonScore: during the spell lesson, "score n%" (counting up while the HUD's
    /// bScoreCountUp runs) and "pass mark m%", yellow, LocalBigFont, centred near the bottom.
    /// </summary>
    public partial class SpellLessonScore
    {
        /// <summary>HPBase.SpellLessonScore.PostBeginPlay: finds Harry (own field), then basePopup.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay()
        {
            PlayerHarry = FindPopupHarry(this);
            base.Global_PostBeginPlay();
        }

        /// <summary>HPBase.SpellLessonScore.Draw.</summary>
        public override void Draw(Canvas canvas)
        {
            var h = PlayerHarry;
            if (h == null) return;
            int iScore = (int)(h.LessonScore * 100f);
            int iPassMark = (int)(h.LessonPass * 100f);
            var saveFont = canvas.Font;
            var SaveColor = canvas.DrawColor;
            canvas.Font = HudFonts.For(canvas.Backend?.Language).LocalBigFont;
            canvas.DrawColor.R = 255; canvas.DrawColor.G = 255; canvas.DrawColor.B = 0;
            float fTextWidth = 0f, fTextHeight = 0f;
            string LessonText;
            if (iScore >= 0)
            {
                if (h.myHUD is baseHud hud && hud.bScoreCountup)
                    iScore = (int)(iScore * (hud.fMaxScoreCountTime - hud.fScoreCountTime) / hud.fMaxScoreCountTime);
                LessonText = Localize(canvas, "all", "lesson_text_02", "Pickup");
                canvas.TextSize(LessonText, ref fTextWidth, ref fTextHeight);
                canvas.SetPos((canvas.SizeX / 2) - (fTextWidth / 2f), canvas.SizeY - 80);
                canvas.DrawText(LessonText + " " + iScore + "%", false);
                LessonText = Localize(canvas, "all", "lesson_text_01", "Pickup");
                canvas.TextSize(LessonText, ref fTextWidth, ref fTextHeight);
                canvas.SetPos((canvas.SizeX / 2) - (fTextWidth / 2f), canvas.SizeY - 48);
                canvas.DrawText(LessonText + " " + iPassMark + "%", false);
            }
            else
            {
                canvas.SetPos(32f, canvas.SizeY - 48);
                LessonText = Localize(canvas, "all", "lesson_text_01", "Pickup");
                canvas.DrawText(LessonText + " " + iPassMark + "%", false);
            }
            canvas.Font = saveFont;
            canvas.DrawColor = SaveColor;
        }

        internal static string Localize(Canvas c, string section, string key, string package)
            => c.Backend?.Localize(section, key, package) ?? "";
    }

    /// <summary>Hand port of HPBase.SpellLessonFinalScore: "level n/4" and the verdict for 5/15/30/50 points.</summary>
    public partial class SpellLessonFinalScore
    {
        /// <summary>HPBase.SpellLessonFinalScore.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay()
        {
            PlayerHarry = basePopup.FindPopupHarry(this);
            base.Global_PostBeginPlay();
        }

        /// <summary>HPBase.SpellLessonFinalScore.Draw.</summary>
        public override void Draw(Canvas canvas)
        {
            var h = PlayerHarry;
            if (h == null) return;
            var saveFont = canvas.Font;
            var SaveColor = canvas.DrawColor;
            canvas.Font = HudFonts.For(canvas.Backend?.Language).LocalBigFont;
            canvas.DrawColor.R = 255; canvas.DrawColor.G = 255; canvas.DrawColor.B = 0;
            float w = 0f, ht = 0f;
            string LessonText = SpellLessonScore.Localize(canvas, "all", "lesson_text_03", "Pickup");
            canvas.TextSize(LessonText, ref w, ref ht);
            canvas.SetPos((canvas.SizeX / 2) - (w / 2f), (canvas.SizeY / 2) - 40);
            canvas.DrawText(LessonText + " " + h.iLevelReached + "/4", false);
            switch (h.iLessonPoints)
            {
                case 5: LessonText = SpellLessonScore.Localize(canvas, "all", "lesson_text_04", "Pickup"); break;
                case 15: LessonText = SpellLessonScore.Localize(canvas, "all", "lesson_text_05", "Pickup"); break;
                case 30: LessonText = SpellLessonScore.Localize(canvas, "all", "lesson_text_06", "Pickup"); break;
                case 50: LessonText = SpellLessonScore.Localize(canvas, "all", "lesson_text_07", "Pickup"); break;
            }
            canvas.TextSize(LessonText, ref w, ref ht);
            canvas.SetPos((canvas.SizeX / 2) - (w / 2f), canvas.SizeY / 2);
            canvas.DrawText(LessonText, false);
            canvas.Font = saveFont;
            canvas.DrawColor = SaveColor;
        }
    }
}
