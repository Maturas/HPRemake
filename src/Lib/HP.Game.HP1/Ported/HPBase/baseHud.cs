using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Presentation-side state that the original HUD script changes while drawing (PostRender runs once per rendered
    /// frame): the cut-scene border slide and the countdown tick bookkeeping. Not the original: kept out of the HUD
    /// actor's simulated fields (fCutSceneBoarderOffset, fLastTickTime) so drawing never writes simulation state.
    /// </summary>
    public sealed class HudRenderState
    {
        public float CutSceneBoarderOffset;
        public float LastTickTime;
        // Not the original (modern option, owner 2026-11-13): modern subtitles.
        /// <summary>
        /// **Not the original (modern option "Modern subtitles", owner 2026-11-13):** presentation asks for no cut-scene
        /// border this render (the subtitle is drawn by the presentation over the full view instead).
        /// </summary>
        public bool HideBorder;
    }

    /// <summary>
    /// Hand port of HPBase.baseHud (work/hp1/src/HPBase/baseHud.uc): icon messages (subtitles), countdown, score
    /// count-up, popups, cut-scene borders, health bar. Tick and the Set/Start/Stop/Show functions run in the
    /// simulation; the Draw* functions are called from PostRender by presentation with a <see cref="Canvas"/>.
    /// </summary>
    public partial class baseHud
    {
        /// <summary>Per-HUD render state (see <see cref="HudRenderState"/>).</summary>
        [NonSnapshot] public HudRenderState Render = new HudRenderState();

        /// <summary>The Harry that owns this HUD.</summary>
        protected baseHarry OwnerHarry => Owner as baseHarry;

        /// <summary>HPBase.baseHud.Tick: Super.Tick, then the icon message times out.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (curIconMessage.valid)
            {
                curIconMessage.duration -= DeltaTime;
                if (curIconMessage.duration < 0f) curIconMessage.valid = false;
            }
        }

        /// <summary>HPBase.baseHud.SetScoreCountTime.</summary>
        public virtual void SetScoreCountTime(float T) { fScoreCountTime = T; fMaxScoreCountTime = T; }

        /// <summary>HPBase.baseHud.PlayHUDGame.</summary>
        public virtual void PlayHUDGame(bool bEnable) { bPlayQHUDGame = bEnable; }

        /// <summary>HPBase.baseHud.SetHUDGameType.</summary>
        public virtual void SetHUDGameType(_HUDGameType GameType) { HUDGameType = GameType; }

        /// <summary>HPBase.baseHud.StartCountdown.</summary>
        public virtual void StartCountdown(float Time)
        {
            bCountingDown = true;
            fCountdownTime = Time;
            fStartCountdown = Time;
            fLastTickTime = 0f;
            Render.LastTickTime = 0f;
        }

        /// <summary>HPBase.baseHud.StopCountdown.</summary>
        public virtual void StopCountdown() { bCountingDown = false; }

        /// <summary>HPBase.baseHud.GetCountdown.</summary>
        public virtual float GetCountdown() => bCountingDown ? fCountdownTime : 0f;

        /// <summary>HPBase.baseHud.ShowPopup: spawns the popup (owned by this HUD).</summary>
        public virtual void ShowPopup(Type popup)
        {
            curPopup = popup == null ? null : (basePopup)Spawn(popup);
        }

        /// <summary>HPBase.baseHud.DestroyPopup.</summary>
        public virtual void DestroyPopup()
        {
            if (curPopup != null)
            {
                curPopup.Destroy();
                curPopup = null;
            }
        }

        /// <summary>HPBase.baseHud.ReceiveIconMessage: the subtitle/icon message shown for duration seconds.</summary>
        public virtual void ReceiveIconMessage(ObjRef Icon, string Message, float duration)
        {
            curIconMessage.Icon = Icon;
            curIconMessage.Message = Message;
            curIconMessage.duration = duration;
            curIconMessage.valid = true;
        }

        /// <summary>HPBase.baseHud.ToggleDialog (exec).</summary>
        public virtual void ToggleDialog() { bDrawDialogText = !bDrawDialogText; }

        // ------------------------------------------------------------------------------------------
        // Drawing (presentation): only reads simulation state, writes the canvas and Render.

        /// <summary>
        /// HPBase.baseHud.HUDSetup: Canvas.Reset, SpaceX 0, bNoSmooth, white, font MedInkFont (AsianFontMed for Asian
        /// languages; the original's Thai check overrides the Asian font back to MedInkFont, kept).
        /// </summary>
        public virtual void HUDSetup(Canvas Canvas)
        {
            Canvas.Reset();
            Canvas.SpaceX = 0f;
            Canvas.bNoSmooth = true;
            Canvas.DrawColor.R = 255; Canvas.DrawColor.G = 255; Canvas.DrawColor.B = 255;
            var f = HudFonts.For(Canvas.Backend?.Language);
            if (f.bUseAsianFont) Canvas.Font = "HPBase.AsianFontMed";
            if (f.bUseThaiFont) Canvas.Font = "HPBase.ThaiFontMed";
            else Canvas.Font = "HPBase.MedInkFont";
        }

        /// <summary>HPBase.baseHud.DrawHealth: the health bar (empty part drawn over the full icon from the top).</summary>
        public virtual void DrawHealth(Canvas Canvas)
        {
            if (!(Owner is baseHarry h)) return;
            int ox = 0, oy = 0;
            Canvas.SetPos(ox, oy);
            Canvas.DrawIcon("HPBase.Icons.HarryBarFull", 1f);
            float Health = h.GetHealth();
            Health = UScriptMath.FClamp(Health, 0f, 1.0f);
            ObjRef HealthBar = "HPBase.Icons.HarryBarEmpty";
            Canvas.SetPos(ox, oy);
            int u = Canvas.USize(HealthBar), v = Canvas.VSize(HealthBar);
            float hgt = (v - 50) * (1f - Health) + 25f;
            Canvas.DrawTile(HealthBar, u, hgt, 0f, 0f, u, hgt);
        }

        /// <summary>
        /// HPBase.baseHud.DrawCountdown (the second, active version): the hourglass bar bottom right, and a timer tick
        /// sound whenever a second has passed since the last one (sound choice by time left). The tick sound is played
        /// from drawing as in the original (presentation event through the canvas back end).
        /// </summary>
        public virtual void DrawCountdown(Canvas Canvas)
        {
            if (!(Owner is baseHarry)) return;
            if (!bCountingDown) return;
            ObjRef TimerFull = "HPBase.Icons.TimerBarFull";
            int u = Canvas.USize(TimerFull), v = Canvas.VSize(TimerFull);
            int Ox = Canvas.SizeX - u - 8;
            int Oy = Canvas.SizeY - 160;
            Canvas.SetPos(Ox, Oy);
            Canvas.DrawIcon("HPBase.Icons.TimerBarEmpty", 1f);
            float TimeRemaining = fCountdownTime / fStartCountdown;
            Canvas.SetPos(Ox, Oy);
            float w = (u - 97) * TimeRemaining + 97f;
            Canvas.DrawTile(TimerFull, w, v, 0f, 0f, w, v);
            if (Math.Abs(Render.LastTickTime - fCountdownTime) > 1.0f)
            {
                ObjRef s;
                if (fCountdownTime > 30f) s = "HPSounds.menu_sfx.timer_1";
                else if (fCountdownTime > 20f) s = "HPSounds.menu_sfx.timer_2";
                else if (fCountdownTime > 15f) s = "HPSounds.menu_sfx.timer_3";
                else if (fCountdownTime > 10f) s = "HPSounds.menu_sfx.timer_4";
                else if (fCountdownTime > 5f) s = "HPSounds.menu_sfx.timer_5";
                else s = "HPSounds.menu_sfx.timer_6";
                Canvas.Backend?.PlayHudSound(s, 0.5f);
                Render.LastTickTime = fCountdownTime;
            }
        }

        /// <summary>
        /// HPBase.baseHud.DrawCutSceneBoarder: black bars (Texture'leftPanel' stretched) slide in to SizeY/8 by 1/5 of the
        /// remaining distance per rendered frame while in cut-scene mode or showing a message, and out otherwise.
        /// Faithful: the slide is per rendered frame (frame-rate dependent, as in the original).
        /// </summary>
        public virtual void DrawCutSceneBoarder(Canvas canvas)
        {
            // Not the original (modern option, owner 2026-11-13): modern subtitles draw no border (and it starts from 0 when turned off).
            if (Render.HideBorder) { Render.CutSceneBoarderOffset = 0f; return; }
            float target = canvas.SizeY / 8; // int division in the original (SizeY is int)
            if (bCutSceneMode || curIconMessage.valid)
            {
                if (Render.CutSceneBoarderOffset < target)
                    Render.CutSceneBoarderOffset += (target - Render.CutSceneBoarderOffset) / 5f;
            }
            else if (Render.CutSceneBoarderOffset > 0f)
                Render.CutSceneBoarderOffset -= Render.CutSceneBoarderOffset / 5f;
            float off = Render.CutSceneBoarderOffset;
            canvas.SetPos(0f, 0f);
            canvas.DrawTile("HPBase.Icons.leftPanel", canvas.SizeX, off, 0f, 0f, 1f, 1f);
            canvas.SetPos(0f, canvas.SizeY - off);
            canvas.DrawTile("HPBase.Icons.leftPanel", canvas.SizeX, off, 0f, 0f, 1f, 1f);
        }

        /// <summary>HPBase.baseHud.DrawIconMessageBox: empty.</summary>
        public virtual void DrawIconMessageBox(Canvas Canvas) { }

        /// <summary>
        /// HPBase.baseHud.DrawIconMessages: the subtitle in the bottom border: icon at the left, text (light blue
        /// 127/127/255) centred when it fits; the tiny font when the wrapped lines would not fit in SizeY/8.
        /// </summary>
        public virtual void DrawIconMessages(Canvas canvas)
        {
            if (!curIconMessage.valid) return;
            if (!string.IsNullOrEmpty(curIconMessage.Message)) DrawIconMessageBox(canvas);
            if (!bDrawDialogText) return;
            var fonts = HudFonts.For(canvas.Backend?.Language);
            var saveFont = canvas.Font;
            canvas.Font = fonts.LocalIconMessageFont;
            int xpos = 0;
            float off = Render.CutSceneBoarderOffset;
            if (!curIconMessage.Icon.IsNone)
            {
                canvas.Style = 2;
                canvas.SetPos(xpos, canvas.SizeY - off + 5f);
                canvas.DrawIcon(curIconMessage.Icon, 1.0f);
                xpos += canvas.USize(curIconMessage.Icon) + 10;
            }
            if (!string.IsNullOrEmpty(curIconMessage.Message))
            {
                canvas.Style = 2;
                canvas.DrawColor.R = 127; canvas.DrawColor.G = 127; canvas.DrawColor.B = 255;
                float w = 0f, h = 0f;
                canvas.TextSize(curIconMessage.Message, ref w, ref h);
                if (w < canvas.SizeX - 16 - xpos) xpos = (int)((canvas.SizeX - w - xpos) / 2f);
                int lines = (int)((w + 90f) / canvas.SizeX) + 1;
                int AvailLines = h > 0f ? (int)((canvas.SizeY / 8) / h) : 0;
                if (lines > AvailLines) canvas.Font = fonts.LocalTinyFont;
                canvas.SetPos(xpos, (canvas.SizeY - off) + 1f);
                canvas.DrawText(curIconMessage.Message, false);
                canvas.DrawColor.R = 255; canvas.DrawColor.G = 255; canvas.DrawColor.B = 255;
            }
            canvas.Font = saveFont;
        }

        /// <summary>HPBase.baseHud.DrawDebug: debug values (not drawn by HPHud.PostRender; kept for completeness).</summary>
        public virtual void DrawDebug(Canvas Canvas)
        {
            void L(int y, string s) { Canvas.SetPos(8f, Canvas.SizeY - y); Canvas.DrawText(s, false); }
            L(240, "Text " + DebugString); L(224, "ValA " + DebugValA); L(208, "ValX " + DebugValX);
            L(192, "ValY " + DebugValY); L(176, "ValZ " + DebugValZ);
            L(144, "Text " + DebugString2); L(128, "ValA " + DebugValA2); L(112, "ValX " + DebugValX2);
            L(96, "ValY " + DebugValY2); L(80, "ValZ " + DebugValZ2);
        }

        /// <summary>
        /// HPBase.baseHud.DrawPopup: lets the popup draw. Not the original: the "popup deleted → curPopup = None" write
        /// is left to the simulation (DestroyPopup / popstate), drawing only skips a deleted popup.
        /// </summary>
        public virtual void DrawPopup(Canvas Canvas)
        {
            if (curPopup == null || curPopup.bDeleteMe) return;
            curPopup.Draw(Canvas);
        }
    }

    /// <summary>Core.Object float helpers the HUD scripts use.</summary>
    public static class UScriptMath
    {
        /// <summary>Core.Object.FClamp.</summary>
        public static float FClamp(float v, float a, float b) => v < a ? a : (v < b ? v : b);
    }

    /// <summary>
    /// The console's language fonts (HPMenu.HPConsole.SetupLanguage → baseConsole.Local*Font): INT/ENG/POL use the
    /// larger ink fonts, other western languages one size smaller, Asian languages the Batang/system fonts. The
    /// console is presentation, so this lives with the HUD drawing code.
    /// </summary>
    public readonly struct HudFonts
    {
        public readonly ObjRef LocalBigFont, LocalMedFont, LocalSmallFont, LocalTinyFont, LocalIconMessageFont;
        public readonly bool bUseAsianFont, bUseThaiFont;

        HudFonts(string big, string med, string small, string tiny, string icon, bool asian)
        {
            LocalBigFont = big; LocalMedFont = med; LocalSmallFont = small; LocalTinyFont = tiny; LocalIconMessageFont = icon;
            bUseAsianFont = asian; bUseThaiFont = false;
        }

        /// <summary>HPMenu.HPConsole.SetupLanguage for a language code (bUseSystemFonts = false).</summary>
        public static HudFonts For(string language)
        {
            switch ((language ?? "INT").ToUpperInvariant())
            {
                case "KOR": case "JAP": case "SIM": case "CHI": case "THA": case "TRA":
                    return new HudFonts("HPBase.AsianFontBig", "HPBase.AsianFontMed", "HPBase.AsianFontSmall", "HPBase.AsianFontSmall", "HPBase.AsianFontBig", true);
                case "POL": case "ENG": case "INT":
                    return new HudFonts("HPBase.HugeInkFont", "HPBase.BigInkFont", "HPBase.MedInkFont", "HPBase.SmallInkFont", "HPBase.MedInkFont", false);
                default:
                    return new HudFonts("HPBase.BigInkFont", "HPBase.MedInkFont", "HPBase.SmallInkFont", "HPBase.TinyInkFont", "HPBase.SmallInkFont", false);
            }
        }
    }
}
