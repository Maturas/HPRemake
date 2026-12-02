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
    /// M4.2 tour (M4.2.md §3): Chapter 2 from Lev2_HogFront (loaded directly with the travel values of the golden chain,
    /// as the launcher records) → Lev2_Inc_A → Lev2_Inc_B → Lev2_HogFront_2 → [Lev2_RemChase skipped] → Lev2_HogFront_3 →
    /// Lev2_Fire2 → Lev2_fire1 → [Lev2_Quid1 skipped] → Lev3_Intro, with 1 and 3 players, rendered offscreen with the
    /// game's HUD into work\tour\m4_2\&lt;n&gt;p\ (beat screenshots, tour.csv, sounds.csv, particles.txt, hud.txt).
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter M42Tour
    /// Inputs as the M4.1 tour: a beat with a golden input script (work\ref\hp1\traces\m4_2\&lt;name&gt;.input.txt) restores
    /// the map's arrival snapshot and replays it; otherwise its fallback (teleport next to the creature facing it, the
    /// cast sequence of the traces — LeftMouse held, Down to pick the target, release — repeated, or an event fired as the
    /// player). Launcher captures work\ref\hp1\shots\m4_2\&lt;beat&gt;*_f&lt;tick&gt;.png get side-by-sides (launcher | ours).
    /// </summary>
    public sealed class M42TourPlayModeTests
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
            /// <summary>Fallback casts: the traces' sequence (press LeftMouse, Down 2..8, release at 14) every CastEvery ticks.</summary>
            public int Casts, CastEvery = 90, CastFrom = 20;
            public string Event;
            public int Ticks = 120;
            public int[] Shots = { 119 };
            /// <summary>Exit beat: the map the level change leads to (fallback: the request is raised directly after Ticks).</summary>
            public string ExitTo;
        }

        // Positions from the maps (work\convert\hp1\levels\<map>\actors.json); yaw in UU (0 = +X, 16384 = +Y, 32768 = −X, −16384 = −Y).
        static List<Beat> Beats() => new List<Beat>
        {
            // ---- Lev2_HogFront (golden scripts of the trace agent).
            new Beat { Map = "Lev2_HogFront", Name = "hf_arrival", Scripts = new[] { "hf_arrival" }, GoldenTicks = new[] { 60, 385, 900, 1500, 2107, 2190 }, Ticks = 2200, Shots = new[] { 60, 900, 2199 } },
            new Beat { Map = "Lev2_HogFront", Name = "hf_fredgeorge", Scripts = new[] { "hf_fredgeorge" }, GoldenTicks = new[] { 2200, 2600, 2963, 3450, 4300, 4600, 4800 } },
            new Beat { Map = "Lev2_HogFront", Name = "hf_gnomes", Scripts = new[] { "hf_gnomes" }, GoldenTicks = new[] { 2190, 2250, 2370, 2500, 2700, 3000, 3400, 3800 } },
            new Beat { Map = "Lev2_HogFront", Name = "hf_snail", Scripts = new[] { "hf_snail" }, GoldenTicks = new[] { 2130, 2300, 2437, 2545, 2560, 2650, 3000, 3300 } },
            new Beat { Map = "Lev2_HogFront", Name = "hf_tentacula", Scripts = new[] { "hf_tentacula" }, GoldenTicks = new[] { 2130, 2300, 2450, 2550, 2650, 2790 } },
            new Beat { Map = "Lev2_HogFront", Name = "hf_exit", Scripts = new[] { "hf_exit" }, ExitTo = "Lev2_Inc_A", Ticks = 600, Shots = new[] { 60 } },
            // ---- Lev2_Inc_A (fallbacks until the traces land).
            new Beat { Map = "Lev2_Inc_A", Name = "inca_arrival", Scripts = new[] { "inca_arrival" }, Ticks = 1200, Shots = new[] { 30, 400, 800, 1199 } },
            new Beat { Map = "Lev2_Inc_A", Name = "inca_lesson", Scripts = new[] { "inca_lesson" }, LessonTrigger = "SpellLearnTrigger1",
                       Teleport = new[] { -725f, 228f, -20f, -16384f }, Event = "SpellLearnTrigger", Ticks = 600, Shots = new[] { 30, 200, 599 } },
            new Beat { Map = "Lev2_Inc_A", Name = "inca_snare", Scripts = new[] { "inca_snare" },
                       Teleport = new[] { -2035f, -1540f, 20f, 32768f }, Event = "DevilsSnareEncounter", Casts = 8, Ticks = 900, Shots = new[] { 10, 60, 200, 400, 899 } },
            new Beat { Map = "Lev2_Inc_A", Name = "inca_doxie", Scripts = new[] { "inca_doxie" },
                       Teleport = new[] { -1191f, -1035f, 20f, 16384f }, Event = "doxieCV", Casts = 6, CastEvery = 60, Ticks = 480, Shots = new[] { 10, 60, 150, 300, 479 } },
            new Beat { Map = "Lev2_Inc_A", Name = "inca_spiky", Scripts = new[] { "inca_spiky" },
                       Teleport = new[] { -256f, -1144f, -70f, 16384f }, Casts = 3, Ticks = 400, Shots = new[] { 10, 40, 120, 250, 399 } },
            new Beat { Map = "Lev2_Inc_A", Name = "inca_vt1", Scripts = new[] { "inca_vt1" },
                       Teleport = new[] { 981f, -2082f, -50f, 16384f }, Casts = 2, CastEvery = 200, Ticks = 500, Shots = new[] { 10, 50, 150, 300, 499 } },
            new Beat { Map = "Lev2_Inc_A", Name = "inca_exit", Scripts = new[] { "inca_exit" }, ExitTo = "Lev2_Inc_B", Ticks = 60, Shots = new[] { 30 } },
            // ---- Lev2_Inc_B.
            new Beat { Map = "Lev2_Inc_B", Name = "incb_arrival", Scripts = new[] { "incb_arrival" }, Ticks = 900, Shots = new[] { 30, 300, 899 } },
            new Beat { Map = "Lev2_Inc_B", Name = "incb_canary", Scripts = new[] { "incb_canary" },
                       Teleport = new[] { -5115f, 2346f, 100f, 16384f }, Ticks = 360, Shots = new[] { 10, 60, 180, 359 } },
            new Beat { Map = "Lev2_Inc_B", Name = "incb_vt2", Scripts = new[] { "incb_vt2" },
                       Teleport = new[] { -1680f, 4502f, 100f, 32768f }, Casts = 2, CastEvery = 150, Ticks = 400, Shots = new[] { 10, 40, 100, 200, 399 } },
            new Beat { Map = "Lev2_Inc_B", Name = "incb_exit", Scripts = new[] { "incb_exit" }, ExitTo = "Lev2_HogFront_2", Ticks = 60, Shots = new[] { 30 } },
            // ---- Lev2_HogFront_2 → (Lev2_RemChase, broom: skipped) → Lev2_HogFront_3.
            new Beat { Map = "Lev2_HogFront_2", Name = "hf2_arrival", Scripts = new[] { "hf2_arrival" }, Ticks = 1500, Shots = new[] { 30, 500, 1000, 1499 } },
            new Beat { Map = "Lev2_HogFront_2", Name = "hf2_exit", Scripts = new[] { "hf2_exit" }, ExitTo = "Lev2_RemChase", Ticks = 60, Shots = new[] { 30 } },
            new Beat { Map = "Lev2_HogFront_3", Name = "hf3_arrival", Scripts = new[] { "hf3_arrival" }, Ticks = 1500, Shots = new[] { 30, 500, 1000, 1499 } },
            new Beat { Map = "Lev2_HogFront_3", Name = "hf3_exit", Scripts = new[] { "hf3_exit" }, ExitTo = "Lev2_Fire2", Ticks = 60, Shots = new[] { 30 } },
            // ---- Lev2_Fire2.
            new Beat { Map = "Lev2_Fire2", Name = "f2_arrival", Scripts = new[] { "f2_arrival" }, Ticks = 1200, Shots = new[] { 30, 400, 800, 1199 } },
            new Beat { Map = "Lev2_Fire2", Name = "f2_log", Scripts = new[] { "f2_log" },
                       Teleport = new[] { -3f, -926f, 30f, -16384f }, Casts = 1, Ticks = 600, Shots = new[] { 10, 60, 200, 400, 599 } },
            new Beat { Map = "Lev2_Fire2", Name = "f2_doxies", Scripts = new[] { "f2_doxies" },
                       Teleport = new[] { 1277f, -2238f, 560f, -16384f }, Casts = 5, CastEvery = 60, Ticks = 420, Shots = new[] { 10, 80, 200, 419 } },
            new Beat { Map = "Lev2_Fire2", Name = "f2_creatures", Scripts = new[] { "f2_creatures" },
                       Teleport = new[] { -672f, -1788f, 560f, -16384f }, Casts = 3, Ticks = 400, Shots = new[] { 10, 60, 200, 399 } },
            new Beat { Map = "Lev2_Fire2", Name = "f2_exit", Scripts = new[] { "f2_exit" }, ExitTo = "Lev2_fire1", Ticks = 60, Shots = new[] { 30 } },
            // ---- Lev2_fire1.
            new Beat { Map = "Lev2_fire1", Name = "f1_arrival", Scripts = new[] { "f1_arrival" }, Ticks = 1200, Shots = new[] { 30, 400, 800, 1199 } },
            new Beat { Map = "Lev2_fire1", Name = "f1_seedplant", Scripts = new[] { "f1_seedplant" },
                       Teleport = new[] { 3769f, -1710f, 60f, 32768f }, Casts = 2, CastEvery = 240, Ticks = 720, Shots = new[] { 10, 40, 120, 300, 500, 719 } },
            new Beat { Map = "Lev2_fire1", Name = "f1_firecrab", Scripts = new[] { "f1_firecrab" },
                       Teleport = new[] { 6176f, -3814f, -100f, -16384f }, Casts = 4, CastEvery = 120, Ticks = 600, Shots = new[] { 10, 60, 200, 400, 599 } },
            new Beat { Map = "Lev2_fire1", Name = "f1_boulder", Scripts = new[] { "f1_boulder" },
                       Teleport = new[] { 5016f, -4070f, 170f, 0f }, Casts = 1, Ticks = 600, Shots = new[] { 10, 60, 200, 599 } },
            new Beat { Map = "Lev2_fire1", Name = "f1_hut", Scripts = new[] { "f1_hut" },
                       Teleport = new[] { -5156f, -9100f, 60f, 16384f }, Hold = new[] { "Up" }, Ticks = 240, Shots = new[] { 10, 60, 239 } },
            new Beat { Map = "Lev2_fire1", Name = "f1_hatch", Scripts = new[] { "f1_hatch" }, Event = "NorbertHatchCutscene", ExitTo = "Lev2_Quid1", Ticks = 3600, Shots = new[] { 30, 300, 900, 1500, 2400 } },
        };

        [UnityTest, Timeout(5400000)] public IEnumerator M42Tour_Chapter2_1Player() => Tour(1);
        [UnityTest, Timeout(5400000)] public IEnumerator M42Tour_Chapter2_3Players() => Tour(3);


        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
        static string GoldenDir => Path.Combine(Root, "work", "ref", "hp1", "traces", "m4_2");
        static string ShotsDir => Path.Combine(Root, "work", "ref", "hp1", "shots", "m4_2");

        InputScript _script, _fallback;
        Beat _beat;

        IEnumerator Tour(int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_2"), $"{players}p");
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
                for (int i = 0; i < players; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"m42tour{i}"));
                var opt = new SessionOptions { Map = "Lev2_HogFront", AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H, JoinGamepads = pads.ToArray() };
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

                // ---- Lev2_HogFront loaded directly (as the launcher records Chapter 2), its start state kept for golden beats.
                mapStart["Lev2_HogFront"] = s.Sim.Snapshot();
                for (int k = 0; k < 30; k++) s.Runner.StepOnce();
                s.Runner.ResetInterpolation();
                yield return Frames(2);
                Shot("flow", "start", "-");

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
                        for (int k = 0; k < 600 && b.Event == null && !b.Name.EndsWith("_arrival") && s.HPSim.InCutScene(0); k++) s.Runner.StepOnce();
                        t0 = s.Sim.Tick;
                        var lines = b.Hold.Select(k => $"f{t0} press {k}").Concat(b.Tap.Select(k => $"f{t0} tap {k}")).ToList();
                        for (int c = 0; c < b.Casts; c++)
                        {
                            int at = t0 + b.CastFrom + c * b.CastEvery;
                            lines.Add($"f{at} press LeftMouse"); lines.Add($"f{at + 2} press Down"); lines.Add($"f{at + 8} release Down"); lines.Add($"f{at + 14} release LeftMouse");
                        }
                        _fallback = InputScript.Parse(lines);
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
                        // Inc_A's lesson also starts by itself after the arrival: end it (SpellLearnTrigger.Destroyed
                        // restores Harry and the camera and fires its Event) so the later beats are not under it.
                        bool ended = s.HPSim.DebugDestroyActor(b.LessonTrigger);
                        for (int k = 0; k < 120; k++) s.Runner.StepOnce();
                        s.Runner.ResetInterpolation();
                        input += ended ? " (lesson ended)" : " (lesson trigger not found)";
                    }
                    string travel = s.TravelLog.Count > travelsBefore ? s.TravelLog[s.TravelLog.Count - 1] : "none";
                    summary.Append($"{b.Name}: {input}, ticks {t0}..{s.Sim?.Tick}, {shotIndex} shot(s), map {s.Options.Map}, travel {travel}" +
                                   (origDraw.Count > 0 ? $", Draw sim {string.Join("/", simDraw)} orig {string.Join("/", origDraw)}" : "") + "\n");
                    Debug.Log($"[M42Tour] {players}p {b.Name}: {input}, map {s.Options.Map}, travel {travel}");
                    _beat = null; _script = null; _fallback = null;
                }
                summary.Append("travel: ").Append(string.Join(" ", s.TravelLog)).Append("\nskips: ").Append(string.Join(" ", s.SkipLog))
                       .Append("\nsaves: ").Append(string.Join(" ", s.SaveLog)).Append('\n');
                File.WriteAllText(Path.Combine(dir, "unported.txt"), string.Join("\n", HP.Game.HP1.Unported.Calls().Select(kv => $"{kv.Value,8} {kv.Key}")));
                if (only != null) yield break; // a partial run (-tourBeats) is evidence only
                foreach (var hop in new[] { "Lev2_HogFront→Lev2_Inc_A", "Lev2_Inc_A→Lev2_Inc_B", "Lev2_Inc_B→Lev2_HogFront_2", "Lev2_HogFront_2→Lev2_HogFront_3", "Lev2_HogFront_3→Lev2_Fire2" })
                    Assert.That(s.TravelLog.Any(t => t.StartsWith(hop, StringComparison.OrdinalIgnoreCase)), hop + ": " + string.Join(";", s.TravelLog));
                Assert.That(s.SkipLog.Any(t => t.StartsWith("Lev2_RemChase", StringComparison.OrdinalIgnoreCase)), "Lev2_RemChase (broom) skipped: " + string.Join(";", s.SkipLog));
                Assert.That(s.Options.Map, Is.EqualTo("Lev3_Intro").IgnoreCase, "fire1 exits (Lev2_Quid1 skipped) into Chapter 3: " + string.Join(";", s.TravelLog));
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
