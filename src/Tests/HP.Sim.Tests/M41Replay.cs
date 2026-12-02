using System.Globalization;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

/// <summary>
/// An M4.1 recording's input script (work/ref/hp1/traces/m4_1/[_explore/]&lt;name&gt;.input.txt, tools/reflauncher
/// scripts m4_1_*.py): the M3 ops plus <c>fN exec set &lt;Class&gt; &lt;Prop&gt; &lt;Value&gt;</c> (the engine's SET command: every
/// live actor of the class and the class default — used for the travel values Lev_Tut1b hands over) and the Space key.
/// </summary>
public sealed class M41Script
{
    public string Map = "Lev_Tut3", Name = "";
    public int TraceFrom = 1, ExitAfter;
    public readonly Dictionary<int, List<string[]>> Ops = new();

    public static string Dir => Path.Combine(Unreal.Formats.Tests.TestData.Work("ref"), "hp1", "traces", "m4_1");

    /// <summary>The M4.2 recordings (work/ref/hp1/traces/m4_2/): names prefixed "m4_2/" resolve there (M42GoldenTests).</summary>
    public static string Dir42 => Path.Combine(Unreal.Formats.Tests.TestData.Work("ref"), "hp1", "traces", "m4_2");

    /// <summary>The recordings of a later chunk (work/ref/hp1/traces/m4_N/): names prefixed "m4_N/" resolve there (M43/M44GoldenTests).</summary>
    public static string DirOf(string chunk) => Path.Combine(Unreal.Formats.Tests.TestData.Work("ref"), "hp1", "traces", chunk);

    /// <summary>True for a recording of M4.2 or later ("m4_2/…", "m4_3/…", "m4_4/…"): the harness feeds them the original's RNG picks.</summary>
    public static bool IsLaterChunk(string name) => ChunkOf(name) != null;

    /// <summary>"m4_N" of a name prefixed "m4_N/" (N ≥ 2, one or two digits: m4_10), else null.</summary>
    public static string ChunkOf(string name)
    {
        if (name == null || !name.StartsWith("m4_", StringComparison.Ordinal)) return null;
        int slash = name.IndexOf('/');
        if (slash < 4 || slash > 5) return null;
        var num = name.Substring(3, slash - 3);
        if (!num.All(char.IsDigit) || int.Parse(num, CultureInfo.InvariantCulture) < 2) return null;
        return name.Substring(0, slash);
    }

    public static string PathOf(string name, string suffix) => ChunkOf(name) is string chunk
        ? Path.Combine(DirOf(chunk), name.Substring(chunk.Length + 1).Replace('/', Path.DirectorySeparatorChar) + suffix)
        : Path.Combine(Dir, name.Replace('/', Path.DirectorySeparatorChar) + suffix);

    /// <summary>The "m4_N/&lt;name&gt;" recordings (input script + event log present) in a chunk's folder, "(none)" when there are none.</summary>
    public static IEnumerable<object[]> RecordingsOf(string chunk)
    {
        var dir = DirOf(chunk);
        var names = new List<string>();
        if (Directory.Exists(dir))
            foreach (var f in Directory.GetFiles(dir, "*.input.txt"))
            {
                var n = Path.GetFileName(f);
                n = n.Substring(0, n.Length - ".input.txt".Length);
                if (File.Exists(Path.Combine(dir, n + "_events.csv"))) names.Add(chunk + "/" + n);
            }
        // The trace agent's exploration recordings only on request (M4_EXPLORE=1), as M41_EXPLORE for m4_1.
        var ex = Path.Combine(dir, "_explore");
        if (Environment.GetEnvironmentVariable("M4_EXPLORE") == "1" && Directory.Exists(ex))
            foreach (var f in Directory.GetFiles(ex, "*.input.txt"))
            {
                var n = Path.GetFileName(f);
                n = n.Substring(0, n.Length - ".input.txt".Length);
                if (File.Exists(Path.Combine(ex, n + "_events.csv")) && new FileInfo(Path.Combine(ex, n + "_events.csv")).Length > 0) names.Add(chunk + "/_explore/" + n);
            }
        if (names.Count == 0) names.Add("(none)");
        return names.OrderBy(n => n, StringComparer.Ordinal).Select(n => new object[] { n });
    }

    public static bool Exists(string name) => File.Exists(PathOf(name, ".input.txt")) && File.Exists(PathOf(name, "_events.csv"));

    public static M41Script Load(string name)
    {
        var s = new M41Script { Name = name };
        foreach (var raw in File.ReadAllLines(PathOf(name, ".input.txt")))
        {
            var l = raw.Trim();
            if (l.StartsWith("# tracefrom=")) s.TraceFrom = int.Parse(l.Substring(12), CultureInfo.InvariantCulture);
            else if (l.StartsWith("# exitafter=")) s.ExitAfter = int.Parse(l.Substring(12), CultureInfo.InvariantCulture);
            else if (l.StartsWith("# map=")) s.Map = l.Substring(6).Trim();
            if (l.Length == 0 || l[0] != 'f') continue;
            var p = l.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            int f = int.Parse(p[0].Substring(1), CultureInfo.InvariantCulture);
            if (!s.Ops.TryGetValue(f, out var list)) s.Ops[f] = list = new List<string[]>();
            list.Add(p);
        }
        return s;
    }
}

/// <summary>
/// Plays an M4.1 input script into the ported map from the map load, tick by tick, like the reference launcher
/// (windowed, -fixeddt=1/60, seeded, user input blocked): cut scenes run as in the game. Unknown ops throw, so a new
/// script op is noticed.
/// </summary>
public sealed class M41Player
{
    public const float Dt = 1f / 60f;
    public readonly M41Script Script;
    public World World { get; private set; }
    public Harry Harry { get; private set; }
    public BaseCam Cam { get; private set; }
    public int Tick { get; private set; }
    bool _up, _down, _left, _right, _alt, _jump, _boost, _brake;
    readonly List<string> _tapRelease = new();
    float _mouseX, _mouseY;

    /// <summary>
    /// Optional re-alignment (as M3's lesson replays): original frames of anchor events (e.g. each start of the lesson's
    /// Draw state). Ops at or after anchor i run <c>port frame of anchor i − original frame</c> ticks later — held back
    /// until <see cref="NoteAnchor"/> reports the port's frame. Needed where the original picked dialog lines by Rand
    /// (the lesson's praise lines have other lengths in the port; RNG parity is not attempted).
    /// </summary>
    public readonly List<int> Anchors = new();
    readonly Dictionary<int, int> _anchorShift = new();
    public void NoteAnchor(int i, int portFrame) { if (i < Anchors.Count && !_anchorShift.ContainsKey(i)) _anchorShift[i] = portFrame - Anchors[i]; }
    int SegmentOf(int f) { int n = 0; while (n < Anchors.Count && f >= Anchors[n]) n++; return n; }
    /// <summary>The port-minus-original shift in effect at original frame <paramref name="origFrame"/> (0 before the first anchor; null when that anchor was never reached).</summary>
    public int? ShiftAt(int origFrame) { int seg = SegmentOf(origFrame); if (seg == 0) return 0; return _anchorShift.TryGetValue(seg - 1, out var v) ? v : null; }
    int MaxShift => _anchorShift.Count == 0 ? 0 : _anchorShift.Values.Max();

    IEnumerable<string[]> Due(int k)
    {
        if (Anchors.Count == 0) { if (Script.Ops.TryGetValue(k, out var o0)) foreach (var p in o0) yield return p; yield break; }
        for (int seg = 0; seg <= Anchors.Count; seg++)
        {
            int sh = seg == 0 ? 0 : _anchorShift.TryGetValue(seg - 1, out var v) ? v : int.MinValue;
            if (sh == int.MinValue) continue;
            if (Script.Ops.TryGetValue(k - sh, out var o) && SegmentOf(k - sh) == seg) foreach (var p in o) yield return p;
        }
    }

    public M41Player(string name)
    {
        Script = M41Script.Load(name);
        if (GestureLibrary.Count == 0) GestureLibrary.Load(Tut1.Registry());
        Open(Script.Map);
    }

    /// <summary>Loads <paramref name="map"/> and possesses its Harry (the map load, and the scripts' <c>exec open</c>).</summary>
    void Open(string map)
    {
        World = Hp1Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP1(), Tut1.Registry(), map);
        // The recordings run with -nosound: no song ever finishes (bSongFinished never set).
        World.bNoSoundDevice = true;
        World.BeginPlay();
        Harry = World.AllActors<Harry>().First();
        Cam = Harry.Cam ?? World.AllActors<BaseCam>().FirstOrDefault();
        Harry.PlayerIndex = 0;
        // The player's possession hook as SimHost.AddPlayer calls it (BroomHarry: HUD, referee Possess; others: nothing).
        Harry.OnPlayerPossessed(0, false);
    }

    static float Fl(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>The engine's SET command on live actors: every actor whose class is (or extends) <paramref name="cls"/>.</summary>
    void ExecSet(string cls, string prop, string value)
    {
        foreach (var a in World.Actors.ToArray())
        {
            if (a == null || a.bDeleteMe || !a.IsA(cls)) continue;
            var f = a.GetType().GetField(prop, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.IgnoreCase);
            if (f == null) throw new InvalidOperationException($"exec set: {a.GetType().Name} has no {prop}");
            object v = f.FieldType == typeof(int) ? int.Parse(value, CultureInfo.InvariantCulture)
                : f.FieldType == typeof(float) ? Fl(value)
                : f.FieldType == typeof(bool) ? (object)(value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1")
                : f.FieldType == typeof(byte) ? (object)byte.Parse(value, CultureInfo.InvariantCulture)
                : throw new InvalidOperationException($"exec set: unsupported type {f.FieldType.Name}");
            f.SetValue(a, v);
        }
    }

    /// <summary>The launcher's target syntax: an actor name, or tag=&lt;Tag&gt; (every live actor with that tag, in list order).</summary>
    List<Actor> Targets(string spec)
    {
        if (spec.StartsWith("tag=", StringComparison.OrdinalIgnoreCase))
            return World.AllActors<Actor>(spec.Substring(4)).ToList();
        var a = World.FindActor(spec);
        return a != null ? new List<Actor> { a } : new List<Actor>();
    }

    /// <summary>Runs the ops of the next frame and ticks once. Returns false after the script's exitafter.</summary>
    public bool Step()
    {
        if (Tick >= Script.ExitAfter + MaxShift) return false;
        int k = ++Tick;
        bool press = false, jumpPress = false;
        uint custom = 0;
        // "tap": the key went down on the previous tick and comes up on this one.
        foreach (var key in _tapRelease)
            switch (key) { case "Ctrl": _jump = false; break; case "A": _boost = false; break; case "Z": _brake = false; break; }
        _tapRelease.Clear();
        var ops = Due(k).ToList();
        if (ops.Count > 0)
            foreach (var p in ops)
            {
                switch (p[1])
                {
                    case "exec":
                        // M4.8/M4.10 recordings: "exec set HPConsole bInHubFlow True" + "exec open <map>" (the hub flow, so the
                        // referees do not run in replay/league mode). The port has no console actor: a map without one
                        // plays in hub flow unless it is a league map (QuidditchReferee.DecideLeagueMode,
                        // BroomPracticeReferee.OnPlayerPossessed), so the SET finds no actor; "open" reloads the map.
                        if (p.Length >= 6 && p[2].Equals("set", StringComparison.OrdinalIgnoreCase)) ExecSet(p[3], p[4], p[5]);
                        else if (p.Length >= 4 && p[2].Equals("open", StringComparison.OrdinalIgnoreCase)) Open(p[3]);
                        else throw new InvalidOperationException("unknown exec: " + string.Join(" ", p));
                        break;
                    case "teleport":
                        {
                            float x = Fl(p[2]), y = Fl(p[3]), z = Fl(p[4]);
                            int yaw = int.Parse(p[5], CultureInfo.InvariantCulture);
                            World.FarMoveActor(Harry, new Vector(x, y, z), false, false);
                            var R = new Rotator(0, yaw, 0);
                            Harry.Rotation = Harry.ViewRotation = Harry.DesiredRotation = R;
                            Harry.Velocity = Harry.Acceleration = Vector.Zero;
                            if (p.Length > 7 && Cam != null)
                            {
                                double a = yaw * (2.0 * Math.PI / 65536.0);
                                float back = Fl(p[6]), upz = Fl(p[7]);
                                World.FarMoveActor(Cam, new Vector((float)(x - Math.Cos(a) * back), (float)(y - Math.Sin(a) * back), z + upz), false, false);
                                Cam.Rotation = R;
                            }
                            break;
                        }
                    case "mousehold":
                        _mouseX = Fl(p[2]);
                        _mouseY = Fl(p[3]);
                        break;
                    case "tap" when p.Length > 2 && p[2] == "Escape":
                        // Escape closes the storybook / menus in the original (o_end: book 16). The book UI is the
                        // host's; headless the book's done event follows at once, so the key has nothing to do here.
                        break;
                    case "tap" when p.Length > 2 && (p[2] == "Ctrl" || p[2] == "A" || p[2] == "Z"):
                        // One tick down (the launcher's tap): pressed now, released at the next tick.
                        if (p[2] == "Ctrl") { if (!_jump) jumpPress = true; _jump = true; }
                        else if (p[2] == "A") _boost = true;
                        else _brake = true;
                        _tapRelease.Add(p[2]);
                        break;
                    case "press":
                    case "release":
                        {
                            bool v = p[1] == "press";
                            switch (p[2])
                            {
                                case "Up": _up = v; break;
                                case "Down": _down = v; break;
                                case "Left": _left = v; break;
                                case "Right": _right = v; break;
                                case "LeftMouse": if (v && !_alt) press = true; _alt = v; break;
                                case "Space": custom |= v ? baseHarry.ExecSpacePress : baseHarry.ExecSpaceRelease; break;
                                case "Ctrl": if (v && !_jump) jumpPress = true; _jump = v; break;   // DefUser.ini: Ctrl = Jump
                                case "A": _boost = v; break;   // DefUser.ini: A = broom boost (M4.8)
                                case "Z": _brake = v; break;   // DefUser.ini: Z = broom brake
                                default: throw new InvalidOperationException("unknown key: " + p[2]);
                            }
                            break;
                        }
                    case "trigger":
                        foreach (var a in Targets(p[2])) a.Trigger(Harry, Harry);
                        break;
                    case "call":
                    // "callstate": the launcher's state-aware call (Column's TakeSpellEffect exists only in its states); the
                    // port's methods dispatch to the current state themselves, so it is the same call here.
                    case "callstate":
                        foreach (var a in Targets(p[2]))
                            switch (p[3].ToLowerInvariant())
                            {
                                case "touch": a.Touch(Harry); break;
                                case "untouch": a.UnTouch(Harry); break;
                                case "trigger": a.Trigger(Harry, Harry); break;
                                case "untrigger": a.UnTrigger(Harry, Harry); break;
                                case "bump": a.Bump(Harry); break;
                                default:
                                    {
                                        // Any other script function with at most two object parameters (the launcher passes
                                        // the player for both): the port's public method of that name, e.g.
                                        // HandleIncendioSpell (s_sausage).
                                        var m = a.GetType().GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
                                            .Where(mi => mi.Name.Equals(p[3], StringComparison.OrdinalIgnoreCase) && mi.GetParameters().Length <= 2
                                                && mi.GetParameters().All(pi => pi.ParameterType.IsAssignableFrom(Harry.GetType())))
                                            .OrderBy(mi => mi.GetParameters().Length).FirstOrDefault();
                                        // An object parameter of another class (Mirror/Column.TakeSpellEffect(baseSpell)): the
                                        // launcher's player is not one, so the function sees no such object — None.
                                        m ??= a.GetType().GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
                                            .Where(mi => mi.Name.Equals(p[3], StringComparison.OrdinalIgnoreCase) && mi.GetParameters().Length <= 2
                                                && mi.GetParameters().All(pi => typeof(Actor).IsAssignableFrom(pi.ParameterType)))
                                            .OrderBy(mi => mi.GetParameters().Length).FirstOrDefault();
                                        if (m == null) throw new InvalidOperationException("unsupported call: " + string.Join(" ", p));
                                        m.Invoke(a, m.GetParameters().Select(pi => pi.ParameterType.IsAssignableFrom(Harry.GetType()) ? (object)Harry : null).ToArray());
                                        break;
                                    }
                            }
                        break;
                    default: throw new InvalidOperationException("unknown op: " + string.Join(" ", p));
                }
            }
        var d = new DeviceInput
        {
            aForward = _up ? 1f : _down ? -1f : 0f,
            aTurn = _left ? -1f : _right ? 1f : 0f,
            MouseX = _mouseX,
            MouseY = _mouseY,
            Buttons = (_alt ? DeviceButtons.AltFire : 0) | (_jump ? DeviceButtons.Jump : 0)
                      | (_boost ? DeviceButtons.BroomBoost : 0) | (_brake ? DeviceButtons.BroomBrake : 0),
            Pressed = (press ? DeviceButtons.AltFire : 0) | (jumpPress ? DeviceButtons.Jump : 0),
        };
        var f = InputMapping.ToUE1(d, Dt);
        f.ExecCustom = custom;
        World.SetInput(0, f);
        World.Tick(Dt);
        return true;
    }

    /// <summary>
    /// One tick with <paramref name="d"/> as player 1's device input instead of the script's ops (M4.13: a recording's
    /// own input up to its launcher shortcut, then a test player by input — M413BroomByInputTests).
    /// </summary>
    public void StepWith(DeviceInput d)
    {
        ++Tick;
        World.SetInput(0, InputMapping.ToUE1(d, Dt));
        World.Tick(Dt);
    }
}

/// <summary>The event log of an M4.1 recording (<c>&lt;name&gt;_events.csv</c>: frame,time,kind,actor,class,key,value).</summary>
public sealed class M41Events
{
    public sealed record Row(int Frame, string Kind, string Actor, string Class, string Key, string Value);
    public readonly List<Row> Rows = new();

    public static M41Events Load(string name)
    {
        var e = new M41Events();
        using var fs = new FileStream(M41Script.PathOf(name, "_events.csv"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        rd.ReadLine();
        string line;
        while ((line = rd.ReadLine()) != null)
        {
            var p = TraceFile.SplitCsv(line);
            if (p.Count < 7) continue;
            e.Rows.Add(new Row(int.Parse(p[0], CultureInfo.InvariantCulture), p[2], p[3], p[4], p[5], string.Join(",", p.Skip(6))));
        }
        return e;
    }

    /// <summary>(frame, value) of every "set" of <paramref name="key"/> on <paramref name="actor"/>.</summary>
    public List<(int Frame, string Value)> Sets(string actor, string key) =>
        Rows.Where(r => r.Kind == "set" && r.Actor == actor && r.Key == key).Select(r => (r.Frame, r.Value)).ToList();
}

/// <summary>
/// The re-alignment anchors of an M4.1 replay: each start of a lesson's Draw state and each end of a lesson (the
/// SpellLearnTrigger is destroyed), in the original's order. What lies between them in a lesson is timed by Rand-picked
/// teacher lines (RNG parity is not attempted), so the script ops and the comparisons after an anchor are shifted by
/// the port's frame of that anchor minus the original's.
/// </summary>
public sealed class M41Anchors
{
    readonly M41Player _p;
    readonly List<SpellLearnTrigger> _lessons;
    readonly HashSet<SpellLearnTrigger> _drawing = new(), _ended = new();
    readonly List<(int Frame, bool End)> _list;
    int _n;

    /// <summary>
    /// The anchors of a recording, (original frame, is a lesson end): from the event log where it covers the frame
    /// (each "@State = Draw" of a SpellLearnTrigger, each destroy of one); before the log starts (tracefrom/eventsfrom
    /// &gt; 1) the Draw starts are derived from the script itself — a gesture stroke is a LeftMouse press followed by a
    /// mousehold on the next frame, and the trace agent's scripts press 15 ticks after Draw starts (x2/x8: Draw 1571,
    /// 2922, … / presses 1586, 2937, …). Lesson ends before the log are unknown (no anchor: the ops after them keep the
    /// last stroke's shift — exact when the lesson ended on its 4th pass, whose lines are fixed).
    /// </summary>
    public static List<(int Frame, bool End)> From(M41Script sc, M41Events ev)
    {
        int first = ev.Rows.Count > 0 ? ev.Rows.Min(r => r.Frame) : 1;
        var l = new List<(int, bool)>();
        foreach (var (f, ops) in sc.Ops)
        {
            if (f - StrokeDelay >= first) continue;
            if (ops.Any(o => o.Length > 2 && o[1] == "press" && o[2] == "LeftMouse") &&
                sc.Ops.TryGetValue(f + 1, out var next) && next.Any(o => o[1] == "mousehold"))
                l.Add((f - StrokeDelay, false));
        }
        foreach (var r in ev.Rows)
        {
            if (r.Frame <= 1 || r.Class != "SpellLearnTrigger") continue;
            if (r.Kind == "set" && r.Key == "@State" && r.Value == "Draw") l.Add((r.Frame, false));
            else if (r.Kind == "destroy") l.Add((r.Frame, true));
        }
        return l.OrderBy(x => x.Item1).ToList();
    }

    /// <summary>Ticks between the start of Draw and the scripted LeftMouse press of a stroke (m4_1_scripts.py draw()).</summary>
    public const int StrokeDelay = 15;

    public M41Anchors(M41Player p, M41Events ev)
    {
        _p = p;
        _list = From(p.Script, ev);
        // (init + set rows: the original's value of each key over the frames; a pick equal to the old value logs no row.)
        _values = ev.Rows.Where(r => (r.Kind == "set" || r.Kind == "init") && RngValueKeys.Any(k => k.Class.Equals(r.Class, StringComparison.OrdinalIgnoreCase) && k.Key == r.Key))
            .GroupBy(r => r.Class + "." + r.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Frame).ToList(), StringComparer.OrdinalIgnoreCase);
        p.Anchors.AddRange(_list.Select(x => x.Frame));
        _lessons = p.World.AllActors<SpellLearnTrigger>().ToList();
        // M4.2 recordings: the teacher lines the original's SayRandom picked (its playsound rows from the Say* functions
        // that draw) are said by the port too. Those picks are random draws, and HP.Sim's draw count differs from the
        // original's from the map load on (Pawn.PreBeginPlay & co., no RNG parity), so a different line would move every
        // later lesson state and Harry's later input by its length difference, while the actors that run on their own
        // clock from the map load (tentacula lunges, doxie patrols) would not move (docs/specs/hp1-lev2-sim.md §5).
        if (M41Script.IsLaterChunk(p.Script.Name)) CopyFluffyShuffle(p, ev);
        if (M41Script.IsLaterChunk(p.Script.Name))
            foreach (var sl in _lessons)
                sl.ReplayPicks = new Queue<string>(ev.Rows
                    .Where(r => r.Kind == "playsound" && r.Actor.Equals(sl.ObjectName.Text, StringComparison.OrdinalIgnoreCase) && SayRandomCallers.Any(f => r.Value.Contains("fn=HPBase.SpellLearnTrigger." + f + " ", StringComparison.Ordinal)))
                    .OrderBy(r => r.Frame)
                    .Select(r => r.Key.Substring(r.Key.LastIndexOf('.') + 1)));
    }

    /// <summary>
    /// M4.5 recordings of Lev5_fluffy: Hub5.Fluffy.PostBeginPlay shuffles the map's (listen, sleep) pairs over the three
    /// heads with Rand(3) — a load-time draw HP.Sim does not reproduce (no RNG parity). The heads' first logged _Timer
    /// (frame 1, PostBeginPlay's value) gives the original's assignment: a head whose timer stays put already has its
    /// ListenTime, a head whose timer climbs (awake.Tick refills toward ListenTime) holds the pair left over. The port's
    /// heads take those pairs and timers.
    /// </summary>
    static void CopyFluffyShuffle(M41Player p, M41Events ev)
    {
        var f = p.World.AllActors<HP.Game.HP1.Hub5.Fluffy>().FirstOrDefault();
        if (f == null || f.Heads == null || f.Heads.Any(h => h == null)) return;
        var pairs = new List<(float L, float S)> { (f.ListenTimeL, f.SleepTimeL), (f.ListenTimeM, f.SleepTimeM), (f.ListenTimeR, f.SleepTimeR) };
        var init = new float?[3];
        var grows = new bool[3];
        var known = new float?[3];
        for (int i = 0; i < 3; i++)
        {
            var name = f.Heads[i].ObjectName.Text;
            var rows = ev.Rows.Where(r => r.Frame <= 3 && r.Key == "_Timer" && r.Actor.Equals(name, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Frame).ToList();
            if (rows.Count == 0 || rows[0].Frame != 1) return;
            init[i] = float.Parse(rows[0].Value, CultureInfo.InvariantCulture);
            float last = rows.Count > 1 ? float.Parse(rows[^1].Value, CultureInfo.InvariantCulture) : init[i].Value;
            grows[i] = last > init[i];
            if (last < init[i]) known[i] = last;   // clamped down to its ListenTime on the first awake tick
            else if (!grows[i]) known[i] = init[i];
        }
        var assigned = new (float L, float S)?[3];
        var left = new List<(float L, float S)>(pairs);
        for (int i = 0; i < 3; i++)
        {
            if (grows[i]) continue;
            int k = left.FindIndex(x => Math.Abs(x.L - known[i].Value) < 0.01f);
            if (k < 0) return;
            assigned[i] = left[k];
            left.RemoveAt(k);
        }
        // Growing heads: the leftover pairs whose listen time is above their timer (unique for the shipped map).
        for (int i = 0; i < 3; i++)
        {
            if (!grows[i]) continue;
            var c = left.Where(x => x.L > init[i].Value).ToList();
            if (c.Count != 1) return;
            assigned[i] = c[0];
            left.Remove(c[0]);
        }
        for (int i = 0; i < 3; i++)
        {
            f.Heads[i].ListenTime = assigned[i].Value.L;
            f.Heads[i].SleepTime = assigned[i].Value.S;
            f.Heads[i]._Timer = init[i].Value;
        }
    }

    /// <summary>The SpellLearnTrigger functions that say a SayRandom line.</summary>
    static readonly string[] SayRandomCallers =
        { "SayIntro", "SayJudgeVBad", "SayJudgeFailure", "SayJudgeSuccess", "SayJudgeVGood", "SayRepeatFailure", "SayRepeatSuccess" };

    void Note(bool end)
    {
        // A lesson end the original's log does not cover (before tracefrom) has no anchor: skipped.
        if (_n < _list.Count && _list[_n].End == end) _p.NoteAnchor(_n++, _p.Tick);
    }

    /// <summary>
    /// M4.2 recordings: classes whose animation phase on the first traced frame is the sum of random draws since the map
    /// load (Hog2.DevilsSnare: the first grow starts its 'extend' at 0.1 + 0.8·FRand, then 'idle' loops; a hit plays
    /// 'retract' from 1 − that phase, so the time to stateWilted depends on it). On the first traced frame the port's
    /// actors of these classes take the original's AnimSequence/AnimFrame/AnimRate from the trace CSV (HP.Sim has no RNG
    /// parity with the original's load-time draws).
    /// </summary>
    public static readonly string[] RngPhaseClasses = { "DevilsSnare" };

    void CopyRngPhases()
    {
        var csv = M41Script.PathOf(_p.Script.Name, ".csv");
        if (!File.Exists(csv)) return;
        var want = new Dictionary<string, (string Seq, float Frame, float Rate)>(StringComparer.OrdinalIgnoreCase);
        using (var fs = new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var rd = new StreamReader(fs))
        {
            var head = TraceFile.SplitCsv(rd.ReadLine());
            int iF = head.IndexOf("frame"), iA = head.IndexOf("actor"), iC = head.IndexOf("@Class"),
                iS = head.IndexOf("AnimSequence"), iFr = head.IndexOf("AnimFrame"), iR = head.IndexOf("AnimRate");
            string line;
            while ((line = rd.ReadLine()) != null)
            {
                var c = TraceFile.SplitCsv(line);
                int f = int.Parse(c[iF], CultureInfo.InvariantCulture);
                if (f < _p.Tick) continue;
                if (f > _p.Tick) break;
                if (!RngPhaseClasses.Contains(c[iC], StringComparer.OrdinalIgnoreCase)) continue;
                want[c[iA]] = (c[iS], float.Parse(c[iFr], CultureInfo.InvariantCulture), float.Parse(c[iR], CultureInfo.InvariantCulture));
            }
        }
        foreach (var a in _p.World.Actors)
            if (a != null && !a.bDeleteMe && want.TryGetValue(a.ObjectName.Text, out var v) && a.AnimSequence.Text.Equals(v.Seq, StringComparison.OrdinalIgnoreCase))
            {
                a.AnimFrame = v.Frame;
                a.AnimRate = v.Rate;
            }
    }

    /// <summary>
    /// Later-chunk recordings: classes launched with random draws (HPBase.FireSeeds.Flying.BeginState: yaw ±2000,
    /// speed iMin + Rand(iMax − iMin), 30 + Rand(100) up). On the frame such an actor first appears in the trace CSV the
    /// port's actor of the same name takes the original's Location and Velocity (HP.Sim has no RNG parity), so its
    /// flight, bounces and landing can be compared.
    /// </summary>
    public static readonly string[] RngLaunchClasses = { "FireSeeds" };

    Dictionary<string, (int Frame, Vector Loc, Vector Vel)> _launch;

    void LoadLaunches()
    {
        _launch = new Dictionary<string, (int, Vector, Vector)>(StringComparer.OrdinalIgnoreCase);
        var csv = M41Script.PathOf(_p.Script.Name, ".csv");
        if (!File.Exists(csv)) return;
        using var fs = new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        var head = TraceFile.SplitCsv(rd.ReadLine());
        int iF = head.IndexOf("frame"), iA = head.IndexOf("actor"), iC = head.IndexOf("@Class"), iX = head.IndexOf("Location.X"), iV = head.IndexOf("Velocity.X");
        if (iC < 0 || iX < 0 || iV < 0) return;
        string line;
        while ((line = rd.ReadLine()) != null)
        {
            // Cheap prefilter before splitting (the CSVs reach 140 MB).
            bool any = false;
            foreach (var c in RngLaunchClasses) if (line.Contains(c, StringComparison.Ordinal)) { any = true; break; }
            if (!any) continue;
            var p = TraceFile.SplitCsv(line);
            if (p.Count <= iV + 2 || !RngLaunchClasses.Contains(p[iC], StringComparer.OrdinalIgnoreCase) || _launch.ContainsKey(p[iA])) continue;
            static float Fl(string s) => float.Parse(s, CultureInfo.InvariantCulture);
            _launch[p[iA]] = (int.Parse(p[iF], CultureInfo.InvariantCulture),
                new Vector(Fl(p[iX]), Fl(p[iX + 1]), Fl(p[iX + 2])), new Vector(Fl(p[iV]), Fl(p[iV + 1]), Fl(p[iV + 2])));
        }
    }

    void CopyLaunches()
    {
        if (_launch == null) LoadLaunches();
        if (_launch.Count == 0) return;
        foreach (var (name, l) in _launch)
        {
            int? sh = _p.ShiftAt(l.Frame);
            if (sh == null || l.Frame + sh.Value != _p.Tick) continue;
            var a = _p.World.FindActor(name);
            if (a == null || a.bDeleteMe) continue;
            a.SetLocation(l.Loc);
            a.Velocity = l.Vel;
        }
    }

    /// <summary>
    /// Later-chunk recordings: values the original picked with a random draw while the beat ran (M4.8/M4.10 catch bar:
    /// baseQHudGame.iAimPoint = Rand(256) each time the bar reaches its aim). After the port's tick of the same frame its
    /// actor of that class takes the original's value (HP.Sim has no RNG parity), so a key press timed on the original's
    /// bar lands inside the catch window in the port too. M4.5 Lev5_Final (q_mirror, q_column, q_gargoyle, q_phase2):
    /// Hub5.BossQuirrel's pause at a destination is 0.5 + 0.5·Rand(3) s (stateRunToDestinationYaw.Tick); its PauseTime
    /// rows (the pick, then the 0.1 s countdown) are taken over the same way, and so is a volley's NumShots (3 + Rand(2) + …).
    /// </summary>
    public static readonly (string Class, string Key)[] RngValueKeys = { ("baseQHudGame", "iAimPoint"), ("BossQuirrel", "PauseTime"), ("BossQuirrel", "NumShots") };

    readonly Dictionary<string, List<M41Events.Row>> _values;
    readonly Dictionary<(Actor, string), object> _seen = new();

    /// <summary>
    /// After the port's tick: where the original logged a value of a key at this frame, or the port's own value changed
    /// during the tick (its pick, which may equal the original's previous value and so log nothing there), the port's
    /// actor takes the original's value at this frame.
    /// </summary>
    void CopyValues()
    {
        int? sh = _p.ShiftAt(_p.Tick);
        if (sh == null) return;
        int frame = _p.Tick - sh.Value;
        foreach (var (key, rows) in _values)
        {
            var r0 = rows[0];
            M41Events.Row cur = null;
            bool logged = false;
            foreach (var r in rows) { if (r.Frame > frame) break; cur = r; logged |= r.Frame == frame; }
            if (cur == null) continue;
            foreach (var a in _p.World.Actors)
            {
                if (a == null || a.bDeleteMe || !a.IsA(r0.Class)) continue;
                var f = a.GetType().GetField(r0.Key, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.IgnoreCase);
                if (f == null) continue;
                var now = f.GetValue(a);
                bool changed = _seen.TryGetValue((a, key), out var before) && !Equals(before, now);
                if (logged || changed)
                {
                    object v = f.FieldType == typeof(int) ? int.Parse(cur.Value, CultureInfo.InvariantCulture)
                        : f.FieldType == typeof(float) ? float.Parse(cur.Value, CultureInfo.InvariantCulture)
                        : f.FieldType == typeof(byte) ? (object)byte.Parse(cur.Value, CultureInfo.InvariantCulture) : null;
                    if (v != null) { f.SetValue(a, v); now = v; }
                }
                _seen[(a, key)] = now;
            }
        }
    }

    /// <summary>Call after every Step.</summary>
    public void Track()
    {
        if (M41Script.IsLaterChunk(_p.Script.Name) && _values.Count > 0) CopyValues();
        if (_p.Tick == _p.Script.TraceFrom && M41Script.IsLaterChunk(_p.Script.Name)) CopyRngPhases();
        if (M41Script.IsLaterChunk(_p.Script.Name)) CopyLaunches();
        foreach (var sl in _lessons)
        {
            if (sl.bDeleteMe) { if (_ended.Add(sl)) Note(true); continue; }
            bool inDraw = sl.IsInState("Draw");
            if (inDraw && _drawing.Add(sl)) Note(false);
            else if (!inDraw) _drawing.Remove(sl);
        }
    }

    /// <summary>True when the recording's event log reaches the script's end (a recording still being written does not).</summary>
    public static bool Complete(M41Script s, M41Events ev)
    {
        if (ev.Rows.Count > 0 && ev.Rows[^1].Frame >= s.ExitAfter - 5) return true;
        // The map was left (a "level" row: the next map loads): the log ends there, before exitafter (tut2_lesson).
        if (ev.Rows.Any(r => r.Kind == "level")) return true;
        // A quiet ending logs no events: the per-frame trace then reaches the end.
        var csv = M41Script.PathOf(s.Name, ".csv");
        if (!File.Exists(csv)) return false;
        using var fs = new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        fs.Seek(Math.Max(0, fs.Length - 4096), SeekOrigin.Begin);
        using var rd = new StreamReader(fs);
        var lines = rd.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2) return false;
        var first = lines[^1].Split(',')[0];
        return int.TryParse(first, out int f) && f >= s.ExitAfter - 5;
    }
}
