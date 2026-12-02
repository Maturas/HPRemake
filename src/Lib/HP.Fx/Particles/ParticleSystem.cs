using System;
using System.Collections.Generic;

namespace HP.Fx.Particles
{
    /// <summary>Engine.ParticleFX.FloatParams.</summary>
    public struct FloatParam
    {
        public float Base, Rand;
        public FloatParam(float b, float r = 0f) { Base = b; Rand = r; }
    }

    /// <summary>A Color (R, G, B, A bytes).</summary>
    public struct Rgba
    {
        public byte R, G, B, A;
        public Rgba(byte r, byte g, byte b, byte a = 0) { R = r; G = g; B = b; A = a; }
    }

    /// <summary>Engine.ParticleFX.ColorParams.</summary>
    public struct ColorParam { public Rgba Base, Rand; }

    /// <summary>
    /// Everything the native particle code reads from an Engine.ParticleFX actor (its UnrealScript properties plus the
    /// actor fields it uses). The presentation fills one per system per frame from the simulation's ParticleFX actor;
    /// the simulation never reads it. Field names follow ParticleFX.uc.
    /// </summary>
    public sealed class ParticleSystemDesc
    {
        // Actor
        public Vec3 Location;
        public Rot3 Rotation;
        public float DrawScale = 1f;
        public Vec3 OwnerVelocity;
        public bool HasOwner;
        /// <summary>Zone gravity at the system (Region.Zone.ZoneGravity; HP1 default -512).</summary>
        public Vec3 ZoneGravity = new Vec3(0f, 0f, -512f);
        // ParticleFX (PS_Emission / PS_Movement / PS_Appearance)
        public FloatParam ParticlesPerSec = new FloatParam(15f), SourceWidth = new FloatParam(10f), SourceHeight = new FloatParam(10f), SourceDepth;
        public FloatParam Period, Decay, AngularSpreadWidth = new FloatParam(5f), AngularSpreadHeight = new FloatParam(5f);
        public bool bSteadyState, bPrime;
        public FloatParam Speed = new FloatParam(50f), Lifetime = new FloatParam(1f);
        public ColorParam ColorStart = new ColorParam { Base = new Rgba(255, 128, 64) }, ColorEnd = new ColorParam { Base = new Rgba(255, 0, 0) };
        public FloatParam AlphaStart = new FloatParam(1f), AlphaEnd, SizeWidth = new FloatParam(8f), SizeLength = new FloatParam(8f), SizeEndScale = new FloatParam(1f), SpinRate, DripTime;
        public bool bUpdate = true, bVelocityRelative, bSystemRelative;
        public float ParentBlend;
        public float AlphaDelay, ColorDelay, SizeDelay, AlphaGrowPeriod, SizeGrowPeriod, Chaos, ChaosDelay, Elasticity;
        public Vec3 Attraction;
        public float Damping;
        /// <summary>EDistributionType: 0 DIST_Random, 1 DIST_Uniform, 2 DIST_OwnerMesh.</summary>
        public byte Distribution;
        /// <summary>The Pattern gesture's points (null = no pattern).</summary>
        public Vec3[] Pattern;
        public float WindModifier;
        public bool bWindPerParticle;
        public float GravityModifier;
        public Vec3 Gravity;
        public int ParticlesAlive, ParticlesMax;
        /// <summary>EParticlePrimitive: 0 Line, 1 Billboard, 2 Liquid, 3 Shard, 4 TriTube.</summary>
        public byte RenderPrimitive = 1;
        public bool bEmit = true;
        /// <summary>
        /// The actor's script-visible LastEmitLocation. The native code owns this field (the presentation's
        /// <see cref="ParticleSystem.LastEmitLocation"/>); a change of the actor's value is a script write (e.g.
        /// SpellLearnTrigger.Draw.Tick sets it to Location while the trail waits), which the system adopts.
        /// </summary>
        public Vec3 LastEmitLocation;
        /// <summary>
        /// The parameters ParentBlend blends towards: the default object of the system's superclass (AParticleFX::
        /// GetSysParams !0xc3fa0 reads Class→SuperField→defaults, e.g. TemplateSparkle01 → DrawBadPoint, BadDrawPoint →
        /// GoodDrawPoint); null = no blending.
        /// </summary>
        public ParticleSystemDesc Parent;

        public ParticleSystemDesc Clone() => (ParticleSystemDesc)MemberwiseClone();
    }

    /// <summary>One particle (UParticle, 33 floats in Engine.dll; same order).</summary>
    public struct Particle
    {
        public Vec3 OldPosition, Position, Velocity;
        public float Age, Lifetime;
        public float Alpha, AlphaTarget, AlphaDelta;
        /// <summary>Colour 0..1 (R, G, B, A) and its change per second.</summary>
        public float R, G, B, A, DR, DG, DB, DA;
        public float Width, WidthTarget, WidthDelta, Length, LengthTarget, LengthDelta;
        public float DripTimer, ChaosTimer, Rotation, SpinRate;
        /// <summary>Texture index (Textures[Rand]) — presentation choice.</summary>
        public int TextureIndex;
        /// <summary>Render priority tag (AParticleFX.CurrentPriorityTag cycle 0..9).</summary>
        public int PriorityTag;
    }

    /// <summary>World queries for particle collision (Elasticity &gt; 0); null = no collision.</summary>
    public interface IParticleWorld
    {
        /// <summary>UModel::FastLineCheck: true when the BSP does not block the segment.</summary>
        bool FastLineCheck(Vec3 end, Vec3 start);
        /// <summary>ULevel::SingleLineCheck against the level: hit location and normal; false = no hit.</summary>
        bool LineCheckLevel(Vec3 end, Vec3 start, out Vec3 hitLocation, out Vec3 hitNormal);
    }

    /// <summary>
    /// Port of the native ParticleFX simulation (Engine.dll): AParticleFX::Update (!0xc3ac0), UpdateParticles (!0xc1a40),
    /// UParticle::Update (!0xbf910), EmitParticles (!0xc1e50) with GetParams (!0xc4fd0) and RecomputeDeltas (!0xc5f50).
    /// Presentation only: deterministic per system (own <see cref="FxRandom"/>), never part of the simulation snapshot
    /// (docs/specs/hp1-magic.md §6). The particle motion (gravity, damping, attraction, chaos, system-relative motion,
    /// elasticity, the 1/15 s sub-steps) and the appearance (alpha/colour/size/drip/spin over life) follow the decompile.
    /// Emission follows EmitParticles for the rate, residue, ParticlesMax/ParticlesAlive limits, emission-time spread,
    /// source box, angular spread and the Pattern placement (any distribution but DIST_OwnerMesh); **uncertain** parts are marked in place.
    /// </summary>
    public sealed class ParticleSystem
    {
        public readonly List<Particle> Particles = new List<Particle>();
        public readonly FxRandom Random;

        // AParticleFX native state (ParticleFX.uc: EmitDelay ... ParticlesEmitted)
        public float EmitDelay;
        public Vec3 LastUpdateLocation, LastEmitLocation;
        public Rot3 LastUpdateRotation;
        public float EmissionResidue;
        /// <summary>System age (AParticleFX::Tick adds every tick; here the caller's frame time).</summary>
        public float Age;
        public float ElapsedTime;
        public int ParticlesEmitted;
        public int CurrentPriorityTag;
        /// <summary>True once ParticlesMax is reached and the last particle died (the original destroys the actor here).</summary>
        public bool Finished;

        /// <summary>Render priority table cycled per emitted particle (Engine.dll DAT_10478398). **uncertain** values.</summary>
        static readonly int[] PriorityTable = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };

        public ParticleSystem(uint seed = 1) { Random = new FxRandom(seed); }

        /// <summary>The actor's LastEmitLocation as last seen (script-write detection, see ParticleSystemDesc.LastEmitLocation).</summary>
        Vec3 _actorLastEmit;
        bool _seenActor;

        /// <summary>AParticleFX::MaxLifetime: max(0, Lifetime.Rand) + Lifetime.Base.</summary>
        public static float MaxLifetime(ParticleSystemDesc d) => Math.Max(0f, d.Lifetime.Rand) + d.Lifetime.Base;

        /// <summary>
        /// MSVC _ftol as Engine.dll uses it (x87 FISTP with truncation): NaN and values outside the int range give the
        /// "integer indefinite" 0x80000000. C#'s cast is platform dependent there (.NET 9 saturates, Mono does not).
        /// </summary>
        public static int Ftol(float f) => float.IsNaN(f) || f >= 2147483648f || f < -2147483648f ? int.MinValue : (int)f;

        /// <summary>
        /// AParticleFX::Tick's condition for ageing the system (Engine.dll!0xc3960): it has a live particle, or
        /// ParticlesPerSec.Base + max(0, ParticlesPerSec.Rand) &gt; 0. Update then advances by Age − ElapsedTime, so a
        /// system that does not age is not updated at all (no particle step, no emission).
        /// </summary>
        public bool Ages(ParticleSystemDesc d) => Particles.Count > 0 || Math.Max(0f, d.ParticlesPerSec.Rand) + d.ParticlesPerSec.Base > 0f;

        /// <summary>
        /// One simulation tick of <paramref name="dt"/> seconds as the original does it per frame: AParticleFX::Tick
        /// ages the system only while <see cref="Ages"/>, and the render-time Update advances by the age gained (0 = none).
        /// </summary>
        public void Tick(ParticleSystemDesc d, float dt, IParticleWorld world = null) => Update(d, Ages(d) ? dt : 0f, world);

        /// <summary>
        /// AParticleFX::Tick's age rule (simulation side in our split, kept here for tests): a system with ParticlesMax
        /// and a positive rate dies when ParticlesMax/rate + MaxLifetime &lt; Age.
        /// </summary>
        public static bool ShouldDestroy(ParticleSystemDesc d, float age)
            => d.ParticlesMax > 0 && d.ParticlesPerSec.Base > 0f && (float)d.ParticlesMax / d.ParticlesPerSec.Base + MaxLifetime(d) < age;

        /// <summary>
        /// AParticleFX::Update (Engine.dll!0xc3ac0): first call initialises the last locations; update the particles;
        /// emit (bEmit, below ParticlesMax) or follow the system; when ParticlesMax is reached and no particle is left
        /// the system is finished. <paramref name="dt"/> is the age gained since the last update (the original passes
        /// Age − ElapsedTime; 0 = only the first-call initialisation, which repeats until the system has aged — use
        /// <see cref="Tick"/> to apply AParticleFX::Tick's ageing rule). A script write of the actor's LastEmitLocation
        /// (ParticleSystemDesc.LastEmitLocation changed) is adopted first.
        /// </summary>
        public void Update(ParticleSystemDesc d, float dt, IParticleWorld world = null)
        {
            if (!_seenActor || d.LastEmitLocation != _actorLastEmit)
            {
                if (_seenActor) LastEmitLocation = d.LastEmitLocation;
                _actorLastEmit = d.LastEmitLocation;
                _seenActor = true;
            }
            if (ElapsedTime == 0f)
            {
                LastUpdateLocation = d.Location;
                LastEmitLocation = d.Location;
                LastUpdateRotation = d.Rotation;
            }
            Age += dt;
            ElapsedTime += dt;
            if (!(dt > 0f)) return; // (the original's bShellOnly path forces a 0.1 s step instead; not used in HP1)
            UpdateParticles(d, dt, world);
            if (d.ParticlesMax == 0 || ParticlesEmitted < d.ParticlesMax)
            {
                if (d.bEmit) EmitParticles(d, dt, world);
                else LastEmitLocation = d.Location;
            }
            else if (Particles.Count == 0) Finished = true;
            LastUpdateLocation = d.Location;
            LastUpdateRotation = d.Rotation;
        }

        /// <summary>
        /// AParticleFX::UpdateParticles (Engine.dll!0xc1a40): unless the step is longer than the longest life (then all
        /// particles are cleared), remove the particles that die within it, then step the rest in sub-steps of at most
        /// 0.06667 s when attraction or elasticity is on, with damping factor exp(-step·Damping) and gravity
        /// GravityModifier·ZoneGravity + Gravity. Wind (AWind) is not modelled in HP1 levels (zero).
        /// </summary>
        public void UpdateParticles(ParticleSystemDesc d, float dt, IParticleWorld world)
        {
            float maxLife = MaxLifetime(d);
            if (!(maxLife <= 0f || dt <= maxLife))
            {
                Particles.Clear();
                return;
            }
            Particles.RemoveAll(p => 0f < p.Lifetime && p.Lifetime <= dt + p.Age);
            if (Particles.Count == 0) return;
            Vec3 g = new Vec3(d.GravityModifier * d.ZoneGravity.X + d.Gravity.X, d.GravityModifier * d.ZoneGravity.Y + d.Gravity.Y, d.GravityModifier * d.ZoneGravity.Z + d.Gravity.Z);
            Vec3 wind = Vec3.Zero;
            bool substeps = d.Attraction != Vec3.Zero || d.Elasticity > 0.0001f;
            for (float left = dt; left > 0f;)
            {
                float step = (left <= 0.06667f || !substeps) ? left : 0.06667f;
                float damp = d.Damping <= 0f ? 1f : (float)Math.Exp(-(step * d.Damping));
                for (int i = 0; i < Particles.Count; i++)
                {
                    var p = Particles[i];
                    StepParticle(ref p, d, g, damp, wind, step, world);
                    Particles[i] = p;
                }
                left -= step;
            }
        }

        /// <summary>
        /// UParticle::Update (Engine.dll!0xbf910) for one particle and one step. Returns false when the particle dies in
        /// this step (the caller removes those beforehand, as the original does).
        /// </summary>
        public bool StepParticle(ref Particle p, ParticleSystemDesc d, Vec3 g, float damp, Vec3 wind, float dt, IParticleWorld world)
        {
            if (0f < p.Lifetime && p.Lifetime <= dt + p.Age) return false;
            if (0f < p.DripTimer)
            {
                p.DripTimer -= dt;
                if (p.DripTimer <= 0f)
                {
                    dt = -p.DripTimer;
                    p.DripTimer = 0f;
                    p.WidthDelta = 0f;
                    p.LengthDelta = 0f;
                }
            }
            p.OldPosition = p.Position;
            if (p.DripTimer == 0f)
            {
                p.Rotation = dt * p.SpinRate + p.Rotation;
                if (1.0f <= damp)
                {
                    float h = dt * 0.5f;
                    p.Position = new Vec3((h * g.X + p.Velocity.X) * dt + p.Position.X, (h * g.Y + p.Velocity.Y) * dt + p.Position.Y, (h * g.Z + p.Velocity.Z) * dt + p.Position.Z);
                    p.Velocity = new Vec3(dt * g.X + p.Velocity.X, dt * g.Y + p.Velocity.Y, dt * g.Z + p.Velocity.Z);
                }
                else
                {
                    float inv = 1f / d.Damping;
                    Vec3 term = new Vec3(inv * g.X, inv * g.Y, inv * g.Z);
                    term = d.bWindPerParticle ? term + wind * d.WindModifier : term + wind;
                    float f = (damp - 1.0f) / d.Damping;
                    p.Position = new Vec3(term.X * dt + (term.X - p.Velocity.X) * f + p.Position.X,
                                          term.Y * dt + (term.Y - p.Velocity.Y) * f + p.Position.Y,
                                          term.Z * dt + (term.Z - p.Velocity.Z) * f + p.Position.Z);
                    p.Velocity = new Vec3((p.Velocity.X - term.X) * damp + term.X, (p.Velocity.Y - term.Y) * damp + term.Y, (p.Velocity.Z - term.Z) * damp + term.Z);
                }
                if (d.bSystemRelative)
                {
                    // Follow the system: undo its move since the last update, then rotate about it by the rotation change.
                    p.Position = p.Position - (LastUpdateLocation - d.Location);
                    Vec3 local = UMathFx.ToLocal(p.Position - d.Location, LastUpdateRotation);
                    p.Position = UMathFx.ToWorld(local, d.Rotation) + d.Location;
                }
                if (d.Attraction != Vec3.Zero)
                {
                    Vec3 toSys = d.Location - p.Position;
                    p.Velocity = new Vec3(toSys.X * dt * d.Attraction.X + p.Velocity.X, toSys.Y * d.Attraction.Y * dt + p.Velocity.Y, toSys.Z * d.Attraction.Z * dt + p.Velocity.Z);
                }
                if (p.ChaosTimer != 0f) p.ChaosTimer = p.ChaosTimer <= dt ? 0f : p.ChaosTimer - dt;
                if (d.Chaos != 0f && p.ChaosTimer <= 0f)
                {
                    float a = Random.FRand() * 2f - 1f, b = Random.FRand() * 2f - 1f, c = Random.FRand() * 2f - 1f;
                    double sq = (double)a * a + (double)b * b + (double)c * c;
                    if (1e-8 <= sq)
                    {
                        float inv = (float)(1.0 / Math.Sqrt((float)sq));
                        a *= inv; b *= inv; c *= inv;
                    }
                    p.Velocity = p.Velocity + new Vec3(d.Chaos * c, b * d.Chaos, a * d.Chaos);
                    p.ChaosTimer = d.ChaosDelay;
                }
            }
            if (d.bUpdate)
            {
                float growEnd = d.AlphaGrowPeriod * p.Lifetime;
                if (growEnd > p.Age)
                {
                    p.Alpha = (dt * p.AlphaTarget) / growEnd + p.Alpha;
                    if (p.AlphaTarget < p.Alpha) p.Alpha = p.AlphaTarget;
                }
                else if (d.AlphaDelay < p.Age) p.Alpha = dt * p.AlphaDelta + p.Alpha;
                if (p.Alpha < 0.001f) p.Alpha = 0f;
                if ((p.DR * p.DR + p.DG * p.DG + p.DB * p.DB) > 0f && d.ColorDelay < p.Age)
                {
                    p.R = dt * p.DR + p.R; p.G = dt * p.DG + p.G; p.B = dt * p.DB + p.B;
                }
                if (d.RenderPrimitive != 2 || 0f < p.DripTimer)
                {
                    float sizeEnd = d.SizeGrowPeriod * p.Lifetime;
                    if (sizeEnd > p.Age)
                    {
                        float k = dt / sizeEnd;
                        p.Width = Math.Min(k * p.WidthTarget + p.Width, p.WidthTarget);
                        p.Length = Math.Min(k * p.LengthTarget + p.Length, p.LengthTarget);
                    }
                    else if (d.SizeDelay < p.Age)
                    {
                        p.Width = dt * p.WidthDelta + p.Width;
                        p.Length = dt * p.LengthDelta + p.Length;
                    }
                }
            }
            if (0f < d.Elasticity && world != null && !world.FastLineCheck(p.Position, p.OldPosition))
            {
                if (world.LineCheckLevel(p.Position, p.OldPosition, out var hit, out var n))
                {
                    float vn = n.Dot(p.Velocity);
                    p.Velocity = (p.Velocity - n * (2f * vn)) * d.Elasticity;
                    p.Position = hit;
                }
                else
                {
                    p.Velocity = Vec3.Zero;
                    p.Position = p.OldPosition;
                }
            }
            p.Age = dt + p.Age;
            return true;
        }

        /// <summary>
        /// AParticleFX::EmitParticles (Engine.dll!0xc1e50): number = rate·EmitDelay (DIST_Random; rate = PPS.Base +
        /// FRand·PPS.Rand, LOD factor taken as 1) or path length / rate (DIST_Uniform: along the Pattern span swept by
        /// Period, or the distance moved since the last emission without a pattern), plus the residue; capped by
        /// ParticlesMax and by the lifetime window; ParticlesAlive kills the oldest. Each new particle gets GetParams
        /// values, an emission-time offset (uniform: (k+1)/n, random: FRand), its position (base + (1−t)·(last emit −
        /// location) + a random point of the source box, all in the system's rotation) and direction (random within the
        /// angular spread around the system's X axis) and is pre-aged by the time since its emission.
        /// </summary>
        public int EmitParticles(ParticleSystemDesc d, float dt, IParticleWorld world)
        {
            EmitDelay += dt;
            Vec3 dLast = LastEmitLocation - d.Location;
            float rate = Random.FRand() * d.ParticlesPerSec.Rand + d.ParticlesPerSec.Base;
            if (d.ParentBlend != 0f && d.Parent != null)
            {
                float prate = Random.FRand() * d.Parent.ParticlesPerSec.Rand + d.Parent.ParticlesPerSec.Base;
                rate = (prate - rate) * d.ParentBlend + rate;
            }
            var pattern = d.Pattern != null && d.Pattern.Length >= 2 ? d.Pattern : null;
            float count;
            if (d.Distribution == 1)
            {
                float span;
                if (pattern == null) span = dLast.Size;
                else
                {
                    // The segment at the middle of this update's sweep, (Period.Base + Period.Rand/2)·(N−1) (disassembly
                    // 0x103c1fbe..fdf), its length scaled by DrawScale and the swept fraction (N−1)·Period.Rand.
                    int seg = Math.Min(Ftol((d.Period.Rand * 0.5f + d.Period.Base) * (pattern.Length - 1)), pattern.Length - 2);
                    if (seg < 0) seg = 0; // (the original would index before the array)
                    float segLen = (pattern[seg] - pattern[seg + 1]).Size;
                    span = (pattern.Length - 1) * d.DrawScale * segLen * d.Period.Rand;
                }
                // A zero rate gives 0/0 or x/0: NaN or infinity, which poisons EmissionResidue for good (as in the
                // original; AParticleFX::Tick keeps such a system from updating while it has no particle, see Tick).
                count = span / rate;
            }
            else count = rate * EmitDelay; // LOD·3 clamped to [0.1, 1] in the original; full detail here
            count += EmissionResidue;
            float delay = -EmitDelay;
            if (d.ParticlesMax > 0)
            {
                float room = d.ParticlesMax - ParticlesEmitted;
                if (room <= count)
                {
                    EmitDelay = (room / count) * EmitDelay;
                    count = room;
                }
            }
            float maxLife = MaxLifetime(d);
            if (delay < -maxLife)
            {
                float f = maxLife + delay + EmitDelay;
                count = (f / EmitDelay) * count;
                EmitDelay = f;
                delay = -maxLife;
            }
            int n = Ftol(count);
            EmissionResidue = count - n;
            if (n <= 0) return 0;

            if (d.ParticlesAlive > 0 && Particles.Count + n > d.ParticlesAlive)
            {
                if (n > d.ParticlesAlive) n = d.ParticlesAlive;
                int kill = Particles.Count - d.ParticlesAlive + n;
                for (int i = 0; i < kill && Particles.Count > 0; i++) Particles.RemoveAt(0);
            }
            Vec3 g = new Vec3(d.GravityModifier * d.ZoneGravity.X + d.Gravity.X, d.GravityModifier * d.ZoneGravity.Y + d.Gravity.Y, d.GravityModifier * d.ZoneGravity.Z + d.Gravity.Z);
            bool substeps = d.Attraction != Vec3.Zero || d.Elasticity > 0.0001f;
            for (int k = 0; k < n; k++)
            {
                var prm = GetParams(d);
                float t = d.Distribution == 1 ? (count <= 0f ? 0f : (k + 1) / count) : Random.FRand();
                var p = new Particle { Lifetime = prm.Lifetime };
                float preAge = -delay - t * EmitDelay;
                if (!(preAge < prm.Lifetime)) continue;

                Vec3 basePos, dir;
                // The Pattern places the particle for every distribution except DIST_OwnerMesh: the native code tests
                // Distribution == 2 with an owner mesh first (0x103c24f9..2519) and otherwise any non-null Pattern
                // (0x103c271e), with t = (k+1)/count for DIST_Uniform and t = appFrand() for DIST_Random (0x103c242c..246c),
                // so a DIST_Random system (e.g. HPParticle.SpellShape_Aloh with Period (0, 1) from HPBase.Target.DrawSpellFX)
                // scatters its particles over the whole Pattern. DIST_OwnerMesh is not ported (the mesh branch would
                // apply when the owner has a mesh); it stays at the system's location here.
                if (pattern != null && d.Distribution != 2)
                {
                    // Sweep parameter (Period.Base + t·Period.Rand)·(N−1) (disassembly 0x103c272c..2747).
                    float u = (d.Period.Base + t * d.Period.Rand) * (pattern.Length - 1);
                    int i = Math.Min(Math.Max(Ftol(u), 0), pattern.Length - 2);
                    float f = u - i;
                    float px = (1f - f) * pattern[i].X + f * pattern[i + 1].X;
                    float py = (1f - f) * pattern[i].Y + f * pattern[i + 1].Y;
                    basePos = d.Location + UMathFx.ToWorld(new Vec3(0f, d.DrawScale * (px - 0.5f), (0.5f - py) * d.DrawScale), d.Rotation);
                }
                else basePos = d.Location;
                {
                    float yawR = prm.AngularSpreadWidth * 0.01745329f;
                    float yaw = Random.FRand(-yawR, yawR);
                    float pitR = prm.AngularSpreadHeight * 0.01745329f;
                    float pit = Random.FRand(-pitR, pitR);
                    int pu = (int)Math.Round(pit * 65536.0f * 0.15915494f);
                    int yu = (int)Math.Round(yaw * 65536.0f * 0.15915494f);
                    var local = new Vec3(UMathFx.Cos(yu) * UMathFx.Cos(pu), UMathFx.Sin(yu) * UMathFx.Cos(pu), UMathFx.Sin(pu));
                    dir = UMathFx.ToWorld(local, d.Rotation);
                }
                float sh = Random.FRand(prm.SourceHeight * -0.5f, prm.SourceHeight * 0.5f);
                float sw = Random.FRand(prm.SourceWidth * -0.5f, prm.SourceWidth * 0.5f);
                float sd = Random.FRand(prm.SourceDepth * -0.5f, prm.SourceDepth * 0.5f);
                Vec3 src = UMathFx.ToWorld(new Vec3(sd, sw, sh), d.Rotation);
                p.Position = basePos + dLast * (1f - t) + src;
                p.OldPosition = p.Position;
                p.Velocity = dir * prm.Speed;
                if (d.bVelocityRelative && d.HasOwner) p.Velocity = p.Velocity + d.OwnerVelocity;

                p.Width = p.WidthTarget = prm.Width;
                p.Length = p.LengthTarget = prm.Length;
                if (0f < d.SizeGrowPeriod) { p.Width = 0f; p.Length = 0f; }
                p.DripTimer = prm.DripTime;
                if (prm.DripTime == 0f)
                {
                    if (prm.Lifetime <= d.SizeDelay) { p.WidthDelta = 0f; p.LengthDelta = 0f; }
                    else
                    {
                        p.WidthDelta = (prm.SizeEndScale * prm.Width - prm.Width) / (prm.Lifetime - d.SizeDelay);
                        p.LengthDelta = (prm.SizeEndScale * prm.Length - prm.Length) / (prm.Lifetime - d.SizeDelay);
                    }
                }
                else
                {
                    p.WidthDelta = p.Width / prm.DripTime; p.Width = 0f;
                    p.LengthDelta = p.Length / prm.DripTime; p.Length = 0f;
                }
                p.R = prm.ColorStart.R * 0.003921569f; p.G = prm.ColorStart.G * 0.003921569f; p.B = prm.ColorStart.B * 0.003921569f; p.A = 0f;
                if (prm.Lifetime <= d.ColorDelay) { p.DR = p.DG = p.DB = 0f; }
                else
                {
                    float span = prm.Lifetime - d.ColorDelay;
                    p.DR = (prm.ColorEnd.R - prm.ColorStart.R) * 0.003921569f / span;
                    p.DG = (prm.ColorEnd.G - prm.ColorStart.G) * 0.003921569f / span;
                    p.DB = (prm.ColorEnd.B - prm.ColorStart.B) * 0.003921569f / span;
                }
                p.AlphaTarget = prm.AlphaStart;
                p.Alpha = 0f < d.AlphaGrowPeriod ? 0f : prm.AlphaStart;
                p.AlphaDelta = prm.Lifetime <= d.AlphaDelay ? 0f : (prm.AlphaEnd - prm.AlphaStart) / (prm.Lifetime - d.AlphaDelay);
                p.SpinRate = prm.SpinRate;
                if (d.RenderPrimitive == 3) p.Rotation = Random.FRand() * 6.2831855f;

                for (float left = preAge; left > 0f;)
                {
                    float step = (left <= 0.06667f || !substeps) ? left : 0.06667f;
                    float damp = d.Damping <= 0f ? 1f : (float)Math.Exp(-(step * d.Damping));
                    StepParticle(ref p, d, g, damp, Vec3.Zero, step, world);
                    left -= step;
                }
                if (++CurrentPriorityTag > 9) CurrentPriorityTag = 0;
                p.PriorityTag = PriorityTable[CurrentPriorityTag];
                Particles.Add(p);
            }
            EmitDelay = 0f;
            LastEmitLocation = d.Location;
            ParticlesEmitted += n;
            return n;
        }

        /// <summary>The per-particle random parameters (GetParams output).</summary>
        public struct Params
        {
            public float SourceWidth, SourceHeight, SourceDepth, AngularSpreadWidth, AngularSpreadHeight, Speed, Lifetime;
            public Rgba ColorStart, ColorEnd;
            public float AlphaStart, AlphaEnd, Width, Length, SizeEndScale, SpinRate, DripTime;
        }

        /// <summary>
        /// AParticleFX::GetParams (Engine.dll!0xc4fd0): Base + FRand·Rand for each parameter whose Rand is non-zero (no
        /// draw otherwise), in the original's order: angular spreads, source width/depth/height, speed, lifetime, alpha
        /// start/end, spin, drip; the colours add round(Rand·FRand) per channel (clamped 255); width and length share one
        /// draw (always drawn); then the end scale. The parameters come from <see cref="SysParams"/>.
        /// </summary>
        public Params GetParams(ParticleSystemDesc d)
        {
            var s = SysParams(d);
            float P(FloatParam f) => f.Rand == 0f ? f.Base : Random.FRand() * f.Rand + f.Base;
            var r = new Params();
            r.AngularSpreadWidth = P(s.AngularSpreadWidth);
            r.AngularSpreadHeight = P(s.AngularSpreadHeight);
            r.SourceWidth = P(s.SourceWidth);
            r.SourceDepth = P(s.SourceDepth);
            r.SourceHeight = P(s.SourceHeight);
            r.Speed = P(s.Speed);
            r.Lifetime = P(s.Lifetime);
            r.AlphaStart = P(s.AlphaStart);
            r.AlphaEnd = P(s.AlphaEnd);
            r.SpinRate = P(s.SpinRate);
            r.DripTime = P(s.DripTime);
            r.ColorStart = C(s.ColorStart);
            r.ColorEnd = C(s.ColorEnd);
            float wl = Random.FRand();
            r.Width = wl * s.SizeWidth.Rand + s.SizeWidth.Base;
            r.Length = wl * s.SizeLength.Rand + s.SizeLength.Base;
            r.SizeEndScale = P(s.SizeEndScale);
            return r;
        }

        Rgba C(ColorParam c)
        {
            if (c.Rand.R == 0 && c.Rand.G == 0 && c.Rand.B == 0 && c.Rand.A == 0) return c.Base;
            float f = Random.FRand();
            byte Ch(byte b, byte rnd)
            {
                int add = (int)Math.Round(rnd * f, MidpointRounding.ToEven);
                if (add < 0) add = 0; else if (add > 254) add = 255;
                int v = b + add;
                return (byte)(v > 254 ? 255 : v);
            }
            return new Rgba(Ch(c.Base.R, c.Rand.R), Ch(c.Base.G, c.Rand.G), Ch(c.Base.B, c.Rand.B), Ch(c.Base.A, c.Rand.A));
        }

        /// <summary>
        /// AParticleFX::GetSysParams (Engine.dll!0xc3fa0): ParentBlend ≤ 0 → the system's own parameters; ≥ 1 → the
        /// parent's (the superclass default object) as they are; in between a copy whose source box, angular spreads,
        /// speed, lifetime, alpha, sizes, end scale, spin and drip are (1−k)·own + k·parent, and whose colours are
        /// clamp(round(parent·k) + round(own·(1−k))) per channel. Emission rate, period and delays are not blended here
        /// (EmitParticles blends the rate itself).
        /// </summary>
        public static ParticleSystemDesc SysParams(ParticleSystemDesc d)
        {
            if (!(d.ParentBlend > 0f) || d.Parent == null) return d;
            if (!(d.ParentBlend < 1f)) return d.Parent;
            return Blend(d, d.Parent, d.ParentBlend);
        }

        static ParticleSystemDesc Blend(ParticleSystemDesc a, ParticleSystemDesc b, float k)
        {
            var r = a.Clone();
            float inv = 1f - k;
            FloatParam F(FloatParam x, FloatParam y) => new FloatParam(inv * x.Base + y.Base * k, inv * x.Rand + y.Rand * k);
            int Ch(float v) { int i = (int)Math.Round(v, MidpointRounding.ToEven); return i < 0 ? 0 : i > 254 ? 255 : i; }
            byte B(byte x, byte y) { int s = Ch(x * inv) + Ch(y * k); return (byte)(s > 254 ? 255 : s); }
            Rgba Cc(Rgba x, Rgba y) => new Rgba(B(x.R, y.R), B(x.G, y.G), B(x.B, y.B), B(x.A, y.A));
            r.SourceWidth = F(a.SourceWidth, b.SourceWidth); r.SourceHeight = F(a.SourceHeight, b.SourceHeight); r.SourceDepth = F(a.SourceDepth, b.SourceDepth);
            r.AngularSpreadWidth = F(a.AngularSpreadWidth, b.AngularSpreadWidth); r.AngularSpreadHeight = F(a.AngularSpreadHeight, b.AngularSpreadHeight);
            r.Speed = F(a.Speed, b.Speed); r.Lifetime = F(a.Lifetime, b.Lifetime);
            r.AlphaStart = F(a.AlphaStart, b.AlphaStart); r.AlphaEnd = F(a.AlphaEnd, b.AlphaEnd);
            r.SizeWidth = F(a.SizeWidth, b.SizeWidth); r.SizeLength = F(a.SizeLength, b.SizeLength); r.SizeEndScale = F(a.SizeEndScale, b.SizeEndScale);
            r.SpinRate = F(a.SpinRate, b.SpinRate); r.DripTime = F(a.DripTime, b.DripTime);
            r.ColorStart = new ColorParam { Base = Cc(a.ColorStart.Base, b.ColorStart.Base), Rand = Cc(a.ColorStart.Rand, b.ColorStart.Rand) };
            r.ColorEnd = new ColorParam { Base = Cc(a.ColorEnd.Base, b.ColorEnd.Base), Rand = Cc(a.ColorEnd.Rand, b.ColorEnd.Rand) };
            return r;
        }
    }
}
