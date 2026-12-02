using HP.Game.HP1.Hog2;
using HP.Game.HP1.HPBase;
using HP.Sim.Engine;
using Xunit.Abstractions;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>
/// Diagnostics for the M4.2 maps (manual, M42_HANG=&lt;map&gt;[:ticks]): steps a map with a watchdog and, when a tick
/// does not return within 10 s, reports the actor being ticked (the one after the last that finished).
/// </summary>
public class M42DiagTests
{
    readonly ITestOutputHelper _o;
    public M42DiagTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void HangFinder()
    {
        var spec = Environment.GetEnvironmentVariable("M42_HANG");
        Skip.If(string.IsNullOrEmpty(spec), "set M42_HANG=<map>[:ticks]");
        var parts = spec.Split(':');
        var w = LoadTut3(out var h, parts[0]);
        int ticks = parts.Length > 1 ? int.Parse(parts[1]) : 3600;
        bool snare = parts.Length > 2 && parts[2] == "snare";
        Actor last = null;
        int tick = 0;
        if (Environment.GetEnvironmentVariable("M42_NOTIMER") != "1") w.TickTimer = (a, t) => last = a;
        var tcs = new TaskCompletionSource<bool>();
        int stackKb = int.TryParse(Environment.GetEnvironmentVariable("M42_STACK"), out var sk) ? sk : 0;
        System.Action body = () =>
        {
            if (parts.Length > 2 && parts[2] == "grows")
            {
                var p = w.AllActors<DevilsSnare>().First();
                for (int i = 0; i < 1200; i++) { tick++; w.SetInput(0, default); w.Tick(1f / 60f); }
                p.TakeSpellEffect((spellIncendio)w.SpawnActor(typeof(spellIncendio), h, Name.None, p.Location + new Vector(0, 0, 200), new Rotator(-16384, 0, 0), h));
                for (int i = 0; i < 600 && !p.IsInState("stateWilted"); i++) { tick++; w.SetInput(0, default); w.Tick(1f / 60f); }
                for (int i = 0; i < 1300; i++) { tick++; w.SetInput(0, default); w.Tick(1f / 60f); }
                return;
            }
            for (tick = 0; tick < ticks; tick++)
            {
                if (snare && tick == 1200)
                {
                    var p = w.AllActors<DevilsSnare>().First();
                    p.TakeSpellEffect((spellIncendio)w.SpawnActor(typeof(spellIncendio), h, Name.None, p.Location + new Vector(0, 0, 200), new Rotator(-16384, 0, 0), h));
                }
                w.SetInput(0, InputFrame.Empty);
                w.Tick(1f / 60f);
            }
        };
        Task task;
        if (stackKb > 0)
        {
            var th = new Thread(() => { try { body(); tcs.SetResult(true); } catch (Exception e) { tcs.SetException(e); } }, stackKb * 1024);
            th.Start();
            task = tcs.Task;
        }
        else task = Task.Run(body);
        if (!task.Wait(TimeSpan.FromSeconds(120)))
        {
            int idx = last != null ? w.Actors.IndexOf(last) : -1;
            var next = idx >= 0 && idx + 1 < w.Actors.Count ? w.Actors[idx + 1] : null;
            _o.WriteLine($"HANG at tick {tick}: last finished {last} ({last?.GetType().Name} {last?.GetStateName()}), next {next} ({next?.GetType().Name} {next?.GetStateName()}), actors {w.Actors.Count}");
            for (int k = idx + 1; k < Math.Min(w.Actors.Count, idx + 4); k++)
                _o.WriteLine($"  {w.Actors[k]} {w.Actors[k]?.GetType().Name} {w.Actors[k]?.GetStateName()}");
            Assert.Fail("hang");
        }
        _o.WriteLine($"no hang in {ticks} ticks");
    }
    /// <summary>
    /// RNG draws of a recording's replay (manual, M42_RNG=&lt;recording&gt;[:toTick], e.g. m4_2/inca_lesson:2600): who draws
    /// (first HP.Game.HP1 / HP.Sim.Engine frame of the stack) per tick range, and for each lesson line pick (SayRandom) the
    /// draw index and which draw offsets d would have picked the original's line (to locate a draw-count difference).
    /// </summary>
    [SkippableFact]
    public void RngDraws()
    {
        var spec = Environment.GetEnvironmentVariable("M42_RNG");
        Skip.If(string.IsNullOrEmpty(spec), "set M42_RNG=<recording>[:toTick]");
        var parts = spec.Split(':');
        {
            // Who draws during the map load (a separate load: the replay's world is loaded inside M41Player).
            var sc = M41Script.Load(parts[0]);
            var lw = HP.Game.HP1.Hp1Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP1(), HP.Sim.Tests.Tut1.Registry(), sc.Map);
            _o.WriteLine($"draws inside LoadLevel: {lw.Random.Draws}");
            var who = new List<string>();
            var fat0 = lw.Actors.OfType<Pawn>().Where(x => x.Fatness == 0).Select(x => x.ObjectName.Text).ToHashSet();
            lw.Random.Observer = () => who.Add(Caller());
            lw.BeginPlay();
            foreach (var g in lw.Actors.OfType<Pawn>().GroupBy(x => x.GetType().Name))
                _o.WriteLine($"PAWN {g.Key}: {g.Count()} (fatness 0 at load: {g.Count(x => fat0.Contains(x.ObjectName.Text))})");
            lw.Random.Observer = null;
            foreach (var g in who.GroupBy(x => x)) _o.WriteLine($"LOAD {g.Key}: {g.Count()}");
        }
        var p = new M41Player(parts[0]);
        int to = parts.Length > 1 ? int.Parse(parts[1]) : p.Script.ExitAfter;
        var rnd = p.World.Random;
        var byCaller = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var firstAt = new Dictionary<string, int>();
        var log = new List<(int Tick, long Draw, string Caller)>();
        _o.WriteLine($"draws during the map load (before tick 1): {rnd.Draws}");
        rnd.Observer = () => log.Add((p.Tick, rnd.Draws, Caller()));
        var anchors = new M41Anchors(p, M41Events.Load(parts[0]));
        var sounds = new List<(int Tick, string Actor, string Sound)>();
        while (p.Tick < to && p.Step())
        {
            anchors.Track();
            foreach (var e in p.World.Events)
                if (e.Kind == SimEventKind.PlaySound) sounds.Add((p.Tick, e.Source?.ObjectName.Text ?? "?", e.Asset ?? "None"));
        }
        rnd.Observer = null;
        // The original's playsound rows (RNG-picked sounds: footsteps, VT attacks, frog ribbits) against the port's.
        var orig = new List<(int Tick, string Actor, string Sound)>();
        foreach (var line in File.ReadLines(M41Script.PathOf(parts[0], "_events.csv")).Skip(1))
        {
            var c = line.Split(',');
            if (c.Length < 7 || c[2] != "playsound") continue;
            int f = int.Parse(c[0]);
            if (f > to) break;
            orig.Add((f, c[3], c[5]));
        }
        int shown = 0;
        foreach (var o in orig)
        {
            bool same = sounds.Any(x => x.Tick == o.Tick && x.Actor.Equals(o.Actor, StringComparison.OrdinalIgnoreCase) && x.Sound.Equals(o.Sound, StringComparison.OrdinalIgnoreCase));
            if (same || shown >= 40) continue;
            shown++;
            var near = sounds.Where(x => x.Actor.Equals(o.Actor, StringComparison.OrdinalIgnoreCase) && Math.Abs(x.Tick - o.Tick) <= 3).Select(x => $"{x.Tick} {x.Sound}");
            _o.WriteLine($"SOUND orig {o.Tick} {o.Actor} {o.Sound} | port {string.Join("; ", near)}" +
                $" | absolute draws before tick: {rnd.Draws - log.Count + log.Count(l => l.Tick < o.Tick)}");
        }
        _o.WriteLine($"sounds: orig {orig.Count}, port {sounds.Count(x => x.Tick <= to)}, unmatched shown {shown}");
        foreach (var g in log.GroupBy(l => l.Caller).OrderBy(g => g.First().Draw))
            _o.WriteLine($"{g.Key}: {g.Count()} draws, ticks {g.First().Tick}..{g.Last().Tick}");
        _o.WriteLine("--- draws per tick (first 400 ticks with draws):");
        foreach (var g in log.GroupBy(l => l.Tick).Take(400))
            _o.WriteLine($"{g.Key}: " + string.Join(", ", g.GroupBy(x => x.Caller).Select(x => x.Key + (x.Count() > 1 ? "x" + x.Count() : ""))));
        _o.WriteLine($"total {rnd.Draws} draws by tick {p.Tick}");
    }

    static string Caller()
    {
        var st = new System.Diagnostics.StackTrace(2, false);
        foreach (var fr in st.GetFrames())
        {
            var m = fr.GetMethod();
            var t = m?.DeclaringType;
            if (t == null || t.Namespace == null) continue;
            if (t.FullName.StartsWith("HP.Sim.SimRandom", StringComparison.Ordinal)) continue;
            if (t.Name == "Actor" && (m.Name == "Rand" || m.Name == "FRand" || m.Name == "RandRange")) continue;
            if (t.Namespace.StartsWith("HP.Game.HP1", StringComparison.Ordinal) || t.Namespace.StartsWith("HP.Sim.Engine", StringComparison.Ordinal))
                return (t.DeclaringType != null ? t.DeclaringType.Name + "." : "") + t.Name + "." + m.Name;
        }
        return "?";
    }

    /// <summary>
    /// Animation of traced actors against the trace (manual, M42_ANIM=&lt;recording&gt;:&lt;actorPrefix&gt;:&lt;from&gt;:&lt;to&gt;):
    /// per frame the original's and the port's AnimSequence / AnimFrame / AnimRate and state.
    /// </summary>
    [SkippableFact]
    public void AnimDiff()
    {
        var spec = Environment.GetEnvironmentVariable("M42_ANIM");
        Skip.If(string.IsNullOrEmpty(spec), "set M42_ANIM=<recording>:<actorPrefix>:<from>:<to>");
        var parts = spec.Split(':');
        string name = parts[0], prefix = parts[1];
        int from = int.Parse(parts[2]), to = int.Parse(parts[3]);
        var orig = new Dictionary<(int, string), string>();
        using (var fs = new FileStream(M41Script.PathOf(name, ".csv"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var rd = new StreamReader(fs))
        {
            var head = TraceFile.SplitCsv(rd.ReadLine());
            int iF = head.IndexOf("frame"), iA = head.IndexOf("actor"), iS = head.IndexOf("AnimSequence"), iFr = head.IndexOf("AnimFrame"), iR = head.IndexOf("AnimRate"), iSt = head.IndexOf("@State");
            string line;
            while ((line = rd.ReadLine()) != null)
            {
                var c = TraceFile.SplitCsv(line);
                int f = int.Parse(c[iF]);
                if (f < from || f > to || !c[iA].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                orig[(f, c[iA].ToLowerInvariant())] = $"{c[iSt]} {c[iS]} {c[iFr]} r{c[iR]}";
            }
        }
        var p = new M41Player(name);
        var anchors = new M41Anchors(p, M41Events.Load(name));
        while (p.Tick < to && p.Step())
        {
            anchors.Track();
            if (p.Tick < from) continue;
            foreach (var a in p.World.Actors)
                if (a != null && !a.bDeleteMe && a.ObjectName.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    orig.TryGetValue((p.Tick, a.ObjectName.Text.ToLowerInvariant()), out var o);
                    _o.WriteLine($"{p.Tick} {a.ObjectName}: orig {o ?? "-"} | port {a.GetStateName()} {a.AnimSequence} {a.AnimFrame} r{a.AnimRate} tw{a.TweenRate}");
                }
        }
    }

    /// <summary>Floor probe (M42_FLOOR=&lt;map&gt;:x:y:z[:radius:height]): BSP traces straight down, zero and cylinder extent.</summary>
    [SkippableFact]
    public void FloorProbe()
    {
        var spec = Environment.GetEnvironmentVariable("M42_FLOOR");
        Skip.If(string.IsNullOrEmpty(spec), "set M42_FLOOR=<map>:x:y:z[:r:h]");
        var p = spec.Split(':');
        var w = LoadTut3(out var h, p[0]);
        float F(int i) => float.Parse(p[i], System.Globalization.CultureInfo.InvariantCulture);
        var s = new Vector(F(1), F(2), F(3));
        foreach (var ext in new[] { Vector.Zero, p.Length > 5 ? new Vector(F(4), F(4), F(5)) : new Vector(40, 40, 80) })
            foreach (var hit in w.MultiLineCheck(s - new Vector(0, 0, 400), s, ext, true, w.Level))
                _o.WriteLine($"ext {ext}: {hit.Actor?.ObjectName} t {hit.Time:0.####} at {hit.Location} n {hit.Normal}");
    }

    /// <summary>Collision box of an actor (M42_BOX=&lt;map&gt;:&lt;actor&gt;).</summary>
    [SkippableFact]
    public void BoxProbe()
    {
        var spec = Environment.GetEnvironmentVariable("M42_BOX");
        Skip.If(string.IsNullOrEmpty(spec), "set M42_BOX=<map>:<actor>");
        var p = spec.Split(':');
        var w = LoadTut3(out var h, p[0]);
        var a = w.FindActor(p[1]);
        a.GetCollisionBoundingBox(out var mn, out var mx);
        _o.WriteLine($"{a.ObjectName} loc {a.Location} rot {a.Rotation} R {a.CollisionRadius} H {a.CollisionHeight} type {a.CollideType} cw {a.bCollideWorld} box {mn} .. {mx} prepivot {a.PrePivot} phys {a.Physics} drawscale {a.DrawScale}");
    }

    /// <summary>FindSpot steps (M42_SPOT=&lt;map&gt;:x:y:z): each AdjustSpot trace's hit actor, time and normal.</summary>
    [SkippableFact]
    public void FindSpotProbe()
    {
        var spec = Environment.GetEnvironmentVariable("M42_SPOT");
        Skip.If(string.IsNullOrEmpty(spec), "set M42_SPOT=<map>:x:y:z");
        var p = spec.Split(':');
        var w = LoadTut3(out var h, p[0]);
        float F(int i) => float.Parse(p[i], System.Globalization.CultureInfo.InvariantCulture);
        var loc = new Vector(F(1), F(2), F(3));
        var e = h.GetCylinderExtent();
        void Adj(Vector dest, float len, string what)
        {
            w.SingleLineCheck(out var hit, null, dest, loc, HP.Sim.Collision.TraceFlags.Movers | HP.Sim.Collision.TraceFlags.Level, Vector.Zero);
            if (hit.Time < 1f) loc = loc + hit.Normal * ((1.05f - hit.Time) * len);
            _o.WriteLine($"{what}: {hit.Actor?.ObjectName} t {hit.Time:0.######} n ({hit.Normal.X:0.######},{hit.Normal.Y:0.######},{hit.Normal.Z:0.######}) -> {loc.X:0.####},{loc.Y:0.####},{loc.Z:0.####}");
        }
        for (int i = -1; i < 2; i += 2)
        {
            Adj(new Vector(loc.X + i * e.X, loc.Y, loc.Z), e.X, $"x{i}");
            Adj(new Vector(loc.X, loc.Y + i * e.Y, loc.Z), e.Y, $"y{i}");
            Adj(new Vector(loc.X, loc.Y, loc.Z + i * e.Z), e.Z, $"z{i}");
        }
    }
}
