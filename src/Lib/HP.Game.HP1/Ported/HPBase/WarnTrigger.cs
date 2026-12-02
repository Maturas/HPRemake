using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.SpawnThingy (work/hp1/src/HPBase/SpawnThingy.uc): when triggered, spawns SpawnClass at its
    /// location (tagged SpawnTag when set); a spawned jellybean is shot out along the spawner's rotation when
    /// bDirectional. Lev_Tut1: SpawnThingy0 (tag SpawnWizardCard, WizardCardCut's TRIGGER) spawns the Dumbledore card.
    /// </summary>
    public partial class SpawnThingy
    {
        /// <summary>
        /// HPBase.SpawnThingy.Trigger: spawn; jellybean + bDirectional → velocity (96 − 32 + Rand(64), 0, 40) rotated by
        /// Rotation, times fVelocityModifier. A failed spawn (None) is Accessed None in the original: nothing more.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (SpawnClass == null) return;
            var SpawnedObject = !SpawnTag.IsNone
                ? Spawn(SpawnClass, null, SpawnTag, Location)
                : Spawn(SpawnClass, null, default, Location);
            if (SpawnedObject != null && SpawnedObject.IsA("jellybean") && bDirectional)
            {
                var vel = new Vector(96 - 32 + Rand(64), 0f, 40f);
                vel = Rot(vel, Rotation);
                SpawnedObject.Velocity = vel * fVelocityModifier;
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.WarnTrigger (work/hp1/src/HPBase/WarnTrigger.uc): a help popup (HPBase.baseWarning) with the
    /// localized WarningMessage on Harry's HUD for <c>durration</c> seconds, when touched or triggered. Lev_Tut1: the
    /// jumping (HelpWithJumpingA..C, ingame_help_02..04) and wizard-card hints (HelpWithWizardCardsA/B, ingame_help_07/08),
    /// fired by Dispatcher6/Dispatcher2 from cut scenes; all TT_Shoot and bTriggerOnceOnly.
    /// </summary>
    public partial class WarnTrigger
    {
        /// <summary>HPBase.WarnTrigger.PostBeginPlay: Super, then PlayerHarry = the first baseHarry.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = null;
            foreach (var h in AllActors<baseHarry>()) { PlayerHarry = h; break; }
        }

        /// <summary>HPBase.WarnTrigger.Trigger (event): Touch(Other).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => Touch(Other);

        /// <summary>
        /// HPBase.WarnTrigger.Touch: no relevance test (any toucher, as in the original): Harry's HUD shows a
        /// baseWarning whose DisplayText is Localize("all", WarningMessage, "Pickup") and whose LifeSpan is durration;
        /// bTriggerOnceOnly → Disable('Touch') (which also blocks later Trigger → Touch calls: probe mask).
        /// Not the original (co-op): the popup is shown on the HUD of every player Harry (the original: the first
        /// baseHarry only); identical with one player. Not the original (language): the popup keeps the key
        /// (baseWarning.DisplayKey) and is localized when drawn (presentation language).
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            if (PlayerHarry != null) ShowWarning(PlayerHarry);
            foreach (var h in AllActors<baseHarry>())
                if (h != PlayerHarry && h.PlayerIndex >= 0) ShowWarning(h);
            if (bTriggerOnceOnly) Disable("Touch");
        }

        void ShowWarning(baseHarry h)
        {
            if (!(h.myHUD is baseHud hud)) return;     // Accessed None in the original: nothing shown
            hud.ShowPopup(typeof(baseWarning));
            if (hud.curPopup is baseWarning w)
            {
                w.DisplayText = WarningMessage;
                w.DisplayKey = WarningMessage;
                w.LifeSpan = durration;
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.baseWarning (work/hp1/src/HPBase/baseWarning.uc): a popup that draws its text centred at the
    /// top of the screen on a half-transparent panel (HPBase.Icons.leftPanel), in the biggest console font that fits.
    /// </summary>
    public partial class baseWarning
    {
        /// <summary>
        /// Not the original (language): the Localize key of <see cref="basePopup"/> text (WarnTrigger: the "Pickup"
        /// localisation file, section "all"); resolved when drawn so the simulation does not depend on the language.
        /// Null = draw <see cref="DisplayText"/> as is.
        /// </summary>
        public string DisplayKey;

        /// <summary>HPBase.baseWarning.Tick: Super.Tick (empty), fFlashTime += dt.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            fFlashTime += DeltaTime;
        }

        /// <summary>
        /// HPBase.baseWarning.Draw: text = DisplayText (localized from DisplayKey); LocalBigFont, or Med/Small when the text
        /// is wider than SizeX − 32; panel tile at (SizeX/2 − w/2 − 8, 8) of (w + 16) × (h + 16), text at (SizeX/2 − w/2, 16).
        /// The original's flash bookkeeping (bShow stays true; fFlashTime reset after 1 s / 0.5 s) changes nothing visible
        /// and is not written back while drawing (drawing never changes the simulation). Not the original: the panel's
        /// transparency (the script sets Alpha 0.5 and bTransparent on the shared texture object) is a translucent
        /// draw style here.
        /// </summary>
        public override void Draw(Canvas canvas)
        {
            if (!bShow) return;
            var saveFont = canvas.Font;
            var fonts = HudFonts.For(canvas.Backend?.Language);
            string text = DisplayKey != null ? SpellLessonScore.Localize(canvas, "all", DisplayKey, "Pickup") : DisplayText;
            float fTextWidth = 0f, fTextHeight = 0f;
            canvas.Font = fonts.LocalBigFont;
            canvas.TextSize(text, ref fTextWidth, ref fTextHeight);
            if (fTextWidth > canvas.SizeX - 32)
            {
                canvas.Font = fonts.LocalMedFont;
                canvas.TextSize(text, ref fTextWidth, ref fTextHeight);
                if (fTextWidth > canvas.SizeX - 32)
                {
                    canvas.Font = fonts.LocalSmallFont;
                    canvas.TextSize(text, ref fTextWidth, ref fTextHeight);
                }
            }
            canvas.SetPos((canvas.SizeX / 2) - (fTextWidth / 2f) - 8f, 8f);
            byte saveStyle = canvas.Style;
            canvas.Style = 3; // STY_Translucent (see summary)
            canvas.DrawTile("HPBase.Icons.leftPanel", fTextWidth + 16f, fTextHeight + 16f, 0f, 0f, 1f, 1f);
            canvas.Style = saveStyle;
            canvas.SetPos((canvas.SizeX / 2) - (fTextWidth / 2f), 16f);
            canvas.DrawText(text, false);
            canvas.Font = saveFont;
        }
    }
}
