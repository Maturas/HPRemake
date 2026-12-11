using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

// hp3content18 (H3.26): Buckbeak's track menu in HP3_COMC (non-tutorial visits, HippoFlyGame2: EnterLevel → Menu →
// OpenMenu) — the game side of HGame.HPPageHippoFlyMenu (work/hp3/src/HGame/HPPageHippoFlyMenu.uc: InitComponent,
// UpdateTrackStats, PageHippoFlyMenu_OnClick) and of HGame.HPPageExit's ExitState 1 (QUIT: "return to the grounds?" →
// the game's LevelExitEvent). A track won fires its CardWinEvent (the card cut scene: Harry picks up the spawned card),
// which is how the five Hippogriff cards are earned.
// **Not the original (labelled):** as the other HP3 pages (LastDay.cs, FinalExam.cs) the GUI page is not simulated: an
// open menu is a remake field (HippoFlyGame.bMenuOpen, MenuSelection, MenuUnlocked), the clicks arrive from the front end
// between ticks as Hp3Game.HippoMenuSelect / HippoMenuPlay / HippoMenuQuit (player 1's / the host's); SetPause has no
// counterpart (the world ticks under the page), the menu music (hud_music_ingame, PAUSESOUNDS) is the presentation's.
// The track buttons' double click (OnDblClick → Back) is not wired (btnBack is invisible on this page).
namespace HP.Game.HP3.HGame
{
    public partial class HippoFlyGame
    {
        /// <summary>Not the original (see the file note): the track menu page is open.</summary>
        public bool bMenuOpen;
        /// <summary>Not the original: the page's Selection (the focused track).</summary>
        public int MenuSelection;
        /// <summary>Not the original: the page's Unlocked[5] (1 = the track can be chosen).</summary>
        public int[] MenuUnlocked = new int[5];

        /// <summary>HPPageHippoFlyMenu.InitComponent / UpdateTrackStats: track 0 always open; each passed track opens the
        /// next; the selection is the current track (or the last opened one).</summary>
        public virtual void OpenTrackMenu()
        {
            for (int i = 0; i < 5; i++) MenuUnlocked[i] = 0;
            MenuUnlocked[0] = 1;
            int NextOpenTrack = 0;
            for (int i = 0; i < 5; i++)
            {
                int high = 0, last = 0, passed = 0;
                GetStatsForMenu(i, ref high, ref last, ref passed);
                if (passed == 1 && i != 4) { NextOpenTrack = i + 1; MenuUnlocked[NextOpenTrack] = 1; }
            }
            MenuSelection = GetCurTrack();
            if (MenuSelection == -1) MenuSelection = NextOpenTrack;
            bMenuOpen = true;
            CutLog.Add(XLevel, $"{ObjectName} ClientOpenMenu HGame.HPPageHippoFlyMenu selection {MenuSelection}");
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    using HP.Game.HP3.HGame;

    public static partial class Hp3Game
    {
        /// <summary>The HippoFlyGame whose track menu is open, or null.</summary>
        public static HippoFlyGame HippoMenu(World w) => w?.Actors.OfType<HippoFlyGame>().FirstOrDefault(g => g != null && !g.bDeleteMe && g.bMenuOpen);

        /// <summary>The menu's rows (HPPageHippoFlyMenu.UpdateTrackStats): high score, last score, passed (the card image),
        /// unlocked.</summary>
        public static (int high, int last, bool passed, bool unlocked)[] HippoMenuTracks(World w)
        {
            var g = HippoMenu(w);
            var res = new (int, int, bool, bool)[5];
            if (g == null) return res;
            for (int i = 0; i < 5; i++)
            {
                int high = 0, last = 0, passed = 0;
                g.GetStatsForMenu(i, ref high, ref last, ref passed);
                res[i] = (high, last, passed == 1, g.MenuUnlocked[i] == 1);
            }
            return res;
        }

        /// <summary>PageHippoFlyMenu_OnClick(btnTrackN): the selection (a locked track's button is disabled).</summary>
        public static bool HippoMenuSelect(World w, int track)
        {
            var g = HippoMenu(w);
            if (g == null || track < 0 || track > 4 || g.MenuUnlocked[track] != 1) return false;
            g.MenuSelection = track;
            return true;
        }

        /// <summary>PageHippoFlyMenu_OnClick(btnPlay): PlayTrack(Selection), the page closes (disabled in tutorial mode).</summary>
        public static bool HippoMenuPlay(World w)
        {
            var g = HippoMenu(w);
            if (g == null || g.bTutorialMode) return false;
            g.bMenuOpen = false;
            CutLog.Add(w, $"{g.ObjectName} HPPageHippoFlyMenu Play track {g.MenuSelection}");
            g.PlayTrack(g.MenuSelection);
            return true;
        }

        /// <summary>PageHippoFlyMenu_OnClick(btnQuit) → HPPageExit (ExitState 1) → Yes: the game's LevelExitEvent (back to
        /// the grounds), all pages closed.</summary>
        public static bool HippoMenuQuit(World w)
        {
            var g = HippoMenu(w);
            if (g == null || g.bTutorialMode) return false;
            g.bMenuOpen = false;
            var hc = GetHeroController(w);
            CutLog.Add(w, $"{g.ObjectName} HPPageExit Yes: {g.GetLevelExitEventName()}");
            hc?.TriggerEvent(g.GetLevelExitEventName(), g, null);
            return true;
        }
    }
}
