using System;
using System.Collections.Generic;
using HPRemake.Content;
using HPRemake.Simulation;
using Unreal.Formats.Particles;
using UnityEngine;
using UnityEngine.Rendering;
using Emitter3 = HP.Game.HP3.Engine.Emitter;

namespace HPRemake.Game
{
    /// <summary>
    /// HP3 (KW-UE2) particle emitters (H3.4): every Engine.Emitter actor of the HP3 simulation — the spell effects the
    /// simulation spawns (HGame.baseSpell charge/fly/hit, hit-wall: AloFlyEmitter, WandEmitter, HitComboEmitter, …) and
    /// the emitters placed in the map — drawn with its SpriteEmitter sub-objects (Unreal.Formats Ue2EmitterReader: the
    /// class defaults' Emitters, or a placed actor's own Emitters from the map package).
    ///
    /// **Not the original (presentation approximation of UE2's native ParticleEmitter::UpdateParticles/SpawnParticle,
    /// labelled):** particles are simulated per rendered frame with the presentation's own random numbers (UE2 runs them
    /// in the renderer too, so they never affect gameplay); spawning and respawning follow UpdateParticles (see Step,
    /// FB1126 T26); start
    /// location/velocity ranges in the actor's axes; acceleration, velocity loss, spin, ColorScale/SizeScale curves,
    /// fade in/out, Opacity × the actor's fade (Emitter.FxOpacity), texture subdivisions; sprites face the camera with a
    /// half-extent of the particle size (**uncertain**); DrawStyle → blend (Translucent: One/InvSrcColor, AlphaBlend,
    /// Modulated, Brighten: One/One, Darken). Not drawn: mesh/beam/spark emitters, revolution, collision, the emitters'
    /// lights. Killed emitters (Emitter.Kill) spawn no more; a destroyed actor's particles vanish with it (UE2 does the same
    /// for a destroyed emitter).
    /// </summary>
    public sealed class Ue2EmitterPresenter : MonoBehaviour
    {
        public GameSession Session;

        /// <summary>Live emitter actors drawn / particles drawn last frame (tests, status log).</summary>
        public int LiveEmitters => _systems.Count;
        public int LiveParticles { get; private set; }
        /// <summary>Emitter class names seen (tests, log).</summary>
        public readonly HashSet<string> ClassesSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>FB1126 (tests): particles drawn last frame per emitter class ("SpellGesture") and per class and sprite
        /// emitter index ("SpellGesture#0").</summary>
        public readonly Dictionary<string, int> DrawnByClass = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        struct Particle
        {
            public Vector3 Pos, Vel;     // UU, world (relative: actor local)
            public float Age, Life, Size, Spin, SpinRate, VelLoss;
            public Vector3 ColorMul;
            public int Sub;
            /// <summary>Spawned this update: not aged until the next (UE2 particle flag 4).</summary>
            public bool Fresh;
        }

        sealed class EmState
        {
            public Ue2SpriteEmitterDef Def;
            public Particle[] P;
            public int Count;
            public float SpawnAcc;
            /// <summary>UE2 ActiveParticles: slots used at least once (the spawn rate switches when all were).</summary>
            public int SpawnedTotal;
            /// <summary>UE2 ParticleIndex: the next slot a spawn writes (round robin, overwriting).</summary>
            public int Next;
        }

        sealed class Sys
        {
            public List<EmState> Emitters = new List<EmState>();
            public bool Alive;
            public Vector3 Loc;          // UU
            public Quaternion Rot = Quaternion.identity;   // Unreal axes
            public float Opacity = 1f;
            public bool Killed, Hidden;
            /// <summary>H3.7 T5: HGame.SpellGesture — every emitter draws this texture (the spell's SpellIcon), and the
            /// second emitter's sphere radius range is Max(R, Min) .. Max(R · 1.1, Max) (SetReadyToCast).</summary>
            public string TextureOverride;
            public float GestureRadius;
            /// <summary>H3.9 (tests, logs): the actor's class and name.</summary>
            public string Class, Name;
            /// <summary>FB1126 T22: KW's Emitter line (fTimeToFill, bAddOverTime, bDeleteOverTime, the LineExpression
            /// delegate's object: RetractumSpell.LineForFX).</summary>
            public HP.Game.HP3.HGame.RetractumSpell LineSpell;
            public float TimeToFill;
            public bool AddOverTime, DeleteOverTime;
            public HP.Sim.Vector LastTargetLoc;
            public float LastTargetRad;
            public HP.Game.HP3.HGame.LumosSparklesTrigger LumosSurface;
            public MeshFilter SurfaceFilter;
            public Vector3[] SurfaceVertices;
            public int[] SurfaceTriangles;
        }

        /// <summary>
        /// FB1126 T22 (owner: "Carpe Retractum: no rope VFX"): HGame.RetractumSpell.LineForFX, the fly emitter's
        /// LineExpression — a point of the lasso at Alpha (0 = the wand, 1 = the target), in the emitter's (relative) frame:
        /// Origin = Alpha·(−Y)·|target − Start|, wobbling X/Z axes (random ±1 plus the lasso loop growing with Alpha
        /// over the cast time, and a 70·Alpha sine/cosine swirl that fades out in the second fTimeToHit), Y jitter ±1.
        /// The particle is placed at Origin + XAxis + YAxis + ZAxis (UParticleEmitter::SpawnParticle, PTLS_Line,
        /// Engine.dll !0x10464c90). **Not the original (labelled):** evaluated by the presentation with its own random
        /// stream (the script's FRand would advance the simulation's). The fill follows the spell's elapsed time.
        /// </summary>
        HP.Sim.Vector LineForFX(Sys s, float Alpha)
        {
            var sp = s.LineSpell;
            if (sp.TargetActor != null && !sp.TargetActor.bDeleteMe)
            {
                s.LastTargetLoc = sp.TargetActor.Location;
                if (sp.TargetActor is HP.Game.HP3.HGame.RetractumTarget rt) s.LastTargetRad = rt.fSpellEndSize;
                else if (sp.TargetActor is HP.Game.HP3.HGame.SpellTrigger st) s.LastTargetRad = st.fSpellEndSize;
                else s.LastTargetRad = sp.TargetActor.CollisionRadius;
            }
            float FRand() => (float)_rng.NextDouble();
            var d = s.LastTargetLoc - sp.Start;
            float dist = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
            float tt = sp.fTimeToHit;
            // The script calls FClamp(0.0, 1.0, fTimeSoFar / fTimeToHit): value 0 below the lower bound 1 gives 1 always,
            // so the lasso factor is Alpha³·lastTargetRad (as the original computes it).
            float lasso = Alpha / FClampUe(0f, 1f, sp.fTimeSoFar / tt);
            lasso *= s.LastTargetRad * lasso * lasso;
            float swirl = 70f * Alpha * FClampUe(2f - sp.fTimeSoFar / tt, 0f, 1f);
            float ang = 5f * (sp.fTimeSoFar + 6.28f) * (1f - Alpha);
            var origin = new HP.Sim.Vector(0f, -Alpha * dist, 0f);   // Alpha·(−Y)·VSize
            float zs = (1f + lasso) * (1f - 2f * FRand()) + swirl * (float)Math.Sin(ang);
            float ys = 1f - 2f * FRand();
            float xs = (1f + lasso) * (1f - 2f * FRand()) + swirl * (float)Math.Cos(ang);
            // The axes are X·xs, Y·ys, Z·zs (X, Y, Z = the unit axes of the spell's StatePreHit.Tick).
            return new HP.Sim.Vector(origin.X + xs, origin.Y + ys, origin.Z + zs);
        }

        /// <summary>Core.Object.FClamp(V, A, B) as the engine computes it (execFClamp: Clamp(V, A, B) =
        /// V &lt; A ? A : V &lt; B ? V : B).</summary>
        static float FClampUe(float v, float a, float b) => v < a ? a : v < b ? v : b;
        readonly Dictionary<Type, string> _spellIcons = new Dictionary<Type, string>();

        string SpellIcon(Type spellClass)
        {
            if (spellClass == null) return null;
            if (_spellIcons.TryGetValue(spellClass, out var t)) return t;
            try { lock (_sim.Registry) t = Ue2EmitterReader.ClassDefaultObject(_sim.Registry, spellClass.Name, "SpellIcon"); }
            catch (Exception ex) { Debug.LogWarning($"[Emitters] SpellIcon of {spellClass.Name}: {ex.Message}"); t = null; }
            _spellIcons[spellClass] = t;
            Debug.Log($"[Emitters] spell symbol of {spellClass.Name}: {t ?? "none"}");
            return t;
        }

        readonly Dictionary<int, Sys> _systems = new Dictionary<int, Sys>();
        readonly Dictionary<string, List<Ue2SpriteEmitterDef>> _defsByClass = new Dictionary<string, List<Ue2SpriteEmitterDef>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, List<Ue2SpriteEmitterDef>> _defsByPlaced = new Dictionary<string, List<Ue2SpriteEmitterDef>>(StringComparer.OrdinalIgnoreCase);
        readonly List<int> _gone = new List<int>();
        Hp3Simulation _sim;
        System.Random _rng = new System.Random(1234);

        float R(Ue2Range r) => r.Min == r.Max ? r.Min : r.Min + (float)_rng.NextDouble() * (r.Max - r.Min);
        Vector3 R(Ue2RangeVector v) => new Vector3(R(v.X), R(v.Y), R(v.Z));

        List<Ue2SpriteEmitterDef> DefsFor(Emitter3 e)
        {
            string cls = e.GetType().Name;
            // A placed emitter (bNoDelete, from the map) may carry its own Emitters sub-objects in the map package; else
            // the class defaults' Emitters.
            if (e.bNoDelete && !e.ObjectName.IsNone)
            {
                string key = e.ObjectName.Text;
                if (!_defsByPlaced.TryGetValue(key, out var pl))
                {
                    pl = new List<Ue2SpriteEmitterDef>();
                    try
                    {
                        var pkg = _sim.Game.Packages.Get(_sim.Map);
                        if (pkg != null)
                            foreach (var ex in pkg.Exports)
                            {
                                if (!string.Equals(ex.Name, key, StringComparison.OrdinalIgnoreCase) || !string.Equals(ex.ClassName, cls, StringComparison.OrdinalIgnoreCase)) continue;
                                var props = Unreal.Formats.Core.ObjectReader.ReadObject(pkg, ex, out _);
                                if (props.Has("Emitters")) { Ue2EmitterReader.ReadEmitters(_sim.Game.Packages, props, pl); if (pl.Count == 0) pl = null; }
                                else pl = null;
                                break;
                            }
                    }
                    catch (Exception ex2) { Debug.LogWarning($"[Emitters] placed {key}: {ex2.Message}"); pl = null; }
                    _defsByPlaced[key] = pl;
                    if (pl != null) Debug.Log($"[Emitters] placed {key}: {pl.Count} sprite emitter(s) — {pl[0]}");
                }
                if (pl != null) return pl;
            }
            if (_defsByClass.TryGetValue(cls, out var l)) return l;
            try { lock (_sim.Registry) l = Ue2EmitterReader.ForClass(_sim.Registry, cls); }
            catch (Exception ex) { Debug.LogWarning($"[Emitters] {cls}: {ex.Message}"); l = new List<Ue2SpriteEmitterDef>(); }
            _defsByClass[cls] = l;
            Debug.Log($"[Emitters] class {cls}: {l.Count} sprite emitter(s){(l.Count > 0 ? " — " + l[0] : "")}");
            return l;
        }

        void LateUpdate()
        {
            var sim = Session != null ? Session.Sim as Hp3Simulation : null;
            if (sim != _sim) { Clear(); _sim = sim; }
            if (_sim == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (Session.MenuOpen) dt = 0f;
            foreach (var s in _systems.Values) s.Alive = false;
            foreach (var a in _sim.World.Actors)
            {
                if (!(a is Emitter3 e) || e.bDeleteMe) continue;
                if (!_systems.TryGetValue(e.ActorId, out var s))
                {
                    var defs = DefsFor(e);
                    s = new Sys();
                    foreach (var d in defs)
                        if (!d.Disabled && d.MaxParticles > 0) s.Emitters.Add(new EmState { Def = d, P = new Particle[Mathf.Min(d.MaxParticles, 4096)] });
                    s.Class = e.GetType().Name;
                    s.Name = e.ObjectName.IsNone ? null : e.ObjectName.Text;
                    s.LumosSurface = e.Owner as HP.Game.HP3.HGame.LumosSparklesTrigger;
                    _systems[e.ActorId] = s;
                    ClassesSeen.Add(e.GetType().Name);
                }
                s.Alive = true;
                s.Loc = new Vector3(e.Location.X, e.Location.Y, e.Location.Z);
                s.Rot = UnrealRot(e.Rotation.Pitch, e.Rotation.Yaw, e.Rotation.Roll);
                s.Opacity = Mathf.Clamp01(e.FxOpacity);
                // FB1126 T22: the KW line (PTLS_Line emitters; the Carpe Retractum lasso).
                s.LineSpell = e.__LineExpression__Delegate as HP.Game.HP3.HGame.RetractumSpell;
                s.TimeToFill = e.fTimeToFill;
                s.AddOverTime = e.bAddOverTime;
                s.DeleteOverTime = e.bDeleteOverTime;
                s.Killed = e.bKilled;
                s.Hidden = e.bHidden;
                if (s.LumosSurface != null && s.SurfaceFilter == null)
                {
                    s.SurfaceFilter = Session.Presenter.VisualOf(s.LumosSurface.ActorId)?.GetComponentInChildren<MeshFilter>();
                    if (s.SurfaceFilter != null && s.SurfaceFilter.sharedMesh != null)
                    {
                        s.SurfaceVertices = s.SurfaceFilter.sharedMesh.vertices;
                        s.SurfaceTriangles = s.SurfaceFilter.sharedMesh.triangles;
                    }
                }
                if (e is HP.Game.HP3.HGame.SpellGesture g)
                {
                    s.TextureOverride = SpellIcon(g.GestureSpellClass);
                    s.GestureRadius = g.GestureRadius;
                }
            }
            _gone.Clear();
            foreach (var kv in _systems) if (!kv.Value.Alive) _gone.Add(kv.Key);
            foreach (var id in _gone) _systems.Remove(id);
            if (dt > 0f) foreach (var s in _systems.Values) Step(s, dt);
            Draw();
        }

        /// <summary>An Unreal rotator as a rotation in Unreal axes (yaw about Z, pitch about Y, roll about X).</summary>
        static Quaternion UnrealRot(int pitch, int yaw, int roll)
        {
            const float k = 360f / 65536f;
            // Match Coords.FromRotation in Unreal axes. Positive pitch raises X and positive roll lowers Y.
            return Quaternion.AngleAxis(yaw * k, Vector3.forward) * Quaternion.AngleAxis(-pitch * k, Vector3.up) * Quaternion.AngleAxis(-roll * k, Vector3.right);
        }

        /// <summary>
        /// FB1126 T26: UE2 UParticleEmitter::UpdateParticles (HP3 Engine.dll!0x1030cd88) / SpawnParticles (!0x10302d06):
        /// first the spawn — rate AutomaticInitialSpawning ? MaxParticles / LifetimeRange.Center : InitialParticlesPerSecond
        /// while not every slot has been used (ActiveParticles &lt; MaxActiveParticles), then ParticlesPerSecond; each
        /// spawn writes the next slot round robin (ParticleIndex, overwriting a live particle) and is not aged this
        /// update; then every particle ages, and one past its lifetime is respawned in its own slot at once when
        /// RespawnDeadParticles (pre-aged by the overshoot; InitialTimeRange not read: 0), else it dies. Before, dead
        /// particles were removed and re-spawned from a rate accumulator: the one-particle spell sign (SpellGesture
        /// GestureSprite, 0.1 s life) was missing for a frame every 0.1 s — it blinked. Killed emitters spawn and
        /// respawn nothing (Emitter.Kill).
        /// </summary>
        void Step(Sys s, float dt)
        {
            foreach (var em in s.Emitters)
            {
                var d = em.Def;
                // Spawn.
                if (!s.Killed)
                {
                    float rate = em.SpawnedTotal < em.P.Length
                        ? (d.AutomaticInitialSpawning ? em.P.Length / Mathf.Max(0.001f, (d.LifetimeRange.Min + d.LifetimeRange.Max) * 0.5f) : d.InitialParticlesPerSecond)
                        : d.ParticlesPerSecond;
                    if (s.LumosSurface != null && ReferenceEquals(em, s.Emitters[0])) rate = s.LumosSurface.AreaSparklesRate;
                    if (rate > 0f)
                    {
                        em.SpawnAcc += rate * dt;
                        int n = Mathf.Min(Mathf.FloorToInt(em.SpawnAcc), em.P.Length);
                        em.SpawnAcc -= Mathf.FloorToInt(em.SpawnAcc);
                        for (int k = 0; k < n; k++)
                        {
                            var p = NewParticle(s, em);
                            p.Fresh = true;
                            if (em.Count < em.P.Length) em.P[em.Count++] = p;
                            else em.P[em.Next % em.P.Length] = p;
                            em.Next = (em.Next + 1) % em.P.Length;
                            em.SpawnedTotal = Mathf.Min(em.SpawnedTotal + 1, em.P.Length);
                        }
                    }
                }
                // Age and move; respawn or kill the expired.
                for (int i = 0; i < em.Count; i++)
                {
                    ref var p = ref em.P[i];
                    if (p.Fresh) { p.Fresh = false; continue; }
                    p.Age += dt;
                    if (p.Age > p.Life)
                    {
                        if (d.RespawnDeadParticles && !s.Killed)
                        {
                            float over = p.Age - p.Life;
                            p = NewParticle(s, em);
                            p.Age = p.Life > 0f ? over % p.Life : 0f;
                            continue;
                        }
                        em.P[i] = em.P[--em.Count]; i--; continue;
                    }
                    p.Vel += new Vector3(d.AccelerationX, d.AccelerationY, d.AccelerationZ) * dt;
                    if (p.VelLoss != 0f) p.Vel -= p.Vel * Mathf.Min(1f, p.VelLoss * dt);
                    p.Pos += p.Vel * dt;
                    p.Spin += p.SpinRate * dt;
                }
            }
        }

        Particle NewParticle(Sys s, EmState em)
        {
            var d = em.Def;
            var p = new Particle();
            Vector3 off = new Vector3(d.StartLocationOffsetX, d.StartLocationOffsetY, d.StartLocationOffsetZ);
            // FB1126 T22: UE2 shapes 0 box, 1 sphere, 2 polar, 3 KW line, 4 all (SpawnParticle adds each that applies).
            if (d.StartLocationShape == 3 || d.StartLocationShape == 4)
            {
                if (s.LineSpell != null && !s.LineSpell.bDeleteMe)
                {
                    float lo = 0f, hi = 1f;
                    float fill = s.TimeToFill > 0f ? FClampUe(s.LineSpell.fTimeSoFar / s.TimeToFill, 0f, 1f) : 1f;
                    if (s.AddOverTime) hi = fill;
                    if (s.DeleteOverTime) lo = fill;
                    float alpha = lo == hi ? lo : lo + (float)_rng.NextDouble() * (hi - lo);
                    var lp = LineForFX(s, alpha);
                    off += new Vector3(lp.X, lp.Y, lp.Z);
                }
            }
            if (s.SurfaceFilter != null && s.SurfaceTriangles is { Length: >= 3 } triangles && ReferenceEquals(em, s.Emitters[0]))
            {
                // PTMS_Linear for Lumos: sample a triangle on the wall in its rendered scale and transform.
                int i = 3 * _rng.Next(triangles.Length / 3);
                float u = (float)_rng.NextDouble();
                float v = (float)_rng.NextDouble();
                if (u + v > 1f) { u = 1f - u; v = 1f - v; }
                var vertices = s.SurfaceVertices;
                var point = vertices[triangles[i]] * (1f - u - v) + vertices[triangles[i + 1]] * u + vertices[triangles[i + 2]] * v;
                var world = UnrealSpace.ToUnreal(s.SurfaceFilter.transform.TransformPoint(point));
                off += Quaternion.Inverse(s.Rot) * (new Vector3(world.X, world.Y, world.Z) - s.Loc);
            }
            else if (d.StartLocationShape == 3) { }
            else if (d.StartLocationShape == 1)
            {
                var dir = UnityEngine.Random.onUnitSphere;
                var sr = d.SphereRadiusRange;
                if (s.GestureRadius > 0f && s.Emitters.Count > 1 && ReferenceEquals(em, s.Emitters[1]))
                    sr = new Ue2Range { Min = Mathf.Max(s.GestureRadius, sr.Min), Max = Mathf.Max(s.GestureRadius * 1.1f, sr.Max) };
                off += dir * R(sr);
            }
            else if (d.StartLocationShape == 2)
            {
                // UE2 uses two rotator angles and a radius. The Patronum charge emitters use a full polar turn.
                const float radiansPerUnit = 2f * Mathf.PI / 65536f;
                Vector3 polar = R(d.StartLocationPolarRange);
                float azimuth = polar.x * radiansPerUnit;
                float inclination = polar.y * radiansPerUnit;
                float horizontal = polar.z * Mathf.Sin(inclination);
                off += new Vector3(horizontal * Mathf.Cos(azimuth), horizontal * Mathf.Sin(azimuth), polar.z * Mathf.Cos(inclination));
            }
            else off += R(d.StartLocationRange);
            var vel = R(d.StartVelocityRange);
            bool relative = d.CoordinateSystem == 1;
            p.Pos = relative ? off : s.Loc + s.Rot * off;
            p.Vel = relative ? vel : s.Rot * vel;
            p.Life = Mathf.Max(0.01f, R(d.LifetimeRange));
            var sz = R(d.StartSizeRange);
            p.Size = sz.x;
            var vl = R(d.VelocityLossRange);
            p.VelLoss = vl.x;
            if (d.SpinParticles)
            {
                float dirSign = _rng.NextDouble() < d.SpinCCWorCWX ? 1f : -1f;
                p.Spin = R(d.StartSpinRange.X) * Mathf.PI * 2f;
                p.SpinRate = R(d.SpinsPerSecondRange.X) * Mathf.PI * 2f * dirSign;
            }
            p.ColorMul = R(d.ColorMultiplierRange);
            int subs = Mathf.Max(1, d.TextureUSubdivisions) * Mathf.Max(1, d.TextureVSubdivisions);
            p.Sub = subs > 1 && d.UseRandomSubdivision ? _rng.Next(d.SubdivisionStart, Math.Max(d.SubdivisionStart + 1, d.SubdivisionEnd > 0 ? d.SubdivisionEnd : subs)) : -1;
            return p;
        }

        // ------------------------------------------------------------------------------------------ drawing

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

        readonly Dictionary<(string, byte), Batch> _batches = new Dictionary<(string, byte), Batch>();
        static Shader _shader;

        static Color ColorAt(Ue2SpriteEmitterDef d, float t)
        {
            var cs = d.ColorScale;
            if (!d.UseColorScale || cs.Count == 0) return Color.white;
            if (d.ColorScaleRepeats > 0f) t = Mathf.Repeat(t * (d.ColorScaleRepeats + 1f), 1f);
            if (t <= cs[0].Time) return new Color(cs[0].R, cs[0].G, cs[0].B, cs[0].A);
            for (int i = 1; i < cs.Count; i++)
                if (t <= cs[i].Time)
                {
                    var a = cs[i - 1]; var b = cs[i];
                    float f = b.Time > a.Time ? (t - a.Time) / (b.Time - a.Time) : 1f;
                    return new Color(Mathf.Lerp(a.R, b.R, f), Mathf.Lerp(a.G, b.G, f), Mathf.Lerp(a.B, b.B, f), Mathf.Lerp(a.A, b.A, f));
                }
            var l = cs[cs.Count - 1];
            return new Color(l.R, l.G, l.B, l.A);
        }

        static float SizeAt(Ue2SpriteEmitterDef d, float t)
        {
            var ss = d.SizeScale;
            if (!d.UseSizeScale || ss.Count == 0) return 1f;
            if (d.SizeScaleRepeats > 0f) t = Mathf.Repeat(t * (d.SizeScaleRepeats + 1f), 1f);
            if (t <= ss[0].Time) return ss[0].Size;
            for (int i = 1; i < ss.Count; i++)
                if (t <= ss[i].Time)
                {
                    float f = ss[i].Time > ss[i - 1].Time ? (t - ss[i - 1].Time) / (ss[i].Time - ss[i - 1].Time) : 1f;
                    return Mathf.Lerp(ss[i - 1].Size, ss[i].Size, f);
                }
            return ss[ss.Count - 1].Size;
        }

        void Draw()
        {
            foreach (var b in _batches.Values) b.Clear();
            var content = Session.Level != null ? Session.Level.Source : null;
            int live = 0;
            DrawnByClass.Clear();
            foreach (var s in _systems.Values)
            {
                if (s.Hidden) continue;
                int emIndex = -1;
                foreach (var em in s.Emitters)
                {
                    emIndex++;
                    var d = em.Def;
                    string tex = s.TextureOverride ?? d.Texture;
                    if (em.Count == 0 || tex == null) continue;
                    var key = (tex, d.DrawStyle);
                    if (!_batches.TryGetValue(key, out var b)) _batches[key] = b = NewBatch(content, tex, d.DrawStyle);
                    if (b.Material == null) continue;
                    int us = Mathf.Max(1, d.TextureUSubdivisions), vs = Mathf.Max(1, d.TextureVSubdivisions), subs = us * vs;
                    bool additive = d.DrawStyle == 3 || d.DrawStyle == 6 || d.DrawStyle == 5;
                    for (int i = 0; i < em.Count; i++)
                    {
                        ref var p = ref em.P[i];
                        float t = p.Age / p.Life;
                        var c = ColorAt(d, t);
                        c.r *= p.ColorMul.x; c.g *= p.ColorMul.y; c.b *= p.ColorMul.z;
                        float a = d.Opacity * s.Opacity;
                        if (d.FadeOut && p.Age > d.FadeOutStartTime && p.Life > d.FadeOutStartTime) a *= 1f - (p.Age - d.FadeOutStartTime) / (p.Life - d.FadeOutStartTime);
                        if (d.FadeIn && d.FadeInEndTime > 0f && p.Age < d.FadeInEndTime) a *= p.Age / d.FadeInEndTime;
                        a = Mathf.Clamp01(a);
                        if (a <= 0.001f) continue;
                        if (additive) { c.r *= a; c.g *= a; c.b *= a; c.a = a; } else c.a *= a;
                        // Position (relative particles move with the actor).
                        var up = d.CoordinateSystem == 1 ? s.Loc + s.Rot * p.Pos : p.Pos;
                        var w = UnrealSpace.ToUnity(up.x, up.y, up.z);
                        float half = p.Size * SizeAt(d, t) * UnrealSpace.UnitScale;
                        if (half <= 0f) continue;
                        int sub = subs > 1 ? (p.Sub >= 0 ? p.Sub : Mathf.Clamp(d.SubdivisionStart + (int)(t * ((d.SubdivisionEnd > 0 ? d.SubdivisionEnd : subs) - d.SubdivisionStart)), 0, subs - 1)) : 0;
                        float u0 = (sub % us) / (float)us, v0 = (sub / us) / (float)vs, du = 1f / us, dv = 1f / vs;
                        float cs = Mathf.Cos(p.Spin), sn = Mathf.Sin(p.Spin);
                        int bi = b.Pos.Count;
                        for (int k = 0; k < 4; k++)
                        {
                            float x = (k == 0 || k == 3) ? -half : half, y = (k < 2) ? half : -half;
                            b.Pos.Add(w);
                            b.Corner.Add(new Vector2(x * cs - y * sn, x * sn + y * cs));
                            b.Uv.Add(new Vector2(u0 + ((k == 0 || k == 3) ? 0f : du), 1f - (v0 + ((k < 2) ? 0f : dv))));
                            b.Col.Add(c);
                        }
                        b.Idx.Add(bi); b.Idx.Add(bi + 1); b.Idx.Add(bi + 2);
                        b.Idx.Add(bi); b.Idx.Add(bi + 2); b.Idx.Add(bi + 3);
                        live++;
                        DrawnByClass.TryGetValue(s.Class, out var dn);
                        DrawnByClass[s.Class] = dn + 1;
                        string ek = s.Class + "#" + emIndex;
                        DrawnByClass.TryGetValue(ek, out var dne);
                        DrawnByClass[ek] = dne + 1;
                    }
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

        static Batch NewBatch(GameContentSource content, string tex, byte style)
        {
            var b = new Batch { Mesh = new Mesh { name = $"ue2 particles {tex}", indexFormat = IndexFormat.UInt32 } };
            b.Mesh.MarkDynamic();
            if (content == null || tex == null) return b;
            TextureAsset t = null;
            try { t = content.Textures.Get(tex); }
            catch (Exception ex) { Debug.LogWarning($"[Emitters] {tex}: {ex.Message}"); }
            if (t?.Texture == null) { Debug.LogWarning($"[Emitters] texture {tex} not found"); return b; }
            if (_shader == null) _shader = Shader.Find("HPRemake/UE1Particle") ?? Resources.Load<Shader>("HPRemake/UE1Particle");
            if (_shader == null) return b;
            b.Material = new Material(_shader) { name = $"ue2 particles {tex} style {style}" };
            b.Material.SetTexture("_MainTex", t.Texture);
            b.Tex = t.Texture;
            BlendMode src, dst;
            switch (style)
            {
                case 1: case 4: src = BlendMode.SrcAlpha; dst = BlendMode.OneMinusSrcAlpha; break;   // AlphaBlend, AlphaModulate
                case 2: src = BlendMode.DstColor; dst = BlendMode.SrcColor; break;                     // Modulated
                case 5: src = BlendMode.Zero; dst = BlendMode.OneMinusSrcColor; break;                 // Darken
                case 6: src = BlendMode.One; dst = BlendMode.One; break;                               // Brighten
                case 0: src = BlendMode.SrcAlpha; dst = BlendMode.OneMinusSrcAlpha; b.Material.SetFloat("_AlphaClip", 1f); break; // Regular (masked)
                default: src = BlendMode.One; dst = BlendMode.OneMinusSrcColor; break;                 // Translucent
            }
            b.Material.SetFloat("_SrcBlend", (float)src);
            b.Material.SetFloat("_DstBlend", (float)dst);
            b.Material.SetFloat("_ZWrite", 0f);
            b.Material.renderQueue = (int)RenderQueue.Transparent;
            return b;
        }

        /// <summary>H3.9 (tests, logs): every live system — class, name, particles drawn, killed/hidden, opacity, location (UU).</summary>
        public List<string> Describe()
        {
            var r = new List<string>();
            foreach (var kv in _systems)
            {
                var s = kv.Value;
                int n = 0;
                foreach (var em in s.Emitters) n += em.Count;
                r.Add($"{s.Class} {s.Name} #{kv.Key}: particles {n}, killed {s.Killed}, hidden {s.Hidden}, opacity {s.Opacity:0.00}, at ({s.Loc.x:0},{s.Loc.y:0},{s.Loc.z:0})");
            }
            return r;
        }

        /// <summary>H3.10 (tests): where an emitter actor's system is drawn (Unity space), null when it has none.</summary>
        public Vector3? DrawnLocation(int actorId)
            => _systems.TryGetValue(actorId, out var s) ? UnrealSpace.ToUnity(s.Loc.x, s.Loc.y, s.Loc.z) : (Vector3?)null;

        public void Clear()
        {
            _systems.Clear();
            foreach (var b in _batches.Values) { if (b.Mesh != null) Destroy(b.Mesh); if (b.Material != null) Destroy(b.Material); }
            _batches.Clear();
            _defsByPlaced.Clear();
        }

        void OnDestroy() => Clear();
    }
}
