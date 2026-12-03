using System;
using System.Collections.Generic;
using HP.Fx.Particles;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using ParticleSystem = HP.Fx.Particles.ParticleSystem;

namespace HPRemake.Game
{
    /// <summary>
    /// Particles (M3 §2.7, hp1-magic.md §6): one HP.Fx <see cref="ParticleSystem"/> per ParticleFX actor of the
    /// simulation, updated from <c>ParticleFX.Describe()</c> by simulation time (the ticks that ran since the last frame,
    /// so a paused game freezes them and the tour's tick stepping drives them), drawn as camera-facing quads
    /// (UE1Particle shader) with the system's Style. A system whose actor is gone is removed with its particles (K10).
    /// The local simulation steps the systems once per tick with that tick's descriptors (see
    /// <see cref="Subscribe"/>). Presentation only: own RNG per system (seeded by the actor id), nothing goes back.
    ///
    /// Rendering (**uncertain**, URender's particle drawing was not read): PPRIM_Billboard quads of Width × Length UU
    /// (DrawScale scales the pattern, not the particles) rotated by the particle's spin; colour = particle RGB, translucent styles pre-multiplied by alpha;
    /// the texture is Textures[i] for i picked per particle among the non-empty entries (the original picks
    /// Textures[Rand] at emission). Line/liquid/shard primitives are drawn as billboards too.
    /// </summary>
    public sealed class ParticlePresenter : MonoBehaviour
    {
        public GameSession Session;
        /// <summary>Longest simulated time handed to the systems in one frame (seconds), in steps of at most 1/30 s.</summary>
        public float MaxCatchUp = 1f;
        public int LiveSystems => _systems.Count;
        /// <summary>Live particles per system (actor id) — tour evidence.</summary>
        public IEnumerable<(int id, int particles)> SystemCounts { get { foreach (var kv in _systems) yield return (kv.Key, kv.Value.System.Particles.Count); } }
        public int LiveParticles { get; private set; }

        /// <summary>Tour/debug: the first <paramref name="n"/> live particles of a system ("pos (x y z) size w×l alpha a rgb r g b age/life").</summary>
        public List<string> DescribeParticles(int id, int n)
        {
            var res = new List<string>();
            if (!_systems.TryGetValue(id, out var s)) return res;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var p in s.System.Particles)
            {
                if (res.Count >= n) break;
                res.Add(string.Format(ci, "pos ({0:0.#} {1:0.#} {2:0.#}) size {3:0.##}x{4:0.##} alpha {5:0.##} rgb {6:0.##} {7:0.##} {8:0.##} age {9:0.##}/{10:0.##}",
                    p.Position.X, p.Position.Y, p.Position.Z, p.Width, p.Length, p.Alpha, p.R, p.G, p.B, p.Age, p.Lifetime));
            }
            return res;
        }

        sealed class Sys
        {
            public ParticleSystem System;
            public ParticleSystemDesc Desc;
            public string[] Textures = new string[5];
            public byte Style;
            public bool Alive, Hidden;
            public string OwnerMesh;
            public Matrix4x4 OwnerToWorld;
            public float OwnerGlow = 1f;
            public bool OwnerHidden;
        }

        readonly Dictionary<int, Sys> _systems = new Dictionary<int, Sys>();
        readonly List<ParticleSource> _read = new List<ParticleSource>();
        readonly List<int> _done = new List<int>();
        readonly Dictionary<(string tex, byte style), Batch> _batches = new Dictionary<(string, byte), Batch>();
        int _lastTick = -1;
        object _lastSim;

        sealed class Batch
        {
            public Mesh Mesh;
            public Material Material;
            public Texture Tex; // PERF round 4: for ProceduralTextures.MarkDrawn
            public readonly List<Vector3> Pos = new List<Vector3>();
            public readonly List<Vector2> Uv = new List<Vector2>();
            public readonly List<Vector2> Corner = new List<Vector2>();
            public readonly List<Color> Col = new List<Color>();
            public readonly List<int> Idx = new List<int>();
            public void Clear() { Pos.Clear(); Uv.Clear(); Corner.Clear(); Col.Clear(); Idx.Clear(); }
        }

        SimRunner _runner;
        int _tickSteps;

        /// <summary>
        /// The local simulation advances the systems once per simulation tick (SimRunner.TickCompleted), with that
        /// tick's descriptors, as Engine.dll updates a ParticleFX once per rendered frame = tick: scripts change emission
        /// parameters every tick (SpellLearnFX sweeps Period by one tick's share, SpellLearnTrigger moves the trail), so
        /// one descriptor stretched over several ticks emits in clumps (the tour renders every 64 ticks). An online
        /// client only has the snapshot's descriptors and steps them per frame (fallback in LateUpdate).
        /// </summary>
        void Subscribe()
        {
            var runner = Session != null ? Session.Runner : null;
            if (runner == _runner) return;
            if (_runner != null) _runner.TickCompleted -= OnTick;
            _runner = runner;
            if (_runner != null) _runner.TickCompleted += OnTick;
        }

        void OnTick(int tick)
        {
            var sim = Session != null ? Session.FxFeed : null;
            if (sim == null || sim is RemotePresentation) return;
            if (sim.FxEpoch != _lastSim) { Clear(); _lastSim = sim.FxEpoch; _lastTick = sim.FxTick - 1; }
            int ticks = sim.FxTick - _lastTick;
            if (ticks <= 0) return;
            Step(sim, ticks);
            _tickSteps++;
        }

        void LateUpdate()
        {
            Subscribe();
            var sim = Session != null ? Session.FxFeed : null;
            if (sim == null) { Clear(); return; }
            if (sim.FxEpoch != _lastSim) { Clear(); _lastSim = sim.FxEpoch; _lastTick = sim.FxTick; }
            int ticks = sim.FxTick - _lastTick;
            if (ticks < 0) { Clear(); _lastSim = sim.FxEpoch; _lastTick = sim.FxTick; ticks = 0; } // restored to an earlier state: start over
            if (ticks > 0) Step(sim, ticks); // frame fallback (online client, or ticks the per-tick hook did not see)
            Draw();
        }

        /// <summary>
        /// Reads the systems and advances each by <paramref name="ticks"/> simulation ticks (frame fallback: at most
        /// <see cref="MaxCatchUp"/> seconds, in steps of at most 1/30 s). HP.Fx's Tick applies AParticleFX::Tick's rule
        /// (a system without particles and without a positive rate does not age, so it is not updated).
        /// </summary>
        void Step(IFxFeed sim, int ticks)
        {
            _lastTick = sim.FxTick;
            float dt = Mathf.Min(MaxCatchUp, ticks * (float)SimClock.TickSeconds);
            float maxStep = ticks == 1 ? dt : 1f / 30f;

            _read.Clear();
            sim.ReadParticleSystems(_read);
            foreach (var s in _systems.Values) s.Alive = false;
            foreach (var src in _read)
            {
                if (!_systems.TryGetValue(src.ActorId, out var s))
                    _systems[src.ActorId] = s = new Sys { System = new ParticleSystem((uint)(src.ActorId * 2654435761u) | 1u) };
                s.Desc = src.Desc;
                Array.Copy(src.Textures, s.Textures, s.Textures.Length);
                s.Style = src.Style;
                s.Hidden = src.Hidden;
                s.OwnerMesh = src.OwnerMesh;
                if (src.OwnerMesh != null) s.OwnerToWorld = OwnerMatrix(src);
                s.OwnerGlow = src.OwnerMesh != null ? src.OwnerScaleGlow : 1f;
                s.OwnerHidden = src.OwnerMesh != null && src.OwnerHidden;
                s.Alive = true;
            }
            _done.Clear();
            foreach (var kv in _systems)
            {
                var s = kv.Value;
                // K10 (owner 2026-11-13): the particles belong to their ParticleFX actor (UE1 draws an actor's particles
                // with the actor), so a destroyed system vanishes at once — the lesson's template/drawing systems
                // (SpellLearnTrigger.DestroyWand/DestroyTemplate) stayed on screen with their long lifetimes before.
                // Effect actors already live until their particles died (ParticleFX.Tick's destroy rule in the sim).
                if (!s.Alive) { _done.Add(kv.Key); continue; }
                if (s.Desc != null)
                    for (float left = dt; left > 1e-6f;)
                    {
                        float step = Mathf.Min(left, maxStep);
                        s.System.Tick(s.Desc, step);
                        left -= step;
                    }
            }
            foreach (var id in _done) _systems.Remove(id);
        }

        static uint Hash(float f) { unchecked { uint h = (uint)BitConverter.SingleToInt32Bits(f); h ^= h >> 16; h *= 0x7feb352d; h ^= h >> 15; return h; } }

        void Draw()
        {
            foreach (var b in _batches.Values) b.Clear();
            var content = Session.Level != null ? Session.Level.Source : null;
            int live = 0;
            foreach (var s in _systems.Values)
            {
                if (s.Hidden || s.Desc == null) continue;
                // K18 (owner 2026-11-13: broom rings did not disappear when flown through, did not look like the original):
                // Not the original (inferred, **uncertain**): a DIST_OwnerMesh system is drawn with its owner's ScaleGlow and
                // not at all once the owner hides. BroomHoop is DT_None (the particles are the hoop), yet its states pulse
                // ScaleGlow (HoopNextToHit), fade it to 0 in 0.7 s (HoopDisappearing) and then set bHidden (HoopInvisible),
                // which only shows if the ring particles carry them; the native render path is not located.
                if (s.OwnerHidden || s.OwnerGlow <= 0f) continue;
                int nTex = 0;
                for (int i = 0; i < s.Textures.Length; i++) if (s.Textures[i] != null) nTex++;
                if (nTex == 0) continue;
                // DrawScale scales the emission pattern (HP.Fx: the gesture template spans DrawScale UU; SilverSparkle01 in
                // the lesson has DrawScale 84), not the particle size.
                float scale = UnrealSpace.UnitScale;
                bool translucent = s.Style == 3;
                // Not the original (approximation): DIST_OwnerMesh (HP.Fx keeps such particles at the system's location)
                // — each particle is shown on a vertex of the owner's mesh (BroomHoopMesh: the hoop's ring), picked per
                // particle, with the owner's current transform; the original emits on the mesh and the particle then moves
                // on its own from there.
                var ownerVerts = s.OwnerMesh != null ? OwnerVertices(s.OwnerMesh) : null;
                var systemCentre = UnrealSpace.ToUnity(s.Desc.Location.X, s.Desc.Location.Y, s.Desc.Location.Z);
                foreach (var p in s.System.Particles)
                {
                    int pick = (int)(Hash(p.Lifetime) % (uint)nTex);
                    string tex = null;
                    for (int i = 0, k = 0; i < s.Textures.Length; i++) if (s.Textures[i] != null && k++ == pick) { tex = s.Textures[i]; break; }
                    if (!_batches.TryGetValue((tex, s.Style), out var b)) _batches[(tex, s.Style)] = b = NewBatch(content, tex, s.Style);
                    if (b.Material == null) continue;
                    float a = Mathf.Clamp01(p.Alpha);
                    var c = translucent ? new Color(p.R * a, p.G * a, p.B * a, 1f) : new Color(p.R, p.G, p.B, a);
                    if (s.OwnerGlow != 1f)
                    {
                        float g = s.OwnerGlow;
                        c = translucent ? new Color(Mathf.Min(1f, c.r * g), Mathf.Min(1f, c.g * g), Mathf.Min(1f, c.b * g), 1f) : new Color(c.r, c.g, c.b, Mathf.Min(1f, c.a * g));
                    }
                    float hw = 0.5f * p.Width * scale, hl = 0.5f * (p.Length > 0 ? p.Length : p.Width) * scale;
                    float cs = Mathf.Cos(p.Rotation), sn = Mathf.Sin(p.Rotation);
                    var centre = UnrealSpace.ToUnity(p.Position.X, p.Position.Y, p.Position.Z);
                    // K18: the vertex is picked from values fixed at the particle's birth (Lifetime, WidthTarget). It used the
                    // current Width, which changes every frame with SizeEndScale (Ring1..5: -1), so every ring particle jumped
                    // to another vertex each frame: the rings flickered.
                    if (ownerVerts != null) centre += s.OwnerToWorld.MultiplyPoint3x4(ownerVerts[(int)(Hash(p.Lifetime * 7.31f + p.WidthTarget) % (uint)ownerVerts.Length)]) - systemCentre;
                    int v0 = b.Pos.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        float x = (k == 0 || k == 3) ? -hw : hw, y = k < 2 ? -hl : hl;
                        b.Pos.Add(centre);
                        b.Corner.Add(new Vector2(x * cs - y * sn, x * sn + y * cs));
                        b.Uv.Add(new Vector2((k == 0 || k == 3) ? 0f : 1f, k < 2 ? 1f : 0f));
                        b.Col.Add(c);
                    }
                    b.Idx.Add(v0); b.Idx.Add(v0 + 1); b.Idx.Add(v0 + 2); b.Idx.Add(v0 + 2); b.Idx.Add(v0 + 3); b.Idx.Add(v0);
                    live++;
                }
            }
            LiveParticles = live;
            foreach (var b in _batches.Values)
            {
                b.Mesh.Clear();
                if (b.Idx.Count == 0 || b.Material == null) continue;
                b.Mesh.SetVertices(b.Pos);
                b.Mesh.SetUVs(0, b.Uv);
                b.Mesh.SetUVs(1, b.Corner);
                b.Mesh.SetColors(b.Col);
                b.Mesh.SetTriangles(b.Idx, 0);
                b.Mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
                ProceduralTextures.MarkDrawn(b.Tex); // PERF round 4: an animated texture steps only while drawn
                Graphics.RenderMesh(new RenderParams(b.Material) { layer = gameObject.layer }, b.Mesh, 0, Matrix4x4.identity);
            }
        }

        readonly Dictionary<string, Vector3[]> _ownerVerts = new Dictionary<string, Vector3[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Bind-pose vertices of a mesh in its pivot space (MeshFactory: the renderer's local space), cached.</summary>
        Vector3[] OwnerVertices(string mesh)
        {
            if (_ownerVerts.TryGetValue(mesh, out var v)) return v;
            v = null;
            var content = Session != null && Session.Level != null ? Session.Level.Source : null;
            try { var a = content?.Meshes.Get(mesh); if (a != null && a.Mesh != null && a.Mesh.vertexCount > 0) v = a.Mesh.vertices; }
            catch (Exception ex) { Debug.LogWarning($"[Particles] owner mesh {mesh}: {ex.Message}"); }
            _ownerVerts[mesh] = v;
            return v;
        }

        /// <summary>The owner's pivot space → Unity world (MeshFactory.Instantiate's frame chain at the owner's transform).</summary>
        Matrix4x4 OwnerMatrix(ParticleSource src)
        {
            var content = Session != null && Session.Level != null ? Session.Level.Source : null;
            MeshAsset a = null;
            try { a = content?.Meshes.Get(src.OwnerMesh); } catch (Exception) { }
            if (a == null) return Matrix4x4.identity;
            var m = a.Data.Lod;
            var actor = Matrix4x4.TRS(UnrealSpace.ToUnity(src.OwnerX, src.OwnerY, src.OwnerZ), UnrealSpace.ToUnity(src.OwnerPitch, src.OwnerYaw, src.OwnerRoll), Vector3.one);
            float ds = src.OwnerDrawScale > 0 ? src.OwnerDrawScale : 1f;
            var frame = Matrix4x4.TRS(Vector3.zero, UnrealSpace.ToUnity(m.RotOrigin), new Vector3(m.Scale.Y, m.Scale.Z, m.Scale.X) * (ds * UnrealSpace.UnitScale));
            var pivot = Matrix4x4.Translate(-(a.Data.IsSkeletal ? UnrealSpace.SkeletalRawToUnity(m.Origin) : UnrealSpace.UnrealToUnityUnscaled(m.Origin)));
            return actor * frame * pivot;
        }

        static Shader _shader;

        static Batch NewBatch(GameContentSource content, string tex, byte style)
        {
            var b = new Batch { Mesh = new Mesh { name = $"particles {tex}", indexFormat = IndexFormat.UInt32 } };
            b.Mesh.MarkDynamic();
            if (content == null || tex == null) return b;
            TextureAsset t = null;
            try { t = content.Textures.Get(tex, style == 2 ? true : (bool?)null); }
            catch (Exception ex) { Debug.LogWarning($"[Particles] {tex}: {ex.Message}"); }
            if (t?.Texture == null) return b;
            if (_shader == null) _shader = Shader.Find("HPRemake/UE1Particle") ?? Resources.Load<Shader>("HPRemake/UE1Particle");
            if (_shader == null) return b;
            b.Material = new Material(_shader) { name = $"particles {tex} style {style}" };
            b.Material.SetTexture("_MainTex", t.Texture);
            b.Tex = t.Texture;
            // ERenderStyle → PolyFlags: STY_Masked → PF_Masked, STY_Translucent → PF_Translucent, STY_Modulated → PF_Modulated.
            uint flags = style == 2 ? 2u : style == 3 ? 4u : style == 4 ? 0x40u : 0u;
            MaterialLibrary.ApplyDeviceState(b.Material, flags, SurfaceKind.Sprite);
            if (style <= 1) { b.Material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); b.Material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha); b.Material.SetFloat("_ZWrite", 0); b.Material.renderQueue = (int)RenderQueue.Transparent; }
            return b;
        }

        public void Clear()
        {
            _systems.Clear();
            foreach (var b in _batches.Values) { if (b.Mesh != null) Destroy(b.Mesh); if (b.Material != null) Destroy(b.Material); }
            _batches.Clear();
            _lastSim = null;
        }

        void OnDestroy() { if (_runner != null) _runner.TickCompleted -= OnTick; _runner = null; Clear(); }
    }
}
