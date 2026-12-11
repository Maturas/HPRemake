using System.Collections.Generic;
using System.Text;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HPRemake.Simulation;
using Canvas = HP.Game.HP1.Engine.Canvas;
using UColor = HP.Game.HP1.Core.Object.Color;

namespace HPRemake.Game
{
    /// <summary>
    /// HP3's in-game HUD (H3.3 part 6): the drawing of kwGame.KWHud.PostRender's item loop — every HUD item of player
    /// <c>slot</c>'s controller in HudItems order, skipped while bHideHUD or (bHideDuringCutscene) a cut scene is in
    /// progress — hand-ported onto the UE1 Canvas port the HP1/HP2 HUDs use, reading the simulation's HUD item actors only
    /// (HP.Game.HP3 Ported/kwGame/Hud.cs: fade states, counts, the health portraits' slots and glow):
    /// • KWHudItemFade.RenderHud: nothing in Idle; else DrawColor = the fade value (127..255 grey) and DrawHudItem —
    ///   kwGame.KWHudItem.DrawHudItem (the icon at TextureLeft/TextureTop with KWHud.RenderToScale) and DrawCount (the count
    ///   centred on nCountMiddleX/Y, HPHud.GetHudTextFont/GetHudTextColor, Canvas.DrawShadowText).
    /// • HGame.HudItemHealth.DrawHudItem: the glow (DoGlow.RenderGlow), each hero portrait at its slot and RenderHealth's
    ///   empty-bar overlay from the right (source U 13 + 102·health).
    /// • kwGame.KWHudItemHealthBoss.RenderHud: the boss portrait and the empty bar over the lost part (right to left).
    /// Icon textures are the paths the item classes load (DynamicLoadObject in their PreBeginPlay).
    /// **Not the original (labelled):** the canvas is 600 high (HP3's base 800×600, KWHud.fBaseResY) and the view's aspect
    /// wide; items left of the centre keep their 800×600 place from the left edge, the others from the right edge (the
    /// original stretches the 800×600 layout over the whole screen). DrawShadowText's shadow is drawn 2 px down-right in
    /// the same colour (**uncertain**: the UE2 native's offset). The cut-scene text (KWCutTextController: borders,
    /// subtitle, comment) is drawn here after the items (KWHud.PostRender's order), so captures show it; the version item (HudItems[17], a debug command) and the hippogriff score panel
    /// (HudItemHippoScore, the free-flight menu's tally) are not drawn. The bean bonus timer (HudItemTimer) is drawn since
    /// H3.12, the flight's ring counter (HudItemHippoRing) and the 3-2-1 countdown (HudItemCountdown) since H3.14.
    /// </summary>
    public static class Hp3HudRenderer
    {
        public const int CanvasHeight = 600;
        const float BaseX = 800f, BaseY = 600f;

        static readonly Dictionary<int, (Canvas canvas, HudBackend backend)> _canvases = new Dictionary<int, (Canvas, HudBackend)>();
        static readonly Dictionary<int, string> _last = new Dictionary<int, string>();
        static readonly ObjRef MedFont = new ObjRef("HGame.HPMedInkFont"), BigFont = new ObjRef("HGame.HPBigInkFont");
        static readonly ObjRef HeroEmpty = new ObjRef("HP3_Menu.A_HUD.A_Health_HeroEmpty"), BossEmpty = new ObjRef("HP3_Menu.A_HUD.A_Health_BossEmpty");
        static readonly ObjRef[] HeroIcons = { new ObjRef("HP3_Menu.A_HUD.A_Health_HP"), new ObjRef("HP3_Menu.A_HUD.A_Health_HG"), new ObjRef("HP3_Menu.A_HUD.A_Health_RW") };
        static readonly ObjRef[] Glows =
        {
            new ObjRef("HP3_Menu.A_HUD.A_Health_1Glow"), new ObjRef("HP3_Menu.A_HUD.A_Health_2Glow"), new ObjRef("HP3_Menu.A_HUD.A_Health_3Glow"),
            new ObjRef("HP3_Menu.A_HUD.A_Health_4Glow"), new ObjRef("HP3_Menu.A_HUD.A_Health_5Glow"),
        };

        /// <summary>What the last frame of a slot drew ("beans 4 | health …"), tests and the status log.</summary>
        public static string LastItems(int slot) => _last.TryGetValue(slot, out var s) ? s : null;

        /// <summary>The icon a counter item loads in its PreBeginPlay (null: not a counter this renderer draws).</summary>
        static ObjRef? IconOf(KWHudItem it)
        {
            switch (it)
            {
                case HudItemBeans _: return new ObjRef("HP3_Menu.A_HUD.A_Beans_HUD");
                case HudItemStars _: return new ObjRef("HP3_Menu.A_HUD.A_Star_HUD");
                case HudItemWizCards _: return new ObjRef("HP3_Menu.A_HUD.A_Wizard_HUD");
                case HudItemCakes _: return new ObjRef("HP3_Menu.A_HUD.A_Cakes_HUD");
                case HudItemPasties _: return new ObjRef("HP3_Menu.A_HUD.A_Pasties_HUD");
                case HudItemSecrets _: return new ObjRef("HP3_Menu.A_HUD.A_Secrets_HUD");
                case HudItemHealthMBOM _: return new ObjRef("HP3_Menu.A_HUD.A_Health_MBOM");
                case HudItemHealthSpider _: return new ObjRef("HP3_Menu.A_HUD.A_Health_Spider");
                case HudItemHealthPixie _: return new ObjRef("HP3_Menu.A_HUD.A_Health_Pixie");
                case HudItemHealthDementor _: return new ObjRef("HP3_Menu.A_HUD.A_Health_Dementor");
                case HudItemHealthPeeves _: return new ObjRef("HP3_Menu.A_HUD.A_Health_Peeves");
            }
            return null;
        }

        /// <summary>One HUD frame of player <paramref name="slot"/>, or null without a HUD.</summary>
        /// <param name="cutText">Draw KWCutTextController (borders, subtitle, comment). False with the modern subtitles
        /// option (GameUi draws the line instead).</param>
        /// <param name="subtitles">The subtitle text is drawn (settings: Subtitles).</param>
        public static CanvasFrame Render(Hp3Simulation sim, int slot, int sizeX, ICanvasContent content, bool cutText = true, bool subtitles = true)
        {
            if (!(sim?.Host.ControllerOf(slot) is KWHeroController pc) || !(pc.myHUD is KWHud hud) || hud.bDeleteMe) { _last.Remove(slot); return null; }
            if (!_canvases.TryGetValue(slot, out var cb))
            {
                var backend = new HudBackend { Game = null };
                cb = (new Canvas(backend, sizeX, CanvasHeight), backend);
                _canvases[slot] = cb;
            }
            cb.backend.Content = content;
            cb.backend.Frame.Clear();
            cb.backend.Frame.SizeX = sizeX;
            cb.backend.Frame.SizeY = CanvasHeight;
            cb.canvas.SetFrameSize(sizeX, CanvasHeight);
            cb.canvas.Reset();
            var c = cb.canvas;
            c.Style = 1;
            var drawn = new StringBuilder();
            if (!hud.bHideHUD)
            {
                bool cut = hud.CutTextController != null && hud.CutTextController.bCutSceneInProgress;
                for (int i = 0; i < hud.HudItems.Count; i++)
                {
                    var it = hud.HudItems[i];
                    if (it == null || it.bDeleteMe || (cut && it.bHideDuringCutscene) || !it.IsDrawn) continue;
                    if (it is HudItemVersion) continue;
                    int f = it.DrawFade;
                    c.DrawColor = new UColor { R = (byte)f, G = (byte)f, B = (byte)f, A = (byte)f };
                    if (it is HudItemHealth h) { DrawHealth(c, h); drawn.Append($"health {Portraits(h)} | "); }
                    else if (it is HudItemTimer tm) { if (DrawTimer(c, tm)) drawn.Append($"timer {tm.Current:0.0}/{tm.Length:0} | "); }
                    else if (it is HudItemHippoRing hr) { if (DrawHippoRing(c, hr)) drawn.Append($"hipporing {hr.GameManager.GetGameScore()}/{hr.GameManager.GetGamePar()} | "); }
                    else if (it is HudItemCountdown cd) { DrawCountdown(c, cd); drawn.Append($"countdown {cd.CurImage} | "); }
                    else if (it is KWHudItemHealthBoss b && IconOf(b) is ObjRef bi) { DrawBoss(c, b, bi); drawn.Append($"boss {b.GetType().Name} {1f - b.Damage:0.00} | "); }
                    else if (IconOf(it) is ObjRef icon) { DrawCounter(c, it, icon); drawn.Append($"{Short(it)} {it.CountText} | "); }
                }
            }
            // KWHud.PostRender: overlay pages (not ported), then CutTextController.RenderHud unless bHideHUD.
            if (!hud.bHideHUD && cutText && hud.CutTextController != null && !hud.CutTextController.bDeleteMe)
                DrawCutText(c, hud.CutTextController, subtitles);
            // H3.25: the final credits page (HGame.HPPageCredits) over everything, player 1's (ClientOpenMenu).
            if (Credits != null && slot == 0 && sim.FinalCreditsOpen) { DrawCredits(c, Credits); drawn.Append("credits | "); }
            _last[slot] = drawn.Length > 0 ? drawn.ToString(0, drawn.Length - 3) : null;
            return cb.backend.Frame;
        }

        static readonly ObjRef CutBorder = new ObjRef("KWMenu.HUD.CutBorder");

        /// <summary>H3.25: the final credits roll GameUi drives (null: none).</summary>
        public static HP.Game.HP3.HGame.CreditsRoll Credits;
        static readonly ObjRef[] CreditFonts =
        {
            new ObjRef("HGame.HPHugeInkFont"), new ObjRef("HGame.HPBigInkFont"), new ObjRef("HGame.HPMedInkFont"),
            new ObjRef("HGame.HPSmallInkFont"), new ObjRef("HGame.HPTinyInkFont"),
        };

        /// <summary>
        /// HGame.HPPageCredits.Credits_OnDraw (H3.25): DrawColor black, DrawTile(BGTexture = KWMenu.HUD.CutBorder, SizeX,
        /// SizeY, 1, 1, 1, 1) over the whole canvas; then each valid line in its colour (FontColor[0..2], all white) and font
        /// (GetFont: SizeX ≤ 512 → Med/Small/Tiny, ≤ 640 → Big/Med/Small, else Huge/Big/Med for sizes 0/1/2), centred on
        /// 0.5 · SizeX and on LS.Y · SizeY.
        /// </summary>
        static void DrawCredits(Canvas c, HP.Game.HP3.HGame.CreditsRoll roll)
        {
            var fontSave = c.Font; var colorSave = c.DrawColor; byte styleSave = c.Style;
            c.Style = 1;   // STY_Normal (the GUI canvas's; a masked style would drop the border texture's black texels)
            c.DrawColor = new UColor { R = 0, G = 0, B = 0, A = 255 };
            c.SetPos(0f, 0f);
            c.DrawTile(CutBorder, c.SizeX, c.SizeY, 1f, 1f, 1f, 1f);
            float center = 0.5f * c.SizeX;
            int baseFont = c.SizeX <= 512 ? 2 : c.SizeX <= 640 ? 1 : 0;
            for (int i = 0; i < roll.LS.Length; i++)
            {
                var l = roll.LS[i];
                if (!l.Valid || string.IsNullOrEmpty(l.Text)) continue;
                c.DrawColor = new UColor { R = 255, G = 255, B = 255, A = 255 };
                c.Font = CreditFonts[baseFont + l.FontSize];
                float xl = 0f, yl = 0f;
                c.TextSize(l.Text, ref xl, ref yl);
                c.SetPos(center - xl / 2f, l.Y * c.SizeY - yl / 2f);
                c.DrawText(l.Text);
            }
            c.Font = fontSave; c.DrawColor = colorSave; c.Style = styleSave;
        }

        /// <summary>
        /// kwGame.KWCutTextController.RenderHud's drawing (the slide itself runs in the simulation, KWHud.Tick):
        /// DrawBorder — black tiles of KWMenu.HUD.CutBorder (U/V 1,1,1,1) over the top Border[0].fHeight and the bottom
        /// Border[1].fHeight of the canvas — then DrawText: the subtitle through Engine.Canvas.DrawWrappedText in the
        /// bottom border (fonts Tiny/Small/Med, colorCutText) and the comment line at y 5. bShowFF (debug fast-forward
        /// icons) is not drawn.
        /// </summary>
        static void DrawCutText(Canvas c, KWCutTextController t, bool subtitles)
        {
            if (!t.RendersAnything) return;
            c.Style = 1;
            c.DrawColor = new UColor { R = 0, G = 0, B = 0, A = 255 };
            float h0 = t.Border[0].fHeight * c.SizeY, h1 = t.Border[1].fHeight * c.SizeY;
            if (t.DrawsTopBorder) { c.SetPos(0f, 0f); BorderTile(c, c.SizeX, h0); }
            if (t.DrawsBottomBorder) { c.SetPos(0f, c.SizeY - h1); BorderTile(c, c.SizeX, h1); }
            int maxH = (int)(KWCutTextController.MaxBorderHeight * c.SizeY);
            var col = new UColor { R = t.colorCutText.R, G = t.colorCutText.G, B = t.colorCutText.B, A = t.colorCutText.A };
            if (subtitles) DrawWrappedText(c, t.strText, 0, (int)(c.SizeY - h1 + 1), maxH, col, t.fontTiny, t.fontSmall, t.fontMed);
            if (!string.IsNullOrEmpty(t.strCutCommentText))
                DrawWrappedText(c, t.strCutCommentText, 0, 5, maxH, col, t.fontTiny, t.fontSmall, t.fontMed);
        }

        /// <summary>DrawTile(textureBorder, XL, YL, 1, 1, 1, 1) — one texel of the border texture stretched (drawn black).</summary>
        static void BorderTile(Canvas c, float xl, float yl)
        {
            if (yl <= 0f) return;
            c.DrawTile(CutBorder, xl, yl, 1f, 1f, 1f, 1f);
        }

        /// <summary>
        /// Engine.Canvas.DrawWrappedText (HP3 Engine.u script; the INT path — the THA/JAP '_' line breaks are not
        /// ported): font = fontText or fontMed; while the text needs more lines ((W + 90) / SizeX + 1) than fit in
        /// nHeight, the next smaller font (Med → Small → Tiny); Style 2, DrawColor = colorText; the text wrapped to
        /// SizeX − 16 (WrapStringToArray, "|" breaks), the block centred vertically in nHeight from nYPos and each line
        /// centred horizontally. (nXPos is not used by this path, as in the original.)
        /// </summary>
        static void DrawWrappedText(Canvas c, string strText, int nXPos, int nYPos, int nHeight, UColor colorText, ObjRef fontTiny, ObjRef fontSmall, ObjRef fontMed, ObjRef fontText = default)
        {
            if (string.IsNullOrEmpty(strText)) return;
            var fontSave = c.Font; var colorSave = c.DrawColor; byte styleSave = c.Style;
            c.Font = fontText.IsNone ? fontMed : fontText;
            c.Style = 2;
            c.DrawColor = colorText;
            float w = 0, h = 0;
            bool TooBig()
            {
                c.TextSize(strText, ref w, ref h);
                int nLines = (int)((w + 90f) / c.SizeX + 1f);
                int nAvail = h > 0f ? (int)(nHeight / h) : 0;
                return nLines > nAvail;
            }
            if (TooBig())
            {
                c.Font = fontMed;
                if (TooBig())
                {
                    c.Font = fontSmall;
                    if (TooBig()) { c.Font = fontTiny; TooBig(); }
                }
            }
            var lines = WrapStringToArray(c, strText, c.SizeX - 16, '|');
            float total = 0f;
            foreach (var l in lines) { c.TextSize(l, ref w, ref h); total += h; }
            float y = nYPos + (nHeight - total) / 2f;
            foreach (var l in lines)
            {
                c.TextSize(l, ref w, ref h);
                c.SetPos((c.SizeX - w) / 2f, y);
                c.DrawText(l, false);
                y += h;
            }
            c.Font = fontSave; c.DrawColor = colorSave; c.Style = styleSave;
        }

        /// <summary>
        /// UCanvas::WrapStringToArray (HP3 Engine.dll!0x103f9020): lines of at most dx wide in the current font; a break
        /// is taken at the last word end that fits (before the first word end any character position), spaces after a
        /// break skipped, the EOL character ends a line (empty lines kept). **Not the original (approx.):** glyph width
        /// from the font's cells without the native's font remap table; colour escape codes (0x1b) are not handled.
        /// </summary>
        static List<string> WrapStringToArray(Canvas c, string text, float dx, char eol)
        {
            var o = new List<string>();
            int p = 0;
            while (p < text.Length)
            {
                while (p < text.Length && text[p] == eol) { o.Add(""); p++; }
                if (p >= text.Length) break;
                float lw = 0f;
                int i = p, brk = 0;
                bool wordEndSeen = false;
                while (i < text.Length && text[i] != eol)
                {
                    lw += GlyphW(c, text[i]);
                    if (lw > dx) break;
                    i++;
                    bool wordEnd = i >= text.Length || text[i] == ' ' || text[i] == eol;
                    if (wordEnd || !wordEndSeen) { brk = i - p; if (wordEnd) wordEndSeen = true; }
                }
                if (brk == 0) brk = 1;
                o.Add(text.Substring(p, brk));
                p += brk;
                while (p < text.Length && text[p] == ' ') p++;
                if (p < text.Length && text[p] == eol) p++;
            }
            return o;
        }

        static float GlyphW(Canvas c, char ch)
        {
            if (c.Backend == null) return 0f;
            if (c.Backend.GetGlyphSize(c.Font, ch, out int w, out _)) return w;
            if (ch > 0x60 && ch < 0x7b && c.Backend.GetGlyphSize(c.Font, (char)(ch - 0x20), out w, out _)) return w;
            return 0f;
        }

        static string Short(KWHudItem it) => it.GetType().Name.Replace("HudItem", "").ToLowerInvariant();

        static string Portraits(HudItemHealth h)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 3; i++) if (h.Icon[i].Pawn != null) sb.Append($"{h.Icon[i].Pawn.Label}@{h.Icon[i].SlotID}:{h.Icon[i].Pawn.GetHealth():0.00} ");
            return sb.ToString().TrimEnd();
        }

        /// <summary>The canvas scale (KWHud.fScaleX/fScaleY on the 600-high canvas).</summary>
        static float S(Canvas c) => c.SizeY / BaseY;

        /// <summary>An 800×600 x fraction placed on the canvas (see the class remarks: left half from the left edge).</summary>
        static float X(Canvas c, float frac) => frac < 0.5f ? frac * BaseX * S(c) : c.SizeX - (1f - frac) * BaseX * S(c);

        /// <summary>KWHudItem.DrawHudItem + DrawCount.</summary>
        static void DrawCounter(Canvas c, KWHudItem it, ObjRef icon)
        {
            float s = S(c);
            float x = X(c, it.TextureLeft), y = it.TextureTop * c.SizeY;
            c.SetPos(x, y);
            int u = c.USize(icon), v = c.VSize(icon);
            if (u > 0) c.DrawTile(icon, u * s, v * s, 0, 0, u, v);
            if (!it.bDisplayCount) return;
            string text = it.CountText;
            c.Font = c.SizeX > 1024 ? BigFont : MedFont; // HPHud.GetHudTextFont (800: Med; 1024/1280: Big)
            float xl = 0, yl = 0;
            c.TextSize(text, ref xl, ref yl);
            float tx = x + it.nCountMiddleX * s - xl / 2f, ty = y + it.nCountMiddleY * s - yl / 2f;
            if (tx + xl > c.SizeX) tx = c.SizeX - xl - 2;
            if (ty + yl > c.SizeY) ty = c.SizeY - yl - 2;
            var save = c.DrawColor;
            // HPHud.GetHudTextColor: (102, 51, 0) for text and shadow alike.
            c.DrawColor = new UColor { R = 102, G = 51, B = 0, A = 255 };
            c.SetPos(tx + 2, ty + 2);
            c.DrawText(text);
            c.SetPos(tx, ty);
            c.DrawText(text);
            c.DrawColor = save;
        }

        static readonly ObjRef HoopIcon = new ObjRef("HP3_Menu.A_HUD.Hoop_HUD");

        /// <summary>
        /// hp3content4: HGame.HudItemHippoRing.RenderHud — KWHudItemFade's icon (HP3_Menu.A_HUD.Hoop_HUD at TextureLeft/Top)
        /// and the game manager's ring score centred at (nCountMiddleX, nCountMiddleY) and the par (pass score) 28 above it,
        /// HPHud.GetHudTextFont/GetHudTextColor with the shadow. Nothing without a game manager (the original reads None).
        /// </summary>
        static bool DrawHippoRing(Canvas c, HudItemHippoRing hr)
        {
            if (hr.GameManager == null) return false;
            float s = S(c);
            float x = X(c, hr.TextureLeft), y = hr.TextureTop * c.SizeY;
            c.SetPos(x, y);
            int u = c.USize(HoopIcon), v = c.VSize(HoopIcon);
            if (u > 0) c.DrawTile(HoopIcon, u * s, v * s, 0, 0, u, v);
            c.Font = c.SizeX > 1024 ? BigFont : MedFont;
            var save = c.DrawColor;
            c.DrawColor = new UColor { R = 102, G = 51, B = 0, A = 255 };
            void Centred(string text, float cy)
            {
                float xl = 0, yl = 0;
                c.TextSize(text, ref xl, ref yl);
                float tx = x + hr.nCountMiddleX * s - xl / 2f, ty = cy * s - yl / 2f;
                c.SetPos(tx + 2, ty + 2); c.DrawText(text);
                c.SetPos(tx, ty); c.DrawText(text);
            }
            Centred(hr.GameManager.GetGameScore().ToString(), hr.nCountMiddleY);
            Centred(hr.GameManager.GetGamePar().ToString(), hr.nCountMiddleY - 28);
            c.DrawColor = save;
            return true;
        }

        static readonly ObjRef[,] CountIcons =
        {
            { new ObjRef("HP3_Menu.A_Misc.3_Off"), new ObjRef("HP3_Menu.A_Misc.3_On") },
            { new ObjRef("HP3_Menu.A_Misc.2_Off"), new ObjRef("HP3_Menu.A_Misc.2_On") },
            { new ObjRef("HP3_Menu.A_Misc.1_Off"), new ObjRef("HP3_Menu.A_Misc.1_On") },
        };

        /// <summary>
        /// hp3content4: HGame.HudItemCountdown.RenderHud/Render — the three icons (3, 2, 1; off or lit by Icon[i].CurFrame)
        /// at 0.17/0.42/0.67 of the width, 0.3933 of the height, 0.16 × 0.21333 of the screen (source 128×128). The glow
        /// (DoGlow.Render) is not drawn. **Not the original (labelled):** placed on the 600-high canvas as the class remarks.
        /// </summary>
        static void DrawCountdown(Canvas c, HudItemCountdown cd)
        {
            float[] L = { 0.17f, 0.42f, 0.67f };
            float W = BaseX * S(c);
            float x0 = (c.SizeX - W) / 2f;
            for (int i = 0; i < 3; i++)
            {
                c.SetPos(x0 + L[i] * W, 0.39333335f * c.SizeY);
                c.DrawTile(CountIcons[i, cd.Icon[i].CurFrame == 1 ? 1 : 0], 0.16f * W, 0.21333f * c.SizeY, 0, 0, 128, 128);
            }
        }

        static readonly ObjRef TimerIcon = new ObjRef("HP3_Menu.A_Misc.Timer"), TimerEmpty = new ObjRef("HP3_Menu.A_Misc.Timer_Empty");

        /// <summary>
        /// H3.12: HGame.HudItemTimer.RenderHud → kwGame.KWHudItemTimer.RenderHud (the bean bonus round's timer): nothing
        /// while the blinking icon is off (HudTimerActive swaps textureIcon/textureEmpty to None in the last 10 s on the
        /// crb/dlb/glb/bb levels; the sim's bTimerIconShown); else the clock icon (HP3_Menu.A_Misc.Timer, source 100×100)
        /// at dstLeft/dstTop, DST_W × DST_H, and the empty bar (Timer_Empty) over the elapsed part — StartEmpty false and
        /// LeftToRight (the defaults): from DST_BAR_L, DST_BAR_W·(1 − Current/Length) wide, source U SRC_BAR_L, width
        /// SRC_BAR_W·(1 − Percent), at dstTop. In the fade colour (GetDrawColor). Placement as the other items (see the
        /// class remarks: right of the centre from the right edge, sizes on the 800×600 base).
        /// </summary>
        static bool DrawTimer(Canvas c, HudItemTimer t)
        {
            if (!t.bTimerIconShown || t.Length <= 0f) return false;
            float s = S(c), W = BaseX * s, H = c.SizeY;
            float y = t.dstTop * H;
            c.SetPos(X(c, t.dstLeft), y);
            c.DrawTile(TimerIcon, t.DST_W * W, t.DST_H * H, 0, 0, 100, 100);
            float percent = t.Current / t.Length;
            if (percent < 0f) percent = 0f; else if (percent > 1f) percent = 1f;
            float barL = X(c, t.DST_BAR_L), barW = t.DST_BAR_W * W, barH = t.DST_BAR_H * H;
            if (t.StartEmpty)
            {
                if (t.LeftToRight)
                {
                    c.SetPos(barL + barW * (1f - percent), t.DST_BAR_T * H);
                    c.DrawTile(TimerEmpty, barW * percent, barH, t.SRC_BAR_L + t.SRC_BAR_W * (1f - percent), 0, t.SRC_BAR_W * percent, t.SRC_BAR_H);
                }
                else
                {
                    c.SetPos(barL, t.DST_BAR_T * H);
                    c.DrawTile(TimerEmpty, barW * percent, barH, t.SRC_BAR_L, 0, t.SRC_BAR_W * percent, t.SRC_BAR_H);
                }
            }
            else if (t.LeftToRight)
            {
                c.SetPos(barL, y);
                c.DrawTile(TimerEmpty, barW * (1f - percent), barH, t.SRC_BAR_L, 0, t.SRC_BAR_W * (1f - percent), t.SRC_BAR_H);
            }
            else
            {
                c.SetPos(barL + barW * percent, y);
                c.DrawTile(TimerEmpty, barW - barW * percent, barH, t.SRC_BAR_L + t.SRC_BAR_W * percent, 0, t.SRC_BAR_W - t.SRC_BAR_W * percent, t.SRC_BAR_H);
            }
            return true;
        }

        /// <summary>HudItemHealth.DrawHudItem / RenderGlow / RenderHealth (slots are in 800×600 pixels).</summary>
        static void DrawHealth(Canvas c, HudItemHealth h)
        {
            float s = S(c);
            int g = h.GlowShown;
            if (g >= 0)
            {
                c.SetPos(h.GLOW_L * s, h.GLOW_T * s);
                c.DrawTile(Glows[g], h.GLOW_W * s, h.GLOW_H * s, 0, 0, 128, 128);
            }
            for (int i = 0; i < 3; i++)
            {
                if (h.Icon[i].Pawn == null) continue;
                var sl = h.Icon[i].slot;
                if (sl.W <= 0f) continue; // not laid out yet
                c.SetPos(sl.L * s, sl.t * s);
                c.DrawTile(HeroIcons[i], sl.W * s, sl.H * s, 0, 0, 128, 128);
                float health = h.Icon[i].Pawn.GetHealth();
                float dl = (sl.L + sl.BarL) * s, dw = sl.BarW * s;
                c.SetPos(dl + dw * health, sl.t * s);
                c.DrawTile(HeroEmpty, dw - dw * health, sl.H * s, 13f + 102 * health, 0, 102f - 102 * health, 128);
            }
        }

        /// <summary>KWHudItemHealthBoss.RenderHud (bRightToLeft: HudItemHealthBoss).</summary>
        static void DrawBoss(Canvas c, KWHudItemHealthBoss b, ObjRef icon)
        {
            float s = S(c), W = BaseX * s, H = c.SizeY;
            float dmg = b.Damage < 0f ? 0f : b.Damage > 1f ? 1f : b.Damage;
            c.SetPos(X(c, b.fDstL), b.fDstT * H);
            c.DrawTile(icon, b.fDstW * W, b.fDstH * H, 0, 0, b.fSrcW, b.fSrcH);
            float barL = X(c, b.fDstBarL), barW = b.fDstBarW * W;
            float sourceL = b.fSrcBarL, sourceW = b.fSrcBarW;
            if (b is HudItemHealthMBOM)
            {
                // The first eight columns of the original crop are the frame, outside the filled bar.
                // Start depletion at the first fill pixel so small positive health is still visible.
                const float fillInset = 8f;
                float inset = barW * fillInset / sourceW;
                barL += inset;
                barW -= inset;
                sourceL += fillInset;
                sourceW -= fillInset;
            }
            if (dmg <= 0f) return;
            if (b.bRightToLeft)
            {
                c.SetPos(barL + barW - barW * dmg, b.fDstBarT * H);
                c.DrawTile(BossEmpty, barW * dmg, b.fDstBarH * H, sourceL + sourceW - sourceW * dmg, 0, sourceW * dmg, b.fSrcBarH);
            }
            else
            {
                c.SetPos(barL, b.fDstBarT * H);
                c.DrawTile(BossEmpty, barW * dmg, b.fDstBarH * H, sourceL, 0, sourceW * dmg, b.fSrcBarH);
            }
        }
    }
}
