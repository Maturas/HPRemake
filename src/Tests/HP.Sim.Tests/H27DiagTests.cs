using System.Globalization;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// The reference launcher's input script actions replayed on HP.Sim (tools/reflauncher2 scripts: `fN action args`):
/// press/release (LeftMouse = AltFire, Up/Down/Left/Right, RightMouse = jump, Enter = skip), mousehold DX DY (pixels per
/// tick until the next mousehold; the HP2 mapping applies DefUser.ini's MouseX/MouseY Speed 4: InputMapping.Hp2MouseSpeed), teleport X Y Z YAW
/// (FarMoveActor, as the launcher), exec GiveSpell NAME, exec SetGState (ignored: the leg's travel carries it). Other
/// actions are reported and skipped.
/// </summary>
internal sealed class LauncherScript
{
    readonly Dictionary<int, List<string[]>> _at = new();
    public readonly List<string> Skipped = new();
    /// <summary>The header's exitafter (0: none; H2.13).</summary>
    public int ExitAfter;
    /// <summary>The last frame with an action (H2.13).</summary>
    public int LastFrame => _at.Count == 0 ? 0 : _at.Keys.Max();
    readonly HashSet<string> _keys = new();
    DeviceButtons _held;
    float _mx, _my;

    public LauncherScript(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("# exitafter=")) ExitAfter = int.Parse(line.Substring(12));
            if (line.Length == 0 || line[0] != 'f') continue;
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int f = int.Parse(p[0].Substring(1));
            if (!_at.TryGetValue(f, out var l)) _at[f] = l = new List<string[]>();
            l.Add(p.Skip(1).ToArray());
        }
    }

    public static LauncherScript Load(string name) =>
        new(File.ReadAllText(Path.Combine(TestData.RepoRoot, "tools", "reflauncher2", "scripts", File.Exists(Path.Combine(TestData.RepoRoot, "tools", "reflauncher2", "scripts", "h2", name + ".txt")) ? "h2" : "h2x", name + ".txt")));

    static DeviceButtons Button(string k) => k switch
    {
        "LeftMouse" => DeviceButtons.AltFire,
        "RightMouse" => DeviceButtons.Jump,
        "Enter" => DeviceButtons.SkipCutScene,
        "Q" => DeviceButtons.DrinkPotion,   // HP2 DefUser.ini Q=Button bDrinkWiggenwell (H2.9)
        "1" => DeviceButtons.DuelRictusempra,   // HP2 DefUser.ini 1/2/3 duel spells, Space = cycle (H2.9 duels)
        "2" => DeviceButtons.DuelMimblewimble,
        "3" => DeviceButtons.DuelExpelliarmus,
        "Space" => DeviceButtons.DuelCycleSpell,
        _ => 0,
    };

    static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>The actions of frame f that act on the world (before the tick).</summary>
    public void Before(H22FlowTests.Run run, int f)
    {
        if (!_at.TryGetValue(f, out var l)) return;
        foreach (var a in l)
        {
            var h = (harry)run.Host.PawnOf(0);
            switch (a[0])
            {
                case "teleport": H23WillowTests.Teleport(h, F(a[1]), F(a[2]), F(a[3]), a.Length > 4 ? int.Parse(a[4]) : h.Rotation.Yaw); break;
                case "exec" when a[1] == "GiveSpell":
                    h.AddToSpellBook(typeof(harry).Assembly.GetType("HP.Game.HP2.hgame.spell" + a[2], true, true));
                    break;
                case "exec" when a[1] == "SetGState": break;
                // HPConsole's debug counters (H2.9): harry(Viewport.Actor).managerStatus.AddFMucus / AddWBark / AddPotions
                case "exec" when a[1] == "AddFMucus": h.managerStatus.AddFMucus(int.Parse(a[2])); break;
                case "exec" when a[1] == "AddWBark": h.managerStatus.AddWBark(int.Parse(a[2])); break;
                case "exec" when a[1] == "AddPotions": h.managerStatus.AddPotions(int.Parse(a[2])); break;
                case "exec" when a[1] == "AddHealth": h.managerStatus.AddHealth(int.Parse(a[2])); break;
                // H2.10: the console's "set harry bFraserMode True" (harry.TakeDamage then takes no health)
                case "exec" when a[1] == "set" && a.Length > 4 && a[2] == "harry" && a[3] == "bFraserMode": h.bFraserMode = a[4] == "True"; break;
                // H2.10 (hp2boss): the console's "set <Class> <int/float/bool field> <value>" on every actor of that class
                // (UE1 SET: all objects IsA the class, e.g. "set Aragog Health 1")
                case "exec" when a[1] == "set" && a.Length > 4:
                {
                    bool done = false;
                    foreach (var t in run.World.Actors)
                    {
                        if (t == null || t.bDeleteMe) continue;
                        bool isA = false;
                        for (var ty = t.GetType(); ty != null; ty = ty.BaseType) if (ty.Name.Equals(a[2], StringComparison.OrdinalIgnoreCase)) { isA = true; break; }
                        if (!isA) continue;
                        var fld = t.GetType().GetField(a[3], System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase);
                        if (fld == null) break;
                        object v = fld.FieldType == typeof(int) ? int.Parse(a[4]) : fld.FieldType == typeof(float) ? float.Parse(a[4], CultureInfo.InvariantCulture) : fld.FieldType == typeof(bool) ? a[4].Equals("True", StringComparison.OrdinalIgnoreCase) : null;
                        if (v == null) break;
                        fld.SetValue(t, v);
                        done = true;
                    }
                    if (!done) Skipped.Add($"f{f} {string.Join(' ', a)}");
                    break;
                }
                case "callstate" when f <= 40: break;   // the chain's level change (the leg starts in the new map)
                case "callstate" or "call" or "trigger" when a.Length >= 2:
                {
                    // the launcher's script events with Other = EventInstigator = the player (state-dispatched in the sim)
                    string fn = a[0] == "trigger" ? "Trigger" : a.Length > 2 ? a[2] : "";
                    bool any = false;
                    foreach (var t in run.World.Actors)
                    {
                        if (t == null || t.bDeleteMe) continue;
                        bool match = a[1].StartsWith("tag=") ? t.Tag.ToString().Equals(a[1].Substring(4), StringComparison.OrdinalIgnoreCase)
                            : t.ObjectName.ToString().Equals(a[1], StringComparison.OrdinalIgnoreCase);
                        if (!match) continue;
                        any = true;
                        if (fn.Equals("Trigger", StringComparison.OrdinalIgnoreCase)) t.Trigger(h, h);
                        else if (fn.Equals("Touch", StringComparison.OrdinalIgnoreCase)) t.Touch(h);
                        else if (fn.Equals("Bump", StringComparison.OrdinalIgnoreCase)) t.Bump(h);
                        // H2.10: any other parameterless function as the actor's state sees it (e.g. Basilisk BeatBoss)
                        else if (t.GetType().GetMethod(fn, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase, Type.EmptyTypes) is { } m) m.Invoke(t, null);
                        // H2.10 (hp2boss): HandleSpellXxx(optional spell, optional vHitLocation) as the launcher's
                        // ProcessEvent passes it: None and a zero vector (e.g. AragogWebAnchor0 HandleSpellDiffindo)
                        else if (t.GetType().GetMethod(fn, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase, new[] { typeof(baseSpell), typeof(Vector) }) is { } m2) m2.Invoke(t, new object[] { null, default(Vector) });
                        else { Skipped.Add($"f{f} {string.Join(' ', a)}"); break; }
                        if (!a[1].StartsWith("tag=")) break;
                    }
                    if (!any) Skipped.Add($"f{f} {string.Join(' ', a)} (no such actor)");
                    break;
                }
                case "press": case "release": case "mousehold": break;
                default: Skipped.Add($"f{f} {string.Join(' ', a)}"); break;
            }
        }
    }

    /// <summary>The device input of frame f (held keys, the press edges, the held mouse).</summary>
    public DeviceInput Input(int f)
    {
        DeviceButtons pressed = 0;
        if (_at.TryGetValue(f, out var l))
            foreach (var a in l)
                switch (a[0])
                {
                    case "press": _held |= Button(a[1]); pressed |= Button(a[1]); _keys.Add(a[1]); break;
                    case "release": _held &= ~Button(a[1]); _keys.Remove(a[1]); break;
                    case "mousehold": _mx = F(a[1]); _my = F(a[2]); break;
                }
        float fwd = (_keys.Contains("Up") ? 1f : 0f) - (_keys.Contains("Down") ? 1f : 0f);
        float strafe = (_keys.Contains("Right") ? 1f : 0f) - (_keys.Contains("Left") ? 1f : 0f);
        return new DeviceInput { aForward = fwd, aStrafe = strafe, Buttons = _held, Pressed = pressed, MouseX = _mx, MouseY = _my };
    }
}

/// <summary>H2.7 diagnostics (exploration for the aimed goldens; no assertions).</summary>
public class H27DiagTests
{
    readonly ITestOutputHelper _o;
    public H27DiagTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// A spell lesson played by the sim with a tap one tick after the wand passes each active arrow (the arrow the point
    /// shows): prints the lesson's state changes and the taps as launcher script lines (H27_LESSON = diffindo | spongify).
    /// </summary>
    [SkippableFact]
    public void ExploreLesson()
    {
        bool sp = (Environment.GetEnvironmentVariable("H27_LESSON") ?? "diffindo") == "spongify";
        string map = sp ? "Grandstaircase_hub" : "Grounds_hub";
        string trig = sp ? "SpellLessonTrigger2" : "SpellLessonTrigger0";
        var start = new Dictionary<string, object> { ["CurrentGameState"] = sp ? "GSTATE130" : "GSTATE080", ["PreviousLevelName"] = "Entryhall_hub" };
        float tx = F("H27_TX", sp ? 0 : -2452.7f), ty = F("H27_TY", sp ? 0 : 339.4f), tz = F("H27_TZ", sp ? 0 : 100f);
        int to = int.Parse(Environment.GetEnvironmentVariable("H27_TO") ?? "14000");
        var taps = new List<(int f, char k)>();
        var last = new Dictionary<string, string>();
        int passed = 0;
        H24TransitionTests.Leg(map, start, 40, to, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [200] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), tx, ty, tz, 16384),
        }, (run, f) =>
        {
            var t = (SpellLessonTrigger)run.World.FindActor(trig);
            void Note(string k, string v) { if (last.TryGetValue(k, out var o) && o == v) return; last[k] = v; _o.WriteLine($"{f} {k} = {v}"); }
            Note("@State", t.GetStateName().ToString());
            Note("nLevel", t.nLevel.ToString());
            Note("nHitPointHits", t.nHitPointHits.ToString());
            Note("nCurrTimesAround", t.nCurrTimesAround.ToString());
            Note("harry", run.Host.PawnOf(0).GetStateName().ToString());
            if (t.nHitPointsPassed > passed)
            {
                SpellLessonInterpolationPoint ip = null;
                for (int i = 2; i >= 0 && ip == null; i--) if (t.IPPassedArrow[i] != null) ip = t.IPPassedArrow[i];
                if (ip != null && ip.IsActive(t.nLevel))
                    taps.Add((f + 1, ip.IsDirectionArrowUp(t.nLevel) ? 'U' : ip.IsDirectionArrowDown(t.nLevel) ? 'D' : ip.IsDirectionArrowLeft(t.nLevel) ? 'L' : 'R'));
            }
            passed = t.nHitPointsPassed;
        }, f => H25LessonTests.TapInput(f, taps.ToArray()));
        foreach (var (f, k) in taps) _o.WriteLine($"f{f} tap {(k == 'U' ? "Up" : k == 'D' ? "Down" : k == 'L' ? "Left" : "Right")}");
        static float F(string n, float d) => float.Parse(Environment.GetEnvironmentVariable(n) ?? d.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    /// <summary>Replays an exploratory launcher script (env H27_SCRIPT, default ch3_x3) on its map and prints the aim
    /// state and the Diffindo props leaving stateIdle.</summary>
    [SkippableFact]
    public void ExploreScript()
    {
        string name = Environment.GetEnvironmentVariable("H27_SCRIPT") ?? "ch3_x3";
        int to = int.Parse(Environment.GetEnvironmentVariable("H27_TO") ?? "5000");
        int from = int.Parse(Environment.GetEnvironmentVariable("H27_FROM") ?? "3480");
        var sc0 = LauncherScript.Load(name);
        bool ch4 = name.StartsWith("ch4");
        string last = null; var last2 = new Dictionary<Spider, string>(); var bt = new Dictionary<string, string>(); var twigs = new HashSet<Actor>();
        H24TransitionTests.Leg(ch4 ? "Ch4Spongify" : "Ch3Diffindo", ch4 ? H27DiffindoTests.Ch4Travel : H27DiffindoTests.Ch3Travel, 40, to, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            if (f < from) return;
            var sc = h.SpellCursor;
            string s = FormattableString.Invariant($"h=({h.Location.X:F1},{h.Location.Y:F1},{h.Location.Z:F1}) cam={h.Cam.rCurrRotation.Pitch & 0xffff}/{h.Cam.rCurrRotation.Yaw & 0xffff} hy={h.Rotation.Yaw & 0xffff} {sc?.GetStateName()} poss={sc?.aPossibleTarget?.ObjectName} cur={sc?.aCurrentTarget?.ObjectName} last={(h.Weapon as baseWand)?.LastCastedSpell?.ObjectName} hs={h.GetStateName()} ph={h.Physics} hp={h.GetHealthCount()}");
            string key = s.Substring(s.IndexOf(" hy=") + 1);
            key = key.Substring(key.IndexOf(' ') + 1);
            if (key != last || f % 20 == 0) _o.WriteLine($"{f} {s}");
            last = key;
            foreach (var sp in run.World.AllActors<Spider>())
                if (sp.Tag == "SpiderGroup1" && (sp.GetStateName() != "waitingForTrigger"))
                    if (Environment.GetEnvironmentVariable("H27_SPIDERS") == "1" && (f % 10 == 0 || last2.TryGetValue(sp, out var ps) && ps != sp.GetStateName().ToString()))
                        _o.WriteLine(FormattableString.Invariant($"{f}   {sp.ObjectName} {sp.GetStateName()} ({sp.Location.X:F1},{sp.Location.Y:F1},{sp.Location.Z:F1}) v={sp.Velocity.Size():F1} gs={sp.GroundSpeed:F1} {sp.Physics}"));
            foreach (var sp in run.World.AllActors<Spider>()) last2[sp] = sp.GetStateName().ToString();
            foreach (var b in run.World.AllActors<Bowtruckle>())
                if (b.ObjectName == "Bowtruckle0" || b.ObjectName == "Bowtruckle1")
                {
                    string k2 = b.ObjectName + " " + b.GetStateName();
                    if (!bt.TryGetValue(b.ObjectName.ToString(), out var pk) || pk != k2) _o.WriteLine(FormattableString.Invariant($"{f}   {k2} ({b.Location.X:F1},{b.Location.Y:F1},{b.Location.Z:F1})"));
                    bt[b.ObjectName.ToString()] = k2;
                }
            foreach (var px in run.World.AllActors<CornishPixie>())
                if (px.ObjectName == "CornishPixie0" || px.ObjectName == "CornishPixie1")
                {
                    string k3 = px.ObjectName + " " + px.GetStateName();
                    if (!bt.TryGetValue(px.ObjectName.ToString(), out var pk3) || pk3 != k3) _o.WriteLine(FormattableString.Invariant($"{f}   {k3} ({px.Location.X:F1},{px.Location.Y:F1},{px.Location.Z:F1}) {px.Physics}"));
                    bt[px.ObjectName.ToString()] = k3;
                    if (f % 50 == 0 && px.ObjectName == "CornishPixie1") _o.WriteLine(FormattableString.Invariant($"   {f} {px.Location.X:F1},{px.Location.Y:F1},{px.Location.Z:F1} {px.Physics} {px.GetStateName()}"));
                    if (f == 3397) _o.WriteLine($"   {px.ObjectName} path={px.SplinePathName} ips={px.AllActors<HP.Game.HP2.Engine.InterpolationPoint>(px.SplinePathName).Count()} pos0={px.AllActors<HP.Game.HP2.Engine.InterpolationPoint>(px.SplinePathName).Count(i => i.Position == 0)} mgr={px.SplineManager} interp={px.bInterpolating}");
                }
            foreach (var tw in run.World.AllActors<BowTruckleTwig>()) if (twigs.Add(tw)) _o.WriteLine(FormattableString.Invariant($"{f}   twig spawned"));
            foreach (var d in run.World.AllActors<HDiffindo>())
                if (d.GetStateName() != "stateIdle" && f % 10 == 0) _o.WriteLine($"{f}   {d.ObjectName} {d.GetStateName()} {d.bDeleteMe}");
            foreach (var d in run.World.AllActors<SpongifyPad>())
                if (d.GetStateName() != "stateDisabled" && (f % 10 == 0 || h.Physics == EPhysics.PHYS_Falling)) _o.WriteLine(FormattableString.Invariant($"{f}   {d.ObjectName} {d.GetStateName()} z={d.Location.Z:F1} yaw={d.Rotation.Yaw} hv=({h.Velocity.X:F1},{h.Velocity.Y:F1},{h.Velocity.Z:F1})"));
        }, f => new List<DeviceInput> { sc0.Input(f) }, (run, f) => sc0.Before(run, f));
        foreach (var s in sc0.Skipped) _o.WriteLine("skipped " + s);
    }
}
