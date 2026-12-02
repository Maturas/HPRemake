using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HP.Game.HP1;
using HP.Sim;
using HP.Sim.Collision;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Coverage
{
    /// <summary>One probed spot on a mountable wall (K17 ledge audit).</summary>
    public sealed class LedgeSample
    {
        public string Map;
        public int Surf, Node;
        /// <summary>Top of the wall face at the sample (the ledge edge) and the wall's outward normal.</summary>
        public Vector Edge, Normal;
        /// <summary>Where Harry stood (cylinder centre) and the ledge height above his feet.</summary>
        public Vector Stand;
        public float Height;
        /// <summary>"walk", "jump" (climbed), "fail", or a skip reason ("no floor", "step", "too high").</summary>
        public string Result;
        /// <summary>For failures: what the static Mount probe sees (wall hit, surface flag, ledge probe).</summary>
        public string Why;
        /// <summary>What the simulated attempts did (failures).</summary>
        public string Note = "";
        /// <summary>Failures: the last surface lookup APawn::Mount made (Pawn.MountDebug: the coplanar chain), for debugging.</summary>
        public string LastMountCheck;
        public bool Probed => Result == "walk" || Result == "jump" || Result == "fail";
    }

    /// <summary>
    /// K17 (owner 2026-11-13): audit of every climbable ledge. Harry climbs a wall when the BSP surface he walks or jumps
    /// into carries the KW mountable flag (PolyFlags 0x1000; APawn::Mount Engine.dll!0xebc90). For every such wall face of a
    /// map this samples the top edge every 32 units, finds the floor in front, and drives the ported Harry into it in the
    /// real simulation: first walking, then with a running jump. A sample whose ledge is within reach (≤ 130 units above
    /// the feet) and that Harry cannot climb either way is a failure. Faces taller than a jump, or with no floor in front
    /// (the back of a ledge, an unreachable side), are skipped and counted.
    ///   dotnet run --project src/Tools/HP.Coverage -c Release -- --ledges [--maps A,B] [--out docs/reports/hp1-ledges.md]
    /// </summary>
    public static class LedgeAudit
    {
        const float Dt = SimHost.TickSeconds;
        /// <summary>Highest ledge (above the feet) a running jump can reach: MaxMountHeight 96.5 + the jump apex (JumpZ 245).</summary>
        public const float MaxReach = 130f;
        const float Spacing = 32f;
        const int MaxSamplesPerFace = 12;

        public static List<LedgeSample> Run(GameData game, ClassRegistry reg, string map, Action<string> log = null)
        {
            var w = MapSmoke.Load(game, reg, map);
            w.BeginPlay();
            var host = MapSmoke.Host(w, GameId.HP1);
            host.AddPlayer(0);
            var h = host.PawnOf(0) as Pawn;
            var list = new List<LedgeSample>();
            // Broom maps (BroomHarry: MaxMountHeight 0) cannot climb.
            if (h == null || w.Model == null || !(h.MaxMountHeight > 0f)) { log?.Invoke($"{map}: no climbing player"); return list; }
            StoryEngine.StopCutScenes(w);
            // Creatures interrupt the tries (Venomous Tentacula knockback in Lev2_Inc_B, ...): every pawn but the players is
            // removed first, as the reference check does with the UE1 cheat KillPawns (tools/reflauncher/scripts/ledge_ref.py).
            foreach (var a in w.Actors.ToArray())
                if (a is Pawn p && !(p is PlayerPawn) && !p.bDeleteMe) w.DestroyActor(p);
            for (int i = 0; i < 3; i++) Tick(w, default);
            foreach (var s in Samples(w.Model, map, h)) { list.Add(s); }
            foreach (var s in list)
            {
                FindFloor(w, h, s);
                // Beyond a jump: still tried once (a success means the reach estimate is too low).
                if (s.Result == "too high") { if (Try(w, h, s, true)) s.Result = "jump"; continue; }
                if (s.Result != null) continue;
                string lastCheck = null;
                Pawn.MountDebug = m => lastCheck = m;
                s.Result = Try(w, h, s, false) ? "walk" : Try(w, h, s, true) ? "jump" : "fail";
                Pawn.MountDebug = null;
                if (s.Result == "fail" && lastCheck != null) s.LastMountCheck = lastCheck;
                if (s.Result == "fail") s.Why = Diagnose(w, h, s);
            }
            log?.Invoke($"{map}: {list.Count} samples, {list.Count(s => s.Probed)} probed, {list.Count(s => s.Result == "fail")} failed");
            return list;
        }

        /// <summary>
        /// The mountable ledges of a loaded map (any game) that pawn <paramref name="h"/> can reach from a floor in front:
        /// samples with a floor and a standable top whose height is above a step and within <see cref="MaxReach"/>
        /// (FB1119 L67 climb tests use them for HP2).
        /// </summary>
        public static List<LedgeSample> Reachable(World w, Pawn h, string map)
        {
            var list = new List<LedgeSample>();
            if (w.Model == null) return list;
            foreach (var s in Samples(w.Model, map, h)) { FindFloor(w, h, s); if (s.Result == null) list.Add(s); }
            return list;
        }

        static void Tick(World w, DeviceInput d)
        {
            w.SetInput(0, InputMapping.ToUE1(d, Dt));
            w.Tick(Dt);
        }

        /// <summary>Points along the top edge of every mountable wall face (wall: -0.1 &lt; N.z &lt; 0.7, as Mount requires).</summary>
        static IEnumerable<LedgeSample> Samples(BspModel m, string map, Pawn h)
        {
            var faces = new Dictionary<(int, int, int, int), List<int>>();
            for (int i = 0; i < m.Nodes.Length; i++)
            {
                var n = m.Nodes[i];
                if (n.NumVertices < 3 || n.iSurf < 0 || n.iSurf >= m.SurfFlags.Length) continue;
                if ((m.SurfFlags[n.iSurf] & 0x1000u) == 0) continue;
                if (!(-0.1f < n.Plane.Z && n.Plane.Z < 0.7f)) continue;
                // One face = one surface on one plane (coplanar fragments together).
                var key = (n.iSurf, (int)MathF.Round(n.Plane.X * 1000), (int)MathF.Round(n.Plane.Y * 1000), (int)MathF.Round(n.Plane.W));
                if (!faces.TryGetValue(key, out var l)) faces[key] = l = new List<int>();
                l.Add(i);
            }
            foreach (var kv in faces)
            {
                var n0 = m.Nodes[kv.Value[0]];
                var N = new Vector(n0.Plane.X, n0.Plane.Y, n0.Plane.Z);
                var nh = new Vector(N.X, N.Y, 0f);
                float len = nh.Size();
                if (len < 1e-3f) continue;
                nh = nh * (1f / len);
                var T = new Vector(-nh.Y, nh.X, 0f);
                float tmin = float.MaxValue, tmax = float.MinValue;
                foreach (int ni in kv.Value)
                    foreach (var p in Corners(m, ni)) { float t = Dot(p, T); tmin = Math.Min(tmin, t); tmax = Math.Max(tmax, t); }
                float inset = h.CollisionRadius + 2f;
                var ts = new List<float>();
                if (tmax - tmin <= 2f * inset) ts.Add((tmin + tmax) * 0.5f);
                else
                {
                    float span = tmax - tmin - 2f * inset;
                    int count = Math.Min(MaxSamplesPerFace, (int)(span / Spacing) + 1);
                    for (int k = 0; k < count; k++) ts.Add(tmin + inset + (count == 1 ? span * 0.5f : span * k / (count - 1)));
                }
                foreach (float t in ts)
                {
                    // Highest crossing of the vertical line at t with the face's fragments.
                    Vector best = default; bool any = false; int bestNode = -1;
                    foreach (int ni in kv.Value)
                    {
                        var c = Corners(m, ni).ToArray();
                        for (int k = 0; k < c.Length; k++)
                        {
                            var a = c[k]; var b = c[(k + 1) % c.Length];
                            float ta = Dot(a, T), tb = Dot(b, T);
                            if ((ta - t) * (tb - t) > 0f || Math.Abs(tb - ta) < 1e-4f) continue;
                            float f = (t - ta) / (tb - ta);
                            var p = a + (b - a) * f;
                            if (!any || p.Z > best.Z) { best = p; any = true; bestNode = ni; }
                        }
                    }
                    if (!any) continue;
                    yield return new LedgeSample { Map = map, Surf = kv.Key.Item1, Node = bestNode, Edge = best, Normal = nh };
                }
            }
        }

        static IEnumerable<Vector> Corners(BspModel m, int node)
        {
            var n = m.Nodes[node];
            for (int k = 0; k < n.NumVertices; k++) yield return m.Points[m.VertPool[n.iVertPool + k]];
        }

        static float Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        /// <summary>The floor in front of the wall below the edge: a cylinder trace down from just above the edge height.</summary>
        static void FindFloor(World w, Pawn h, LedgeSample s)
        {
            var ext = h.GetCylinderExtent();
            var start = s.Edge + s.Normal * (h.CollisionRadius + 8f) + new Vector(0f, 0f, h.CollisionHeight + 4f);
            if (w.SingleLineCheck(out var hit, h, start - new Vector(0f, 0f, 600f), start, TraceFlags.World, ext) || hit.Normal.Z < 0.7f)
            { s.Result = "no floor"; return; }
            if (hit.Time <= 0f) { s.Result = "no room"; return; }
            // A ledge needs a standable top behind the edge (else the flagged face is the foot of a taller wall).
            var above = s.Edge - s.Normal * (h.CollisionRadius + 4f) + new Vector(0f, 0f, h.CollisionHeight + 48f);
            if (w.SingleLineCheck(out var top, h, above - new Vector(0f, 0f, 64f), above, TraceFlags.World, ext) || top.Time <= 0f ||
                top.Normal.Z < 0.7f || Math.Abs(top.Location.Z - h.CollisionHeight - s.Edge.Z) > 6f)
            { s.Result = "no top"; return; }
            s.Stand = hit.Location + new Vector(0f, 0f, 1f);
            s.Height = s.Edge.Z - (hit.Location.Z - h.CollisionHeight);
            if (s.Height <= h.MaxStepHeight + 2f) s.Result = "step";
            else if (s.Height > MaxReach) s.Result = "too high";
        }

        static bool Mounting(Pawn h) => h.IsInState("FallingMount") || h.IsInState("Mounting") || h.IsInState("MountFinish");

        /// <summary>Places Harry 24 units back from the wall facing it and runs at it (optionally jumping); true when he climbs.</summary>
        static bool Try(World w, Pawn h, LedgeSample s, bool jump)
        {
            StoryEngine.StopCutScenes(w);
            var back = s.Stand + s.Normal * 24f;
            // HP_LEDGE_AT="x y z" (with HP_LEDGE_DEBUG): start from that point instead (e.g. where the original's teleport put Harry).
            bool dbgStart = Environment.GetEnvironmentVariable("HP_LEDGE_DEBUG") == s.Surf.ToString();
            if (dbgStart && Environment.GetEnvironmentVariable("HP_LEDGE_AT") is string at && at.Length > 0)
            {
                var v = at.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                back = new Vector(v[0], v[1], v[2]);
            }
            if (dbgStart) TraceFindSpot(w, h.GetCylinderExtent(), back);
            // Placed as the reference launcher's `teleport` does (ULevel::FarMoveActor with FindSpot), so both start from the
            // same pushed-out spot; without the check Harry can start embedded in a sloped crease and never move (fire1 2513).
            if (!w.FarMoveActor(h, back, false, false) && !w.FarMoveActor(h, back, false, true) && !w.FarMoveActor(h, s.Stand, false, true)) return false;
            if (dbgStart) Console.WriteLine(FormattableString.Invariant($"  {s.Map} {s.Surf} start {h.Location.X:0.00} {h.Location.Y:0.00} {h.Location.Z:0.00}"));
            var face = new Vector(-s.Normal.X, -s.Normal.Y, 0f).Rotation();
            h.Rotation = h.DesiredRotation = new Rotator(0, face.Yaw, 0);
            if (h is PlayerPawn pp) pp.ViewRotation = h.Rotation;
            h.Velocity = h.Acceleration = Vector.Zero;
            if (!h.IsInState("PlayerWalking")) h.GotoState("PlayerWalking");
            h.SetPhysics(EPhysics.PHYS_Walking);
            Tick(w, default);
            // HP_LEDGE_DEBUG=<surf>: per-tick Harry at that surface (comparison with the reference traces, ledge_ref.py).
            bool dbg = Environment.GetEnvironmentVariable("HP_LEDGE_DEBUG") == s.Surf.ToString();
            var oldDebug = Pawn.MountDebug;
            if (dbg) Pawn.MountDebug = m => { Console.WriteLine("    " + m); oldDebug?.Invoke(m); };
            bool mounted = false;
            for (int t = 0; t < 70 && !mounted; t++)
            {
                var d = new DeviceInput { aForward = 1f };
                if (jump && t == 6) { d.Buttons = DeviceButtons.Jump; d.Pressed = DeviceButtons.Jump; }
                if (dbg && t == 3)
                {
                    var fwd = new Vector(-s.Normal.X, -s.Normal.Y, 0f) * 8f;
                    foreach (var hh in w.MultiLineCheck(h.Location + fwd, h.Location, h.GetCylinderExtent(), true, h.Level))
                        Console.WriteLine(FormattableString.Invariant($"    fwd hit {hh.Actor?.ClassName} t {hh.Time:0.000} N {hh.Normal.X:0.00},{hh.Normal.Y:0.00},{hh.Normal.Z:0.00} at {hh.Location.X:0.0},{hh.Location.Y:0.0},{hh.Location.Z:0.0}"));
                    foreach (var hh in w.MultiLineCheck(h.Location + fwd + new Vector(0, 0, 25f), h.Location + new Vector(0, 0, 25f), h.GetCylinderExtent(), true, h.Level))
                        Console.WriteLine(FormattableString.Invariant($"    fwd+25 hit {hh.Actor?.ClassName} t {hh.Time:0.000} N {hh.Normal.X:0.00},{hh.Normal.Y:0.00},{hh.Normal.Z:0.00}"));
                    var from = h.Location + fwd;
                    foreach (var hh in w.MultiLineCheck(from - new Vector(0, 0, h.MaxStepHeight + 2f), from, h.GetCylinderExtent(), true, h.Level))
                        Console.WriteLine(FormattableString.Invariant($"    down hit {hh.Actor?.ClassName} {hh.Actor?.ActorId} t {hh.Time:0.000} N {hh.Normal.X:0.00},{hh.Normal.Y:0.00},{hh.Normal.Z:0.00} coll {hh.Actor?.bCollideActors} block {hh.Actor?.bBlockActors}/{hh.Actor?.bBlockPlayers}"));
                }
                if (dbg) Console.WriteLine(FormattableString.Invariant($"  {s.Map} {s.Surf} {(jump ? "jump" : "walk")} run t{t} {h.Location.X:0.00} {h.Location.Y:0.00} {h.Location.Z:0.00} {h.Physics} {h.GetStateName()} {h.AnimSequence} yaw {h.Rotation.Yaw & 0xFFFF} v {h.Velocity.X:0.0},{h.Velocity.Y:0.0},{h.Velocity.Z:0.0} a {h.Acceleration.X:0.0},{h.Acceleration.Y:0.0} base {h.Base?.ClassName}"));
                Tick(w, d);
                mounted = Mounting(h);
                // A low ledge can be jumped onto without the Mount states (Lev_Tut3b 1230: the original does exactly that);
                // standing on it counts as climbed, the criterion of the reference check (ledge_ref.py).
                if (!mounted && t > 3 && h.Physics == EPhysics.PHYS_Walking && Math.Abs(h.Location.Z - h.CollisionHeight - s.Edge.Z) < 24f &&
                    Dot(h.Location - s.Edge, s.Normal) < h.CollisionRadius)   // over the edge (standing on the lip counts)
                {
                    if (Environment.GetEnvironmentVariable("HP_LEDGE_ONTO") == "1")
                        Console.WriteLine(FormattableString.Invariant($"  onto {s.Map} {s.Surf} {(jump ? "jump" : "walk")} edge {s.Edge.X:0} {s.Edge.Y:0} {s.Edge.Z:0} h {s.Height:0} at t{t}"));
                    return true;
                }
            }
            if (dbg) Pawn.MountDebug = oldDebug;
            if (!mounted) { s.Note += (jump ? " jump:" : " walk:") + "no mount"; return false; }
            // climb96start + climb96end take 161 ticks in the original (Lev2_Fire2 1123); 300 leaves room for every climb.
            for (int t = 0; t < 300 && Mounting(h); t++)
            {
                if (dbg) Console.WriteLine(FormattableString.Invariant($"  {s.Map} {s.Surf} {(jump ? "jump" : "walk")} t{t} {h.Location.X:0.00} {h.Location.Y:0.00} {h.Location.Z:0.00} {h.Physics} {h.GetStateName()} {h.AnimSequence} {h.AnimFrame:0.000} r{h.CollisionRadius} h{h.CollisionHeight} rem {h.RootMotionRemainder.X:0.00},{h.RootMotionRemainder.Y:0.00},{h.RootMotionRemainder.Z:0.00} lf {h.RootMotionLastFrame:0.000}"));
                if (dbg)
                {
                    var into = new Vector(-s.Normal.X, -s.Normal.Y, 0f) * 3f;
                    if (!w.SingleLineCheck(out var bh, h, h.Location + into, h.Location, TraceFlags.World, h.GetCylinderExtent()))
                        Console.WriteLine(FormattableString.Invariant($"    into-wall hit {bh.Actor?.ClassName} item {bh.Item} t {bh.Time:0.000} N {bh.Normal.X:0.000},{bh.Normal.Y:0.000},{bh.Normal.Z:0.000} at {bh.Location.X:0.00},{bh.Location.Y:0.00},{bh.Location.Z:0.00}"));
                }
                Tick(w, default);
            }
            // Climbed: standing on top of the ledge (feet near the edge height).
            if (dbg) Console.WriteLine(FormattableString.Invariant($"  {s.Map} {s.Surf} {(jump ? "jump" : "walk")} end {h.Location.X:0.00} {h.Location.Y:0.00} {h.Location.Z:0.00} {h.Physics} {h.GetStateName()}"));
            float feet = h.Location.Z - h.CollisionHeight;
            bool ok = !Mounting(h) && Math.Abs(feet - s.Edge.Z) < 24f;
            if (!ok) s.Note += FormattableString.Invariant($" {(jump ? "jump" : "walk")}:mounted, feet {feet:0} vs edge {s.Edge.Z:0}");
            return ok;
        }

        /// <summary>HP_LEDGE_DEBUG: World.FindSpot step by step (AdjustSpot traces), to compare with the reference teleport.</summary>
        static void TraceFindSpot(World w, Vector e, Vector loc)
        {
            string V(Vector v) => FormattableString.Invariant($"({v.X:0.00},{v.Y:0.00},{v.Z:0.00})");
            void Adj(Vector dest, float len)
            {
                w.SingleLineCheck(out var hit, null, dest, loc, TraceFlags.Movers | TraceFlags.Level, Vector.Zero);
                string from = V(loc);
                if (hit.Time < 1f) loc = loc + hit.Normal * ((1.05f - hit.Time) * len);
                Console.WriteLine(FormattableString.Invariant($"    adjust {from} -> {V(dest)}: t {hit.Time:0.000} N {V(hit.Normal)} {hit.Actor?.ClassName} => {V(loc)}"));
            }
            for (int i = -1; i < 2; i += 2)
            {
                Adj(new Vector(loc.X + i * e.X, loc.Y, loc.Z), e.X);
                Adj(new Vector(loc.X, loc.Y + i * e.Y, loc.Z), e.Y);
                Adj(new Vector(loc.X, loc.Y, loc.Z + i * e.Z), e.Z);
            }
            bool fits = w.SinglePointCheck(out var ph, loc, e, 0, w.Level, false);
            Console.WriteLine(FormattableString.Invariant($"    point check {V(loc)}: {(fits ? "fits" : "blocked by " + ph.Actor?.ClassName + " N " + V(ph.Normal))}"));
        }

        /// <summary>Static replay of APawn::Mount's checks from the stand point (walking into the wall).</summary>
        static string Diagnose(World w, Pawn h, LedgeSample s)
        {
            var ext = h.GetCylinderExtent();
            var from = s.Stand;
            var to = from - s.Normal * 64f;
            w.SingleLineCheck(out var hit, h, to, from, TraceFlags.World, ext);
            if (hit.Time >= 1f) return "no wall hit";
            var sb = new StringBuilder();
            sb.Append(FormattableString.Invariant($"hit {hit.Actor?.ClassName} N=({hit.Normal.X:0.00},{hit.Normal.Y:0.00},{hit.Normal.Z:0.00})"));
            var m = hit.Primitive;
            if (m != null && hit.Item >= 0 && hit.Item < m.Nodes.Length)
            {
                int hn = m == w.Model ? m.HitNode(hit.Item, hit.Location, hit.Normal, Math.Max(ext.X, ext.Z)) : hit.Item;
                int sHit = m.SurfOfNode(hn);
                sb.Append($" surf={sHit} flag={(sHit >= 0 && (m.SurfFlags[sHit] & 0x1000u) != 0 ? 1 : 0)}");
            }
            else sb.Append(" no BSP item");
            // APawn::Mount's ledge probe (PawnPhysics.Mount) from the wall-hit position.
            var loc = hit.Location;
            var into = new Vector(-hit.Normal.X, -hit.Normal.Y, 0f);
            float l2 = into.X * into.X + into.Y * into.Y;
            if (l2 > 1e-8f) into = into * (1f / MathF.Sqrt(l2));
            float mh = h.MaxMountHeight;
            var top = loc + new Vector(0f, 0f, mh);
            float reach = mh * hit.Normal.Z + 2f * h.CollisionRadius;
            var ds = top + into * reach;
            var de = ds - new Vector(0f, 0f, mh) - into * (mh * hit.Normal.Z);
            if (w.SingleLineCheck(out var lh, h, de, ds, TraceFlags.World, ext)) sb.Append("; probe: no ledge within reach");
            else
            {
                sb.Append(FormattableString.Invariant($"; ledge centre z {lh.Location.Z:0} (rise {lh.Location.Z - loc.Z:0}, t {lh.Time:0.00})"));
                var dest = new Vector(lh.Location.X, lh.Location.Y, lh.Location.Z + 2f);
                var riseTo = new Vector(loc.X, loc.Y, dest.Z);
                if (!w.SingleLineCheck(out var r1, h, riseTo, loc, TraceFlags.World, ext)) sb.Append($"; rise blocked by {r1.Actor?.ClassName}");
                else if (!w.SingleLineCheck(out var r2, h, dest, riseTo, TraceFlags.World, ext)) sb.Append($"; over blocked by {r2.Actor?.ClassName}");
                else sb.Append("; probe ok");
            }
            sb.Append(";" + s.Note);
            return sb.ToString();
        }

        /// <summary>
        /// Failures, one per line: map, surf, edge x y z, height, stand x y z (cylinder centre), facing yaw (UE units) — the
        /// start points of the reference-launcher check (the same spot 24 units back from the wall).
        /// </summary>
        public static string FailureTsv(List<LedgeSample> all)
        {
            var sb = new StringBuilder("map\tsurf\tex\tey\tez\theight\tsx\tsy\tsz\tyaw\n");
            foreach (var s in all.Where(s => s.Result == "fail"))
            {
                var back = s.Stand + s.Normal * 24f;
                int yaw = new Vector(-s.Normal.X, -s.Normal.Y, 0f).Rotation().Yaw & 0xFFFF;
                sb.Append(FormattableString.Invariant($"{s.Map}\t{s.Surf}\t{s.Edge.X:0.#}\t{s.Edge.Y:0.#}\t{s.Edge.Z:0.#}\t{s.Height:0.#}\t{back.X:0.#}\t{back.Y:0.#}\t{back.Z:0.#}\t{yaw}\n"));
            }
            return sb.ToString();
        }

        public static string Report(List<LedgeSample> all)
        {
            var sb = new StringBuilder();
            sb.Append("# HP1 climbable-ledge audit (K17)\n\n");
            sb.Append("Generated by `dotnet run --project src/Tools/HP.Coverage -c Release -- --ledges` (HP_AGENT, `-p:ExcludeContent=true`).\n");
            sb.Append("Every wall face with the KW mountable flag (BSP surface PolyFlags 0x1000) is sampled along its top edge every 32 units;\n");
            sb.Append("the ported Harry walks, then jumps, into it from the floor in front. *fail* = ledge within reach (≤ 130 above the feet)\n");
            sb.Append("that he cannot climb. Skips: *no floor* (nothing walkable in front, e.g. the back of a ledge), *no top* (no standable\n");
            sb.Append("top behind the edge: the flagged face is the foot of a taller wall), *step* (low enough to\n");
            sb.Append("step up), *too high* (beyond a jump).\n\n");
            sb.Append("| Map | Faces | Samples | Walk | Jump | Fail | No floor | No top | Step | Too high |\n|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var g in all.GroupBy(s => s.Map))
            {
                int C(string r) => g.Count(s => s.Result == r);
                int faces = g.Select(s => s.Surf).Distinct().Count();
                sb.Append($"| {g.Key} | {faces} | {g.Count()} | {C("walk")} | {C("jump")} | {C("fail")} | {C("no floor") + C("no room")} | {C("no top")} | {C("step")} | {C("too high")} |\n");
            }
            int total = all.Count(s => s.Result == "fail");
            sb.Append($"\nFailures: {total}\n");
            if (total > 0)
            {
                sb.Append("\n| Map | Surf | Edge (x y z) | Height | Normal | Static probe |\n|---|---|---|---|---|---|\n");
                foreach (var s in all.Where(s => s.Result == "fail"))
                    sb.Append(FormattableString.Invariant($"| {s.Map} | {s.Surf} | {s.Edge.X:0} {s.Edge.Y:0} {s.Edge.Z:0} | {s.Height:0} | {s.Normal.X:0.00} {s.Normal.Y:0.00} | {s.Why} |\n"));
            }
            return sb.ToString();
        }
    }
}
