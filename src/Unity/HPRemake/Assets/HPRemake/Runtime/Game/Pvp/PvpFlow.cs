using System;
using HP.Game.HP2.hgame;
using HPRemake.Simulation;
using UnityEngine;

namespace HPRemake.Game
{
    /// <summary>
    /// Experimental PvP duel flow (H2.11, **not the original**; docs/milestones/H2.11.md): starting an arena as a local
    /// split-screen duel (two seated players: player 1 Harry, player 2 Ron; from HP2's Local co-op start screen) or online
    /// through the lobby in PvP mode (owner feedback 2026-11-19 (1): the HP2 host lobby's mode "PvP duel" with its arena,
    /// <see cref="NetLobby.SetPvp"/>; the host's sessions on that arena run PvP; the guest needs nothing special — it
    /// receives poses and its HUD canvas from the host), and the end: <see cref="ResultsSeconds"/> after the duel's end the
    /// results give way — offline back to the local arena picker, online the host takes everyone back to the lobby, still in
    /// PvP mode, where the host picks the next arena and starts again (owner feedback 2026-11-19 (3)).
    /// </summary>
    public sealed class PvpFlow : MonoBehaviour
    {
        public GameApp App;
        /// <summary>Seconds the result stays on screen after the duel mode ends.</summary>
        public float ResultsSeconds = 6f;
        /// <summary>Automation / tests: returns done (offline to the PvP page, online back to the lobby).</summary>
        public int Returns { get; private set; }

        public static PvpFlow Create(GameApp app)
        {
            var f = app.gameObject.AddComponent<PvpFlow>();
            f.App = app;
            app.Ui.PvpLocal = f.StartLocal;
            return f;
        }

        /// <summary>A local split-screen duel on <paramref name="arena"/> (2 local players, no saves).</summary>
        public void StartLocal(string arena)
        {
            if (!PvpDuel.IsArena(arena)) return;
            App.StartHp2Level(arena, 2, false, -1, true);
            if (ScriptArg && App.Session != null) App.Session.Options.ScriptedInput = AutoScript;
        }

        /// <summary>Automation (-pvphost) and tests: hosts an HP2 lobby in PvP mode on <paramref name="arena"/> (what the
        /// lobby's mode and arena choice do); Start begins the duel (<paramref name="startNow"/>: at once).</summary>
        public void HostOnline(string arena, ushort port, bool startNow = false)
        {
            if (!PvpDuel.IsArena(arena)) return;
            App.HostLobby(port, false, Unreal.Formats.Core.GameId.HP2, arena);
            if (App.Lobby == null || !App.Lobby.IsHost) return;
            App.Lobby.SetPvp(true, arena);
            if (startNow) App.Lobby.StartGame();
        }

        /// <summary>GameApp.ConfigureOnline: a host session on the arena of a lobby in PvP mode runs the duel (no saves).</summary>
        public void ConfigureOnline(SessionOptions opt)
        {
            if (opt != null && ScriptArg) opt.ScriptedInput = AutoScript;
            if (opt == null || opt.Role != NetRole.Host || App.Lobby == null || !App.Lobby.State.Pvp) return;
            if (!PvpDuel.IsArena(opt.Map)) return;
            opt.Hp2Pvp = true;
            opt.AutoSaves = false;
            opt.SelectedSlot = -1;
        }

        /// <summary>Automation (-pvpscript, standalone loopback runs): every local player charges and casts in a loop
        /// (Harry 72 of every 110 ticks, Ron 20 of every 150) — on a guest the frames travel to the host as its input.</summary>
        public static bool ScriptArg => Array.Exists(Environment.GetCommandLineArgs(), a => string.Equals(a, "-pvpscript", StringComparison.OrdinalIgnoreCase));

        public static PlayerInputFrame? AutoScript(int tick, int slot)
        {
            int period = slot == 0 ? 110 : 150, hold = slot == 0 ? 72 : 20;
            int t = tick % period;
            if (t >= hold) return PlayerInputFrame.Neutral;
            return new PlayerInputFrame { Buttons = PlayerButtons.AltFire, Pressed = t == 0 ? PlayerButtons.AltFire : default(PlayerButtons) };
        }

        PvpDuelDirector.EPhase _loggedPhase = (PvpDuelDirector.EPhase)255;

        /// <summary>The PvP referee of the running session (host / offline), or null.</summary>
        public static PvpDuelDirector DirectorOf(GameSession s) =>
            s != null && s.Options != null && s.Options.Hp2Pvp && s.Role != NetRole.Client && s.Sim is Hp2Simulation sim ? PvpDuel.Find(sim.World) : null;

        void Update()
        {
            if (App == null) return;
            var d = DirectorOf(App.Session);
            if (d != null && d.Phase != _loggedPhase)
            {
                _loggedPhase = d.Phase;
                Debug.Log($"[Pvp] {App.Session.Options.Map} tick {App.Session.Sim?.Tick}: {d.Phase} {Hp2PvpHud.ResultText(d)} health Harry {d.HealthHarry} Ron {d.HealthRon}");
            }
            if (d == null) _loggedPhase = (PvpDuelDirector.EPhase)255;
            if (d == null || d.Phase != PvpDuelDirector.EPhase.Done || d.TimeOver < PvpDuelDirector.EndDelay + ResultsSeconds) return;
            Returns++;
            Debug.Log($"[Pvp] {App.Session.Options.Map}: {Hp2PvpHud.ResultText(d)} (hits taken Harry {d.HitsHarry}, Ron {d.HitsRon}); returning");
            if (App.Session.Role == NetRole.Host && App.Lobby != null && App.Lobby.IsHost) App.Lobby.BackToLobby();
            else
            {
                // Local: back to the local arena picker (its Back: HP2's Local co-op start screen).
                App.Ui.LeaveSession?.Invoke();
                App.Ui.ShowPvp();
            }
        }
    }
}
