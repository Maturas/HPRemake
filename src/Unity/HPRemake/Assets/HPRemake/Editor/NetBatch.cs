using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HPRemake.Simulation;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace HPRemake.EditorTools
{
    /// <summary>
    /// The test that would have caught the two-machine join failure (docs/specs/net-lobby.md §4): two real player
    /// processes of the built game, the client joining through this machine's **LAN address** (not 127.0.0.1),
    ///   (a) before the host enters a level (lobby → Start), and (b) after (late join into the running level),
    /// plus (c) a join to a port nobody listens on, which must end on the join page with a reason and no level.
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.NetBatch.LanJoin -quit
    ///     [-netExe path\HPRemake.exe]   (default work\build\m3\HPRemake.exe — build it first: M3Batch.BuildPlayer)
    ///     [-netMap Lev4_Sneak]          (the host's level; default Lev_Tut3; other maps log to work\logs\net\lanjoin_&lt;map&gt;)
    /// The players run with -batchmode: no window at all, so no focus is taken and no cursor is touched; they quit by
    /// themselves (-exitafter). Evidence: work\logs\net\lanjoin\ (status logs, player logs, lanjoin.txt). Exit code 0 = pass.
    /// </summary>
    public static class NetBatch
    {
        [MenuItem("HP Remake/Net: LAN join test (two player processes)")]
        public static void LanJoin()
        {
            string repo = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "..", "..", ".."));
            var args = Environment.GetCommandLineArgs();
            string exe = null;
            for (int i = 0; i + 1 < args.Length; i++) if (args[i].Equals("-netExe", StringComparison.OrdinalIgnoreCase)) exe = args[i + 1];
            exe ??= Path.Combine(repo, "work", "build", "m3", "HPRemake.exe");
            // -netMap <map>: the level the host starts (default Lev_Tut3; M4.4 asks for an online check on Lev4_Sneak).
            string map = "Lev_Tut3";
            for (int i = 0; i + 1 < args.Length; i++) if (args[i].Equals("-netMap", StringComparison.OrdinalIgnoreCase)) map = args[i + 1];
            // -netOnly ae: run only these scenarios (letters a–e; cheap re-checks), logged to …\lanjoin_only_<letters>.
            string only = null;
            for (int i = 0; i + 1 < args.Length; i++) if (args[i].Equals("-netOnly", StringComparison.OrdinalIgnoreCase)) only = args[i + 1].ToLowerInvariant();
            bool Run(char s) => only == null || only.IndexOf(s) >= 0;
            string dir = Path.Combine(repo, "work", "logs", "net", map.Equals("Lev_Tut3", StringComparison.OrdinalIgnoreCase) ? "lanjoin" : "lanjoin_" + map);
            if (only != null) dir += "_only_" + only;
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
            var report = new StringBuilder();
            var failures = new List<string>();
            void Check(bool ok, string what) { report.AppendLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) failures.Add(what); }

            if (!File.Exists(exe)) { Finish(dir, report.AppendLine("no player build at " + exe), new List<string> { "player build missing" }); return; }
            var ips = NetAddress.LocalAddresses();
            string ip = ips.FirstOrDefault();
            report.AppendLine($"player {exe}, map {map}");
            report.AppendLine($"LAN addresses: {string.Join(", ", ips)}");
            Check(ip != null, "this machine has a LAN address to join through (not 127.0.0.1)");
            ip ??= "127.0.0.1";
            int port = 7000 + new Random().Next(2000);

            // (a) the client joins the lobby, the host starts 14 s in.
            if (Run('a'))
            {
                string h = Path.Combine(dir, "a_host"), c = Path.Combine(dir, "a_client");
                var host = Launch(exe, $"-hostlobby {port} -map {map} -lobbystart 14 -autoinput 1 -exitafter 44 -capture -screenshot \"{h}.png\" -shotat 11,32 -statuslog \"{h}.csv\" -logFile \"{h}.log\"");
                System.Threading.Thread.Sleep(5000);
                var client = Launch(exe, $"-join {ip}:{port} -ready -autoinput 1 -exitafter 38 -capture -screenshot \"{c}.png\" -shotat 6,27 -statuslog \"{c}.csv\" -logFile \"{c}.log\"");
                Wait(host, client);
                var hl = Lines(h + ".csv"); var cl = Lines(c + ".csv");
                Check(cl.Any(l => l.Contains(",Lobby,Lobby,") && l.Contains("members=2")), "(a) the client sat in the lobby with 2 members before the start");
                Check(hl.Any(l => l.Contains(",Lobby,Lobby,") && l.Contains("members=2")), "(a) the host's lobby showed 2 members");
                // (a) crosses the level's arrival cut scene without skipping (co-op C1/C2: the client's Harry is hidden and
                // frozen while player 1 is in the cut scene, placed beside him after it): no movement check here.
                CheckInGame("(a)", hl, cl, Check, clientLocals: 1, moveSlots: new int[0]);
                var hostWithA = hl.Where(l => l.Contains(",Host,") && l.Contains("1 client(s)")).ToList();
                Check(hostWithA.Any(l => l.Contains("cut=1")), "(a) the session crossed a cut scene with the client in (C1/C2 scenario)");
            }
            port++;
            // (b) late join: the host is already in the level.
            if (Run('b'))
            {
                string h = Path.Combine(dir, "b_host"), c = Path.Combine(dir, "b_client");
                // The host skips cut scenes (-autoskipcuts, host only) and its player stands still (-autoidle: a running
                // player 1 walks into Lev_Tut3's lesson, a player-1-only section in which players 2/3 get no input by
                // design), so the late joiners get free play: three players (the client brings two virtual pads).
                var host = Launch(exe, $"-host {port} -map {map} -autoinput 1 -autoidle -autoskipcuts -exitafter 44 -statuslog \"{h}.csv\" -logFile \"{h}.log\"");
                System.Threading.Thread.Sleep(14000);
                var client = Launch(exe, $"-join {ip}:{port} -autoinput 2 -exitafter 28 -statuslog \"{c}.csv\" -logFile \"{c}.log\"");
                Wait(host, client);
                var hl = Lines(h + ".csv"); var cl = Lines(c + ".csv");
                Check(hl.Any(l => l.Contains(",Host,") && !l.Contains("1 client(s)")), "(b) the host was in the level alone first");
                CheckInGame("(b)", hl, cl, Check, clientLocals: 2, moveSlots: new[] { 1, 2 });
            }
            port++;
            // (d) late join during player 1's lesson (co-op: the joiner spectates — hidden, no input — and is released
            // after it). The host's player runs (autoinput) into Lev_Tut3's lesson trigger; cut scenes skipped.
            if (Run('d'))
            {
                string h = Path.Combine(dir, "d_host"), c = Path.Combine(dir, "d_client");
                var host = Launch(exe, $"-host {port} -map {map} -autoinput 1 -autoskipcuts -exitafter 50 -statuslog \"{h}.csv\" -logFile \"{h}.log\"");
                System.Threading.Thread.Sleep(20000);
                var client = Launch(exe, $"-join {ip}:{port} -autoinput 1 -exitafter 28 -statuslog \"{c}.csv\" -logFile \"{c}.log\"");
                Wait(host, client);
                var hl = Lines(h + ".csv");
                var with = hl.Where(l => l.Contains(",Host,") && l.Contains("1 client(s)") && Slot(l, 1) != null).ToList();
                var solo = with.Where(l => l.Contains("solo=1")).ToList();
                var visibleFrozen = solo.Where(l => !Regex.IsMatch(l, @"slot1:\([^)]* H\)")).ToList();
                Check(with.Count > 10, $"(d) the joiner is in the level ({with.Count} host lines)");
                Check(visibleFrozen.Count == 0, $"(d) during player 1's solo section the joiner is hidden (lines with solo=1: {solo.Count}, joiner visible in {visibleFrozen.Count})");
                if (solo.Count == 0) Debug.Log("[LanJoin] (d) player 1 never entered a solo section while the client was in (no lesson reached)");
            }
            port++;
            // (e) M4.7 latency: late join with client-side prediction over a simulated bad link (Unity Transport's simulator
            // on both ends' sent packets: 50 ± 15 ms each way = 100 ms round trip, 5 % loss each way). The client's pad walks stop-and-go
            // (-autostopgo) so walks start from rest; the host's player stands, cut scenes skipped. Prediction is host-ruled
            // (1e413a0): the host runs with -predict on (its OnlinePrediction setting), the client follows the snapshot flag.
            if (Run('e'))
            {
                string h = Path.Combine(dir, "e_host"), c = Path.Combine(dir, "e_client");
                var host = Launch(exe, $"-host {port} -map {map} -autoinput 1 -autoidle -autoskipcuts -predict on -netsim 50,15,5 -exitafter 52 -statuslog \"{h}.csv\" -logFile \"{h}.log\"");
                System.Threading.Thread.Sleep(14000);
                var client = Launch(exe, $"-join {ip}:{port} -autoinput 1 -autostopgo -netsim 50,15,5 -exitafter 34 -statuslog \"{c}.csv\" -logFile \"{c}.log\"");
                Wait(host, client);
                var hl = Lines(h + ".csv"); var cl = Lines(c + ".csv");
                CheckInGame("(e)", hl, cl, Check, clientLocals: 1, moveSlots: new[] { 1 });
                CheckPrediction("(e)", hl, cl, Check);
            }
            port++;
            // (c) nobody listens: the join page with the reason, no level.
            if (Run('c'))
            {
                string c = Path.Combine(dir, "c_client");
                var client = Launch(exe, $"-join {ip}:{port} -autoinput 1 -exitafter 24 -capture -screenshot \"{c}.png\" -shotat 5 -statuslog \"{c}.csv\" -logFile \"{c}.log\"");
                Wait(client);
                var cl = Lines(c + ".csv");
                string last = cl.LastOrDefault() ?? "";
                Check(!cl.Any(l => l.Contains(",Client,")), "(c) a failed join never starts a session");
                Check(last.Contains(",Lobby,Idle,") && last.Contains("no answer") && last.Contains("page=Join online co-op"), "(c) back on the join page with the reason: " + last);
            }
            // No script errors in any player (the Unity 6.5 text generator threw in every frame before UiPanels).
            foreach (var log in Directory.GetFiles(dir, "*.log"))
            {
                int ex = File.ReadAllLines(log).Count(l => l.Contains("Exception"));
                Check(ex == 0, $"{Path.GetFileName(log)}: no exceptions in the player log ({ex})");
            }
            if (Run('a')) Check(File.Exists(Path.Combine(dir, "a_host_11s.png")) && File.Exists(Path.Combine(dir, "a_client_6s.png")), "lobby screenshots written (a_host_11s.png, a_client_6s.png)");
            Finish(dir, report, failures);
        }

        /// <summary>
        /// O2 (hp2net): HP2 online co-op with two real player processes (batchmode: no window, muted, loopback). Each
        /// scenario hosts through the lobby (-hostlobby -game hp2), the guest joins and readies, both run virtual pads
        /// (-autoinput: forward with jumps), the host skips player 1's scenes (-autoskipcuts). Per level epoch (a travel or
        /// a reload starts a new one) the guest's Harry must move on the host and the guest's view of both Harrys must match
        /// the host's at the same tick. (a) story start PrivetDr, then a hub travel; (b) Ch1Rictusempra: the guest's death,
        /// player 1's death, a checkpoint reload; (c) Duel01: the guest spectates player 1's duel.
        ///   Unity -batchmode -projectPath … -executeMethod HPRemake.EditorTools.NetBatch.Hp2Coop -quit [-netExe …] [-netOnly abc]
        /// Results: work\logs\net\hp2coop\hp2coop.txt.
        /// </summary>
        public static void Hp2Coop()
        {
            string repo = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "..", "..", ".."));
            var args = Environment.GetCommandLineArgs();
            string exe = null, only = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i].Equals("-netExe", StringComparison.OrdinalIgnoreCase)) exe = args[i + 1];
                if (args[i].Equals("-netOnly", StringComparison.OrdinalIgnoreCase)) only = args[i + 1].ToLowerInvariant();
            }
            exe ??= Path.Combine(repo, "work", "build", "hp2net", "HPRemake.exe");
            bool Run(char s) => only == null || only.IndexOf(s) >= 0;
            string dir = Path.Combine(repo, "work", "logs", "net", "hp2coop" + (only != null ? "_only_" + only : ""));
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
            var report = new StringBuilder();
            var failures = new List<string>();
            void Check(bool ok, string what) { report.AppendLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) failures.Add(what); }
            if (!File.Exists(exe)) { Finish(dir, report.AppendLine("no player build at " + exe), new List<string> { "player build missing" }, "hp2coop.txt"); return; }
            report.AppendLine($"player {exe}");
            int port = 7000 + new Random().Next(2000);

            (List<string> hl, List<string> cl) Pair(string tag, string map, string hostExtra, float hostExit, string guestExtra = "")
            {
                var (hl, cls) = Party(tag, map, hostExtra, hostExit, 1, guestExtra);
                return (hl, cls[0]);
            }

            // O2 round 2: a host and 1-2 guest processes (guest k: slot k, files <tag>_guest / <tag>_guest2)
            (List<string> hl, List<List<string>> cls) Party(string tag, string map, string hostExtra, float hostExit, int guests, string guestExtra = "")
            {
                string h = Path.Combine(dir, tag + "_host");
                Directory.CreateDirectory(h + "_saves");
                var host = Launch(exe, $"-hostlobby {port} -game hp2 -map {map} -lobbystart {(guests > 1 ? 14 : 10)} -autoinput 1 -autoskipcuts {hostExtra} -exitafter {hostExit.ToString(CultureInfo.InvariantCulture)} " +
                                       $"-savedir \"{h}_saves\" -statuslog \"{h}.csv\" -logFile \"{h}.log\"");
                var procs = new List<Process> { host };
                var files = new List<string>();
                for (int g = 0; g < guests; g++)
                {
                    System.Threading.Thread.Sleep(g == 0 ? 4000 : 2500);
                    string c = Path.Combine(dir, tag + "_guest" + (g == 0 ? "" : (g + 1).ToString()));
                    Directory.CreateDirectory(c + "_saves");
                    procs.Add(Launch(exe, $"-join 127.0.0.1:{port} -ready -autoinput 1 {guestExtra} -exitafter {(hostExit - 6f - 2.5f * g).ToString(CultureInfo.InvariantCulture)} " +
                                          $"-savedir \"{c}_saves\" -statuslog \"{c}.csv\" -logFile \"{c}.log\""));
                    files.Add(c + ".csv");
                }
                Wait((int)(hostExit * 1000) + 60000, procs.ToArray());
                port++;
                return (Lines(h + ".csv"), files.Select(Lines).ToList());
            }

            if (Run('a'))
            {
                var (hl, cl) = Pair("a", "PrivetDr", "-travelafter 80 Grandstaircase_hub", 140f);
                Check(cl.Any(l => l.Contains(",Lobby,Lobby,") && l.Contains("members=2")), "(a) the guest sat in the HP2 lobby with the host");
                Check(cl.Any(l => l.Contains(",Client,") && l.Contains("map=PrivetDr")), "(a) the guest entered the story start (PrivetDr)");
                Check(cl.Any(l => l.Contains(",Client,") && l.Contains("map=Grandstaircase_hub")), "(a) the guest followed the hub travel to Grandstaircase_hub");
                CheckEpochs("(a)", hl, cl, Check);
            }
            if (Run('b'))
            {
                var (hl, cl) = Pair("b", "Ch1Rictusempra", "-killat 45:1,80:0 -reloadafter 115", 150f);
                var epochs = hl.Where(l => l.Contains(",Host,")).Select(l => Regex.Match(l, @"epoch=(\d+)")).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().ToList();
                Check(epochs.Count >= 4, $"(b) the guest's death, player 1's death and the reload each start a new level epoch (host epochs {string.Join(" ", epochs)})");
                CheckEpochs("(b)", hl, cl, Check);
            }
            if (Run('c'))
            {
                var (hl, cl) = Pair("c", "Duel01", "", 150f);
                var hostWith = hl.Where(l => l.Contains(",Host,") && Slot(l, 1) != null).ToList();
                var solo = hostWith.Where(l => l.Contains("solo=1")).ToList();
                Check(solo.Count > 10, $"(c) player 1's duel is a solo section while the guest is in ({solo.Count} host lines)");
                Check(solo.All(l => Regex.IsMatch(l, @"slot1:\([^)]* H\)")), "(c) the guest's Harry is hidden (spectating) during the duel");
                Check(cl.Any(l => l.Contains(",Client,") && l.Contains("solo=1")), "(c) the guest's machine knows it spectates (solo=1)");
                if (hl.Any(l => l.Contains(",Host,") && !l.Contains("map=Duel01"))) CheckEpochs("(c)", hl, cl, Check, minLines: 20);
                else report.AppendLine("note  (c) the duel did not end within the run (no level after Duel01)");
            }
            // ---- O2 round 2 (hp2net2): three players online, the broom levels online, the party's HUD counters
            if (Run('d'))
            {
                // three players: Ch1Rictusempra, guest 2's death, guest 1's death, player 1's death, a checkpoint reload
                var (hl, cls) = Party("d", "Ch1Rictusempra", "-killat 45:2,65:1,85:0 -reloadafter 110", 150f, 2);
                Check(cls[0].Any(l => l.Contains(",Lobby,Lobby,") && l.Contains("members=3")) || cls[1].Any(l => l.Contains(",Lobby,Lobby,") && l.Contains("members=3")), "(d) three members in the HP2 lobby");
                var epochs = hl.Where(l => l.Contains(",Host,")).Select(l => Regex.Match(l, @"epoch=(\d+)")).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().ToList();
                Check(epochs.Count >= 5, $"(d) each death (slots 2, 1, 0) and the reload start a new level epoch (host epochs {string.Join(" ", epochs)})");
                for (int g = 0; g < 2; g++) CheckEpochs($"(d) guest {g + 1}", hl, cls[g], Check, guestSlot: g + 1);
                // the HUD counters each slot reads (Hp2Simulation.ReadHud): the party's beans, cards, points, stars
                var hud = hl.Where(l => l.Contains(",Host,") && l.Contains("|2:")).Select(l => Regex.Match(l, @"hp2hud=([^,]*)").Groups[1].Value).Where(v => v.Length > 0).ToList();
                bool Same(string v)
                {
                    var parts = v.Split('|').Select(x => x.Substring(x.IndexOf(':') + 1).Split('/')).ToList();
                    return parts.All(x => x.Length == 7 && string.Join("/", x.Take(6)) == string.Join("/", parts[0].Take(6)));
                }
                Check(hud.Count > 10 && hud.All(Same), $"(d) every slot's HUD counters are the party's ({hud.Count} host lines; last {hud.LastOrDefault()})");
            }
            if (Run('e'))
            {
                // the broom levels: Quidditch_Intro is player 1's (the guest spectates), then a hub travel and free play
                var (hl, cl) = Pair("e", "Quidditch_Intro", "-travelafter 70 Grandstaircase_hub", 140f);
                var broom = hl.Where(l => l.Contains(",Host,") && l.Contains("map=Quidditch_Intro") && Slot(l, 1) != null).ToList();
                Check(broom.Count > 10 && broom.All(l => l.Contains("solo=1")), $"(e) Quidditch_Intro is a solo section while the guest is in ({broom.Count(l => l.Contains("solo=1"))} of {broom.Count} host lines)");
                Check(broom.All(l => Regex.IsMatch(l, @"slot1:\([^)]* H\)")), "(e) the guest's Harry is hidden (spectating) on the broom level");
                var still = broom.Select(l => Slot(l, 1)).Where(x => x != null).ToList();
                double drift = still.Count < 2 ? 0 : still.Max(x => Math.Abs(x[0] - still[0][0]) + Math.Abs(x[1] - still[0][1]) + Math.Abs(x[2] - still[0][2]));
                Check(still.Count > 10 && drift < 1.0, $"(e) the spectating guest's Harry stays put under its pad (drift {drift:0.0} uu)");
                var leadPath = broom.Select(l => Slot(l, 0)).Where(x => x != null).ToList();
                double fly = leadPath.Count < 2 ? 0 : leadPath.Zip(leadPath.Skip(1), (a, b) => Math.Sqrt(Math.Pow(b[0] - a[0], 2) + Math.Pow(b[1] - a[1], 2) + Math.Pow(b[2] - a[2], 2))).Sum();
                Check(fly > 200, $"(e) player 1 flies (path {fly:0} uu)");
                Check(cl.Any(l => l.Contains(",Client,") && l.Contains("map=Quidditch_Intro") && l.Contains("solo=1")), "(e) the guest's machine knows it spectates (solo=1)");
                Check(cl.Any(l => l.Contains(",Client,") && l.Contains("map=Grandstaircase_hub")), "(e) the guest followed the travel to Grandstaircase_hub");
                // after the broom level (the hub's story may flow on to the next level with the host skipping scenes)
                var after = hl.Where(l => l.Contains(",Host,") && !l.Contains("map=Quidditch_Intro") && l.Contains("map=") && Slot(l, 1) != null).ToList();
                Check(after.Count > 10 && after.All(l => l.Contains("solo=0")), $"(e) no section after the broom level ({after.Count(l => l.Contains("solo=0"))} of {after.Count} host lines)");
                CheckEpochs("(e)", hl.Where(l => !l.Contains("map=Quidditch_Intro")).ToList(), cl, Check);
            }
            // ---- O2 round 3 (hp2coop3): three players through a hub → adventure → boss chain
            if (Run('f'))
            {
                // Grandstaircase_hub in the story's Chamber state (GSTATE170), Adv11bSecrets, Adv12Chamber (the Basilisk). The
                // pads run forward and jump; a seat left behind at a gather volume teleports (-autoteleport); the guests' pads
                // aim and cast (-autocast) so a partner can draw the boss's attacks (baseBoss.Victim).
                var (hl, cls) = Party("f", "Grandstaircase_hub@GSTATE170", "-autoteleport -autostraight -travelafter 45 Adv11bSecrets -travelafter 90 Adv12Chamber", 230f, 2, "-autoteleport -autostraight");
                Check(cls.Any(c => c.Any(l => l.Contains(",Lobby,Lobby,") && l.Contains("members=3"))), "(f) three members in the HP2 lobby");
                foreach (var m in new[] { "Grandstaircase_hub", "Adv11bSecrets", "Adv12Chamber" })
                    for (int g = 0; g < 2; g++)
                        Check(cls[g].Any(l => l.Contains(",Client,") && l.Contains("map=" + m)), $"(f) guest {g + 1} reached {m}");
                for (int g = 0; g < 2; g++) CheckEpochs($"(f) guest {g + 1}", hl, cls[g], Check, guestSlot: g + 1);
                var bossLines = hl.Where(l => l.Contains(",Host,") && l.Contains("map=Adv12Chamber") && l.Contains("boss=")).Select(l => Regex.Match(l, @"boss=([^,]*)").Groups[1].Value).ToList();
                var fighting = bossLines.Where(b => !b.Contains(":stateIdle:") && !b.Contains(":StateStartup:")).ToList();
                Check(fighting.Count > 10, $"(f) the Basilisk fights with the party in the Chamber ({fighting.Count} of {bossLines.Count} host lines; states {string.Join(" ", fighting.Select(b => b.Split(':')[1]).Distinct().Take(8))})");
                report.AppendLine($"note  (f) the Basilisk's victim slots seen: {string.Join(" ", fighting.Select(b => b.Split(':').Last()).Distinct())}");
            }
            // ---- O2 round 3b: the boss fights online with three processes, a partner drawing the boss's attacks
            void BossFight(string tag, string map, string bossClass, string provoke, float exit, string[] idleStates, string pads)
            {
                var (hl, cls) = Party(tag.Trim('(', ')'), map, pads + " -provokeat " + provoke, exit, 2, pads);
                Check(cls.Any(c => c.Any(l => l.Contains(",Lobby,Lobby,") && l.Contains("members=3"))), $"{tag} three members in the HP2 lobby");
                // -autostraight pads stop after the arena's first cut scene: movement is checked in the first epoch (a reload after
                // a death starts the level again with the pads stopped).
                bool First(string l) => !pads.Contains("-autostraight") || l.Contains("epoch=0");
                if (!pads.Contains("-autoidle")) for (int g = 0; g < 2; g++) CheckEpochs($"{tag} guest {g + 1}", hl.Where(First).ToList(), cls[g].Where(First).ToList(), Check, guestSlot: g + 1);
                else report.AppendLine($"note  {tag} idle pads: the guests' movement is not checked here (scenarios a-f)");
                var boss = hl.Where(l => l.Contains(",Host,") && l.Contains("boss=" + bossClass + ":")).Select(l => Regex.Match(l, @"boss=([^,]*)").Groups[1].Value).ToList();
                var fighting = boss.Where(b => !idleStates.Any(s => b.Contains(":" + s + ":"))).ToList();
                var states = fighting.Select(b => b.Split(':')[1]).Distinct().ToList();
                Check(fighting.Count > 5, $"{tag} the {bossClass} fights the party ({fighting.Count} of {boss.Count} host lines; states {string.Join(" ", states.Take(10))})");
                var partnerTargeted = fighting.Where(b => b.EndsWith(":1") || b.EndsWith(":2")).ToList();
                Check(partnerTargeted.Count > 5, $"{tag} a partner is the {bossClass}'s target while it fights ({partnerTargeted.Count} host lines; slots {string.Join(" ", fighting.Select(b => b.Split(':').Last()).Distinct())})");
                // the partners' own health on the host (hp2hud …/health): did the boss hurt a partner?
                var healths = hl.Where(l => l.Contains(",Host,") && l.Contains("hp2hud=")).Select(l => Regex.Match(l, @"hp2hud=([^,]*)").Groups[1].Value)
                    .SelectMany(v => v.Split('|')).Where(x => x.StartsWith("1:") || x.StartsWith("2:")).Select(x => int.TryParse(x.Split('/').Last(), out var hp) ? hp : -1).Where(x => x >= 0).ToList();
                report.AppendLine($"note  {tag} partners' health on the host: min {(healths.Count > 0 ? healths.Min() : -1)} of max {(healths.Count > 0 ? healths.Max() : -1)}");
            }
            // (g) the pads walk the party into the Chamber (a seat left behind teleports); provocations once the battle is on.
            if (Run('g')) BossFight("(g)", "Adv12Chamber", "Basilisk", "150:1,190:2,230:1,270:2 -healat 140,160,180,200,220,240,260,280", 300f, new[] { "stateIdle", "StateStartup", "DoingCutAnimate", "DoingTalk", "stateInitBasil1", "stateInitBasil2" }, "-autoteleport -autostraight");
            // (h) the party stands still (-autoidle: no walking off the lair's ledge); provocations through the fight.
            if (Run('h')) BossFight("(h)", "Adv9Aragog", "Aragog", "60:2,100:1,140:2,180:1 -healat 50,70,90,110,130,150,170,190,210", 220f, new[] { "AragogBegin", "CutIdle", "stateIdle", "DoingTalk", "DoingCutAnimate" }, "-autoidle");
            foreach (var log in Directory.GetFiles(dir, "*.log"))
            {
                int ex = File.ReadAllLines(log).Count(l => l.Contains("Exception"));
                Check(ex == 0, $"{Path.GetFileName(log)}: no exceptions in the player log ({ex})");
            }
            Finish(dir, report, failures, "hp2coop.txt");
        }

        /// <summary>
        /// Co-op Wingardium Leviosa online (owner decision 2026-11-19, docs/specs/coop-rules.md §7): two real HP1 player
        /// processes (batchmode: no window, muted, loopback, isolated settings/saves) on Lev_Tut3, cut scenes skipped by the
        /// host. (a) The guest levitates WingardiumBlock3 (-levat on the host puts the guest's Harry in front of it and
        /// delivers his Wingardium hit) and steers it with his own pad over the network (-autosteer: back / right, no jumps);
        /// the host's player keeps moving; nobody is hidden; no solo section; the guest's view of the block matches the
        /// host's. (b) The host levitates; the guest keeps running and stays visible.
        ///   Unity -batchmode -projectPath … -executeMethod HPRemake.EditorTools.NetBatch.Hp1Wing -quit [-netExe …] [-netOnly ab]
        /// Results: work\logs\net\hp1wing\hp1wing.txt.
        /// </summary>
        public static void Hp1Wing()
        {
            string repo = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "..", "..", ".."));
            var args = Environment.GetCommandLineArgs();
            string exe = null, only = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i].Equals("-netExe", StringComparison.OrdinalIgnoreCase)) exe = args[i + 1];
                if (args[i].Equals("-netOnly", StringComparison.OrdinalIgnoreCase)) only = args[i + 1].ToLowerInvariant();
            }
            exe ??= Path.Combine(repo, "work", "build", "coopwing", "HPRemake.exe");
            bool Run(char s) => only == null || only.IndexOf(s) >= 0;
            string dir = Path.Combine(repo, "work", "logs", "net", "hp1wing" + (only != null ? "_only_" + only : ""));
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
            var report = new StringBuilder();
            var failures = new List<string>();
            void Check(bool ok, string what) { report.AppendLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) failures.Add(what); }
            if (!File.Exists(exe)) { Finish(dir, report.AppendLine("no player build at " + exe), new List<string> { "player build missing" }, "hp1wing.txt"); return; }
            report.AppendLine($"player {exe}");
            int port = 7000 + new Random().Next(2000);
            const string Block = "WingardiumBlock3";

            (List<string> hl, List<string> cl) Pair(string tag, string hostExtra, string guestExtra)
            {
                string h = Path.Combine(dir, tag.Trim('(', ')') + "_host"), c = Path.Combine(dir, tag.Trim('(', ')') + "_guest");
                foreach (var d in new[] { h, c }) Directory.CreateDirectory(d + "_saves");
                var host = Launch(exe, $"-host {port} -map Lev_Tut3 -autoinput 1 -autoskipcuts {hostExtra} -exitafter 56 -settings \"{h}_settings.json\" " +
                                       $"-savedir \"{h}_saves\" -statuslog \"{h}.csv\" -logFile \"{h}.log\"");
                System.Threading.Thread.Sleep(8000);
                var guest = Launch(exe, $"-join 127.0.0.1:{port} -autoinput 1 {guestExtra} -exitafter 46 -settings \"{c}_settings.json\" " +
                                        $"-savedir \"{c}_saves\" -statuslog \"{c}.csv\" -logFile \"{c}.log\"");
                Wait(56000 + 60000, host, guest);
                port++;
                return (Lines(h + ".csv"), Lines(c + ".csv"));
            }

            int Nt(string l) { var m = Regex.Match(l, @"nt=(-?\d+)"); return m.Success ? int.Parse(m.Groups[1].Value) : -1; }
            double[] Wb(string l)
            {
                var m = Regex.Match(l, Block + @":\((-?[\d.]+) (-?[\d.]+) (-?[\d.]+)\)");
                return m.Success ? new[] { double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) } : null;
            }
            double Path2D(IEnumerable<double[]> ps) { double s = 0; double[] prev = null; foreach (var p in ps) { if (p == null) continue; if (prev != null) s += Math.Sqrt(Math.Pow(p[0] - prev[0], 2) + Math.Pow(p[1] - prev[1], 2)); prev = p; } return s; }

            void Scenario(string tag, int caster, string hostExtra, string guestExtra)
            {
                var (hl, cl) = Pair(tag, hostExtra, guestExtra);
                var hostIn = hl.Where(l => l.Contains(",Host,") && Slot(l, 1) != null).ToList();
                var lev = hostIn.Where(l => Regex.IsMatch(l, $@"lev=[^,]*{Block}:{caster}:")).ToList();
                Check(lev.Count >= 6, $"{tag} the {(caster == 0 ? "host's" : "guest's")} Harry levitates {Block} with the guest in ({lev.Count} host lines, caster slot {caster})");
                Check(lev.All(l => l.Contains("solo=0")), $"{tag} no player-1-only section while it levitates ({lev.Count(l => l.Contains("solo=1"))} solo lines)");
                Check(lev.All(l => !Regex.IsMatch(l, @"slot[01]:\([^)]* H\)")), $"{tag} nobody is hidden while it levitates");
                var dists = lev.Select(l => Regex.Match(l, $@"{Block}:{caster}:(-?[\d.]+)")).Where(m => m.Success).Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
                double range = dists.Count > 0 ? dists.Max() - dists.Min() : 0;
                Check(range > 20, $"{tag} the caster's own pad steers it{(caster == 1 ? " over the network" : "")} (BaseCam distance {(dists.Count > 0 ? dists.Min() : 0):0}..{(dists.Count > 0 ? dists.Max() : 0):0})");
                var block = lev.Select(Wb).Where(p => p != null).ToList();
                // from its rest (the last host line before the levitation) to its highest point while it levitates
                int first = hl.IndexOf(lev.FirstOrDefault() ?? "");
                var rest = first > 0 ? hl.Take(first).Select(Wb).LastOrDefault(p => p != null) : null;
                double rise = block.Count > 0 && rest != null ? block.Max(p => p[2]) - rest[2] : 0;
                Check(rise > 50, $"{tag} the block rose ({rise:0} uu)");
                int other = 1 - caster;
                double moved = Path2D(lev.Select(l => Slot(l, other)));
                Check(moved > 100, $"{tag} the other player keeps moving while it levitates (slot {other}: path {moved:0} uu)");
                // the guest's view of the block: each guest line against the host's line nearest in network tick
                var hostByNt = hl.Where(l => l.Contains(",Host,") && Wb(l) != null && Nt(l) >= 0).OrderBy(Nt).ToList();
                var errs = new List<double>();
                foreach (var g in cl.Where(l => l.Contains(",Client,") && Wb(l) != null))
                {
                    // the host's position at the guest line's network tick, interpolated between the two host lines around it
                    int t = Nt(g);
                    int k = hostByNt.FindIndex(l => Nt(l) >= t);
                    if (k <= 0) continue;
                    int t0 = Nt(hostByNt[k - 1]), t1 = Nt(hostByNt[k]);
                    if (t1 - t0 > 40) continue;
                    double fr = t1 == t0 ? 0 : (double)(t - t0) / (t1 - t0);
                    var a0 = Wb(hostByNt[k - 1]); var a1 = Wb(hostByNt[k]); var b = Wb(g);
                    double d = 0;
                    for (int c = 0; c < 3; c++) { double v = a0[c] + (a1[c] - a0[c]) * fr - b[c]; d += v * v; }
                    errs.Add(Math.Sqrt(d));
                }
                errs.Sort();
                double med = errs.Count > 0 ? errs[errs.Count / 2] : double.NaN;
                Check(errs.Count >= 10 && med <= 25, $"{tag} the guest draws the block where the host has it ({errs.Count} guest lines, median {med:0.0} uu, 90% {(errs.Count > 0 ? errs[(int)(0.9 * errs.Count)] : 0):0.0})");
                Check(cl.Where(l => l.Contains(",Client,")).All(l => l.Contains("solo=0")), $"{tag} the guest never spectates");
                CheckEpochs(tag, hl, cl, Check);
            }

            if (Run('a')) Scenario("(a)", 1, "-autosteer -levat 18:1:" + Block, "-autosteer");   // the host's player walks a square meanwhile
            if (Run('b')) Scenario("(b)", 0, "-autosteer -levat 18:0:" + Block, "");
            foreach (var log in Directory.GetFiles(dir, "*.log"))
            {
                int ex = File.ReadAllLines(log).Count(l => l.Contains("Exception"));
                Check(ex == 0, $"{Path.GetFileName(log)}: no exceptions in the player log ({ex})");
            }
            Finish(dir, report, failures, "hp1wing.txt");
        }

        /// <summary>
        /// O2: per host level epoch with the guest in (status lines with slot 1), the guest's Harry moves on the host (path
        /// &gt; 100 uu) and the guest's view of slots 0 and 1 matches the host's lines of the same tick and epoch (±2 ticks, ≤ 40 uu,
        /// the guest renders interpolated ticks).
        /// </summary>
        static void CheckEpochs(string tag, List<string> hl, List<string> cl, Action<bool, string> check, int minLines = 20, int guestSlot = 1)
        {
            string Epoch(string l) => Regex.Match(l, @"epoch=(\d+)").Groups[1].Value;
            string Map(string l) => Regex.Match(l, @"map=([^,]*)").Groups[1].Value;
            // the network tick (GameApp status "nt=": host net tick / the guest's newest snapshot), comparable across machines
            int Tick(string l) { var m = Regex.Match(l, @"nt=(-?\d+)"); return m.Success ? int.Parse(m.Groups[1].Value) : -1; }
            var host = hl.Where(l => l.Contains(",Host,") && Slot(l, guestSlot) != null).ToList();
            var guest = cl.Where(l => l.Contains(",Client,")).ToList();
            int checkedEpochs = 0;
            foreach (var grp in host.GroupBy(Epoch))
            {
                var lines = grp.ToList();
                if (lines.Count < minLines) continue;
                checkedEpochs++;
                // free play only: no cut scene, no solo section
                var free = lines.Where(l => l.Contains("cut=0") && l.Contains("solo=0")).ToList();
                double path = 0; double[] prev = null;
                foreach (var p in free.Select(l => Slot(l, guestSlot))) { if (prev != null) path += Math.Sqrt(Math.Pow(p[0] - prev[0], 2) + Math.Pow(p[1] - prev[1], 2)); prev = p; }
                if (free.Count < 5) check(true, $"{tag} epoch {grp.Key} ({Map(lines[0])}): no free play with the guest in ({free.Count} lines outside cut scenes / solo sections)");
                else check(path > 100, $"{tag} epoch {grp.Key} ({Map(lines[0])}): the guest's Harry moves on the host in free play (path {path:0} uu over {free.Count} lines)");
                // the guest's view at the same tick
                var gl = guest.Where(l => Epoch(l) == grp.Key).ToList();
                // Each guest line against the host's position at its tick, interpolated between the two host lines around it
                // (0.5 s apart). The guest draws interpolated poses a few ticks behind its newest snapshot, so a teleport
                // (reload placement, cut-scene release) gives single outliers: the median and the 90th percentile are judged.
                var errs = new List<double>();
                var ordered = lines.Where(l => Tick(l) >= 0).OrderBy(Tick).ToList();
                foreach (var g in gl)
                {
                    int t = Tick(g);
                    if (t < 0) continue;
                    int k = ordered.FindIndex(l => Tick(l) >= t);
                    if (k <= 0) continue;
                    string h0 = ordered[k - 1], h1 = ordered[k];
                    int t0 = Tick(h0), t1 = Tick(h1);
                    if (t1 - t0 > 40) continue;
                    double f = t1 == t0 ? 0 : (double)(t - t0) / (t1 - t0);
                    for (int s = 0; s <= Math.Max(guestSlot, 2); s++)
                    {
                        var a0 = Slot(h0, s); var a1 = Slot(h1, s); var b = Slot(g, s);
                        if (a0 == null || a1 == null || b == null) continue;
                        double d = 0;
                        for (int c = 0; c < 3; c++) { double v = a0[c] + (a1[c] - a0[c]) * f - b[c]; d += v * v; }
                        errs.Add(Math.Sqrt(d));
                    }
                }
                errs.Sort();
                double Pct(double q) => errs.Count == 0 ? 0 : errs[Math.Min(errs.Count - 1, (int)(q * errs.Count))];
                check(errs.Count >= 4, $"{tag} epoch {grp.Key}: guest lines paired with the host's ({errs.Count} slot comparisons)");
                check(Pct(0.5) <= 20 && Pct(0.9) <= 60, $"{tag} epoch {grp.Key}: the guest's view matches the host (median {Pct(0.5):0.0}, 90% {Pct(0.9):0.0}, worst {(errs.Count > 0 ? errs[errs.Count - 1] : 0):0.0} uu)");
            }
            check(checkedEpochs >= 1, $"{tag} level epochs with the guest in: {checkedEpochs}");
        }

        static void CheckInGame(string tag, List<string> hl, List<string> cl, Action<bool, string> check, int clientLocals = 1, int[] moveSlots = null)
        {
            moveSlots ??= new[] { 1 };
            var clientGame = cl.Where(l => l.Contains(",Client,")).ToList();
            var hostGame = hl.Where(l => l.Contains(",Host,")).ToList();
            string cLast = clientGame.LastOrDefault() ?? "", hLast = hostGame.LastOrDefault() ?? "";
            check(clientGame.Count > 10, $"{tag} the client entered the level ({clientGame.Count} status lines)");
            check(cLast.Contains(",connected,"), $"{tag} the client is connected at the end");
            // The client quits first (its -exitafter), so the host is asked about the time the client was in.
            var hostWith = hostGame.Where(l => l.Contains("1 client(s)")).ToList();
            check(hostWith.Count > 10, $"{tag} the host counts 1 client while the client is in ({hostWith.Count} status lines)");
            check(Field(cLast, 5) == clientLocals.ToString() && Field(hLast, 5) == "1", $"{tag} one local player on the host, {clientLocals} on the client");
            var first = clientGame.Select(l => Slot(l, 1)).FirstOrDefault(p => p != null);
            var last = Slot(cLast, 1);
            check(last != null && Slot(cLast, 0) != null, $"{tag} the client sees both players (its own Harry in slot 1)");
            check(hostWith.Count(l => Slot(l, 1) != null) > 10, $"{tag} the host has the client's player");
            check(Slot(hLast, 1) == null && !hLast.Contains("1 client(s)"), $"{tag} after the client quit the host goes on alone (slot freed)");
            foreach (int slot in moveSlots)
            {
                var f0 = clientGame.Select(l => Slot(l, slot)).FirstOrDefault(p => p != null);
                var l0 = Slot(cLast, slot);
                double moved = f0 != null && l0 != null ? Math.Sqrt(Math.Pow(l0[0] - f0[0], 2) + Math.Pow(l0[1] - f0[1], 2)) : 0;
                double path = 0; double[] prev = null;
                foreach (var p in clientGame.Select(l => Slot(l, slot)).Where(p => p != null)) { if (prev != null) path += Math.Sqrt(Math.Pow(p[0] - prev[0], 2) + Math.Pow(p[1] - prev[1], 2)); prev = p; }
                check(path > 100, $"{tag} the client's player in slot {slot} moves with its injected input (path {path:0} UU, net {moved:0} UU)");
            }
            var hud = Regex.Match(cLast, @"hud=(\d+)");
            check(hud.Success && int.Parse(hud.Groups[1].Value) > 0, $"{tag} the client's HUD is drawn ({hud.Value})");
            int snaps = int.TryParse(Field(cLast, 4), out int s) ? s : 0;
            check(snaps > 200, $"{tag} snapshots arrive ({snaps})");
        }

        /// <summary>M4.7 checks on the status logs' pred= fields (GameApp.PredictionStatus).</summary>
        static void CheckPrediction(string tag, List<string> hl, List<string> cl, Action<bool, string> check)
        {
            var preds = cl.Where(l => l.Contains(",Client,")).Select(l => Regex.Match(l, @"pred=([^,]*)")).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
            var seeded = preds.Where(p => p.StartsWith("S/", StringComparison.Ordinal)).ToList();
            string last = seeded.LastOrDefault() ?? "";
            check(seeded.Count > 10, $"{tag} the client's mirror was seeded ({seeded.Count} of {preds.Count} client lines)");
            int predicting = seeded.Count(p => p.StartsWith("S/P/", StringComparison.Ordinal));
            check(predicting > seeded.Count / 2, $"{tag} the client predicts its Harry ({predicting} of {seeded.Count} seeded lines)");
            var m = Regex.Match(last, @"lead(-?\d+)/m(-?[\d.]+)/corr(\d+)of(\d+)/x(-?[\d.]+)/xh(-?[\d.]+)/press(\d+)late(\d+)/snap(\d+)/sets(\d+)");
            check(m.Success, $"{tag} prediction counters in the last client line: {last}");
            if (m.Success)
            {
                double D(int g) => double.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);
                int presses = (int)D(7), late = (int)D(8), corr = (int)D(3), rec = (int)D(4);
                check(presses >= 3 && late == 0, $"{tag} the own Harry reacts on the press tick ({presses} presses from rest, {late} late)");
                check(D(5) <= 4.0, $"{tag} no visible snap in normal play: drawn jump beyond motion {D(5):0.00} uu/frame (≤ 4; hand-overs {D(6):0.00})");
                check(rec > 100, $"{tag} predicted sets reconciled ({rec}, corrected {corr} = {(rec == 0 ? 0 : 100.0 * corr / rec):0.0} %, lead {D(1)} ticks, margin {D(2)})");
            }
            // Host buffer samples "host:seeds/sets/1:consumed/substituted/late/mMargin"; the first 3 s after the client's
            // frames start (180 consumed ticks: the clock settles after the seed) are start-up.
            var hbs = hl.Where(l => l.Contains(",Host,") && l.Contains("1 client(s)")).Select(l => Regex.Match(l, @"pred=host:(\d+)/(\d+)/1:(\d+)/(\d+)/(\d+)/m(-?\d+)")).Where(x => x.Success).ToList();
            check(hbs.Count > 5, $"{tag} the host fed the client's slot from its predicted-input buffer ({hbs.Count} host lines)");
            if (hbs.Count > 5)
            {
                int G(Match x, int g) => int.Parse(x.Groups[g].Value);
                var first = hbs.FirstOrDefault(x => G(x, 3) >= 180) ?? hbs[0];
                // M4.11: the last sample covers the client's own quit (its -exitafter: no more frames while the host still
                // holds the slot), so the count ends one sample earlier; the count up to the very end is reported as well.
                var end = hbs[hbs.Count - 1];
                var lastB = hbs[hbs.Count - 2];
                int consumed = G(lastB, 3) - G(first, 3), subst = G(lastB, 4) - G(first, 4);
                check(subst <= Math.Max(6, consumed / 50), $"{tag} the host substitutes few of the client's frames after start-up ({subst} of {consumed}; with the quit sample {G(end, 4) - G(first, 4)} of {G(end, 3) - G(first, 3)}; start-up {G(first, 4)} of {G(first, 3)}; late-carried {G(lastB, 5)}, margin {G(lastB, 6)}; seeds {G(lastB, 1)}, sets {G(lastB, 2)})");
            }
        }

        static string Field(string line, int index) { var p = line.Split(','); return index < p.Length ? p[index] : ""; }

        /// <summary>"slotN:(x y z …" of a status line.</summary>
        static double[] Slot(string line, int slot)
        {
            var m = Regex.Match(line, $@"slot{slot}:\((-?[\d.]+) (-?[\d.]+) (-?[\d.]+)");
            if (!m.Success) return null;
            return new[] { double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) };
        }

        static List<string> Lines(string file) => File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();

        static Process Launch(string exe, string arguments)
        {
            // -batchmode: no window (nothing to take focus or the cursor); windowed flags kept in case a window appears.
            // -mute: no sound (owner rule 2026-11-13: every automated run is silent).
            var psi = new ProcessStartInfo(exe, "-batchmode -mute -screen-fullscreen 0 -screen-width 960 -screen-height 540 " + arguments)
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) };
            return Process.Start(psi);
        }

        static void Wait(params Process[] ps) => Wait(120000, ps);

        static void Wait(int ms, params Process[] ps)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            foreach (var p in ps)
            {
                int left = Math.Max(1000, (int)(until - DateTime.UtcNow).TotalMilliseconds);
                if (!p.WaitForExit(left)) { try { p.Kill(); } catch (Exception) { } }
                p.Dispose();
            }
        }

        static void Finish(string dir, StringBuilder report, List<string> failures, string file = "lanjoin.txt")
        {
            report.AppendLine(failures.Count == 0 ? "RESULT: pass" : $"RESULT: {failures.Count} failure(s)");
            File.WriteAllText(Path.Combine(dir, file), report.ToString());
            Debug.Log("[NetBatch]\n" + report);
            if (UnityEngine.Application.isBatchMode) EditorApplication.Exit(failures.Count == 0 ? 0 : 3);
        }
    }
}
