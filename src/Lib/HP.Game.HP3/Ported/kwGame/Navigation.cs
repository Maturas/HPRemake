using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Collision;
using HP.Sim.Engine;

// hp3content3: the UE2 path search an HP3 AI controller's FindPathToward runs (HP3 Engine.dll APawn::findPathToward
// !0x104c62e0, APawn::breadthPathTo !0x104c59e0, UReachSpec::supports !0x10333e80, APawn::calcMoveFlags !0x10470bc0,
// AController::SetRouteCache) over the map's navigation network (NavigationPoint.PathList, read by the level loader:
// World.Ue2PathLists). Used by StateMoving.DecideMoveTarget when the state does not move straight to its goal
// (stateLeadingActor), so a guide walks round walls and through doorways between its route points.
// **Not the original (labelled):**
// * Anchors: the original's reachability tests (APawn::actorReachable/pointReachable — a simulated walk) are a line of
//   sight here: the start anchor is the nearest navigation point within MAXPATHDIST (1200, HP3 Default.ini) with a clear
//   zero-extent trace from the pawn (the pawn's cached Anchor and FSortedPathList are not kept); the end anchors are the
//   goal itself when it is a navigation point, else every navigation point within MAXPATHDIST with a clear trace to the
//   goal.
// * The search is a plain Dijkstra over the same edge costs (Distance + the end point's ExtraCost; bBlocked points
//   skipped; specs the pawn's cylinder, move flags and MaxFallSpeed do not support skipped) to the cheapest end anchor —
//   the original's ordered-list breadth search finds the same cheapest path; the weight function's tie-breaks, the
//   200/250-node limits, SpecialCost/bSpecialCost, CheckDetour and SetupSpecialPathAbilities are not modelled. As the
//   original, pruned specs (bPruned) are searched too.
// * calcMoveFlags: R_WALK/R_FLY/R_SWIM/R_JUMP from the pawn's bCan* flags, R_DOOR/R_SPECIAL from the pawn's
//   bCanOpenDoors/bCanDoSpecial (UE2 keeps them on the controller), R_FORCED always, R_LADDER never, R_PLAYERONLY for
//   a player controller.
namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        public const float MaxPathDist = 1200f;

        /// <summary>UE2 Controller.FindPathToward(goal): the next navigation point on the cheapest path from the pawn
        /// toward <paramref name="goal"/>, or the goal itself once the pawn stands at the path's last point (or the
        /// goal's anchor is the pawn's); null when there is no network or no path (the caller's FindPathFailed).</summary>
        public static Actor FindPathToward(Controller c, Actor goal)
        {
            var P = c?.Pawn;
            if (P == null || goal == null) return null;
            var w = P.XLevel;
            if (w == null || w.Ue2PathLists.Count == 0) return null;
            var start = FindAnchor(w, P, P.Location);
            if (start == null) return null;
            var goalNav = goal as NavigationPoint;
            var ends = new HashSet<NavigationPoint>();
            if (goalNav != null) ends.Add(goalNav);
            else foreach (var n in AnchorCandidates(w, P, goal.Location)) ends.Add(n);
            if (ends.Count == 0) return null;
            var path = CheapestPath(w, P, c, start, ends);
            if (path == null) return null;
            // SetRouteCache: the first point, skipped once reached (the anchor the pawn stands at).
            int i = 0;
            while (i < path.Count && PawnReached(P, path[i])) i++;
            if (i >= path.Count) return goal;
            return path[i];
        }

        /// <summary>Not the original (automation, hp3content4): the whole cheapest path FindPathToward walks — from the
        /// pawn's anchor to the end anchor nearest <paramref name="goal"/> — for a test player to follow; null without one.</summary>
        public static List<NavigationPoint> PathToward(Controller c, Actor goal)
        {
            var P = c?.Pawn;
            if (P == null || goal == null || P.XLevel == null || P.XLevel.Ue2PathLists.Count == 0) return null;
            var w = P.XLevel;
            var start = FindAnchor(w, P, P.Location);
            if (start == null) return null;
            var ends = new HashSet<NavigationPoint>();
            if (goal is NavigationPoint gn) ends.Add(gn);
            else foreach (var n in AnchorCandidates(w, P, goal.Location)) ends.Add(n);
            return ends.Count == 0 ? null : CheapestPath(w, P, c, start, ends);
        }

        static bool PawnReached(Pawn P, Actor n)
        {
            var d = n.Location - P.Location;
            return d.X * d.X + d.Y * d.Y <= (P.CollisionRadius + 8f) * (P.CollisionRadius + 8f) && Math.Abs(d.Z) <= P.CollisionHeight + n.CollisionHeight;
        }

        static bool ClearLine(World w, Actor source, Vector from, Vector to)
        {
            w.SingleLineCheck(out var hit, source, to, from, TraceFlags.World, Vector.Zero);
            return hit.Time >= 1f;
        }

        /// <summary>Navigation points with paths within MAXPATHDIST of <paramref name="at"/> in a clear line, nearest first.</summary>
        static List<NavigationPoint> AnchorCandidates(World w, Pawn P, Vector at)
        {
            var list = new List<(float d2, NavigationPoint n)>();
            foreach (var a in w.Actors)
            {
                if (!(a is NavigationPoint n) || n.bDeleteMe || n.bBlocked || !w.Ue2PathLists.ContainsKey(n.ObjectName)) continue;
                float d2 = (n.Location - at).SizeSquared();
                if (d2 < MaxPathDist * MaxPathDist) list.Add((d2, n));
            }
            list.Sort((x, y) => x.d2 != y.d2 ? x.d2.CompareTo(y.d2) : x.n.ActorId.CompareTo(y.n.ActorId));
            var res = new List<NavigationPoint>();
            foreach (var (_, n) in list) if (ClearLine(w, P, at, n.Location)) res.Add(n);
            return res;
        }

        static NavigationPoint FindAnchor(World w, Pawn P, Vector at)
        {
            var c = AnchorCandidates(w, P, at);
            return c.Count > 0 ? c[0] : null;
        }

        /// <summary>APawn::calcMoveFlags (see the file note).</summary>
        public static int CalcMoveFlags(Pawn P, Controller c)
        {
            int f = 256;   // R_FORCED
            if (P.bCanWalk) f |= 1;
            if (P.bCanFly) f |= 2;
            if (P.bCanSwim) f |= 4;
            if (P.bCanJump) f |= 8;
            if (P.bCanOpenDoors) f |= 16;
            if (P.bCanDoSpecial) f |= 32;
            if (c is PlayerController) f |= 512;
            return f;
        }

        static List<NavigationPoint> CheapestPath(World w, Pawn P, Controller c, NavigationPoint start, HashSet<NavigationPoint> ends)
        {
            int radius = (int)MathF.Floor(P.CollisionRadius), height = (int)MathF.Floor(P.CollisionHeight);
            int maxFall = (int)MathF.Floor(P.MaxFallSpeed), flags = CalcMoveFlags(P, c);
            var cost = new Dictionary<NavigationPoint, int> { [start] = 0 };
            var prev = new Dictionary<NavigationPoint, NavigationPoint>();
            var done = new HashSet<NavigationPoint>();
            var open = new SortedSet<(int cost, int id, NavigationPoint n)>(Comparer<(int cost, int id, NavigationPoint n)>.Create((a, b) => a.cost != b.cost ? a.cost.CompareTo(b.cost) : a.id.CompareTo(b.id)));
            open.Add((0, start.ActorId, start));
            while (open.Count > 0)
            {
                var cur = open.Min;
                open.Remove(cur);
                if (!done.Add(cur.n)) continue;
                if (ends.Contains(cur.n))
                {
                    var path = new List<NavigationPoint>();
                    for (var n = cur.n; n != null; n = prev.TryGetValue(n, out var p) ? p : null) path.Add(n);
                    path.Reverse();
                    return path;
                }
                foreach (var spec in w.PathListOf(cur.n))
                {
                    if (!spec.Supports(radius, height, flags, maxFall)) continue;
                    var end = w.NavPointNamed(spec.End);
                    if (end == null || end.bBlocked || done.Contains(end)) continue;
                    int nc = cur.cost + spec.Distance + end.ExtraCost;
                    if (cost.TryGetValue(end, out var oc) && oc <= nc) continue;
                    if (cost.ContainsKey(end)) open.Remove((oc, end.ActorId, end));
                    cost[end] = nc;
                    prev[end] = cur.n;
                    open.Add((nc, end.ActorId, end));
                }
            }
            return null;
        }
    }
}
