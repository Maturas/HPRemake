using System.Globalization;
using System.Text;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>A reference trace with every column by name (work/ref/hp1/traces/m2, tools/reflauncher README "Trace CSV").</summary>
public sealed class FullTrace
{
    public string Name = "";
    public readonly Dictionary<string, int> Col = new(StringComparer.Ordinal);
    public readonly List<string[]> Rows = new();
    /// <summary>The input script's teleport (f&lt;frame&gt; teleport X Y Z Yaw [CamBack CamUp]), if any.</summary>
    public (int Frame, float X, float Y, float Z, int Yaw, float CamBack, float CamUp)? Teleport;

    public static FullTrace Load(string csvPath)
    {
        var t = new FullTrace { Name = Path.GetFileNameWithoutExtension(csvPath) };
        var lines = File.ReadAllLines(csvPath);
        var h = TraceFile.SplitCsv(lines[0]);
        for (int i = 0; i < h.Count; i++) t.Col[h[i]] = i;
        for (int i = 1; i < lines.Length; i++) if (lines[i].Length > 0) t.Rows.Add(TraceFile.SplitCsv(lines[i]).ToArray());
        var input = Path.ChangeExtension(csvPath, ".input.txt");
        if (File.Exists(input))
            foreach (var l in File.ReadAllLines(input))
            {
                var p = l.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 6 && p[0].StartsWith('f') && p[1] == "teleport")
                {
                    float F(int k) => k < p.Length ? float.Parse(p[k], CultureInfo.InvariantCulture) : -1f;
                    t.Teleport = (int.Parse(p[0].Substring(1)), F(2), F(3), F(4), int.Parse(p[5]), F(6), F(7));
                }
            }
        return t;
    }

    public bool Has(string c) => Col.ContainsKey(c);
    public string S(int r, string c) => Col.TryGetValue(c, out var i) && i < Rows[r].Length ? Rows[r][i] : "";
    public float F(int r, string c) { var s = S(r, c); return s.Length == 0 ? 0f : float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture); }
    public int I(int r, string c) { var s = S(r, c); return s.Length == 0 ? 0 : int.Parse(s, CultureInfo.InvariantCulture); }
    public int Frame(int r) => I(r, "frame");
    public Vector V(int r, string p) => new(F(r, p + ".X"), F(r, p + ".Y"), F(r, p + ".Z"));
    public Rotator R(int r, string p) => new(I(r, p + ".Pitch"), I(r, p + ".Yaw"), I(r, p + ".Roll"));
    public bool B(int r, string c) => S(r, c) == "True";
}

/// <summary>Per-trace agreement of the ported Harry + BaseCam with the original.</summary>
public sealed class HarryReplayResult
{
    public string Name = "";
    public int Frames, ExactLoc, ExactVel, PhysicsMismatch, StateMismatch, AnimMismatch, CamFrames, CamExactLoc, CamExactRot;
    public float MaxLocErr, MaxVelErr, MaxCamLocErr;
    public int MaxCamRotErr;
    public int FirstLocDiverge = -1, FirstBig = -1, FirstStateMismatch = -1, FirstCamDiverge = -1, FirstCamRotDiverge = -1;
    public string FirstStateNote = "", Note = "";
    public List<KeyValuePair<string, int>> Unported = new();
    public override string ToString() =>
        $"{Name,-21} n={Frames,3} loc: exact {ExactLoc,3} max {MaxLocErr,9:G4} 1st>1e-3 @{FirstLocDiverge} 1st>1 @{FirstBig} | vel max {MaxVelErr,9:G4} | " +
        $"phys≠ {PhysicsMismatch} state≠ {StateMismatch} (1st @{FirstStateMismatch} {FirstStateNote}) anim≠ {AnimMismatch} | " +
        $"cam n={CamFrames} loc exact {CamExactLoc} max {MaxCamLocErr:G4} 1st>1e-3 @{FirstCamDiverge} rot exact {CamExactRot} max {MaxCamRotErr} 1st @{FirstCamRotDiverge}" + (Note.Length > 0 ? " | " + Note : "");
}

/// <summary>
/// Replays a trace's recorded INPUTS (raw:aBaseX/aBaseY/aMouseX/aStrafe/aUp/aLookUp after UInput::ReadInput, and the
/// exec Jump from @Calls) into Lev_Tut1 whose player is the ported HarryPotter.Harry and whose camera is the ported
/// HPBase.BaseCam (PotCam0), and compares Harry and the camera with the original every tick.
/// Since M3 the level is played from the map load like the reference launcher: the intro cut scene runs as ported
/// (docs/specs/hp1-cutscenes.md §6), then the launcher's teleport (FarMoveActor + rotations, camera behind/above) before
/// the tick of its frame, then the recorded inputs.
/// </summary>
public static class HarryReplay
{
    public const float Dt = 1f / 60f;

    /// <summary>
    /// Lev_Tut1 with the HP1 classes and their content (dialog durations drive the intro), begun, Harry possessed by
    /// player 0. World.BeginPlay applies the original's first-frame rule (no actor ticks in the first frame after the
    /// map load), so simulation tick k equals the reference launcher's frame k (docs/specs/hp1-cutscenes.md §6).
    /// </summary>
    public static World LoadTut1(out Harry h, out BaseCam cam)
    {
        var w = Hp1Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1");
        w.BeginPlay();
        h = (Harry)w.FindActor("harry0");
        cam = (BaseCam)w.FindActor("PotCam0");
        h.PlayerIndex = 0;
        return w;
    }

    static InputFrame InputOf(FullTrace t, int r)
    {
        var f = new InputFrame
        {
            aBaseX = t.F(r, "raw:aBaseX"), aBaseY = t.F(r, "raw:aBaseY"), aMouseX = t.F(r, "raw:aMouseX"),
            aStrafe = t.F(r, "raw:aStrafe"), aUp = t.F(r, "raw:aUp"), aLookUp = t.F(r, "raw:aLookUp"),
        };
        foreach (var c in t.S(r, "@Calls").Split(';'))
        {
            if (c == "PlayerInput") break;          // execs run before PlayerInput
            if (c == "Jump") f.ExecJump = true;
        }
        return f;
    }

    /// <summary>
    /// Plays Lev_Tut1 from the map load like the reference launcher: no input (the intro cut scene runs as ported)
    /// until the trace's first frame, the launcher's teleport before the tick of its frame, then the trace's inputs.
    /// </summary>
    public static HarryReplayResult Run(string csvPath, StringBuilder log = null, Action<int, Harry> afterTick = null)
    {
        var t = FullTrace.Load(csvPath);
        var w = LoadTut1(out var h, out var cam);
        Unported.Reset();
        var res = new HarryReplayResult { Name = t.Name };
        int first = t.Frame(0), last = t.Frame(t.Rows.Count - 1);
        for (int k = 1; k <= last; k++)
        {
            if (t.Teleport is { } tp && k == tp.Frame) Teleport(w, h, cam, t, tp, res);
            int r = k - first;
            w.SetInput(0, r >= 0 ? InputOf(t, r) : InputFrame.Empty);
            w.Tick(Dt);
            if (r >= 0) Compare(t, r, h, cam, res, log);
            if (r >= 0) afterTick?.Invoke(r, h);
        }
        res.Unported = Unported.Calls();
        return res;
    }

    /// <summary>
    /// tools/reflauncher Teleport(): FarMoveActor, rotations (0,Yaw,0), zero velocity/acceleration; the camera CamBack
    /// behind / CamUp above with the same yaw.
    /// </summary>
    static void Teleport(World w, Harry h, BaseCam cam, FullTrace t, (int Frame, float X, float Y, float Z, int Yaw, float CamBack, float CamUp) tp, HarryReplayResult res)
    {
        w.FarMoveActor(h, new Vector(tp.X, tp.Y, tp.Z), false, false);
        int r0 = Math.Max(0, tp.Frame - t.Frame(0));
        var row0 = t.V(r0, "Location");
        if (row0.X != h.Location.X || row0.Y != h.Location.Y)
        {
            // The original's ULevel::FindSpot pushed Harry out of a wall differently (fall_ledge64: by (-19.88,-19.88),
            // HP.Sim's FindSpot is marked uncertain): use the original's fitted spot. Setup only, not an input.
            res.Note = $"teleport fit by FindSpot differs (HP.Sim {h.Location}, original {row0}); original spot used";
            w.FarMoveActor(h, new Vector(row0.X, row0.Y, tp.Z), false, true);
        }
        var R = new Rotator(0, tp.Yaw, 0);
        h.Rotation = h.ViewRotation = h.DesiredRotation = R;
        h.Velocity = h.Acceleration = Vector.Zero;
        if (tp.CamBack >= 0)
        {
            double a = tp.Yaw * (2.0 * Math.PI / 65536.0);
            var c = new Vector((float)(tp.X - Math.Cos(a) * tp.CamBack), (float)(tp.Y - Math.Sin(a) * tp.CamBack), tp.Z + tp.CamUp);
            w.FarMoveActor(cam, c, false, false);
            cam.Rotation = R;
        }
    }

    static float MaxAbs(Vector d) => Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z)));

    static int RotErr(Rotator a, Rotator b)
    {
        int E(int x, int y) { int d = (x - y) & 0xffff; return d > 0x8000 ? 0x10000 - d : d; }
        return Math.Max(E(a.Pitch, b.Pitch), Math.Max(E(a.Yaw, b.Yaw), E(a.Roll, b.Roll)));
    }

    static void Compare(FullTrace t, int r, Harry h, BaseCam cam, HarryReplayResult res, StringBuilder log)
    {
        int frame = t.Frame(r);
        res.Frames++;
        float el = MaxAbs(h.Location - t.V(r, "Location"));
        float ev = MaxAbs(h.Velocity - t.V(r, "Velocity"));
        if (el == 0f) res.ExactLoc++;
        if (ev == 0f) res.ExactVel++;
        if (el > 1e-3f && res.FirstLocDiverge < 0) res.FirstLocDiverge = frame;
        if (el > 1f && res.FirstBig < 0) res.FirstBig = frame;
        res.MaxLocErr = Math.Max(res.MaxLocErr, el);
        res.MaxVelErr = Math.Max(res.MaxVelErr, ev);
        string phys = t.S(r, "Physics"), state = t.S(r, "@State"), anim = t.S(r, "AnimSequence");
        if (phys != h.Physics.ToString()) res.PhysicsMismatch++;
        bool stateOk = string.Equals(state, h.GetStateName().Text, StringComparison.OrdinalIgnoreCase);
        if (!stateOk)
        {
            res.StateMismatch++;
            if (res.FirstStateMismatch < 0) { res.FirstStateMismatch = frame; res.FirstStateNote = $"{state}≠{h.GetStateName()}"; }
        }
        if (!string.Equals(anim, h.AnimSequence.Text, StringComparison.OrdinalIgnoreCase)) res.AnimMismatch++;

        float ec = -1f; int er = -1;
        if (t.Has("BaseCam.Location.X") && t.S(r, "BaseCam.@State") == "Standardstate" && !cam.IsInState("CutState"))
        {
            res.CamFrames++;
            ec = MaxAbs(cam.Location - t.V(r, "BaseCam.Location"));
            er = RotErr(cam.Rotation, t.R(r, "BaseCam.Rotation"));
            if (ec == 0f) res.CamExactLoc++;
            if (er == 0) res.CamExactRot++;
            if (ec > 1e-3f && res.FirstCamDiverge < 0) res.FirstCamDiverge = frame;
            if (er > 0 && res.FirstCamRotDiverge < 0) res.FirstCamRotDiverge = frame;
            res.MaxCamLocErr = Math.Max(res.MaxCamLocErr, ec);
            res.MaxCamRotErr = Math.Max(res.MaxCamRotErr, er);
        }
        log?.AppendLine(FormattableString.Invariant(
            $"{frame} R={h.Rotation} VR={h.ViewRotation} refR={t.R(r, "Rotation")} refVR={t.R(r, "ViewRotation")} L={h.Location} V={h.Velocity} {h.Physics} {h.GetStateName()} {h.AnimSequence}@{h.AnimFrame:G5} | ref L={t.V(r, "Location")} V={t.V(r, "Velocity")} {phys} {state} {anim}@{t.S(r, "AnimFrame")} | dL={el:G4} dV={ev:G4} | cam {cam.Location} {cam.Rotation} ref {t.V(r, "BaseCam.Location")} {t.R(r, "BaseCam.Rotation")} dC={ec:G4} dR={er}"));
    }
}

public class HarryTraceTests
{
    readonly ITestOutputHelper _o;
    public HarryTraceTests(ITestOutputHelper o) { _o = o; }

    static string TracePath(string name)
    {
        Tut1.Registry();
        var p = Path.Combine(TraceReplay.M2Dir, name + ".csv");
        Skip.IfNot(File.Exists(p), $"trace {name} not recorded");
        return p;
    }

    /// <summary>Runs every m2 trace and writes the agreement table (also to %TEMP%\hp_harry_golden.txt).</summary>
    [SkippableFact]
    public void AllTracesReport()
    {
        Tut1.Registry();
        Skip.IfNot(Directory.Exists(TraceReplay.M2Dir), "no m2 traces");
        var sb = new StringBuilder();
        var unported = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in Directory.GetFiles(TraceReplay.M2Dir, "*.csv").OrderBy(x => x, StringComparer.Ordinal))
        {
            try
            {
                var r = HarryReplay.Run(f);
                sb.AppendLine(r.ToString());
                foreach (var kv in r.Unported) unported[kv.Key] = unported.GetValueOrDefault(kv.Key) + kv.Value;
            }
            catch (Exception e) { sb.AppendLine($"{Path.GetFileNameWithoutExtension(f)}: {e.GetType().Name} {e.Message}\n{e.StackTrace}"); }
        }
        sb.AppendLine("unported functions reached: " + string.Join(", ", unported.Select(kv => $"{kv.Key}×{kv.Value}")));
        _o.WriteLine(sb.ToString());
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "hp_harry_golden.txt"), sb.ToString());
    }

    [SkippableTheory]
    [InlineData("run_stop")]
    public void Detail(string name)
    {
        var probe = Environment.GetEnvironmentVariable("HP_HARRY_PROBE");
        Skip.If(probe == null, "manual probe (HP_HARRY_PROBE=trace)");
        if (probe.Length > 1) name = probe;
        var sb = new StringBuilder();
        var r = HarryReplay.Run(TracePath(name), sb);
        _o.WriteLine(r.ToString());
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "hp_harry_detail.txt"), r + "\n" + sb);
    }
}

/// <summary>
/// Golden acceptance of the ported Harry + BaseCam per trace (docs/specs/hp1-harry-port.md §5 has the table and the
/// cause of every non-zero tolerance). Location/velocity: max |component| error over all ticks; camera: location and
/// rotation (16-bit units) over the ticks the original camera is in Standardstate.
/// </summary>
public class HarryGoldenTests
{
    readonly ITestOutputHelper _o;
    public HarryGoldenTests(ITestOutputHelper o) { _o = o; }

    [SkippableTheory]
    // bit-exact Harry every tick; camera within one float ulp at |x| ≤ 4096 (2.44e-4) and ≤ 1 rotation unit
    [InlineData("run_stop", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("jump_run", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("jump_stand", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("jump_wall", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("jump_wall160_nomount", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("fall_ledge64", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("step24_back", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("turn_run_keys", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("turn_run_mouse", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("wall45", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    [InlineData("wall90", 0f, 1.6e-5f, 2.5e-4f, 1, 0)]
    // within a documented tolerance
    [InlineData("stand_idle", 0f, 0f, 0f, 0, 0)]             // the intro cut scene is played (M3), so the hand-over is exact too
    [InlineData("stairs_up_down", 1e-3f, 0.021f, 1.3e-3f, 1, 0)] // physWalking last-bit drift on the stair ramp (physics agent)
    [InlineData("tut1_run_jump", 0.31f, 1.85f, 0.36f, 30, 0)]  // BlockAll54 CT_Box sweep approximation (physics agent)
    [InlineData("mount32", 2.5e-4f, 1e-4f, 5e-4f, 1, 0)]      // root motion: float order of the climb sampling
    [InlineData("fall_mount160", 1e-3f, 1e-4f, 1e-3f, 1, 0)]
    [InlineData("mount64", 5e-3f, 0.28f, 5e-3f, 1, 0)]
    [InlineData("jump_mount96", 0.02f, 0.09f, 10f, 480, 0)]  // camera wall test flips on a 0.02 Harry difference at the climb end
    [InlineData("mount96_32", 3.7f, 140f, 10f, 480, 3)]      // AdjustRootMovement (root motion blocked by the ledge) not ported
    public void HarryAndCameraMatchTheOriginal(string name, float locTol, float velTol, float camTol, int rotTol, int stateTol)
    {
        Tut1.Registry();
        var p = Path.Combine(TraceReplay.M2Dir, name + ".csv");
        Skip.IfNot(File.Exists(p), $"trace {name} not recorded");
        var r = HarryReplay.Run(p);
        _o.WriteLine(r.ToString());
        Assert.True(r.MaxLocErr <= locTol, "location: " + r);
        Assert.True(r.MaxVelErr <= velTol, "velocity: " + r);
        Assert.True(r.StateMismatch <= stateTol && r.PhysicsMismatch <= stateTol, "state/physics: " + r);
        Assert.True(r.CamFrames > 0 && r.MaxCamLocErr <= camTol, "camera location: " + r);
        Assert.True(r.MaxCamRotErr <= rotTol, "camera rotation: " + r);
    }

    /// <summary>Snapshot round trip with the ported Harry/camera: save → restore → step equals stepping on (bitwise).</summary>
    [SkippableFact]
    public void SnapshotWithPortedHarryResumesIdentically()
    {
        Tut1.Registry();
        var t = FullTrace.Load(Path.Combine(TraceReplay.M2Dir, "jump_run.csv"));
        var w = HarryReplay.LoadTut1(out var h, out var cam);
        var input = new InputFrame { aBaseY = 6000.00049f };
        for (int i = 0; i < 30; i++) { w.SetInput(0, input); w.Tick(HarryReplay.Dt); }
        var snap = Snapshot.Save(w);
        var a = new List<(Vector, Vector)>();
        for (int i = 0; i < 90; i++) { w.SetInput(0, new InputFrame { aBaseY = 6000.00049f, ExecJump = i == 20 }); w.Tick(HarryReplay.Dt); a.Add((h.Location, cam.Location)); }
        Snapshot.Restore(w, snap);
        h = (Harry)w.FindActor("harry0");
        cam = (BaseCam)w.FindActor("PotCam0");
        for (int i = 0; i < 90; i++)
        {
            w.SetInput(0, new InputFrame { aBaseY = 6000.00049f, ExecJump = i == 20 });
            w.Tick(HarryReplay.Dt);
            Assert.Equal(a[i].Item1, h.Location);
            Assert.Equal(a[i].Item2, cam.Location);
        }
        Assert.True(snap.Length > 0);
        _ = t;
    }
}
