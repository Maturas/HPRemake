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
    /// M4.1 tour (M4.1.md §3): Lev_Tut1b's exit (CutScene5, event PreBroomTraining) → LOADING → Lev_Tut2 (broom) skipped →
    /// Lev_Tut3 (arrival, the Alohomora lesson, a chest, the Wingardium Leviosa lesson, a block, stars, the exit) →
    /// Lev_Tut3b (arrival, Peeves, a chest, the exit) → Lev2_HogFront, with 1 and 3 players, rendered offscreen with the
    /// game's HUD into work\tour\m4_1\&lt;n&gt;p\ (beat screenshots, tour.csv, sounds.csv, particles.txt).
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter M41Tour
    ///
    /// Inputs: a beat whose golden input script exists (work\ref\hp1\traces\m4_1\&lt;name&gt;.input.txt, the trace agent's,
    /// spec docs\specs\hp1-tut3-traces.md) restores the map's arrival snapshot (tick 0, travel values already applied by
    /// the level change; the script's "exec set baseHarry …" lines are applied too) and replays the script, so its ticks
    /// are the launcher's frames (lesson strokes aligned to the simulation's Draw state as in M3). Otherwise the beat
    /// runs its fallback from the current state (launcher-style teleport, keys, an event fired as the player), logged
    /// "fallback". When a launcher capture of the same beat and tick exists (work\ref\hp1\shots\m4_1\&lt;beat&gt;*_f&lt;tick&gt;.png),
    /// compare_&lt;shot&gt;.png puts both side by side (launcher | ours).
    /// </summary>
    public sealed class M41TourPlayModeTests
    {
        // 4:3 like the launcher captures (640x480): the HUD canvas is then exactly the original's 640x480 layout, so the
        // side-by-sides show the left-anchored HUD (health bolt, boss bar) that a centre 4:3 crop of a 16:9 shot cut off.
        const int W = 1280, H = 960;

        sealed class Beat
        {
            public string Map, Name;
            public string[] Scripts = Array.Empty<string>();
            /// <summary>Lesson: the SpellLearnTrigger whose Draw entries align the recorded strokes.</summary>
            public string LessonTrigger;
            public int[] GoldenTicks;
            // fallback
            public float[] Teleport;
            /// <summary>Camera distance behind/above Harry after the teleport.</summary>
            public float CamBack = 200f, CamUp = 60f;
            public string[] Hold = Array.Empty<string>();
            public string[] Tap = Array.Empty<string>();
            public string Event;
            public int Ticks = 120;
            public int[] Shots = { 119 };
            /// <summary>Exit beat: the map the level change leads to (fallback: the request is raised directly after Ticks).</summary>
            public string ExitTo;
        }

        // Positions from the maps (work\convert\hp1\levels\<map>\actors.json); yaw in UU (−16384 = facing −Y).
        static List<Beat> Beats() => new List<Beat>
        {
            // Lev_Tut3 — arrival (opening cut scene from the level start).
            new Beat { Map = "Lev_Tut3", Name = "t3_arrival", Scripts = new[] { "tut3_arrival", "arrival_tut3", "t3_arrival" }, GoldenTicks = new[] { 60, 176, 400, 956, 1077, 1571 }, Ticks = 1500, Shots = new[] { 30, 300, 700, 1100, 1499 } },
            // Alohomora lesson: Hermione (SpellLearnTrigger0, tag AlohomoraStart).
            new Beat { Map = "Lev_Tut3", Name = "t3_aloho_lesson", Scripts = new[] { "aloho_pass", "tut3_aloho_pass", "alohomora_pass", "aloho_vgood" }, LessonTrigger = "SpellLearnTrigger0",
                       Teleport = new[] { -3480f, -10310f, 790f, 0f }, Event = "AlohomoraStart", Ticks = 900, Shots = new[] { 30, 120, 300, 600, 899 } },
            // Alohomora on a chest: bronzechest0 (-2668,-10800,704) from 120 UU, cast = Alt.
            new Beat { Map = "Lev_Tut3", Name = "t3_chest", Scripts = new[] { "tut3_chest" }, GoldenTicks = new[] { 205, 275, 295, 310, 330, 345, 500, 700 },
                       Teleport = new[] { -2668f, -10680f, 730f, -16384f }, Tap = new[] { "Alt" }, Ticks = 240, Shots = new[] { 10, 40, 90, 239 } },
            // Wingardium Leviosa lesson: Flitwick (SpellLearnTrigger1, tag CharmsStart).
            new Beat { Map = "Lev_Tut3", Name = "t3_wing_lesson", Scripts = new[] { "wing_pass", "wing_vgood", "wing_complete" }, LessonTrigger = "SpellLearnTrigger1",
                       Teleport = new[] { -3330f, -8908f, 810f, 0f }, Event = "CharmsStart", Ticks = 900, Shots = new[] { 30, 120, 300, 600, 899 } },
            // A WingardiumBlock: WingardiumBlock3 (-4222,-8737,738) from 150 UU south, camera close (the room is small: a far camera ends up outside it), cast and hold.
            new Beat { Map = "Lev_Tut3", Name = "t3_block", Scripts = new[] { "block", "wing_block", "tut3_block" },
                       Teleport = new[] { -4222f, -8887f, 760f, 16384f }, CamBack = 90f, CamUp = 40f, Hold = new[] { "Alt" }, Ticks = 300, Shots = new[] { 10, 60, 150, 299 } },
            // Challenge stars: Star1 (-5408,-9218,760), run into it.
            new Beat { Map = "Lev_Tut3", Name = "t3_stars", Scripts = new[] { "tut3_stars_exit", "stars", "tut3_stars" },
                       Teleport = new[] { -5408f, -9068f, 780f, -16384f }, Hold = new[] { "Up" }, Ticks = 120, Shots = new[] { 1, 60, 119 } },
            // Exit: CutScene1 (tag ExitWing) → CHANGELEVEL Lev_Tut3b.
            new Beat { Map = "Lev_Tut3", Name = "t3_exit", Scripts = new[] { "exit_tut3", "tut3_exit" }, Event = "ExitWing", ExitTo = "Lev_Tut3b", Ticks = 2400, Shots = new[] { 30, 300, 900 } },
            // Lev_Tut3b — arrival.
            new Beat { Map = "Lev_Tut3b", Name = "t3b_arrival", Scripts = new[] { "tut3b_arrival", "arrival_tut3b", "t3b_arrival" }, Ticks = 900, Shots = new[] { 30, 300, 600, 899 } },
            // Peeves (tut3peeves2, tag PeevesEncounter): stand in the corridor before him.
            new Beat { Map = "Lev_Tut3b", Name = "t3b_peeves", Scripts = new[] { "peeves", "tut3b_peeves" },
                       Teleport = new[] { -200f, -4650f, 560f, 0f }, Event = "PeevesEncounter", Ticks = 600, Shots = new[] { 30, 150, 300, 599 } },
            // A chest: bronzechest17 (-1445,-4264,497).
            // The Malfoy wizard-cracker duel (golden tut3b_malfoy; fallback: the level runs on from the current state).
            new Beat { Map = "Lev_Tut3b", Name = "t3b_malfoy", Scripts = new[] { "tut3b_malfoy" }, Ticks = 300, Shots = new[] { 1, 299 } },
            new Beat { Map = "Lev_Tut3b", Name = "t3b_chest", Scripts = new[] { "tut3b_chest" },
                       Teleport = new[] { -1445f, -4144f, 520f, -16384f }, Tap = new[] { "Alt" }, Ticks = 240, Shots = new[] { 10, 40, 90, 239 } },
            // Exit: CutScene8 (tag Exitlevelcut, bTriggerStarts false: started by touch) at (-449,-667,-256) → CHANGELEVEL Lev2_HogFront.
            new Beat { Map = "Lev_Tut3b", Name = "t3b_exit", Scripts = new[] { "exit_tut3b", "tut3b_exit" }, Teleport = new[] { -449f, -900f, -230f, 16384f }, Hold = new[] { "Up" }, ExitTo = "Lev2_HogFront", Ticks = 1800, Shots = new[] { 30, 300 } },
        };

        [UnityTest, Timeout(3600000)] public IEnumerator M41Tour_Tut3_1Player() => Tour(1);
        [UnityTest, Timeout(3600000)] public IEnumerator M41Tour_Tut3_3Players() => Tour(3);

        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
        static string GoldenDir => Path.Combine(Root, "work", "ref", "hp1", "traces", "m4_1");
        static string ShotsDir => Path.Combine(Root, "work", "ref", "hp1", "shots", "m4_1");

        InputScript _script, _fallback;
        Beat _beat;

        IEnumerator Tour(int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_1"), $"{players}p");
            Directory.CreateDirectory(dir);
            TempSettings();
            var pads = new List<Gamepad>();
            GameSession s = null;
            GameUi ui = null;
            var log = new StringBuilder("beat,shot,tick,map,input,harry_x,harry_y,harry_z,anim,pawn_state,camera,hud_items,numStars,numBeans,sounds_started,music,travel,step_ms_avg,particles,shadows,launcher\n");
            var pfx = new StringBuilder();
            var hud = new StringBuilder();
            var summary = new StringBuilder();
            var mapStart = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (int i = 0; i < players; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"m41tour{i}"));
                var opt = new SessionOptions { Map = "Lev_Tut1b", AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H, JoinGamepads = pads.ToArray() };
                opt.ScriptedInput = (tick, slot) =>
                {
                    if (slot != 0 || _beat == null) return slot == 0 ? PlayerInputFrame.Neutral : (PlayerInputFrame?)null;
                    // As M3: the step run with Sim.Tick = t makes launcher frame t + 1.
                    if (_script != null) return _script.FrameFor(tick + 1);
                    return _fallback != null ? _fallback.FrameFor(tick) : PlayerInputFrame.Neutral;
                };
                s = GameSession.Create(opt);
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                s.Runner.AutoRun = false;
                s.LoadingFrames = 2;
                s.Saves = new SaveStore(Path.Combine(dir, "saves"));
                s.AutoSaves = true;
                if (s.Audio != null) s.Audio.EventLog = new List<string>();
                ui = GameUi.Create(null, true, W, H);
                ui.DebugOverlay = false;
                ui.AttachSession(s);
                yield return Frames(3);

                void Shot(string beat, string kind, string input)
                {
                    string name = $"{beat}_{kind}_t{s.Sim.Tick}.png";
                    var png = s.CapturePng(ui.UiTexture);
                    File.WriteAllBytes(Path.Combine(dir, name), png);
                    string launcher = LauncherCapture(beat, s.Sim.Tick);
                    if (launcher != null) SideBySide(File.ReadAllBytes(launcher), png, Path.Combine(dir, "compare_" + name));
                    Log(log, s, beat, name, input, launcher);
                    HudItems(hud, s, name);
                }

                // ---- Lev_Tut1b → Lev_Tut3 (as M4FlowTour).
                for (int i = 0; i < 120; i++) s.Runner.StepOnce();
                Assert.That(s.HPSim.DebugTriggerEvent("PreBroomTraining"), "event PreBroomTraining");
                int guard = s.Sim.Tick + 12000;
                while (!s.Runner.Paused && s.Sim.Tick < guard) { s.Runner.StepOnce(); if ((s.Sim.Tick & 63) == 0) yield return null; }
                if (!s.Runner.Paused) { s.HPSim.RequestTravelForTest("Lev_Tut2"); s.Runner.StepOnce(); summary.Append("Lev_Tut1b exit: fallback travel\n"); }
                yield return null;
                yield return null;
                if (s.LoadingTravel != null) Shot("flow", "loading", "-");
                yield return null;
                Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut3").IgnoreCase, string.Join(";", s.TravelLog));
                mapStart["Lev_Tut3"] = s.Sim.Snapshot();
                for (int k = 0; k < 30; k++) s.Runner.StepOnce(); // the arrival fades in from black
                s.Runner.ResetInterpolation();
                yield return Frames(2);
                Shot("flow", "arrived", "-");

                string only = null;
                { var args = Environment.GetCommandLineArgs(); for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "-tourBeats") only = args[i + 1]; }
                foreach (var b in Beats())
                {
                    if (only != null && !only.Split(',').Contains(b.Name)) continue;
                    if (!string.Equals(s.Options.Map, b.Map, StringComparison.OrdinalIgnoreCase))
                    {
                        summary.Append($"{b.Name}: skipped (on {s.Options.Map}, beat is on {b.Map})\n");
                        continue;
                    }
                    _beat = b;
                    string golden = b.Scripts.Select(n => Path.Combine(GoldenDir, n + ".input.txt")).FirstOrDefault(File.Exists);
                    _script = golden != null ? InputScript.Load(golden) : null;
                    string input = _script != null ? "golden:" + Path.GetFileName(golden) : "fallback";
                    var origDraw = new List<int>();
                    var simDraw = new List<int>();
                    if (_script != null)
                    {
                        // Golden beats start from the map's arrival state (the launcher loads the map directly).
                        if (mapStart.TryGetValue(b.Map, out var snap)) { s.Sim.Restore(snap); s.Runner.ResetInterpolation(); s.Audio?.StopAll(); }
                        if (b.LessonTrigger != null)
                        {
                            origDraw = DrawFrames(golden.Replace(".input.txt", "_events.csv"), b.LessonTrigger);
                            _script.SegmentStarts.AddRange(origDraw);
                            if (origDraw.Count > 0) input += $" (strokes aligned to Draw, original {string.Join("/", origDraw)})";
                        }
                    }
                    int t0 = s.Sim.Tick;
                    byte[] beforeLesson = null;
                    var shots = new SortedSet<int>();
                    var shotBeat = new Dictionary<int, string>(); // tick → the launcher beat whose capture it pairs with
                    int end;
                    if (_script != null)
                    {
                        end = Math.Max(Math.Max(_script.LastFrame + 60, _script.ExitAfter), t0 + 1);
                        if (b.GoldenTicks != null) foreach (var t in b.GoldenTicks) shots.Add(Math.Min(end - 1, Math.Max(t0 + 1, t)));
                        else for (int k = 0; k < 5; k++) shots.Add(t0 + 1 + (int)((long)(end - 2 - t0) * k / 4));
                        // Every launcher capture of this beat gets a shot at its frame (side by side).
                        foreach (var t in LauncherTicks(b.Name)) if (t > t0 && t < end) shots.Add(t);
                        // ... and so does every capture of another beat recorded in the same script (_shots.txt: t3_block in
                        // wing_complete, t3_exit in tut3_stars_exit), named after that beat.
                        string scriptName = Path.GetFileName(golden).Replace(".input.txt", "");
                        foreach (var kv in ShotScripts())
                            if (kv.Key != b.Name && string.Equals(kv.Value, scriptName, StringComparison.OrdinalIgnoreCase))
                                foreach (var t in LauncherTicks(kv.Key)) if (t > t0 && t < end) { shots.Add(t); shotBeat[t] = kv.Key; }
                        _fallback = null;
                    }
                    else
                    {
                        // A cut scene still running (a partial run starts at the arrival) would move Harry and the camera.
                        for (int k = 0; k < 600 && b.Event == null && s.HPSim.InCutScene(0); k++) s.Runner.StepOnce();
                        t0 = s.Sim.Tick;
                        _fallback = InputScript.Parse(b.Hold.Select(k => $"f{t0} press {k}").Concat(b.Tap.Select(k => $"f{t0} tap {k}")));
                        if (b.Teleport != null && !TeleportCoop(s.HPSim, players, b.Teleport[0], b.Teleport[1], b.Teleport[2], (int)b.Teleport[3], b.CamBack, b.CamUp)) input += " (teleport failed)";
                        // A fallback lesson is undone afterwards (it would stay on screen and hold Harry in later beats).
                        if (b.LessonTrigger != null) beforeLesson = s.Sim.Snapshot();
                        if (b.Event != null) s.HPSim.DebugTriggerEvent(b.Event);
                        s.Runner.ResetInterpolation();
                        end = t0 + b.Ticks;
                        foreach (var o in b.Shots) shots.Add(t0 + o);
                    }

                    string beatMap = s.Options.Map;
                    string lastSlt = "";
                    int travelsBefore = s.TravelLog.Count;
                    int shotIndex = 0;
                    while (s.HPSim != null && s.Sim.Tick < end + (_script?.MaxShift ?? 0) && s.Options.Map == beatMap)
                    {
                        int tick = s.Sim.Tick;
                        if (_script != null)
                        {
                            foreach (var tp in _script.TeleportsAt(tick + 1)) TeleportCoop(s.HPSim, players, tp.X, tp.Y, tp.Z, tp.Yaw, tp.CamBack, tp.CamUp);
                            foreach (var cmd in _script.ExecsAt(tick + 1)) s.HPSim.DebugExec(cmd);
                        }
                        s.Runner.StepOnce();
                        if (origDraw.Count > 0 && s.HPSim != null)
                        {
                            string st = s.HPSim.ActorStateName(b.LessonTrigger) ?? "";
                            if (st == "Draw" && lastSlt != "Draw" && simDraw.Count < origDraw.Count)
                            {
                                simDraw.Add(s.Sim.Tick);
                                _script.SegmentShift[simDraw.Count] = s.Sim.Tick - origDraw[simDraw.Count - 1];
                            }
                            lastSlt = st;
                        }
                        if (s.Runner.Paused) { yield return null; yield return null; continue; }
                        if (shots.Contains(tick + 1))
                        {
                            s.Runner.ResetInterpolation();
                            yield return null;
                            yield return null;
                            Shot(shotBeat.TryGetValue(tick + 1, out var sb) ? sb : b.Name, $"{shotIndex:00}", input);
                            if (s.Particles != null)
                            {
                                var counts = s.Particles.SystemCounts.ToDictionary(x => x.id, x => x.particles);
                                pfx.Append("# ").Append(b.Name).Append(' ').Append(s.Sim.Tick).Append('\n');
                                foreach (var line in s.HPSim.DescribeParticleSystems())
                                {
                                    int id = int.Parse(line.Substring(0, line.IndexOf(' ')), CultureInfo.InvariantCulture);
                                    if (counts.TryGetValue(id, out var c) && c > 0) pfx.Append(c).Append(" live | ").Append(line).Append('\n');
                                    if (line.Contains(" pattern ") && !line.Contains(" pattern 0 "))
                                    {
                                        var all = s.Particles.DescribeParticles(id, 100000);
                                        foreach (var d in all.Take(3)) pfx.Append("        ").Append(d).Append('\n');
                                        // extent of every live particle (F5: the symbol spread over the gesture)
                                        var pts = all.Select(d => d.Substring(5, d.IndexOf(')') - 5).Split(' ').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray()).ToList();
                                        if (pts.Count > 0)
                                            pfx.Append("        extent of ").Append(pts.Count).Append(": x ").Append(F(pts.Min(q => q[0]))).Append("..").Append(F(pts.Max(q => q[0])))
                                               .Append(" y ").Append(F(pts.Min(q => q[1]))).Append("..").Append(F(pts.Max(q => q[1])))
                                               .Append(" z ").Append(F(pts.Min(q => q[2]))).Append("..").Append(F(pts.Max(q => q[2]))).Append('\n');
                                    }
                                }
                            }
                            shotIndex++;
                        }
                        else if ((tick & 63) == 0) yield return null;
                    }
                    // Exit beats: wait for the level change; fallback raises the game's request directly.
                    for (int k = 0; k < 8 && s.Runner.Paused && string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase); k++) yield return null;
                    if (b.ExitTo != null && string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase))
                    {
                        input += " (fallback travel)";
                        s.HPSim.RequestTravelForTest(b.ExitTo);
                        s.Runner.StepOnce();
                        yield return null; yield return null; yield return null;
                    }
                    if (!string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!mapStart.ContainsKey(s.Options.Map)) mapStart[s.Options.Map] = s.Sim.Snapshot();
                        for (int k = 0; k < 30; k++) s.Runner.StepOnce(); // the arrival fades in from black
                        s.Runner.ResetInterpolation();
                        yield return Frames(2);
                        Shot(b.Name, "arrived", "-");
                    }
                    if (beforeLesson != null && string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase))
                    {
                        s.Sim.Restore(beforeLesson);
                        s.Runner.ResetInterpolation();
                        s.Audio?.StopAll();
                        input += " (undone)";
                    }
                    string travel = s.TravelLog.Count > travelsBefore ? s.TravelLog[s.TravelLog.Count - 1] : "none";
                    summary.Append($"{b.Name}: {input}, ticks {t0}..{s.Sim?.Tick}, {shotIndex} shot(s), map {s.Options.Map}, travel {travel}" +
                                   (origDraw.Count > 0 ? $", Draw sim {string.Join("/", simDraw)} orig {string.Join("/", origDraw)}" : "") + "\n");
                    Debug.Log($"[M41Tour] {players}p {b.Name}: {input}, map {s.Options.Map}, travel {travel}");
                    _beat = null; _script = null; _fallback = null;
                }
                summary.Append("travel: ").Append(string.Join(" ", s.TravelLog)).Append("\nskips: ").Append(string.Join(" ", s.SkipLog))
                       .Append("\nsaves: ").Append(string.Join(" ", s.SaveLog)).Append('\n');
                File.WriteAllText(Path.Combine(dir, "unported.txt"), string.Join("\n", HP.Game.HP1.Unported.Calls().Select(kv => $"{kv.Value,8} {kv.Key}")));
                if (only != null) yield break; // a partial run (-tourBeats) is evidence only
                Assert.That(s.TravelLog.Any(t => t.StartsWith("Lev_Tut3→Lev_Tut3b", StringComparison.OrdinalIgnoreCase)), "Lev_Tut3 exits into Lev_Tut3b: " + string.Join(";", s.TravelLog));
                Assert.That(s.Options.Map, Is.EqualTo("Lev2_HogFront").IgnoreCase, "Lev_Tut3b exits into Chapter 2: " + string.Join(";", s.TravelLog));
                Assert.That(Enumerable.Range(0, players).Count(k => s.Sim.HasPlayer(k)), Is.EqualTo(players), "every player travelled");
            }
            finally
            {
                File.WriteAllText(Path.Combine(dir, "tour.csv"), log.ToString());
                File.WriteAllText(Path.Combine(dir, "tour.txt"), summary.ToString());
                File.WriteAllText(Path.Combine(dir, "particles.txt"), pfx.ToString());
                File.WriteAllText(Path.Combine(dir, "hud.txt"), hud.ToString());
                if (s?.Audio?.EventLog != null)
                    File.WriteAllText(Path.Combine(dir, "sounds.csv"), "tick,actor,sound,slot,nooverride,volume,radius,result\n" + string.Join("\n", s.Audio.EventLog));
                _beat = null; _script = null; _fallback = null;
                if (ui != null) UnityEngine.Object.Destroy(ui.gameObject);
                if (s != null) UnityEngine.Object.Destroy(s.gameObject);
                foreach (var p in pads) if (p.added) InputSystem.RemoveDevice(p);
                DestroySettings();
                GameContentSource.Shared?.ClearUnityObjects();
            }
        }

        /// <summary>A launcher capture of this beat at this tick (&lt;beat&gt;*_f&lt;tick&gt;.png, tick zero-padded to 5 or not).</summary>
        static string LauncherCapture(string beat, int tick)
        {
            if (!Directory.Exists(ShotsDir)) return null;
            string a = $"_f{tick:00000}.png", b = $"_f{tick}.png";
            return Directory.GetFiles(ShotsDir, beat + "*.png").FirstOrDefault(f => f.EndsWith(a, StringComparison.OrdinalIgnoreCase) || f.EndsWith(b, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The launcher captures' beat → recording (work\ref\hp1\shots\m4_1\_shots.txt, tab separated).</summary>
        static Dictionary<string, string> ShotScripts()
        {
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string f = Path.Combine(ShotsDir, "_shots.txt");
            if (!File.Exists(f)) return res;
            foreach (var line in File.ReadAllLines(f))
            {
                var p = line.Split('\t');
                if (p.Length >= 2 && p[0].Length > 0 && !p[0].StartsWith("#")) res[p[0].Trim()] = p[1].Trim();
            }
            return res;
        }

        /// <summary>Frames of the launcher captures of <paramref name="beat"/> (&lt;beat&gt;_f&lt;tick&gt;.png).</summary>
        static IEnumerable<int> LauncherTicks(string beat)
        {
            if (!Directory.Exists(ShotsDir)) yield break;
            foreach (var f in Directory.GetFiles(ShotsDir, beat + "_f*.png"))
            {
                string n = Path.GetFileNameWithoutExtension(f);
                if (int.TryParse(n.Substring(n.LastIndexOf("_f", StringComparison.Ordinal) + 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t)) yield return t;
            }
        }

        static void SideBySide(byte[] launcher, byte[] ours, string path)
        {
            const int w = 640, h = 480;
            var a = new Texture2D(2, 2); a.LoadImage(launcher);
            var b = new Texture2D(2, 2); b.LoadImage(ours);
            var o = new Texture2D(2 * w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    o.SetPixel(x, y, a.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h));
                    // ours wider than 4:3 (Hor+): show its central 4:3 part; a 4:3 shot maps 1:1
                    float u = 0.5f + ((x + 0.5f) / w - 0.5f) * (4f / 3f) / ((float)b.width / b.height);
                    o.SetPixel(w + x, y, b.GetPixelBilinear(u, (y + 0.5f) / h));
                }
            o.Apply();
            File.WriteAllBytes(path, o.EncodeToPNG());
            UnityEngine.Object.Destroy(a); UnityEngine.Object.Destroy(b); UnityEngine.Object.Destroy(o);
        }

        /// <summary>Frames at which the recording's lesson trigger entered state Draw (trace &lt;beat&gt;_events.csv).</summary>
        static List<int> DrawFrames(string eventsCsv, string trigger)
        {
            var res = new List<int>();
            if (!File.Exists(eventsCsv)) return res;
            using (var fs = new FileStream(eventsCsv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var rd = new StreamReader(fs))
            {
                rd.ReadLine();
                string line;
                string key = ",set," + trigger + ",";
                while ((line = rd.ReadLine()) != null)
                {
                    if (!line.Contains(key)) continue;
                    var p = line.Split(',');
                    if (p.Length >= 7 && p[5] == "@State" && p[6] == "Draw" && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)) res.Add(f);
                }
            }
            return res;
        }

        static bool TeleportCoop(HPSimulation sim, int players, float x, float y, float z, int yaw, float back, float up)
        {
            bool ok = true;
            double a = yaw * Math.PI / 32768;
            float rx = (float)-Math.Sin(a), ry = (float)Math.Cos(a);
            for (int k = 0; k < players; k++)
            {
                float side = k == 0 ? 0f : k == 1 ? 60f : -60f;
                ok &= sim.Teleport(k, x + rx * side, y + ry * side, z, yaw, back, up);
            }
            return ok;
        }

        static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);

        /// <summary>Player 1's HUD items of a shot (texture, flags, rectangle, colour, whether the texture uploads).</summary>
        static void HudItems(StringBuilder hud, GameSession s, string shot)
        {
            var f = s.Hud?.FrameOf(0);
            hud.Append(shot).Append(": ").Append(f != null ? f.Items.Count : -1).Append(" items\n");
            if (f == null) return;
            var src = s.Level != null ? s.Level.Source : null;
            foreach (var it in f.Items)
            {
                if (it.Texture != null && it.Texture.IndexOf("Font", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                string up;
                try { var a = src?.Textures.Get(it.Texture, (it.PolyFlags & 2) != 0 ? true : (bool?)false); up = a?.Texture != null ? $"{a.Texture.width}x{a.Texture.height}" : "null"; }
                catch (Exception ex) { up = "ex " + ex.Message; }
                hud.Append("  ").Append(it.Texture).Append(" flags 0x").Append(it.PolyFlags.ToString("x"))
                   .Append(" at ").Append(F(it.X)).Append(',').Append(F(it.Y)).Append(' ').Append(F(it.W)).Append('x').Append(F(it.H))
                   .Append(" uv ").Append(F(it.U)).Append(',').Append(F(it.V)).Append(' ').Append(F(it.UL)).Append('x').Append(F(it.VL))
                   .Append(" rgba ").Append(it.R).Append(',').Append(it.G).Append(',').Append(it.B).Append(',').Append(it.A)
                   .Append(" upload ").Append(up).Append('\n');
            }
        }

        static void Log(StringBuilder log, GameSession s, string beat, string shot, string input, string launcher)
        {
            var sim = s.HPSim;
            float x = 0, y = 0, z = 0;
            string anim = "", cam = "";
            var p1 = s.Locals.Players.FirstOrDefault(p => p.Slot == 0);
            if (p1?.View != null && p1.View.HasTarget) { x = p1.View.Target.X; y = p1.View.Target.Y; z = p1.View.Target.Z; anim = p1.View.Target.AnimSequence; cam = p1.View.CameraSource; }
            log.Append(beat).Append(',').Append(shot).Append(',').Append(s.Sim?.Tick ?? 0).Append(',').Append(s.Options.Map).Append(',').Append(input.Replace(',', ';')).Append(',')
               .Append(F(x)).Append(',').Append(F(y)).Append(',').Append(F(z)).Append(',').Append(anim).Append(',').Append(sim?.PawnState(0) ?? "").Append(',').Append(cam).Append(',')
               .Append(s.Hud?.FrameOf(0)?.Items.Count ?? -1).Append(',').Append(sim?.PawnField(0, "numStars")?.ToString() ?? "").Append(',').Append(sim?.PawnField(0, "numBeans")?.ToString() ?? "").Append(',')
               .Append(s.Audio?.Started ?? 0).Append(',').Append(s.Audio?.Music.CurrentSong ?? "").Append(',').Append(string.Join(" ", s.TravelLog)).Append(',')
               .Append(s.Runner.AvgStepMs.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
               .Append(s.Particles != null ? s.Particles.LiveParticles : -1).Append(',').Append(s.Shadows != null ? s.Shadows.Drawn : -1).Append(',')
               .Append(launcher != null ? Path.GetFileName(launcher) : "").Append('\n');
        }
    }
}
