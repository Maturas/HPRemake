using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2.hgame;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Unreal.Formats.Core;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Experimental PvP duel (H2.11, not the original; docs/milestones/H2.11.md) in Unity: the HP2 main page's "PvP duel"
    /// entry, the PvP page, a local split-screen duel on Duel01 to a winner with the results and the return to the PvP page,
    /// and an online duel through the lobby (host = Harry with scripted input, guest = Ron on its own pad, in-process
    /// loopback) to a winner and back to the lobby. Muted (tests auto-muted), capture mode (no window), screenshots and logs
    /// to work\logs\unity\hp2pvp\.
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Pvp
    /// </summary>
    public sealed class Hp2PvpPlayModeTests
    {
        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();
        string _dir;

        static string OutDir(string name)
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2pvp", name);
            Directory.CreateDirectory(d);
            foreach (var f in Directory.GetFiles(d, "*.png")) File.Delete(f);
            return d;
        }

        [TearDown]
        public void TearDown()
        {
            if (_dir != null) File.WriteAllText(Path.Combine(_dir, "run.log"), _log.ToString());
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            _log.Clear();
        }

        Gamepad Pad(string name)
        {
            var p = InputSystem.AddDevice<Gamepad>(name);
            _devices.Add(p);
            return p;
        }

        void Note(string s)
        {
            _log.AppendLine(s);
            Debug.Log("[Hp2Pvp] " + s);
        }

        static void Click(Button b)
        {
            using var ev = NavigationSubmitEvent.GetPooled();
            ev.target = b;
            b.SendEvent(ev);
        }

        void Shot(GameSession s, GameUi ui, string name)
        {
            s.Runner.ResetInterpolation();
            var png = s.CapturePng(ui.UiTexture);
            File.WriteAllBytes(Path.Combine(_dir, $"{name}_t{s.Sim.Tick}.png"), png);
            Note($"shot {name} at {s.Sim.Tick}");
        }

        /// <summary>Harry (slot 0): from the duel's start charge 1.2 s and release every 110 ticks.</summary>
        static PlayerInputFrame? HarryCasts(int tick, PvpDuelDirector d, ref int start)
        {
            if (d == null) return PlayerInputFrame.Neutral;
            if (start < 0 && d.Phase == PvpDuelDirector.EPhase.Dueling) start = tick;
            if (start < 0 || d.Phase != PvpDuelDirector.EPhase.Dueling) return PlayerInputFrame.Neutral;
            int t = (tick - start - 30) % 110;
            if (tick - start < 30 || t >= 72) return PlayerInputFrame.Neutral;
            var f = new PlayerInputFrame { Buttons = PlayerButtons.AltFire };
            if (t == 0) f.Pressed = PlayerButtons.AltFire;
            return f;
        }

        /// <summary>
        /// Owner feedback 2026-11-19 (1): no PvP from single player (HP2 main page, start screen extras); HP2's Local co-op
        /// start screen → "PvP duel" → the local arena picker → split-screen on Duel01: two local players (two views), Ron on
        /// the duellist's spot, Harry's casts (scripted) and Ron's Mimblewimbles (scripted) land; (2) each view shows its own
        /// health bar and the rival's; Harry wins; the result banner; (3) the session ends and the arena picker comes back,
        /// its Back leading to the Local co-op start screen.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Local_SplitScreenDuelToAWinnerAndBackToThePvpPage()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            _dir = OutDir("local");
            TempSettings();
            var app = new GameObject("HP2 PvP app").AddComponent<GameApp>();
            _cleanup.Add(app);
            app.CaptureOverride = true;
            yield return Frames(3);
            Pad("hp2pvp_pad1"); Pad("hp2pvp_pad2");
            Assert.That(app.Hp2Menu.OpenMain(1), "HP2 main page");
            Assert.That(app.Hp2Menu.ButtonIds, Does.Not.Contain("remake-pvp"), "(1) no PvP on the single-player main page");
            app.Hp2Menu.Close();
            app.Ui.ShowStart("hp2pc", 1);
            yield return Frames(2);
            Assert.That(app.Ui.Root.Q<Button>("launcher-pvp"), Is.Null, "(1) no PvP tile for single player");
            Assert.That(app.Ui.Root.Q<Button>("launcher-extra-pvp"), Is.Null, "(1) no PvP extras tile");
            app.Ui.ShowStart("hp2pc", 2);
            yield return Frames(2);
            var tile = app.Ui.Root.Q<Button>("launcher-pvp");
            Assert.That(tile, Is.Not.Null, "(1) the Local co-op start screen offers the PvP duel");
            Click(tile);
            yield return Frames(2);
            Assert.That(app.Ui.CurrentPage, Is.EqualTo(GameUi.PvpPage));
            Assert.That(app.Ui.Root.Q<Button>("pvp-host"), Is.Null, "online PvP is the lobby's mode, not on the local page");
            Assert.That(app.Ui.Root.Q<Button>("pvp-join"), Is.Null);
            foreach (var a in PvpDuel.Arenas) Assert.That(app.Ui.Root.Q<Button>("pvp-arena-" + a), Is.Not.Null, a);
            Assert.That(app.Ui.Root.Q<Button>("pvp-arena-Arena"), Is.Null, "L61 (FB1119): the Draco Arena is not offered");
            Click(app.Ui.Root.Q<Button>("pvp-arena-Duel01"));
            app.Pvp.ResultsSeconds = 2f;
            Click(app.Ui.Root.Q<Button>("pvp-local"));
            yield return Frames(2);
            var s = app.Session;
            Assert.That(s?.Hp2Sim, Is.Not.Null, "the arena session");
            Assert.That(s.Options.Hp2Pvp && s.Options.Map == "Duel01");
            Assert.That(s.Locals.Players.Count, Is.EqualTo(2), "two local players (split screen)");
            var d = PvpFlow.DirectorOf(s);
            Assert.That(d, Is.Not.Null);
            int start = -1;
            s.Options.ScriptedInput = (tick, slot) =>
            {
                if (slot == 0) return HarryCasts(tick, d, ref start);
                // Ron: Mimblewimble (d-pad up), then a short cast now and then.
                if (start < 0) return PlayerInputFrame.Neutral;
                int t = tick - start;
                if (t >= 5 && t < 9) return new PlayerInputFrame { Buttons = PlayerButtons.DuelMimblewimble, Pressed = t == 5 ? PlayerButtons.DuelMimblewimble : default(PlayerButtons) };
                int r = (t - 40) % 150;
                if (t >= 40 && r < 20) return new PlayerInputFrame { Buttons = PlayerButtons.AltFire, Pressed = r == 0 ? PlayerButtons.AltFire : default(PlayerButtons) };
                return PlayerInputFrame.Neutral;
            };
            s.Runner.AutoRun = false;
            var shots = new Dictionary<string, bool>();
            bool ronCast = false, harryHit = false, duellistShown = false, ronBowed = false, ronAway = false, bars0 = false, bars1 = false;
            for (int k = 0; k < 4000 && app.Session == s; k++)
            {
                s.Runner.StepOnce();
                var h0 = s.Hp2Sim.Host.PawnOf(0) as harry;
                var h1 = s.Hp2Sim.Host.PawnOf(1) as harry;
                if (h1?.HarryAnimChannel != null && h1.HarryAnimChannel.IsInState("stateDuelingCast")) ronCast = true;
                if (d.HitsHarry > 0) harryHit = true;
                // L62 (FB1119): no NPC duellist is ever drawn; Ron is the opponent from the start of the intro and bows.
                foreach (var a in s.Hp2Sim.World.Actors) if (a is Duellist du && !du.bDeleteMe && !du.bHidden) duellistShown = true;
                if (d.Phase < PvpDuelDirector.EPhase.Dueling && h1 != null && s.Sim.Tick > 5)
                {
                    if (Mathf.Abs(h1.Location.X - d.DuellistSpot.X) > 2f || Mathf.Abs(h1.Location.Y - d.DuellistSpot.Y) > 2f || h1.bHidden) ronAway = true;
                    if (h1.AnimSequence == "Bow") ronBowed = true;
                }
                string intro = d.Phase < PvpDuelDirector.EPhase.Dueling && s.Sim.Tick == 150 ? "l62_intro"
                             : d.Phase < PvpDuelDirector.EPhase.Dueling && h1 != null && h1.AnimSequence == "Bow" && h1.AnimFrame > 0.4f ? "l62_ron_bow" : null;
                if (intro != null && !shots.ContainsKey(intro))
                {
                    shots[intro] = true;
                    yield return Frames(2);
                    if (app.Session == s) Shot(s, app.Ui, intro);
                    Note($"{intro}: phase {d.Phase} Harry {h0?.Location} | Ron {h1?.Location} yaw {h1?.Rotation.Yaw} anim {h1?.AnimSequence} {h1?.AnimFrame:0.00} hidden {h1?.bHidden} | duellist spot {d.DuellistSpot}");
                }
                string key = d.Phase == PvpDuelDirector.EPhase.Dueling && s.Sim.Tick - start == 60 ? "duel_start"
                           : d.Phase == PvpDuelDirector.EPhase.Dueling && h0?.HarryAnimChannel != null && h0.HarryAnimChannel.IsInState("stateCasting") && d.TimeDueling > 3f ? "duel_charging"
                           : d.Phase == PvpDuelDirector.EPhase.Over ? "result" : null;
                if (key != null && !shots.ContainsKey(key))
                {
                    shots[key] = true;
                    yield return Frames(2);
                    if (app.Session == s) Shot(s, app.Ui, key);
                    Note($"{key}: Harry {h0?.Location} health {h0?.GetHealthCount()} | Ron {h1?.Location} health {h1?.GetHealthCount()} mesh {h1?.Mesh.Path}");
                }
                if (k % 4 == 0)
                {
                    yield return null;
                    // (2) each split-screen view: its own health bar and the rival's, also after the status group fades.
                    if (app.Session == s && d.Phase == PvpDuelDirector.EPhase.Dueling && d.TimeDueling > 4f)
                    {
                        if (BothBars(s.Hud?.FrameOf(0))) bars0 = true;
                        if (BothBars(s.Hud?.FrameOf(1))) bars1 = true;
                    }
                }
                if (d.Phase == PvpDuelDirector.EPhase.Done) { s.Runner.AutoRun = true; break; }
            }
            Note($"(2) both health bars: Harry's view {bars0}, Ron's view {bars1}");
            Assert.That(bars0, "(2) Harry's view shows his own health bar and Ron's");
            Assert.That(bars1, "(2) Ron's view shows his own health bar and Harry's");
            Note($"phase {d.Phase} winner {d.Winner} hits taken {d.HitsHarry}/{d.HitsRon} casts {d.CastsHarry}/{d.CastsRon} result '{Hp2PvpHud.ResultText(d)}' step errors {s.Hp2Sim.StepErrors}");
            Note($"L62: duellist ever drawn {duellistShown}, Ron away from the spot in the intro {ronAway}, Ron bowed {ronBowed}");
            Assert.That(duellistShown, Is.False, "L62: no NPC duellist");
            Assert.That(ronAway, Is.False, "L62: Ron stands as the opponent through the intro");
            Assert.That(ronBowed, "L62: Ron plays the bow");
            Assert.That(d.Winner, Is.EqualTo(0), "Harry wins");
            Assert.That(Hp2PvpHud.ResultText(d), Is.EqualTo("Harry wins!"));
            Assert.That(ronCast, "Ron casts with his own input");
            Assert.That(harryHit, "Ron's spell hit Harry");
            Assert.That(s.Hp2Sim.StepErrors, Is.EqualTo(0));
            yield return Until(() => app.Session == null && app.Ui.CurrentPage == GameUi.PvpPage, 20f);
            Assert.That(app.Pvp.Returns, Is.EqualTo(1));
            Assert.That(app.Ui.CurrentPage, Is.EqualTo(GameUi.PvpPage), "(3) back to the local arena picker");
            Click(app.Ui.Root.Q<Button>("pvp-back"));
            yield return Frames(2);
            Assert.That(app.Ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage), "the picker's Back: the Local co-op start screen");
            Assert.That(app.Ui.Root.Q<Button>("launcher-pvp"), Is.Not.Null);
        }

        /// <summary>A HUD frame with the player's own health bar (HP2's health group art) and the rival's duellist bar.</summary>
        static bool BothBars(CanvasFrame f) =>
            f != null && f.Items.Any(i => i.Texture?.IndexOf("EnemyHealthWizard", System.StringComparison.OrdinalIgnoreCase) >= 0)
                      && f.Items.Any(i => i.Texture?.IndexOf("HP2HealthBorder", System.StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>
        /// Online (in-process loopback, two lobbies): the host chooses Duel03 on the PvP page path (PvpFlow.HostOnline), the
        /// guest joins, Start: the host's session is PvP, the guest is Ron (slot 1) and casts with its pad (right trigger),
        /// Harry (scripted on the host) wins; the guest's HUD canvas from the host shows the rival bar and the result; the
        /// host takes everyone back to the lobby.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Online_HostAndGuestDuelToAWinnerAndBackToTheLobby()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            _dir = OutDir("online");
            using var input = new BackgroundInputScope();
            TempSettings();
            var app = new GameObject("HP2 PvP host app").AddComponent<GameApp>();
            _cleanup.Add(app);
            app.CaptureOverride = true;
            yield return Frames(3);
            ushort port = RandomPort();
            app.Pvp.ResultsSeconds = 3f;
            // (1) The normal online co-op host lobby (launcher → Online co-op → Host lobby) in story mode, then the mode row
            // switched to PvP and the arena picked in the lobby.
            app.HostLobby(port, false, GameId.HP2);
            yield return Frames(2);
            Assert.That(app.Lobby.IsHost && !app.Lobby.State.Pvp && app.Lobby.State.Map == "PrivetDr", app.Lobby.Notice);
            Assert.That(app.Ui.CurrentPage, Is.EqualTo(GameUi.LobbyPage));
            Assert.That(app.Ui.Root.Q("lobby-mode"), Is.Not.Null, "(1) the HP2 host lobby has the mode choice");
            Assert.That(app.Ui.Root.Q("lobby-arena-Duel03"), Is.Null, "story mode: no arena picker");
            app.Lobby.SetPvp(true);   // the mode row's change
            yield return Frames(2);
            Assert.That(app.Lobby.State.Pvp && app.Lobby.State.Map == PvpDuel.Arenas[0]);
            Assert.That(app.Ui.Root.Q("lobby-level"), Is.Null, "PvP mode: no story level row");
            var arenaButton = app.Ui.Root.Q<Button>("lobby-arena-Duel03");
            Assert.That(arenaButton, Is.Not.Null, "(1) the arena picker in the lobby");
            Click(arenaButton);
            yield return Frames(2);
            Assert.That(app.Lobby.State.Map, Is.EqualTo("Duel03"));
            var hostPad = Pad("hp2pvp_host_pad");
            PvpDuelDirector d = null;
            int start = -1;
            var configure = app.Lobby.ConfigureSession;
            app.Lobby.ConfigureSession = o =>
            {
                configure?.Invoke(o);
                o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { hostPad }; o.CaptureMode = true;
                o.ScriptedInput = (tick, slot) => slot != 0 ? null : HarryCasts(tick, d, ref start);
            };
            var guestPad = Pad("hp2pvp_guest_pad");
            var client = NetLobby.Create();
            _cleanup.Add(client);
            client.LocalName = "Ron's player";
            client.ConfigureSession = o => { o.AutoJoinKeyboard = false; o.JoinGamepads = new[] { guestPad }; o.CaptureMode = true; };
            Assert.That(client.Join("127.0.0.1", port), client.Notice);
            yield return Until(() => client.Phase == LobbyPhase.Lobby && client.State.Members.Length == 2, 15f);
            Assert.That(client.State.Map, Is.EqualTo("Duel03"));
            Assert.That(client.State.Pvp, "(1) the guest sees the PvP mode");
            Click(app.Ui.Root.Q<Button>("lobby-start"));
            yield return Until(() => app.Session?.Hp2Sim != null && app.Session.Hp2Sim.Host.HasPlayer(1), 90f);
            var s = app.Session;
            Assert.That(s.Options.Hp2Pvp, "the host's arena session is a PvP duel");
            d = PvpFlow.DirectorOf(s);
            Assert.That(d, Is.Not.Null);
            yield return Until(() => d.Phase == PvpDuelDirector.EPhase.Dueling, 60f);
            Assert.That(d.Phase, Is.EqualTo(PvpDuelDirector.EPhase.Dueling), "the duel starts with both players");
            var ron = s.Hp2Sim.Host.PawnOf(1) as harry;
            Assert.That(ron.PvpRival, Is.SameAs(s.Hp2Sim.Host.PawnOf(0)));
            Assert.That(client.Session.Locals.Players[0].Slot, Is.EqualTo(1), "the guest plays slot 1 (Ron)");
            // The guest casts: right trigger held, then released.
            bool ronCast = false, guestBars = false, guestResult = false, hostBars = false;
            InputSystem.QueueStateEvent(guestPad, new GamepadState { rightTrigger = 1f });
            float until = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < until) { if (ron.HarryAnimChannel != null && ron.HarryAnimChannel.IsInState("stateCasting")) ronCast = true; yield return null; }
            InputSystem.QueueStateEvent(guestPad, default(GamepadState));
            until = Time.realtimeSinceStartup + 2f;
            while (Time.realtimeSinceStartup < until) { if (ron.HarryAnimChannel != null && ron.HarryAnimChannel.IsInState("stateDuelingCast")) ronCast = true; yield return null; }
            Note($"guest cast seen {ronCast}, casts by Ron {d.CastsRon}");
            bool shotDuel = false;
            float end = Time.realtimeSinceStartup + 120f;
            while (Time.realtimeSinceStartup < end && d.Phase < PvpDuelDirector.EPhase.Done)
            {
                if (d.Phase == PvpDuelDirector.EPhase.Dueling && d.TimeDueling > 4f)
                {
                    if (BothBars(client.Session?.Hud?.FrameOf(1))) guestBars = true;
                    if (BothBars(s.Hud?.FrameOf(0))) hostBars = true;
                }
                if (!shotDuel && d.TimeDueling > 4f) { shotDuel = true; Shot(s, app.Ui, "host_duel"); }
                yield return null;
            }
            float shown = Time.realtimeSinceStartup + 2f;
            while (Time.realtimeSinceStartup < shown)
            {
                var gf = client.Session?.Hud?.FrameOf(1);
                if (gf != null && gf.Items.Any(i => i.Texture != null && i.Texture.IndexOf("HugeInk", System.StringComparison.OrdinalIgnoreCase) >= 0)) guestResult = true;
                yield return null;
            }
            if (app.Session == s) Shot(s, app.Ui, "host_result");
            Note($"phase {d.Phase} winner {d.Winner} hits taken {d.HitsHarry}/{d.HitsRon} casts {d.CastsHarry}/{d.CastsRon} guest health bars {guestBars} guest result {guestResult} step errors {s.Hp2Sim.StepErrors}");
            Assert.That(ronCast || d.CastsRon > 0, "the guest's pad casts Ron's spell on the host");
            Assert.That(d.Winner, Is.EqualTo(0), "Harry wins");
            Assert.That(guestBars, "(2) the guest's HUD shows both health bars after the normal status display would fade");
            Assert.That(hostBars, "(2) the host's HUD shows both health bars");
            Assert.That(guestResult, "the guest's HUD shows the result banner");
            yield return Until(() => app.Lobby.Phase == LobbyPhase.Lobby && client.Phase == LobbyPhase.Lobby, 30f);
            Assert.That(app.Pvp.Returns, Is.EqualTo(1));
            Assert.That(client.Phase, Is.EqualTo(LobbyPhase.Lobby), "the guest is back in the lobby");
            Assert.That(app.Session, Is.Null.Or.Not.SameAs(s));
            // (3) Back in the duelling lobby: still PvP mode; the host picks another arena and starts the next round.
            yield return Frames(2);
            Assert.That(app.Lobby.State.Pvp && client.State.Pvp, "(3) the lobby stays in PvP mode");
            Assert.That(app.Ui.CurrentPage, Is.EqualTo(GameUi.LobbyPage));
            Click(app.Ui.Root.Q<Button>("lobby-arena-Duel05"));
            yield return Until(() => client.State.Map == "Duel05", 10f);
            Assert.That(client.State.Map, Is.EqualTo("Duel05"), "(3) the guest sees the new arena");
            Shot2(app.Ui, "host_lobby_round2");
            d = null; start = -1;
            Click(app.Ui.Root.Q<Button>("lobby-start"));
            yield return Until(() => app.Session?.Hp2Sim != null && app.Session != s && app.Session.Hp2Sim.Host.HasPlayer(1), 90f);
            var s2 = app.Session;
            Assert.That(s2.Options.Map == "Duel05" && s2.Options.Hp2Pvp, "(3) the second round is a PvP duel in the new arena");
            d = PvpFlow.DirectorOf(s2);
            yield return Until(() => d.Phase == PvpDuelDirector.EPhase.Dueling, 60f);
            Assert.That(d.Phase, Is.EqualTo(PvpDuelDirector.EPhase.Dueling), "round 2 starts");
            Note($"round 2: {s2.Options.Map} phase {d.Phase}");
        }

        void Shot2(GameUi ui, string name)
        {
            var tex = ui.UiTexture;
            if (tex == null) return;
            var prev = RenderTexture.active;
            RenderTexture.active = tex;
            var t = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(_dir, name + ".png"), t.EncodeToPNG());
            Object.Destroy(t);
            Note("shot " + name);
        }
    }
}
