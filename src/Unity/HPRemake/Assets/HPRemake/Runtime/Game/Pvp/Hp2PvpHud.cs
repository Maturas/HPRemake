using HP.Game.HP2.hgame;
using HP.Sim;
using HPRemake.Simulation;
using Canvas = HP.Game.HP1.Engine.Canvas;
using UColor = HP.Game.HP1.Core.Object.Color;

namespace HPRemake.Game
{
    /// <summary>
    /// Experimental PvP duel HUD (H2.11, **not the original**; docs/milestones/H2.11.md): drawn on each player's HP2 HUD
    /// canvas (an online guest receives the host's canvas of its slot, so the guest sees the same). Own health is HP2's own
    /// health group (Hp2HudRenderer); this adds the rival's bar with the duellist bar art of hgame.EnemyHealthManager
    /// (as the AI duel shows the opponent's), "Harry vs Ron" at the start, a waiting line while player 2 is missing, and the
    /// result: the winner, "You win" / "You lose", hits taken and shield rebounds.
    /// </summary>
    public static class Hp2PvpHud
    {
        static readonly ObjRef BarFull = new ObjRef(EnemyHealthManager.strBAR_DUELLIST), BarEmpty = new ObjRef(EnemyHealthManager.strBAR_EMPTY);
        static readonly ObjRef HugeFont = new ObjRef("hgame.HugeInkFont"), MedFont = new ObjRef("hgame.BigInkFont"), SmallFont = new ObjRef("hgame.MedInkFont");
        static readonly UColor Yellow = new UColor { R = 255, G = 255, B = 0, A = 255 }, White = new UColor { R = 255, G = 255, B = 255, A = 255 },
            Green = new UColor { R = 120, G = 255, B = 120, A = 255 }, Red = new UColor { R = 255, G = 110, B = 90, A = 255 },
            Grey = new UColor { R = 200, G = 200, B = 210, A = 255 };

        public static string PlayerName(int slot) => slot == 0 ? "Harry" : slot == 1 ? "Ron" : "Player " + (slot + 1);

        /// <summary>The result line of the duel for tests / the status log ("" while it runs).</summary>
        public static string ResultText(PvpDuelDirector d) =>
            d == null || d.Phase < PvpDuelDirector.EPhase.Over ? "" : d.Winner < 0 ? "Duel over" : PlayerName(d.Winner) + " wins!";

        public static void Render(Canvas c, Hp2Simulation sim, harry h)
        {
            var d = PvpDuel.Find(sim?.World);
            if (d == null || h == null) return;
            float f = Hp2HudRenderer.Scale(c);
            switch (d.Phase)
            {
                case PvpDuelDirector.EPhase.WaitTrigger:
                case PvpDuelDirector.EPhase.WaitPlayers:
                    if (PvpDuel.PlayerOf(sim.World, 1) == null)
                        Centre(c, "PvP duel: waiting for player 2 (Ron)...", SmallFont, Grey, c.SizeY * 0.80f);
                    break;
                case PvpDuelDirector.EPhase.Dueling:
                    if (h.PvpRival != null) RivalBar(c, h.PvpRival, f);
                    if (d.TimeDueling < 2.0f) Centre(c, "Harry  vs  Ron", HugeFont, Yellow, c.SizeY * 0.30f);
                    break;
                default:
                    if (h.PvpRival != null) RivalBar(c, h.PvpRival, f);
                    string res = ResultText(d);
                    Centre(c, res, HugeFont, Yellow, c.SizeY * 0.28f);
                    if (d.Winner >= 0)
                    {
                        bool won = d.Winner == h.PlayerIndex;
                        Centre(c, won ? "You win" : "You lose", MedFont, won ? Green : Red, c.SizeY * 0.40f);
                    }
                    Centre(c, $"Hits taken: Harry {d.HitsHarry}, Ron {d.HitsRon}    Shield rebounds: Harry {d.ReboundsHarry}, Ron {d.ReboundsRon}",
                           SmallFont, White, c.SizeY * 0.50f);
                    if (d.Phase == PvpDuelDirector.EPhase.Done)
                        Centre(c, "Returning to the menu...", SmallFont, Grey, c.SizeY * 0.58f);
                    break;
            }
        }

        /// <summary>The rival's bar: hgame.EnemyHealthManager.DisplayEnemyHealth's layout (bottom left, 116 wide) with the
        /// duellist bar art, the rival's name beside it.</summary>
        static void RivalBar(Canvas c, harry rival, float f)
        {
            var full = Hp2HudRenderer.IconGroup(c, BarFull);
            var empty = Hp2HudRenderer.IconGroup(c, BarEmpty);
            float ix = 4f * f, iy = c.SizeY - f * 110f;
            c.SetPos(ix, iy);
            c.DrawIcon(full, f);
            int max = rival.managerStatus?.GetHealthPotentialCount() ?? 0;
            float health = max > 0 ? (float)rival.GetHealthCount() / max : 0f;
            health = health < 0f ? 0f : health > 1f ? 1f : health;
            float seg = health * 116f;
            int ev = c.VSize(empty);
            c.SetPos(ix + 5 * f, iy + 83 * f);
            c.DrawTile(empty, seg * f, ev * f, 0f, 0f, seg, ev);
            var fontSave = c.Font; var colorSave = c.DrawColor;
            c.Font = SmallFont;
            c.DrawColor = White;
            // Beside the bar's end (above it, the name ran into the duel spell selector's third icon).
            c.SetPos(ix + 132 * f, iy + 80 * f);
            c.DrawText(PlayerName(rival.PlayerIndex), false);
            c.Font = fontSave; c.DrawColor = colorSave;
        }

        static void Centre(Canvas c, string text, ObjRef font, UColor color, float y)
        {
            if (string.IsNullOrEmpty(text)) return;
            var fontSave = c.Font; var colorSave = c.DrawColor; byte styleSave = c.Style;
            c.Style = 2;
            c.Font = font;
            c.DrawColor = color;
            float w = 0, hgt = 0;
            c.TextSize(text, ref w, ref hgt);
            c.SetPos(c.SizeX / 2f - w / 2f, y);
            c.DrawText(text, false);
            c.Font = fontSave; c.DrawColor = colorSave; c.Style = styleSave;
        }
    }
}
