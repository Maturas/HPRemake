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
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// The chapter tour of M4.2 (M42TourPlayModeTests) as a reusable runner for M4.3/M4.4 (M43TourPlayModeTests,
    /// M44TourPlayModeTests): a chain of maps from a start map loaded directly, beats with golden input scripts
    /// (work\ref\hp1\traces\&lt;chunk&gt;\&lt;name&gt;.input.txt) or fallbacks, offscreen captures with the game's HUD into
    /// work\tour\&lt;chunk&gt;\&lt;n&gt;p\, side-by-sides with launcher captures (work\ref\hp1\shots\&lt;chunk&gt;\&lt;beat&gt;*_f&lt;tick&gt;.png).
    /// Additions over M4.2: exit beats can start the map's own exit actor (the M4 flow tests' rule), beats can teleport
    /// next to a live actor, run console "set" commands, wait for the game's slot reload (caught / clubbed Harry), and the
    /// log records the M4.3/M4.4 presentation state (opacity of Harry and wand, moving lights, translucent actors, each
    /// player's camera actor).
    /// </summary>
    public sealed class ChapterTour
    {
        public const int W = 1280, H = 960;

        public sealed class Beat
        {
            public string Map, Name;
            public string[] Scripts = Array.Empty<string>();
            public string LessonTrigger;
            public int[] GoldenTicks;
            // fallback
            public float[] Teleport;
            /// <summary>Teleport next to this live actor (Teleport ignored): <see cref="NearDist"/> from it toward Harry, facing it.</summary>
            public string Near;
            public float NearDist = 160f;
            /// <summary>Height above the actor's centre (Harry then lands: a small or floating actor's centre is not Harry's).</summary>
            public float NearDz = 50f;
            public float CamBack = 200f, CamUp = 60f;
            public string[] Hold = Array.Empty<string>();
            public string[] Tap = Array.Empty<string>();
            public int Casts, CastEvery = 90, CastFrom = 20;
            public string Event;
            /// <summary>Named actors started at the beat's start (DebugStartActor: touch a cut scene, trigger anything else).</summary>
            public string[] Start = Array.Empty<string>();
            /// <summary>Console "set" commands at the beat's start (HPSimulation.DebugExec).</summary>
            public string[] Execs = Array.Empty<string>();
            public int Ticks = 120;
            public int[] Shots = { 119 };
            public string ExitTo;
            /// <summary>Exit beats: the map's exit actor to start (cut scene / trigger), before the fallback travel.</summary>
            public string ExitActor;
            /// <summary>The beat ends with the game's slot reload (LoadSelectedSlot): the tour waits for it.</summary>
            public bool ExpectReload;
            /// <summary>Script classes counted at every shot (tour log).</summary>
            public string[] Watch = Array.Empty<string>();
            /// <summary>Skip the wait for a running cut scene before a fallback beat.</summary>
            public bool NoCutWait;
            /// <summary>
            /// Catch-bar games (HPBase.baseQHudGame: the flying key, the Snitch): the bar's aim points come from the RNG, which
            /// differs from the recording's, so the recorded Ctrl rarely meets the window. With this set the tour presses
            /// Ctrl (Jump → bBroomAction) on the first tick the bar is inside the catch window (iTargetPos &lt; iCatchPos), as
            /// the recording's press did, once per catch game.
            /// </summary>
            public bool CatchAssist;
        }

        public string Chunk, StartMap;
        public List<Beat> Beats;
        /// <summary>Assertions on the finished session (full runs only; inside the run, before the session is destroyed).</summary>
        public Action<GameSession> Check;
        /// <summary>Called after every shot (presentation checks over a whole run).</summary>
        public Action<GameSession> OnShot;
        /// <summary>Called when a beat's own input ends, before its exit (still on the beat's map unless the script travelled).</summary>
        public Action<GameSession, Beat> OnBeatEnd;
        /// <summary>Output folder prefix (work\tour\&lt;chunk&gt;\&lt;OutName&gt;_&lt;n&gt;p); null = &lt;n&gt;p.</summary>
        public string OutName;
        public readonly StringBuilder Summary = new StringBuilder();
        public GameSession Session;
        public readonly List<string> Reloads = new List<string>();
        /// <summary>Per beat and player: camera actor id and distance from that player's camera to its own Harry / player 1's Harry.</summary>
        public readonly List<string> CameraLog = new List<string>();
        /// <summary>Beat name → (shots taken, translucent actors seen, max moving lights, wand drawn).</summary>
        public readonly Dictionary<string, (int shots, int translucent, int lights, bool wand)> BeatStats = new Dictionary<string, (int, int, int, bool)>();

        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
        string GoldenDir => Path.Combine(Root, "work", "ref", "hp1", "traces", Chunk);
        string ShotsDir => Path.Combine(Root, "work", "ref", "hp1", "shots", Chunk);

        InputScript _script, _fallback;
        bool _assistTap;
        Beat _beat;

        public IEnumerator Run(int players)
        {
            string dir = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir(Chunk), OutName != null ? $"{OutName}_{players}p" : $"{players}p");
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
            TempSettings();
            var pads = new List<Gamepad>();
            GameSession s = null;
            GameUi ui = null;
            var log = new StringBuilder("beat,shot,tick,map,input,harry_x,harry_y,harry_z,anim,pawn_state,camera,hud_items,opacity,wand_opacity,drawn_transparency,wand_drawn,dyn_lights,translucent_actors,watch,sounds_started,music,step_ms_avg,particles,launcher,lights,translucent\n");
            var pfx = new StringBuilder();
            var hud = new StringBuilder();
            var mapStart = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (int i = 0; i < players; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"{Chunk}tour{i}"));
                var opt = new SessionOptions { Map = StartMap, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H, JoinGamepads = pads.ToArray() };
                opt.ScriptedInput = (tick, slot) =>
                {
                    if (slot != 0 || _beat == null) return slot == 0 ? PlayerInputFrame.Neutral : (PlayerInputFrame?)null;
                    if (_script != null)
                    {
                        var fr = _script.FrameFor(tick + 1);
                        if (_assistTap) { fr.Buttons |= PlayerButtons.Jump; fr.Pressed |= PlayerButtons.Jump; fr.aUp += 1f; }
                        return fr;
                    }
                    return _fallback != null ? _fallback.FrameFor(tick) : PlayerInputFrame.Neutral;
                };
                s = GameSession.Create(opt);
                Session = s;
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
                    OnShot?.Invoke(s);
                    var st = BeatStats.TryGetValue(beat, out var o) ? o : (0, 0, 0, false);
                    int h1 = HarryId(s, 0);
                    BeatStats[beat] = (st.Item1 + 1, Math.Max(st.Item2, s.Presenter.TranslucentActors), Math.Max(st.Item3, s.Presenter.DynamicLights), st.Item4 || (h1 > 0 && s.Presenter.WeaponOf(h1) != null));
                }

                mapStart[StartMap] = s.Sim.Snapshot();
                for (int k = 0; k < 30; k++) s.Runner.StepOnce();
                s.Runner.ResetInterpolation();
                yield return Frames(2);
                Shot("flow", "start", "-");

                string only = null;
                { var args = Environment.GetCommandLineArgs(); for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "-tourBeats") only = args[i + 1]; }
                foreach (var b in Beats)
                {
                    if (only != null && !only.Split(',').Contains(b.Name)) continue;
                    if (!string.Equals(s.Options.Map, b.Map, StringComparison.OrdinalIgnoreCase))
                    {
                        Summary.Append($"{b.Name}: skipped (on {s.Options.Map}, beat is on {b.Map})\n");
                        continue;
                    }
                    _beat = b;
                    string golden = b.Scripts.Select(n => Path.Combine(GoldenDir, n + ".input.txt")).FirstOrDefault(File.Exists);
                    _script = golden != null ? InputScript.Load(golden) : null;
                    string input = _script != null ? "golden:" + Path.GetFileName(golden) : "fallback";
                    int loadsBefore = s.LoadLog.Count;
                    if (_script != null && mapStart.TryGetValue(b.Map, out var snap)) { s.Sim.Restore(snap); s.Runner.ResetInterpolation(); s.Audio?.StopAll(); }
                    var origDraw = new List<int>();
                    var simDraw = new List<int>();
                    string lastSlt = "";
                    if (_script != null && b.LessonTrigger != null)
                    {
                        // Lessons: the recorded strokes start at the original's Draw frames (M4.2 rule), shifted to ours.
                        origDraw = DrawFrames(golden.Replace(".input.txt", "_events.csv"), b.LessonTrigger);
                        _script.SegmentStarts.AddRange(origDraw);
                        if (origDraw.Count > 0) input += $" (strokes aligned to Draw, original {string.Join("/", origDraw)})";
                    }
                    var shotBeat = new Dictionary<int, string>();
                    int t0 = s.Sim.Tick;
                    byte[] beforeLesson = null;
                    var shots = new SortedSet<int>();
                    int end;
                    if (_script != null)
                    {
                        end = Math.Max(Math.Max(_script.LastFrame + 60, _script.ExitAfter), t0 + 1);
                        if (b.GoldenTicks != null) foreach (var t in b.GoldenTicks) shots.Add(Math.Min(end - 1, Math.Max(t0 + 1, t)));
                        else for (int k = 0; k < 5; k++) shots.Add(t0 + 1 + (int)((long)(end - 2 - t0) * k / 4));
                        foreach (var t in LauncherTicks(b.Name)) if (t > t0 && t < end) shots.Add(t);
                        // Captures of other beats recorded in the same script (_shots.txt: capture → script), named after the capture.
                        string scriptName = Path.GetFileName(golden).Replace(".input.txt", "");
                        foreach (var kv in ShotScripts())
                            if (kv.Key != b.Name && string.Equals(kv.Value, scriptName, StringComparison.OrdinalIgnoreCase))
                                foreach (var t in LauncherTicks(kv.Key)) if (t > t0 && t < end) { shots.Add(t); shotBeat[t] = kv.Key; }
                        _fallback = null;
                    }
                    else
                    {
                        // A cut scene still running (an arrival, a reload's level start) would hold Harry and the camera:
                        // its lines are skipped with the game's own CutSkip (our cut-scene skip option, owner F6).
                        int skipped = 0;
                        for (int k = 0; k < 1200 && !b.NoCutWait && !b.Name.EndsWith("_arrival") && HarryInCutScene(s); k++) { skipped += s.HPSim.SkipCutSceneLines(); s.Runner.StepOnce(); }
                        if (skipped > 0) input += $" (cut-scene lines skipped {skipped})";
                        t0 = s.Sim.Tick;
                        var lines = b.Hold.Select(k => $"f{t0} press {k}").Concat(b.Tap.Select(k => $"f{t0} tap {k}")).ToList();
                        for (int c = 0; c < b.Casts; c++)
                        {
                            int at = t0 + b.CastFrom + c * b.CastEvery;
                            lines.Add($"f{at} press LeftMouse"); lines.Add($"f{at + 2} press Down"); lines.Add($"f{at + 8} release Down"); lines.Add($"f{at + 14} release LeftMouse");
                        }
                        _fallback = InputScript.Parse(lines);
                        foreach (var e in b.Execs) s.HPSim.DebugExec(e);
                        if (b.Near != null)
                        {
                            var hp = s.Locals.Players.FirstOrDefault(x => x.Slot == 0);
                            if (s.HPSim.TryActorLocation(b.Near, out float ax, out float ay, out float az) && hp?.View != null && hp.View.HasTarget)
                            {
                                float hx = hp.View.Target.X, hy = hp.View.Target.Y;
                                float dx = hx - ax, dy = hy - ay, len = Mathf.Sqrt(dx * dx + dy * dy);
                                if (len < 1f) { dx = -1f; dy = 0f; len = 1f; }
                                float px = ax + dx / len * b.NearDist, py = ay + dy / len * b.NearDist;
                                int yaw = Mathf.RoundToInt(Mathf.Atan2(ay - py, ax - px) * 32768f / Mathf.PI);
                                if (!TeleportCoop(s.HPSim, players, px, py, az + b.NearDz, yaw, b.CamBack, b.CamUp)) input += " (near-teleport failed)";
                                else input += $" (near {b.Near} at {F(ax)},{F(ay)},{F(az)})";
                            }
                            else input += $" ({b.Near} not found)";
                        }
                        else if (b.Teleport != null && !TeleportCoop(s.HPSim, players, b.Teleport[0], b.Teleport[1], b.Teleport[2], (int)b.Teleport[3], b.CamBack, b.CamUp)) input += " (teleport failed)";
                        if (b.LessonTrigger != null) beforeLesson = s.Sim.Snapshot();
                        if (b.Event != null) s.HPSim.DebugTriggerEvent(b.Event);
                        foreach (var a in b.Start) if (!s.HPSim.DebugStartActor(a)) input += $" ({a} not found)";
                        s.Runner.ResetInterpolation();
                        end = t0 + b.Ticks;
                        foreach (var o in b.Shots) shots.Add(t0 + o);
                    }

                    string beatMap = s.Options.Map;
                    int travelsBefore = s.TravelLog.Count;
                    int shotIndex = 0;
                    bool reloaded = false;
                    bool assistDone = false;
                    while (s.HPSim != null && s.Sim.Tick < end + (_script?.MaxShift ?? 0) && s.Options.Map == beatMap)
                    {
                        int tick = s.Sim.Tick;
                        if (_script != null)
                        {
                            foreach (var tp in _script.TeleportsAt(tick + 1)) TeleportCoop(s.HPSim, players, tp.X, tp.Y, tp.Z, tp.Yaw, tp.CamBack, tp.CamUp);
                            foreach (var cmd in _script.ExecsAt(tick + 1)) s.HPSim.DebugExec(cmd);
                        }
                        _assistTap = false;
                        if (b.CatchAssist && _script != null && s.HPSim != null)
                        {
                            string tp = s.HPSim.DebugGet("baseQHudGame", "iTargetPos"), cp = s.HPSim.DebugGet("baseQHudGame", "iCatchPos");
                            bool live = tp != null && cp != null;
                            if (!live) assistDone = false;
                            else if (!assistDone && int.TryParse(tp, out int ti) && int.TryParse(cp, out int ci) && ti < ci)
                            {
                                _assistTap = true; assistDone = true;
                                input += $" (catch assist at {tick + 1}: bar {ti} < {ci})";
                            }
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
                        if (s.Runner.Paused) { yield return null; yield return null; if (s.LoadLog.Count > loadsBefore) { reloaded = true; break; } continue; }
                        if (s.LoadLog.Count > loadsBefore) { reloaded = true; break; }
                        if (shots.Contains(tick + 1))
                        {
                            s.Runner.ResetInterpolation();
                            yield return null;
                            yield return null;
                            Shot(shotBeat.TryGetValue(tick + 1, out var sb) ? sb : b.Name, $"{shotIndex:00}", input);
                            ParticleLog(pfx, s, b.Name);
                            shotIndex++;
                        }
                        else if ((tick & 63) == 0) yield return null;
                    }
                    for (int k = 0; k < 8 && s.Runner.Paused && string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase); k++) yield return null;
                    if (s.LoadLog.Count > loadsBefore) reloaded = true;
                    if (s.HPSim != null) OnBeatEnd?.Invoke(s, b);
                    // A caught/clubbed beat whose recording ends before the game's reload (the golden s1_caught stops at the
                    // scolding): the tour runs on without input until the slot reload comes.
                    if (!reloaded && b.ExpectReload && s.HPSim != null && string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase))
                    {
                        _script = null; _fallback = null;
                        for (int k = 0; k < 1800 && s.LoadLog.Count == loadsBefore && s.HPSim != null; k++)
                        {
                            s.Runner.StepOnce();
                            if (s.Runner.Paused) { yield return null; yield return null; }
                            else if ((k & 63) == 0) yield return null;
                        }
                        if (s.LoadLog.Count > loadsBefore) reloaded = true;
                    }
                    if (reloaded)
                    {
                        // The game's slot reload (LoadSelectedSlot, host: once for the party): show the reloaded state.
                        Reloads.Add($"{b.Name}: {s.LoadLog[s.LoadLog.Count - 1]}");
                        input += " (reload " + s.LoadLog[s.LoadLog.Count - 1] + ")";
                        for (int k = 0; k < 30; k++) s.Runner.StepOnce();
                        s.Runner.ResetInterpolation();
                        yield return Frames(2);
                        Shot(b.Name, "reloaded", "-");
                    }
                    if (b.ExitTo != null && string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase) && s.HPSim != null)
                    {
                        if (b.ExitActor != null && s.HPSim.DebugStartActor(b.ExitActor))
                        {
                            // The map's own exit (cut scene / trigger): wait for its level change.
                            int waited = 0;
                            for (; waited < 60 * 120 && s.HPSim != null && string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase); waited++)
                            {
                                s.Runner.StepOnce();
                                if (s.Runner.Paused) { yield return null; yield return null; }
                                else if ((waited & 63) == 0) yield return null;
                                if (waited == 300) { s.Runner.ResetInterpolation(); yield return null; yield return null; Shot(b.Name, "exitcut", input); }
                            }
                            input += $" (exit {b.ExitActor}, {waited} ticks)";
                        }
                        if (string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase))
                        {
                            input += " (fallback travel)";
                            s.HPSim.RequestTravelForTest(b.ExitTo);
                            s.Runner.StepOnce();
                            yield return null; yield return null; yield return null;
                        }
                    }
                    if (!string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!mapStart.ContainsKey(s.Options.Map)) mapStart[s.Options.Map] = s.Sim.Snapshot();
                        for (int k = 0; k < 30; k++) s.Runner.StepOnce();
                        s.Runner.ResetInterpolation();
                        yield return Frames(2);
                        Shot(b.Name, "arrived", "-");
                    }
                    if (beforeLesson != null && string.Equals(s.Options.Map, beatMap, StringComparison.OrdinalIgnoreCase))
                    {
                        bool ended = s.HPSim.DebugDestroyActor(b.LessonTrigger);
                        for (int k = 0; k < 120; k++) s.Runner.StepOnce();
                        s.Runner.ResetInterpolation();
                        input += ended ? " (lesson ended)" : " (lesson trigger not found)";
                    }
                    CameraCheck(s, players, b.Name);
                    string travel = s.TravelLog.Count > travelsBefore ? s.TravelLog[s.TravelLog.Count - 1] : "none";
                    Summary.Append($"{b.Name}: {input}, ticks {t0}..{s.Sim?.Tick}, {shotIndex} shot(s), map {s.Options.Map}, travel {travel}\n");
                    Debug.Log($"[{Chunk}Tour] {players}p {b.Name}: {input}, map {s.Options.Map}, travel {travel}");
                    _beat = null; _script = null; _fallback = null;
                }
                Summary.Append("travel: ").Append(string.Join(" ", s.TravelLog)).Append("\nskips: ").Append(string.Join(" ", s.SkipLog))
                       .Append("\nsaves: ").Append(string.Join(" ", s.SaveLog)).Append("\nloads: ").Append(string.Join(" ", s.LoadLog)).Append('\n');
                foreach (var kv in BeatStats) Summary.Append($"stats {kv.Key}: shots {kv.Value.shots}, translucent {kv.Value.translucent}, moving lights {kv.Value.lights}, wand {kv.Value.wand}\n");
                foreach (var c in CameraLog) Summary.Append("camera ").Append(c).Append('\n');
                File.WriteAllText(Path.Combine(dir, "unported.txt"), string.Join("\n", HP.Game.HP1.Unported.Calls().Select(kv => $"{kv.Value,8} {kv.Key}")));
                if (only == null) Check?.Invoke(s);
            }
            finally
            {
                File.WriteAllText(Path.Combine(dir, "tour.csv"), log.ToString());
                File.WriteAllText(Path.Combine(dir, "tour.txt"), Summary.ToString());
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

        /// <summary>Player 1 watches a cut scene (HUD cut-scene mode) or is a cut-scene actor (state Cut*).</summary>
        public static bool HarryInCutScene(GameSession s) =>
            s.HPSim.InCutScene(0) || (s.HPSim.PawnState(0) ?? "").StartsWith("Cut", StringComparison.OrdinalIgnoreCase);

        static int HarryId(GameSession s, int slot)
        {
            var p = s.Locals.Players.FirstOrDefault(x => x.Slot == slot);
            return p?.View != null && p.View.HasTarget ? p.View.Target.Id : -1;
        }

        /// <summary>
        /// Co-op cameras (sim fix 72b4eff): each player's view camera is its own camera actor, following its own Harry.
        /// Logged per beat: camera actor id, distance camera → own Harry and → player 1's Harry (UU).
        /// </summary>
        void CameraCheck(GameSession s, int players, string beat)
        {
            if (players < 2 || s.Locals == null) return;
            var parts = new List<string>();
            var p1 = s.Locals.Players.FirstOrDefault(x => x.Slot == 0);
            foreach (var p in s.Locals.Players.OrderBy(x => x.Slot))
            {
                if (p.View == null || !p.View.HasTarget) continue;
                var t = p.View.Target;
                if (t.CameraId <= 0 || !s.Presenter.Poses.TryGetPose(t.CameraId, out var cam)) { parts.Add($"p{p.Slot + 1} cam none"); continue; }
                float Dist(in SimActorState a) { float dx = cam.X - a.X, dy = cam.Y - a.Y, dz = cam.Z - a.Z; return Mathf.Sqrt(dx * dx + dy * dy + dz * dz); }
                string toP1 = p1?.View != null && p1.View.HasTarget ? F(Dist(p1.View.Target)) : "-";
                parts.Add($"p{p.Slot + 1} cam #{t.CameraId} own {F(Dist(t))} p1 {toP1} follow {p.View.FollowSlot}");
            }
            CameraLog.Add($"{beat}: " + string.Join("; ", parts));
        }

        void ParticleLog(StringBuilder pfx, GameSession s, string beat)
        {
            if (s.Particles == null) return;
            var counts = s.Particles.SystemCounts.ToDictionary(x => x.id, x => x.particles);
            pfx.Append("# ").Append(beat).Append(' ').Append(s.Sim.Tick).Append('\n');
            foreach (var line in s.HPSim.DescribeParticleSystems())
            {
                int id = int.Parse(line.Substring(0, line.IndexOf(' ')), CultureInfo.InvariantCulture);
                if (counts.TryGetValue(id, out var c) && c > 0) pfx.Append(c).Append(" live | ").Append(line).Append('\n');
            }
        }

        /// <summary>The launcher captures' capture name → recording (work/ref/hp1/shots/&lt;chunk&gt;/_shots.txt, tab separated).</summary>
        Dictionary<string, string> ShotScripts()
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

        string LauncherCapture(string beat, int tick)
        {
            if (!Directory.Exists(ShotsDir)) return null;
            string a = $"_f{tick:00000}.png", b = $"_f{tick}.png";
            return Directory.GetFiles(ShotsDir, beat + "*.png").FirstOrDefault(f => f.EndsWith(a, StringComparison.OrdinalIgnoreCase) || f.EndsWith(b, StringComparison.OrdinalIgnoreCase));
        }

        IEnumerable<int> LauncherTicks(string beat)
        {
            if (!Directory.Exists(ShotsDir)) yield break;
            foreach (var f in Directory.GetFiles(ShotsDir, beat + "_f*.png"))
            {
                string n = Path.GetFileNameWithoutExtension(f);
                if (int.TryParse(n.Substring(n.LastIndexOf("_f", StringComparison.Ordinal) + 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t)) yield return t;
            }
        }

        public static void SideBySide(byte[] launcher, byte[] ours, string path)
        {
            const int w = 640, h = 480;
            var a = new Texture2D(2, 2); a.LoadImage(launcher);
            var b = new Texture2D(2, 2); b.LoadImage(ours);
            var o = new Texture2D(2 * w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    o.SetPixel(x, y, a.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h));
                    float u = 0.5f + ((x + 0.5f) / w - 0.5f) * (4f / 3f) / ((float)b.width / b.height);
                    o.SetPixel(w + x, y, b.GetPixelBilinear(u, (y + 0.5f) / h));
                }
            o.Apply();
            File.WriteAllBytes(path, o.EncodeToPNG());
            UnityEngine.Object.Destroy(a); UnityEngine.Object.Destroy(b); UnityEngine.Object.Destroy(o);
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

        static void HudItems(StringBuilder hud, GameSession s, string shot)
        {
            var f = s.Hud?.FrameOf(0);
            hud.Append(shot).Append(": ").Append(f != null ? f.Items.Count : -1).Append(" items\n");
            if (f == null) return;
            foreach (var it in f.Items)
            {
                if (it.Texture != null && it.Texture.IndexOf("Font", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                hud.Append("  ").Append(it.Texture).Append(" at ").Append(F(it.X)).Append(',').Append(F(it.Y)).Append(' ').Append(F(it.W)).Append('x').Append(F(it.H))
                   .Append(" rgba ").Append(it.R).Append(',').Append(it.G).Append(',').Append(it.B).Append(',').Append(it.A).Append('\n');
            }
        }

        void Log(StringBuilder log, GameSession s, string beat, string shot, string input, string launcher)
        {
            var sim = s.HPSim;
            float x = 0, y = 0, z = 0;
            string anim = "", cam = "";
            int id = -1;
            var p1 = s.Locals.Players.FirstOrDefault(p => p.Slot == 0);
            if (p1?.View != null && p1.View.HasTarget) { x = p1.View.Target.X; y = p1.View.Target.Y; z = p1.View.Target.Z; anim = p1.View.Target.AnimSequence; cam = p1.View.CameraSource; id = p1.View.Target.Id; }
            var (op, wop) = sim != null ? sim.PawnOpacity(0) : (-1f, -1f);
            string watch = sim != null && _beat != null ? string.Join(" ", _beat.Watch.Select(c => $"{c}={sim.CountClass(c)}")) : "";
            log.Append(beat).Append(',').Append(shot).Append(',').Append(s.Sim?.Tick ?? 0).Append(',').Append(s.Options.Map).Append(',').Append(input.Replace(',', ';')).Append(',')
               .Append(F(x)).Append(',').Append(F(y)).Append(',').Append(F(z)).Append(',').Append(anim).Append(',').Append(sim?.PawnState(0) ?? "").Append(',').Append(cam).Append(',')
               .Append(s.Hud?.FrameOf(0)?.Items.Count ?? -1).Append(',')
               .Append(op.ToString("0.00", CultureInfo.InvariantCulture)).Append(',').Append(wop.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
               .Append(s.Presenter.DrawnTransparency(id).ToString("0.00", CultureInfo.InvariantCulture)).Append(',').Append(id > 0 && s.Presenter.WeaponOf(id) != null ? 1 : 0).Append(',')
               .Append(s.Presenter.DynamicLights).Append(',').Append(s.Presenter.TranslucentActors).Append(',').Append(watch).Append(',')
               .Append(s.Audio?.Started ?? 0).Append(',').Append(s.Audio?.Music.CurrentSong ?? "").Append(',')
               .Append(s.Runner.AvgStepMs.ToString("0.000", CultureInfo.InvariantCulture)).Append(',')
               .Append(s.Particles != null ? s.Particles.LiveParticles : -1).Append(',')
               .Append(launcher != null ? Path.GetFileName(launcher) : "").Append(',').Append(FaithfulLighting.LastDynamicLights.Replace(',', ' ')).Append(',').Append(s.Presenter.DescribeTranslucent().Replace(',', ' ')).Append('\n');
        }
    }
}
