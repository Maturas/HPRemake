using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HPRemake.Simulation
{
    /// <summary>
    /// The reference launcher's input scripts (tools\reflauncher, work\ref\hp1\traces\*\&lt;name&gt;.input.txt) replayed as
    /// player input frames, so the Unity tour drives the same keys at the same ticks as the golden traces:
    /// <code>
    /// f3540 teleport X Y Z Yaw [camBack camUp]
    /// f3600 press Up        (held until release)
    /// f3620 tap Ctrl        (one tick)
    /// f3800 release Up
    /// f3900 mouse dx dy     (mouse counts in that tick; the gesture lesson)
    /// f7731 mousehold dx dy (mouse counts every tick from then on, until the next mousehold; 0 0 stops)
    /// f1 exec set baseHarry numStars 0   (console command; the tour applies "set" through HPSimulation.DebugExec)
    /// </code>
    /// Keys → the DefUser.ini bindings of HP1: Up/Down = MoveForward/MoveBackward, Left/Right = RotLeft/RotRight,
    /// Ctrl/RightMouse = Jump (+ Axis aUp), Alt/LeftMouse = AltFire (cast), Shift = Walking (bRun), plus Fire, Duck.
    /// Tick N of the simulation = frame fN of the launcher (both count from the map's first tick).
    /// </summary>
    public sealed class InputScript
    {
        public struct Teleport { public int Frame; public float X, Y, Z; public int Yaw; public float CamBack, CamUp; }
        public struct Mouse { public int Frame; public float Dx, Dy; }

        readonly SortedDictionary<int, List<(string verb, string key)>> _keys = new SortedDictionary<int, List<(string, string)>>();
        public readonly List<Teleport> Teleports = new List<Teleport>();
        readonly Dictionary<int, (float dx, float dy)> _mouse = new Dictionary<int, (float, float)>();
        readonly Dictionary<int, (float dx, float dy)> _mouseHold = new Dictionary<int, (float, float)>();
        (float dx, float dy) _held_mouse;
        public readonly List<string> Comments = new List<string>();
        /// <summary>"fN exec &lt;command&gt;" lines (frame, command), e.g. "set baseHarry numStars 0".</summary>
        public readonly List<(int Frame, string Command)> Execs = new List<(int, string)>();
        public readonly List<string> Unknown = new List<string>();
        public int LastFrame { get; private set; }
        /// <summary>The launcher's "# exitafter=N" header (the frame the recording ends), 0 when absent.</summary>
        public int ExitAfter { get; private set; }

        public static InputScript Load(string path) => Parse(File.ReadAllLines(path));

        public static InputScript Parse(IEnumerable<string> lines)
        {
            var s = new InputScript();
            foreach (var raw in lines)
            {
                var l = raw.Trim();
                if (l.Length == 0) continue;
                if (l.StartsWith("#"))
                {
                    var c = l.Substring(1).Trim();
                    s.Comments.Add(c);
                    if (c.StartsWith("exitafter=", StringComparison.OrdinalIgnoreCase) && int.TryParse(c.Substring(10), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ea)) s.ExitAfter = ea;
                    continue;
                }
                var p = l.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 2 || p[0][0] != 'f' || !int.TryParse(p[0].Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)) { s.Unknown.Add(l); continue; }
                s.LastFrame = Math.Max(s.LastFrame, f);
                float F(int k, float def = -1f) => k < p.Length && float.TryParse(p[k], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;
                switch (p[1].ToLowerInvariant())
                {
                    case "teleport" when p.Length >= 6:
                        s.Teleports.Add(new Teleport { Frame = f, X = F(2), Y = F(3), Z = F(4), Yaw = (int)F(5, 0), CamBack = F(6, -1), CamUp = F(7, 0) }); // no CamBack: the launcher leaves the camera alone
                        break;
                    case "press":
                    case "release":
                    case "tap":
                        if (p.Length < 3) { s.Unknown.Add(l); break; }
                        if (!s._keys.TryGetValue(f, out var list)) s._keys[f] = list = new List<(string, string)>();
                        list.Add((p[1].ToLowerInvariant(), p[2]));
                        break;
                    case "exec":
                        // "f1 exec set baseHarry numStars 0": a console command the launcher runs before that frame
                        // (M4.1 scripts set the travel values Lev_Tut1b hands over on a directly loaded map).
                        s.Execs.Add((f, string.Join(" ", p, 2, p.Length - 2)));
                        break;
                    case "call" when p.Length >= 4:
                        // "f1500 call SausageRollKidOnAStick0 HandleIncendioSpell": the launcher calls a script function
                        // on a named actor (M4.5 traces); run as the debug command "call <actor> <function>".
                        s.Execs.Add((f, string.Join(" ", p, 1, p.Length - 1)));
                        break;
                    case "mousehold":
                        s._mouseHold[f] = (F(2, 0), F(3, 0));
                        break;
                    case "mouse":
                        var m = s._mouse.TryGetValue(f, out var o) ? o : (0f, 0f);
                        s._mouse[f] = (m.Item1 + F(2, 0), m.Item2 + F(3, 0));
                        break;
                    default:
                        s.Unknown.Add(l);
                        break;
                }
            }
            return s;
        }

        // ------------------------------------------------------------------------------------------ playback

        readonly HashSet<string> _held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _tapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // ------------------------------------------------------------------------------------------ segment alignment

        /// <summary>
        /// Optional re-alignment of script segments (the lesson's strokes: Quirrell's random lines between the draws have
        /// other lengths than in the recording, so each stroke must start when the simulation enters its Draw state, as
        /// the HP.Sim golden tests' M3Player does): ops at frames ≥ <c>SegmentStarts[i]</c> (and below the next start)
        /// belong to segment i+1 and run <c>SegmentShift[i+1]</c> ticks later — held back until that shift is set.
        /// Segment 0 is unshifted.
        /// </summary>
        public readonly List<int> SegmentStarts = new List<int>();
        public readonly Dictionary<int, int> SegmentShift = new Dictionary<int, int>();
        /// <summary>The largest shift set so far (a run must last that much longer).</summary>
        public int MaxShift { get { int m = 0; foreach (var v in SegmentShift.Values) if (v > m) m = v; return m; } }

        int SegmentOf(int f) { int n = 0; while (n < SegmentStarts.Count && f >= SegmentStarts[n]) n++; return n; }

        readonly List<int> _due = new List<int>();

        /// <summary>The script frames whose ops run at <paramref name="tick"/>.</summary>
        List<int> DueFrames(int tick)
        {
            _due.Clear();
            if (SegmentStarts.Count == 0) { _due.Add(tick); return _due; }
            for (int seg = 0; seg <= SegmentStarts.Count; seg++)
            {
                int sh = 0;
                if (seg > 0 && !SegmentShift.TryGetValue(seg, out sh)) continue;
                int f = tick - sh;
                if (SegmentOf(f) == seg) _due.Add(f);
            }
            return _due;
        }

        /// <summary>Console commands that run at <paramref name="tick"/>.</summary>
        public IEnumerable<string> ExecsAt(int tick)
        {
            var due = new List<int>(DueFrames(tick));
            foreach (var e in Execs) if (due.Contains(e.Frame)) yield return e.Command;
        }

        /// <summary>Teleports that happen at <paramref name="tick"/>.</summary>
        public IEnumerable<Teleport> TeleportsAt(int tick)
        {
            var due = new List<int>(DueFrames(tick));
            foreach (var t in Teleports) if (due.Contains(t.Frame)) yield return t;
        }

        /// <summary>The input frame of <paramref name="tick"/>. Call once per tick in increasing order.</summary>
        public PlayerInputFrame FrameFor(int tick)
        {
            var pressedNow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in _tapped) _held.Remove(t);
            _tapped.Clear();
            var due = DueFrames(tick);
            foreach (int fr in due)
                if (_keys.TryGetValue(fr, out var list))
                    foreach (var (verb, key) in list)
                    {
                        if (verb == "release") { _held.Remove(key); continue; }
                        if (_held.Add(key)) pressedNow.Add(key);
                        if (verb == "tap") _tapped.Add(key);
                    }
            var f = new PlayerInputFrame();
            foreach (var k in _held) Apply(ref f, k, pressedNow.Contains(k));
            foreach (int fr in due) if (_mouseHold.TryGetValue(fr, out var mh)) _held_mouse = mh;
            f.MouseX = _held_mouse.dx; f.MouseY = _held_mouse.dy;
            foreach (int fr in due) if (_mouse.TryGetValue(fr, out var m)) { f.MouseX += m.dx; f.MouseY += m.dy; }
            return f;
        }

        static void Apply(ref PlayerInputFrame f, string key, bool pressed)
        {
            PlayerButtons b = PlayerButtons.None;
            switch (key.ToLowerInvariant())
            {
                case "up": f.aForward += 1f; break;
                case "down": f.aForward -= 1f; break;
                case "left": f.aTurn -= 1f; break;
                case "right": f.aTurn += 1f; break;
                case "ctrl": case "space": b = PlayerButtons.Jump; f.aUp += 1f; break;
                // DefUser.ini RightMouse=jump | Button bBroomBoost
                case "rightmouse": case "rmb": b = PlayerButtons.Jump | PlayerButtons.BroomBoost; f.aUp += 1f; break;
                case "alt": case "leftmouse": case "lmb": b = PlayerButtons.AltFire; break;
                case "fire": b = PlayerButtons.Fire; break;
                case "shift": b = PlayerButtons.Run; break;
                case "duck": b = PlayerButtons.Duck; f.aUp -= 1f; break;
                case "boost": case "a": b = PlayerButtons.BroomBoost; break; // DefUser.ini A=Button bBroomBoost
                case "brake": case "z": b = PlayerButtons.BroomBrake; break;
                case "drink": case "q": b = PlayerButtons.DrinkPotion; break; // HP2 DefUser.ini Q=Button bDrinkWiggenwell
                case "1": b = PlayerButtons.DuelRictusempra; break;   // HP2 DefUser.ini 1/2/3 duel spells (H2.9)
                case "2": b = PlayerButtons.DuelMimblewimble; break;
                case "3": b = PlayerButtons.DuelExpelliarmus; break;
                case "cycle": b = PlayerButtons.DuelCycleSpell; break;
            }
            f.Buttons |= b;
            if (pressed) f.Pressed |= b;
        }
    }
}
