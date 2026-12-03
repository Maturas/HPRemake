using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// hp3content4: kwGame.PathManager and kwGame.PathMarker (work/hp3/src/kwGame/PathManager.uc, PathMarker.uc) — the
// flight tracks of Care of Magical Creatures (HP3_COMC: CoMC_PathManager, Track2..5). A path is a chain of markers
// (each marker's Event names the next); an actor on the path is tracked by the marker whose segment it is in; the
// tether round a segment is an ellipse of the marker's CollisionRadius (width) × CollisionHeight (height).
// Not ported (labelled): the debug drawing (PathMarker.DrawLines/SetupEditorPoints/perimeterPoints, DrawDBug keeps only
// its colour value) — the original draws them through the HUD with bDebug, and the perimeter points are used by nothing
// else; UnrealScript's Accessed-None reads (a marker without a next one) are spelled out as zero results.
namespace HP.Game.HP3.kwGame
{
    public partial class PathMarker
    {
        /// <summary>PathMarker.PreBeginPlay: the next marker is the first PathMarker tagged with this one's Event; the
        /// segment vector and length; the next one's PrevOnPath; the tether = CollisionRadius × CollisionHeight.</summary>
        public override void Global_PreBeginPlay()
        {
            if (!Event.IsNone)
                foreach (var pm in AllActors<PathMarker>(Event)) { NextOnPath = pm; break; }
            fTetherWidth = CollisionRadius;
            fTetherHeight = CollisionHeight;
            if (NextOnPath != null)
            {
                vPathVec = NextOnPath.Location - Location;
                fPathLength = VSize(vPathVec);
                NextOnPath.PrevOnPath = this;
            }
        }

        /// <summary>PathMarker.BeginPlay: the last marker takes its predecessor's segment; the axes X (the segment),
        /// Y (right of it), Z (up); SetTimer(1, false) (no Timer in the class). The perimeter points (debug lines) are
        /// not computed (labelled above).</summary>
        public override void Global_BeginPlay()
        {
            if (NextOnPath == null && PrevOnPath != null)
            {
                vPathVec = PrevOnPath.vPathVec;
                fPathLength = PrevOnPath.fPathLength;
            }
            X = vPathVec;
            var Left = Normal(Vector.Cross(vPathVec, new Vector(0f, 0f, 1f)));
            Y = -Left;
            Z = new Vector(0f, 0f, 1f);
            SetTimer(1f, false);
        }

        /// <summary>PathMarker.DrawDBug: the debug colour (drawing not ported).</summary>
        public virtual void DrawDBug(float ColorMod) { fColorMod = ColorMod; }

        /// <summary>PathMarker.GetPctOfPathByLocation: how far along the segment the point's projection is (0..1 inside).</summary>
        public virtual float GetPctOfPathByLocation(Vector queryPoint) =>
            Dot(ClosestPointOnPath(queryPoint) - Location, Normal(vPathVec)) / fPathLength;

        public virtual Vector GetPointOnPathFromPct(float Pct) => Location + vPathVec * Pct;

        /// <summary>PathMarker.ClosestPointOnPath: the projection onto the segment, clamped to its ends.</summary>
        public virtual Vector ClosestPointOnPath(Vector queryPoint)
        {
            if (Dot(queryPoint - Location, vPathVec) < 0f) return Location;
            var next = LocationOf(NextOnPath);
            if (Dot(queryPoint - next, vPathVec) > 0f) return next;
            return Location + vPathVec * (Dot(Normal(vPathVec), queryPoint - Location) / fPathLength);
        }

        /// <summary>PathMarker.GetDirByPct: with bUsePathSizeScalingForDirection the direction between the points at Pct
        /// on this and the next segment, else a blend of the two segment directions; no next marker → zero.</summary>
        public virtual Vector GetDirByPct(float Pct)
        {
            if (NextOnPath == null) return Vector.Zero;
            if (bUsePathSizeScalingForDirection)
            {
                var EndPoint = NextOnPath.Location + NextOnPath.vPathVec * Pct;
                var startPoint = Location + vPathVec * Pct;
                return Normal(EndPoint - startPoint);
            }
            return Normal(vPathVec) * Pct + Normal(NextOnPath.vPathVec) * (1f - Pct);
        }

        public virtual Vector GetDirByLocation(Vector queryPoint) => GetDirByPct(GetPctOfPathByLocation(queryPoint));

        /// <summary>PathMarker.NearestPointOnPerimeter: from the closest point on the path toward the query point, out to
        /// the tether ellipse (width fTetherWidth along Y, height fTetherHeight along Z). The original's adjusted
        /// width/height (blended with the next marker) are computed and unused; a point on the path divides by zero
        /// (NaN, as the original's float division).</summary>
        public virtual Vector NearestPointOnPerimeter(Vector queryPoint)
        {
            var PointOnPath = ClosestPointOnPath(queryPoint);
            var vFromPathToPoint = queryPoint - PointOnPath;
            float horizComponent = Dot(Normal(vFromPathToPoint), Y);
            float vertComponent = Dot(Normal(vFromPathToPoint), Z);
            float normalScale = horizComponent * horizComponent / (fTetherWidth * fTetherWidth) + vertComponent * vertComponent / (fTetherHeight * fTetherHeight);
            return PointOnPath + Normal(vFromPathToPoint) / (float)System.Math.Sqrt(normalScale);
        }
    }

    public partial class PathManager
    {
        static float PctOf(PathMarker m, Vector q) => m == null ? 0f : m.GetPctOfPathByLocation(q);

        /// <summary>PathManager.PostBeginPlay: the tracked actors' markers/actors by tag; the marker chain from the one
        /// tagged StartingPathTag along NextOnPath, up to (not including) EndingPathTag or back to the start (a premature
        /// loop back stops the chain, logged in the original); bActive → SetActiveProps.</summary>
        public override void Global_PostBeginPlay()
        {
            for (int i = 0; i < ActorsOnPath.Count; i++)
            {
                var info = ActorsOnPath[i];
                if (!info.PathMarkerTag.IsNone && !info.ActorTag.IsNone)
                {
                    info.currMarker = null;
                    foreach (var m in AllActors<PathMarker>(info.PathMarkerTag)) { info.currMarker = m; break; }
                    info.PathActor = null;
                    foreach (var a in AllActors<Actor>(info.ActorTag)) { info.PathActor = a; break; }
                    ActorsOnPath[i] = info;
                }
            }
            PathMarker starting = null;
            foreach (var m in AllActors<PathMarker>())
                if (m.Tag == StartingPathTag) { SetMarker(0, m); break; }
            starting = PathMarkers.Count > 0 ? PathMarkers[0] : null;
            int n = 0;
            var pm = starting;
            while (pm != null)
            {
                pm = pm.NextOnPath;
                if (pm == null) break;
                if (pm.Tag == EndingPathTag || pm == starting) break;
                if (PathMarkers.Contains(pm)) break;   // premature loop back (logged in the original)
                SetMarker(++n, pm);
            }
            if (bActive) SetActiveProps();
        }

        void SetMarker(int i, PathMarker m)
        {
            while (PathMarkers.Count <= i) PathMarkers.Add(null);
            PathMarkers[i] = m;
        }

        /// <summary>PathManager.Trigger: toggle bActive, SetActiveProps.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            bActive = !bActive;
            SetActiveProps();
        }

        /// <summary>
        /// PathManager.SetActiveProps: for every actor — OnEvent(Tag); the tags to show (collision on, visible) and hide
        /// (collision off, hidden) for the new state; the events to trigger for it; every tracked actor back to the first
        /// marker; the markers' debug flag. All of it inside the actor loop, as the original (the events are triggered
        /// once per actor in the level). Inactive: the tracked actors are forgotten.
        /// </summary>
        public virtual void SetActiveProps()
        {
            var show = bActive ? TagsToShowWhenActive : TagsToShowWhenInActive;
            var hide = bActive ? TagsToHideWhenActive : TagsToHideWhenInActive;
            var events = bActive ? EventsToTriggerWhenActive : EventsToTriggerWhenInActive;
            foreach (var A in AllActors<Actor>())
            {
                Hp3Game.ActorOnEvent(A, Tag);
                for (int i = 0; i < show.Count; i++)
                    if (A.Tag == show[i]) { A.SetCollision(true, true, true); A.bHidden = false; }
                for (int i = 0; i < hide.Count; i++)
                    if (A.Tag == hide[i]) { A.SetCollision(false, false, false); A.bHidden = true; }
                for (int i = 0; i < events.Count; i++) TriggerEvent(events[i], this, null);
                for (int i = 0; i < ActorsOnPath.Count; i++)
                {
                    var info = ActorsOnPath[i];
                    info.currMarker = PathMarkers.Count > 0 ? PathMarkers[0] : null;
                    ActorsOnPath[i] = info;
                }
                for (int i = 0; i < PathMarkers.Count; i++) if (PathMarkers[i] != null) PathMarkers[i].bDebug = bActive;
            }
            if (!bActive) ActorsOnPath.Clear();
        }

        /// <summary>PathManager.ActorPathInfo: the actor's entry (its marker moved to startMarker when given), else a new
        /// entry at startMarker or the first marker.</summary>
        public virtual PathActorInfo ActorPathInfo(Actor toAdd, PathMarker startMarker = null)
        {
            for (int i = 0; i < ActorsOnPath.Count; i++)
            {
                if (ActorsOnPath[i].PathActor == toAdd)
                {
                    if (startMarker != null)
                    {
                        var info = ActorsOnPath[i];
                        info.currMarker = startMarker;
                        ActorsOnPath[i] = info;
                    }
                    return ActorsOnPath[i];
                }
            }
            var newMatch = new PathActorInfo { PathActor = toAdd };
            newMatch.currMarker = startMarker ?? (PathMarkers.Count > 0 ? PathMarkers[0] : null);
            ActorsOnPath.Add(newMatch);
            return newMatch;
        }

        /// <summary>
        /// PathManager.GetNodeByActor: from the actor's recorded marker — past its end (or nearer the next segment) and
        /// inside the next one → the next; before its start and inside the previous → the previous; inside → itself;
        /// else the closest marker of the whole path (by distance to its perimeter), recorded.
        /// </summary>
        public virtual PathMarker GetNodeByActor(Actor requestor)
        {
            if (requestor == null) return null;
            var infoForRequestor = ActorPathInfo(requestor);
            PathMarker tempNode;
            float PctOnPath, ftemp;
            if (infoForRequestor.currMarker != null)
            {
                tempNode = infoForRequestor.currMarker;
                PctOnPath = tempNode.GetPctOfPathByLocation(requestor.Location);
                if (PctOnPath > 1f || (tempNode.NextOnPath != null && tempNode.NextOnPath.GetPctOfPathByLocation(requestor.Location) > 1f - PctOnPath))
                {
                    ftemp = PctOf(tempNode.NextOnPath, requestor.Location);
                    if (ftemp >= 0f && ftemp <= 1f)
                    {
                        ActorPathInfo(requestor, tempNode.NextOnPath);
                        return tempNode.NextOnPath;
                    }
                }
                if (PctOnPath < 0f && tempNode.PrevOnPath != null)
                {
                    ftemp = tempNode.PrevOnPath.GetPctOfPathByLocation(requestor.Location);
                    if (ftemp >= 0f && ftemp <= 1f)
                    {
                        ActorPathInfo(requestor, tempNode.PrevOnPath);
                        return tempNode.PrevOnPath;
                    }
                }
                if (PctOnPath >= 0f && PctOnPath <= 1f)
                {
                    ActorPathInfo(requestor, tempNode);
                    return tempNode;
                }
            }
            tempNode = GetClosestPathMarker(requestor.Location);
            ActorPathInfo(requestor, tempNode);
            return tempNode;
        }

        /// <summary>PathManager.GetClosestPathMarker: the marker whose perimeter is nearest the point.</summary>
        public virtual PathMarker GetClosestPathMarker(Vector queryPoint)
        {
            PathMarker closestNode = null;
            float closestDist = 0f;
            for (int i = 0; i < PathMarkers.Count; i++)
            {
                if (PathMarkers[i] == null) continue;
                float ftemp = VSize(PathMarkers[i].NearestPointOnPerimeter(queryPoint) - queryPoint);
                if (closestNode == null || ftemp < closestDist) { closestNode = PathMarkers[i]; closestDist = ftemp; }
            }
            return closestNode;
        }

        public virtual bool OnPath(Actor requestor) => requestor != null && GetNodeByActor(requestor) != null;

        public virtual float GetPctOfPathByActor(Actor requestor)
        {
            var Closest = GetNodeByActor(requestor);
            return Closest != null ? Closest.GetPctOfPathByLocation(requestor.Location) : 0f;
        }

        public virtual Vector ClosestPointOnPath(Actor requestor)
        {
            var Closest = GetNodeByActor(requestor);
            return Closest != null ? Closest.ClosestPointOnPath(requestor.Location) : Vector.Zero;
        }

        public virtual Vector GetDirByActor(Actor requestor)
        {
            var Closest = GetNodeByActor(requestor);
            return Closest != null ? Closest.GetDirByLocation(requestor.Location) : Vector.Zero;
        }

        public virtual Vector NearestPointOnPerimeter(Actor requestor)
        {
            var Closest = GetNodeByActor(requestor);
            return Closest != null ? Closest.NearestPointOnPerimeter(requestor.Location) : Vector.Zero;
        }

        /// <summary>PathManager.Tick: while active, the hero's marker (tracked) gets the debug colour.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bActive && GetNodeByActor(Level.PlayerHeroActor) != null) GetNodeByActor(Level.PlayerHeroActor).DrawDBug(1f);
        }
    }

    public static partial class Hp3Game
    {
        /// <summary>
        /// Engine.Actor.OnEvent sent to any actor (PathManager.SetActiveProps: <c>A.OnEvent(Tag)</c>). The simulation has
        /// no common Actor.OnEvent: the classes that declare one are dispatched here; anything else runs Actor.OnEvent
        /// (EnableSpellTarget / DisableSpellTarget → bProjTarget). hp3content4.
        /// </summary>
        public static void ActorOnEvent(Actor A, Name E)
        {
            switch (A)
            {
                case KWPawn p: p.OnEvent(E); return;
                case HP.Game.HP3.HGame.HippoRing r: r.OnEvent(E); return;
                case HP.Game.HP3.HGame.SpellTrigger s: s.OnEvent(E); return;
                case KWAIController c: c.OnEvent(E); return;
                case KWHeroController h: h.OnEvent(E); return;
                case KWMiniGame g: g.OnEvent(E); return;
                case HP.Game.HP3.HGame.DementorEncounter d: d.OnEvent(E); return;
                case HP.Game.HP3.HGame.DementorManager dm: dm.OnEvent(E); return;
                case HP.Game.HP3.HGame.PatronumSpell ps: ps.OnEvent(E); return;
                case HP.Game.HP3.HGame.WeaponWand w: w.OnEvent(E); return;
            }
            if (E == "EnableSpellTarget") A.bProjTarget = true;
            else if (E == "DisableSpellTarget") A.bProjTarget = false;
        }
    }
}
