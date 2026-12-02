using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.Tests.Hp2Autopilot;
using static HP.Sim.Tests.Hp2StoryRunner;

namespace HP.Sim.Tests;

/// <summary>H2.13 Â§31: Adv8Forest (the Forbidden Forest before Aragog) by player input, damage on.</summary>
[Collection(nameof(H213StoryAlone))]
public class H213ForestTests
{
    readonly ITestOutputHelper _output;
    public H213ForestTests(ITestOutputHelper output) { _output = output; }

    internal static Dictionary<string, object> EntryTravel()
    {
        var h = new harry();
        foreach (var spell in new[] { typeof(spellAlohomora), typeof(spellFlipendo), typeof(spellLumos), typeof(spellRictusempra), typeof(spellSkurge), typeof(spellDiffindo), typeof(spellSpongify) })
            h.AddToSpellBook(spell);
        return new Dictionary<string, object>
        {
            ["CurrentGameState"] = "GSTATE150",
            ["PreviousLevelName"] = "Grounds_Night",
            [nameof(harry.SpellBook)] = h.SpellBook,
        };
    }

    /// <summary>
    /// H2.13 Â§31 (in progress): Adv8 from the entry over the abyss by player input, damage on â€” the gargoyle's Lumos opens
    /// the pad cover, Spongify wakes SpongifyPad3, the jump onto it throws Harry to the valley beyond. The rest of the
    /// forest is still the campaign's labelled shortcut (Touch TriggerChangeLevel0).
    /// </summary>
    [SkippableFact]
    public void ForestCrossesTheAbyssByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        run.Play("Adv8Forest", EntryTravel(), (_, _, _, _) => new()
        {
            Walk("the forest to the valley beyond the abyss", ForestRoute()),
        }, maxLegs: 1, legBudget: 1400);

        _output.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        Assert.Contains(leg.Notes, line => line.Contains("reached the valley pad's cover opens"));
        Assert.Contains(leg.Notes, line => line.Contains("reached bounce across the abyss"));
        Assert.Contains(leg.Notes, line => line.Contains("reached the valley north of the abyss"));
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        Assert.Empty(leg.NewUnported);
    }

    /// <summary>
    /// H2.13 Â§33 (in progress): the second abyss pad. The west slope leads up to SpongifyPad9's ledge; Lumos from the
    /// gargoyle drops its cover (Mover12), Spongify and a jump onto it throw Harry up to the plateau (z â’512) beside
    /// SpongifyTarget9, where Trigger10 wakes the giant spider; two Rictusempra casts put it out for the count.
    /// </summary>
    [SkippableFact]
    public void ForestReachesTheUpperPlateauByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        run.Play("Adv8Forest", EntryTravel(), (_, _, _, _) => new() { Walk("the forest to the upper plateau", UpperRoute()) }, maxLegs: 1, legBudget: 1500);
        _output.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        Assert.Contains(leg.Notes, line => line.Contains("reached bounce up to the high ledge"));
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        Assert.Empty(leg.NewUnported);
        var w = run.LastWorld;
        Assert.Equal("OutForTheCount", w.FindActor("SpiderLarge10").GetStateName().ToString());
        Assert.Equal(100, ((harry)run.LastHost.PawnOf(0)).GetHealthCount());
    }

    /// <summary>
    /// H2.13 Â§38: the whole of Adv8Forest by player input with damage on, from the GSTATE150 entry to TriggerChangeLevel0
    /// (Adv9Aragog): over the abyss, past the Tentacula, through the roots' tunnel, over the breaking bridge and up the stump
    /// stairs, the webs and spiders, the cave's five pads, the crab pit, the webbed hall, the waterfall pad, the imps, the
    /// bowtruckles' basin and the split tree, the felled tree over the gorge and the exit. Harry carries two Wiggenweld
    /// potions (labelled test provision, as H2.13 Â§34/Â§35): the bowtruckles' twigs (24 a hit) cost about 150 health.
    /// </summary>
    [SkippableFact]
    public void ForestByInput()
    {
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        run.Play("Adv8Forest", EntryTravel(), (_, _, _, _) => Beats(potions: 2), maxLegs: 1, legBudget: 24000);
        _output.WriteLine(run.Log.ToString());
        var leg = Assert.Single(run.Legs);
        Assert.DoesNotContain(leg.Notes, line => line.Contains("LoadGame reload requested"));
        Assert.DoesNotContain(leg.Notes, line => line.Contains("walk: STUCK"));
        Assert.Empty(leg.NewUnported);
        Assert.Contains("Adv9Aragog", leg.Travel, StringComparison.OrdinalIgnoreCase);
        foreach (var step in new[] { "the Tentacula's limbs cut or stunned", "cut the roots", "the bridge breaks", "the stump stairs", "bounce from the fifth pad",
            "jump off the stone", "bounce from the waterfall pad", "past the imps", "bounce from the stalagmite pad", "the plateau east of the basin", "down the tree" })
            Assert.Contains(leg.Notes, line => line.Contains("reached " + step));
    }

    /// <summary>The forest's beats (H2.13 Â§38); the campaign (damage off) uses them without potions.</summary>
    internal static List<Beat> Beats(int potions = 0) => new()
    {
        Act($"carry {potions} Wiggenweld potions", (_, h) =>
        {
            if (potions > 0) h.managerStatus.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell)).IncrementCount(potions);
        }, now: true),
        Walk("the forest by input", FullRoute()),
    };

    [SkippableFact]
    public void ForestExplore()
    {
        Skip.If(Environment.GetEnvironmentVariable("H213_FOREST_EXPLORE") != "1", "exploration only");
        Unported.Reset();
        var run = new Hp2StoryRunner { PreventDamage = false };
        run.Play("Adv8Forest", EntryTravel(), (_, _, _, _) => new() { Walk("explore", UpperRoute()) }, maxLegs: 1,
            legBudget: int.TryParse(Environment.GetEnvironmentVariable("H213_BUDGET"), out var b) ? b : 6000);
        _output.WriteLine(run.Log.ToString());
    }

    /// <summary>
    /// Route work (exploration only, env H213_FOREST_PROBE=valley|upper|none): the valley or upper route, then the
    /// waypoints of H213_FOREST_WPS (<see cref="H213CorridorTests.SpecRoute"/>); H213_FOREST_TP=x,y,z,yaw puts Harry there
    /// first (iteration only, not play). Harry's place every H213_EVERY ticks, every course change
    /// (<see cref="H214WizardCardTests.CourseState"/>) and at the end H213_FOREST_GRID (<see cref="H214WizardCardTests.GridText"/>)
    /// to work\hp2leftA\probe.txt.
    /// </summary>
    [SkippableFact]
    public void ForestProbe()
    {
        var mode = Environment.GetEnvironmentVariable("H213_FOREST_PROBE");
        Skip.If(string.IsNullOrEmpty(mode), "exploration only");
        Unported.Reset();
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        int every = int.TryParse(Environment.GetEnvironmentVariable("H213_EVERY"), out var ev) ? ev : 30;
        var sb = new System.Text.StringBuilder();
        var last = new Dictionary<string, string>();
        var run = new Hp2StoryRunner { PreventDamage = Environment.GetEnvironmentVariable("H213_FRASER") == "1" };
        var route = (mode == "valley" ? ForestRoute() : mode == "upper" ? UpperRoute() : mode == "full" ? FullRoute() : mode == "split" ? SplitTree().ToArray() : mode == "tree" ? TreeBridge().ToArray() : Array.Empty<Waypoint>()).Concat(Explore()).ToList();
        if (mode == "upper") route = UpperRoute().ToList();
        // H213_PROBE_MAP=Adv11bSecrets: the same tools in Adv11bSecrets (GSTATE170 from Adv11aCorridor, the story's spells)
        bool secrets = Environment.GetEnvironmentVariable("H213_PROBE_MAP") == "Adv11bSecrets";
        CoursePlayer course = null;
        bool walkDone() => route.Count == 0;   // the course player runs instead of a walk
        if (secrets) route = (mode == "upper11b" ? H213SecretsTests.UpperRooms() : Enumerable.Empty<Waypoint>()).Concat(Explore()).ToList();
        // H213_PROBE_MAP=Map@GSTATEnnn@PreviousLevel: any map, with the story's spells
        var probeMap = Environment.GetEnvironmentVariable("H213_PROBE_MAP") ?? "";
        string mapName = secrets ? "Adv11bSecrets" : "Adv8Forest";
        var travel = secrets ? H213SecretsTests.EntryTravel() : EntryTravel();
        if (probeMap.Contains('@'))
        {
            var pm = probeMap.Split('@');
            mapName = pm[0];
            travel["CurrentGameState"] = pm[1];
            travel["PreviousLevelName"] = pm[2];
            route = Explore().ToList();
        }
        run.Play(mapName, travel, (_, _, _, _) =>
        {
            var beats = new List<Beat>
            {
                new Beat { Text = "probe", Now = true, Bot = (World w, harry h, int t, ref DeviceInput din) =>
                {
                    foreach (var (k, v) in H214WizardCardTests.CourseState(w, h))
                    {
                        if (last.TryGetValue(k, out var o) && o == v) continue;
                        if (o != null) sb.AppendLine($"{t}: {k} {o} -> {v}");
                        last[k] = v;
                    }
                    if (t % every == 0) sb.AppendLine(FormattableString.Invariant($"{t}: harry ({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}) v ({h.Velocity.X:0},{h.Velocity.Y:0},{h.Velocity.Z:0}) {h.Physics} {h.GetStateName()} hp {h.GetHealthCount()}"));
                    if (t % every == 0)
                        foreach (var n in (Environment.GetEnvironmentVariable("H213_WATCH") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                            if (w.FindActor(n) is Actor wa) sb.AppendLine(FormattableString.Invariant($"{t}:   {n} ({wa.Location.X:0},{wa.Location.Y:0},{wa.Location.Z:0}) yaw {wa.Rotation.Yaw & 65535} {wa.GetStateName()}"));
                    // the course player, once the walk is done (it acts only while Harry has control)
                    if (course != null && walkDone() && !course.Done && h.CutNotifyActor == null && h.GetStateName().ToString() == "PlayerWalking") { course.Think(w, h, t, ref din); return true; }
                    return false;
                } },
            };
            // H213_COURSE: a CoursePlayer route (H214WizardCardTests' test player: walks, @cast, @push, @goto) after the walk
            var courseText = Environment.GetEnvironmentVariable("H213_COURSE");
            if (!string.IsNullOrEmpty(courseText))
            {
                course = new CoursePlayer(courseText) { StartTick = 0 };
            }
            if (int.TryParse(Environment.GetEnvironmentVariable("H213_POTIONS"), out var pots) && pots > 0)
                beats.Add(Act($"carry {pots} Wiggenweld potions", (_, h) => h.managerStatus.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell)).IncrementCount(pots), now: true));
            var tp = Environment.GetEnvironmentVariable("H213_FOREST_TP");
            if (!string.IsNullOrEmpty(tp))
            {
                var c = tp.Split(',').Select(s => float.Parse(s, ci)).ToArray();
                beats.Add(Tp(c[0], c[1], c[2], (int)c[3]));
            }
            beats.Add(Walk("probe route", route));
            return beats;
        }, maxLegs: 1, legBudget: int.TryParse(Environment.GetEnvironmentVariable("H213_BUDGET"), out var b) ? b : 6000);
        if (course != null) foreach (var l in course.Log) sb.AppendLine("course " + l);
        var grid = Environment.GetEnvironmentVariable("H213_FOREST_GRID");
        if (!string.IsNullOrEmpty(grid)) sb.AppendLine(H214WizardCardTests.GridText(run.LastWorld, grid));
        // H213_LAYERS=x0,y0@x1,y1@step@zTop@zBottom: every floor (up-facing hit) under each point, top down
        sb.Append(LayersText(run.LastWorld, Environment.GetEnvironmentVariable("H213_LAYERS")));
        // H213_PATH=x,y,z@x,y[,z]: the A* floor route (H214WizardCardTests.FindPath) in the world as the run ends
        var pathSpec = Environment.GetEnvironmentVariable("H213_PATH");
        if (!string.IsNullOrEmpty(pathSpec))
        {
            var pts = pathSpec.Split('@').Select(p => p.Split(',').Select(s => float.Parse(s, ci)).ToArray()).Select(c => new Vector(c[0], c[1], c.Length > 2 ? c[2] : 0f)).ToList();
            var path = ClimbPath(run.LastWorld, pts[0], pts[1], out var note);
            sb.AppendLine(path == null ? "no path: " + note
                : "path: " + string.Join("; ", path.Select(v => FormattableString.Invariant($"{v.X:0},{v.Y:0}[{v.Z:0}]"))));
        }
        AppendRays(run.LastWorld, sb);
        sb.Insert(0, run.Log + "\nunported: " + string.Join(", ", Unported.Calls().Select(kv => kv.Key)) + "\n----\n");
        var dir = TestData.Work("hp2leftA");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, Environment.GetEnvironmentVariable("H213_OUT") ?? "probe.txt"), sb.ToString());
    }

    /// <summary>H213_RAYS=x0,y0,x1,y1,zTop,zBottom,step[;more]: a side view â€” the first wall (level, mover or blocking
    /// actor) a horizontal trace from each end meets at each height.</summary>
    internal static void AppendRays(World w, System.Text.StringBuilder sb)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var ray in (Environment.GetEnvironmentVariable("H213_RAYS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var v = ray.Split(',').Select(s => float.Parse(s, ci)).ToArray();
            var lv = w.Actors.First(x => x != null).XLevel;
            for (float z = v[4]; z >= v[5]; z -= v[6])
            {
                Vector a = new(v[0], v[1], z), e = new(v[2], v[3], z);
                lv.SingleLineCheck(out var hit, null, e, a, HP.Sim.Collision.TraceFlags.AllColliding, new Vector(1, 1, 1));
                lv.SingleLineCheck(out var back, null, a, e, HP.Sim.Collision.TraceFlags.AllColliding, new Vector(1, 1, 1));
                string At(HP.Sim.Collision.CheckResult c) => c.Time < 1f ? FormattableString.Invariant($"({c.Location.X:0},{c.Location.Y:0}) {c.Actor?.ObjectName}") : "-";
                sb.AppendLine(FormattableString.Invariant($"ray z {z}: from a {At(hit)}; from b {At(back)}"));
            }
        }
    }

    /// <summary>x0,y0@x1,y1@step@zTop@zBottom: every floor (up-facing hit) under each point, top down, one line per row.</summary>
    internal static string LayersText(World world, string layers)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrEmpty(layers))
        {
            var p = layers.Split('@');
            var a0 = p[0].Split(',').Select(s => float.Parse(s, ci)).ToArray();
            var a1 = p[1].Split(',').Select(s => float.Parse(s, ci)).ToArray();
            float st = float.Parse(p[2], ci), zt = float.Parse(p[3], ci), zb = float.Parse(p[4], ci);
            var lv = world.Actors.First(x => x != null).XLevel;
            for (float y = a1[1]; y >= a0[1]; y -= st)
            {
                var row = new List<string>();
                for (float x = a0[0]; x <= a1[0]; x += st)
                {
                    var hs = new List<string>();
                    float z = zt;
                    for (int k = 0; k < 80 && z > zb; k++)
                    {
                        lv.SingleLineCheck(out var hit, null, new Vector(x, y, zb), new Vector(x, y, z), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, new Vector(4, 4, 1));
                        if (!(hit.Time < 1f)) break;
                        if (hit.Time <= 0.0001f) { z -= 12f; continue; }   // inside solid: step down out of it
                        if (hit.Normal.Z > 0.5f) hs.Add(FormattableString.Invariant($"{hit.Location.Z:0}{(hit.Actor is Mover m ? ":" + m.ObjectName : "")}"));
                        z = hit.Location.Z - 4f;
                    }
                    row.Add(hs.Count == 0 ? "." : string.Join("/", hs));
                }
                sb.AppendLine(FormattableString.Invariant($"layers y {y:0} (x {a0[0]:0}..{a1[0]:0}): {string.Join(" ", row)}"));
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Route helper (test tool): A* over 24 uu floor cells found by downward traces (world and movers as they are now), every
    /// floor layer under a cell, with steps up to 90 uu (Harry mounts a ledge up to MaxMountHeight 96.5) and drops up to
    /// 250. Returns the cells where the floor height changes and every 6th cell, or null.
    /// </summary>
    static readonly int PathEvery = int.TryParse(Environment.GetEnvironmentVariable("H213_PATHEVERY"), out var pe) ? pe : 6;
    static readonly float ClimbUp = float.TryParse(Environment.GetEnvironmentVariable("H213_CLIMB"), out var cu) ? cu : 90f;

    internal static List<Vector> ClimbPath(World w, Vector from, Vector to, out string note)
    {
        const float cell = 24f;
        var lv = w.Actors.First(x => x != null).XLevel;
        var flags = HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers;
        var cache = new Dictionary<(int, int), List<float>>();
        List<float> Floors(int ix, int iy)
        {
            if (cache.TryGetValue((ix, iy), out var l)) return l;
            l = new List<float>();
            float x = ix * cell, y = iy * cell, z = MathF.Max(from.Z, to.Z) + 600f;
            for (int k = 0; k < 80 && z > from.Z - 1500f; k++)
            {
                lv.SingleLineCheck(out var hit, null, new Vector(x, y, from.Z - 1500f), new Vector(x, y, z), flags, new Vector(10f, 10f, 2f));
                if (!(hit.Time < 1f)) break;
                if (hit.Time <= 0.0001f) { z -= 12f; continue; }
                if (hit.Time > 0.0001f && hit.Normal.Z > 0.7f)
                {
                    // headroom: Harry (height 84) fits above this floor
                    lv.SingleLineCheck(out var head, null, new Vector(x, y, hit.Location.Z + 4f), new Vector(x, y, hit.Location.Z + 88f), flags, new Vector(10f, 10f, 1f));
                    if (!(head.Time < 1f)) l.Add(hit.Location.Z);
                }
                z = hit.Location.Z - 6f;
            }
            cache[(ix, iy)] = l;
            return l;
        }
        int I(float v) => (int)MathF.Round(v / cell);
        var startFloors = Floors(I(from.X), I(from.Y));
        if (startFloors.Count == 0) { note = "no floor at the start"; return null; }
        float sz = startFloors.OrderBy(f => MathF.Abs(f - (from.Z - 42f))).First();
        var start = (I(from.X), I(from.Y), (int)MathF.Round(sz));
        var goal = (I(to.X), I(to.Y));
        var open = new PriorityQueue<(int x, int y, int z), float>();
        var g = new Dictionary<(int, int, int), float> { [start] = 0 };
        var prev = new Dictionary<(int, int, int), (int, int, int)>();
        float H((int x, int y, int z) a) => MathF.Sqrt((a.x - goal.Item1) * (a.x - goal.Item1) + (a.y - goal.Item2) * (a.y - goal.Item2));
        open.Enqueue(start, H(start));
        (int, int, int)? found = null;
        int n = 0;
        var best = start;
        while (open.Count > 0 && n++ < 400000)
        {
            var c = open.Dequeue();
            if (H(c) < H(best)) best = c;
            if (H(c) <= 1.5f && (to.Z == 0f || MathF.Abs(c.z - to.Z) < 80f)) { found = c; break; }
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    foreach (var f in Floors(c.x + dx, c.y + dy))
                    {
                        float dz = f - c.z;
                        if (dz > ClimbUp || dz < -250f) continue;
                        var nb = (c.x + dx, c.y + dy, (int)MathF.Round(f));
                        float ng = g[c] + (dx != 0 && dy != 0 ? 1.414f : 1f) + (dz > 34f ? 4f : 0f) + (dz < -60f ? 2f : 0f);
                        if (g.TryGetValue(nb, out var old) && old <= ng) continue;
                        g[nb] = ng; prev[nb] = c;
                        open.Enqueue(nb, ng + H(nb));
                    }
                }
        }
        if (found == null) { note = FormattableString.Invariant($"explored {g.Count}; closest ({best.Item1 * cell:0},{best.Item2 * cell:0},{best.Item3})"); return null; }
        var cells = new List<(int x, int y, int z)>();
        for (var c = found.Value; ; c = prev[c]) { cells.Add(c); if (c == start) break; }
        cells.Reverse();
        var res = new List<Vector>();
        for (int i = 1; i < cells.Count; i++)
            if (i == cells.Count - 1 || MathF.Abs(cells[i].z - cells[i - 1].z) > 20 || MathF.Abs(cells[i + 1].z - cells[i].z) > 20 || i % PathEvery == 0)
                res.Add(new Vector(cells[i].x * cell, cells[i].y * cell, cells[i].z));
        note = null;
        return res;
    }

    /// <summary>The whole forest by input (H2.13 Â§38): filled in as the legs are worked out.</summary>
    internal static Waypoint[] FullRoute() => ForestRoute().Concat(Tentacula()).Concat(Bridge()).Concat(Webs()).ToArray();

    /// <summary>
    /// South from SavePoint4: the web across the path (DiffindoWeb1, its event HoHum wakes SpiderLarge0), the web DiffindoWeb9
    /// (Yikes: four spider spawners), and Trigger0 (DeathFromAbove: SpiderLarge1 drops from the trees) on the way round to the
    /// cave's first Spongify pad.
    /// </summary>
    static IEnumerable<Waypoint> Webs()
    {
        yield return P(-4100, -4500, radius: 24);
        yield return P(-4100, -4540, radius: 20, cast: 90, wait: 30, castTarget: "DiffindoWeb1", name: "cut the web (HoHum)", strafe: true);
        foreach (var w in FightSpiders(-4100, -4540, "the HoHum spider")) yield return w;
        yield return P(-4100, -4800, radius: 24);
        yield return P(-4085, -4801, radius: 20, cast: 90, wait: 30, castTarget: "DiffindoWeb9", name: "cut the web (Yikes)", strafe: true);
        foreach (var w in FightSpiders(-4085, -4801, "the Yikes spiders", rounds: 16, quiet: 200)) yield return w;
        yield return P(-4150, -4950, radius: 24);
        yield return P(-4250, -5020, radius: 24);
        yield return P(-4290, -5040, radius: 20, cast: 90, wait: 30, castTarget: "DiffindoWeb8", name: "cut the web on the way down", strafe: true);
        yield return P(-4350, -5200, radius: 24);
        yield return P(-4300, -5300, radius: 24, name: "DeathFromAbove");
        foreach (var w in FightSpiders(-4300, -5300, "the spider from the trees", quiet: 200)) yield return w;
        // round the pit (Mover18, CrabPit, far below) on the ramp down to the cave's first pad
        yield return P(-4200, -5420, radius: 24);
        yield return P(-4000, -5400, radius: 24);
        yield return P(-3950, -5300, radius: 24);
        yield return P(-3900, -5200, radius: 24);
        yield return P(-3825, -5100, radius: 24);
        foreach (var w in Pad("SpongifyPad1", stand: (-3741, -5010), takeOff: (-3699, -4995), target: "SpongifyTarget1", name: "the cave's first pad (CaveJumpA)")) yield return w;
        foreach (var w in Cave()) yield return w;
    }

    /// <summary>
    /// Down the cave on its Spongify pads: each pad throws Harry onto the ledge of the next (CaveJumpAâ€“E). The two Cornish
    /// pixies of the cave (CornishPixie2/3, on PixiePath) come at Harry on the first ledge; Rictusempra stuns them.
    /// </summary>
    static IEnumerable<Waypoint> Cave()
    {
        yield return P(-3140, -4965, radius: 16, name: "the first ledge");
        foreach (var w in FightPixies(-3140, -4965, "the cave pixies", new[] { "CornishPixie2", "CornishPixie3" }, 6, range: 650f, maxWait: 400)) yield return w;
        foreach (var w in Pad("SpongifyPad2", stand: (-3140, -4965), takeOff: (-3115, -4985), target: "SpongifyTarget3", name: "the second pad (CaveJumpB)")) yield return w;
        foreach (var w in Pad("SpongifyPad4", stand: (-2800, -5470), takeOff: (-2805, -5500), target: "SpongifyTarget4", name: "the third pad (CaveJumpC)")) yield return w;
        foreach (var w in Pad("SpongifyPad5", stand: (-3074, -5965), takeOff: (-3094, -5994), target: "SpongifyTarget5", name: "the fourth pad (CaveJumpD)")) yield return w;
        foreach (var w in Pad("SpongifyPad6", stand: (-3634, -6004), takeOff: (-3669, -6000), target: "SpongifyTarget6", name: "the fifth pad (CaveJumpE)")) yield return w;
        foreach (var w in CrabPit()) yield return w;
    }

    /// <summary>
    /// The pit east of the last pad: with the wand's Lumos on, LumosTrigger2 (bEventEntering) slides the stepping stone
    /// Mover18 (CrabPit) into the middle of it; a running jump onto it and another off its east side.
    /// </summary>
    static IEnumerable<Waypoint> CrabPit()
    {
        yield return new Waypoint { At = new Vector(-3760, -5525, 0), Radius = 12, Name = "the pit's stone slides in", Until = (w, _) => w.FindActor("Mover18") is Mover { KeyNum: 1, bInterpolating: false } };
        yield return new Waypoint { At = new Vector(-3668, -5525, 0), Radius = 6, Jump = true, Name = "jump onto the stone" };
        yield return new Waypoint { At = new Vector(-3440, -5525, 0), Radius = 12, Name = "on the stone", UseStrafe = true, Until = (_, h) => h.Physics == EPhysics.PHYS_Walking };
        yield return new Waypoint { At = new Vector(-3468, -5525, 0), Radius = 4, Until = (_, h) => new Vector(h.Velocity.X, h.Velocity.Y, 0).Size() < 5f };
        yield return new Waypoint { At = new Vector(-3374, -5525, 0), Radius = 4, Jump = true, Name = "jump off the stone" };
        yield return new Waypoint { At = new Vector(-3100, -5525, 0), Radius = 24, Name = "east of the pit" };
        foreach (var w in Webbed()) yield return w;
    }

    static Waypoint Cut(float x, float y, string web) => P(x, y, radius: 20, cast: 90, wait: 30, castTarget: web, name: "cut " + web, strafe: true);

    /// <summary>Diffindo at <paramref name="target"/> again (up to <paramref name="tries"/> casts) until it has been hit
    /// (left its idle state): a creature crossing the line can take the cursor's lock.</summary>
    static IEnumerable<Waypoint> CutUntil(float x, float y, string target, int tries = 4)
    {
        bool Hit(World w) => w.FindActor(target) is not Actor a || a.bDeleteMe || !a.IsInState("stateIdle");
        for (int i = 0; i < tries; i++)
        {
            var wp = Cut(x, y, target);
            wp.Name += $" ({i + 1})";
            wp.DoneWhen = (w, _) => Hit(w);
            wp.CastIfPresent = true;
            yield return wp;
        }
    }

    /// <summary>
    /// The webbed hall east of the pit: webs across the way (DiffindoWeb10, 7, 14, 22, 11), the hall's large spiders
    /// (SpiderLarge5, 8), the steps up past DiffindoWeb15 (Bunch2: SpiderSpawner8) and DiffindoWeb25 to the upper level.
    /// </summary>
    static IEnumerable<Waypoint> Webbed()
    {
        yield return P(-2700, -5525, radius: 24);
        yield return Cut(-2700, -5525, "DiffindoWeb10");
        yield return Cut(-2700, -5525, "DiffindoWeb7");
        foreach (var w in FightSpiders(-2700, -5525, "the webbed hall", quiet: 150)) yield return w;
        yield return P(-2400, -5525, radius: 24);
        foreach (var w in FightSpiders(-2400, -5525, "the webbed hall (2)", quiet: 100)) yield return w;
        yield return Cut(-2300, -5560, "DiffindoWeb11");
        yield return P(-2200, -5600, radius: 24);
        yield return Cut(-2160, -5600, "DiffindoWeb15");
        foreach (var w in FightSpiders(-2160, -5600, "the Bunch2 spiders", quiet: 150)) yield return w;
        // up the steps (a mount each) to the upper level
        yield return P(-2040, -5600, radius: 20);
        yield return P(-2040, -5500, radius: 20);
        yield return P(-2110, -5450, radius: 20);
        yield return Cut(-2140, -5440, "DiffindoWeb25");
        yield return P(-2190, -5350, radius: 20);
        yield return P(-2190, -5240, radius: 20);
        yield return P(-2100, -5150, radius: 20, name: "the upper level");
        yield return P(-1900, -5100, radius: 20);
        // the waterfall pad (WaterfallJump) over the gap to the east
        foreach (var w in Pad("SpongifyPad12", stand: (-1880, -5090), takeOff: (-1846, -5082), target: "SpongifyTarget12", name: "the waterfall pad")) yield return w;
        foreach (var w in Imps()) yield return w;
    }

    static bool ImpComing(Actor a) => a.GetStateName().ToString() is "stateMoveTowardHarry" or "stateBiteHarry" or "takeABreather" or "patrol";

    /// <summary>
    /// East of the waterfall: up the rocks to the imps' clearing. Trigger1 (ImpAttack) sets the three imps (Imp0â€“2, 48 a
    /// bite) on Harry; Flipendo knocks each back as it comes.
    /// </summary>
    static IEnumerable<Waypoint> Imps()
    {
        // Flipendo stuns an imp for timeStunnedDefault (20 s); with every imp that can reach Harry down he runs on east, out
        // of their chase (an imp gives up 600 uu from its home: Imp.Tick â†’ HarryGotAway). Imp0 roams the low ground and
        // comes for Harry below the rocks; Imp1/Imp2 wait on the clearing above for Trigger1 (ImpAttack).
        var imps = new[] { "Imp0", "Imp1", "Imp2" };
        bool Down(World w, harry h) => imps.All(n => w.FindActor(n) is not Imp i || i.bDeleteMe || MathF.Abs(i.Location.Z - h.Location.Z) > 120f
            || i.GetStateName().ToString() is "stateHitByFlipendo" or "HitGround" or "HitGroundWhenThrown" or "stateDied");
        string Pick(World w, harry h) => imps.Select(n => w.FindActor(n)).Where(a => a is { bDeleteMe: false } && ImpComing(a) && (a.Location - h.Location).Size() < 520f
                && MathF.Abs(a.Location.Z - h.Location.Z) < 120f && h.LineOfSightTo(a))
            .OrderBy(a => (a.Location - h.Location).Size()).Select(a => a.ObjectName.ToString()).FirstOrDefault();
        IEnumerable<Waypoint> Stun(float x, float y, string where)
        {
            for (int i = 0; i < 12; i++)
            {
                yield return new Waypoint { At = new Vector(x, y, 0), Radius = 16, Name = $"the imps {where}: wait ({i + 1})", Until = (w, h) => Down(w, h) || Pick(w, h) != null, DoneWhen = Down };
                yield return new Waypoint { At = new Vector(x, y, 0), Radius = 16, Name = $"the imps {where}: Flipendo ({i + 1})", Cast = 30, WaitAfter = 8, PickTarget = Pick, CastIfPresent = true, UseStrafe = true, DoneWhen = Down };
            }
            yield return new Waypoint { At = new Vector(x, y, 0), Radius = 30, Name = $"the imps {where} stunned", Until = Down, DoneWhen = Down };
        }
        yield return P(-1000, -5000, radius: 24);
        foreach (var w in Stun(-1000, -5000, "below the rocks")) yield return w;
        yield return P(-850, -4960, radius: 24, name: "up the rocks");
        yield return P(-760, -4970, radius: 16);
        foreach (var w in Stun(-760, -4970, "on the clearing")) yield return w;
        // round the stunned imps (walking into one picks it up, and it bites itself free) to SavePoint0 and the roots
        // (DiffindoRoots2) that close the way north-east
        yield return P(-650, -5120, radius: 24);
        yield return P(-450, -5130, radius: 24);
        yield return P(-250, -5080, radius: 24);
        yield return P(-168, -4950, radius: 24, name: "SavePoint0");
        yield return P(-24, -4752, radius: 24);
        yield return Cut(10, -4700, "DiffindoRoots2");
        yield return P(24, -4632, radius: 24);
        yield return P(72, -4344, radius: 24, name: "past the imps");
        foreach (var w in SplitTree()) yield return w;
    }

    /// <summary>
    /// The spiders of the clearing east of the imps (Trigger7 DFA_A: SpiderLarge6; Trigger8 DFA_B: SpiderLarge2/3), the roots
    /// (DiffindoRoots3) down into the bowtruckles' basin, and the way up out of it: Diffindo on the tree's rope
    /// (DiffindoRope0 â†’ DispTreesplit) splits the tree into steps (Mover4, 3, 2, 60, 50); Harry climbs the low pieces to the
    /// channel at â’1310, cuts the vines (DiffindoVines0), and Flipendo on the stalagmite's spell trigger (spellTrigger2,
    /// StalagA) drops the stalagmite (Mover19) and lets SpongifyPad0 be woken; the pad throws Harry up to the ground above
    /// (Skylight, â’1020), and from there the split tree's pieces lead down east (Mover50, Mover60, Mover2, Mover3) to a
    /// running jump onto the plateau east of the basin.
    /// </summary>
    static IEnumerable<Waypoint> SplitTree()
    {
        yield return P(200, -4200, radius: 24, name: "DFA_A");
        foreach (var w in FightSpiders(200, -4200, "the DFA_A spider", quiet: 150)) yield return w;
        yield return P(408, -4056, radius: 24);
        yield return P(576, -3984, radius: 24, name: "DFA_B");
        foreach (var w in FightSpiders(576, -3984, "the DFA_B spiders", quiet: 150)) yield return w;
        yield return P(912, -4152, radius: 24);
        yield return P(1032, -4392, radius: 24);
        yield return P(1056, -4608, radius: 24);
        yield return Cut(1056, -4650, "DiffindoRoots3");
        yield return P(1060, -4950, radius: 24, name: "the bowtruckles' basin");
        // the basin's bowtruckles throw twigs (24 a hit) and run at Harry (48); Diffindo makes each drop its bark and vanish
        // the east one first, from the north-east (from the west the tree's rope is in the line and the cursor locks it)
        foreach (var w in FightFoes(1250, -4950, "the east bowtruckle", new[] { "Bowtruckle5" }, a => !a.IsInState("stateHitBySpell"), 4, range: 450f, hold: 50, maxWait: 90)) yield return w;
        // then the west ones one at a time, each from just inside its sight (512) and outside the other's (a twig that hits
        // Harry breaks off his cast)
        yield return P(900, -5000, radius: 24);
        foreach (var w in FightFoes(760, -5080, "the bowtruckle by the channel", new[] { "Bowtruckle6" }, a => !a.IsInState("stateHitBySpell"), 6, range: 520f, hold: 50, maxWait: 120)) yield return w;
        foreach (var w in FightFoes(800, -5180, "the south-west bowtruckle", new[] { "Bowtruckle4" }, a => !a.IsInState("stateHitBySpell"), 6, range: 520f, hold: 50, maxWait: 120)) yield return w;
        yield return P(1100, -5200, radius: 24);
        foreach (var w in CutUntil(1150, -5250, "DiffindoRope0")) yield return w;
        yield return new Waypoint { At = new Vector(1150, -5250, 0), Radius = 30, Name = "the tree split", Until = (w, _) => w.FindActor("Mover50") is Mover { KeyNum: 1, bInterpolating: false } };
        foreach (var (x, y) in new[] { (1280f, -5400f), (1225f, -5475f), (1150f, -5490f), (1125f, -5570f), (1150f, -5630f), (1100f, -5700f) })
            yield return P(x, y, radius: 20);
        yield return P(1000, -5760, radius: 20, name: "the channel");
        yield return Cut(1000, -5761, "DiffindoVines0");
        yield return P(1000, -5900, radius: 20);
        yield return P(1000, -6050, radius: 20);
        yield return P(1000, -6060, radius: 20, cast: 90, wait: 30, castTarget: "spellTrigger2", name: "drop the stalagmite", strafe: true);
        yield return new Waypoint { At = new Vector(1000, -6060, 0), Radius = 30, Until = (w, _) => w.FindActor("Mover19") is Mover { KeyNum: 1, bInterpolating: false } };
        foreach (var w in Pad("SpongifyPad0", stand: (1000, -6190), takeOff: (992, -6225), target: "SpongifyTarget0", name: "the stalagmite pad (Skylight)")) yield return w;
        // a jump up onto the lowest split piece (Mover50, 50 uu above the ground), then down its steps
        yield return new Waypoint { At = new Vector(900, -5935, 0), Radius = 6, UseStrafe = true, Until = (_, h) => new Vector(h.Velocity.X, h.Velocity.Y, 0).Size() < 5f };
        yield return new Waypoint { At = new Vector(940, -5880, 0), Radius = 6, Jump = true, UseStrafe = true, Name = "jump onto the split tree" };
        foreach (var (x, y) in new[] { (975f, -5810f), (984f, -5740f), (1008f, -5700f), (1032f, -5652f), (1056f, -5610f), (1056f, -5496f), (1080f, -5472f), (1210f, -5340f) })
            yield return P(x, y, radius: 8, strafe: true);
        yield return P(1230, -5320, radius: 12);
        yield return new Waypoint { At = new Vector(1262, -5300, 0), Radius = 8, Jump = true, Name = "jump to the plateau" };
        yield return new Waypoint { At = new Vector(1420, -5300, 0), Radius = 24, Name = "the plateau east of the basin" };
        foreach (var w in TreeBridge()) yield return w;
    }

    /// <summary>
    /// North-east over the plateau (the web DiffindoWeb27 across the path), to the tree at the gorge: Flipendo on its spell
    /// trigger (spellTrigger5, TreeBridgeDisp2A) fells it across the gorge (ElevatorMover0, TreeBridge2), and Harry walks
    /// along its top to the far side.
    /// </summary>
    static IEnumerable<Waypoint> TreeBridge()
    {
        yield return P(1560, -5280, radius: 24);
        yield return Cut(1650, -5280, "DiffindoWeb27");
        foreach (var (x, y) in new[] { (1704f, -5280f), (1752f, -5232f), (1800f, -5160f), (1824f, -5136f), (1944f, -4992f), (2040f, -4848f), (2112f, -4704f), (2112f, -4560f), (2112f, -4416f) })
            yield return P(x, y, radius: 20);
        yield return P(2120, -4330, radius: 16, cast: 90, wait: 30, castTarget: "spellTrigger5", name: "fell the tree", strafe: true);
        yield return new Waypoint { At = new Vector(2120, -4330, 0), Radius = 30, Until = (w, _) => w.FindActor("ElevatorMover0") is Mover { bInterpolating: false } m && m.Location.Z < -1500f };
        foreach (var (x, y) in new[] { (2112f, -4272f), (2136f, -4200f), (2184f, -4128f), (2184f, -4032f), (2184f, -3936f), (2184f, -3912f), (2160f, -3888f), (2136f, -3864f), (2136f, -3696f), (2136f, -3552f), (2136f, -3408f), (2136f, -3264f), (2136f, -3144f) })
            yield return P(x, y, radius: 8, strafe: true);
        // the tree tips on down (keys 3, 4) and sets Harry on the gorge's floor; the web (DiffindoWeb33) closes the way
        // north to the forest's exit, and the large spider below (SpiderLarge22) comes for him
        yield return new Waypoint { At = new Vector(2136, -3170, 0), Radius = 20, Name = "down the tree", Until = (_, h) => h.Location.Z < -2400f && h.Physics == EPhysics.PHYS_Walking };
        yield return Cut(2136, -3190, "DiffindoWeb33");
        foreach (var w in FightSpiders(2136, -3190, "the gorge spider", quiet: 150)) yield return w;
        yield return P(2130, -3000, radius: 24);
        yield return P(2121, -2800, radius: 24);
        yield return new Waypoint { At = new Vector(2121, -2611, 0), Radius = 4, Name = "TriggerChangeLevel0" };
    }

    /// <summary>
    /// A Spongify pad as a player uses it: stand at <paramref name="stand"/>, Spongify the pad (aimed from the camera: a low,
    /// flat target), a running jump from <paramref name="takeOff"/> onto it, then steer at the pad's target
    /// (<paramref name="target"/>, a SpongifyTarget) until Harry lands.
    /// </summary>
    internal static IEnumerable<Waypoint> Pad(string pad, (float x, float y) stand, (float x, float y) takeOff, string target, string name)
    {
        yield return new Waypoint { At = new Vector(stand.x, stand.y, 0), Radius = 16, Name = $"Spongify {name}", UseStrafe = true, Cast = 90, WaitAfter = 40, CastTarget = pad, AimFromCamera = true,
            Until = (w, _) => !w.FindActor(pad).IsInState("stateDisabled") };
        // a standing jump (a running one carries Harry over the pad)
        yield return new Waypoint { At = new Vector(takeOff.x, takeOff.y, 0), Radius = 8, Until = (_, h) => new Vector(h.Velocity.X, h.Velocity.Y, 0).Size() < 5f };
        yield return P(takeOff.x + 1, takeOff.y, radius: 12, jump: true, name: $"jump onto {name}", strafe: true);
        // over the pad until it throws Harry (harry.PlayerWalking.Landed â†’ HitSpongifyPad), then toward its target
        yield return new Waypoint { At = default, Follow = pad, Radius = 4, UseStrafe = true, Name = $"land on {name}", DoneWhen = (_, h) => h.Velocity.Z > 300f };
        Vector? to = null;
        yield return new Waypoint
        {
            At = default, Follow = target, Radius = 4, Name = $"bounce from {name}", UseStrafe = true,
            DoneWhen = (w, h) => { to ??= w.FindActor(target).Location; return h.Physics == EPhysics.PHYS_Walking && (h.Location - to.Value).Size() < 260f; },
        };
    }

    static readonly string[] LimbBoxes = { "TentaculaSpell0", "TentaculaSpell1", "TentaculaSpell2", "TentaculaSpell3" };

    /// <summary>A limb that can be cut: up (not stunned, waking or dead) â€” TentaculaSpell.HandleSpellDiffindo ignores the rest.</summary>
    static bool LimbUp(Actor box) => box.Owner is TentaculaLimb l && l.GetStateName().ToString() is "stateIdle" or "statePatrol" or "stateBackToIdle";

    static bool LimbsGone(World w) => w.AllActors<TentaculaLimb>().All(l => l.GetStateName().ToString() is "stateDie" or "stateTwitch");

    /// <summary>
    /// The Venomous Tentacula (Tentacula0) fills the way east out of the valley, and its limbs reach about 310 uu (35 a
    /// hit). From (â’4800, â’3020), 370 uu off, Diffindo at each limb's spell box while the limb is up cuts it
    /// (TentaculaSpell.HandleSpellDiffindo: stateDie, then stateTwitch for good); a cast that locks the bulb stuns every limb
    /// instead and the test player waits until they wake.
    /// </summary>
    static IEnumerable<Waypoint> Tentacula()
    {
        yield return P(-5100, -3000, radius: 24);
        yield return P(-4800, -3020, radius: 16);
        // where the bulb stands in the line to the last limb, the next cast is tried from a step aside
        var spots = new[] { (-4800f, -3020f), (-4790f, -2920f), (-4800f, -3020f), (-4770f, -2860f) };
        string Pick(World w, harry h) => LimbBoxes.Select(n => w.FindActor(n)).Where(a => a is { bDeleteMe: false } && LimbUp(a))
            .OrderBy(a => (a.Location - h.Location).Size()).Select(a => a.ObjectName.ToString()).FirstOrDefault();
        for (int i = 0; i < 10; i++)
        {
            var (x, y) = spots[i / 2 % spots.Length];
            yield return new Waypoint { At = new Vector(x, y, 0), Radius = 16, Name = $"the Tentacula: wait for a limb up ({i + 1})", Until = (w, h) => LimbsOut(w) || Pick(w, h) != null, DoneWhen = (w, _) => LimbsOut(w) };
            yield return new Waypoint { At = new Vector(x, y, 0), Radius = 16, Name = $"the Tentacula: Diffindo ({i + 1})", Cast = 50, WaitAfter = 40, PickTarget = Pick, CastIfPresent = true, UseStrafe = true, DoneWhen = (w, _) => LimbsOut(w) };
        }
        yield return new Waypoint { At = new Vector(-4800, -3020, 0), Radius = 30, Name = "the Tentacula's limbs cut or stunned", Until = (w, _) => LimbsOut(w), DoneWhen = (w, _) => LimbsOut(w) };
        // past the bulb while the limbs left are stunned (about 6 s), south of it and up to the roots at the valley's east rim
        yield return P(-4650, -3150, radius: 30);
        yield return P(-4450, -3290, radius: 30);
        yield return P(-4250, -3290, radius: 24, name: "past the Tentacula");
    }

    /// <summary>
    /// The roots (DiffindoRoots4) close the tunnel under the valley's east rim; Diffindo cuts them. The tunnel runs south to
    /// the log bridge over the gnome hollow; Trigger9 (BreakBridge) drops its planks (Mover31â€“41) under Harry and he falls
    /// into the hollow. With the wand's Lumos on (the gargoyle's, kept for the level), passing LumosTrigger0 (bEventLeaving)
    /// raises the stump stairs (Mover43â€“45), and Harry climbs them to SavePoint4.
    /// </summary>
    static IEnumerable<Waypoint> Bridge() => new[]
    {
        P(-4210, -3300, radius: 20, cast: 90, wait: 30, castTarget: "DiffindoRoots4", name: "cut the roots", strafe: true),
        P(-4100, -3400, radius: 24),
        P(-4080, -3600, radius: 24, name: "the tunnel under the rim"),
        P(-4090, -3800, radius: 24),
        P(-4090, -3950, radius: 24, name: "onto the log bridge"),
        new Waypoint { At = new Vector(-4090, -4050, 0), Radius = 24, Name = "the bridge breaks", DoneWhen = (w, h) => h.Location.Z < -1050f && h.Physics == EPhysics.PHYS_Walking },
        P(-4150, -4150, radius: 24),
        new Waypoint { At = new Vector(-4250, -4300, 0), Radius = 24, Name = "the stump stairs", DoneWhen = (w, h) => h.Location.Z > -870f && h.Physics == EPhysics.PHYS_Walking },
        P(-4100, -4400, radius: 24, name: "SavePoint4"),
    };

    static bool SpiderUp(Actor a) => a is Spider and not SpiderDead && !a.bDeleteMe && a.eVulnerableToSpell != ESpellType.SPELL_None
        && a.GetStateName().ToString() is not ("OutForTheCount" or "stateCrushSpider" or "DeadSpider" or "waitingForTrigger" or "CutIdle" or "HitBySpell" or "preHitBySpell" or "FellInAHole");

    /// <summary>
    /// Test player (spiders): from x,y cast Rictusempra at the nearest spider up within <paramref name="range"/> at about
    /// Harry's height and in his sight, until none has been there for <paramref name="quiet"/> ticks (or
    /// <paramref name="rounds"/> casts).
    /// </summary>
    static IEnumerable<Waypoint> FightSpiders(float x, float y, string name, int rounds = 12, float range = 520f, int quiet = 120)
    {
        int calm = 0;
        bool over = false;
        string Pick(World w, harry h) => w.AllActors<Spider>()
            .Where(s => SpiderUp(s) && (s.Location - h.Location).Size() < range && MathF.Abs(s.Location.Z - h.Location.Z) < 250f && h.LineOfSightTo(s))
            .OrderBy(s => (s.Location - h.Location).Size()).Select(s => s.ObjectName.ToString()).FirstOrDefault();
        for (int i = 0; i < rounds; i++)
        {
            yield return new Waypoint
            {
                At = new Vector(x, y, 0), Radius = 30, Name = $"{name}: wait for a spider ({i + 1})", DoneWhen = (_, _) => over,
                Until = (w, h) => { if (Pick(w, h) != null) { calm = 0; return true; } over = ++calm > quiet; return over; },
            };
            yield return new Waypoint { At = new Vector(x, y, 0), Radius = 30, Name = $"{name}: Rictusempra ({i + 1})", Cast = 36, WaitAfter = 6, PickTarget = Pick, CastIfPresent = true, UseStrafe = true, DoneWhen = (_, _) => over };
        }
    }

    /// <summary>Every limb cut, or stunned (Diffindo on the bulb: Tentacula.HandleSpellDiffindo) where one is left.</summary>
    static bool LimbsOut(World w) => w.AllActors<TentaculaLimb>().All(l => l.GetStateName().ToString() is "stateDie" or "stateTwitch" or "stateStun" or "stateStunned");

    /// <summary>The way on the upper level: SpongifyPad9 (AbyssJumpA, cover Mover12, LumosTrigger3) up to SpongifyTarget9.</summary>
    internal static Waypoint[] UpperRoute() => new[]
    {
        P(-6000, -5250, radius: 24),
        P(-5700, -5150, radius: 24),
        P(-5470, -5000, radius: 22, cast: 96, wait: 30, castTarget: "gargoyle3", name: "light the gargoyle", strafe: true),
        // SpongifyPad9 sits on a ledge (â’800) above the valley floor; the way up is the west slope.
        P(-5790, -5000, radius: 22),
        P(-5730, -4880, radius: 20),
        new Waypoint
        {
            At = new Vector(-5690, -4820, 0), Radius = 20, Name = "the abyss pad's cover opens",
            Until = (w, _) => w.FindActor("Mover12") is Mover { KeyNum: 1, bInterpolating: false },
        },
        new Waypoint
        {
            At = new Vector(-5690, -4820, 0), Radius = 20, Name = "Spongify the abyss pad", UseStrafe = true,
            Cast = 90, WaitAfter = 40, CastTarget = "SpongifyPad9", AimFromCamera = true,
            Until = (w, _) => !w.FindActor("SpongifyPad9").IsInState("stateDisabled"),
        },
        P(-5660, -4816, radius: 14),
        P(-5640, -4816, radius: 14, jump: true, name: "jump onto the abyss pad"),
        P(-5552, -4815, radius: 6),
        new Waypoint
        {
            At = new Vector(-5032, -4102, 0), Radius = 4, Name = "bounce up to the high ledge",
            DoneWhen = (_, h) => h.Location.Z > -500f && h.Physics == EPhysics.PHYS_Walking,
        },
        // Trigger10 (LogBridgeAttack) wakes the giant spider on the plateau: stun it before it bites (30 a bite).
        P(-4990, -4060, radius: 160, cast: 60, wait: 10, castTarget: "SpiderLarge10", name: "stun the plateau spider", strafe: true),
        P(-4990, -4060, radius: 160, cast: 60, wait: 10, castTarget: "SpiderLarge10", strafe: true),
    }.Concat(Explore()).ToArray();

    static IEnumerable<Waypoint> Explore() => Spec(Environment.GetEnvironmentVariable("H213_FOREST_WPS"));

    /// <summary>The notation of <see cref="Spec"/> for other levels' routes.</summary>
    internal static IEnumerable<Waypoint> SpecRoute(string spec) => Spec(spec);

    /// <summary><see cref="H213CorridorTests.SpecRoute"/> plus "spiders,x,y" (<see cref="FightSpiders"/> there) and
    /// "pad,Pad,sx,sy,tx,ty,Target" (<see cref="Pad"/>).</summary>
    static IEnumerable<Waypoint> Spec(string spec)
    {
        foreach (var part in (spec ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var a = part.Split(',');
            IEnumerable<Waypoint> ws = a[0] switch
            {
                "spiders" => FightSpiders(float.Parse(a[1]), float.Parse(a[2]), "spiders", quiet: 150),
                "pad" => Pad(a[1], (float.Parse(a[2]), float.Parse(a[3])), (float.Parse(a[4]), float.Parse(a[5])), a[6], a[1]),
                _ => H213CorridorTests.SpecRoute(part),
            };
            foreach (var w in ws) yield return w;
        }
    }

    /// <summary>From the GSTATE150 entry (SmartStart3) through the forest to TriggerChangeLevel0.</summary>
    internal static Waypoint[] ForestRoute() => new[]
    {
        // CutScene52 (Adv8ForrestDitchRon) leaves Harry at PlayerStart0 (-6321, -5284).
        P(-6000, -5250, radius: 24),
        P(-5700, -5150, radius: 24),
        // Lumos from the gargoyle (Gar1) reveals the Spongify pads: LumosTrigger1 (r 512) slides their cover Mover1 away.
        P(-5470, -5000, radius: 22, cast: 96, wait: 30, castTarget: "gargoyle3", name: "light the gargoyle", strafe: true),
        new Waypoint
        {
            At = new Vector(-5390, -4880, 0), Radius = 20, Name = "the valley pad's cover opens",
            Until = (w, _) => w.FindActor("Mover1") is Mover { KeyNum: 1, bInterpolating: false },
        },
        new Waypoint
        {
            At = new Vector(-5390, -4880, 0), Radius = 20, Name = "Spongify the valley pad", UseStrafe = true,
            Cast = 90, WaitAfter = 40, CastTarget = "SpongifyPad3", AimFromCamera = true,
            Until = (w, _) => !w.FindActor("SpongifyPad3").IsInState("stateDisabled"),
        },
        // SpongifyPad3 (Valleybounce) throws Harry across the abyss to SpongifyTarget2 (-5376, -3392).
        // A Spongify pad throws Harry only when he lands on it from a jump.
        P(-5378, -4765, radius: 10, jump: true, name: "jump onto the valley pad"),
        new Waypoint
        {
            At = new Vector(-5376, -3392, 0), Radius = 4, Name = "bounce across the abyss",
            DoneWhen = (_, h) => h.Location.Y > -3700f && h.Physics == EPhysics.PHYS_Walking,
        },
        P(-5376, -3300, radius: 24, name: "land beyond the abyss"),
        P(-5376, -3050, radius: 24, name: "the valley north of the abyss"),
    };
}
