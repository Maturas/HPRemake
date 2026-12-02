using System.Globalization;
using HP.Fx.Particles;
using Unreal.Formats.Script;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Fx.Tests;

/// <summary>
/// The spell lesson's particle systems against the original (docs/specs/hp1-magic.md §6): the reference launcher's
/// per-tick ParticleFX trace of the lesson_pass recording (work/ref/hp1/traces/m3/_fx/lesson_pass_fx.csv, every
/// ParticleFX actor's script-visible state after each tick, rendered with D3D) is replayed into HP.Fx one tick at a
/// time — the actor's Location, Rotation, DrawScale, ParticlesPerSec, Period, ParentBlend, Lifetime as the trace has
/// them — and HP.Fx's ParticlesEmitted and EmissionResidue must follow the original's, tick for tick.
/// </summary>
public class ParticleLessonTraceTests
{
    readonly ITestOutputHelper _out;
    public ParticleLessonTraceTests(ITestOutputHelper o) { _out = o; }

    static string TracePath => TestData.Work(Path.Combine("ref", "hp1", "traces", "m3", "_fx", "lesson_pass_fx.csv"));

    sealed class Row
    {
        public int Frame;
        public Vec3 Location, LastEmit;
        public Rot3 Rotation;
        public float DrawScale, Age, EmitDelay, Residue, Pps, PeriodBase, PeriodRand, ParentBlend, Lifetime, Size;
        public int Emitted;
    }

    /// <summary>The trace writes some FloatParams members as their raw bits (e.g. 1077936128 = 3.0); decode those.</summary>
    static float F(string s)
    {
        if (!s.Contains('.') && !s.Contains('e') && !s.Contains('E') && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) && Math.Abs((long)i) > 1000000)
            return BitConverter.Int32BitsToSingle(i);
        return float.Parse(s, CultureInfo.InvariantCulture);
    }

    static List<Row> Load(string actor)
    {
        var rows = new List<Row>();
        string[] head = null;
        foreach (var line in File.ReadLines(TracePath))
        {
            var p = line.Split(',');
            if (head == null) { head = p; continue; }
            if (p[3] != actor) continue;
            int C(string name) => Array.IndexOf(head, name);
            string V(string name) => p[C(name)].Trim('"');
            rows.Add(new Row
            {
                Frame = int.Parse(p[0], CultureInfo.InvariantCulture),
                Location = new Vec3(F(V("Location.X")), F(V("Location.Y")), F(V("Location.Z"))),
                LastEmit = new Vec3(F(V("LastEmitLocation.X")), F(V("LastEmitLocation.Y")), F(V("LastEmitLocation.Z"))),
                Rotation = new Rot3(int.Parse(V("Rotation.Pitch")), int.Parse(V("Rotation.Yaw")), int.Parse(V("Rotation.Roll"))),
                DrawScale = F(V("DrawScale")), Age = F(V("Age")), EmitDelay = F(V("EmitDelay")), Residue = F(V("EmissionResidue")),
                Emitted = int.Parse(V("ParticlesEmitted")), Pps = F(V("ParticlesPerSec.Base")),
                PeriodBase = F(V("Period.Base")), PeriodRand = F(V("Period.Rand")), ParentBlend = F(V("ParentBlend")),
                Lifetime = F(V("Lifetime.Base")), Size = F(V("SizeWidth.Base")),
            });
        }
        return rows;
    }

    static Vec3[] FlipPattern()
    {
        var reg = ClassRegistry.Load(TestData.RequireHP1());
        return Gesture.LoadAll(reg).Single(g => g.Path == "HPBase.FlipPattern").Points.Select(p => new Vec3(p.X, p.Y, p.Z)).ToArray();
    }

    /// <summary>Superclass defaults the replay's ParentBlend reads (HPParticle defaults: DrawBadPoint PPS 3, GoodDrawPoint PPS 2).</summary>
    static ParticleSystemDesc ParentOf(string cls) => cls switch
    {
        "TemplateSparkle01" => new ParticleSystemDesc { ParticlesPerSec = new FloatParam(3f), Distribution = 1, Lifetime = new FloatParam(60f) },
        "BadDrawPoint" => new ParticleSystemDesc { ParticlesPerSec = new FloatParam(2f), Distribution = 1, Lifetime = new FloatParam(10f) },
        _ => null,
    };

    /// <summary>
    /// Replays one actor's rows; returns (ticks compared, emitted-count mismatches, max residue difference).
    /// <paramref name="seed"/>: start from the first row's native state (the system existed before the trace window).
    /// </summary>
    (int n, int bad, float maxRes) Replay(string actor, string cls, Vec3[] pattern, bool seed)
    {
        var rows = Load(actor);
        Assert.NotEmpty(rows);
        var sys = new ParticleSystem(17);
        var d = new ParticleSystemDesc
        {
            Distribution = 1, SourceWidth = new FloatParam(0f), SourceHeight = new FloatParam(0f), Speed = new FloatParam(0f),
            AngularSpreadWidth = new FloatParam(0f), AngularSpreadHeight = new FloatParam(0f), Pattern = pattern, Parent = ParentOf(cls),
        };
        void Fill(Row r)
        {
            d.Location = r.Location; d.Rotation = r.Rotation; d.DrawScale = r.DrawScale;
            d.ParticlesPerSec = new FloatParam(r.Pps); d.Period = new FloatParam(r.PeriodBase, r.PeriodRand);
            d.ParentBlend = r.ParentBlend; d.Lifetime = new FloatParam(r.Lifetime);
            d.SizeWidth = d.SizeLength = new FloatParam(r.Size);
            // The actor's LastEmitLocation before the native update: SpellLearnTrigger.Draw.Tick writes Location there while
            // the trail is off (ParticlesPerSec.Base 0); otherwise only the native code writes it.
            if (r.Pps == 0f) d.LastEmitLocation = r.Location;
        }
        int start = 0;
        if (seed)
        {
            var r0 = rows[0];
            Fill(r0);
            sys.Update(d, 0f); // first-call initialisation
            sys.ElapsedTime = sys.Age = r0.Age;
            sys.EmitDelay = r0.EmitDelay; sys.EmissionResidue = r0.Residue; sys.ParticlesEmitted = r0.Emitted;
            sys.LastEmitLocation = r0.LastEmit; sys.LastUpdateLocation = r0.Location;
            start = 1;
        }
        int bad = 0; float maxRes = 0f;
        for (int i = start; i < rows.Count; i++)
        {
            var r = rows[i];
            if (i > 0 && r.Frame != rows[i - 1].Frame + 1) break; // the actor's rows end (destroyed)
            Fill(r);
            sys.Tick(d, 1f / 60f);
            if (sys.ParticlesEmitted != r.Emitted)
            {
                if (bad++ < 5) _out.WriteLine($"{actor} f{r.Frame}: emitted {sys.ParticlesEmitted} original {r.Emitted} (residue {sys.EmissionResidue:R} / {r.Residue:R})");
            }
            else maxRes = Math.Max(maxRes, Math.Abs(sys.EmissionResidue - r.Residue));
        }
        _out.WriteLine($"{actor}: {rows.Count - start} ticks, emitted {sys.ParticlesEmitted} (original {rows[^1].Emitted}), {bad} mismatches, max residue diff {maxRes:G3}");
        return (rows.Count - start, bad, maxRes);
    }

    [SkippableFact]
    public void TemplateSweepEmitsAsTheOriginal()
    {
        Skip.IfNot(File.Exists(TracePath), "lesson_pass_fx.csv not recorded");
        var (n, bad, maxRes) = Replay("SilverSparkle0", "SilverSparkle01", FlipPattern(), seed: true);
        Assert.True(n > 600);
        Assert.Equal(0, bad);
        Assert.True(maxRes < 1e-3f, $"residue diff {maxRes}");
        Assert.Equal(96, Load("SilverSparkle0")[^1].Emitted); // the original's template: 96 particles, none dies (Lifetime 99999999)
    }

    [SkippableTheory]
    [InlineData("TemplateSparkle0", "TemplateSparkle01")]  // the trail while drawing
    [InlineData("TemplateSparkle1", "TemplateSparkle01")]  // the Judge replay's trail (ParentBlend 0)
    [InlineData("BadDrawPoint0", "BadDrawPoint")]          // the Judge replay's "bad" system (ParentBlend 1 on good points)
    public void TrailEmitsAsTheOriginal(string actor, string cls)
    {
        Skip.IfNot(File.Exists(TracePath), "lesson_pass_fx.csv not recorded");
        var (n, bad, maxRes) = Replay(actor, cls, null, seed: false);
        Assert.True(n > 60);
        Assert.Equal(0, bad);
        Assert.True(maxRes < 1e-3f, $"residue diff {maxRes}");
    }
}
