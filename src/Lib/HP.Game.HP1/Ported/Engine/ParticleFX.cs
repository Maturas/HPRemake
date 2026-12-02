using HP.Sim;
using HP.Sim.Engine;
using HP.Fx.Particles;

namespace HP.Game.HP1.Engine
{
    /// <summary>
    /// Engine.ParticleFX, simulation side (docs/specs/hp1-magic.md §6). The particles themselves are presentation
    /// (HP.Fx ParticleSystem, driven from <see cref="Describe"/> every frame); the simulation keeps the actor, its
    /// script-visible properties, and the native tick's age/expiry rule, so particle actors live exactly as long as in
    /// the original wherever that does not depend on rendering.
    /// </summary>
    public partial class ParticleFX
    {
        /// <summary>
        /// K10: a spawned ParticleFX starts at Age 0. The class's saved default Age is not carried into a spawned system:
        /// in the reference trace (work/ref/hp1/traces/m3/_fx/lesson_pass_fx.csv) TemplateSparkle0/1 and BadDrawPoint0
        /// (HPParticle.TemplateSparkle01 / BadDrawPoint default Age 368.46) show Age = one tick (0.0167) on their first
        /// frame, and no script writes Age (the native reset; its address is not located: **uncertain** where). Without
        /// it, Reward01 / Flip_hit / SpellShape_* (default Age 1451.5 / 1591.3) met the ParticlesMax expiry rule on their
        /// first tick and died before ever being drawn (the lesson's win effect, SpellLearnTrigger.DrawWinFX, never showed).
        /// </summary>
        public override void NativeSpawned() { Age = 0f; }

        /// <summary>
        /// AParticleFX::Tick (Engine.dll!0xc3960): while the system can emit (here: ParticlesPerSec > 0, as with no live
        /// particle list) Age grows, and a system with ParticlesMax dies once ParticlesMax/ParticlesPerSec.Base +
        /// MaxLifetime &lt; Age; then AActor::Tick.
        /// </summary>
        public override bool TickActor(float DeltaSeconds, ELevelTick TickType)
        {
            float rnd = ParticlesPerSec.Rand < 0f ? 0f : ParticlesPerSec.Rand;
            if (rnd + ParticlesPerSec.Base > 0f)
            {
                if (simEmitTime < 0f) { simAgeAtStart = Age; simEmitTime = 0f; }
                else simEmitTime += DeltaSeconds;
                float age = Age;
                Age = DeltaSeconds + age;
                if (ParticlesMax > 0 && 0f < ParticlesPerSec.Base)
                {
                    float life = Lifetime.Rand < 0f ? 0f : Lifetime.Rand;
                    if ((float)ParticlesMax / ParticlesPerSec.Base + life + Lifetime.Base < DeltaSeconds + age)
                    {
                        Destroy();
                        return true;
                    }
                }
            }
            return base.TickActor(DeltaSeconds, TickType);
        }

        /// <summary>Engine.ParticleFX.EnableEmission.</summary>
        public virtual void EnableEmission(bool b) { bEmit = b; }

        /// <summary>
        /// Engine.ParticleFX.Shutdown: stop emitting and die when the particles are gone: with nothing emitted, destroy
        /// at once, else ParticlesMax = ParticlesEmitted (the tick rule above then ends the actor after the particles'
        /// lifetime, or at once when Age is already beyond that). Not the original: the emitted count lives in the
        /// presentation, so the simulation uses <see cref="SimParticlesEmitted"/>; without a positive rate the actor
        /// is destroyed at once (presentation lets the remaining particles finish either way).
        /// </summary>
        public virtual void Shutdown()
        {
            int emitted = SimParticlesEmitted();
            if (emitted <= 0) Destroy();
            else
            {
                ParticlesEmitted = emitted;
                ParticlesMax = emitted;
            }
        }

        // Not the original (simulation-side stand-in for the presentation's emission count): time emitting since the
        // first tick, and Age at that tick. -1 = not ticked with a positive rate yet.
        float simEmitTime = -1f, simAgeAtStart;

        /// <summary>
        /// Not the original: the expected AParticleFX ParticlesEmitted (Engine.dll!0xc1e50 adds each emission's count
        /// after the lifetime window; AParticleFX::Update !0xc3ac0 starts from ElapsedTime 0, so the first update covers
        /// the whole Age, clipped to MaxLifetime): ParticlesPerSec.Base × (min(Age at the first tick, MaxLifetime) +
        /// time emitting since), at most ParticlesMax when that is set. Before, Age × rate was used, and Age includes a
        /// class's saved default (SpellShape_Aloh: 1451.5 s → 363055 after an Alohomora cast).
        /// </summary>
        public int SimParticlesEmitted()
        {
            if (ParticlesPerSec.Base <= 0f || simEmitTime < 0f) return 0;
            float life = (Lifetime.Rand < 0f ? 0f : Lifetime.Rand) + Lifetime.Base;
            float t = System.Math.Min(simAgeAtStart, life) + simEmitTime;
            int n = (int)(t * ParticlesPerSec.Base);
            if (ParticlesMax > 0 && n > ParticlesMax) n = ParticlesMax;
            return n;
        }

        /// <summary>
        /// The native parameters of this system for the presentation's HP.Fx simulation (read-only snapshot of the
        /// actor). <paramref name="zoneGravity"/> is the zone's gravity; the gesture pattern comes from the
        /// <see cref="GestureLibrary"/>; <paramref name="parent"/> (for ParentBlend) defaults to <see cref="ParentDefaults"/> while ParentBlend is non-zero.
        /// </summary>
        public ParticleSystemDesc Describe(ParticleSystemDesc into = null, ParticleSystemDesc parent = null)
        {
            var d = into ?? new ParticleSystemDesc();
            d.Location = new Vec3(Location.X, Location.Y, Location.Z);
            d.Rotation = new Rot3(Rotation.Pitch, Rotation.Yaw, Rotation.Roll);
            d.DrawScale = DrawScale;
            d.HasOwner = Owner != null;
            d.OwnerVelocity = Owner != null ? new Vec3(Owner.Velocity.X, Owner.Velocity.Y, Owner.Velocity.Z) : Vec3.Zero;
            var zg = Region.Zone != null ? Region.Zone.ZoneGravity : new Vector(0f, 0f, -512f);
            d.ZoneGravity = new Vec3(zg.X, zg.Y, zg.Z);
            d.ParticlesPerSec = F(ParticlesPerSec); d.SourceWidth = F(SourceWidth); d.SourceHeight = F(SourceHeight); d.SourceDepth = F(SourceDepth);
            d.Period = F(Period); d.Decay = F(Decay); d.AngularSpreadWidth = F(AngularSpreadWidth); d.AngularSpreadHeight = F(AngularSpreadHeight);
            d.bSteadyState = bSteadyState; d.bPrime = bPrime;
            d.Speed = F(Speed); d.Lifetime = F(Lifetime);
            d.ColorStart = C(ColorStart); d.ColorEnd = C(ColorEnd);
            d.AlphaStart = F(AlphaStart); d.AlphaEnd = F(AlphaEnd); d.SizeWidth = F(SizeWidth); d.SizeLength = F(SizeLength);
            d.SizeEndScale = F(SizeEndScale); d.SpinRate = F(SpinRate); d.DripTime = F(DripTime);
            d.bUpdate = bUpdate; d.bVelocityRelative = bVelocityRelative; d.bSystemRelative = bSystemRelative;
            d.ParentBlend = ParentBlend;
            d.AlphaDelay = AlphaDelay; d.ColorDelay = ColorDelay; d.SizeDelay = SizeDelay;
            d.AlphaGrowPeriod = AlphaGrowPeriod; d.SizeGrowPeriod = SizeGrowPeriod;
            d.Chaos = Chaos; d.ChaosDelay = ChaosDelay; d.Elasticity = Elasticity;
            d.Attraction = new Vec3(Attraction.X, Attraction.Y, Attraction.Z);
            d.Damping = Damping;
            d.Distribution = (byte)Distribution;
            var pts = GestureLibrary.Get(Pattern);
            if (pts.Length == 0) d.Pattern = null;
            else
            {
                if (d.Pattern == null || d.Pattern.Length != pts.Length) d.Pattern = new Vec3[pts.Length];
                for (int i = 0; i < pts.Length; i++) d.Pattern[i] = new Vec3(pts[i].X, pts[i].Y, pts[i].Z);
            }
            d.WindModifier = WindModifier; d.bWindPerParticle = bWindPerParticle;
            d.GravityModifier = GravityModifier;
            d.Gravity = new Vec3(Gravity.X, Gravity.Y, Gravity.Z);
            d.ParticlesAlive = ParticlesAlive; d.ParticlesMax = ParticlesMax;
            d.RenderPrimitive = (byte)RenderPrimitive;
            d.bEmit = bEmit;
            d.LastEmitLocation = new Vec3(LastEmitLocation.X, LastEmitLocation.Y, LastEmitLocation.Z);
            d.Parent = parent ?? (ParentBlend != 0f ? ParentDefaults(GetType()) : null);
            return d;
        }

        static readonly System.Collections.Generic.Dictionary<System.Type, ParticleSystemDesc> _parentDefaults =
            new System.Collections.Generic.Dictionary<System.Type, ParticleSystemDesc>();

        /// <summary>
        /// The parameters ParentBlend blends towards: AParticleFX::GetSysParams (Engine.dll!0xc3fa0) and EmitParticles read
        /// Class→SuperField→default object, i.e. the superclass's defaults (TemplateSparkle01 → DrawBadPoint, BadDrawPoint
        /// → GoodDrawPoint). Null for Engine.ParticleFX itself (its superclass is Actor). Cached per class (defaults do not
        /// change).
        /// </summary>
        public static ParticleSystemDesc ParentDefaults(System.Type cls)
        {
            var sup = cls?.BaseType;
            if (sup == null || !typeof(ParticleFX).IsAssignableFrom(sup)) return null;
            lock (_parentDefaults)
            {
                if (_parentDefaults.TryGetValue(sup, out var d)) return d;
                var def = (ParticleFX)HP.Game.HP1.MagicNatives.ClassDefault(sup);
                d = def.Describe(new ParticleSystemDesc(), null);
                d.Parent = null;
                _parentDefaults[sup] = d;
                return d;
            }
        }

        static FloatParam F(FloatParams p) => new FloatParam(p.Base, p.Rand);
        static Rgba Rgb(Core.Object.Color c) => new Rgba(c.R, c.G, c.B, c.A);
        static ColorParam C(ColorParams p) => new ColorParam { Base = Rgb(p.Base), Rand = Rgb(p.Rand) };
    }
}
