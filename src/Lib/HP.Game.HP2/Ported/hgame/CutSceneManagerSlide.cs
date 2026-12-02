// Agent hp2unity, 2026-11-14 (the HP2 HUD in Unity: CutSceneManager drawing). Minimal labelled sim hook.
using HP.Sim.Engine;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// The cinema-border slide of hgame.CutSceneManager. In the original it runs inside the drawing:
    /// SlideIn.RenderHudItemManager / SlideOut.RenderHudItemManager (called from HPHud.PostRender every rendered frame
    /// while a border is active) add or remove 1/SLIDE_DIVISOR of the maximum height (Canvas.SizeY / 8) per frame and
    /// switch to Hold once the borders are fully in, or to Idle — clearing bBothBordersActive / bPopupBorderActive —
    /// once they are out. Those two flags are read by game logic (HPHud.IsCutSceneOrPopupInProgress: hgame.Characters'
    /// vendor lure, CountdownTimerManager), so the slide cannot stay presentation-only: without it the borders never
    /// left SlideIn/SlideOut here and IsCutSceneOrPopupInProgress stayed true after the first cut scene or pop-up.
    /// **Not the original (determinism, labelled):** one slide step per simulation tick instead of per rendered frame
    /// (the reference recordings run one frame per 1/60 s tick, so the state changes fall on the same frames up to the
    /// order of actor ticks within a frame), with the height kept in units of a 480-high canvas
    /// (<see cref="NominalMaxBorderHeight"/>); the presentation scales it to its canvas. No step while the in-game menu
    /// (FEBook) is open, as PostRender returns early then — the book is our pause, during which the simulation does not
    /// tick at all.
    /// </summary>
    public partial class CutSceneManager
    {
        /// <summary>GetMaxBorderHeightFromCanvasHeight(480) = 480 / 8: the unit of <see cref="fCurrBorderHeight"/> here.</summary>
        public const float NominalMaxBorderHeight = 60f;

        /// <summary>The current border height as a share of the maximum (0..1), for the presentation.</summary>
        public float BorderFraction => fCurrBorderHeight <= 0f ? 0f : fCurrBorderHeight >= NominalMaxBorderHeight ? 1f : fCurrBorderHeight / NominalMaxBorderHeight;

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (IsInState("SlideIn"))
            {
                // hgame.CutSceneManager.SlideIn.SetCurrBorderHeight + the Hold switch of SlideIn.RenderHudItemManager.
                if (fCurrBorderHeight < NominalMaxBorderHeight) fCurrBorderHeight += NominalMaxBorderHeight / SLIDE_DIVISOR;
                if (fCurrBorderHeight > NominalMaxBorderHeight) fCurrBorderHeight = NominalMaxBorderHeight;
                if (fCurrBorderHeight >= NominalMaxBorderHeight) GotoState("Hold");
            }
            else if (IsInState("SlideOut"))
            {
                // hgame.CutSceneManager.SlideOut.RenderHudItemManager / SetCurrBorderHeight.
                if (bResetBorderHeightToMax)
                {
                    fCurrBorderHeight = NominalMaxBorderHeight;
                    bResetBorderHeightToMax = false;
                }
                if (fCurrBorderHeight > 0f) fCurrBorderHeight -= NominalMaxBorderHeight / SLIDE_DIVISOR;
                if (fCurrBorderHeight < 0f) fCurrBorderHeight = 0f;
                if (fCurrBorderHeight <= 0f)
                {
                    bBothBordersActive = false;
                    bPopupBorderActive = false;
                    GotoState("Idle");
                }
            }
        }
    }
}
