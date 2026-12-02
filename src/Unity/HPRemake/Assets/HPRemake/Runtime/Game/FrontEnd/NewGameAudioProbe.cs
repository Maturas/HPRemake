using System;
using System.IO;
using System.Linq;
using HP.Game.HP1.FrontEnd;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary>
    /// Automation (K3, owner 2026-11-13; not part of the game): <c>-newgameprobe file</c> follows the owner's path —
    /// launcher start page of HP1 → "Enter main menu" → splash skipped → New Game → empty slot → story book 3 — and appends
    /// once a second the book's audio state, the enabled AudioListeners and the listener volume/pause to <c>file</c>
    /// (players run with -mute: the AudioSources still play, only AudioListener.volume is 0). Quits after the story book's
    /// first pages (or with -exitafter).
    /// </summary>
    public sealed class NewGameAudioProbe : MonoBehaviour
    {
        public GameApp App;
        public string LogFile;
        float _t, _next;
        public int _step;
        bool _fallback;

        /// <summary>Start with a level-select game and a quit to the launcher before the New Game path.</summary>
        public void AfterGame() => _step = -3;

        void Log(string s)
        {
            string line = $"{Time.unscaledTime:0.0}s {s}";
            Debug.Log("[NewGameProbe] " + line);
            try { File.AppendAllText(LogFile, line + Environment.NewLine); } catch (Exception) { }
        }

        public static string ListenerState()
        {
            var ls = FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            string list = string.Join(",", ls.Select(l => $"{l.gameObject.name}:{(l.isActiveAndEnabled ? "on" : "off")}"));
            return $"listeners=[{list}] volume={AudioListener.volume:0.##} paused={AudioListener.pause} muted={HPRemake.Content.AudioMute.Muted} dsp={AudioSettings.outputSampleRate}";
        }

        void Click(string name)
        {
            var el = App.Ui.Root.Q<VisualElement>(name);
            if (el == null) { Log("no element " + name); return; }
            using (var e = NavigationSubmitEvent.GetPooled()) { e.target = el; el.SendEvent(e); }   // as Enter would
            if (el is Button b) { /* Button.clicked runs from the ClickEvent */ }
            Log("clicked " + name);
        }

        void Update()
        {
            _t += Time.unscaledDeltaTime;
            var book = App.Book != null ? App.Book.Book : null;
            switch (_step)
            {
                // -probeaftergame: first a level from our level select, then back to the launcher (the owner's sessions
                // usually played something before New Game).
                case -3: if (_t > 2f) { App.Ui.PlayChosenLevel?.Invoke("Lev_Tut1", 1); Log("level select: Lev_Tut1"); _step++; } break;
                case -2: if (App.Session != null && App.Session.Sim != null && App.Session.Sim.Tick > 120) { Log("in game; " + ListenerState()); App.Ui.LeaveSession?.Invoke(); _t = 0f; _step++; } break;
                case -1: if (_t > 1f) { Log("back at the launcher; " + ListenerState()); _t = 0f; _step = 0; } break;
                case 0: if (_t > 2f) { App.Ui.ShowLauncherScreen("start:hp1pc:1"); Log("launcher start page; " + ListenerState()); _step++; } break;
                case 1: if (_t > 5f) { Click("launcher-mainmenu"); _step++; } break;
                case 2:
                    if (book != null && App.Book.IsOpen)
                    {
                        if (book.bShowSplash) book.fShowSplashTime = -1;
                        else if (book.curPage == book.MainPage) { App.Book.Click(((FEMainPage)book.MainPage).NewGameButton); Log("new game"); _step++; }
                    }
                    else if (_t > 8f && !_fallback) { _fallback = true; Log("submit did not open the book: GameUi.PlayBook(1)"); App.Ui.PlayBook?.Invoke(1); }
                    else if (_t > 20f) { Log("book did not open"); _step = 9; }
                    break;
                case 3:
                    if (book.curPage == book.SlotPage) { App.Book.Click(((FESlotPage)book.SlotPage).SaveSlots[0].button); Log("slot 0 (new game)"); _t = 0f; _step++; }
                    break;
                case 4:
                    if (_t > 25f) { Log("done"); _step = 9; }
                    break;
                case 9: Application.Quit(); _step = 10; break;
            }
            if (_step >= 2 && Time.unscaledTime >= _next)
            {
                _next = Time.unscaledTime + 1f;
                string page = book?.curPage?.GetType().Name ?? "-";
                Log($"page={page} {App.Book?.AudioState} {ListenerState()} session={(App.Session != null ? App.Session.Options.Map : "-")}");
            }
        }
    }
}
