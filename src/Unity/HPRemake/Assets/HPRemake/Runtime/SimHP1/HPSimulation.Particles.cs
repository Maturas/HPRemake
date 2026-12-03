using System.Collections.Generic;
using HP.Fx.Particles;
using HP.Game.HP1.Engine;

namespace HPRemake.Simulation
{
    /// <summary>One live ParticleFX actor as presentation needs it (hp1-magic.md §6).</summary>
    public sealed class ParticleSource
    {
        public int ActorId;
        /// <summary>ParticleFX.Describe(): the native parameters for HP.Fx's ParticleSystem (refreshed every frame).</summary>
        public ParticleSystemDesc Desc;
        /// <summary>ParticleFX.Textures[5] (object paths, null = none).</summary>
        public readonly string[] Textures = new string[5];
        /// <summary>Actor.Style (ERenderStyle: 1 normal, 2 masked, 3 translucent, 4 modulated).</summary>
        public byte Style;
        public bool Hidden;
        /// <summary>
        /// DIST_OwnerMesh systems (HProps.BroomHoop's Ring particles): the owner's mesh object path, location (UU),
        /// rotation and DrawScale, for the presentation's emission on the mesh (HP.Fx does not port that branch). Null
        /// mesh otherwise.
        /// </summary>
        public string OwnerMesh;
        public float OwnerX, OwnerY, OwnerZ, OwnerDrawScale;
        public int OwnerPitch, OwnerYaw, OwnerRoll;
        /// <summary>
        /// K18: the DIST_OwnerMesh owner's ScaleGlow and bHidden (BroomHoop: DT_None, its particles are the hoop; the
        /// hoop's script pulses ScaleGlow 0.2..5.2 while HoopNextToHit, fades it 1 → 0 in 0.7 s while HoopDisappearing,
        /// then hides itself in HoopInvisible). Glow 1 / not hidden when the system has no owner mesh.
        /// </summary>
        public float OwnerScaleGlow = 1f;
        public bool OwnerHidden;
    }

    public sealed partial class HPSimulation
    {
        readonly Dictionary<int, ParticleSource> _particleSources = new Dictionary<int, ParticleSource>();
        readonly HashSet<int> _particleSeen = new HashSet<int>();

        /// <summary>One line per live ParticleFX actor (tour evidence: class, name, location, the descriptor's key parameters).</summary>
        public List<string> DescribeParticleSystems()
        {
            var res = new List<string>();
            foreach (var a in World.Actors)
            {
                if (!(a is ParticleFX fx) || fx.bDeleteMe) continue;
                var d = fx.Describe(null);
                string I(System.Globalization.CultureInfo c, float v) => v.ToString("0.##", c);
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                res.Add($"{fx.ActorId} {fx.ClassName} {(fx.ObjectName.IsNone ? "" : fx.ObjectName.Text)} loc ({I(ci, fx.Location.X)} {I(ci, fx.Location.Y)} {I(ci, fx.Location.Z)}) " +
                        $"hidden {fx.bHidden} style {fx.Style} scale {I(ci, d.DrawScale)} pps {I(ci, d.ParticlesPerSec.Base)} life {I(ci, d.Lifetime.Base)} " +
                        $"size {I(ci, d.SizeWidth.Base)}x{I(ci, d.SizeLength.Base)} end {I(ci, d.SizeEndScale.Base)} speed {I(ci, d.Speed.Base)} alpha {I(ci, d.AlphaStart.Base)}->{I(ci, d.AlphaEnd.Base)} " +
                        $"dist {d.Distribution} pattern {(d.Pattern?.Length ?? 0)} emit {d.bEmit} max {d.ParticlesMax} prim {d.RenderPrimitive} tex {(fx.Textures != null && fx.Textures.Length > 0 ? fx.Textures[0].Path : "")}");
            }
            return res;
        }

        /// <summary>
        /// Every live ParticleFX actor (HP.Game.HP1 Engine.ParticleFX) with its descriptor. The ParticleSource objects
        /// are reused per actor id (no per-frame garbage); destroyed actors drop out (their particles finish in
        /// presentation).
        /// </summary>
        public void ReadParticleSystems(List<ParticleSource> into)
        {
            _particleSeen.Clear();
            var actors = World.Actors;   // PERF round 3: index loop (IL2CPP's List enumerator: a GC write barrier per element)
            for (int ai = 0; ai < actors.Count; ai++)
            {
                if (!(actors[ai] is ParticleFX fx) || fx.bDeleteMe) continue;
                if (!_particleSources.TryGetValue(fx.ActorId, out var src)) _particleSources[fx.ActorId] = src = new ParticleSource { ActorId = fx.ActorId };
                src.Desc = fx.Describe(src.Desc);
                for (int i = 0; i < src.Textures.Length; i++) src.Textures[i] = fx.Textures != null && i < fx.Textures.Length ? fx.Textures[i].Path : null;
                src.Style = (byte)fx.Style;
                src.Hidden = fx.bHidden;
                var owner = src.Desc.Distribution == 2 ? fx.Owner : null;
                src.OwnerMesh = owner != null && !owner.bDeleteMe && !owner.Mesh.IsNone ? owner.Mesh.Path : null;
                if (src.OwnerMesh != null)
                {
                    src.OwnerX = owner.Location.X; src.OwnerY = owner.Location.Y; src.OwnerZ = owner.Location.Z;
                    src.OwnerPitch = owner.Rotation.Pitch; src.OwnerYaw = owner.Rotation.Yaw; src.OwnerRoll = owner.Rotation.Roll;
                    src.OwnerDrawScale = owner.DrawScale;
                    src.OwnerScaleGlow = owner.ScaleGlow;
                    src.OwnerHidden = owner.bHidden;
                }
                else { src.OwnerScaleGlow = 1f; src.OwnerHidden = false; }
                _particleSeen.Add(fx.ActorId);
                into.Add(src);
            }
            if (_particleSources.Count > _particleSeen.Count)
            {
                var gone = new List<int>();
                foreach (var id in _particleSources.Keys) if (!_particleSeen.Contains(id)) gone.Add(id);
                foreach (var id in gone) _particleSources.Remove(id);
            }
        }
    }
}

namespace HPRemake.Simulation
{
    /// <summary>A blob shadow to draw (Engine.Actor.Shadow, an ActorShadow decal of its owner).</summary>
    public struct ShadowSource
    {
        public int OwnerId;
        /// <summary>Owner location (UU) and the floor hit below it (location, normal); Hit false = nothing within MaxShadowDist.</summary>
        public float X, Y, Z;
        public bool Hit;
        public float HitX, HitY, HitZ, NX, NY, NZ;
        public string Texture;
        public float Opacity;
        public byte Style;
    }

    public sealed partial class HPSimulation
    {
        /// <summary>
        /// Every actor with a blob shadow (Actor.Shadow, HarryShadow / baseChar shadows) and the floor below it, as
        /// ActorShadow.Update does before AttachDecal: skipped when the owner is gone or STY_Translucent; trace straight
        /// down (no light: ShadowDir (0,0,−1)) up to MaxShadowDist against the level (ULevel::SingleLineCheck, World flags).
        /// Read-only query (a line check does not change the world).
        /// </summary>
        public void ReadShadows(List<ShadowSource> into)
        {
            foreach (var a in World.Actors)
            {
                if (a == null || a.bDeleteMe || a.Shadow == null || a.Shadow.bDeleteMe) continue;
                if (a.Style == HP.Sim.Engine.ERenderStyle.STY_Translucent || a.bHidden) continue;
                var sh = a.Shadow;
                float max = Get(sh, "MaxShadowDist") is float m && m > 0 ? m : 8192f;
                var start = new HP.Sim.Vector(a.Location.X, a.Location.Y, a.Location.Z);
                var end = new HP.Sim.Vector(start.X, start.Y, start.Z - max);
                var s = new ShadowSource
                {
                    OwnerId = a.ActorId, X = start.X, Y = start.Y, Z = start.Z,
                    Texture = sh.Texture.Path, Opacity = a.Opacity, Style = (byte)sh.Style,
                };
                if (!World.SingleLineCheck(out var hit, a, end, start, HP.Sim.Collision.TraceFlags.World, HP.Sim.Vector.Zero))
                {
                    s.Hit = true;
                    s.HitX = hit.Location.X; s.HitY = hit.Location.Y; s.HitZ = hit.Location.Z;
                    s.NX = hit.Normal.X; s.NY = hit.Normal.Y; s.NZ = hit.Normal.Z;
                }
                into.Add(s);
            }
        }
    }
}
