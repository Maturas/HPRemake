using System.Collections.Generic;
using HP.Game.HP2.hgame;
using HP.Sim;
using HPRemake.Content;
using HPRemake.Simulation;
using Canvas = HP.Game.HP1.Engine.Canvas;
using UColor = HP.Game.HP1.Core.Object.Color;

namespace HPRemake.Game
{
    /// <summary>
    /// HP2's in-game HUD (owner feedback L28, 2026-11-14: "In-game UI (HUD) not ported at all"): the drawing of
    /// hgame.HPHud.PostRender for the status icons and the challenge score, hand-ported onto the UE1 Canvas port (as HP1's
    /// HUD and HP2's menu pages) and reading the simulation's state only:
    /// • harry.managerStatus.RenderHudItemManager → every StatusGroup in list order (hgame.StatusGroup.RenderHudItemManager:
    ///   nothing in menu mode, nothing in a full cut scene unless bCurrRenderInCutScene, the group's fade colour
    ///   (GetDrawColor ← GetFadeValue of its state), its items left to right / top to bottom from the group's place
    ///   (GetGroupCurrXY: the final place, or the fly-in/out place in EffectIn/EffectOut with ET_Fly), an item drawn when
    ///   its count is above 0 or bDisplayWhenCountZero; hgame.StatusItem.DrawItem (icon + DrawSpecifiedCount) and
    ///   hgame.StatusItemHealth.DrawItem (one 21-wide bar per 100 units: black, border, the orange fill tiled from the
    ///   bottom); groups placed by their GetGroupFinalXY_2 / GetGroupFlyOriginXY overrides (health 0,0; beans 4,70; wizard
    ///   cards 416,4; stars 490,4; house points at the right edge, vertical).
    /// • HPHud.managerChallenge (hgame.ChallengeScoreManager.DrawScore in ChallengeInProgress / Tally / PostTallyHold, the
    ///   points/beans/stars line in PostTallyHoldPoints).
    /// • HPHud.managerCutScene (hgame.CutSceneManager: cut-scene and pop-up borders, subtitles, cut comments, the skip
    ///   icons), managerSpellLesson (round text, house points), managerEnemyHealth, managerMagicStrength,
    ///   managerSpellSelector (agent hp2unity, 2026-11-14).
    /// Not ported here (labelled): HPHud.DrawPopup (curPopup: only hgame.baseWarning from WarnTrigger, drawn by its own
    /// Draw), the quidditch bar and score, the countdown timer, the vendor HUD and props' RenderHud. The canvas is HudPresenter's (480 high, the view's aspect wide),
    /// so GetScaleFactor (SizeX/640) is ≥ 1 on wide views as in the original at higher resolutions.
    /// </summary>
    public static class Hp2HudRenderer
    {
        static readonly Dictionary<int, (Canvas canvas, HudBackend backend)> _canvases = new Dictionary<int, (Canvas, HudBackend)>();
        /// <summary>baseConsole.LocalMedFont (hgame.BigInkFont, as Hp2MenuHost) up to 640 wide, LocalBigFont above (**uncertain**: HugeInkFont).</summary>
        static readonly ObjRef MedFont = new ObjRef("hgame.BigInkFont"), BigFont = new ObjRef("hgame.HugeInkFont");

        /// <summary>One HUD frame of player <paramref name="slot"/>'s Harry, or null without one.</summary>
        /// <param name="borders">Draw the cut-scene / pop-up borders (off with our modern subtitles, L4).</param>
        /// <param name="dialog">Draw the subtitle text in the border (off with subtitles off or modern subtitles).</param>
        public static CanvasFrame Render(Hp2Simulation sim, int slot, int sizeX, int sizeY, ICanvasContent content, bool borders = true, bool dialog = true, int viewSlot = -1)
        {
            if (!(sim?.Host.PawnOf(slot) is harry h) || h.bDeleteMe || !(h.myHUD is HPHud hud) || hud.bDeleteMe) return null;
            int canvasSlot = viewSlot >= 0 ? viewSlot : slot;
            if (!_canvases.TryGetValue(canvasSlot, out var cb))
            {
                var backend = new HudBackend { Game = sim.Game };
                cb = (new Canvas(backend, sizeX, sizeY), backend);
                _canvases[canvasSlot] = cb;
            }
            cb.backend.Content = content;
            cb.backend.Frame.Clear();
            cb.backend.Frame.SizeX = sizeX;
            cb.backend.Frame.SizeY = sizeY;
            cb.canvas.SetFrameSize(sizeX, sizeY);
            cb.canvas.Reset();
            var c = cb.canvas;
            c.Style = 1;
            c.DrawColor = White;
            // hgame.HPHud.PostRender (the in-game menu is our pause: no HUD frame is drawn under it, bInGameMenuUp false).
            var cm = hud.managerCutScene != null && !hud.managerCutScene.bDeleteMe ? hud.managerCutScene : null;
            bool full = hud.bCutSceneMode || (cm != null && cm.bBothBordersActive);
            bool half = hud.bCutPopupMode || (cm != null && cm.bPopupBorderActive);
            bool showDuelHealth = !full && h.PvpRival != null;
            bool menu = false;
            BordersDrawn[canvasSlot] = false;
            if (cm != null && (half || full)) RenderCutScene(c, h, cm, canvasSlot, borders, dialog);
            var lead = slot > 0 ? sim.Host.PawnOf(0) as harry : h;
            if (!full)
            {
                var enemyHealth = hud.managerEnemyHealth;
                // The Basilisk has one shared health bar for everyone in the encounter.
                if (slot > 0 && h.BossTarget is Basilisk basilisk && lead?.myHUD is HPHud leadHud
                    && leadHud.managerEnemyHealth?.Enemy == basilisk)
                    enemyHealth = leadHud.managerEnemyHealth;
                if (enemyHealth != null && !enemyHealth.bDeleteMe) RenderEnemyHealth(c, enemyHealth);
                if (hud.managerQuidditchBar != null && !hud.managerQuidditchBar.bDeleteMe) RenderQuidditchBar(c, hud.managerQuidditchBar);
                if (hud.managerMagicStrength != null && !hud.managerMagicStrength.bDeleteMe) RenderMagicStrength(c, hud.managerMagicStrength);
                if (hud.managerCountdownTimer != null && !hud.managerCountdownTimer.bDeleteMe) RenderCountdown(c, hud.managerCountdownTimer);
                if (hud.managerSpellSelector != null && !hud.managerSpellSelector.bDeleteMe) RenderSpellSelector(c, hud.managerSpellSelector);
            }
            if (hud.managerSpellLesson == null && hud.managerMagicStrength == null && !hud.bHideStatus && h.managerStatus != null)
            {
                // HP2's pickups credit player one. Guests read those same counters and keep their own health bar.
                var owner = lead ?? h;
                for (var sg = owner.managerStatus?.sgList; sg != null; sg = sg.sgNext)
                {
                    var group = owner != h && sg is StatusGroupHealth ? FindGroup(h, typeof(StatusGroupHealth)) : sg;
                    if (group != null && !(showDuelHealth && group is StatusGroupHealth)) RenderGroup(c, group, menu, full);
                }
            }
            // PvP needs the player's health even after the normal status group has faded out.
            if (showDuelHealth && FindItem(FindGroup(h, typeof(StatusGroupHealth)), typeof(StatusItemHealth)) is StatusItemHealth health)
                DrawHealth(c, health, Scale(c));
            // hgame.HPHud.PostRender: CurrVendorManager.RenderHud (owner feedback L49: the trade hung — the bar never showed).
            var vm = hud.CurrVendorManager;
            if (vm != null && !vm.bDeleteMe && vm.IsInState("VendorTransaction")) RenderVendorBar(c, h, vm, menu, full);
            if (hud.managerChallenge != null) RenderChallenge(c, hud.managerChallenge, menu, full);
            if (hud.managerQuidScore != null && !hud.managerQuidScore.bDeleteMe) RenderQuidScore(c, hud.managerQuidScore, menu, full);
            if (hud.managerSpellLesson != null && !hud.managerSpellLesson.bDeleteMe) RenderSpellLesson(c, hud.managerSpellLesson, menu, full);
            // Experimental PvP duel (H2.11, not the original): the rival's health bar, the waiting / result banners.
            if (!full) Hp2PvpHud.Render(c, sim, h);
            return cb.backend.Frame;
        }

        /// <summary>Whether the cut-scene / pop-up borders were drawn in the last frame of a slot (tests, Hp2HudOverlay).</summary>
        public static readonly Dictionary<int, bool> BordersDrawn = new Dictionary<int, bool>();

        // ---- CutSceneManager (hgame.CutSceneManager.RenderHudItemManager / DrawBorder / DrawText) ----

        static readonly ObjRef SmallFont = new ObjRef("hgame.MedInkFont"), TinyFont = new ObjRef("hgame.SmallInkFont");
        static readonly ObjRef[] FFIcons = { new ObjRef("HP2_Menu.Icons.ff1"), new ObjRef("HP2_Menu.Icons.ff2"), new ObjRef("HP2_Menu.Icons.ff3") };
        static readonly Dictionary<int, int> _ffFrame = new Dictionary<int, int>();

        /// <summary>
        /// hgame.CutSceneManager drawing in SlideIn / Hold / SlideOut: the borders (top one only while Harry is captured,
        /// bottom one always) at the current height, then — except in SlideOut — the subtitle centred in the bottom border
        /// and the cut comment at the top (HPHud.DrawCutStyleText in colorCutTextBlue), and the fast-forward icons while
        /// a skip runs. The slide itself advances in the simulation (CutSceneManagerSlide.cs: one step per tick) and is
        /// only read here; the height is scaled from its 480-line unit to this canvas (max = SizeY / 8).
        /// </summary>
        static void RenderCutScene(Canvas c, harry h, CutSceneManager cm, int slot, bool borders, bool dialog)
        {
            if (cm.IsInState("Idle")) return;
            float max = c.SizeY / 8f;
            float height = cm.BorderFraction * max;
            bool captured = h.Level?.PlayerHarryActor != null ? h.Level.PlayerHarryActor.bIsCaptured : h.bIsCaptured;
            if (borders && height > 0f)
            {
                // DrawBorder: textureBorder (hgame.Icons.leftPanel) stretched from its first texel (U/V 0, UL/VL 1).
                // Not the original (filtering): the tile samples the centre of that texel only — our bilinear canvas
                // sampler blended texel 0 with its neighbours into a grey gradient across the stretched 1×1 texel.
                if (captured) { c.SetPos(0, 0); c.DrawTile(cm.textureBorder, c.SizeX, height, 0.5f, 0.5f, 0.001f, 0.001f); }
                c.SetPos(0, c.SizeY - height);
                c.DrawTile(cm.textureBorder, c.SizeX, height, 0.5f, 0.5f, 0.001f, 0.001f);
                BordersDrawn[slot] = true;
            }
            if (cm.IsInState("SlideOut")) return;
            var blue = new UColor { R = cm.colorCutTextBlue.R, G = cm.colorCutTextBlue.G, B = cm.colorCutTextBlue.B, A = 255 };
            if (dialog)
            {
                DrawCutStyleText(c, cm.strText, 0, (int)(c.SizeY - height + 1), (int)max, blue);
                if (!string.IsNullOrEmpty(cm.strCutCommentText)) DrawCutStyleText(c, cm.strCutCommentText, 0, 5, (int)max, blue);
            }
            if (cm.bShowFF)
            {
                // The icon shown changes every 10 frames (curFFIcon / 10 % 3); its centring uses curFFIcon % 3 as the
                // original does. The frame counter is local (the original increments curFFIcon while drawing).
                _ffFrame.TryGetValue(slot, out int n);
                var pos = FFIcons[n % 3];
                c.SetPos(c.SizeX / 2 - c.USize(pos) / 2, c.SizeY / 2 - c.VSize(pos) / 2);
                c.DrawIcon(FFIcons[n / 10 % 3], 1f);
                _ffFrame[slot] = n + 1;
            }
            else _ffFrame.Remove(slot);
        }

        /// <summary>
        /// hgame.HPHud.DrawCutStyleText (non-Thai branch): LocalMedFont, falling back to smaller fonts while the text needs
        /// more lines ((width + 90) / SizeX + 1) than fit in <paramref name="height"/>; centred when it fits on one line,
        /// else drawn from <paramref name="x"/> and wrapped at ClipX by DrawText.
        /// </summary>
        static void DrawCutStyleText(Canvas c, string text, int x, int y, int height, UColor color)
        {
            if (string.IsNullOrEmpty(text)) return;
            var fontSave = c.Font; var colorSave = c.DrawColor; byte styleSave = c.Style;
            c.Style = 2;
            c.DrawColor = color;
            float w = 0, hgt = 0;
            ObjRef[] fonts = { MedFont, MedFont, SmallFont, TinyFont };
            foreach (var f in fonts)
            {
                c.Font = f;
                c.TextSize(text, ref w, ref hgt);
                int lines = (int)((w + 90) / c.SizeX) + 1;
                int avail = hgt > 0 ? (int)(height / hgt) : lines;
                if (lines <= avail) break;
            }
            if (w < c.SizeX - 16 - x) x = (int)((c.SizeX - w - x) / 2);
            c.SetPos(x, y);
            c.DrawText(text, false);
            c.Font = fontSave; c.DrawColor = colorSave; c.Style = styleSave;
        }

        // ---- SpellLessonTrigger (hgame.SpellLessonTrigger.RenderHudItems / DrawRoundText) ----

        static readonly ObjRef HugeFont = new ObjRef("hgame.HugeInkFont");

        /// <summary>DeclareNewRound: the round text (LocalBigFont, yellow, centred); LevelOver: the house-points group.</summary>
        static void RenderSpellLesson(Canvas c, SpellLessonTrigger l, bool menu, bool full)
        {
            if (l.IsInState("DeclareNewRound"))
            {
                if (string.IsNullOrEmpty(l.strCurrRound)) return;
                var fontSave = c.Font; var colorSave = c.DrawColor;
                c.Font = HugeFont;
                c.DrawColor = new UColor { R = 255, G = 255, B = 0, A = 255 };
                float w = 0, hgt = 0;
                c.TextSize(l.strCurrRound, ref w, ref hgt);
                c.SetPos(c.SizeX / 2 - w / 2, c.SizeY / 2 - hgt / 2);
                c.DrawText(l.strCurrRound, false);
                c.Font = fontSave; c.DrawColor = colorSave;
            }
            else if (l.IsInState("LevelOver") && l.sgHousePts != null && !l.sgHousePts.bDeleteMe) RenderGroup(c, l.sgHousePts, menu, full);
        }

        // ---- EnemyHealthManager / MagicStrengthManager / SpellSelector (bosses, duels: H2.7 / H2.9) ----

        static readonly ObjRef EnemyBarEmpty = new ObjRef(EnemyHealthManager.strBAR_EMPTY);

        /// <summary>hgame.EnemyHealthManager.DisplayEnemyHealth.RenderHudItemManager (the End() call at zero health is
        /// the simulation's; not made here).</summary>
        static void RenderEnemyHealth(Canvas c, EnemyHealthManager m)
        {
            if (!m.IsInState("DisplayEnemyHealth") || m.Enemy == null || m.Enemy.bDeleteMe) return;
            ObjRef full;
            switch (m.Enemy.EnemyHealthBar)
            {
                case HChar.EEnemyBar.EnemyBar_Aragog: full = new ObjRef(EnemyHealthManager.strBAR_ARAGOG); break;
                case HChar.EEnemyBar.EnemyBar_Basilisk: full = new ObjRef(EnemyHealthManager.strBAR_BASILISK); break;
                case HChar.EEnemyBar.EnemyBar_Peeves: full = new ObjRef(EnemyHealthManager.strBAR_PEEVES); break;
                // **uncertain**: the Seeker bars per house (Quidditch, H2.10) fall back to the duellist's.
                default: full = new ObjRef(EnemyHealthManager.strBAR_DUELLIST); break;
            }
            full = IconGroup(c, full);
            var empty = IconGroup(c, EnemyBarEmpty);
            float f = Scale(c);
            float ix = 4f * f, iy = c.SizeY - f * 110f;
            c.SetPos(ix, iy);
            c.DrawIcon(full, f);
            float health = m.Enemy.GetHealth();
            health = health < 0f ? 0f : health > 1f ? 1f : health;
            float seg = health * 116f;
            int ev = c.VSize(empty);
            c.SetPos(ix + 5 * f, iy + 83 * f);
            c.DrawTile(empty, seg * f, ev * f, 0f, 0f, seg, ev);
        }

        /// <summary>
        /// Owner feedback L38 (the Peeves bar was not drawn): hgame.EnemyHealthManager names its bars "HP2_Menu.Icon.*", but
        /// the shipped HP2_Menu.utx keeps them in the group "Icons" (HP2_Menu.Icons.HP2EnemyHealthPeeves …). Not the original
        /// in mechanism (**uncertain**: how UE1's DynamicLoadObject resolved the group): a path that does not resolve is
        /// retried with the group "Icons".
        /// </summary>
        internal static ObjRef IconGroup(Canvas c, ObjRef r)
        {
            if (c.USize(r) > 0 || r.Path == null || r.Path.IndexOf(".Icon.", System.StringComparison.OrdinalIgnoreCase) < 0) return r;
            var alt = new ObjRef(r.Path.Replace(".Icon.", ".Icons."));
            return c.USize(alt) > 0 ? alt : r;
        }

        static readonly ObjRef QuidBarEmpty = new ObjRef(QuidditchBar.strBAR_EMPTY), QuidBarFull = new ObjRef(QuidditchBar.strBAR_FULL),
            QuidBarWhite = new ObjRef(QuidditchBar.strBAR_WHITE);

        /// <summary>hgame.QuidditchBar.DisplayQBar.RenderHudItemManager (H2.12): the Snitch bar bottom right, flashing when
        /// the Snitch can be caught; its fill in gold (white fading to gold after a loss).</summary>
        static void RenderQuidditchBar(Canvas c, QuidditchBar m)
        {
            if (!m.IsInState("DisplayQBar")) return;
            var save = c.DrawColor;
            float f = Scale(c);
            float x = c.SizeX - f * 132f, y = c.SizeY - f * 80f;
            c.SetPos(x, y);
            bool empty = !m.bFlashing || m.fFlashCurrSeconds > m.fFlashTotalSeconds / 2;
            c.DrawIcon(empty ? QuidBarEmpty : QuidBarFull, f);
            float ratio = m.nPercentFull / 100f;
            ratio = ratio < 0f ? 0f : ratio > 1f ? 1f : ratio;
            var col = m.GetBarDrawColor();
            c.DrawColor = new UColor { R = col.R, G = col.G, B = col.B, A = 255 };
            float seg = ratio * 117f;
            c.SetPos(x + 4f * f, y + 52f * f);
            int wv = c.VSize(QuidBarWhite);
            if (empty) c.DrawTile(QuidBarWhite, seg * f, wv * f, 0f, 0f, seg, wv);
            c.DrawColor = save;
        }

        static readonly ObjRef TimerEmpty = new ObjRef(CountdownTimerManager.strTIMER_BAR_FULL), TimerFull = new ObjRef(CountdownTimerManager.strTIMER_BAR_EMPTY);

        /// <summary>hgame.CountdownTimerManager.CountingDown.RenderHudItemManager / DrawCountdown (H2.12): the timer frame
        /// bottom right and the remaining time's bar (the tick sounds are the simulation's).</summary>
        static void RenderCountdown(Canvas c, CountdownTimerManager m)
        {
            if (!m.IsInState("CountingDown")) return;
            float f = Scale(c);
            int ox = (int)(c.SizeX - 8 * f - 205f * f), oy = (int)(c.SizeY - 8 * f - 58f * f);
            var frame = IconGroup(c, m.textureTimerEmpty.IsNone ? TimerEmpty : m.textureTimerEmpty);   // LoadTimerBarGraphics (GoldCardTimerManager: its own)
            var bar = IconGroup(c, m.textureFullBar.IsNone ? TimerFull : m.textureFullBar);
            c.SetPos(ox, oy);
            c.DrawIcon(frame, f);
            float dur = m.GetTimerDuration();
            float seg = dur > 0f ? m.fCountdownTime / dur * 118f : 0f;
            int bv = c.VSize(bar);
            c.SetPos(ox + m.fFULL_OFFSET_X * f, oy + m.fFULL_OFFSET_Y * f);
            c.DrawTile(bar, seg * f, bv * f, 0f, 0f, seg, bv);
        }

        /// <summary>hgame.QuidScoreManager.DrawQuidScore / DrawTallyHousepoints (H2.12): the two crests top right with the
        /// scores (Gryffindor's with a shadow, the opponent's plain); during the tally the house points panel.</summary>
        static void RenderQuidScore(Canvas c, QuidScoreManager m, bool bMenuMode, bool bFullCutMode)
        {
            bool display = m.IsInState("QuidScoreDisplay"), tally = m.IsInState("Tally") || m.IsInState("PostTallyHold");
            if (bMenuMode || !(display || tally) || (display && bFullCutMode)) return;
            float f = Scale(c);
            var saveColor = c.DrawColor;
            var saveFont = c.Font;
            int gx = (int)(520 * f), gy = (int)(4 * f), ox = (int)(578 * f), oy = (int)(4 * f);
            c.SetPos(gx, gy);
            c.DrawIcon(IconGroup(c, m.textureGryff), f);
            c.SetPos(ox, oy);
            c.DrawIcon(IconGroup(c, m.textureOpponent), f);
            c.Font = c.SizeX <= 512 ? SmallFont : c.SizeX <= 640 ? MedFont : BigFont;
            float xl = 0, yl = 0;
            string g = m.nGryffindorScore.ToString(), o = m.nOpponentScore.ToString();
            c.TextSize(g, ref xl, ref yl);
            float tx = gx + 45 * f - xl / 2, ty = gy + 50 * f - yl / 2;
            c.DrawColor = Gray(0);   // Canvas.DrawShadowText: the black shadow one pixel down-right, then off-white
            c.SetPos(tx + 1, ty + 1);
            c.DrawText(g);
            c.DrawColor = new UColor { R = 206, G = 200, B = 190, A = 255 };
            c.SetPos(tx, ty);
            c.DrawText(g);
            c.TextSize(o, ref xl, ref yl);
            c.SetPos(ox + 45 * f - xl / 2, oy + 50 * f - yl / 2);
            c.DrawText(o);
            if (tally && m.siGryffHousePoints != null)
            {
                int px = (int)(c.SizeX / 2 - 128 / 2 * f), py = (int)(20 * f);
                c.SetPos(px, py);
                c.DrawIcon(IconGroup(c, new ObjRef(QuidScoreManager.strTALLY_POINTS_ICON)), f);
                string pts = m.siGryffHousePoints.nCount.ToString();
                c.DrawColor = Gray(0);
                c.TextSize(pts, ref xl, ref yl);
                c.SetPos(px + 65 * f - xl / 2, py + 87 * f - yl / 2);
                c.DrawText(pts);
            }
            c.DrawColor = saveColor;
            c.Font = saveFont;
        }

        static readonly ObjRef MagicSlider = new ObjRef(MagicStrengthManager.strSLIDER), MagicEmpty = new ObjRef(MagicStrengthManager.strBAR_EMPTY),
            MagicFull = new ObjRef(MagicStrengthManager.strBAR_FULL);

        /// <summary>hgame.MagicStrengthManager.DisplayStrength.RenderHudItemManager.</summary>
        static void RenderMagicStrength(Canvas c, MagicStrengthManager m)
        {
            if (!m.IsInState("DisplayStrength")) return;
            float f = Scale(c);
            float bx = 25f * f, by = 25f * f;
            c.SetPos(bx, by);
            c.DrawIcon(MagicFull, f);
            float emptyH = 120f - m.fRemainingStrength;
            c.SetPos(bx, by);
            c.DrawTile(MagicEmpty, c.USize(MagicEmpty) * f, emptyH * f, 0f, 0f, c.USize(MagicEmpty), emptyH);
            c.SetPos(bx - (128 - 36f) / 2 * f, (25f + emptyH - 66) * f);
            c.DrawIcon(MagicSlider, f);
        }

        /// <summary>hgame.SpellSelector.RenderHudItemManager / DrawSpellIcon / DrawHotKeyText (the duel spells, keys 1–3).</summary>
        static void RenderSpellSelector(Canvas c, SpellSelector m)
        {
            float f = Scale(c);
            int x = (int)(2 * f), y = (int)(175 * f);
            var sel = m.CurrSelection;
            (string icon, string selIcon, string key)[] rows =
            {
                (SpellSelector.strSPELL_RICTUSEMPRA, SpellSelector.strSPELL_RICTUSEMPRA_SEL, "1"),
                (SpellSelector.strSPELL_MIMBLEWIMBLE, SpellSelector.strSPELL_MIMBLEWIMBLE_SEL, "2"),
                (SpellSelector.strSPELL_EXPELLIARMUS, SpellSelector.strSPELL_EXPELLIARMUS_SEL, "3"),
            };
            for (int i = 0; i < rows.Length; i++)
            {
                var plain = new ObjRef(rows[i].icon);
                var tex = (int)sel == i ? new ObjRef(rows[i].selIcon) : plain;
                c.SetPos(x, y);
                c.DrawIcon(tex, f);
                var colorSave = c.DrawColor; var fontSave = c.Font;
                c.DrawColor = new UColor { R = 206, G = 200, B = 190, A = 255 };
                c.Font = c.SizeX <= 512 ? TinyFont : c.SizeX <= 640 ? SmallFont : MedFont;
                float tw = 0, th = 0;
                c.TextSize(rows[i].key, ref tw, ref th);
                c.SetPos(x + (int)(20 * f - tw / 2), y + (int)(50 * f - th / 2));
                c.DrawText(rows[i].key, false);
                c.DrawColor = colorSave; c.Font = fontSave;
                y += (int)((c.VSize(plain) + 4) * f);
            }
        }


        // ---- VendorManager (hgame.VendorManager.VendorTransaction.RenderHud / DrawVendorBar) ----

        static StatusGroup FindGroup(harry h, System.Type t)
        {
            for (var sg = h.managerStatus?.sgList; sg != null; sg = sg.sgNext) if (t.IsInstanceOfType(sg) && !sg.bDeleteMe) return sg;
            return null;
        }

        static StatusItem FindItem(StatusGroup g, System.Type t)
        {
            for (var si = g?.siList; si != null; si = si.siNext) if (t.IsInstanceOfType(si)) return si;
            return null;
        }

        /// <summary>
        /// hgame.VendorManager.VendorTransaction.RenderHud: the bean group (again), then DrawVendorBar — the two bar halves,
        /// the item on sale, the Yes/No buttons (the highlighted texture under the pointer, harry.VendorBarPointer), their
        /// labels and the price, in the stars item's count font and colours. Read-only: the groups/items are looked up
        /// without GetStatusItem's spawning.
        /// </summary>
        static void RenderVendorBar(Canvas c, harry h, VendorManager m, bool menu, bool full)
        {
            var beans = FindGroup(h, typeof(StatusGroupJellybeans));
            if (beans != null) RenderGroup(c, beans, menu, full);
            var fontSave = c.Font;
            float f = c.SizeX / 640f; // Match the vendor bar's hit-test coordinates.
            var yes = h.VendorBarPointer == 1 ? m.textureVendorButtonOver : m.textureVendorButtonNormal;
            var no = h.VendorBarPointer == 2 ? m.textureVendorButtonOver : m.textureVendorButtonNormal;
            float bx = VendorManager.VendorBarX(c.SizeX), by = VendorManager.VendorBarY(c.SizeX);
            c.SetPos(bx, by); c.DrawIcon(m.textureVendorBarLeft, f);
            c.SetPos(bx + 256 * f, by); c.DrawIcon(m.textureVendorBarRight, f);
            if (!m.textureItemToSell.IsNone) { c.SetPos(bx + 155.0f * f, by + 14.0f * f); c.DrawIcon(m.textureItemToSell, f); }
            c.SetPos(bx + 246.0f * f, by + 20.0f * f); c.DrawIcon(yes, f);
            c.SetPos(bx + 246.0f * f, by + 54.0f * f); c.DrawIcon(no, f);
            var stars = FindItem(FindGroup(h, typeof(StatusGroupStars)), typeof(StatusItemStars));
            // StatusItem.GetCountFont: as DrawSpecifiedCount (LocalMedFont up to 640, LocalBigFont above).
            c.Font = c.SizeX <= 640 ? MedFont : BigFont;
            var color = stars != null ? CountColor(stars.CountColor) : Gray(255);
            var shadow = stars != null ? CountColor(stars.CountShadowColor) : Gray(0);
            float xl = 0, yl = 0;
            string sYes = m.strYes ?? "Yes", sNo = m.strNo ?? "No";
            c.TextSize(sYes, ref xl, ref yl);
            ShadowText(c, sYes, bx + 246.0f * f + 46.0f * f - xl / 2, by + 20.0f * f + 12.0f * f - yl / 2, color, shadow);
            c.TextSize(sNo, ref xl, ref yl);
            ShadowText(c, sNo, bx + 246.0f * f + 46.0f * f - xl / 2, by + 54.0f * f + 12.0f * f - yl / 2, color, shadow);
            string price = m.nCurrPrice.ToString();
            c.TextSize(price, ref xl, ref yl);
            ShadowText(c, price, bx + 76.0f * f - xl / 2, by + 74.0f * f - yl / 2, color, shadow);
            c.Font = fontSave;
        }

        /// <summary>The local player's vendor bar is up (HPConsole.bVendorBar: the original shows the Windows mouse).</summary>
        public static bool VendorBarUp(object sim) =>
            sim is Hp2Simulation s && s.Host.PawnOf(0) is harry h && !h.bDeleteMe && h.bConsoleVendorBar;

        static byte _vendorKeyPick;

        /// <summary>
        /// The vendor bar's pointer (the seam harry.VendorBarPointer; the original hit-tests the console mouse against the
        /// bar it drew, VendorManager.IsMouseOverVendorButton): the mouse on this view's 480-high canvas through
        /// VendorManager.VendorButtonAt. **Not the original (keyboard/gamepad, owner feedback L49):** Up/W or stick/d-pad
        /// up picks Yes, Down/S picks No (kept until the mouse points at a button), so the bar can be answered without
        /// a mouse; the cast button (AltFire, the original's LeftMouse = bVendorReply) confirms as before.
        /// </summary>
        public static void UpdateVendorPointer(Hp2Simulation sim, int slot, UnityEngine.Rect px, int sizeX)
        {
            if (!(sim?.Host.PawnOf(slot) is harry h) || h.bDeleteMe) return;
            if (!h.bConsoleVendorBar) { _vendorKeyPick = 0; return; }
            byte hit = 0;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null && px.height > 0)
            {
                var mp = mouse.position.ReadValue();
                float k = HudPresenter.CanvasHeight / px.height;
                hit = VendorManager.VendorButtonAt((mp.x - px.x) * k, (px.yMax - mp.y) * k, sizeX);
            }
            var kb = UnityEngine.InputSystem.Keyboard.current;
            bool up = kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame);
            bool down = kb != null && (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame);
            foreach (var pad in UnityEngine.InputSystem.Gamepad.all)
            {
                if (pad.dpad.up.wasPressedThisFrame || pad.leftStick.up.wasPressedThisFrame) up = true;
                if (pad.dpad.down.wasPressedThisFrame || pad.leftStick.down.wasPressedThisFrame) down = true;
            }
            if (up) _vendorKeyPick = 1;
            else if (down) _vendorKeyPick = 2;
            if (hit != 0) _vendorKeyPick = 0;
            h.VendorBarPointer = hit != 0 ? hit : _vendorKeyPick;
        }

        static readonly UColor White = new UColor { R = 255, G = 255, B = 255, A = 255 };
        static UColor Gray(int v) => new UColor { R = (byte)v, G = (byte)v, B = (byte)v, A = 255 };
        /// <summary>
        /// hgame.HudItemManager/StatusGroup.GetScaleFactor is Canvas.SizeX / 640: the HUD was laid out for 4:3, where that
        /// equals SizeY / 480. **Not the original (labelled, owner feedback L45 "health bar too large"):** on views wider
        /// than 4:3 the factor is capped at SizeY / 480 (= 1 on our 480-high canvas), so the HUD keeps the size it has at
        /// 4:3 instead of growing with the width (×1.79 at the owner's 21:9). Positions still use Canvas.SizeX.
        /// </summary>
        internal static float Scale(Canvas c) => System.Math.Min(c.SizeX / 640f, c.SizeY / 480f);

        // ---- StatusGroup ----

        static void RenderGroup(Canvas c, StatusGroup g, bool bMenuMode, bool bFullCutMode)
        {
            if (g.bDeleteMe) return;
            // hgame.StatusGroup.Idle.RenderHudItemManager draws nothing (only the menu switching).
            if (g.IsInState("Idle")) return;
            if (bMenuMode) return;
            if (!g.bCurrRenderInCutScene && bFullCutMode) return;
            float f = Scale(c);
            var save = c.DrawColor;
            c.DrawColor = Gray(g.GetFadeValue());
            bool first = true;
            int x = 0, y = 0;
            for (var si = g.siList; si != null; si = si.siNext)
            {
                if (si.bMenuModeOnly) continue;
                if (first) { GroupCurrXY(c, g, IconU(c, si), IconV(c, si), out x, out y); first = false; }
                bool inc;
                if (si.nCount > 0 || (si.nCount == 0 && si.bDisplayWhenCountZero)) { DrawItem(c, si, x, y, f); inc = true; }
                else inc = si.bIncrementPosWhenCountZero;
                if (inc)
                {
                    if (g.bDisplayHorizontally) x += (int)(f * (IconU(c, si) + g.nSpaceBetweenIcons));
                    else y += (int)(f * (IconV(c, si) + g.nSpaceBetweenIcons));
                }
                if (g.bDisplayJustFirstItem) break;
            }
            c.DrawColor = save;
        }

        /// <summary>The group's current place: the final one, or the fly place while flying in/out (ET_Fly).</summary>
        static void GroupCurrXY(Canvas c, StatusGroup g, int w, int h, out int x, out int y)
        {
            bool fly = g.CurrEffectType == StatusGroup.EEffectType.ET_Fly;
            if (fly && g.IsInState("EffectIn")) CalcFlyXY(c, g, w, h, true, g.fCurrEffectInTime, g.fTotalEffectInTime, out x, out y);
            else if (fly && g.IsInState("EffectOut")) CalcFlyXY(c, g, w, h, false, g.fCurrEffectOutTime, g.fTotalEffectOutTime, out x, out y);
            else FinalXY(c, g, w, h, out x, out y);
        }

        /// <summary>The GetGroupFinalXY_2 overrides of the StatusGroup subclasses.</summary>
        static void FinalXY(Canvas c, StatusGroup g, int w, int h, out int x, out int y)
        {
            float f = Scale(c);
            switch (g)
            {
                case StatusGroupHealth _: x = 0; y = 0; break;
                case StatusGroupJellybeans _: x = (int)(f * 4); y = (int)(f * 70); break;
                case StatusGroupWizardCards _: x = (int)(f * 416); y = (int)(f * 4); break;
                case StatusGroupStars _: x = (int)(490 * f); y = (int)(f * 4); break;
                case StatusGroupHousePoints _: x = (int)(c.SizeX - f * w - f * 4); y = (int)(f * 4); break;
                // H2.9: hgame.StatusGroupPotions / StatusGroupPotionIngr (game mode): bottom right / bottom left, above the
                // cut-scene border (CutSceneManager.GetMaxBorderHeightFromCanvasHeight = SizeY / 8).
                case StatusGroupPotions _: x = (int)(c.SizeX - w * f - f * 4); y = (int)(c.SizeY - h * f - c.SizeY / 8.0f); break;
                case StatusGroupPotionIngr _: x = (int)(f * 4); y = (int)(c.SizeY - h * f - c.SizeY / 8.0f); break;
                // **uncertain**: the other inventory groups (locks, Quidditch gear, Polyjuice ingredients) are drawn on the
                // menu pages; their in-game place is not ported (they normally show in menu mode only).
                default: x = 0; y = 0; break;
            }
        }

        static void FlyOriginXY(Canvas c, StatusGroup g, int w, int h, out int x, out int y)
        {
            FinalXY(c, g, w, h, out x, out _);
            // the potion groups fly in from below the screen (their GetGroupFlyOriginXY: SizeY + icon height)
            if (g is StatusGroupPotions || g is StatusGroupPotionIngr) { y = (int)(c.SizeY + h * Scale(c)); return; }
            y = g is StatusGroupHealth ? -h : -(int)(Scale(c) * h);
        }

        static float TimeRatio(float cur, float total) => total < cur ? 1f : (total - cur) / total;

        /// <summary>hgame.StatusGroup.CalcFlyXY.</summary>
        static void CalcFlyXY(Canvas c, StatusGroup g, int w, int h, bool bFlyIn, float cur, float total, out int x, out int y)
        {
            FinalXY(c, g, w, h, out int fx, out int fy);
            FlyOriginXY(c, g, w, h, out int ox, out int oy);
            float r = TimeRatio(cur, total);
            if (fy > oy) { int o = (int)((fy - oy) * r); y = bFlyIn ? oy + o : fy - o; }
            else { int o = (int)((oy - fy) * r); y = bFlyIn ? oy - o : fy + o; }
            if (fx > ox) { int o = (int)((fx - ox) * r); x = bFlyIn ? ox + o : fx - o; }
            else { int o = (int)((ox - fx) * r); x = bFlyIn ? ox - o : fx + o; }
        }

        // ---- StatusItem ----

        static ObjRef Icon(StatusItem si) => !si.textureHudIcon.IsNone ? si.textureHudIcon : string.IsNullOrEmpty(si.strHudIcon) ? default : new ObjRef(si.strHudIcon);
        static int IconU(Canvas c, StatusItem si) => si.nActualIconW != 0 ? si.nActualIconW : c.USize(Icon(si));
        static int IconV(Canvas c, StatusItem si) => si.nActualIconH != 0 ? si.nActualIconH : c.VSize(Icon(si));

        static void DrawItem(Canvas c, StatusItem si, int x, int y, float f)
        {
            if (si is StatusItemHealth hi) { DrawHealth(c, hi, f); return; }
            var icon = Icon(si);
            if (!icon.IsNone) { c.SetPos(x, y); c.DrawIcon(icon, f); }
            if (si.bDisplayCount) DrawSpecifiedCount(c, si, x, y, f, si.nCount);
        }

        static UColor CountColor(StatusItem.ECountColor e)
        {
            switch (e)
            {
                case StatusItem.ECountColor.CountColor_White: return Gray(255);
                case StatusItem.ECountColor.CountColor_NearWhite: return new UColor { R = 206, G = 200, B = 190, A = 255 };
                default: return Gray(0);
            }
        }

        /// <summary>hgame.StatusItem.DrawSpecifiedCount: centred on nCountMiddleX/Y, kept on the canvas, shadowed.</summary>
        static void DrawSpecifiedCount(Canvas c, StatusItem si, int x, int y, float f, int count)
        {
            var fontSave = c.Font;
            string s = count.ToString();
            if (si.bDisplayMaxCount) s += "/" + si.nMaxCount;
            c.Font = c.SizeX <= 640 ? MedFont : BigFont;
            float xl = 0, yl = 0;
            c.TextSize(s, ref xl, ref yl);
            float px = x + si.nCountMiddleX * f - xl / 2, py = y + si.nCountMiddleY * f - yl / 2;
            if (px + xl > c.SizeX) px = c.SizeX - xl - 2;
            if (py + yl > c.SizeY) py = c.SizeY - yl - 2;
            ShadowText(c, s, px, py, CountColor(si.CountColor), CountColor(si.CountShadowColor));
            c.Font = fontSave;
        }

        /// <summary>Canvas.DrawShadowText (KW): the shadow one pixel down-right, then the text (**uncertain** offset, as Hp2MenuHost).</summary>
        static void ShadowText(Canvas c, string s, float x, float y, UColor color, UColor shadow)
        {
            var save = c.DrawColor;
            byte style = c.Style;
            c.Style = 2;
            c.DrawColor = shadow; c.SetPos(x + 1, y + 1); c.DrawText(s);
            c.DrawColor = color; c.SetPos(x, y); c.DrawText(s);
            c.DrawColor = save;
            c.Style = style;
        }

        static readonly ObjRef HealthBorder = new ObjRef("HP2_Menu.Icons.HP2HealthBorder"), HealthBlack = new ObjRef("HP2_Menu.Icons.HP2HealthBlack"),
            HealthOrange = new ObjRef("HP2_Menu.Icons.HP2HealthOrangeInside");

        /// <summary>hgame.StatusItemHealth.DrawItem: one bar per nUnitsPerIcon of the potential, filled from the bottom.</summary>
        static void DrawHealth(Canvas c, StatusItemHealth hi, float f)
        {
            const int TOP_OFFSET = 1, BOTTOM_OFFSET = 11;
            int per = hi.nUnitsPerIcon > 0 ? hi.nUnitsPerIcon : 100;
            int icons = hi.nCurrCountPotential / per + (hi.nCurrCountPotential % per > 0 ? 1 : 0);
            int remaining = hi.nCount;
            byte styleSave = c.Style;
            var colorSave = c.DrawColor;
            var icon = Icon(hi);
            int iu = c.USize(icon), iv = c.VSize(icon);
            float nx = 5 * f;
            for (int i = 0; i < icons; i++)
            {
                float ny = 4 * f;
                float fill = remaining >= per ? 1f : remaining / (float)per;
                remaining -= per;
                if (remaining < 0) remaining = 0;
                c.DrawColor = White;
                c.Style = 3;
                c.SetPos(nx, ny);
                c.DrawIcon(HealthBlack, f);
                c.Style = styleSave;
                c.SetPos(nx, ny);
                c.DrawIcon(HealthBorder, f);
                if (!hi.IsInState("NormalDisplay"))
                {
                    float after = hi.nCount / (float)per;
                    if (after >= i && after <= i + 1) { var hc = hi.GetHealthDrawColor(); c.DrawColor = new UColor { R = hc.R, G = hc.G, B = hc.B, A = 255 }; }
                }
                if (fill > 0f && iv > 0)
                {
                    float h = fill * (iv - (TOP_OFFSET + BOTTOM_OFFSET));
                    float start = iv - BOTTOM_OFFSET - h;
                    h += BOTTOM_OFFSET;
                    c.SetPos(nx, ny + start * f);
                    c.DrawTile(HealthOrange, iu * f, h * f, 0f, start, iu, h);
                }
                nx += hi.nActualIconW * f;
            }
            c.DrawColor = colorSave;
        }

        // ---- ChallengeScoreManager ----

        static readonly ObjRef ScoreIcon = new ObjRef("HP2_Menu.Icons.HP2ChallengeScore"), TallyScoreIcon = new ObjRef("HP2_Menu.Icons.HP2BigChallengeScore");

        static void RenderChallenge(Canvas c, ChallengeScoreManager m, bool bMenuMode, bool bFullCutMode)
        {
            if (m.bDeleteMe || bMenuMode) return;
            float f = Scale(c);
            if (m.IsInState("ChallengeInProgress"))
            {
                if (!bFullCutMode) DrawScore(c, m, f, false);
            }
            else if (m.IsInState("Tally") || m.IsInState("PostTallyHold")) DrawScore(c, m, f, true);
            else if (m.IsInState("PostTallyHoldPoints"))
            {
                var gp = m.siGryffPts; var jb = m.siJellybeans; var st = m.siStars;
                if (gp == null || jb == null || st == null) return;
                int px = (int)(c.SizeX / 2 - IconU(c, gp) / 2 * f), py = (int)(2 * f);
                c.SetPos(px, py);
                c.DrawIcon(Icon(gp), f);
                DrawSpecifiedCount(c, gp, px, py, f, m.nAwardGryffPoints);
                int bx = (int)(px - (IconU(c, jb) + 30) * f), by = (int)(py + IconV(c, gp) / 2 * f - IconV(c, jb) / 2 * f);
                DrawItem(c, jb, bx, by, f);
                int sx = (int)(px + (IconU(c, gp) + 30) * f), sy = (int)(py + IconV(c, gp) / 2 * f - IconV(c, st) / 2 * f);
                DrawItem(c, st, sx, sy, f);
            }
        }

        /// <summary>hgame.ChallengeScoreManager.DrawScore: the score panel (small while in progress, big for the tally)
        /// with the current score and the previous high score centred on their marks, in black.</summary>
        static void DrawScore(Canvas c, ChallengeScoreManager m, float f, bool tally)
        {
            int ix = (int)(c.SizeX / 2 - 128 / 2 * f), iy = (int)((tally ? 2 : 4) * f);
            c.SetPos(ix, iy);
            c.DrawIcon(tally ? TallyScoreIcon : ScoreIcon, f);
            var saveColor = c.DrawColor;
            var saveFont = c.Font;
            byte style = c.Style;
            c.Style = 2;
            c.DrawColor = Gray(0);
            c.Font = c.SizeX <= 640 ? MedFont : BigFont;
            string cur = m.nCurrScore.ToString(), high = m.nHighScore.ToString();
            float xl = 0, yl = 0;
            c.TextSize(cur, ref xl, ref yl);
            int mx = tally ? 30 : 32, my = tally ? 115 : 65;
            c.SetPos(ix + mx * f - xl / 2, iy + my * f - yl / 2);
            c.DrawText(cur);
            c.TextSize(high, ref xl, ref yl);
            mx = 93;
            c.SetPos(ix + mx * f - xl / 2, iy + my * f - yl / 2);
            c.DrawText(high);
            c.DrawColor = saveColor;
            c.Font = saveFont;
            c.Style = style;
        }
    }
}
