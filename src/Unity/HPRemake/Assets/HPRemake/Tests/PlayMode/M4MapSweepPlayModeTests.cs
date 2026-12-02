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
    /// M4.0 §3 map sweep: every HP1 map opens in the game (GameSession with the real simulation, one player, faithful
    /// lighting, the game's HUD), runs <see cref="Ticks"/> ticks with neutral input, and player 1's view is captured at
    /// 640×480 (the original's default canvas, so the shot lines up with a launcher capture). Output in
    /// work\tour\m4_0\maps\: &lt;map&gt;.png, sweep.csv (load/step times, exceptions, actor counts, camera), and
    /// views\&lt;map&gt;.txt — the camera at the capture tick in the reference launcher's -views format
    /// ("&lt;frame&gt; &lt;name&gt; X Y Z Pitch Yaw Roll"), so the launcher can draw the same spot. When a launcher capture
    /// work\ref\hp1\shots\m4_0\&lt;map&gt;.png exists, compare_&lt;map&gt;.png puts both side by side (launcher | ours).
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter M4MapSweep
    /// Optional: -sweepMaps a,b,c (subset), -sweepTicks N.
    /// </summary>
    public sealed class M4MapSweepPlayModeTests
    {
        const int W = 640, H = 480;
        static int Ticks => ArgInt("-sweepTicks", 600);

        static int ArgInt(string name, int def)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++) if (a[i].Equals(name, StringComparison.OrdinalIgnoreCase) && int.TryParse(a[i + 1], out int v)) return v;
            return def;
        }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++) if (a[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return a[i + 1];
            return null;
        }

        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));

        [UnityTest, Timeout(7200000)]
        public IEnumerator M4MapSweep_EveryMapOpensInTheGame()
        {
            var src = GameContentSource.Shared;
            if (src == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_0"), "maps");
            Directory.CreateDirectory(Path.Combine(dir, "views"));
            string refDir = Path.Combine(Root, "work", "ref", "hp1", "shots", "m4_0");
            var maps = Arg("-sweepMaps")?.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList()
                       ?? src.CatalogOf(AssetKind.Map).Select(e => e.Package).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
            var csv = new StringBuilder("map,load_ms,sim,ticks,step_ms_avg,step_ms_max,actors,exception,camera,cam_x,cam_y,cam_z,cam_pitch,cam_yaw,cam_roll,hud_items,launcher_capture\n");
            var failures = new List<string>();
            TempSettings();
            foreach (var map in maps)
            {
                var pad = InputSystem.AddDevice<Gamepad>("sweep_" + map);
                GameSession s = null;
                GameUi ui = null;
                string exception = "";
                double levelMs = 0, maxStep = 0, sumStep = 0;
                int ran = 0;
                try
                {
                    var t0 = Time.realtimeSinceStartupAsDouble;
                    s = GameSession.Create(new SessionOptions
                    {
                        Map = map, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H, JoinGamepads = new[] { pad },
                        Simulation = SimulationKind.HP,
                    });
                    levelMs = (Time.realtimeSinceStartupAsDouble - t0) * 1000;
                    if (s.Level == null) { exception = "level: " + s.Message; }
                    else if (s.HPSim == null) { exception = "sim: " + s.Message; }
                    if (s.Runner != null) s.Runner.AutoRun = false;
                    s.LoadingFrame = false;
                    ui = GameUi.Create(null, true, W, H);
                    ui.DebugOverlay = false;
                    ui.AttachSession(s);
                }
                catch (Exception ex) { exception = "create: " + ex.GetType().Name + ": " + ex.Message; }
                yield return Frames(2);
                if (s != null && s.HPSim != null)
                {
                    string startMap = s.Options.Map;
                    for (int t = 0; t < Ticks && s.Options.Map == startMap; t++)
                    {
                        try { s.Runner.StepOnce(); }
                        catch (Exception ex) { exception = $"tick {s.Sim.Tick}: {ex.GetType().Name}: {ex.Message}".Replace('\n', ' '); Debug.LogWarning($"[M4Sweep] {map} {ex}"); break; }
                        ran++;
                        double ms = s.Runner.LastStepMs;
                        sumStep += ms;
                        if (ms > maxStep) maxStep = ms;
                        if (s.Runner.Paused) { exception += $" (level change requested at tick {s.Sim.Tick}: {s.TravelLog.LastOrDefault()})"; break; }
                        if ((t & 127) == 0) yield return null;
                    }
                }
                if (s != null)
                {
                    s.Runner?.ResetInterpolation();
                    yield return Frames(2);
                    var p1 = s.Locals?.Players.FirstOrDefault();
                    string cam = "", camCols = ",,,,,";
                    if (p1?.View != null && p1.View.HasTarget)
                    {
                        cam = p1.View.CameraSource;
                        if (p1.View.Target.CameraId > 0 && s.Poses.TryGetPose(p1.View.Target.CameraId, out var c))
                        {
                            camCols = string.Join(",", F(c.X), F(c.Y), F(c.Z), c.Pitch, c.Yaw, c.Roll);
                            int frame = s.Sim?.Tick ?? 0;
                            File.WriteAllText(Path.Combine(dir, "views", map + ".txt"),
                                $"{frame} m4_0_{map} {F(c.X)} {F(c.Y)} {F(c.Z)} {c.Pitch} {c.Yaw} {c.Roll}\n");
                        }
                    }
                    byte[] png = null;
                    try { png = s.CapturePng(ui != null ? ui.UiTexture : null); File.WriteAllBytes(Path.Combine(dir, map + ".png"), png); }
                    catch (Exception ex) { exception += " capture: " + ex.Message; }
                    string refShot = Directory.Exists(refDir) ? Directory.GetFiles(refDir, map + "*.png").OrderBy(f => f).FirstOrDefault() : null;
                    if (png != null && refShot != null) SideBySide(File.ReadAllBytes(refShot), png, Path.Combine(dir, "compare_" + map + ".png"));
                    int actors = s.Runner?.CurrentStates.Count ?? 0;
                    int hud = s.Hud?.FrameOf(0)?.Items.Count ?? -1;
                    csv.Append(map).Append(',').Append(levelMs.ToString("0", CultureInfo.InvariantCulture)).Append(',')
                       .Append(s.HPSim != null ? "HP.Sim" : "stub").Append(',')
                       .Append(ran).Append(',').Append((ran > 0 ? sumStep / ran : 0).ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                       .Append(maxStep.ToString("0.0", CultureInfo.InvariantCulture)).Append(',').Append(actors).Append(',')
                       .Append('"').Append(exception.Replace('"', '\'')).Append('"').Append(',').Append(cam).Append(',').Append(camCols).Append(',')
                       .Append(hud).Append(',').Append(refShot != null ? Path.GetFileName(refShot) : "").Append('\n');
                    Debug.Log($"[M4Sweep] {map}: level {levelMs:0} ms, {ran} ticks avg {(ran > 0 ? sumStep / ran : 0):0.00} ms max {maxStep:0.0}, actors {actors}, camera {cam} {exception}");
                }
                if (s == null || s.Level == null || s.HPSim == null) failures.Add($"{map}: {exception}");
                if (ui != null) UnityEngine.Object.Destroy(ui.gameObject);
                if (s != null) UnityEngine.Object.Destroy(s.gameObject);
                InputSystem.RemoveDevice(pad);
                yield return Frames(2);
                src.ClearUnityObjects();
                File.WriteAllText(Path.Combine(dir, "sweep.csv"), csv.ToString());
            }
            DestroySettings();
            File.WriteAllText(Path.Combine(dir, "sweep.csv"), csv.ToString());
            Assert.That(failures, Is.Empty, "maps that do not open in the game: " + string.Join("; ", failures));
        }

        static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>Launcher capture | our capture, both scaled to 640×480, into one PNG.</summary>
        static void SideBySide(byte[] launcher, byte[] ours, string path)
        {
            var a = new Texture2D(2, 2); a.LoadImage(launcher);
            var b = new Texture2D(2, 2); b.LoadImage(ours);
            var o = new Texture2D(2 * W, H, TextureFormat.RGBA32, false);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    o.SetPixel(x, y, a.GetPixelBilinear((x + 0.5f) / W, (y + 0.5f) / H));
                    o.SetPixel(W + x, y, b.GetPixelBilinear((x + 0.5f) / W, (y + 0.5f) / H));
                }
            o.Apply();
            File.WriteAllBytes(path, o.EncodeToPNG());
            UnityEngine.Object.Destroy(a); UnityEngine.Object.Destroy(b); UnityEngine.Object.Destroy(o);
        }
    }
}
