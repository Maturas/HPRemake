using HP.Fx.Particles;

namespace HP.Fx.Tests;

/// <summary>ParticleFX simulation port (docs/specs/hp1-magic.md §6): motion, appearance, emission limits.</summary>
public class ParticleTests
{
    static ParticleSystemDesc Desc() => new ParticleSystemDesc
    {
        Location = new Vec3(0f, 0f, 0f),
        ParticlesPerSec = new FloatParam(10f),
        Lifetime = new FloatParam(2f),
        Speed = new FloatParam(0f),
        SourceWidth = new FloatParam(0f), SourceHeight = new FloatParam(0f),
        AngularSpreadWidth = new FloatParam(0f), AngularSpreadHeight = new FloatParam(0f),
    };

    [Fact]
    public void UndampedGravityUsesTheMidpointRule()
    {
        var sys = new ParticleSystem();
        var d = Desc();
        var p = new Particle { Lifetime = 10f };
        sys.StepParticle(ref p, d, new Vec3(0f, 0f, -512f), 1f, Vec3.Zero, 0.1f, null);
        Assert.Equal(-0.05f * 512f * 0.1f, p.Position.Z, 4);   // (dt/2·g + v)·dt
        Assert.Equal(-51.2f, p.Velocity.Z, 4);
        Assert.Equal(0.1f, p.Age, 6);
    }

    [Fact]
    public void DampedMotionApproachesTerminalVelocity()
    {
        var sys = new ParticleSystem();
        var d = Desc(); d.Damping = 2f;
        var p = new Particle { Lifetime = 100f };
        for (int i = 0; i < 600; i++) sys.StepParticle(ref p, d, new Vec3(0f, 0f, -512f), (float)Math.Exp(-(1f / 60f) * 2f), Vec3.Zero, 1f / 60f, null);
        Assert.Equal(-256f, p.Velocity.Z, 1);                    // g / Damping
    }

    [Fact]
    public void EmissionCountsTheDelayAndTheResidueTwiceBelowOnePerFrame()
    {
        // EmitParticles adds the frame time to EmitDelay and the residue to the count, but resets EmitDelay only when
        // something was emitted: below one particle per frame both accumulate (Engine.dll!0xc1e50). 10/s at 1/10 s
        // frames emits 10 per second; at 1/60 s frames one particle every third frame = 20 per second.
        var slow = new ParticleSystem(7);
        var d = Desc();
        for (int i = 0; i < 10; i++) slow.Update(d, 0.1f);
        Assert.Equal(10, slow.ParticlesEmitted);
        var fast = new ParticleSystem(7);
        for (int i = 0; i < 60; i++) fast.Update(d, 1f / 60f);
        Assert.Equal(20, fast.ParticlesEmitted);
    }

    [Fact]
    public void ParticlesMaxStopsEmissionAndTheSystemFinishes()
    {
        var sys = new ParticleSystem(3);
        var d = Desc(); d.ParticlesMax = 5; d.Lifetime = new FloatParam(0.5f);
        int t = 0;
        while (!sys.Finished && t++ < 600) sys.Update(d, 1f / 60f);
        Assert.Equal(5, sys.ParticlesEmitted);
        Assert.True(sys.Finished);
        Assert.Empty(sys.Particles);
        Assert.True(ParticleSystem.ShouldDestroy(d, 5f / 10f + 0.5f + 0.01f));
        Assert.False(ParticleSystem.ShouldDestroy(d, 0.9f));
    }

    [Fact]
    public void ParticlesAliveKillsTheOldest()
    {
        var sys = new ParticleSystem(5);
        var d = Desc(); d.ParticlesPerSec = new FloatParam(100f); d.ParticlesAlive = 8;
        for (int i = 0; i < 30; i++) sys.Update(d, 1f / 60f);
        Assert.True(sys.Particles.Count <= 8);
    }

    [Fact]
    public void UniformPatternPlacesParticlesOnTheGestureLine()
    {
        var sys = new ParticleSystem(11);
        var d = Desc();
        d.Distribution = 1;
        d.Pattern = new[] { new Vec3(0f, 0.5f, 0f), new Vec3(1f, 0.5f, 0f) };   // horizontal line through the centre
        d.Period = new FloatParam(0f, 1f);
        d.DrawScale = 100f;
        d.ParticlesPerSec = new FloatParam(10f);                                  // spacing: 100 units / 10 → 10 particles
        sys.Update(d, 1f / 60f);
        Assert.Equal(10, sys.ParticlesEmitted);
        foreach (var p in sys.Particles)
        {
            Assert.Equal(0f, p.Position.X, 3);        // the pattern plane is the system's Y/Z plane
            Assert.InRange(p.Position.Y, -50.01f, 50.01f);
            Assert.Equal(0f, p.Position.Z, 3);
        }
    }

    // F5 (docs/specs/m4-1-presentation.md §7.2): Engine.dll AParticleFX::EmitParticles places a particle on the Pattern
    // for every distribution but DIST_OwnerMesh (0x103c271e), t = appFrand() for DIST_Random (0x103c2460), so the
    // SpellShape_* systems (DIST_Random, Period (0, 1) from HPBase.Target.DrawSpellFX) draw the whole gesture.
    static ParticleSystemDesc SpellShapeLike(byte distribution)
    {
        var d = Desc();
        d.Distribution = distribution;
        d.Pattern = new[] { new Vec3(0f, 0f, 0f), new Vec3(0.5f, 1f, 0f), new Vec3(1f, 0f, 0f) };   // a "V" (y down)
        d.Period = new FloatParam(0f, 1f);
        d.DrawScale = 63f;
        d.ParticlesPerSec = new FloatParam(250f);
        d.ParticlesMax = 50;
        return d;
    }

    static float DistanceToV(Vec3 p)
    {
        // The V in the system's Y/Z plane: (−31.5, 31.5) → (0, −31.5) → (31.5, 31.5).
        static float Seg(float py, float pz, float ay, float az, float by, float bz)
        {
            float dy = by - ay, dz = bz - az;
            float t = Math.Clamp(((py - ay) * dy + (pz - az) * dz) / (dy * dy + dz * dz), 0f, 1f);
            float ey = ay + t * dy - py, ez = az + t * dz - pz;
            return MathF.Sqrt(ey * ey + ez * ez);
        }
        return MathF.Min(Seg(p.Y, p.Z, -31.5f, 31.5f, 0f, -31.5f), Seg(p.Y, p.Z, 0f, -31.5f, 31.5f, 31.5f));
    }

    [Fact]
    public void RandomPatternScattersParticlesOverTheWholeGesture()
    {
        var sys = new ParticleSystem(17);
        var d = SpellShapeLike(0);
        for (int i = 0; i < 30; i++) sys.Update(d, 1f / 60f);
        Assert.Equal(50, sys.ParticlesEmitted);
        float minY = float.MaxValue, maxY = float.MinValue, minZ = float.MaxValue;
        foreach (var p in sys.Particles)
        {
            Assert.Equal(0f, p.Position.X, 3);
            Assert.True(DistanceToV(p.Position) < 0.01f, $"off the pattern: {p.Position.Y}, {p.Position.Z}");
            minY = Math.Min(minY, p.Position.Y); maxY = Math.Max(maxY, p.Position.Y); minZ = Math.Min(minZ, p.Position.Z);
        }
        Assert.True(minY < -20f && maxY > 20f && minZ < -20f, $"spread y {minY}..{maxY}, z min {minZ}");   // both arms and the tip
    }

    [Fact]
    public void RandomPatternHonoursThePeriodWindow()
    {
        // Period (0, 0.5): t·0.5·(N−1) covers the first arm only.
        var sys = new ParticleSystem(19);
        var d = SpellShapeLike(0);
        d.Period = new FloatParam(0f, 0.5f);
        for (int i = 0; i < 30; i++) sys.Update(d, 1f / 60f);
        foreach (var p in sys.Particles) Assert.InRange(p.Position.Y, -31.51f, 0.01f);
    }

    [Fact]
    public void OwnerMeshDistributionIsNotPlacedOnThePattern()
    {
        var sys = new ParticleSystem(23);
        var d = SpellShapeLike(2);
        for (int i = 0; i < 10; i++) sys.Update(d, 1f / 60f);
        Assert.NotEmpty(sys.Particles);
        foreach (var p in sys.Particles) { Assert.Equal(0f, p.Position.Y, 3); Assert.Equal(0f, p.Position.Z, 3); }
    }

    [Fact]
    public void AlphaFadesFromStartToEndOverTheLifetime()
    {
        var sys = new ParticleSystem(13);
        var d = Desc(); d.ParticlesPerSec = new FloatParam(100f); d.AlphaStart = new FloatParam(1f); d.AlphaEnd = new FloatParam(0f); d.ParticlesMax = 1; d.Lifetime = new FloatParam(1f);
        sys.Update(d, 1f / 60f);
        var p0 = sys.Particles[0];
        for (int i = 0; i < 30; i++) sys.Update(d, 1f / 60f);
        var p1 = sys.Particles[0];
        Assert.True(p1.Alpha < p0.Alpha);
        Assert.InRange(p1.Alpha, 1f - p1.Age, 1f - p1.Age + 1f / 60f + 1e-4f);   // the first step only ages (Age > AlphaDelay test)
    }

    [Fact]
    public void AnIdleSystemWithoutParticlesDoesNotUpdate()
    {
        // SpellLearnTrigger's trail (TemplateSparkle01, DIST_Uniform, no pattern) waits with ParticlesPerSec.Base 0. Its
        // update would compute 0/0 and keep a NaN residue for good; AParticleFX::Tick does not age such a system, so the
        // original never updates it (Engine.dll!0xc3960 / 0xc3ac0). Update itself keeps the original's arithmetic.
        var d = Desc(); d.Distribution = 1; d.ParticlesPerSec = new FloatParam(0f); d.Lifetime = new FloatParam(60f);
        var raw = new ParticleSystem(3);
        raw.Update(d, 1f / 60f);
        raw.Update(d, 1f / 60f);
        Assert.True(float.IsNaN(raw.EmissionResidue));
        var sys = new ParticleSystem(3);
        for (int i = 0; i < 10; i++) sys.Tick(d, 1f / 60f);
        Assert.Equal(0f, sys.ElapsedTime);
        d.ParticlesPerSec = new FloatParam(2f);
        for (int i = 1; i <= 30; i++) { d.Location = new Vec3(i * 1.5f, 0f, 0f); sys.Tick(d, 1f / 60f); }
        Assert.False(float.IsNaN(sys.EmissionResidue));
        Assert.InRange(sys.ParticlesEmitted, 22, 45);   // one per 2 UU of 45 UU moved (the residue counts twice below one per tick)
        foreach (var p in sys.Particles) Assert.InRange(p.Position.X, 0f, 45.001f);
    }

    [Fact]
    public void FtolGivesIntegerIndefiniteOutOfRange()
    {
        Assert.Equal(int.MinValue, ParticleSystem.Ftol(float.NaN));
        Assert.Equal(int.MinValue, ParticleSystem.Ftol(float.PositiveInfinity));
        Assert.Equal(int.MinValue, ParticleSystem.Ftol(3e9f));
        Assert.Equal(-2, ParticleSystem.Ftol(-2.7f));
        Assert.Equal(2, ParticleSystem.Ftol(2.7f));
    }

    [Fact]
    public void ScriptWrittenLastEmitLocationIsAdopted()
    {
        // A moving trail emits along the path from LastEmitLocation; the script's write (Draw.Tick while the button is up)
        // moves that start point, so nothing is emitted between the spawn point and where drawing begins.
        var d = Desc(); d.Distribution = 1; d.ParticlesPerSec = new FloatParam(2f); d.Lifetime = new FloatParam(60f);
        var sys = new ParticleSystem(9);
        sys.Tick(d, 1f / 60f);                                     // spawned at the origin
        d.Location = new Vec3(100f, 0f, 0f);
        d.LastEmitLocation = d.Location;                           // script: LastEmitLocation = Location
        sys.Tick(d, 1f / 60f);
        Assert.Equal(0, sys.ParticlesEmitted);
        Assert.Equal(d.Location, sys.LastEmitLocation);
    }

    [Fact]
    public void ParentBlendFollowsGetSysParams()
    {
        var own = Desc(); own.ColorStart = new ColorParam { Base = new Rgba(255, 0, 0) }; own.SizeWidth = new FloatParam(5f);
        var parent = Desc(); parent.ColorStart = new ColorParam { Base = new Rgba(0, 0, 0) }; parent.SizeWidth = new FloatParam(8f);
        own.Parent = parent;
        own.ParentBlend = 0f; Assert.Same(own, ParticleSystem.SysParams(own));
        own.ParentBlend = -1f; Assert.Same(own, ParticleSystem.SysParams(own));
        own.ParentBlend = 1f; Assert.Same(parent, ParticleSystem.SysParams(own));
        own.ParentBlend = 0.5f;
        var b = ParticleSystem.SysParams(own);
        Assert.Equal(6.5f, b.SizeWidth.Base);
        Assert.Equal(128, b.ColorStart.Base.R);                    // round(255·0.5) + round(0·0.5), banker's rounding of 127.5
    }
}
