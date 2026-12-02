using System.Globalization;
using System.Text.RegularExpressions;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Compares one M3 recording with its replay (inputs only) tick by tick: per-actor state from the trace CSV, sounds,
/// spawns/destroys and watched values from the event log (docs/specs/hp1-tut1-traces.md §3 acceptance rule).
/// </summary>
public sealed class M3Golden
{
    public sealed class ActorStats
    {
        public string Name = "";
        public int Frames, StateMismatch, AnimMismatch, PhysMismatch, YawMismatch;
        public float MaxLoc;
        public int MaxLocFrame = -1, FirstStateMismatch = -1, FirstAnimMismatch = -1, FirstYawMismatch = -1;
        public string FirstNote = "";
        public override string ToString() =>
            $"{Name,-20} n={Frames,4} loc max {MaxLoc,10:G4} @{MaxLocFrame} | yaw≠ {YawMismatch} (1st @{FirstYawMismatch}) state≠ {StateMismatch} (1st @{FirstStateMismatch}) anim≠ {AnimMismatch} (1st @{FirstAnimMismatch}) phys≠ {PhysMismatch} {FirstNote}";
    }

    public readonly Dictionary<string, ActorStats> Actors = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<string> SoundMismatches = new(), SpawnMismatches = new(), WatchMismatches = new();
    public int Sounds, SoundsExact, SoundsSet, Spawns, Watches;
    /// <summary>First ChangeLevel request of the replay (CutScene CHANGELEVEL → Custom event "ChangeLevel:&lt;url&gt;").</summary>
    public int LevelChangeFrame = -1;
    public string LevelChangeUrl;
    /// <summary>End the replay at the level change (the next level is not simulated).</summary>
    public bool StopAtLevelChange = true;
    /// <summary>Location error of a compared actor at a frame (for windows narrower than the whole trace).</summary>
    public readonly Dictionary<(string, int), float> LocErr = new();

    // Sounds chosen by the engine RNG (FRand/Rand in the script): compared by set (as M3SoundTraceTests).
    static readonly Regex RandomSet = new(@"(HAR_foot_[a-z]+|Har_Emotes\.landing|Har_inc\.[A-Za-z]+)\d*(_[a-z0-9]+)?$", RegexOptions.IgnoreCase);
    static string SetOf(string s)
    {
        var m = RandomSet.Match(s);
        if (!m.Success) return s;
        var head = s.Substring(0, m.Index);
        var tail = Regex.Replace(m.Value, @"[0-9_].*$", "");
        return head + tail;
    }

    /// <summary>Watched value getters: (actor, key) → value as the launcher prints it.</summary>
    public readonly List<(string Actor, string Key, Func<World, string> Get)> Watch = new();

    public static M3Golden Run(string name, string[] compareActors, Func<string, bool> skipSpawn, ITestOutputHelper log,
        string cutScene = "CutScene0", Action<M3Golden> configure = null, Func<string, bool> rngTimedSound = null, int eventsFrom = -1)
    {
        var g = new M3Golden();
        g.AddDefaultWatches(cutScene);
        configure?.Invoke(g);
        var p = new M3Player(name);
        var ev = M3Events.Load(name);
        int from = eventsFrom > 0 ? eventsFrom : p.Script.TraceFrom;
        var levelChanges = new List<(int Frame, string Url)>();

        // Trace rows by frame and actor.
        var lines = File.ReadAllLines(Path.Combine(M3Script.Dir, name + ".csv"));
        var head = TraceFile.SplitCsv(lines[0]);
        int C(string c) => head.IndexOf(c);
        int cLoc = C("Location.X"), cYaw = C("Rotation.Yaw"), cState = C("@State"), cAnim = C("AnimSequence"), cPhys = C("Physics");
        var rows = new Dictionary<(int, string), List<string>>();
        foreach (var l in lines.Skip(1))
        {
            if (l.Length == 0) continue;
            var f = TraceFile.SplitCsv(l);
            rows[(int.Parse(f[0], CultureInfo.InvariantCulture), f[3])] = f;
        }
        static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        var simSounds = new List<(int Frame, SimEvent E)>();
        var simSpawn = new List<(int Frame, string Kind, string Actor)>();
        var known = new HashSet<Actor>(p.World.Actors);
        var watchVal = new Dictionary<(string, string), string>();
        var simWatch = new List<(int Frame, string Actor, string Key, string Value)>();
        while (p.Step())
        {
            int k = p.Tick;
            var w = p.World;
            foreach (var e in w.Events)
            {
                if (e.Kind == SimEventKind.PlaySound) simSounds.Add((k, e));
                else if (e.Kind == SimEventKind.Custom && e.Asset != null && e.Asset.StartsWith("ChangeLevel:")) levelChanges.Add((k, e.Asset.Substring(12)));
            }
            foreach (var a in w.Actors)
                if (known.Add(a) && !(a is HP.Game.HP1.Engine.ParticleFX)) simSpawn.Add((k, "spawn", a.ObjectName.Text));
            foreach (var a in known.ToList())
                if (a.bDeleteMe || !w.Actors.Contains(a))
                {
                    known.Remove(a);
                    if (!(a is HP.Game.HP1.Engine.ParticleFX)) simSpawn.Add((k, "destroy", a.ObjectName.Text));
                }
            foreach (var (actor, key, get) in g.Watch)
            {
                string v;
                try { v = get(w); } catch (NullReferenceException) { v = null; }
                if (v == null) continue;
                if (!watchVal.TryGetValue((actor, key), out var old) || old != v)
                {
                    watchVal[(actor, key)] = v;
                    if (k >= from) simWatch.Add((k, actor, key, v));
                }
            }
            if (levelChanges.Count > 0 && g.LevelChangeFrame < 0) { g.LevelChangeFrame = levelChanges[0].Frame; g.LevelChangeUrl = levelChanges[0].Url; if (g.StopAtLevelChange) break; }
            if (k < Math.Max(from, p.Script.TraceFrom)) continue;
            foreach (var an in compareActors)
            {
                var a = w.FindActor(an);
                if (!rows.TryGetValue((k, an), out var r) || a == null || a.bDeleteMe) continue;
                if (!g.Actors.TryGetValue(an, out var st)) g.Actors[an] = st = new ActorStats { Name = an };
                st.Frames++;
                var d = a.Location - new Vector(F(r[cLoc]), F(r[cLoc + 1]), F(r[cLoc + 2]));
                float e = Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z)));
                g.LocErr[(an, k)] = e;
                if (e > st.MaxLoc) { st.MaxLoc = e; st.MaxLocFrame = k; }
                if ((a.Rotation.Yaw & 0xffff) != (int.Parse(r[cYaw], CultureInfo.InvariantCulture) & 0xffff))
                {
                    st.YawMismatch++;
                    if (st.FirstYawMismatch < 0) { st.FirstYawMismatch = k; st.FirstNote += $"[yaw sim {a.Rotation.Yaw} orig {r[cYaw]}]"; }
                }
                if (!string.Equals(a.GetStateName().Text, r[cState], StringComparison.OrdinalIgnoreCase) && !(a.GetStateName().IsNone && r[cState] == "None"))
                {
                    st.StateMismatch++;
                    if (st.FirstStateMismatch < 0) { st.FirstStateMismatch = k; st.FirstNote += $"[state sim {a.GetStateName()} orig {r[cState]}]"; }
                }
                if (!string.Equals(a.AnimSequence.IsNone ? "None" : a.AnimSequence.Text, r[cAnim], StringComparison.OrdinalIgnoreCase))
                {
                    st.AnimMismatch++;
                    if (st.FirstAnimMismatch < 0) { st.FirstAnimMismatch = k; st.FirstNote += $"[anim sim {a.AnimSequence} orig {r[cAnim]}]"; }
                }
                if (a.Physics.ToString() != r[cPhys]) st.PhysMismatch++;
            }
        }

        // Sounds: every original playsound (from the first traced frame; None and HUD-drawn sounds skipped) must be a
        // simulation PlaySound of the same actor, path, slot on the same tick; RNG-chosen variants by set.
        rngTimedSound ??= _ => false;
        var orig = ev.Rows.Where(r => r.Kind == "playsound" && r.Frame >= from && r.Key != "None" && !r.Actor.StartsWith("gen_", StringComparison.OrdinalIgnoreCase)
                                      && !r.Value.Contains("fn=HPBase.baseHud.") && !rngTimedSound(r.Key)).ToList();
        var got = simSounds.Where(s => s.Frame >= from && !(s.E.Source?.ObjectName.Text ?? "").StartsWith("gen_", StringComparison.OrdinalIgnoreCase)
                                      && !rngTimedSound(s.E.Asset ?? "")).ToList();
        var used = new bool[got.Count];
        foreach (var o in orig)
        {
            var m = Regex.Match(o.Value, @"slot=(\S+)");
            int slot = m.Success && m.Groups[1].Value != "default" ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : SoundSlot.Misc;
            g.Sounds++;
            int best = -1; bool exact = false;
            for (int i = 0; i < got.Count; i++)
            {
                if (used[i] || got[i].Frame != o.Frame || got[i].E.Slot != slot || !string.Equals(got[i].E.Source?.ObjectName.Text, o.Actor, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(got[i].E.Asset, o.Key, StringComparison.OrdinalIgnoreCase)) { best = i; exact = true; break; }
                if (best < 0 && string.Equals(SetOf(got[i].E.Asset ?? ""), SetOf(o.Key), StringComparison.OrdinalIgnoreCase)) best = i;
            }
            if (best < 0) { g.SoundMismatches.Add($"missing f{o.Frame} {o.Actor} {o.Key} slot={slot}"); continue; }
            used[best] = true;
            if (exact) g.SoundsExact++; else g.SoundsSet++;
        }
        for (int i = 0; i < got.Count; i++)
            if (!used[i] && !string.IsNullOrEmpty(got[i].E.Asset))
                g.SoundMismatches.Add($"extra f{got[i].Frame} {got[i].E.Source?.ObjectName} {got[i].E.Asset} slot={got[i].E.Slot}");

        // Spawns/destroys (not particle systems; the original does not log FX destroys) on the same tick.
        var origSpawn = ev.Rows.Where(r => (r.Kind == "spawn" || r.Kind == "destroy") && r.Frame >= from).ToList();
        var simSp = simSpawn.Where(s => s.Frame >= from).ToList();
        var fxNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in p.World.Actors) if (a is HP.Game.HP1.Engine.ParticleFX) fxNames.Add(a.ObjectName.Text);
        var simUsed = new bool[simSp.Count];
        foreach (var o in origSpawn)
        {
            if (skipSpawn(o.Kind + " " + o.Actor) || IsHudItem(o.Actor)) continue;
            int i = simSp.FindIndex(s => s.Kind == o.Kind && string.Equals(s.Actor, o.Actor, StringComparison.OrdinalIgnoreCase));
            if (i < 0)
            {
                // A particle system has no counterpart in simSp (filtered): the original's spawn row of an FX class.
                if (IsFxName(o.Actor) || IsFxClass(o.Class)) continue;
                g.SpawnMismatches.Add($"missing {o.Kind} f{o.Frame} {o.Actor}");
                continue;
            }
            g.Spawns++;
            simUsed[i] = true;
            if (simSp[i].Frame != o.Frame) g.SpawnMismatches.Add($"{o.Kind} {o.Actor}: original f{o.Frame}, simulation f{simSp[i].Frame}");
        }
        for (int i = 0; i < simSp.Count; i++)
            if (!simUsed[i] && !skipSpawn(simSp[i].Kind + " " + simSp[i].Actor) && !IsHudItem(simSp[i].Actor) && !simSp[i].Actor.StartsWith("gen_", StringComparison.OrdinalIgnoreCase)
                && !simSp[i].Actor.StartsWith("ActorShadow", StringComparison.OrdinalIgnoreCase))
                g.SpawnMismatches.Add($"extra {simSp[i].Kind} f{simSp[i].Frame} {simSp[i].Actor}");

        // Watched values: each change of a watched key on the same tick with the same value.
        foreach (var (actor, key, _) in g.Watch)
        {
            var oc = ev.Rows.Where(r => r.Kind == "set" && r.Frame > from && string.Equals(r.Actor, actor, StringComparison.OrdinalIgnoreCase) && r.Key == key)
                .Select(r => (r.Frame, Norm(r.Value))).ToList();
            var sc = simWatch.Where(s => s.Frame > from && s.Actor == actor && s.Key == key).Select(s => (s.Frame, Norm(s.Value))).ToList();
            g.Watches += oc.Count;
            if (!oc.SequenceEqual(sc))
                g.WatchMismatches.Add($"{actor}.{key}: original [{string.Join(" ", oc.Select(x => x.Item1 + "=" + x.Item2))}] simulation [{string.Join(" ", sc.Select(x => x.Item1 + "=" + x.Item2))}]");
        }

        foreach (var s in g.Actors.Values) log?.WriteLine(s.ToString());
        log?.WriteLine($"sounds {g.Sounds}: exact {g.SoundsExact}, set {g.SoundsSet}; spawns/destroys {g.Spawns}; watched changes {g.Watches}");
        foreach (var s in g.SoundMismatches) log?.WriteLine("  sound " + s);
        foreach (var s in g.SpawnMismatches) log?.WriteLine("  spawn " + s);
        foreach (var s in g.WatchMismatches) log?.WriteLine("  watch " + s);
        return g;
    }

    // The HUD's counter items: spawned on the HUD's first tick here, while drawing in the original (hp1-magic.md §5).
    static bool IsHudItem(string n) => Regex.IsMatch(n, @"HudItem\d+$", RegexOptions.IgnoreCase);

    static readonly HP.Sim.Levels.ClassResolver _resolver = HP.Game.HP1.Hp1Classes.CreateResolver();
    static bool IsFxClass(string cls) => _resolver.Find(cls) is Type t && typeof(HP.Game.HP1.Engine.ParticleFX).IsAssignableFrom(t);

    static bool IsFxName(string n) => Regex.IsMatch(n, @"^(Target|TargetGlow|Les_SpellShape|Flip_fly|avifors_hit|Spawn_Flash_1|WizCard\w*)\d+$", RegexOptions.IgnoreCase);

    static string Norm(string v)
    {
        if (v == null) return "";
        // Subtitle text: the original's Localize keeps a line's trailing spaces, Unreal.Formats' IniFile trims them
        // (presentation only; request to the library owner in the report).
        v = v.TrimEnd(' ');
        var m = Regex.Match(v, @"^\w+'(?:[\w]+\.)*([\w]+)'$");     // Class'HPBase.spellFlip' / spellFlip'Lev.spellFlip0'
        return m.Success ? m.Groups[1].Value : v;
    }

    void AddDefaultWatches(string cutScene)
    {
        Watch.Add(("HPHud0", "curIconMessage.valid", w => (w.FindActor("HPHud0") as baseHud)?.curIconMessage.valid.ToString()));
        Watch.Add(("HPHud0", "curIconMessage.message", w => (w.FindActor("HPHud0") as baseHud)?.curIconMessage.Message ?? ""));
        Watch.Add(("harry0", "@State", w => w.FindActor("harry0")?.GetStateName().Text));
        Watch.Add(("harry0", "numBeans", w => ((baseHarry)w.FindActor("harry0")).numBeans.ToString(CultureInfo.InvariantCulture)));
        Watch.Add(("PotCam0", "@State", w => w.FindActor("PotCam0")?.GetStateName().Text));
        Watch.Add(("HPHud0", "bCutSceneMode", w => (w.FindActor("HPHud0") as baseHud)?.bCutSceneMode.ToString()));
        Watch.Add(("baseWand0", "curSpell", w => (w.FindActor("baseWand0") as baseWand)?.curSpell?.Name));
        for (int i = 0; i < 7; i++)
        {
            int c = i;
            Watch.Add((cutScene, $"Cast[{c}].nCurAction", w => (w.FindActor(cutScene) as CutScene)?.Cast[c].nCurAction.ToString(CultureInfo.InvariantCulture)));
        }
    }
}

/// <summary>
/// Lev_Tut1b golden tests (M3 finish, item 1): the recordings tut1b_barrel and tut1b_vase replayed from the map load
/// with their input scripts only (docs/specs/hp1-tut1-traces.md §4.5). Tolerances (spec §3, deviations documented in
/// docs/specs/hp1-magic.md §11): discrete events exact (0 ticks) — sounds (actor, path, slot; RNG-chosen variants by
/// set), spawns/destroys (not particle systems, not the RNG-thrown vase shards' pick-ups), watched values (Harry's
/// state, beans, camera state, cut-scene mode, current spell, CutScene0's line per cast member); Harry and the prop:
/// Location ≤ 0.01 uu, yaw, state, animation and physics exact on every traced tick; the Flipendo projectile ≤ 0.5 uu
/// (its homing aims at the target's mesh box, open item).
/// </summary>
public class M3Tut1bGoldenTests
{
    readonly ITestOutputHelper _o;
    public M3Tut1bGoldenTests(ITestOutputHelper o) { _o = o; }

    static void AssertActor(M3Golden g, string name, float locTol, int yawTicks = 0)
    {
        Assert.True(g.Actors.TryGetValue(name, out var s), name + " not compared");
        Assert.True(s.MaxLoc <= locTol, $"{name}: location error {s.MaxLoc} at {s.MaxLocFrame} > {locTol}");
        Assert.True(s.YawMismatch <= yawTicks, s.ToString());
        Assert.Equal(0, s.StateMismatch);
        Assert.Equal(0, s.AnimMismatch);
        Assert.Equal(0, s.PhysMismatch);
    }

    /// <summary>
    /// tut1b_barrel: Quirrell's intro (capture 4, QUIRRELL_015 37, Quirrel_barrel 528, hand-over 718), turn left,
    /// aim (lock on flipbarrel1 770), cast 805, hit 821 (barrel_roll_loop, patrol at 200 uu/s), lands 978
    /// (chest_landing, atStation), waits for the next spell 979.
    /// </summary>
    [SkippableFact]
    public void BarrelRollsLikeTheOriginal()
    {
        Skip.IfNot(M3Events.Exists("tut1b_barrel"), "m3 trace tut1b_barrel not recorded");
        var g = M3Golden.Run("tut1b_barrel", new[] { "harry0", "flipbarrel1", "spellFlip0", "PotCam0", "Tut1Quirrell0" }, _ => false, _o);
        Assert.Empty(g.SoundMismatches);
        Assert.Empty(g.SpawnMismatches);
        Assert.Empty(g.WatchMismatches);
        // Harry: one tick (16) one yaw unit off: the cut-scene walk's DesiredRotation (rotator(dest − Location)) is
        // −27715 there in the original and −27716 here — FVector::Rotation's truncation boundary (atan2 rounding);
        // the location stays bit-exact. Everything else exact.
        AssertActor(g, "harry0", 0.01f, yawTicks: 1);
        AssertActor(g, "flipbarrel1", 0.01f);
        Assert.True(g.Actors["spellFlip0"].MaxLoc <= 0.5f, "spell " + g.Actors["spellFlip0"]);
    }

    /// <summary>
    /// tut1b_vase: teleport to FlipendoVaseMing3, lock 1200, cast 1235, the vase breaks 1246 (bean, broken base, six
    /// shards), the bean bounces (1284/1322/1340/1348) and rests; Harry walks over the savepoint (1432) and the bean
    /// (1433, numBeans 1); the flying bean leaves the world 1448.
    /// </summary>
    [SkippableFact]
    public void VaseBreaksAndDropsABeanLikeTheOriginal()
    {
        Skip.IfNot(M3Events.Exists("tut1b_vase"), "m3 trace tut1b_vase not recorded");
        // Shards are thrown in Rand/RotRand directions (engine RNG, no parity): Harry picks them up at RNG-dependent ticks.
        var g = M3Golden.Run("tut1b_vase", new[] { "harry0", "spellFlip0", "GreenJellyBean0", "flipbarrel1" },
            s => s.StartsWith("destroy FlipendoVaseBronzeShard", StringComparison.OrdinalIgnoreCase), _o);
        Assert.Empty(g.SoundMismatches);
        Assert.Empty(g.SpawnMismatches);
        Assert.Empty(g.WatchMismatches);
        AssertActor(g, "harry0", 0.01f);
        Assert.True(g.Actors["spellFlip0"].MaxLoc <= 0.5f, "spell " + g.Actors["spellFlip0"]);
        // The bean: falling, bounces, rest and the pick-up flight until it leaves the world.
        Assert.True(g.Actors["GreenJellyBean0"].MaxLoc <= 0.01f, "bean " + g.Actors["GreenJellyBean0"]);
        Assert.Equal(0, g.Actors["GreenJellyBean0"].StateMismatch);
    }
}
