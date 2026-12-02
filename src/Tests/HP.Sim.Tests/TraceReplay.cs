using System.Globalization;
using System.Text;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Levels;
using Unreal.Formats.Tests;

namespace HP.Sim.Tests;

/// <summary>One row of a reference trace (work/ref/hp1/traces/m2/*.csv, docs/specs/hp1-movement-traces.md).</summary>
public sealed class TraceRow
{
    public int Frame;
    public float Dt;
    public Vector Location, Velocity, Acceleration, OutAccel;
    public Rotator Rotation, ViewRotation, DesiredRotation;
    public string Physics = "", State = "";
    public bool InPressedJump, PrePressedJump;
    /// <summary>The engine sent event Mount this tick (@Calls contains "Mount").</summary>
    public bool MountEvent;
}

public static class TraceFile
{
    public static List<TraceRow> Read(string path)
    {
        var lines = File.ReadAllLines(path);
        var h = SplitCsv(lines[0]);
        int Col(string n) => h.IndexOf(n);
        int cLoc = Col("Location.X"), cVel = Col("Velocity.X"), cAcc = Col("Acceleration.X"), cRot = Col("Rotation.Pitch");
        int cView = Col("ViewRotation.Pitch"), cDes = Col("DesiredRotation.Pitch"), cPhys = Col("Physics"), cState = Col("@State");
        int cOut = Col("out:Acceleration.X"), cInJ = Col("in:bPressedJump"), cPreJ = Col("pre:bPressedJump"), cDt = Col("dt");
        int cCalls = Col("@Calls");
        var rows = new List<TraceRow>();
        for (int i = 1; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            var f = SplitCsv(lines[i]);
            var r = new TraceRow
            {
                Frame = int.Parse(f[0], CultureInfo.InvariantCulture),
                Dt = F(f[cDt]),
                Location = V(f, cLoc), Velocity = V(f, cVel), Acceleration = V(f, cAcc),
                Rotation = R(f, cRot),
                Physics = f[cPhys],
            };
            if (cView >= 0) r.ViewRotation = R(f, cView); else r.ViewRotation = r.Rotation;
            if (cDes >= 0) r.DesiredRotation = R(f, cDes); else r.DesiredRotation = r.Rotation;
            if (cState >= 0) r.State = f[cState];
            r.OutAccel = cOut >= 0 ? V(f, cOut) : r.Acceleration;
            if (cInJ >= 0) r.InPressedJump = f[cInJ] == "True";
            if (cPreJ >= 0) r.PrePressedJump = f[cPreJ] == "True";
            if (cCalls >= 0) r.MountEvent = f[cCalls].Split(';').Contains("Mount");
            rows.Add(r);
        }
        return rows;
    }

    static float F(string s) => s.Length == 0 ? 0f : float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    static int I(string s) => s.Length == 0 ? 0 : int.Parse(s, CultureInfo.InvariantCulture);
    static Vector V(List<string> f, int c) => new(F(f[c]), F(f[c + 1]), F(f[c + 2]));
    static Rotator R(List<string> f, int c) => new(I(f[c]), I(f[c + 1]), I(f[c + 2]));

    public static List<string> SplitCsv(string line)
    {
        var res = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        foreach (char ch in line)
        {
            if (ch == '"') { q = !q; continue; }
            if (ch == ',' && !q) { res.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(ch);
        }
        res.Add(sb.ToString());
        return res;
    }
}

/// <summary>
/// Stock Engine.PlayerPawn standing in for Harry in trace replays. Harry's script (HarryPotter.Harry, HPBase.baseHarry)
/// is not ported yet, so the driver feeds what Harry's script produced in the original (the trace's out:Acceleration,
/// rotations and jump presses) into the stock PlayerWalking ProcessMove/DoJump; everything after that — calcVelocity,
/// physWalking/physFalling/stepUp, collision — is the ported native code under test.
/// </summary>
public class TraceDriverPawn : PlayerPawn
{
    [NonSnapshot] public List<TraceRow> Rows;
    [NonSnapshot] public int RowIndex;
    [NonSnapshot] public List<(int frame, Vector delta)> Mounts = new();

    /// <summary>Records event Mount (Harry's handler, which starts the climb, is not ported).</summary>
    public override void Global_Mount(Vector Delta) { Mounts.Add((Rows[RowIndex].Frame, Delta)); }

    public TraceDriverPawn()
    {
        // Harry's defaults (work/hp1/defaults/HarryPotter/harry.txt); the loader applies them from the data anyway.
        GroundSpeed = 200f; AccelRate = 1024f; JumpZ = 245f; AirControl = 0.25f; CollisionRadius = 15f; CollisionHeight = 42f;
        MaxMountHeight = 96.5f; BaseEyeHeight = 40.75f;
    }

    [State]
    public new class PlayerWalking : PlayerPawn.PlayerWalking
    {
        public override void PlayerMove(PlayerPawn p, float DeltaTime)
        {
            var self = (TraceDriverPawn)p;
            var row = self.Rows[self.RowIndex];
            var oldRotation = self.Rotation;
            self.ViewRotation = row.ViewRotation;
            self.DesiredRotation = row.DesiredRotation;
            if (row.Rotation != self.Rotation) self.SetRotation(row.Rotation);
            if (row.InPressedJump) self.bPressedJump = true;
            self.ProcessMove(DeltaTime, row.OutAccel, EDodgeDir.DODGE_None, oldRotation - self.Rotation);
            self.bPressedJump = false;
        }
    }
}

public sealed class ReplayResult
{
    public string Name = "";
    public int Frames, ExactLoc, Within1e3, Within1;
    public float MaxLocErr, MaxVelErr;
    public int FirstDivergeFrame = -1, FirstBigFrame = -1;
    public string Note = "";
    public int RefMountFrame = -1, SimMountFrame = -1;
    public override string ToString() =>
        (RefMountFrame >= 0 || SimMountFrame >= 0 ? $"[Mount event ref@{RefMountFrame} sim@{SimMountFrame}] " : "") + $"{Name,-22} frames={Frames,4} exactLoc={ExactLoc,4} |dLoc|<1e-3:{Within1e3,4} <1:{Within1,4} maxLoc={MaxLocErr,10:G4} maxVel={MaxVelErr,10:G4} firstDiverge={FirstDivergeFrame} first>1uu={FirstBigFrame} {Note}";
}

public static class TraceReplay
{
    public static string M2Dir => TestData.Work(Path.Combine("ref", "hp1", "traces", "m2"));

    public static ReplayResult Run(string csvPath, StringBuilder log = null, int logEvery = 0)
    {
        var rows = TraceFile.Read(csvPath);
        var resolver = new ClassResolver();
        resolver.Register("harry", typeof(TraceDriverPawn));
        var w = Tut1.Load(resolver);
        var h = (TraceDriverPawn)w.FindActor("harry0");
        h.Rows = rows;
        var r0 = rows[0];
        Tut1.Possess(w, r0.Location, r0.Rotation.Yaw);
        h.Rotation = r0.Rotation; h.ViewRotation = r0.ViewRotation; h.DesiredRotation = r0.DesiredRotation;
        h.Velocity = r0.Velocity; h.Acceleration = r0.Acceleration;
        if (r0.Physics == "PHYS_Falling") h.SetPhysics(EPhysics.PHYS_Falling);
        var res = new ReplayResult { Name = Path.GetFileNameWithoutExtension(csvPath) };
        for (int i = 1; i < rows.Count; i++)
        {
            h.RowIndex = i;
            w.Tick(rows[i].Dt);
            var t = rows[i];
            var dl = h.Location - t.Location;
            var dv = h.Velocity - t.Velocity;
            float el = Math.Max(Math.Abs(dl.X), Math.Max(Math.Abs(dl.Y), Math.Abs(dl.Z)));
            float ev = Math.Max(Math.Abs(dv.X), Math.Max(Math.Abs(dv.Y), Math.Abs(dv.Z)));
            res.Frames++;
            if (el == 0f) res.ExactLoc++;
            if (el < 1e-3f) res.Within1e3++;
            if (el < 1f) res.Within1++;
            if (el > 1e-3f && res.FirstDivergeFrame < 0) res.FirstDivergeFrame = t.Frame;
            if (el > 1f && res.FirstBigFrame < 0) res.FirstBigFrame = t.Frame;
            res.MaxLocErr = Math.Max(res.MaxLocErr, el);
            res.MaxVelErr = Math.Max(res.MaxVelErr, ev);
            if (log != null && ((logEvery > 0 && (i % logEvery == 0)) || (el > 1e-3f && res.FirstDivergeFrame == t.Frame) || (logEvery < 0 && (ev != 0f || el != 0f))))
                log.AppendLine($"{t.Frame} sim L={h.Location} V={h.Velocity} {h.Physics} | ref L={t.Location} V={t.Velocity} {t.Physics} | dL={el:G4} dV={ev:G4}");
        }
        res.RefMountFrame = rows.FirstOrDefault(x => x.MountEvent)?.Frame ?? -1;
        res.SimMountFrame = h.Mounts.Count > 0 ? h.Mounts[0].frame : -1;
        return res;
    }
}
