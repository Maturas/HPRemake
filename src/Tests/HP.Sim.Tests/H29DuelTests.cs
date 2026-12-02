using System.Globalization;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.9 duels (agent hp2duel; docs/milestones/H2.9.md §6): Duellist AI, Harry's duel mode, duel spells, the won/lost cut
/// scenes. Golden h2_9 duel01 (tools/reflauncher2/scripts/h2/duel01.txt): Duel01 loaded directly.
/// </summary>
public class H29DuelTests
{
    readonly ITestOutputHelper _o;
    public H29DuelTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Replays launcher script <paramref name="name"/> on Duel01 (loaded directly, as the launcher's -map) and returns the
    /// first frame of each change of the watched values as "key=value" → frame.
    /// </summary>
    internal Dictionary<string, int> SimRun(string name, int to, string map = "Duel01", Action<H22FlowTests.Run, int> each = null, List<(int f, string k, string v)> all = null)
    {
        var sc = LauncherScript.Load(name);
        var first = new Dictionary<string, int>();
        var last = new Dictionary<string, string>();
        long lastDraws = 0;
        var randBy = new Dictionary<string, int>();
        H24TransitionTests.Leg(map, null, 0, to, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var d = run.World.Actors.OfType<Duellist>().FirstOrDefault();
            var vals = new List<(string k, string v)>
            {
                ("Harry0.@State", h.GetStateName().ToString()),
                ("Harry0.bInDuelingMode", h.bInDuelingMode ? "True" : "False"),
                ("Harry0.bDuelIsOver", h.bDuelIsOver ? "True" : "False"),
                ("Harry0.CurrentDuelSpell", h.CurrentDuelSpell.ToString(CultureInfo.InvariantCulture)),
                ("Harry0.Health", h.GetHealthCount().ToString(CultureInfo.InvariantCulture)),
            };
            if (h.HarryAnimChannel != null) vals.Add(("cHarryAnimChannel.@State", h.HarryAnimChannel.GetStateName().ToString()));
            if (d != null)
            {
                vals.Add(("Duellist0.@State", d.GetStateName().ToString()));
                vals.Add(("Duellist0.Health", d.Health.ToString(CultureInfo.InvariantCulture)));
                if (d.DuellistAnimChannel != null) vals.Add(("cAnimChannel.@State", d.DuellistAnimChannel.GetStateName().ToString()));
            }
            if (Environment.GetEnvironmentVariable("H29_CUT") != null)
                foreach (var cs in run.World.Actors.OfType<CutScript>())
                    vals.Add(($"{cs.ObjectName}.lastCommand", cs.lastCommand ?? ""));
            if (Environment.GetEnvironmentVariable("H29_RAND") != null)
            {
                long n = run.World.Random.Draws;
                if (n != lastDraws) _o.WriteLine($"rand {f} {n - lastDraws} {string.Join(",", randBy.Select(k => k.Key + "=" + k.Value))}");
                lastDraws = n;
                randBy.Clear();
                run.World.Random.Observer ??= () =>
                {
                    var st = new System.Diagnostics.StackTrace(2, false).GetFrames();
                    var m = st.Select(x => x.GetMethod()).FirstOrDefault(x => x?.DeclaringType?.Namespace?.StartsWith("HP.Game") == true);
                    string key = m == null ? "?" : m.DeclaringType.Name + "." + m.Name;
                    randBy[key] = randBy.TryGetValue(key, out var c) ? c + 1 : 1;
                };
            }
            if (Environment.GetEnvironmentVariable("H29_POS") != null && f % 20 == 0 && d != null)
                _o.WriteLine(FormattableString.Invariant($"{f,5} harry {h.Location} yaw {h.Rotation.Yaw} | duellist {d.Location} state {d.GetStateName()} charge {(d.Weapon as baseWand)?.ChargingLevel():0.00}"));
            foreach (var (k, v) in vals)
            {
                if (last.TryGetValue(k, out var o) && o == v) continue;
                bool init = !last.ContainsKey(k);
                last[k] = v;
                if (!init) first.TryAdd($"{k}={v}", f);
                if (!init) all?.Add((f, k, v));
                if (!init) _o.WriteLine($"{f,5} {k} = {v}");
            }
            each?.Invoke(run, f);
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        foreach (var s in sc.Skipped) _o.WriteLine("skipped " + s);
        return first;
    }

    /// <summary>
    /// Sim: the duel01 script - the level-load scene's DuelTrigger starts the duel (Harry in duel mode, Duellist0
    /// stateStartDuel), the opponent patrols/casts/shields, both lose health, key 2 selects Mimblewimble, the duel ends
    /// (the sim's random course: Harry wins at 2056; the original's, golden duel01: he loses at 1028): duel mode off. No
    /// duel stub is reached.
    /// </summary>
    [SkippableFact]
    public void Duel01RunsToTheEnd()
    {
        HP.Game.HP2.Unported.Reset();
        var sim = SimRun("duel01", 2200);
        Assert.True(sim.ContainsKey("Harry0.bInDuelingMode=True"), "duel mode");
        Assert.True(sim.ContainsKey("Duellist0.@State=stateStartDuel"));
        Assert.True(sim.ContainsKey("Duellist0.@State=stateShot") && sim.ContainsKey("Duellist0.@State=stateDefence"));
        Assert.True(sim.ContainsKey("Harry0.CurrentDuelSpell=1"));
        Assert.True(sim.Keys.Any(k => k.StartsWith("Duellist0.Health=")), "opponent hit");
        Assert.True(sim.ContainsKey("Harry0.bDuelIsOver=True") && sim.ContainsKey("Harry0.bInDuelingMode=False"));
        var stubs = HP.Game.HP2.Unported.Calls().Where(k => k.Key.Contains("Duel") || k.Key.Contains("cAnimChannel") || k.Key.Contains("SpellSelector")).ToList();
        Assert.Empty(stubs);
    }

    /// <summary>
    /// The golden's first frame of each change (after <paramref name="from"/>, up to <paramref name="to"/>) of the keys
    /// SimRun observes: harry → Harry0 (state, duel flags, StatusItemHealth count), the anim channels by class, Duellist0.
    /// </summary>
    internal static Dictionary<string, int> GoldenRun(string name, int from, int to, List<(int f, string k, string v)> all = null)
    {
        var gold = new Dictionary<string, int>();
        var last = new Dictionary<string, string>();
        foreach (var e in H23WillowTests.Events("h2_9", name))
        {
            if (e.f <= from || e.f > to) continue;
            string k = e.cls switch
            {
                "harry" when e.key is "@State" or "bInDuelingMode" or "bDuelIsOver" or "CurrentDuelSpell" => "Harry0." + e.key,
                "StatusItemHealth" when e.key == "nCount" => "Harry0.Health",
                "cHarryAnimChannel" when e.key == "@State" => "cHarryAnimChannel.@State",
                "cAnimChannel" when e.key == "@State" => "cAnimChannel.@State",
                "Duellist" when e.key is "@State" or "Health" => "Duellist0." + e.key,
                _ => null,
            };
            if (k == null || (last.TryGetValue(k, out var o) && o == e.v)) continue;
            last[k] = e.v;
            gold.TryAdd($"{k}={e.v}", e.f);
            all?.Add((e.f, k, e.v));
        }
        return gold;
    }

    /// <summary>Frames from each change of <paramref name="key"/> to <paramref name="a"/> until its next change to
    /// <paramref name="b"/> (e.g. the cast animation's stateCast → stateIdle; null: to any next change).</summary>
    static List<int> Spans(List<(int f, string k, string v)> all, string key, string a, string b)
    {
        var r = new List<int>();
        int start = -1;
        foreach (var (f, k, v) in all)
        {
            if (k != key) continue;
            if (start >= 0 && (b == null || v == b)) { r.Add(f - start); start = -1; if (v == a) start = f; }
            else if (v == a) start = f;
            else start = -1;   // interrupted (hit, defence): not a full span
        }
        return r;
    }

    /// <summary>
    /// Golden duel01 (h2_9): the level-load scene's DuelTrigger turns duel mode on at 334 (Duellist0 stateStartDuel); the
    /// Intellect-0 opponent strafes, casts Rictusempra/Mimblewimble; Harry's casts are cut short by its hits (health 75,
    /// 70, 45, 20) and he loses at 1028: the lost cut scene (duel mode off, health back, the opponent's health 0), Harry
    /// walks 29 frames, turns, DoingCutAnimate 153 frames after the loss.
    /// Compared exactly: everything up to stateStartDuel's end (454, a state change in the same frame), the opponent's cast
    /// animation (stateCast → stateIdle 65 frames each) and the lost scene relative to the loss frame. Every opponent
    /// decision after 454 draws from the random stream (patrol Rand(5), StartCharging Rand(2), Mimblewimble's coin flip),
    /// which the sim does not reproduce yet (H2.5 open item: the level-load draws and the eye-blink timing differ), so
    /// those milestones are listed, and only their presence in the sim's duel (run to its end) is required.
    /// </summary>
    [SkippableFact]
    public void Duel01MatchesGolden()
    {
        const int to = 1500, startDuelEnd = 454;
        var goldAll = new List<(int f, string k, string v)>();
        var gold = GoldenRun("duel01", 1, to, goldAll);
        int gl = gold["Harry0.bDuelIsOver=True"];
        HP.Game.HP2.Unported.Reset();
        var simAll = new List<(int f, string k, string v)>();
        // the golden's losing hit, forced in the sim before tick gl (its own duel takes another random course): the rest
        // of harry.HandleSpellDuelRictusempra (all health gone, CheckIfHarryLostDuel)
        var sim = SimRun("duel01", to, all: simAll, each: (run, f) =>
        {
            if (f != gl - 1) return;
            var h = (harry)run.Host.PawnOf(0);
            Assert.False(h.bDuelIsOver, "the sim's duel ended before the golden's");
            h.AddHealth(-h.GetHealthCount());
            h.CheckIfHarryLostDuel();
        });
        foreach (var kv in gold.OrderBy(k => k.Value))
        {
            int s = sim.TryGetValue(kv.Key, out var sf) ? sf : -1;
            _o.WriteLine($"{kv.Key,-56} golden {kv.Value,5}  sim {s,5}  {(s < 0 ? "MISSING" : (s - kv.Value).ToString("+0;-0;0"))}{(kv.Value > startDuelEnd ? "  (random)" : "")}");
        }
        Assert.True(gold.ContainsKey("Harry0.bInDuelingMode=True"), "golden: no duel");
        // deterministic part: the level-load scene and the duel start, exact
        foreach (var kv in gold.Where(k => k.Value < startDuelEnd))
        {
            Assert.True(sim.TryGetValue(kv.Key, out var s), kv.Key + " missing in the sim");
            Assert.Equal(kv.Value, s);
        }
        Assert.Contains(simAll, c => c.f == startDuelEnd && c.k == "Duellist0.@State");   // stateStartDuel's 2 s
        // the opponent's cast animation
        var gc = Spans(goldAll, "cAnimChannel.@State", "stateCast", "stateIdle");
        var sc = Spans(simAll, "cAnimChannel.@State", "stateCast", "stateIdle");
        _o.WriteLine($"cast spans golden {string.Join(",", gc)} sim {string.Join(",", sc)} (shorter: cut by DoCharging when Harry's spell heads its way)");
        Assert.NotEmpty(gc);
        Assert.All(gc, n => Assert.Equal(gc[0], n));
        Assert.Contains(gc[0], sc);
        Assert.All(sc, n => Assert.True(n <= gc[0]));
        // Harry's hit reactions: the channel's next change after the react state (idle, or a cast started in that frame;
        // shorter when a press interrupts it: StartAiming does not wait for the reaction, as the original)
        foreach (var react in new[] { "stateReactRictusempra", "stateReactMimbleWimble" })
        {
            var gr = Spans(goldAll, "cHarryAnimChannel.@State", react, null);
            var sr = Spans(simAll, "cHarryAnimChannel.@State", react, null);
            _o.WriteLine($"{react} spans golden {string.Join(",", gr)} sim {string.Join(",", sr)}");
            Assert.NotEmpty(gr);
            Assert.All(sr, n => Assert.True(n <= gr.Max()));
        }
        Assert.Contains(Spans(goldAll, "cHarryAnimChannel.@State", "stateReactMimbleWimble", null)[0], Spans(simAll, "cHarryAnimChannel.@State", "stateReactMimbleWimble", null));
        // the lost scene (120000Duel01HarryLoses) from the losing hit on: every change exact
        foreach (var (f, k, v) in goldAll.Where(c => c.f >= gl))
        {
            var s = simAll.FirstOrDefault(c => c.f >= gl && c.k == k && c.v == v);
            _o.WriteLine($"lost scene {k}={v}: golden {f}, sim {s.f}");
            Assert.Equal(f, s.f);
        }
        // random-dependent: the golden's states (not health values) occur in the sim's duel too
        foreach (var kv in gold.Where(k => k.Value >= startDuelEnd && k.Value < gl && k.Key.Contains("@State")))
            Assert.True(sim.ContainsKey(kv.Key), kv.Key + " never reached in the sim's duel");
    }

    /// <summary>Diagnostics: the duel01 script on the sim, every change printed (no assertion).</summary>
    [SkippableFact]
    public void ExploreDuel()
    {
        HP.Game.HP2.Unported.Reset();
        var sim = SimRun(Environment.GetEnvironmentVariable("H29_SCRIPT") ?? "duel01", int.Parse(Environment.GetEnvironmentVariable("H29_TO") ?? "3000"));
        foreach (var u in HP.Game.HP2.Unported.Calls().OrderByDescending(k => k.Value).Take(30)) _o.WriteLine($"unported {u.Key} ×{u.Value}");
    }
}

/// <summary>
/// H2.9 Snape's potion lesson (Entryhall_hub, GSTATE040; golden h2_9 hub_potionlesson): Hermione leads Harry
/// (CutCommand_LeadActor) to the dungeon, 04040PotionIntro, the chest, the cauldron, 04050PotionTeach, mixing.
/// </summary>
public class H29LessonTests
{
    readonly ITestOutputHelper _o;
    public H29LessonTests(ITestOutputHelper o) { _o = o; }

    const int PickupFrame = 6950;

    internal static readonly Dictionary<string, object> LessonStart =new() { ["CurrentGameState"] = "GSTATE040", ["PreviousLevelName"] = "Grandstaircase_hub" };

    /// <summary>The chain (Transition 40 → Entryhall_hub 1394) with the launcher script; "key=value" → first frame.</summary>
    internal Dictionary<string, int> SimRun(string name, int to, Action<H22FlowTests.Run, int> each = null)
    {
        var sc = LauncherScript.Load(name);
        var t = H24TransitionTests.Leg("Transition", LessonStart, 40, 1500, null);
        Assert.Equal(1394, t.Ticks);
        var travel = Hp2LevelFlow.CaptureTravel((PlayerPawn)t.Host.PawnOf(0), H22FlowTests.Registry(TestData.RequireHP2()));
        var first = new Dictionary<string, int>();
        var last = new Dictionary<string, string>();
        var eh = H24TransitionTests.Leg("Entryhall_hub", travel, 1394, to, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var her = run.World.Actors.OfType<Hermione>().FirstOrDefault();
            var vals = new List<(string k, string v)>
            {
                ("Harry0.@State", h.GetStateName().ToString()),
                ("Harry0.CurrentGameState", h.CurrentGameState ?? ""),
                ("StatusItemWiggenwell.nCount", h.managerStatus.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell)).nCount.ToString(CultureInfo.InvariantCulture)),
                ("StatusItemWiggenBark.nCount", h.managerStatus.GetStatusItem(typeof(StatusGroupPotionIngr), typeof(StatusItemWiggenBark)).nCount.ToString(CultureInfo.InvariantCulture)),
                ("StatusItemFlobberMucus.nCount", h.managerStatus.GetStatusItem(typeof(StatusGroupPotionIngr), typeof(StatusItemFlobberMucus)).nCount.ToString(CultureInfo.InvariantCulture)),
            };
            if (h.HarryAnimChannel != null) vals.Add(("cHarryAnimChannel.@State", h.HarryAnimChannel.GetStateName().ToString()));
            foreach (var g in run.World.Actors.OfType<GenericSpawner>()) vals.Add(($"{g.ObjectName}.@State", g.GetStateName().ToString()));
            foreach (var p in run.World.Actors.OfType<PotionIngredients>()) vals.Add(($"{p.ObjectName}.@State", p.GetStateName().ToString()));
            if (her != null) vals.Add(("Hermione0.@State", her.GetStateName().ToString()));
            foreach (var c in run.World.Actors.OfType<CutScene>())
                vals.Add(($"{c.ObjectName}.@State", c.GetStateName().ToString()));
            foreach (var c in run.World.Actors.OfType<CauldronMixing>().Where(c => c.ObjectName.ToString() == "CauldronMixing0"))
            {
                vals.Add(("CauldronMixing0.@State", c.GetStateName().ToString()));
                vals.Add(("CauldronMixing0.bMixingEnabled", c.bMixingEnabled ? "True" : "False"));
            }
            if (Environment.GetEnvironmentVariable("H29_POS") != null && f % 30 == 0)
                _o.WriteLine(FormattableString.Invariant($"{f,5} harry {h.Location} yaw {h.Rotation.Yaw} {h.GetStateName()} | hermione {her?.Location} {her?.GetStateName()} navP {her?.navP?.ObjectName}"));
            foreach (var (k, v) in vals)
            {
                if (last.TryGetValue(k, out var o) && o == v) continue;
                bool init = !last.ContainsKey(k);
                last[k] = v;
                if (!init) first.TryAdd($"{k}={v}", f);
                if (!init) _o.WriteLine($"{f,5} {k} = {v}");
            }
            each?.Invoke(run, f);
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) =>
        {
            sc.Before(run, f);
            // Test adaptation (not the script): the chest's ingredients bounce to random-dependent spots (the random stream,
            // H2.5 open item), so at the script's pickup teleport (6950) and 10 frames later Harry is put onto whichever
            // ingredient still lies in the sim instead of the original's spot.
            if (name == "hub_potionlesson" && (f == PickupFrame || f == PickupFrame + 10))
            {
                var h = (harry)run.Host.PawnOf(0);
                var p = run.World.Actors.OfType<PotionIngredients>().FirstOrDefault(i => !i.bDeleteMe && i.GetStateName().ToString() == "BounceIntoPlace");
                if (p != null) H23WillowTests.Teleport(h, p.Location.X, p.Location.Y, h.Location.Z, h.Rotation.Yaw);
            }
        });
        foreach (var e in CutDiagnostics.Errors(eh.World).Take(20)) _o.WriteLine("CutError " + e);
        foreach (var s in sc.Skipped) _o.WriteLine("skipped " + s);
        return first;
    }

    /// <summary>
    /// Sim (no golden yet): 04020GoToPotions' LeadActor - control at 1898 as golden hub_transition_b; Hermione leads
    /// (stateLeadingActor 1868), waits at wait points while Harry is far; with Harry teleported ahead (1950) she walks
    /// on to HermToPotionsEnd and stays there (stateLeadingActorPause, bLeadActorDone).
    /// </summary>
    [SkippableFact]
    public void HermioneLeadsToPotions()
    {
        HP.Game.HP2.Unported.Reset();
        Hermione her = null;
        var sim = SimRun("hub_potionlesson", 4000, (run, f) => her ??= run.World.Actors.OfType<Hermione>().FirstOrDefault());
        Assert.Equal(1898, sim["Harry0.@State=PlayerWalking"]);
        Assert.Equal(1868, sim["Hermione0.@State=stateLeadingActor"]);
        Assert.True(her.bLeadActorDone);
        Assert.Equal("PatrolPoint27", her.LastNavP.ObjectName.ToString());
        Assert.DoesNotContain(HP.Game.HP2.Unported.Calls(), k => k.Key.Contains("LeadActor") || k.Key.Contains("SetOnPatrolPointPath"));
    }

    /// <summary>
    /// Golden hub_potionlesson (h2_9): 04020GoToPotions' lead, 04040PotionIntro (3650–6110), Alohomora on the chest
    /// (6347), ChestDone2 enabling the cauldron (6556), the mucus picked up (6968), the walk into CauldronMixing0 → Mixing +
    /// 04050PotionTeach (7236; one Wiggenweld 7383), 04070FollowVoice (10355) → GSTATE045 (12509). Every recorded change
    /// of Harry's state and game state, the cut scenes, the cauldron, Hermione, Harry's anim channel and the ingredient /
    /// potion counters after the arrival (1394) is compared with the sim, within 2 frames. Not compared: the bark's
    /// pickup (the ingredients bounce to random-dependent spots: the bark lands on Harry, 6668 in the original; the sim's
    /// test adaptation puts him on its own ingredients at 6950) and the crowd's scenes (CutScene22+, random students).
    /// </summary>
    [SkippableFact]
    public void PotionLessonMatchesGolden()
    {
        const int from = 1394, to = 12560;
        var gold = new Dictionary<string, int>();
        var last = new Dictionary<string, string>();
        foreach (var e in H23WillowTests.Events("h2_9", "hub_potionlesson"))
        {
            if (e.f > to) continue;
            string k = e.cls switch
            {
                "harry" when e.key is "@State" or "CurrentGameState" => "Harry0." + e.key,
                "Hermione" when e.key == "@State" => "Hermione0.@State",
                "StatusItemWiggenBark" or "StatusItemFlobberMucus" or "StatusItemWiggenwell" when e.key == "nCount" => $"{e.cls}.nCount",
                "cHarryAnimChannel" when e.key == "@State" => "cHarryAnimChannel.@State",
                "CauldronMixing" when e.actor == "CauldronMixing0" && e.key is "@State" or "bMixingEnabled" => "CauldronMixing0." + e.key,
                "CutScene" when e.key == "@State" && int.TryParse(e.actor.Substring(8), out var n) && n < 22 => e.actor + ".@State",
                _ => null,
            };
            if (k == null || (last.TryGetValue(k, out var o) && o == e.v)) continue;
            last[k] = e.v;
            if (e.f > from) gold.TryAdd($"{k}={e.v}", e.f);
        }
        HP.Game.HP2.Unported.Reset();
        var sim = SimRun("hub_potionlesson", to);
        int matched = 0;
        var skip = new HashSet<string> { "StatusItemWiggenBark.nCount=1" };
        foreach (var kv in gold.OrderBy(k => k.Value))
        {
            int s = sim.TryGetValue(kv.Key, out var sf) ? sf : -1;
            if (s >= 0 && Math.Abs(s - kv.Value) <= 2) matched++;
            _o.WriteLine($"{kv.Key,-48} golden {kv.Value,5}  sim {s,5}  {(s < 0 ? "MISSING" : (s - kv.Value).ToString("+0;-0;0"))}{(skip.Contains(kv.Key) ? "  (random, not compared)" : "")}");
        }
        _o.WriteLine($"{matched}/{gold.Count} within 2 frames");
        Assert.Equal(12509, gold["Harry0.CurrentGameState=GSTATE045"]);
        foreach (var kv in gold.Where(k => !skip.Contains(k.Key)))
        {
            Assert.True(sim.TryGetValue(kv.Key, out var s), kv.Key + " missing in the sim");
            Assert.True(Math.Abs(s - kv.Value) <= 2, $"{kv.Key}: golden {kv.Value}, sim {s}");
        }
    }

    /// <summary>Diagnostics: the hub_potionlesson script on the sim (no assertion).</summary>
    [SkippableFact]
    public void ExploreLesson()
    {
        HP.Game.HP2.Unported.Reset();
        SimRun("hub_potionlesson", int.Parse(Environment.GetEnvironmentVariable("H29_TO") ?? "6000"));
        foreach (var u in HP.Game.HP2.Unported.Calls().OrderByDescending(k => k.Value).Take(30)) _o.WriteLine($"unported {u.Key} ×{u.Value}");
    }
}
