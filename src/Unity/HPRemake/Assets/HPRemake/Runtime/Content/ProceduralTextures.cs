using System;
using System.Collections.Generic;
using HPRemake.Content.Procedural;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// Animated uploads of HP1's procedural textures (FireTexture, WetTexture, WaveTexture, IceTexture: the Fire.dll port
    /// in Content/Procedural). Each upload owns one engine; a hidden driver steps every live engine once per rendered
    /// frame (UTexture::Tick, Engine.dll!0x121470, with the frame delta) and writes its P8 output through the palette
    /// (Fire/Wave: the texture's own; Wet/Ice: the source texture's, Fire.dll!0x9900 / 0x9f20) into the same Texture2D,
    /// so every material and particle using the texture animates (the cauldron bubbles = HP_FX Particles.spin, a Wheel
    /// FireTexture; the potion cauldron's General.CauldronFire; the spell sparkles).
    /// PERF round 4: as in the original, only textures that were drawn are stepped and uploaded. The original ticks a
    /// texture when the renderer draws it (UTexture::Tick from the render path), so a texture nobody sees keeps its image
    /// and its simulation state. Here "drawn" = a renderer using the texture was visible to a camera in the last frame
    /// (<c>Renderer.isVisible</c>), or a batch drawn with <c>Graphics.RenderMesh</c> reported it (<see cref="MarkDrawn"/>:
    /// the particle, emitter and blob-shadow presenters). The users are found by scanning the scene's renderers
    /// (all at once after new textures were created, e.g. a level load; then a slice per frame, the whole scene about
    /// once a second). **Difference (presentation only):** visibility is per renderer (a BSP chunk, a mesh), not per
    /// surface, so a texture can tick a little more often than in the original, never less while a user is on screen;
    /// a user that appears outside a scan (a newly spawned mesh actor) is found within about a second, and its texture
    /// shows its last image until then. The step rate is the original's (Engine.dll!0x121470, ProceduralEngine.Tick:
    /// at most MaxFrameRate, or the fixed 60 Hz for MaxFrameRate 0, where the original stepped once per rendered
    /// frame), at most one upload per rendered frame.
    /// </summary>
    public static class ProceduralTextures
    {
        sealed class Entry
        {
            public ProceduralEngine Engine;
            public Texture2D Texture;
            public byte[] Table, Rgba;
            public int LastStep = -1;
            /// <summary>Renderers found using the texture (a destroyed one is dropped when met).</summary>
            public readonly List<Renderer> Users = new List<Renderer>();
            /// <summary>Last <c>Time.frameCount</c> a RenderMesh batch with this texture was submitted.</summary>
            public int MarkedFrame = int.MinValue;
        }

        static readonly List<Entry> _live = new List<Entry>();
        static readonly Dictionary<Texture, Entry> _byTexture = new Dictionary<Texture, Entry>(RefEq<Texture>.Instance);
        static Driver _driver;

        /// <summary>False: step every live texture, drawn or not (the pre-round-4 behaviour; tests without renderers).</summary>
        public static bool OnlyDrawn = true;

        // Statistics for the status log (TakeStats).
        static int _statFrames, _statTicked, _statUploads;
        static long _statTicks;

        /// <summary>Engines currently animating (tests, debug overlay).</summary>
        public static int LiveCount => _live.Count;

        /// <summary>Steps taken by the engine of <paramref name="tex"/> (−1: not animated). Tests.</summary>
        public static int StepsOf(Texture2D tex)
        {
            foreach (var e in _live) if (e.Texture == tex) return e.Engine.StepCount;
            return -1;
        }

        /// <summary>An animated texture for a procedural texture, or null when the port does not animate its kind.</summary>
        public static Texture2D TryCreate(DecodedTexture d, bool masked)
        {
            ProceduralEngine engine;
            try
            {
                engine = ProceduralEngine.Create(d.Procedural, d.ProcWidth, d.ProcHeight,
                    d.ProcSource, d.ProcSourceW, d.ProcSourceH, d.ProcGlass, d.ProcGlassW, d.ProcGlassH);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Content] procedural {d.Key}: {ex.Message}");
                return null;
            }
            if (engine == null) return null;
            if (engine.StepCount == 0) engine.Step(); // PrimeCount 0 (the Ice backdrop): a first image, not index 0 everywhere
            byte[] pal = engine.UsesSourcePalette ? d.ProcSourcePalette ?? d.PaletteRgba : d.PaletteRgba ?? d.ProcSourcePalette;
            if (pal == null) return null;
            var e = new Entry
            {
                Engine = engine,
                Table = TextureFactory.BuildPaletteTable(pal, masked),
                Rgba = new byte[engine.Width * engine.Height * 4],
                Texture = new Texture2D(engine.Width, engine.Height, TextureFormat.RGBA32, false, false)
                {
                    name = d.Key + (masked ? " (procedural, masked)" : " (procedural)"),
                    wrapMode = TextureWrapMode.Repeat,
                },
            };
            Write(e);
            d.Note = null; // the pixels are the original's simulation now
            _live.Add(e);
            Debug.Log($"[Content] animated texture {d.Key}: {d.Procedural.Kind} {engine.Width}x{engine.Height}");
            _byTexture[e.Texture] = e;
            _scanAll = true; // its users are being built now: look at the whole scene on the next frame
            EnsureDriver();
            return e.Texture;
        }

        static void Write(Entry e)
        {
            var ix = e.Engine.Indices;
            var t = e.Table;
            var px = e.Rgba;
            for (int i = 0, o = 0; i < ix.Length; i++, o += 4)
            {
                int p = ix[i] << 2;
                px[o] = t[p]; px[o + 1] = t[p + 1]; px[o + 2] = t[p + 2]; px[o + 3] = t[p + 3];
            }
            e.Texture.SetPixelData(px, 0);
            e.Texture.Apply(false, false);
            e.LastStep = e.Engine.StepCount;
            _statUploads++;
        }

        /// <summary>A batch drawn with Graphics.RenderMesh uses <paramref name="tex"/> this frame (no renderer to ask).</summary>
        public static void MarkDrawn(Texture tex)
        {
            if (_byTexture.Count > 0 && tex is object && _byTexture.TryGetValue(tex, out var e)) e.MarkedFrame = Time.frameCount;
        }

        /// <summary>Steps the live engines that were drawn (all of them when <see cref="OnlyDrawn"/> is false) by
        /// <paramref name="dt"/> seconds and uploads the changed ones.</summary>
        public static void TickAll(float dt)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            if (OnlyDrawn) ScanUsers();
            int frame = Time.frameCount;
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var e = _live[i];
                if (e.Texture == null) // destroyed with its level's uploads
                {
                    _live.RemoveAt(i);
                    RemoveDestroyedKeys();
                    continue;
                }
                if (OnlyDrawn && !Drawn(e, frame)) continue;
                _statTicked++;
                e.Engine.Tick(dt);
                if (e.Engine.StepCount != e.LastStep) Write(e);
            }
            _statFrames++;
            _statTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        static bool Drawn(Entry e, int frame)
        {
            if (e.MarkedFrame >= frame - 1) return true; // this or the last frame's RenderMesh batches
            var users = e.Users;
            for (int k = users.Count - 1; k >= 0; k--)
            {
                var r = users[k];
                if (r == null) { users.RemoveAt(k); continue; }
                if (r.isVisible) return true; // drawn by a camera in the last rendered frame
            }
            return false;
        }

        static void RemoveDestroyedKeys()
        {
            List<Texture> dead = null;
            foreach (var kv in _byTexture) if (kv.Key == null) (dead ??= new List<Texture>()).Add(kv.Key);
            if (dead != null) foreach (var t in dead) _byTexture.Remove(t);
        }

        // ---- users: which renderers draw which procedural texture ----------------------------------------------------

        const int ScanSlice = 96;          // renderers looked at per frame between full scans
        const float RescanSeconds = 1f;    // a new list of the scene's renderers at most this often
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static bool _scanAll;
        static Renderer[] _scan = Array.Empty<Renderer>();
        static int _scanAt;
        static float _scanListTime = float.NegativeInfinity;
        static readonly List<Material> _mats = new List<Material>();
        // Material → its procedural texture's entry (null: none). Every material here sets _MainTex when it is made
        // (MaterialLibrary, the level builders, the presenters); cleared with each new renderer list.
        static readonly Dictionary<Material, Entry> _matEntry = new Dictionary<Material, Entry>(RefEq<Material>.Instance);

        static void ScanUsers()
        {
            if (_live.Count == 0) return;
            int n = ScanSlice;
            if (_scanAll || _scanAt >= _scan.Length)
            {
                if (!_scanAll && Time.unscaledTime - _scanListTime < RescanSeconds) return;
                _scan = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
                _scanAt = 0;
                _scanListTime = Time.unscaledTime;
                _matEntry.Clear();
                if (_scanAll) n = _scan.Length;
                _scanAll = false;
            }
            int end = Math.Min(_scan.Length, _scanAt + n);
            for (; _scanAt < end; _scanAt++)
            {
                var r = _scan[_scanAt];
                _scan[_scanAt] = null;
                if (r == null) continue;
                r.GetSharedMaterials(_mats);
                for (int m = 0; m < _mats.Count; m++)
                {
                    var mat = _mats[m];
                    if (mat == null) continue;
                    if (!_matEntry.TryGetValue(mat, out var e))
                    {
                        e = null;
                        if (mat.HasTexture(MainTexId))
                        {
                            var t = mat.GetTexture(MainTexId);
                            if (t != null) _byTexture.TryGetValue(t, out e);
                        }
                        _matEntry[mat] = e;
                    }
                    if (e != null && !e.Users.Contains(r)) e.Users.Add(r);
                }
            }
            _mats.Clear();
        }

        /// <summary>Status log (PERF round 4): "live/ticked per frame/uploads per frame/ms per frame/renderer users" since
        /// the last call.</summary>
        public static string TakeStats()
        {
            int f = Math.Max(1, _statFrames);
            int users = 0;
            foreach (var e in _live) users += e.Users.Count;
            string s = System.FormattableString.Invariant(
                $"{_live.Count}/{(double)_statTicked / f:0.0}/{(double)_statUploads / f:0.0}/{_statTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / f:0.000}/{users}");
            _statFrames = _statTicked = _statUploads = 0; _statTicks = 0;
            return s;
        }

        sealed class RefEq<T> : IEqualityComparer<T> where T : class
        {
            public static readonly RefEq<T> Instance = new RefEq<T>();
            public bool Equals(T a, T b) => ReferenceEquals(a, b);
            public int GetHashCode(T o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        static void EnsureDriver()
        {
            if (_driver != null || !Application.isPlaying) return;
            var go = new GameObject("Procedural textures") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _driver = go.AddComponent<Driver>();
        }

        sealed class Driver : MonoBehaviour
        {
            void LateUpdate() => TickAll(Mathf.Min(Time.unscaledDeltaTime, 0.25f));
        }
    }
}
