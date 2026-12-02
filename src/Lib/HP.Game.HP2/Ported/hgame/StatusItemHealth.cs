using HP.Sim;
using HP.Sim.Engine;
using Color = HP.Game.HP2.Core.Object.Color;

// H2.6: hgame.StatusItemHealth — Harry's health counter: a change holds its colour (HoldChange), fades out (FadeChangeOut),
// back to NormalDisplay. The bar drawing (DrawItem, Canvas) is presentation and stays a stub; the draw colours are ported
// so the HUD can read them.

namespace HP.Game.HP2.hgame
{
    public partial class StatusItemHealth
    {
        /// <summary>hgame.StatusItemHealth.PreBeginPlay: StatusItem's, then three HUD textures by name (presentation).</summary>
        public override void Global_PreBeginPlay() => base.Global_PreBeginPlay();

        /// <summary>hgame.StatusItemHealth.IncrementCount: StatusItem's, remember the change, hold its colour.</summary>
        public override void IncrementCount(int nNum)
        {
            base.IncrementCount(nNum);
            nCurrChange = nNum;
            GotoState("HoldChange");
        }

        /// <summary>hgame.StatusItemHealth.IncrementCountPotential: a raised maximum also fills the bar.</summary>
        public override void IncrementCountPotential(int nNum)
        {
            base.IncrementCountPotential(nNum);
            if (nNum > 0) nCount = nCurrCountPotential;
        }

        static Color Rgb(float r, float g, float b) => new Color { R = (byte)(int)r, G = (byte)(int)g, B = (byte)(int)b };

        public virtual Color Global_GetHealthDrawColor() => Rgb(255, 255, 255);
        public virtual Color Global_GetChangeInHealthDrawColor() => Rgb(0, 0, 0);

        public partial class NormalDisplay
        {
            public override void BeginState(Actor a) => ((StatusItemHealth)a).nCurrChange = 0;
        }

        public partial class HoldChange
        {
            public override void Timer(Actor a) => a.GotoState("FadeChangeOut");
            public override Color GetHealthDrawColor(StatusItemHealth self) => self.nCurrChange < 0 ? Rgb(255, 0, 0) : Rgb(0, 255, 0);
            public override Color GetChangeInHealthDrawColor(StatusItemHealth self) => Rgb(255, 255, 255);

            public override float GetHoldChangeTime(StatusItemHealth self)
            {
                float fHoldTime = (UScript.Abs(self.nCurrChange) - 1) * 0.055f + 0.2f;
                return fHoldTime > 5.0f ? 5.0f : fHoldTime;
            }

            public override void BeginState(Actor a)
            {
                var self = (StatusItemHealth)a;
                self.SetTimer(self.GetHoldChangeTime(), false);
            }
        }

        public partial class FadeChangeOut
        {
            public override void Tick(Actor a, float fDelta)
            {
                var self = (StatusItemHealth)a;
                if (self.fCurrFadeTime <= self.fTotalFadeTime)
                {
                    self.fCurrFadeTime += fDelta;
                    if (self.fCurrFadeTime >= self.fTotalFadeTime)
                    {
                        self.fCurrFadeTime = self.fTotalFadeTime;
                        self.GotoState("NormalDisplay");
                    }
                }
            }

            public override Color GetHealthDrawColor(StatusItemHealth self)
            {
                float fFade = 255.0f * (self.fCurrFadeTime / self.fTotalFadeTime);
                return self.nCurrChange <= 0 ? Rgb(255, fFade, fFade) : Rgb(fFade, 255, fFade);
            }

            public override Color GetChangeInHealthDrawColor(StatusItemHealth self)
            {
                float fColor = 255.0f - 255 * (self.fCurrFadeTime / self.fTotalFadeTime);
                return Rgb(fColor, fColor, fColor);
            }

            public override float GetFadeChangeTime(StatusItemHealth self)
            {
                float fChangeTime = (UScript.Abs(self.nCurrChange) - 1) * 0.026f + 0.2f;
                return fChangeTime > 5.0f ? 5.0f : fChangeTime;
            }

            public override void BeginState(Actor a)
            {
                var self = (StatusItemHealth)a;
                self.fCurrFadeTime = 0f;
                self.fTotalFadeTime = self.GetFadeChangeTime();
            }
        }
    }
}
