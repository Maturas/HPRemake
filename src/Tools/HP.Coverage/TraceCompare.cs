using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Coverage
{
    /// <summary>
    /// One map smoke trace of the reference launcher (work/ref/hp1/traces/m4_0/&lt;map&gt;.csv, tools/reflauncher README
    /// "-tracechanged"): an actor's row when it is first seen and on every tick where a column changed. Columns:
    /// frame,time,dt,actor,@Class,Location.X/Y/Z,Rotation.Pitch/Yaw/Roll,Physics,@State,AnimSequence,bHidden,DrawType,
    /// Base,KeyNum. Frame k = simulation tick k (sim-core §1 first-frame rule).
    /// </summary>
    public sealed class SmokeTrace
    {
        public sealed class Row
        {
            public int Frame;
            public string Actor, Class;
            public float X, Y, Z;
            public int Pitch, Yaw, Roll;
            public string Physics, State, Anim, Hidden, DrawType, Base, KeyNum;
        }

        /// <summary>Rows per actor name (case-insensitive) in frame order.</summary>
        public readonly Dictionary<string, List<Row>> ByActor = new Dictionary<string, List<Row>>(StringComparer.OrdinalIgnoreCase);
        public int LastFrame;

        public static SmokeTrace Load(string path)
        {
            var t = new SmokeTrace();
            bool header = true;
            foreach (var line in File.ReadLines(path))
            {
                if (header) { header = false; continue; }
                var f = SplitCsv(line);
                if (f.Count < 18) continue;
                var r = new Row
                {
                    Frame = int.Parse(f[0], CultureInfo.InvariantCulture),
                    Actor = f[3], Class = f[4],
                    X = F(f[5]), Y = F(f[6]), Z = F(f[7]),
                    Pitch = I(f[8]), Yaw = I(f[9]), Roll = I(f[10]),
                    Physics = f[11], State = f[12], Anim = f[13], Hidden = f[14], DrawType = f[15], Base = f[16], KeyNum = f[17],
                };
                if (!t.ByActor.TryGetValue(r.Actor, out var l)) t.ByActor[r.Actor] = l = new List<Row>();
                l.Add(r);
                if (r.Frame > t.LastFrame) t.LastFrame = r.Frame;
            }
            return t;
        }

        static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        static int I(string s) => int.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture);

        static List<string> SplitCsv(string line)
        {
            var r = new List<string>();
            var sb = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; }
                    else sb.Append(c);
                }
                else if (c == '"') q = true;
                else if (c == ',') { r.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            r.Add(sb.ToString());
            return r;
        }
    }

    /// <summary>Agreement of one map's simulation with its smoke trace, by column.</summary>
    public sealed class TraceComparison
    {
        public static readonly string[] Columns = { "Location", "Rotation", "Physics", "State", "AnimSequence", "bHidden", "DrawType", "Base", "KeyNum", "present" };

        public sealed class ActorResult
        {
            public string Actor, Class;
            public CoverageKind? Kind;
            /// <summary>Per column: the first frame where the simulation differs (−1 = never) and the number of frames.</summary>
            public int[] FirstDiff = Enumerable.Repeat(-1, Columns.Length).ToArray();
            public int[] DiffFrames = new int[Columns.Length];
            public float MaxLocationError;
            public string FirstDetail;
            public bool Exact => DiffFrames.All(n => n == 0);
        }

        public string Map;
        public int Frames;
        public readonly List<ActorResult> Actors = new List<ActorResult>();
        /// <summary>Actors in the simulation but never in the trace (not traced classes, e.g. ParticleFX, or extra spawns).</summary>
        public int SimOnly;
        /// <summary>Actors in the trace that the simulation never had.</summary>
        public readonly List<string> TraceOnly = new List<string>();
    }

    /// <summary>Records the trace columns from the simulation each tick and compares them with a <see cref="SmokeTrace"/>.</summary>
    public sealed class TraceComparer
    {
        readonly SmokeTrace _trace;
        readonly string _map;
        readonly Func<string, CoverageKind?> _kindOf;
        readonly Dictionary<string, TraceComparison.ActorResult> _results = new Dictionary<string, TraceComparison.ActorResult>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> _cursor = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _seenSim = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public float LocationTolerance = 0.01f;
        int _frames;

        public TraceComparer(SmokeTrace trace, string map, Func<string, CoverageKind?> kindOf)
        {
            _trace = trace; _map = map; _kindOf = kindOf;
        }

        static string StateOf(Actor a)
        {
            var s = a.GetStateName();
            return s.IsNone ? a.ClassName : s.Text;
        }

        static string BaseText(Actor a, string map)
        {
            if (a.Base == null) return "None";
            return $"{a.Base.ClassName}'{map}.{a.Base.ObjectName.Text}'";
        }

        static string KeyNumText(Actor a) => a is Mover m ? m.KeyNum.ToString(CultureInfo.InvariantCulture) : "<none>";

        /// <summary>Call after simulation tick <paramref name="frame"/>.</summary>
        public void Observe(World w, int frame)
        {
            _frames = frame;
            var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in w.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                string name = a.ObjectName.Text;
                live.Add(name);
                _seenSim.Add(name);
                if (!_trace.ByActor.TryGetValue(name, out var rows)) continue;
                var row = Current(name, rows, frame);
                var res = Result(name, rows[0].Class);
                if (row == null) { Mark(res, 9, frame, $"@{frame} present in the simulation, not yet in the trace"); continue; }
                Check(res, a, row, frame);
            }
            // actors the trace has at this frame but the simulation does not (destroyed or never spawned)
            foreach (var kv in _trace.ByActor)
            {
                if (live.Contains(kv.Key)) continue;
                var row = Current(kv.Key, kv.Value, frame);
                if (row == null) continue;
                if (IsDestroyedInTrace(kv.Value, frame)) continue;
                Mark(Result(kv.Key, kv.Value[0].Class), 9, frame, $"@{frame} missing in the simulation");
            }
        }

        // The trace has no destroy column; a destroyed actor simply stops getting rows. Events (destroy) are in
        // <map>_events.csv, read by the caller into DestroyedAt.
        public readonly Dictionary<string, int> DestroyedAt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        bool IsDestroyedInTrace(List<SmokeTrace.Row> rows, int frame) =>
            DestroyedAt.TryGetValue(rows[0].Actor, out int f) && f <= frame;

        SmokeTrace.Row Current(string name, List<SmokeTrace.Row> rows, int frame)
        {
            _cursor.TryGetValue(name, out int i);
            while (i + 1 < rows.Count && rows[i + 1].Frame <= frame) i++;
            _cursor[name] = i;
            return rows[i].Frame <= frame ? rows[i] : null;
        }

        TraceComparison.ActorResult Result(string name, string cls)
        {
            if (!_results.TryGetValue(name, out var r))
                _results[name] = r = new TraceComparison.ActorResult { Actor = name, Class = cls, Kind = _kindOf?.Invoke(cls) };
            return r;
        }

        static void Mark(TraceComparison.ActorResult r, int col, int frame, string detail)
        {
            if (r.FirstDiff[col] < 0) { r.FirstDiff[col] = frame; if (r.FirstDetail == null) r.FirstDetail = detail; }
            r.DiffFrames[col]++;
        }

        void Check(TraceComparison.ActorResult r, Actor a, SmokeTrace.Row t, int frame)
        {
            float e = Math.Max(Math.Abs(a.Location.X - t.X), Math.Max(Math.Abs(a.Location.Y - t.Y), Math.Abs(a.Location.Z - t.Z)));
            if (e > r.MaxLocationError) r.MaxLocationError = e;
            if (e > LocationTolerance) Mark(r, 0, frame, $"@{frame} Location {a.Location} vs ({t.X}, {t.Y}, {t.Z})");
            if (a.Rotation.Pitch != t.Pitch || a.Rotation.Yaw != t.Yaw || a.Rotation.Roll != t.Roll)
                Mark(r, 1, frame, $"@{frame} Rotation ({a.Rotation.Pitch},{a.Rotation.Yaw},{a.Rotation.Roll}) vs ({t.Pitch},{t.Yaw},{t.Roll})");
            if (!string.Equals(a.Physics.ToString(), t.Physics, StringComparison.Ordinal)) Mark(r, 2, frame, $"@{frame} Physics {a.Physics} vs {t.Physics}");
            string st = StateOf(a);
            if (!string.Equals(st, t.State, StringComparison.OrdinalIgnoreCase)) Mark(r, 3, frame, $"@{frame} State {st} vs {t.State}");
            string anim = a.AnimSequence.IsNone ? "None" : a.AnimSequence.Text;
            if (!string.Equals(anim, t.Anim, StringComparison.OrdinalIgnoreCase)) Mark(r, 4, frame, $"@{frame} AnimSequence {anim} vs {t.Anim}");
            string hid = a.bHidden ? "True" : "False";
            if (hid != t.Hidden) Mark(r, 5, frame, $"@{frame} bHidden {hid} vs {t.Hidden}");
            if (!string.Equals(a.DrawType.ToString(), t.DrawType, StringComparison.Ordinal)) Mark(r, 6, frame, $"@{frame} DrawType {a.DrawType} vs {t.DrawType}");
            string b = BaseText(a, _map);
            if (!string.Equals(b, t.Base, StringComparison.OrdinalIgnoreCase)) Mark(r, 7, frame, $"@{frame} Base {b} vs {t.Base}");
            string k = KeyNumText(a);
            if (k != t.KeyNum) Mark(r, 8, frame, $"@{frame} KeyNum {k} vs {t.KeyNum}");
        }

        public TraceComparison Finish()
        {
            var c = new TraceComparison { Map = _map, Frames = _frames };
            c.Actors.AddRange(_results.Values.OrderBy(r => r.Actor, StringComparer.OrdinalIgnoreCase));
            foreach (var name in _trace.ByActor.Keys) if (!_seenSim.Contains(name)) c.TraceOnly.Add(name);
            c.SimOnly = _seenSim.Count(n => !_trace.ByActor.ContainsKey(n));
            return c;
        }

        /// <summary>Destroy events of the trace's event log (&lt;map&gt;_events.csv: frame,time,kind,actor,…; kind "destroy").</summary>
        public void LoadEvents(string eventsPath)
        {
            if (!File.Exists(eventsPath)) return;
            bool header = true;
            foreach (var line in File.ReadLines(eventsPath))
            {
                if (header) { header = false; continue; }
                var p = line.Split(',');
                if (p.Length < 4 || p[2] != "destroy") continue;
                if (int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int f) && !DestroyedAt.ContainsKey(p[3])) DestroyedAt[p[3]] = f;
            }
        }
    }
}
