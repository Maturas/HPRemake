using System;
using System.Collections.Generic;
using System.IO;
using Psx.Formats;
using Psx.Formats.Disc;
using Psx.Formats.Strat;
using Psx.Formats.Text;
using Psx.Formats.Wad;
using Psx.Vm;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace HPRemake.Psx
{
    /// <summary>
    /// P1.1: a playable PS1 level. The original strat bytecode runs in the C# VM at a fixed 25 Hz (<see cref="VmClock"/>);
    /// the pad state goes in through the native pad translation (<see cref="PsxPad"/>), the camera is the camera strat
    /// (objB, <see cref="PsxPad.CameraView"/>), the world is the map's chunk models as the VM currently has them (doors
    /// swap chunk models), and every strat with a model is drawn at its position and animation pose.
    /// Rendering: <see cref="PsxRenderMode.Faithful"/> (low-res target, VRAM/CLUT texels, dither, semi-transparency by
    /// abr, ordering-table sorting for blends) or <see cref="PsxRenderMode.Modern"/> (native resolution and atlas).
    /// Keys: F2 render mode, F3 ordering table on/off (faithful), Esc leaves.
    /// </summary>
    public sealed class PsxScene : MonoBehaviour
    {
        public string DiscPath;
        public string WadName = "T1L1M001.WAD";
        /// <summary>P1.2: which PS1 game (HP2 runs on the same VM through Hp2Layout).</summary>
        public PsxGame Game = PsxGame.HP1;
        public int T = 1, L = 1, M = 1;
        public PsxRenderMode Mode = PsxRenderMode.Faithful;
        /// <summary>U2: F2 switched <see cref="Mode"/> (the game's settings section keeps it).</summary>
        public Action<PsxRenderMode> ModeChangedByKey;
        /// <summary>U2: the game's rebindable pad (null = the default bindings, created on first use).</summary>
        public PsxControls Controls;
        /// <summary>Sort faithful draw passes by PS1 ordering-table bucket. The depth buffer resolves occlusion in either mode.</summary>
        public bool OrderingTable = true;
        /// <summary>The internal target of the faithful mode (null before the first frame).</summary>
        public RenderTexture Target => _rt;
        /// <summary>Called when the player leaves (Esc).</summary>
        public Func<bool> PauseActive;
        /// <summary>Automation: pad bits held from tick <see cref="AutoPadFrom"/> (tests), 0 = live input.</summary>
        public uint AutoPad;
        /// <summary>P1.3 (p1next) automation: steers the player through waypoints (<see cref="PsxAutopilot"/>); overrides AutoPad.</summary>
        public PsxAutopilot Autopilot;
        public long AutoPadFrom = 100;

        public StratVm Vm { get; private set; }
        public PsxLevel Level { get; private set; }
        public Camera Cam { get; private set; }
        public string Error { get; private set; }

        readonly VmClock _clock = new VmClock();
        /// <summary>P1.2: the sound voices (AudioSources).</summary>
        public PsxAudio Audio { get; private set; }
        /// <summary>P1.2: object lighting on (map light + two nearest point lights + ambient, as the model draw !0x1F6AC); F4 toggles (off = flat 128).</summary>
        public bool ObjectLighting = true;
        /// <summary>
        /// P1.3: the engine's world visibility (<see cref="PsxPortals"/>: portal walk / zone grid, objects by zone and
        /// stamped cell); F5 toggles (off = every chunk and object, the P1.2 behaviour).
        /// </summary>
        public bool PortalCulling = true;
        public PsxPortals Portals { get; private set; }
        /// <summary>P1.3: the faithful mode's near clip, the world draw's SZ limit 0x400 (!0x10604 â†’ !0x78AF8; polygons are
        /// clipped there by !0x1BD38), in world units.</summary>
        public const int NearClipUnits = 0x400;
        /// <summary>P1.3: clip world polygons that straddle <see cref="NearClipUnits"/> (<see cref="ClipNear"/>, both modes); F6 toggles (off = P1.2).
        /// // Not the original (uncertain): object models are not clipped there (the model draw's near handling was not read).</summary>
        public bool NearClip = true;
        /// <summary>P1.2: levels entered by level change (op 0x201), oldest first.</summary>
        public readonly List<string> Visited = new List<string>();
        /// <summary>P1.2: called after a level change loaded a new WAD.</summary>
        public Action<string> OnLevelChanged;
        byte[] _carry;               // progress RAM carried across a level change

        /// <summary>
        /// U1 (launcher slots, not the original): the progress block to start the first level with (a launcher save slot's
        /// block); null = a new game reached the level (PsxLevelFlow.NewGame). Set before the level loads.
        /// </summary>
        public byte[] StartCarry { set => _carry = value; }
        /// <summary>U1: called after every level load (first level and level changes) with the scene.</summary>
        public Action<PsxScene> LevelEntered;
        /// <summary>
        /// U1 (not the original): the game-over request (op 0xBE at no lives) and HP2's front-end request (op 0x201 n == 1)
        /// go to the host before the VM acts on them. GameOverRequested: return true to hold the level (the host shows
        /// Continue / Quit and calls <see cref="ContinueAfterGameOver"/>). FrontEndRequested: the host leaves the level.
        /// </summary>
        public Func<bool> GameOverRequested;
        public Action FrontEndRequested;
        bool _gameOverHeld, _gameOverAsked;
        /// <summary>U1: the game-over Continue / Quit question is open (the level waits).</summary>
        public bool GameOverHeld => _gameOverHeld;
        /// <summary>U1: Continue at the game-over question: the VM's own restore runs (checkpoint block, lives at least 6).</summary>
        public void ContinueAfterGameOver() => _gameOverHeld = false;
        byte[] _languageBin;
        PsxFont _font;
        Texture2D _fontTex;
        readonly Dictionary<int, Rect> _glyphUv = new Dictionary<int, Rect>();
        RenderTexture _rt;
        Mesh _world, _actors;
        Mesh _backdropMesh;
        MeshRenderer _backdrop;
        readonly Material[] _backdropMaterials = new Material[2];
        uint _backdropModel;
        Color32[] _backdropColours;
        Color32 _backdropTint;
        int[] _chunkModels;
        Material[] _opaque = new Material[2], _semiOpaque = new Material[2], _invisible = new Material[2];
        readonly Material[,] _blend = new Material[2, 4];
        // world primitives (one per PS1 face: 1 or 2 triangles)
        WorldBuf _wb, _ab, _cb;
        Mesh _clipMesh;

        sealed class WorldBuf
        {
            public readonly List<Vector3> Pos = new List<Vector3>();
            public readonly List<Color32> Col = new List<Color32>();
            public readonly List<Vector2> Uv0 = new List<Vector2>(), Uv3 = new List<Vector2>();
            public readonly List<Vector4> Uv1 = new List<Vector4>(), Uv2 = new List<Vector4>();
            /// <summary>Primitive: first index into Idx, triangle count (1/2), vertex range, semi abr (-1 opaque).</summary>
            public readonly List<(int idx, int tris, int v0, int nv, int abr)> Prims = new List<(int, int, int, int, int)>();
            public readonly List<int> Idx = new List<int>();
            /// <summary>P1.3: world chunk of each primitive (-1 = not a world primitive).</summary>
            public readonly List<int> PrimChunk = new List<int>();
            public void Clear() { Pos.Clear(); Col.Clear(); Uv0.Clear(); Uv3.Clear(); Uv1.Clear(); Uv2.Clear(); Prims.Clear(); Idx.Clear(); PrimChunk.Clear(); }
        }

        // ------------------------------------------------------------------ setup
        void Start() { if (Vm == null && Error == null) LoadNow(); }

        /// <summary>Loads the level now (also for editor batch runs, where Start does not run).</summary>
        public void LoadNow()
        {
            try { Load(); }
            catch (Exception ex) { Error = ex.Message; Debug.LogError("[PSX] " + ex); }
        }

        /// <summary>The .bin of a disc image path: a .bin, a .cue (its sibling .bin) or a folder holding one.</summary>
        public static string ResolveBin(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            path = path.Trim().Trim('"');
            if (Directory.Exists(path)) { var b = Directory.GetFiles(path, "*.bin"); return b.Length > 0 ? b[0] : null; }
            if (path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)) { var b = Path.ChangeExtension(path, ".bin"); return File.Exists(b) ? b : null; }
            return File.Exists(path) ? path : null;
        }

        void Load()
        {
            var bin = ResolveBin(DiscPath) ?? throw new FileNotFoundException("PS1 disc image not found: " + DiscPath);
            byte[] exe; WadFile wad;
            using (var disc = new PsxDisc(bin))
            {
                exe = disc.ReadFile(disc.Find("/EURO1.GAM"));
                var arc = new PotterArchive(disc);
                wad = new WadFile(WadName, arc.Read(WadName));
                try { _languageBin ??= arc.Read("ENGLISH.BIN"); } catch (Exception) { _languageBin = null; }
            }
            Level = PsxLevel.Build(wad);
            Level.Root.SetActive(false);   // the scene draws the current chunk models.
            Level.Root.transform.SetParent(transform, false);
            Vm = new StratVm(StratGame.For(Game), exe);
            Vm.HaltOnUnported = true;
            Vm.LoadLevel(wad.Level);
            Vm.LoadLevelExtras(wad, _languageBin);
            if (_carry == null) PsxLevelFlow.NewGame(Vm, T, L, M);   // P1.3: a level started from the list starts as a new game reached it (with the earlier lessons' spell flags)
            PsxLevelFlow.Restore(Vm, _carry);
            GameOps.EnterLevel(Vm, T, L, M);
            Vm.SpawnMapActors();
            _gameOverAsked = _gameOverHeld = false;
            LevelEntered?.Invoke(this);
            Portals = new PsxPortals(Vm);
            Portals.Load(wad, wad.Level);
            if (Audio == null) { Audio = new GameObject("PSX audio").AddComponent<PsxAudio>(); Audio.transform.SetParent(transform, false); }
            Audio.StopAll();
            Audio.Sound = Vm.Sound;
            Vm.Sound.Out = Audio;
            BuildFont(wad);

            for (int m = 0; m < 2; m++)
            {
                var sh = Shader.Find(m == 0 ? "HPRemake/PsxFaithful" : "HPRemake/PsxModern");
                Material Mk(string n, float stp, BlendMode src, BlendMode dst, BlendOp op, float alpha, bool zw, int queue)
                {
                    var mat = new Material(sh) { name = n, renderQueue = queue };
                    mat.SetTexture("_Vram", Level.Vram);
                    if (m == 1) mat.SetTexture("_MainTex", Level.Atlas);
                    mat.SetFloat("_StpPass", stp); mat.SetFloat("_BlendAlpha", alpha);
                    mat.SetFloat("_SrcBlend", (float)src); mat.SetFloat("_DstBlend", (float)dst); mat.SetFloat("_BlendOp", (float)op);
                    mat.SetFloat("_ZWrite", zw ? 1 : 0);
                    return mat;
                }
                _opaque[m] = Mk("PSX opaque", 0, BlendMode.One, BlendMode.Zero, BlendOp.Add, 1, true, 2000);
                _invisible[m] = Mk("PSX none", 0, BlendMode.One, BlendMode.Zero, BlendOp.Add, 1, false, 2000);
                _invisible[m].SetFloat("_Discard", 1);
                _semiOpaque[m] = Mk("PSX semi (opaque texels)", 1, BlendMode.One, BlendMode.Zero, BlendOp.Add, 1, true, 2001);
                // abr 0: B/2 + F/2, 1: B + F, 2: B - F, 3: B + F/4 (the PS1 GPU's four semi-transparency equations)
                _blend[m, 0] = Mk("PSX abr0", 2, BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, BlendOp.Add, 0.5f, false, 3000);
                _blend[m, 1] = Mk("PSX abr1", 2, BlendMode.One, BlendMode.One, BlendOp.Add, 1, false, 3000);
                _blend[m, 2] = Mk("PSX abr2", 2, BlendMode.One, BlendMode.One, BlendOp.ReverseSubtract, 1, false, 3000);
                _blend[m, 3] = Mk("PSX abr3", 2, BlendMode.SrcAlpha, BlendMode.One, BlendOp.Add, 0.25f, false, 3000);
            }

            var camGo = new GameObject("PSX camera");
            camGo.transform.SetParent(transform, false);
            Cam = camGo.AddComponent<Camera>();
            Cam.clearFlags = CameraClearFlags.SolidColor;
            Cam.backgroundColor = Color.black;
            Cam.nearClipPlane = 0.02f;
            Cam.farClipPlane = 200f;
            Cam.fieldOfView = 77f;   // replaced every frame by the GTE frustum (ApplyProjection, P1.2)
            Cam.aspect = 4f / 3f;

            _world = new Mesh { name = "PSX world", indexFormat = IndexFormat.UInt32 };
            _world.MarkDynamic();
            _actors = new Mesh { name = "PSX actors", indexFormat = IndexFormat.UInt32 };
            _actors.MarkDynamic();
            _clipMesh = new Mesh { name = "PSX world near-clipped", indexFormat = IndexFormat.UInt32 };
            _clipMesh.MarkDynamic();
            _r = new[] { Rend("world", _world), Rend("world blended", _world), Rend("actors", _actors), Rend("actors blended", _actors),
                         Rend("world clipped", _clipMesh), Rend("world clipped blended", _clipMesh) };
            // Faithful mode renders into the low-res target; this camera only clears the screen behind the pillarbox
            var clr = new GameObject("PSX clear").AddComponent<Camera>();
            clr.transform.SetParent(transform, false);
            clr.cullingMask = 0; clr.clearFlags = CameraClearFlags.SolidColor; clr.backgroundColor = Color.black; clr.depth = -50;
            _clear = clr;
            _wb = new WorldBuf(); _ab = new WorldBuf(); _cb = new WorldBuf();
            RebuildWorldIfChanged(true);
            Debug.Log($"[PSX] {WadName} loaded: {_wb.Prims.Count} world primitives, {CountLive()} strats");
        }

        MeshRenderer _fade;
        Material _fadeMat;

        /// <summary>
        /// P1.3 (p1next): the screen fade of the transitions (<see cref="StratVm.FadeDarken"/>, !0x284F4): a quad over the
        /// whole view that subtracts the fade grey from the picture (opaque black from 0x100). // Not the original: the 2D
        /// text layer is drawn after it (on the PS1 the fade rectangle's ordering-table slot decides).
        /// </summary>
        void UpdateFade()
        {
            int v = Vm?.FadeDarken ?? -1;
            if (Vm != null && (Vm.FadeShape == PsxWipeShape.Iris || Vm.FadeShape == PsxWipeShape.Arch || Vm.FadeShape == PsxWipeShape.Bolt) && Vm.FadeValue != -1)
            {
                UpdateWipe();
                if (_fade != null) _fade.enabled = false;
                return;
            }
            if (_wipe != null) _wipe.enabled = false;
            if (_fade == null)
            {
                if (v < 0) return;
                var sh = Shader.Find("HPRemake/PsxFade");
                if (sh == null) return;
                var go = new GameObject("PSX fade");
                go.transform.SetParent(Cam.transform, false);
                var m = new Mesh { name = "PSX fade quad" };
                m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
                m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                m.colors32 = new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255) };   // P1.3 round 6: the shader takes the vertex grey
                m.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
                go.AddComponent<MeshFilter>().sharedMesh = m;
                _fade = go.AddComponent<MeshRenderer>();
                _fade.shadowCastingMode = ShadowCastingMode.Off;
                _fadeMat = new Material(sh) { renderQueue = 4000 };
                _fade.sharedMaterial = _fadeMat;
            }
            _fade.enabled = v >= 0;
            if (v < 0) return;
            _fadeMat.SetFloat("_Darken", Mathf.Min(1f, v / 255f));
            float d = Cam.nearClipPlane * 4f;
            var pm = Cam.projectionMatrix;   // ApplyProjection: half extents 1 / m00, 1 / m11 at distance 1
            float h = 2f * d / Mathf.Max(0.01f, pm[1, 1]) * 1.2f, w = 2f * d / Mathf.Max(0.01f, pm[0, 0]) * 1.2f;
            _fade.transform.localPosition = new Vector3(0, 0, d);
            _fade.transform.localRotation = Quaternion.identity;
            _fade.transform.localScale = new Vector3(w, h, 1);
        }

        MeshRenderer _wipe;
        Mesh _wipeMesh;
        Material _wipeMat;
        readonly List<PsxWipeVertex> _wipeQuads = new List<PsxWipeVertex>();

        /// <summary>
        /// P1.3 round 6 (p1more): the transition wipes (iris, arch, bolt; <see cref="PsxWipe"/>) as the native draws them:
        /// its quads in the 2D layer's 512 x 256 frame, each vertex subtracting its grey from the picture (semi-transparency
        /// mode 2, the PsxFade shader with vertex colours). The frame maps onto the 4:3 picture (x: (x - 256) / 256 of the
        /// half width, y: (128 - y) / 128 of the half height at the faithful projection), so in the modern mode the outer
        /// parts of the shapes, which reach past the frame, cover the wider view. // Not the original: text is drawn after it.
        /// </summary>
        void UpdateWipe()
        {
            PsxWipe.Build(Vm, _wipeQuads);
            if (_wipe == null)
            {
                var sh = Shader.Find("HPRemake/PsxFade");
                if (sh == null) return;
                var go = new GameObject("PSX wipe");
                go.transform.SetParent(Cam.transform, false);
                _wipeMesh = new Mesh { name = "PSX wipe" };
                _wipeMesh.MarkDynamic();
                go.AddComponent<MeshFilter>().sharedMesh = _wipeMesh;
                _wipe = go.AddComponent<MeshRenderer>();
                _wipe.shadowCastingMode = ShadowCastingMode.Off;
                _wipeMat = new Material(sh) { renderQueue = 4000 };
                _wipeMat.SetFloat("_Darken", 1f);
                _wipe.sharedMaterial = _wipeMat;
            }
            float d = Cam.nearClipPlane * 4f, h = Mathf.Max(16, Vm.Ram.S32(StratVm.ProjH));
            int n = _wipeQuads.Count;
            var pos = new Vector3[n];
            var col = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                var q = _wipeQuads[i];
                pos[i] = new Vector3((q.X - 256f) * d / h, (128f - q.Y) / 128f * d * 205f / h, 0);
                col[i] = new Color32(q.Grey, q.Grey, q.Grey, 255);
            }
            var tri = new int[n / 4 * 6];
            for (int k = 0, t = 0; k + 3 < n; k += 4)
            {
                tri[t++] = k; tri[t++] = k + 1; tri[t++] = k + 2;          // PS1 quad: v0 v1 v2, v1 v3 v2
                tri[t++] = k + 1; tri[t++] = k + 3; tri[t++] = k + 2;
            }
            _wipeMesh.Clear();
            _wipeMesh.vertices = pos;
            _wipeMesh.colors32 = col;
            _wipeMesh.triangles = tri;
            _wipeMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            _wipe.transform.localPosition = new Vector3(0, 0, d);
            _wipe.transform.localRotation = Quaternion.identity;
            _wipe.transform.localScale = Vector3.one;
            _wipe.enabled = n > 0;
        }

        int CountLive() { int n = 0; foreach (var _ in Vm.LiveStrats()) n++; return n; }

        MeshRenderer[] _r;
        Camera _clear;

        MeshRenderer Rend(string name, Mesh m)
        {
            var go = new GameObject("PSX " + name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        void OnDestroy()
        {
            if (_rt != null) { _rt.Release(); Destroy(_rt); }
            ReleaseBackdrop();
            Controls?.Dispose();
            Controls = null;
        }

        // ------------------------------------------------------------------ per frame
        void Update()
        {
            if (Vm == null) return;
            bool paused = PauseActive?.Invoke() == true || _gameOverHeld;
            Audio?.SetPaused(paused);
            if (paused) return;
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.f2Key.wasPressedThisFrame) { Mode = Mode == PsxRenderMode.Faithful ? PsxRenderMode.Modern : PsxRenderMode.Faithful; ModeChangedByKey?.Invoke(Mode); }
                if (kb.f3Key.wasPressedThisFrame) OrderingTable = !OrderingTable;
                if (kb.f4Key.wasPressedThisFrame) ObjectLighting = !ObjectLighting;
                if (kb.f5Key.wasPressedThisFrame) PortalCulling = !PortalCulling;
                if (kb.f6Key.wasPressedThisFrame) NearClip = !NearClip;
                if (kb.f7Key.wasPressedThisFrame) Lod = !Lod;
            }
            Step(Time.unscaledDeltaTime);
        }

        /// <summary>Advances the 25 Hz logic by <paramref name="dt"/> seconds (0-2 ticks) and prepares the frame's meshes.</summary>
        public void Step(float dt)
        {
            if (Vm == null) return;
            int n = _clock.Advance(dt);
            for (int i = 0; i < n; i++)
            {
                PsxPad.CameraView(Vm, out _, out _, out _, out _, out _);
                ReadPad(out uint bits, out int lx, out int ly);
                if (AutoPad != 0) { bits = Vm.Tick >= AutoPadFrom ? AutoPad : 0; lx = -1; }
                if (Autopilot != null) Autopilot.Next(Vm, out bits, out lx, out ly);
                Vm.Ram.W32(0x80078E14, Vm.Ram.U32(0x80078E10));   // previous pad word (!0x78E14)
                PsxPad.Apply(Vm, bits, lx, ly);
                Vm.Frame();
                if (CheckLevelChange()) return;
            }
            RebuildWorldIfChanged(false);
            PlaceCamera();
            UpdateVisibility();
            BuildActors();
            Draw();
        }

        /// <summary>Runs <paramref name="ticks"/> logic ticks directly (tools/tests).</summary>
        public void RunTicks(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                PsxPad.CameraView(Vm, out _, out _, out _, out _, out _);
                Vm.Ram.W32(0x80078E14, Vm.Ram.U32(0x80078E10));
                if (Autopilot != null) { Autopilot.Next(Vm, out uint ab, out int alx, out int aly); PsxPad.Apply(Vm, ab, alx, aly); }
                else PsxPad.Apply(Vm, AutoPad != 0 && Vm.Tick >= AutoPadFrom ? AutoPad : 0);
                Vm.Frame();
                if (CheckLevelChange()) return;
            }
            RebuildWorldIfChanged(false);
            PlaceCamera();
            UpdateVisibility();
            BuildActors();
            Draw();
        }

        /// <summary>
        /// Keyboard / gamepad -> PS1 pad bits through the game's rebindable pad (<see cref="Controls"/>, U2), and the
        /// gamepad's left stick for an analog pad.
        /// </summary>
        public void ReadPad(out uint bits, out int lx, out int ly)
        {
            if (Controls == null) { Controls = new PsxControls(); Controls.Enable(); }
            bits = Controls.Held(); lx = -1; ly = -1;
            var gp = Gamepad.current;
            if (gp != null)
            {
                var st = gp.leftStick.ReadValue();
                if (st.sqrMagnitude > 0.01f) { lx = Mathf.Clamp(Mathf.RoundToInt(128 + st.x * 127), 0, 255); ly = Mathf.Clamp(Mathf.RoundToInt(128 - st.y * 127), 0, 255); }
            }
        }

        /// <summary>
        /// The camera strat's view (!0x240D4). PS1 -&gt; Unity: x mirrored (P1.1 finding: the PS1 world is right-handed,
        /// see <see cref="PsxLevel.ToUnity"/>), so a PS1 heading Î¸ turns the other way in Unity.
        /// </summary>
        void PlaceCamera()
        {
            if (!PsxPad.CameraView(Vm, out int ex, out int ey, out int ez, out int pitch, out int yaw)) return;
            float th = yaw * (Mathf.PI * 2 / 4096f), ph = pitch * (Mathf.PI * 2 / 4096f);
            var fwd = new Vector3(-Mathf.Sin(th) * Mathf.Cos(ph), -Mathf.Sin(ph), Mathf.Cos(th) * Mathf.Cos(ph));
            Cam.transform.SetPositionAndRotation(PsxLevel.ToUnity(ex, ey, ez), Quaternion.LookRotation(fwd, Vector3.up));
        }

        /// <summary>
        /// P1.3: this frame's world visibility (<see cref="PsxPortals"/>) from the camera view and projection.
        /// // Not the original (modern only): the wedge widens with the wider modern view (aspect over 4:3), so the
        /// sides of a widescreen picture are not culled away.
        /// </summary>
        void UpdateVisibility()
        {
            if (Portals == null || !Portals.Active || !PsxPad.CameraView(Vm, out int ex, out int ey, out int ez, out int pitch, out int yaw)) return;
            float widen = Mode == PsxRenderMode.Faithful ? 1f : Mathf.Max(1f, (float)Screen.width / Mathf.Max(1, Screen.height) / (4f / 3f));
            Portals.Update(ex, ey, ez, pitch, yaw, Vm.Ram.S32(StratVm.ProjH), widen);
        }

        // ------------------------------------------------------------------ level change (P1.2)
        /// <summary>
        /// A level change requested by op 0x201 (<see cref="PsxLevelFlow"/>): carry the progress RAM, load the new WAD,
        /// spawn its actors. // Not the original: the loading screen (LOADn.IMG) and the screen transition (!0x2A2C8)
        /// are not shown; the request is taken at the end of the tick.
        /// </summary>
        bool CheckLevelChange()
        {
            // U1: the front-end request and the game-over question go to the host (the launcher).
            uint req = Vm.Ram.U32(MiscOps4.ModeRequest);
            if (req == PsxLevelFlow.FrontEnd)
            {
                Vm.Ram.W32(MiscOps4.ModeRequest, 0);
                if (FrontEndRequested != null) { FrontEndRequested(); return true; }
                return false;
            }
            if (req == PsxLevelFlow.GameOver && Vm.Ram.U32(StratVm.TransitionDone) != 0 && GameOverRequested != null && !_gameOverAsked)
            {
                _gameOverAsked = true;
                _gameOverHeld = GameOverRequested();
            }
            if (_gameOverHeld) return true;
            string wad = PsxLevelFlow.Pending(Vm, out int t, out int l, out int m);
            if (wad == null) return false;
            Debug.Log($"[PSX] level change {WadName} -> {wad}");
            _carry = PsxLevelFlow.Carry(Vm);
            Visited.Add(wad);
            T = t; L = l; M = m; WadName = wad;
            Reload();
            OnLevelChanged?.Invoke(wad);
            return true;
        }

        /// <summary>Tears the level down and loads <see cref="WadName"/> (keeps the audio component and the carried RAM).</summary>
        public void Reload()
        {
            var kids = new List<GameObject>();
            foreach (Transform c in transform) if (Audio == null || c != Audio.transform) kids.Add(c.gameObject);
            foreach (var k in kids) Kill(k);
            if (_rt != null) { _rt.Release(); Kill(_rt); _rt = null; }
            ReleaseBackdrop();
            _models.Clear(); _modelIndex = null; _chunkModels = null; __atlas = null;
            Vm = null; Level = null; Error = null;
            LoadNow();
        }

        static void Kill(UnityEngine.Object o) { if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }

        void ReleaseBackdrop()
        {
            if (_backdropMesh != null) Kill(_backdropMesh);
            for (int i = 0; i < _backdropMaterials.Length; i++)
            {
                if (_backdropMaterials[i] != null) Kill(_backdropMaterials[i]);
                _backdropMaterials[i] = null;
            }
            _backdropMesh = null;
            _backdrop = null;
            _backdropModel = 0;
            _backdropColours = null;
        }

        /// <summary>Loads WAD <paramref name="wad"/> as if a door had sent the player there (tools / level select).</summary>
        public void ChangeLevel(string wad)
        {
            if (Vm != null) _carry = PsxLevelFlow.Carry(Vm);
            WadName = wad; T = wad[1] - '0'; L = wad[3] - '0'; M = int.Parse(wad.Substring(5, 3));
            Reload();
        }

        // ------------------------------------------------------------------ font (P1.2)
        void BuildFont(WadFile wad)
        {
            _font = null; _glyphUv.Clear();
            if (_fontTex != null) Kill(_fontTex);
            if (_barTex != null) { Kill(_barTex); _barTex = null; }
            if (!wad.Has("FINU")) return;
            var c = wad["FINU"];
            _font = new PsxFont(wad.Data, c.Offset, c.Size);
            const int W = 512;
            int x = 0, y = 0, rowH = 0;
            var place = new List<(int code, int x, int y)>();
            foreach (var kv in _font.Glyphs)
            {
                var (w, h, _) = kv.Value;
                if (x + w + 1 > W) { x = 0; y += rowH + 1; rowH = 0; }
                place.Add((kv.Key, x, y));
                x += w + 1; rowH = Math.Max(rowH, h);
            }
            int H = Mathf.NextPowerOfTwo(Math.Max(1, y + rowH + 1));
            _fontTex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "PSX font" };
            var px = new Color32[W * H];
            foreach (var (code, gx, gy) in place)
            {
                var (w, h, rgba) = _font.Glyphs[code];
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                    {
                        int o = (j * w + i) * 4;
                        px[(H - 1 - (gy + j)) * W + gx + i] = new Color32(rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]);
                    }
                _glyphUv[code] = new Rect(gx / (float)W, (H - gy - h) / (float)H, w / (float)W, h / (float)H);
            }
            _fontTex.SetPixels32(px);
            _fontTex.Apply();
        }

        /// <summary>
        /// The 2D layer: every glyph the VM drew this frame (dialogue boxes !0x52FA8, HUD text ops) at its 512x256 frame
        /// position, scaled into the 4:3 picture, colour / 128 (the GPU's texture modulation).
        /// </summary>
        void DrawText(Rect pic)
        {
            if (_fontTex == null || Vm == null) return;
            float sx = pic.width / 512f, sy = pic.height / 256f;
            var prev = GUI.color;
            foreach (var g in Vm.Text.Draws)
            {
                if (!_glyphUv.TryGetValue(g.Code, out var uv)) continue;
                var (w, h, _) = _font.Glyphs[g.Code];
                GUI.color = new Color(Mathf.Min(1, g.R / 128f), Mathf.Min(1, g.G / 128f), Mathf.Min(1, g.B / 128f), 1);
                GUI.DrawTextureWithTexCoords(new Rect(pic.x + g.X * sx, pic.y + g.Y * sy, w * sx, h * sy), _fontTex, uv, true);
            }
            GUI.color = prev;
        }

        /// <summary>Tools: draws this frame's glyphs into a captured 4:3 picture (CPU, nearest), as <see cref="DrawText"/> does on screen.</summary>
        public void DrawTextInto(Texture2D img)
        {
            var pixels = img.GetPixels32();
            DrawTextPixels(pixels, img.width, img.height, new Rect(0, 0, img.width, img.height));
            img.SetPixels32(pixels);
            img.Apply();
        }

        void DrawTextPixels(Color32[] px, int width, int height, Rect pic)
        {
            if (_font == null || Vm == null) return;
            float sx = pic.width / 512f, sy = pic.height / 256f;
            foreach (var g in Vm.Text.Draws)
            {
                if (!_font.Glyphs.TryGetValue(g.Code, out var gl)) continue;
                var (w, h, rgba) = gl;
                int x0 = (int)(pic.x + g.X * sx), y0 = (int)(pic.y + g.Y * sy);
                int x1 = (int)(pic.x + (g.X + w) * sx), y1 = (int)(pic.y + (g.Y + h) * sy);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        if (x < 0 || y < 0 || x >= width || y >= height) continue;
                        int gx = (int)((x - x0) / sx), gy = (int)((y - y0) / sy);
                        if (gx >= w || gy >= h) continue;
                        int o = (gy * w + gx) * 4;
                        if (rgba[o + 3] == 0) continue;
                        px[(height - 1 - y) * width + x] = new Color32((byte)Math.Min(255, rgba[o] * g.R / 128), (byte)Math.Min(255, rgba[o + 1] * g.G / 128), (byte)Math.Min(255, rgba[o + 2] * g.B / 128), 255);
                    }
            }
        }

        // ------------------------------------------------------------------ object lighting (P1.2)
        /// <summary>
        /// The model draw's light setup (!0x1F6AC; the level part from !0x1B5A0): light matrix rows = the map's light
        /// directions (map header +0x58), with rows 1/2 replaced by the direction to the strat's picked point lights
        /// (+0x156/+0x157, !0x364E8) and colour-matrix columns 1/2 by the light colour x falloff (1.0 inside the inner
        /// radius, linear to 0 at the range; type-2 lights x their intensity +0x1C); light colour matrix = map header
        /// +0x78; back colour = the ambient record (!0x78AD4 +0x44) or the strat's own (+0x158, op 0x207). Per vertex
        /// (GTE NCT): colour = ambient + LCM Â· clamp(LLM Â· R Â· n) / 16, in 0..255 with 128 = the texel's own colour.
        /// // Not the original: the depth cue (NCDT far colour), type-1 light flicker (!0x78A08) and the per-face
        /// "no vertex colour" flag 0x4000 are not applied.
        /// </summary>
        void ObjectLight(uint s, float[,] llm, float[,] lcm, float[] bk)
        {
            var r = Vm.Ram;
            uint hdr = r.U32(0x80078AE0);
            for (int a = 0; a < 3; a++)
                for (int b = 0; b < 3; b++)
                {
                    llm[a, b] = hdr == 0 ? 0 : r.S16(hdr + 0x58 + (uint)((a * 3 + b) * 2)) / 4096f;
                    lcm[a, b] = hdr == 0 ? 0 : r.S16(hdr + 0x78 + (uint)((a * 3 + b) * 2));
                }
            int[] pick = { r.U8(s + 0x156), r.U8(s + 0x157) };
            if (Vm.Level.LightCount > 0)
                for (int k = 0; k < 2; k++)
                {
                    if (pick[k] == 0xFF || pick[k] >= Vm.Level.LightCount) continue;
                    int slot = pick[k ^ 1] != 0xFF ? k + 1 : 2;
                    uint l = Vm.LightAddr(pick[k]);
                    long dx = r.S32(s + 0x34) - r.S32(l), dy = r.S32(s + 0x38) - r.S32(l + 4), dz = r.S32(s + 0x3C) - r.S32(l + 8);
                    double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (len < 1) { llm[slot, 0] = llm[slot, 1] = llm[slot, 2] = 0; }
                    else { llm[slot, 0] = (float)(-dx / len); llm[slot, 1] = (float)(-dy / len); llm[slot, 2] = (float)(-dz / len); }
                    int inner = r.S32(l + 0x14), outer = Vm.LightRange(l);
                    int f = len < outer ? (len > inner && outer > inner ? 0x1000 - (int)((len - inner) * 0x1000 / (outer - inner)) : 0x1000) : 0;
                    if (r.U8(l + 0x13) == 2) f = f * r.S32(l + 0x1C) >> 12;
                    for (int c = 0; c < 3; c++) lcm[c, slot] = r.U8(l + 0x10 + (uint)c) * f >> 8;
                }
            uint amb = r.U8(s + 0x15B) != 0 ? s + 0x158 : r.U32(0x80078AD4) + 0x44;
            for (int c = 0; c < 3; c++) bk[c] = r.U32(0x80078AD4) == 0 && r.U8(s + 0x15B) == 0 ? 128 : r.U8(amb + (uint)c);
        }

        static Color32 Lit(float[,] llm, float[,] lcm, float[] bk, Vector3 n)
        {
            float i0 = Mathf.Clamp01(llm[0, 0] * n.x + llm[0, 1] * n.y + llm[0, 2] * n.z);
            float i1 = Mathf.Clamp01(llm[1, 0] * n.x + llm[1, 1] * n.y + llm[1, 2] * n.z);
            float i2 = Mathf.Clamp01(llm[2, 0] * n.x + llm[2, 1] * n.y + llm[2, 2] * n.z);
            byte C(int c) => (byte)Mathf.Clamp(bk[c] + (lcm[c, 0] * i0 + lcm[c, 1] * i1 + lcm[c, 2] * i2) / 16f, 0, 255);
            return new Color32(C(0), C(1), C(2), 255);
        }

        // ------------------------------------------------------------------ world
        /// <summary>P1.3 (p1next): draw the far-distance low-detail models (!0x1CEA4 / !0x1F6AC, <see cref="LevelReloc.Far"/>); F7 toggles.
        /// // Not the original: a low-detail chunk is drawn without the baked colour set of chunk record +0x14 (its model's own face colours).</summary>
        public bool Lod = true;

        /// <summary>!0x1CEA4: the chunk's world model, or its low-detail model (+0x62) when the chunk origin is beyond the LOD distance (x/z).</summary>
        int LodModel(int chunk, int model)
        {
            var r = Vm.Ram;
            var x = Vm.Level;
            if (model < 0 || model >= x.WorldModels.Count) return model;
            int low = r.S16(Vm.AddrOfWadOffset(x.WorldModels[model].Header) + 0x62);
            if (low == 0) return model;
            uint cr = r.U32(r.U32(0x80078AE0) + 0x3C) + (uint)(chunk * 0x18);
            return LevelReloc.Far(Vm, r.S32(cr + 8) - r.S32(0x80078994), 0, r.S32(cr + 0x10) - r.S32(0x8007899C), false) ? low : model;
        }

        void RebuildWorldIfChanged(bool force)
        {
            var mp = Vm.Level.Map;
            if (mp == null) return;
            uint cm = Vm.Ram.U32(Vm.Ram.U32(0x80078AE0) + 0x4C);
            if (_chunkModels == null) _chunkModels = new int[mp.NChunks];
            bool changed = force;
            for (int i = 0; i < mp.NChunks; i++)
            {
                int v = Vm.Ram.S32(cm + (uint)(i * 4));
                if (Lod) v = LodModel(i, v);
                if (v != _chunkModels[i]) { _chunkModels[i] = v; changed = true; }
            }
            if (!changed) return;
            var pm = PsxMesh.BuildWorld(Vm.Level, Level.Wad.Textures, ci => _chunkModels[ci]);
            _wb.Clear();
            Append(_wb, pm, null);
            Upload(_world, _wb);
        }

        /// <summary>Appends a PsxMesh as primitives (quads = 2 triangles); <paramref name="xf"/> maps vertex positions (null = world units).</summary>
        void Append(WorldBuf b, PsxMesh pm, Func<int, Vector3> xf, Func<int, Color32> col = null, bool backdrop = false)
        {
            var tex = Level.Wad.Textures;
            int vb = b.Pos.Count;
            for (int i = 0; i < pm.Positions.Count; i++)
            {
                var p = pm.Positions[i];
                b.Pos.Add(xf != null ? xf(i) : PsxLevel.ToUnity(p.x, p.y, p.z));
                var c = pm.Colours[i];
                b.Col.Add(col != null ? col(i) : new Color32(c.r, c.g, c.b, 255));
                var t = pm.TexelUv[i];
                b.Uv0.Add(new Vector2(t.u, t.v));
                int ti = pm.Texture[i];
                if (ti >= 0)
                {
                    var r = tex.Records[ti];
                    b.Uv1.Add(new Vector4(r.TpageX, r.TpageY, r.ClutX, r.ClutY));
                    b.Uv2.Add(new Vector4(r.DepthMode, r.Abr, 1, 0));
                    var (au, av) = _atlas.Uv(r, ti, t.u, t.v);
                    b.Uv3.Add(new Vector2(au, 1f - av));
                }
                else { b.Uv1.Add(Vector4.zero); b.Uv2.Add(Vector4.zero); b.Uv3.Add(Vector2.zero); }
            }
            int tri = 0;
            while (tri < pm.TriFlags.Count)
            {
                int fl = pm.TriFlags[tri];
                bool quad = (fl & 0x800) != 0;
                int nt = quad ? 2 : 1;
                int i0 = tri * 3;
                int v0 = pm.Indices[i0];
                int vertices = quad ? 4 : 3;
                // NCLIP is bypassed for a double-sided face (0x400) and the background model.
                if (!backdrop && (fl & 0x400) == 0)
                    for (int k = 0; k < vertices; k++)
                    {
                        int vertex = vb + v0 + k;
                        var mode = b.Uv2[vertex];
                        mode.w = 1f;
                        b.Uv2[vertex] = mode;
                    }
                int abr = -1;
                if ((fl & 0x2000) != 0) abr = pm.Texture[v0] >= 0 ? tex.Records[pm.Texture[v0]].Abr : 0;
                b.Prims.Add((b.Idx.Count, nt, vb + v0, vertices, abr));
                b.PrimChunk.Add(tri < pm.TriChunk.Count ? pm.TriChunk[tri] : -1);
                for (int k = 0; k < nt * 3; k++) b.Idx.Add(vb + pm.Indices[i0 + k]);
                tri += nt;
            }
        }

        TextureAtlas __atlas;
        TextureAtlas _atlas => __atlas ??= new TextureAtlas(Level.Wad.Textures);

        static void Upload(Mesh m, WorldBuf b)
        {
            m.Clear();
            m.SetVertices(b.Pos);
            m.SetColors(b.Col);
            m.SetUVs(0, b.Uv0); m.SetUVs(1, b.Uv1); m.SetUVs(2, b.Uv2); m.SetUVs(3, b.Uv3);
            m.subMeshCount = 5;
            for (int s = 0; s < 5; s++) m.SetIndices(Array.Empty<int>(), MeshTopology.Triangles, s, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 10000f);
        }

        // The selected environment record can supply a camera-centred background model (HP1 !0x45F84, HP2 !0x4BAA4).
        void DrawBackdrop(int mode)
        {
            var ram = Vm.Ram;
            uint environment = ram.U32(LevelReloc.EnvironmentRecord);
            uint model = environment == 0 ? 0u : ram.U32(environment + 0x24);
            if (_backdropModel != model)
            {
                _backdropModel = model;
                if (_backdropMesh != null) _backdropMesh.Clear();
                int index = model == 0 ? -1 : Vm.Level.Models.FindIndex(m => Vm.AddrOfWadOffset(m.Header) == model);
                if (index >= 0)
                {
                    if (_backdropMesh == null)
                    {
                        _backdropMesh = new Mesh { name = "PSX backdrop" };
                        _backdrop = Rend("backdrop", _backdropMesh);
                        for (int i = 0; i < _backdropMaterials.Length; i++)
                        {
                            _backdropMaterials[i] = new Material(_opaque[i]) { name = "PSX backdrop", renderQueue = 1990 };
                            _backdropMaterials[i].SetFloat("_ZWrite", 0);
                        }
                    }
                    var buf = new WorldBuf();
                    Append(buf, PsxMesh.BuildBackdrop(Vm.Level, index, Level.Wad.Textures), null, backdrop: true);
                    Upload(_backdropMesh, buf);
                    _backdropMesh.subMeshCount = 1;
                    _backdropMesh.SetIndices(buf.Idx, MeshTopology.Triangles, 0);
                    _backdropColours = new Color32[buf.Pos.Count];
                    _backdropTint = default;
                }
            }
            if (_backdrop == null) return;
            _backdrop.enabled = _backdropMesh.vertexCount > 0;
            if (!_backdrop.enabled) return;

            byte Channel(uint address) => unchecked((byte)(ram.S32(address) >> 12));
            var tint = new Color32(Channel(LevelReloc.BackdropRed), Channel(LevelReloc.BackdropGreen), Channel(LevelReloc.BackdropBlue), 255);
            if (!_backdropTint.Equals(tint))
            {
                _backdropTint = tint;
                Array.Fill(_backdropColours, tint);
                _backdropMesh.SetColors(_backdropColours);
            }
            int yaw = ram.S32(environment + 0x28) + (ram.S32(LevelReloc.BackdropYaw) >> 12 & 0xFFF);
            float height = (ram.S32(environment + 0x2C) - 512) * PsxLevel.Scale;
            _backdrop.transform.SetPositionAndRotation(Cam.transform.position + Vector3.up * height,
                Quaternion.AngleAxis(yaw * (360f / 4096f), Vector3.up));
            _backdrop.transform.localScale = Vector3.one * 2f;
            _backdrop.sharedMaterial = _backdropMaterials[mode];
        }

        // ------------------------------------------------------------------ actors
        readonly Dictionary<uint, (PsxMesh mesh, int[] seg)> _models = new Dictionary<uint, (PsxMesh, int[])>();
        Dictionary<uint, int> _modelIndex;

        (PsxMesh mesh, int[] seg) Model(uint addr)
        {
            if (_models.TryGetValue(addr, out var m)) return m;
            if (_modelIndex == null)
            {
                _modelIndex = new Dictionary<uint, int>();
                for (int i = 0; i < Vm.Level.Models.Count; i++) _modelIndex[Vm.AddrOfWadOffset(Vm.Level.Models[i].Header)] = i;
            }
            if (!_modelIndex.TryGetValue(addr, out int idx)) { _models[addr] = (null, null); return (null, null); }
            var pm = PsxMesh.BuildModel(Vm.Level, idx, Level.Wad.Textures);
            // segment of every model vertex: groups of 3, a pad (+6) below 4 closes the segment after that many (!0x1F6AC)
            var mi = Vm.Level.Models[idx];
            var seg = new int[mi.NVerts];
            int v = 0, s = 0;
            while (v < mi.NVerts)
            {
                int pad = Bin.S16(Vm.Level.D, mi.Verts + v * 8 + 6);
                int take = pad > 0 && pad < 4 ? pad : 3;
                for (int k = 0; k < take && v + k < mi.NVerts; k++) seg[v + k] = s;
                v += take;
                if (pad > 0 && pad < 4) s++;
            }
            _models[addr] = (pm, seg);
            return _models[addr];
        }

        readonly float[,] _llm = new float[3, 3], _lcm = new float[3, 3];
        readonly float[] _bk = new float[3];

        void BuildActors()
        {
            _ab.Clear();
            var r = Vm.Ram;
            foreach (uint s in Vm.LiveStrats())
            {
                uint model = r.U32(s + StratField.Model);
                if (model == 0 || r.U32(model + 0x54) == 0 || (Vm.Flags(s) & 0x1000084) != 0) continue;
                if (PortalCulling && Portals != null && Portals.Active)
                {
                    // !0x1F6AC: the object's last matrix position (+0x78/+0x80) must be in a stamped cell of the camera strat's zone id
                    int ox = r.S32(s + 0x78), oz = r.S32(s + 0x80);
                    if (ox == 0 && oz == 0) { ox = r.S32(s + 0x34); oz = r.S32(s + 0x3C); }
                    if (!Portals.ObjectVisible(ox, oz)) continue;
                }
                // P1.3 (p1next): !0x1F6AC low-detail model (+0xCC) beyond !0x7B60C from the eye
                uint lod = r.U32(s + 0xCC);
                if (Lod && lod != 0 && r.U32(lod + 0x54) != 0 && LevelReloc.Far(Vm, r.S32(s + 0x34) - r.S32(0x80078994), r.S32(s + 0x38) - r.S32(0x80078998), r.S32(s + 0x3C) - r.S32(0x8007899C), true)) model = lod;
                var (pm, seg) = Model(model);
                if (pm == null) continue;
                uint verts = r.U32(model + 0x4C);
                uint anim = r.U32(s + StratField.Anim);
                bool skeletal = anim != 0 && r.U32(anim + 0x10) == 0;
                uint frame = r.U32(s + StratField.AnimFrame);
                int nseg = skeletal ? r.S32(anim + 0x18) : 0;
                var segM = new Matrix4x4[Math.Max(1, nseg)];
                for (int k = 0; k < segM.Length; k++) segM[k] = Matrix4x4.identity;
                if (skeletal)
                {
                    bool keyed = r.U32(anim + 0x20) != 0;
                    uint rec = keyed ? 0 : r.U32(r.U32(anim + 0x1C) + frame * 4);
                    for (int k = 0; k < nseg; k++)
                    {
                        if (keyed)
                        {
                            AnimSampler.SegmentPose(Vm, anim, frame, k, out float qx, out float qy, out float qz, out float qw, out float tx, out float ty, out float tz);
                            segM[k] = Matrix4x4.TRS(new Vector3(tx, ty, tz), new Quaternion(qx, qy, qz, qw), Vector3.one);
                        }
                        else if (rec != 0)
                        {
                            uint q = rec + (uint)(k * 24);
                            var mm = Matrix4x4.identity;
                            for (int a = 0; a < 3; a++) for (int c = 0; c < 3; c++) mm[a, c] = r.S16(q + (uint)((a * 3 + c) * 2)) / 4096f;
                            mm[0, 3] = r.S16(q + 0x12); mm[1, 3] = r.S16(q + 0x14); mm[2, 3] = r.S16(q + 0x16);
                            segM[k] = mm;
                        }
                    }
                }
                Vm.UpdateMatrix(s);
                var obj = Matrix4x4.identity;
                for (int a = 0; a < 3; a++) for (int c = 0; c < 3; c++) obj[a, c] = r.S16(s + 0x64 + (uint)((a * 3 + c) * 2)) / 4096f;
                var scale = Matrix4x4.Scale(new Vector3(r.S16(s + 0xD0), r.S16(s + 0xD2), r.S16(s + 0xD4)) / 4096f);
                obj = obj * scale;
                obj[0, 3] = r.S32(s + 0x34); obj[1, 3] = r.S32(s + 0x38); obj[2, 3] = r.S32(s + 0x3C);
                Func<int, Color32> col = null;
                uint nrm = r.U32(model + 0x50);
                if (ObjectLighting && nrm != 0)
                {
                    ObjectLight(s, _llm, _lcm, _bk);
                    var lit = new Dictionary<int, Color32>();
                    col = i =>
                    {
                        int src = pm.Source[i];
                        if (src < 0) return new Color32(128, 128, 128, 255);
                        if (lit.TryGetValue(src, out var cc)) return cc;
                        var n = new Vector3(r.S16(nrm + (uint)(src * 8)), r.S16(nrm + (uint)(src * 8 + 2)), r.S16(nrm + (uint)(src * 8 + 4)));
                        if (skeletal && src < seg.Length && seg[src] < segM.Length) n = segM[seg[src]].MultiplyVector(n);
                        n = obj.MultiplyVector(n).normalized;
                        return lit[src] = Lit(_llm, _lcm, _bk, n);
                    };
                }
                Append(_ab, pm, i =>
                {
                    int src = pm.Source[i];
                    var v = new Vector3(r.S16(verts + (uint)(src * 8)), r.S16(verts + (uint)(src * 8 + 2)), r.S16(verts + (uint)(src * 8 + 4)));
                    if (skeletal && src < seg.Length && seg[src] < segM.Length) v = segM[seg[src]].MultiplyPoint3x4(v);
                    var w = obj.MultiplyPoint3x4(v);
                    return new Vector3(-w.x, w.y, w.z) * PsxLevel.Scale;
                }, col);
            }
            Upload(_actors, _ab);
        }

        // ------------------------------------------------------------------ draw
        readonly List<long> _keys = new List<long>();

        /// <summary>
        /// Ordering table (faithful): each primitive's OTZ = average view depth / 4 (GTE AVSZ, world units), bucket
        /// = OTZ &gt;&gt; 5, or (OTZ &gt;&gt; 8) + 0xE0 beyond 0x2000 (the model draw !0x1F6AC); buckets draw far to near and,
        /// inside a bucket, the last primitive inserted first. F3 and modern mode can sort by depth in world units.
        /// The sort controls submission order. The depth buffer resolves occlusion at each pixel.
        /// </summary>
        void Rank(WorldBuf b, List<(WorldBuf b, int prim)> order, bool useOrderingTable)
        {
            var w2c = Cam.worldToCameraMatrix;
            bool cull = PortalCulling && Portals != null && Portals.Active && b == _wb;
            bool clip = NearClip && b == _wb;
            float near = NearClipUnits * PsxLevel.Scale;
            for (int p = 0; p < b.Prims.Count; p++)
            {
                if (cull) { int ch = b.PrimChunk[p]; if (ch >= 0 && ch < Portals.ChunkVisible.Length && !Portals.ChunkVisible[ch]) continue; }
                var (_, _, v0, nv, _) = b.Prims[p];
                float z = 0;
                int nearCount = 0;
                for (int k = 0; k < nv; k++)
                {
                    float d = -w2c.MultiplyPoint3x4(b.Pos[v0 + k]).z;
                    _depth[k] = d;
                    if (d < near) nearCount++;
                    z += d;
                }
                // !0x565EC: a world polygon whose vertices all carry the near outcode (SZ < 0x400, !0x56390) is rejected;
                // one with vertices on both sides is flagged and clipped at SZ 0x400 by !0x1BD38
                if (clip && nearCount == nv) continue;
                if (clip && nearCount > 0) { ClipNear(b, p, near); continue; }
                int key = Mathf.Max(0, (int)(z / nv / PsxLevel.Scale));
                if (useOrderingTable)
                {
                    int otz = key / 4;
                    key = otz < 0x2000 ? otz >> 5 : Mathf.Min(0x3FF, (otz >> 8) + 0xE0);
                }
                _keys.Add((-(long)key << 32) | (uint)~order.Count);
                order.Add((b, p));
            }
        }

        readonly List<(WorldBuf b, int prim)> _order = new List<(WorldBuf, int)>();
        readonly float[] _depth = new float[8];
        readonly List<int> _poly = new List<int>();
        readonly List<(Vector3 pos, Color32 col, Vector2 uv0, Vector2 uv3, float d)> _clipIn = new List<(Vector3, Color32, Vector2, Vector2, float)>(),
            _clipOut = new List<(Vector3, Color32, Vector2, Vector2, float)>();

        /// <summary>
        /// P1.3: the near clip of the world draw (!0x1BD38): the polygon (quad order 0, 1, 3, 2) is cut at view depth
        /// SZ 0x400 (<see cref="NearClipUnits"/>); position, Gouraud colour and texel coordinates are interpolated
        /// linearly in 3D as the native does (factor (0x400 - z1) / (z2 - z1)); the kept part goes to the clipped buffer
        /// (<see cref="_cb"/>) as a fan, drawn and ordered like any world primitive.
        /// </summary>
        void ClipNear(WorldBuf b, int p, float near)
        {
            var (_, _, v0, nv, abr) = b.Prims[p];
            _poly.Clear();
            if (nv == 4) { _poly.Add(v0); _poly.Add(v0 + 1); _poly.Add(v0 + 3); _poly.Add(v0 + 2); }
            else for (int k = 0; k < nv; k++) _poly.Add(v0 + k);
            _clipIn.Clear();
            foreach (int v in _poly) _clipIn.Add((b.Pos[v], b.Col[v], b.Uv0[v], b.Uv3[v], _depth[v - v0]));
            _clipOut.Clear();
            for (int i = 0; i < _clipIn.Count; i++)
            {
                var a = _clipIn[i]; var c = _clipIn[(i + 1) % _clipIn.Count];
                bool ain = a.d >= near, cin = c.d >= near;
                if (ain) _clipOut.Add(a);
                if (ain != cin)
                {
                    float t = (near - a.d) / (c.d - a.d);
                    _clipOut.Add((Vector3.Lerp(a.pos, c.pos, t), Color32.Lerp(a.col, c.col, t), Vector2.Lerp(a.uv0, c.uv0, t), Vector2.Lerp(a.uv3, c.uv3, t), near));
                }
            }
            if (_clipOut.Count < 3) return;
            int vb = _cb.Pos.Count;
            var uv1 = b.Uv1[v0]; var uv2 = b.Uv2[v0];
            foreach (var o in _clipOut)
            {
                _cb.Pos.Add(o.pos); _cb.Col.Add(o.col); _cb.Uv0.Add(o.uv0); _cb.Uv3.Add(o.uv3); _cb.Uv1.Add(uv1); _cb.Uv2.Add(uv2);
            }
            _cb.Prims.Add((_cb.Idx.Count, _clipOut.Count - 2, vb, _clipOut.Count, abr));
            _cb.PrimChunk.Add(-1);
            for (int k = 1; k + 1 < _clipOut.Count; k++) { _cb.Idx.Add(vb); _cb.Idx.Add(vb + k); _cb.Idx.Add(vb + k + 1); }
        }

        void Draw()
        {
            int mi = Mode == PsxRenderMode.Faithful ? 0 : 1;
            bool ot = Mode == PsxRenderMode.Faithful && OrderingTable;
            if (Mode == PsxRenderMode.Faithful)
            {
                if (_rt == null) _rt = PsxCamera.LowResTarget(512, 240);
                Shader.SetGlobalVector("_PsxRes", new Vector4(512, 240, 0, 0));
                Cam.targetTexture = _rt;
            }
            else Cam.targetTexture = null;
            if (_clear != null) _clear.enabled = Mode == PsxRenderMode.Faithful;
            Cam.aspect = Mode == PsxRenderMode.Faithful ? 4f / 3f : (float)Screen.width / Mathf.Max(1, Screen.height);
            ApplyProjection();
            UpdateFade();
            DrawBackdrop(mi);

            // ranks (faithful OT) or back-to-front order of the blended primitives (both modes); P1.3: world polygons
            // straddling SZ 0x400 are replaced by their clipped parts (_cb, both modes: the camera often stands in or
            // right behind a wall whose near part this clip removes, which is the original framing)
            _keys.Clear(); _order.Clear();
            _cb.Clear();
            Rank(_wb, _order, ot);
            Upload(_clipMesh, _cb);
            Rank(_cb, _order, ot);
            Rank(_ab, _order, ot);
            var keys = _keys.ToArray();
            var idx = new int[keys.Length];
            for (int i = 0; i < idx.Length; i++) idx[i] = i;
            Array.Sort(keys, idx);
            var subW = new List<int>[5]; var subA = new List<int>[5]; var subC = new List<int>[5];
            for (int s = 0; s < 5; s++) { subW[s] = new List<int>(); subA[s] = new List<int>(); subC[s] = new List<int>(); }
            for (int rank = 0; rank < idx.Length; rank++)
            {
                var (b, p) = _order[idx[rank]];
                var (i0, tris, _, _, abr) = b.Prims[p];
                var dst = (b == _wb ? subW : b == _cb ? subC : subA)[abr < 0 ? 0 : 1 + abr];
                for (int k = 0; k < tris * 3; k++) dst.Add(b.Idx[i0 + k]);
            }
            int ri = 0;
            foreach (var (mesh, subs) in new[] { (_world, subW), (_actors, subA), (_clipMesh, subC) })
            {
                for (int s = 0; s < 5; s++) mesh.SetIndices(subs[s], MeshTopology.Triangles, s, false);
                // renderer 1: opaque primitives + the opaque texels of the semi-transparent ones; renderer 2: their STP texels
                _r[ri++].sharedMaterials = new[] { _opaque[mi], _semiOpaque[mi], _semiOpaque[mi], _semiOpaque[mi], _semiOpaque[mi] };
                _r[ri++].sharedMaterials = new[] { _invisible[mi], _blend[mi, 0], _blend[mi, 1], _blend[mi, 2], _blend[mi, 3] };
            }
        }

        /// <summary>
        /// P1.2: the camera's real projection. The GTE projects with H (!0x78E8C, op 0x1C0 / !0x13AB8, default 0x19A *
        /// 0xA0 &gt;&gt; 8 = 256) into a 512 x 410 virtual screen centred at (256, 205) (!0x13ADC(0x200, 0x19A), re-set each
        /// frame in !0x27028), which the 512x256 frame shows at 4:3: tan(half horizontal fov) = 256 / H, tan(half vertical
        /// fov) = 205 / H (90Â° x 77Â° at H = 256). Faithful mode uses exactly that frustum; modern mode keeps the vertical
        /// one and widens to the window. // Not the original (modern only): the wider horizontal view.
        /// </summary>
        void ApplyProjection()
        {
            float h = Mathf.Max(16, Vm.Ram.S32(StratVm.ProjH));
            float n = Cam.nearClipPlane, f = Cam.farClipPlane;
            float m11 = h / 205f, m00 = Mode == PsxRenderMode.Faithful ? h / 256f : m11 / Mathf.Max(0.1f, Cam.aspect);
            var p = Matrix4x4.zero;
            p[0, 0] = m00; p[1, 1] = m11;
            p[2, 2] = -(f + n) / (f - n); p[2, 3] = -2f * f * n / (f - n); p[3, 2] = -1f;
            Cam.projectionMatrix = p;
        }

        /// <summary>The 4:3 picture rectangle on screen (pillarboxed).</summary>
        static Rect Picture(int width, int height)
        {
            float h = height, w = h * 4f / 3f;
            if (w > width) { w = width; h = w * 3f / 4f; }
            return new Rect((width - w) / 2, (height - h) / 2, w, h);
        }

        /// <summary>Renders the current frame and its text for batch screenshots.</summary>
        public Color32[] CaptureFrame(int width, int height)
        {
            if (Cam == null || Vm == null) return null;
            bool faithful = Mode == PsxRenderMode.Faithful;
            if (faithful && _rt == null) return null;
            var target = faithful ? _rt : RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previousActive = RenderTexture.active;
            var previousTarget = Cam.targetTexture;
            var previousAspect = Cam.aspect;
            var previousProjection = Cam.projectionMatrix;
            Texture2D readback = null;
            try
            {
                if (!faithful)
                {
                    Cam.aspect = (float)width / height;
                    ApplyProjection();
                }
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (RenderPipeline.SupportsRenderRequest(Cam, request)) RenderPipeline.SubmitRenderRequest(Cam, request);
                else { Cam.targetTexture = target; Cam.Render(); }

                RenderTexture.active = target;
                readback = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                var pixels = readback.GetPixels32();
                var pic = Picture(width, height);
                if (faithful)
                {
                    var source = pixels;
                    pixels = new Color32[width * height];
                    int x0 = Mathf.RoundToInt(pic.x), y0 = Mathf.RoundToInt(pic.y);
                    int w = Mathf.Min(width - x0, Mathf.RoundToInt(pic.width));
                    int h = Mathf.Min(height - y0, Mathf.RoundToInt(pic.height));
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                            pixels[(y + y0) * width + x + x0] = source[(y * target.height / h) * target.width + x * target.width / w];
                }
                if (PauseActive?.Invoke() != true) DrawTextPixels(pixels, width, height, pic);
                return pixels;
            }
            finally
            {
                RenderTexture.active = previousActive;
                Cam.targetTexture = previousTarget;
                Cam.aspect = previousAspect;
                Cam.projectionMatrix = previousProjection;
                if (readback != null) Kill(readback);
                if (!faithful) RenderTexture.ReleaseTemporary(target);
            }
        }

        /// <summary>P1.3 tools: the bounds of the current world mesh (Unity units).</summary>
        public Bounds WorldBounds
        {
            get
            {
                if (_wb == null || _wb.Pos.Count == 0) return new Bounds(Vector3.zero, Vector3.one);
                var b = new Bounds(_wb.Pos[0], Vector3.zero);
                foreach (var p in _wb.Pos) b.Encapsulate(p);
                return b;
            }
        }

        /// <summary>P1.3 tools: renders the current frame (modern projection) from a free camera pose.</summary>
        public Color32[] CaptureFrom(Vector3 eye, Quaternion rot, int width, int height)
        {
            var pos = Cam.transform.position; var r = Cam.transform.rotation;
            Cam.transform.SetPositionAndRotation(eye, rot);
            var far = Cam.farClipPlane;
            Cam.farClipPlane = 2000f;
            bool culling = PortalCulling, near = NearClip;
            PortalCulling = false;   // the whole world (actors keep this frame's visibility)
            NearClip = false;
            try { Draw(); return CaptureFrame(width, height); }
            finally { PortalCulling = culling; NearClip = near; Cam.farClipPlane = far; Cam.transform.SetPositionAndRotation(pos, r); Draw(); }
        }

        /// <summary>P1.3 tools: one log line about the camera, the player and the VM state.</summary>
        public string Describe()
        {
            if (Vm == null) return "no VM";
            var r = Vm.Ram;
            uint p = Vm.ObjA;
            string player = "none";
            if (p != 0)
            {
                var wp = PsxLevel.ToUnity(r.S32(p + 0x34), r.S32(p + 0x38), r.S32(p + 0x3C));
                var vp = Cam.WorldToViewportPoint(wp + Vector3.up * 0.5f);
                bool inView = vp.z > 0 && vp.x >= 0 && vp.x <= 1 && vp.y >= 0 && vp.y <= 1;
                player = $"{r.S32(p + 0x34)},{r.S32(p + 0x38)},{r.S32(p + 0x3C)} inView {inView} vp ({vp.x:F2},{vp.y:F2}) dist {Vector3.Distance(wp, Cam.transform.position):F2}m";
            }
            PsxPad.CameraView(Vm, out int ex, out int ey, out int ez, out int pitch, out int yaw);
            string vis = Portals == null || !Portals.Active ? "no portals" :
                $"portals {(Portals.Bypassed ? "bypassed" : Portals.UsedPortals ? "walk" : "grid")} zones {Portals.VisitedZones.Count} chunks {Array.FindAll(Portals.ChunkVisible, b => b).Length}/{Portals.ChunkVisible.Length} camZone {Portals.CameraZoneId}";
            return $"{vis} prims {_wb?.Prims.Count} actorPrims {_ab?.Prims.Count} strats {CountLive()} cam {ex},{ey},{ez} pitch {pitch} yaw {yaw} H {r.S32(StratVm.ProjH)} player {player} " +
                   $"glyphs {Vm.Text.Draws.Count} voices {Audio?.Started}/{Audio?.Playing} unported {string.Join(",", Vm.Missing.Keys)}";
        }

        Texture2D _barTex;

        void OnGUI()
        {
            if (PauseActive?.Invoke() == true) return;
            if (Error != null) { GUI.Label(new Rect(20, 20, 900, 60), "PS1 level failed to load: " + Error + " (Esc)"); return; }
            if (Event.current.type != EventType.Repaint) return;
            var pic = Picture(Screen.width, Screen.height);
            // 4:3 pillarbox, nearest-neighbour upscale of the internal target
            // FB1119 P2: the bars are drawn black here, not left to the clear camera (in the game app the screen
            // outside the picture showed whatever was left in the back buffer / other cameras' space)
            if (Mode == PsxRenderMode.Faithful && _rt != null)
            {
                // P1.3 round 6: an opaque black texture of our own (Unity's Texture2D.blackTexture is transparent black, 0,0,0,0)
                if (_barTex == null) { _barTex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { name = "psx bars" }; _barTex.SetPixel(0, 0, new Color32(0, 0, 0, 255)); _barTex.Apply(); }
                var black = _barTex;
                if (pic.x > 0)
                {
                    GUI.DrawTexture(new Rect(0, 0, pic.x + 1, Screen.height), black, ScaleMode.StretchToFill, false);
                    GUI.DrawTexture(new Rect(pic.xMax - 1, 0, Screen.width - pic.xMax + 1, Screen.height), black, ScaleMode.StretchToFill, false);
                }
                if (pic.y > 0)
                {
                    GUI.DrawTexture(new Rect(0, 0, Screen.width, pic.y + 1), black, ScaleMode.StretchToFill, false);
                    GUI.DrawTexture(new Rect(0, pic.yMax - 1, Screen.width, Screen.height - pic.yMax + 1), black, ScaleMode.StretchToFill, false);
                }
                GUI.DrawTexture(pic, _rt, ScaleMode.StretchToFill, false);
            }
            DrawText(pic);
        }
    }
}





