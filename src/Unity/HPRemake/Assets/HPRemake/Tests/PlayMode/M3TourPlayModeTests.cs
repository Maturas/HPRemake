using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M3 tour (M3.md §3): Lev_Tut1 from map load to the level exit with 1 and 3 players, rendered offscreen with the
    /// game's HUD into work\tour\m3\&lt;n&gt;p\ (beat screenshots + tour.csv). Run:
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter M3Tour
    ///
    /// Inputs: when the trace agent's golden input scripts exist (work\ref\hp1\traces\m3\&lt;beat&gt;.input.txt) a beat replays
    /// them (same keys at the same ticks as the launcher capture, teleports included); otherwise the beat uses its
    /// built-in fallback (a launcher-style teleport and a few held keys), logged as "fallback". The simulation is
    /// stepped tick by tick (not in real time), so every beat is captured at an exact tick for side-by-side comparison
    /// with the launcher's captures at the same ticks.
    /// </summary>
    public sealed class M3TourPlayModeTests
    {
        const int W = 1600, H = 900;

        sealed class Beat
        {
            public string Name;
            /// <summary>Golden input script names to look for (work\ref\hp1\traces\m3\&lt;name&gt;.input.txt, first found wins), empty = fallback only.</summary>
            public string[] Scripts = Array.Empty<string>();
            /// <summary>Fallback: launcher-style teleport (x, y, z, yaw) before the beat; null = none.</summary>
            public float[] Teleport;
            /// <summary>Fallback: keys held for the beat, e.g. "Up".</summary>
            public string[] Hold = Array.Empty<string>();
            /// <summary>Fallback: keys tapped at the beat's first tick.</summary>
            public string[] Tap = Array.Empty<string>();
            /// <summary>Fallback: event fired as the player (sim debug) at the beat's first tick.</summary>
            public string Event;
            /// <summary>Ticks the beat runs (fallback) and capture offsets within it.</summary>
            public int Ticks = 120;
            public int[] Shots = { 119 };
            /// <summary>Absolute ticks to capture (intro: the cut scene runs on its own).</summary>
            public int[] AtTicks;
            /// <summary>With a golden script: absolute ticks to capture (moments named in the trace's header).</summary>
            public int[] GoldenTicks;
            /// <summary>Lesson beats: each recorded stroke starts when the simulation's SpellLearnTrigger enters Draw.</summary>
            public bool AlignDraw;
            /// <summary>Lesson: capture these many ticks after the simulation's first Draw (= the launcher's Draw frame + offset).</summary>
            public int[] ShotsAfterDraw;
            /// <summary>Exit beat: the level change tick the aligned replay must reach, per player count (1, 2, 3).</summary>
            public int[] LevelChangeTick;
        }

        static List<Beat> Beats() => new List<Beat>
        {
            // (a) the intro from map load to the hand-over (the launcher hands control over at frame 3461, M2 traces).
            new Beat { Name = "intro", Scripts = new[] { "intro" }, AtTicks = new[] { 60, 300, 600, 1200, 1800, 2400, 3000, 3400, 3461, 3530 } },
            // (d) Flipendo at a knight (Knight0 at -337,-1238,-252; Harry 200 UU in front, facing it), cast = Alt.
            new Beat { Name = "knight", Scripts = new[] { "knight" }, GoldenTicks = new[] { 3600, 3645, 3660, 3700 }, Teleport = new[] { -337f, -1038f, -230f, -16384f }, Tap = new[] { "Alt" }, Ticks = 120, Shots = new[] { 10, 40, 119 } },
            // (e) beans: run into BlueJellyBean3 (-32,-4352,208) from 150 UU.
            new Beat { Name = "beans", Scripts = new[] { "beans" }, GoldenTicks = new[] { 3700, 3900, 4100, 4215, 4300 }, Teleport = new[] { -32f, -4202f, 230f, -16384f }, Hold = new[] { "Up" }, Ticks = 90, Shots = new[] { 1, 45, 89 } },
            // (b) walking to Quirrell's class: corridor before the lecture room, running forward.
            new Beat { Name = "class", Scripts = new[] { "class" }, GoldenTicks = new[] { 3700, 4500, 5500, 6200, 7050, 7720 }, Teleport = new[] { 1933f, -6100f, 940f, -16384f }, Hold = new[] { "Up" }, Ticks = 150, Shots = new[] { 1, 75, 149 } },
            // (c) the Flipendo lesson: Quirrell, the SpellLearnTrigger (event CUTFLIPBEGIN at its end).
            new Beat { Name = "lesson", Scripts = new[] { "lesson_pass" }, AlignDraw = true, ShotsAfterDraw = new[] { 1, 25, 85, 165, 245 }, GoldenTicks = new[] { 7731, 7800, 8000, 8300, 8600, 8700 }, Teleport = new[] { 1498f, -6560f, 860f, -16384f }, Ticks = 600, Shots = new[] { 60, 300, 599 } },
            // (f) the exit: the lesson's end event starts CutScene60 (Quirrell leads Harry out, CHANGELEVEL Lev_tut1b).
            // Level change: original CHANGELEVEL 14649 = last Draw 12186 + 2463. Asserted: that spacing to the tick, and the tour's own
            // (deterministic) tick: 1 player 14750, 3 players 14527 — Quirrell's lines before each Draw are SayRandom picks, and the
            // tour reaches the lesson with another engine-RNG history than HP.Sim's M3Player replay (14683 / 14649 there).
            new Beat { Name = "exit", Scripts = new[] { "lesson_complete" }, AlignDraw = true, LevelChangeTick = new[] { 14750, 0, 14527 }, GoldenTicks = new[] { 9300, 12201, 13000, 14000, 14600, 14648 }, Teleport = new[] { 1498f, -6560f, 860f, -16384f }, Event = "CUTFLIPBEGIN", Ticks = 1800, Shots = new[] { 60, 600, 1200 } },
        };

        [UnityTest, Timeout(3600000)] public IEnumerator M3Tour_LevTut1_1Player() => Tour(1);
        [UnityTest, Timeout(3600000)] public IEnumerator M3Tour_LevTut1_3Players() => Tour(3);

        static string GoldenDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "..", "work", "ref", "hp1", "traces", "m3"));

        IEnumerator Tour(int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = HPRemake.Tour.TourRunner.DefaultOutDir("m3");
            dir = Path.Combine(dir, $"{players}p");
            Directory.CreateDirectory(dir);
            var settings = TempSettings();
            var pads = new List<Gamepad>();
            GameSession session = null;
            GameUi ui = null;
            var pfx = new StringBuilder();
            const string nl = "\n";
            var log = new StringBuilder("beat,shot,tick,map,input,harry_x,harry_y,harry_z,anim,camera,hud_items,sounds_started,sounds_dropped,playing,music,beans_left,numBeans,saves,travel,step_ms_avg,particles,shadows\n");
            InputScript script = null;
            Beat beat = null;
            string inputKind = "";
            try
            {
                for (int i = 0; i < players; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"m3tourpad{i}"));
                var opt = new SessionOptions
                {
                    Map = "Lev_Tut1", AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H, JoinGamepads = pads.ToArray(),
                };
                opt.ScriptedInput = (tick, slot) =>
                {
                    if (slot != 0 || beat == null) return slot == 0 ? PlayerInputFrame.Neutral : (PlayerInputFrame?)null;
                    // The step run with Sim.Tick = t makes tick t + 1 = launcher frame t + 1 (first-frame rule), and the launcher
                    // fires a frame's script input before that frame: so the golden script's frame t + 1 feeds this step.
                    if (script != null) return script.FrameFor(tick + 1);
                    return _fallback != null ? _fallback.FrameFor(tick) : PlayerInputFrame.Neutral;
                };
                session = GameSession.Create(opt);
                Assert.That(session.Level, Is.Not.Null, session.Message);
                Assert.That(session.HPSim, Is.Not.Null, "the tour needs the real simulation");
                session.Runner.AutoRun = false;
                session.Saves = new SaveStore(Path.Combine(dir, "saves"));
                session.AutoSaves = true;
                if (session.Audio != null) session.Audio.EventLog = new List<string>();
                ui = GameUi.Create(null, true, W, H);
                ui.DebugOverlay = false;
                ui.AttachSession(session);
                yield return Frames(3);
                Assert.That(session.Locals.Players.Count, Is.EqualTo(players));

                byte[] afterIntro = null;
                foreach (var b in Beats())
                {
                    beat = b;
                    // Every beat after the intro starts from the same post-intro state (the golden scripts all begin
                    // after the hand-over, at their own absolute frames), so ticks line up with the launcher's.
                    if (afterIntro != null && session.HPSim != null)
                    {
                        session.Sim.Restore(afterIntro);
                        session.Runner.ResetInterpolation();
                        session.Audio?.StopAll();
                    }
                    string golden = b.Scripts.Select(n => Path.Combine(GoldenDir, n + ".input.txt")).FirstOrDefault(File.Exists);
                    script = golden != null ? InputScript.Load(golden) : null;
                    inputKind = script != null ? "golden:" + Path.GetFileName(golden) : "fallback";
                    var origDraw = new List<int>();
                    var simDraw = new List<int>();
                    string lastSlt = "";
                    if (script != null && b.AlignDraw)
                    {
                        origDraw = DrawFrames(golden.Replace(".input.txt", "_events.csv"));
                        script.SegmentStarts.AddRange(origDraw);
                        inputKind += $" (strokes aligned to Draw, original {string.Join("/", origDraw)})";
                    }
                    int travelsBefore = session.TravelLog.Count;
                    var simNow = session.HPSim;
                    if (simNow == null) break;
                    int t0 = simNow.Tick;
                    _fallback = script == null ? InputScript.Parse(b.Hold.Select(k => $"f{t0} press {k}").Concat(b.Tap.Select(k => $"f{t0} tap {k}"))) : null;
                    var shots = new SortedSet<int>();
                    int end;
                    if (b.AtTicks != null)
                    {
                        // Absolute ticks (the intro starts at map load; skipped if the level already moved on).
                        foreach (var t in b.AtTicks) if (t >= t0) shots.Add(t);
                        end = shots.Count > 0 ? shots.Max + 1 : t0;
                    }
                    else if (script != null)
                    {
                        // Golden script: run from its first teleport/command to its last frame.
                        int first = script.Teleports.Count > 0 ? script.Teleports.Min(x => x.Frame) : t0;
                        if (first < t0) { inputKind += " (late: script starts at " + first + ")"; first = t0; }
                        end = Math.Max(Math.Max(script.LastFrame + 60, script.ExitAfter), first + 1);
                        if (b.GoldenTicks != null) foreach (var t in b.GoldenTicks) shots.Add(Math.Min(end - 1, Math.Max(first + 1, t)));
                        else for (int k = 0; k < 5; k++) shots.Add(first + 1 + (int)((long)(end - 2 - first) * k / 4)); // spread over the recording
                    }
                    else
                    {
                        if (b.Teleport != null)
                            TeleportCoop(simNow, players, b.Teleport[0], b.Teleport[1], b.Teleport[2], (int)b.Teleport[3], 200f, 60f);
                        if (b.Event != null) simNow.DebugTriggerEvent(b.Event);
                        session.Runner.ResetInterpolation();
                        end = t0 + b.Ticks;
                        foreach (var s in b.Shots) shots.Add(t0 + s);
                    }

                    int shotIndex = 0;
                    string beatMap = session.Options.Map;
                    // Stop at the end of the recording, or when the level changed (the new level's ticks restart at 0).
                    while (session.HPSim != null && session.Sim.Tick < end + (script?.MaxShift ?? 0) && session.Options.Map == beatMap)
                    {
                        int tick = session.Sim.Tick;
                        if (script != null) foreach (var tp in script.TeleportsAt(tick + 1))
                            TeleportCoop(session.HPSim, players, tp.X, tp.Y, tp.Z, tp.Yaw, tp.CamBack, tp.CamUp);
                        session.Runner.StepOnce();
                        if (origDraw.Count > 0 && session.HPSim != null)
                        {
                            // Stroke n waits for the simulation's n-th entry into Draw (the HP.Sim golden replay's rule).
                            string st = session.HPSim.ActorStateName("SpellLearnTrigger0") ?? "";
                            if (st == "Draw" && lastSlt != "Draw" && simDraw.Count < origDraw.Count)
                            {
                                simDraw.Add(session.Sim.Tick);
                                if (simDraw.Count == 1 && b.ShotsAfterDraw != null) foreach (var o in b.ShotsAfterDraw) shots.Add(session.Sim.Tick + o);
                                script.SegmentShift[simDraw.Count] = session.Sim.Tick - origDraw[simDraw.Count - 1];
                            }
                            lastSlt = st;
                        }
                        // A level change happens between frames (UpdateFlow): give the session a frame when one is pending.
                        if (session.Runner.Paused) { yield return null; yield return null; }
                        if (shots.Contains(tick + 1))
                        {
                            session.Runner.ResetInterpolation();
                            yield return null; // present (actors, cameras, HUD repaint)
                            yield return null;
                            string name = $"{b.Name}_{shotIndex:00}_t{session.Sim.Tick}.png";
                            File.WriteAllBytes(Path.Combine(dir, name), session.CapturePng(ui.UiTexture));
                            Log(log, session, b.Name, name, inputKind);
                            if (b.ShotsAfterDraw != null && session.HPSim != null && session.Particles != null)
                            {
                                var counts = session.Particles.SystemCounts.ToDictionary(x => x.id, x => x.particles);
                                pfx.Append("# ").Append(name).Append(nl);
                                foreach (var line in session.HPSim.DescribeParticleSystems())
                                {
                                    int id = int.Parse(line.Substring(0, line.IndexOf(' ')), CultureInfo.InvariantCulture);
                                    pfx.Append(counts.TryGetValue(id, out var c) ? c : -1).Append(" live | ").Append(line).Append(nl);
                                }
                            }
                            shotIndex++;
                        }
                        else if ((tick & 63) == 0) yield return null; // keep the editor responsive
                    }
                    if (b.Name == "intro" && session.HPSim != null) afterIntro = session.Sim.Snapshot();
                    string travel = session.TravelLog.Count > travelsBefore ? session.TravelLog[session.TravelLog.Count - 1] : "none";
                    Debug.Log($"[M3Tour] {players}p beat {b.Name}: {inputKind}, ticks {t0}..{session.Sim?.Tick}, {shotIndex} shot(s), map {session.Options.Map}" +
                              (origDraw.Count > 0 ? $", Draw at {string.Join("/", simDraw)}, level change {travel}" : ""));
                    if (origDraw.Count > 0) Assert.That(simDraw.Count, Is.EqualTo(origDraw.Count), $"{b.Name}: every recorded stroke found its Draw state");
                    if (b.LevelChangeTick != null && players <= b.LevelChangeTick.Length && b.LevelChangeTick[players - 1] > 0)
                    {
                        int at = travel.LastIndexOf('@');
                        Assert.That(at > 0 && travel.Contains("Lev_Tut1b", StringComparison.OrdinalIgnoreCase), $"{b.Name}: level change to Lev_Tut1b ({travel})");
                        int changed = int.Parse(travel.Substring(at + 1), CultureInfo.InvariantCulture);
                        // Everything after the last stroke is deterministic: the original's spacing (CHANGELEVEL 14649 −
                        // last Draw 12186 = 2463 ticks) must hold to the tick, whatever Quirrell's random lines did before.
                        Assert.That(changed - simDraw[simDraw.Count - 1], Is.EqualTo(OriginalLevelChange - origDraw[origDraw.Count - 1]), $"{b.Name}: last Draw → level change ({travel})");
                        Assert.That(changed, Is.EqualTo(b.LevelChangeTick[players - 1]), $"{b.Name}: level change tick ({travel})");
                    }
                    if (session.Options.Map != "Lev_Tut1") break; // left the level: the exit beat is done
                }
                // The next level (Lev_Tut1b) after the exit, if the level change happened.
                if (!string.Equals(session.Options.Map, "Lev_Tut1", StringComparison.OrdinalIgnoreCase))
                {
                    beat = null;
                    for (int i = 0; i < 120; i++) session.Runner.StepOnce();
                    session.Runner.ResetInterpolation();
                    yield return Frames(2);
                    string name = $"next_{session.Options.Map}_t{session.Sim.Tick}.png";
                    File.WriteAllBytes(Path.Combine(dir, name), session.CapturePng(ui.UiTexture));
                    Log(log, session, "next", name, "neutral");
                }
                File.WriteAllText(Path.Combine(dir, "tour.csv"), log.ToString());
                File.WriteAllText(Path.Combine(dir, "lesson_particles.txt"), pfx.ToString());
                if (session.Audio?.EventLog != null)
                    File.WriteAllText(Path.Combine(dir, "sounds.csv"), "tick,actor,sound,slot,nooverride,volume,radius,result\n" + string.Join("\n", session.Audio.EventLog));
                File.WriteAllText(Path.Combine(dir, "unported.txt"), string.Join("\n", HP.Game.HP1.Unported.Calls().Select(kv => $"{kv.Value,8} {kv.Key}")));
            }
            finally
            {
                if (ui != null) UnityEngine.Object.Destroy(ui.gameObject);
                if (session != null) UnityEngine.Object.Destroy(session.gameObject);
                foreach (var p in pads) if (p.added) InputSystem.RemoveDevice(p);
                DestroySettings();
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }

        InputScript _fallback;

        /// <summary>lesson_complete: the recording's CHANGELEVEL frame.</summary>
        const int OriginalLevelChange = 14649;

        /// <summary>Frames at which the recording's SpellLearnTrigger0 entered state Draw (trace &lt;beat&gt;_events.csv).</summary>
        static List<int> DrawFrames(string eventsCsv)
        {
            var res = new List<int>();
            if (!File.Exists(eventsCsv)) return res;
            using (var fs = new FileStream(eventsCsv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var rd = new StreamReader(fs))
            {
                rd.ReadLine();
                string line;
                while ((line = rd.ReadLine()) != null)
                {
                    // frame,time,kind,actor,class,key,value
                    if (!line.Contains(",set,SpellLearnTrigger0,")) continue;
                    var p = line.Split(',');
                    if (p.Length >= 7 && p[5] == "@State" && p[6] == "Draw" && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)) res.Add(f);
                }
            }
            return res;
        }

        /// <summary>
        /// The launcher's teleport for player 1; co-op players 2/3 (not driven by the golden inputs) stand 60 UU to
        /// Harry's left and right so they do not block his path.
        /// </summary>
        static void TeleportCoop(HPSimulation sim, int players, float x, float y, float z, int yaw, float back, float up)
        {
            double a = yaw * Math.PI / 32768;
            float rx = (float)-Math.Sin(a), ry = (float)Math.Cos(a); // Unreal Y axis of the rotation (right)
            for (int s = 0; s < players; s++)
            {
                float side = s == 0 ? 0f : s == 1 ? 60f : -60f;
                sim.Teleport(s, x + rx * side, y + ry * side, z, yaw, back, up);
            }
        }

        static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        static void Log(StringBuilder log, GameSession s, string beat, string shot, string input)
        {
            var sim = s.HPSim;
            float x = 0, y = 0, z = 0;
            string anim = "", cam = "";
            var p1 = s.Locals.Players.FirstOrDefault(p => p.Slot == 0);
            if (p1?.View != null && p1.View.HasTarget) { x = p1.View.Target.X; y = p1.View.Target.Y; z = p1.View.Target.Z; anim = p1.View.Target.AnimSequence; cam = p1.View.CameraSource; }
            int hud = s.Hud?.FrameOf(0)?.Items.Count ?? -1;
            string playing = s.Audio != null ? string.Join(" ", s.Audio.Playing()).Replace(',', ';') : "";
            string beans = sim != null ? (new[] { "BlueJellyBean", "GreenJellyBean", "GreenPurpleCheckerBean", "RedBlackStripeBean", "SpottedJellyBean" }.Sum(c => sim.CountClass(c))).ToString() : "";
            string numBeans = sim?.PawnField(0, "numBeans")?.ToString() ?? "";
            log.Append(beat).Append(',').Append(shot).Append(',').Append(s.Sim?.Tick ?? 0).Append(',').Append(s.Options.Map).Append(',').Append(input.Replace(',', ';')).Append(',')
               .Append(F(x)).Append(',').Append(F(y)).Append(',').Append(F(z)).Append(',').Append(anim).Append(',').Append(cam).Append(',')
               .Append(hud).Append(',').Append(s.Audio?.Started ?? 0).Append(',').Append(s.Audio?.Dropped ?? 0).Append(',').Append(playing).Append(',')
               .Append(s.Audio?.Music.CurrentSong ?? "").Append(',').Append(beans).Append(',').Append(numBeans).Append(',')
               .Append(string.Join(" ", s.SaveLog)).Append(',').Append(string.Join(" ", s.TravelLog)).Append(',')
               .Append(s.Runner.AvgStepMs.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
               .Append(s.Particles != null ? s.Particles.LiveParticles : -1).Append(',').Append(s.Shadows != null ? s.Shadows.Drawn : -1).Append('\n');
        }
    }
}
