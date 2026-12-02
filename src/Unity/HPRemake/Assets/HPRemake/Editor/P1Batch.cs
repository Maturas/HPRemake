using System;
using System.IO;
using HPRemake.Psx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace HPRemake.EditorTools
{
    /// <summary>
    /// P1.0: loads one PS1 level from the owner's disc image and renders it in both render modes to PNG (no window,
    /// graphics device on, so no -nographics):
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.P1Batch.Render
    ///         [-psxGame HP1|HP2] [-psxWad T1L1M001.WAD] -quit
    /// Output: work\p1\&lt;WAD&gt;_&lt;view&gt;_&lt;mode&gt;.png. Exit code 0 = rendered.
    /// </summary>
    public static class P1Batch
    {
        [MenuItem("HP Remake/P1 Render PS1 level")]
        public static void Render()
        {
            int code = 0;
            try { RenderLevel(Arg("-psxGame") ?? "HP1", Arg("-psxWad") ?? "T1L1M001.WAD"); }
            catch (Exception ex) { Debug.LogError(ex); code = 2; }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }

        static string FindUp(string name)
        {
            var d = new DirectoryInfo(Application.dataPath);
            while (d != null) { var p = Path.Combine(d.FullName, name); if (Directory.Exists(p)) return p; d = d.Parent; }
            return null;
        }

        static void RenderLevel(string game, string wad)
        {
            var discDir = FindUp(game == "HP2" ? "HP2_PS1" : "HP1_PS1") ?? throw new DirectoryNotFoundException(game + "_PS1 not found");
            var bin = Directory.GetFiles(discDir, "*.bin")[0];
            var outDir = Path.Combine(FindUp("work") ?? throw new DirectoryNotFoundException("work"), "p1");
            Directory.CreateDirectory(outDir);

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var lv = PsxLevel.Load(bin, wad);
            var b = lv.Mesh.bounds;
            Debug.Log($"P1: {wad} '{lv.Wad.Textures.Name}': {lv.Mesh.vertexCount} vertices, {lv.Mesh.GetIndexCount(0) / 3} triangles, bounds {b}");

            var camGo = new GameObject("PSX camera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 400f;
            cam.fieldOfView = 60f;

            // overview: from above one corner of the bounds, looking at the centre
            var views = new System.Collections.Generic.List<(string, Vector3, Vector3)>
            {
                ("overview", b.center + new Vector3(-0.55f * b.extents.x, 0.9f * Mathf.Max(b.extents.y, 0.3f * b.extents.x), -0.55f * b.extents.z), b.center),
            };
            // inside view: from the first actor placed inside the level bounds, eye 1.5 m up, looking at the centre at that height
            for (int i = 0; i < lv.Level.ActorCount; i++)
            {
                var a = lv.Level.Actor(i);
                var p = PsxLevel.ToUnity(a.X, a.Y, a.Z);
                if (!b.Contains(p)) continue;
                var eye = p + new Vector3(0, 1.5f, 0);
                views.Add(("inside", eye, new Vector3(b.center.x, eye.y - 0.5f, b.center.z)));
                Debug.Log($"P1: inside view from actor {i} at {p}");
                break;
            }

            foreach (var (name, eye, target) in views)
            {
                camGo.transform.position = eye;
                camGo.transform.LookAt(target);
                foreach (PsxRenderMode mode in Enum.GetValues(typeof(PsxRenderMode)))
                {
                    lv.SetMode(mode);
                    Texture2D img;
                    if (mode == PsxRenderMode.Faithful)
                    {
                        var rt = PsxCamera.LowResTarget(512, 240);
                        cam.aspect = 4f / 3f;               // PAL 512x240 shown at 4:3 (non-square pixels)
                        img = Upscale(Grab(cam, rt), 1024, 768);
                        rt.Release();
                    }
                    else
                    {
                        var rt = new RenderTexture(1024, 768, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
                        cam.aspect = 4f / 3f;
                        img = Grab(cam, rt);
                        rt.Release();
                    }
                    var path = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(wad)}_{name}_{mode.ToString().ToLowerInvariant()}.png");
                    File.WriteAllBytes(path, img.EncodeToPNG());
                    Debug.Log("P1: wrote " + path);
                }
            }
        }

        /// <summary>
        /// P1.1: -executeMethod HPRemake.EditorTools.P1Batch.Play — the HP1 PS1 castle hub on the strat VM in batch mode (no
        /// window, no sound): 100 ticks idle, then the pad's Up held; logs the player and writes faithful + modern frames to
        /// work\p1\play_*.png at a few ticks (-psxTicks a,b,c).
        /// </summary>
        [MenuItem("HP Remake/P1 Play PS1 hub (batch)")]
        public static void Play()
        {
            int code = 0;
            try
            {
                var discDir = FindUp("HP1_PS1") ?? throw new DirectoryNotFoundException("HP1_PS1 not found");
                var outDir = Path.Combine(FindUp("work") ?? throw new DirectoryNotFoundException("work"), "p1");
                Directory.CreateDirectory(outDir);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = new GameObject("PS1 level");
                var sc = go.AddComponent<PsxScene>();
                sc.DiscPath = discDir;
                sc.WadName = (Arg("-psxWad") ?? "T1L1M001.WAD");
                sc.AutoPad = global::Psx.Vm.PadBit.Up;
                sc.AutoPadFrom = 100;
                sc.LoadNow();
                if (sc.Error != null) throw new Exception(sc.Error);
                int done = 0;
                foreach (var t in (Arg("-psxTicks") ?? "100,300,500").Split(','))
                {
                    int target = int.Parse(t);
                    sc.RunTicks(target - done);
                    done = target;
                    uint p = sc.Vm.ObjA;
                    var r = sc.Vm.Ram;
                    Debug.Log($"P1 play: tick {sc.Vm.Tick} player {(p == 0 ? "none" : $"{r.S32(p + 0x34)},{r.S32(p + 0x38)},{r.S32(p + 0x3C)} yaw {r.S32(p + 0x28) >> 12} anim {r.U32(p + 0x138):X} frame {r.U32(p + 0x13C)}")} unported {string.Join(",", sc.Vm.Missing.Keys)}");
                    foreach (PsxRenderMode mode in Enum.GetValues(typeof(PsxRenderMode)))
                    {
                        sc.Mode = mode;
                        sc.RunTicks(0);
                        Texture2D img;
                        if (mode == PsxRenderMode.Faithful) img = Upscale(Grab(sc.Cam, sc.Target), 1024, 768);
                        else
                        {
                            var rt = new RenderTexture(1024, 768, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
                            sc.Cam.aspect = 4f / 3f;
                            img = Grab(sc.Cam, rt);
                            rt.Release();
                        }
                        var path = Path.Combine(outDir, $"play_{Path.GetFileNameWithoutExtension(sc.WadName)}_t{target}_{mode.ToString().ToLowerInvariant()}.png");
                        File.WriteAllBytes(path, img.EncodeToPNG());
                        Debug.Log("P1 play: wrote " + path);
                    }
                }
            }
            catch (Exception ex) { Debug.LogError(ex); code = 2; }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        /// <summary>
        /// P1.2: new game from the Storyteller room (T1L1M007): Cross tapped twice a second, Up held after 8 s; the scene
        /// follows level changes (op 0x201). Captures faithful frames with the 2D text layer at the given frames and after
        /// each level change; logs voices (all muted), level changes and lighting state.
        ///   -executeMethod HPRemake.EditorTools.P1Batch.Story [-psxWad T1L1M007.WAD] [-psxFrames 300,900,2200,2600]
        /// </summary>
        public static void Story()
        {
            int code = 0;
            try
            {
                bool hp2 = string.Equals(Arg("-psxGame"), "HP2", StringComparison.OrdinalIgnoreCase);
                var discDir = FindUp(hp2 ? "HP2_PS1" : "HP1_PS1") ?? throw new DirectoryNotFoundException("PS1 disc folder not found");
                var outDir = Path.Combine(FindUp("work") ?? throw new DirectoryNotFoundException("work"), "p1");
                Directory.CreateDirectory(outDir);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = new GameObject("PS1 level");
                var sc = go.AddComponent<PsxScene>();
                sc.DiscPath = discDir;
                sc.Game = hp2 ? global::Psx.Formats.Strat.PsxGame.HP2 : global::Psx.Formats.Strat.PsxGame.HP1;
                sc.WadName = Arg("-psxWad") ?? "T1L1M007.WAD";
                sc.T = sc.WadName[1] - '0'; sc.L = sc.WadName[3] - '0'; sc.M = int.Parse(sc.WadName.Substring(5, 3));
                sc.LoadNow();
                if (sc.Error != null) throw new Exception(sc.Error);
                var shots = new System.Collections.Generic.HashSet<int>();
                foreach (var t in (Arg("-psxFrames") ?? "300,900,2200,2600").Split(',')) shots.Add(int.Parse(t));
                int last = int.Parse((Arg("-psxFrames") ?? "300,900,2200,2600").Split(',')[^1]);
                string level = sc.WadName;
                int sinceChange = 0;
                for (int f = 1; f <= last; f++)
                {
                    sc.AutoPad = f % 12 < 2 ? global::Psx.Vm.PadBit.Cross : f > 200 ? global::Psx.Vm.PadBit.Up : 0;
                    sc.AutoPadFrom = 0;
                    if (sc.AutoPad == 0) sc.AutoPad = 0x80000000;   // "nothing held" without falling back to live input
                    sc.RunTicks(1);
                    sinceChange++;
                    bool changed = sc.WadName != level;
                    if (changed) { Debug.Log($"P1 story: frame {f} level change {level} -> {sc.WadName}"); level = sc.WadName; sinceChange = 0; }
                    if (shots.Contains(f) || sinceChange == 150)
                    {
                        sc.Mode = PsxRenderMode.Faithful;
                        sc.RunTicks(0);
                        var img = Upscale(Grab(sc.Cam, sc.Target), 1024, 768);
                        sc.DrawTextInto(img);
                        var path = Path.Combine(outDir, $"story_{(hp2 ? "hp2_" : "")}{Path.GetFileNameWithoutExtension(sc.WadName)}_f{f}.png");
                        File.WriteAllBytes(path, img.EncodeToPNG());
                        uint p = sc.Vm.ObjA;
                        Debug.Log($"P1 story: frame {f} {sc.WadName} wrote {path}; glyphs {sc.Vm.Text.Draws.Count}, voices started {sc.Audio.Started} playing {sc.Audio.Playing}, " +
                                  $"VM sounds {sc.Vm.Sound.Log.Count}, H {sc.Vm.Ram.S32(global::Psx.Vm.StratVm.ProjH)}, player {(p == 0 ? "none" : $"{sc.Vm.Ram.S32(p + 0x34)},{sc.Vm.Ram.S32(p + 0x38)},{sc.Vm.Ram.S32(p + 0x3C)} lights {sc.Vm.Ram.U8(p + 0x156)},{sc.Vm.Ram.U8(p + 0x157)}")}, unported {string.Join(",", sc.Vm.Missing.Keys)}");
                    }
                }
                Debug.Log("P1 story: visited " + string.Join(" -> ", sc.Visited));
            }
            catch (Exception ex) { Debug.LogError(ex); code = 2; }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        /// <summary>
        /// P1.3 (p1next): plays a level with the waypoint autopilot (<see cref="global::Psx.Vm.PsxAutopilot"/>; waypoints
        /// separated by ';'), muted, and writes faithful + modern frames with text at the given frames, on every level
        /// change and 120 frames after it. Logs waypoints, text, voices, level changes and unported ops.
        ///   -executeMethod HPRemake.EditorTools.P1Batch.Autoplay -psxGame HP1 -psxWad T1L1M005.WAD
        ///   -psxWaypoints "26400,26612,w300,p8000;10300,8000,w900,p4000" [-psxFrames 60,200,400] [-psxMax 1500] [-psxOut dir]
        /// </summary>
        public static void Autoplay()
        {
            int code = 0;
            try
            {
                bool hp2 = string.Equals(Arg("-psxGame"), "HP2", StringComparison.OrdinalIgnoreCase);
                var discDir = Arg("-psxDisc") ?? FindUp(hp2 ? "HP2_PS1" : "HP1_PS1") ?? throw new DirectoryNotFoundException("PS1 disc folder not found");
                var outDir = Arg("-psxOut") ?? Path.Combine(FindUp("work") ?? throw new DirectoryNotFoundException("work"), "p1", "autoplay");
                Directory.CreateDirectory(outDir);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = new GameObject("PS1 level");
                var sc = go.AddComponent<PsxScene>();
                sc.DiscPath = discDir;
                sc.Game = hp2 ? global::Psx.Formats.Strat.PsxGame.HP2 : global::Psx.Formats.Strat.PsxGame.HP1;
                sc.WadName = Arg("-psxWad") ?? "T1L1M005.WAD";
                sc.T = sc.WadName[1] - '0'; sc.L = sc.WadName[3] - '0'; sc.M = int.Parse(sc.WadName.Substring(5, 3));
                sc.LoadNow();
                if (sc.Error != null) throw new Exception(sc.Error);
                sc.Autopilot = new global::Psx.Vm.PsxAutopilot((Arg("-psxWaypoints") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) { Log = s => Debug.Log("P1 autoplay: " + s) };
                var shots = new System.Collections.Generic.HashSet<int>();
                foreach (var t in (Arg("-psxFrames") ?? "60,200,400").Split(',')) shots.Add(int.Parse(t));
                int max = int.Parse(Arg("-psxMax") ?? "1500");
                string level = sc.WadName, stem = Path.GetFileNameWithoutExtension(level);
                int since = -1;
                for (int f = 1; f <= max; f++)
                {
                    sc.RunTicks(1);
                    if (sc.WadName != level)
                    {
                        Debug.Log($"P1 autoplay: frame {f} level change {level} -> {sc.WadName}");
                        level = sc.WadName; since = 0;
                        sc.Autopilot = null; sc.AutoPad = 0x80000000;
                    }
                    else if (since >= 0) since++;
                    if (shots.Contains(f) || since == 0 || since == 120)
                    {
                        foreach (PsxRenderMode mode in Enum.GetValues(typeof(PsxRenderMode)))
                        {
                            sc.Mode = mode;
                            sc.RunTicks(0);
                            Save(sc.CaptureFrame(1024, 768), 1024, 768, Path.Combine(outDir, $"{(hp2 ? "hp2" : "hp1")}_{stem}_f{f}_{Path.GetFileNameWithoutExtension(sc.WadName)}_{mode.ToString().ToLowerInvariant()}.png"));
                        }
                        Debug.Log($"P1 autoplay: frame {f} {sc.WadName} {sc.Describe()} voices started {sc.Audio.Started} playing {sc.Audio.Playing}");
                    }
                    if (since == 120) break;
                }
                Debug.Log($"P1 autoplay: done, visited {string.Join(" -> ", sc.Visited)}, unported {string.Join(",", sc.Vm.Missing.Keys)}");
            }
            catch (Exception ex) { Debug.LogError(ex); code = 2; }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        /// <summary>
        /// P1.3: map survey. Loads every listed WAD (or "all" level WADs with a world) in one editor session, runs it
        /// with Cross tapped (dialogue skip) and Up held from frame 200, and writes faithful + modern frames with text at
        /// each -psxFrames frame plus a modern overview from above the world bounds. Logs the camera, the player,
        /// whether the player is inside the view, and unported ops.
        ///   -executeMethod HPRemake.EditorTools.P1Batch.Survey -psxGame HP1|HP2 [-psxWads A.WAD,B.WAD|all]
        ///   [-psxFrames 120,400] [-psxOut dir] [-psxSkip N] [-psxTake N]
        /// </summary>
        public static void Survey()
        {
            int code = 0;
            try
            {
                bool hp2 = string.Equals(Arg("-psxGame"), "HP2", StringComparison.OrdinalIgnoreCase);
                var discDir = Arg("-psxDisc") ?? FindUp(hp2 ? "HP2_PS1" : "HP1_PS1") ?? throw new DirectoryNotFoundException("PS1 disc folder not found");
                var outDir = Arg("-psxOut") ?? Path.Combine(FindUp("work") ?? throw new DirectoryNotFoundException("work"), "p1", "survey");
                Directory.CreateDirectory(outDir);
                var wads = new System.Collections.Generic.List<string>();
                string list = Arg("-psxWads") ?? "all";
                if (list == "all")
                {
                    using var disc = new global::Psx.Formats.Disc.PsxDisc(PsxScene.ResolveBin(discDir));
                    var arc = new global::Psx.Formats.Disc.PotterArchive(disc);
                    foreach (var w in arc.LevelWads())
                        if (w.Length == 12 && w[2] == 'L') wads.Add(w);
                }
                else wads.AddRange(list.Split(','));
                int skip = int.Parse(Arg("-psxSkip") ?? "0"), take = int.Parse(Arg("-psxTake") ?? "999");
                var frames = Array.ConvertAll((Arg("-psxFrames") ?? "120,400").Split(','), int.Parse);
                string tag = hp2 ? "hp2" : "hp1";
                bool noCull = Arg("-psxNoCull") != null;
                for (int wi = skip; wi < Math.Min(wads.Count, skip + take); wi++)
                {
                    string wad = wads[wi], stem = Path.GetFileNameWithoutExtension(wad);
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    var go = new GameObject("PS1 level");
                    var sc = go.AddComponent<PsxScene>();
                    sc.DiscPath = discDir;
                    sc.Game = hp2 ? global::Psx.Formats.Strat.PsxGame.HP2 : global::Psx.Formats.Strat.PsxGame.HP1;
                    sc.WadName = wad;
                    sc.T = wad[1] - '0'; sc.L = wad[3] - '0'; sc.M = int.Parse(wad.Substring(5, 3));
                    try
                    {
                        sc.LoadNow();
                        if (sc.Error != null) { Debug.LogError($"P1 survey: {tag} {wad} load failed: {sc.Error}"); continue; }
                        int done = 0;
                        foreach (int target in frames)
                        {
                            for (; done < target; done++)
                            {
                                int f = done + 1;
                                sc.AutoPad = f % 12 < 2 ? global::Psx.Vm.PadBit.Cross : f > 200 ? global::Psx.Vm.PadBit.Up : 0x80000000;
                                sc.AutoPadFrom = 0;
                                sc.RunTicks(1);
                                if (sc.WadName != wad) break;
                            }
                            if (sc.WadName != wad) { Debug.Log($"P1 survey: {tag} {wad} changed level to {sc.WadName} at frame {done}"); break; }
                            foreach (PsxRenderMode mode in Enum.GetValues(typeof(PsxRenderMode)))
                            {
                                sc.Mode = mode;
                                sc.RunTicks(0);
                                Save(sc.CaptureFrame(1024, 768), 1024, 768, Path.Combine(outDir, $"{tag}_{stem}_f{target}_{mode.ToString().ToLowerInvariant()}.png"));
                                if (noCull)
                                {
                                    // the P1.2 view: every chunk and object (no portal visibility), 2 cm near plane
                                    sc.PortalCulling = false; sc.NearClip = false;
                                    sc.RunTicks(0);
                                    Save(sc.CaptureFrame(1024, 768), 1024, 768, Path.Combine(outDir, $"{tag}_{stem}_f{target}_{mode.ToString().ToLowerInvariant()}_p12.png"));
                                    sc.PortalCulling = true; sc.NearClip = true;
                                    sc.RunTicks(0);
                                }
                            }
                            Debug.Log($"P1 survey: {tag} {wad} frame {target} {sc.Describe()}");
                        }
                        if (sc.WadName == wad)
                        {
                            sc.Mode = PsxRenderMode.Modern;
                            sc.RunTicks(0);
                            var b = sc.WorldBounds;
                            var eye = b.center + new Vector3(-0.6f * b.extents.x, Mathf.Max(b.extents.y, 0.6f * Mathf.Max(b.extents.x, b.extents.z)), -0.6f * b.extents.z);
                            var px = sc.CaptureFrom(eye, Quaternion.LookRotation(b.center - eye), 1024, 768);
                            Save(px, 1024, 768, Path.Combine(outDir, $"{tag}_{stem}_overview.png"));
                        }
                    }
                    catch (Exception ex) { Debug.LogError($"P1 survey: {tag} {wad} failed: {ex}"); }
                    finally { UnityEngine.Object.DestroyImmediate(go); }
                }
            }
            catch (Exception ex) { Debug.LogError(ex); code = 2; }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        static void Save(Color32[] px, int w, int h, string path)
        {
            if (px == null) { Debug.LogWarning("P1: no frame for " + path); return; }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.SetPixels32(px);
            t.Apply();
            File.WriteAllBytes(path, t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
        }

        static Texture2D Grab(Camera cam, RenderTexture rt)
        {
            var req = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
            else { cam.targetTexture = rt; cam.Render(); cam.targetTexture = null; }
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            return t;
        }

        /// <summary>Nearest-neighbour resample (the faithful mode's upscale).</summary>
        static Texture2D Upscale(Texture2D src, int w, int h)
        {
            var o = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var s = src.GetPixels32();
            var d = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    d[y * w + x] = s[(y * src.height / h) * src.width + x * src.width / w];
            o.SetPixels32(d);
            o.Apply();
            return o;
        }
    }
}
