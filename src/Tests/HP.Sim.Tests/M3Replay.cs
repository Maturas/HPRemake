using System.Globalization;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Sim.Tests;

/// <summary>
/// An M3 recording's input script (work/ref/hp1/traces/m3/&lt;name&gt;.input.txt, tools/reflauncher README): header
/// comments (<c># map=</c>, <c># tracefrom=</c>, <c># exitafter=</c>) and per-frame ops (<c>fN teleport X Y Z Yaw [Back Up]</c>,
/// <c>fN press|release Up|Down|Left|Right|LeftMouse</c>, <c>fN mousehold DX DY</c>). An op at fN acts before tick N.
/// </summary>
public sealed class M3Script
{
    public string Map = "Lev_Tut1";
    public int TraceFrom = 1, ExitAfter;
    public readonly Dictionary<int, List<string[]>> Ops = new();

    public static string Dir => Path.Combine(Unreal.Formats.Tests.TestData.Work("ref"), "hp1", "traces", "m3");

    public static M3Script Load(string name)
    {
        var s = new M3Script();
        foreach (var raw in File.ReadAllLines(Path.Combine(Dir, name + ".input.txt")))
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
/// Plays an M3 recording's input script into the ported level from the map load, tick by tick, like the reference
/// launcher (windowed, -fixeddt=1/60, user input blocked): teleport = FarMoveActor + rotations + camera CamBack/CamUp;
/// held keys and LeftMouse through the device mapping. Callers observe the world after every tick.
/// </summary>
public sealed class M3Player
{
    public const float Dt = 1f / 60f;
    public readonly M3Script Script;
    public readonly World World;
    public readonly Harry Harry;
    public readonly BaseCam Cam;
    public int Tick { get; private set; }
    /// <summary>
    /// Optional re-alignment of script segments (e.g. the strokes of a lesson, when RNG-chosen dialog lines have other
    /// lengths than in the original): ops at frames ≥ <c>SegmentStarts[i]</c> (and below the next start) belong to segment
    /// i+1 and run <c>SegmentShift[i+1]</c> ticks later — held back until that shift is set. Segment 0 is unshifted.
    /// </summary>
    public readonly List<int> SegmentStarts = new();
    public readonly Dictionary<int, int> SegmentShift = new();
    int SegmentOf(int f) { int n = 0; while (n < SegmentStarts.Count && f >= SegmentStarts[n]) n++; return n; }
    int Shift => SegmentShift.Count == 0 ? 0 : SegmentShift.Values.Max();
    bool _up, _down, _left, _right, _alt;
    float _mouseX, _mouseY;

    public M3Player(string name)
    {
        Script = M3Script.Load(name);
        GestureLibrary.Load(Tut1.Registry());
        World = Hp1Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP1(), Tut1.Registry(), Script.Map);
        World.BeginPlay();
        Harry = (Harry)World.FindActor("harry0");
        Cam = (BaseCam)World.FindActor("PotCam0");
        Harry.PlayerIndex = 0;
    }

    static float Fl(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>Runs the ops of the next frame and ticks once. Returns false after <see cref="M3Script.ExitAfter"/>.</summary>
    public bool Step()
    {
        if (Tick >= Script.ExitAfter + Shift) return false;
        int k = ++Tick;
        bool press = false;
        var due = new List<string[]>();
        if (SegmentStarts.Count == 0) { if (Script.Ops.TryGetValue(k, out var o0)) due.AddRange(o0); }
        else
            for (int seg = 0; seg <= SegmentStarts.Count; seg++)
            {
                int sh = seg == 0 ? 0 : SegmentShift.TryGetValue(seg, out var v) ? v : int.MinValue;
                if (sh == int.MinValue) continue;
                if (Script.Ops.TryGetValue(k - sh, out var o) && SegmentOf(k - sh) == seg) due.AddRange(o);
            }
        foreach (var p in due)
            {
                if (p[1] == "teleport")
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
                }
                else if (p[1] == "mousehold")
                {
                    // Mouse counts per tick, held until the next mousehold (tools/reflauncher README).
                    _mouseX = Fl(p[2]);
                    _mouseY = Fl(p[3]);
                }
                else if (p[1] == "press" || p[1] == "release")
                {
                    bool v = p[1] == "press";
                    switch (p[2])
                    {
                        case "Up": _up = v; break;
                        case "Down": _down = v; break;
                        case "Left": _left = v; break;
                        case "Right": _right = v; break;
                        case "LeftMouse": if (v && !_alt) press = true; _alt = v; break;
                    }
                }
            }
        var d = new DeviceInput
        {
            aForward = _up ? 1f : _down ? -1f : 0f,
            aTurn = _left ? -1f : _right ? 1f : 0f,
            MouseX = _mouseX,
            MouseY = _mouseY,
            Buttons = _alt ? DeviceButtons.AltFire : 0,
            Pressed = press ? DeviceButtons.AltFire : 0,
        };
        World.SetInput(0, InputMapping.ToUE1(d, Dt));
        World.Tick(Dt);
        return true;
    }
}

/// <summary>The event log of an M3 recording (<c>&lt;name&gt;_events.csv</c>: frame,time,kind,actor,class,key,value).</summary>
public sealed class M3Events
{
    public sealed record Row(int Frame, string Kind, string Actor, string Class, string Key, string Value);
    public readonly List<Row> Rows = new();

    public static M3Events Load(string name)
    {
        var e = new M3Events();
        var path = Path.Combine(M3Script.Dir, name + "_events.csv");
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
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

    public static bool Exists(string name) =>
        File.Exists(Path.Combine(M3Script.Dir, name + "_events.csv")) && File.Exists(Path.Combine(M3Script.Dir, name + ".input.txt"));
}
