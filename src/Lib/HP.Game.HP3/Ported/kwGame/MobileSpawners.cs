using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

// H3.11 round 4 (hp3next): the mobile spawners — students walking the Hogwarts Express corridors.
// kwGame.GenericMobileSpawner (work/hp3/src/kwGame/GenericMobileSpawner.uc), its inline kwGame.SpawnerData objects
// (SpawnerData.uc; loaded from the map by the LevelLoader's UE2 subobject support, H3.5), kwGame.Route (Route.uc),
// kwGame.DespawnDelegate (DespawnDelegate.uc), KWPawn.Despawn/SafeForDespawn/KWRemoveShadow (KWPawn.uc 679, 3461),
// BaseCam.CameraCanSeeYou (BaseCam.uc 1608) and the controller's route following: KWAIController.Init/FollowRoute,
// state StateMoving and state StateRouting (KWAIController.uc 140, 540, 1446, 1815).
// **Not the original (labelled):**
// * KWGame.DespawnDel is spawned on first use (KWGame.PreBeginPlay spawns it; HP3's GameInfo is not an actor here).
// * actorReachable/pointReachable are taken as true and FindPathToward/FindPathTo are not used (UE2 reach specs are not
//   ported): a route walks straight from waypoint to waypoint (the designers place route points in line of sight).
// * Level.DetailMode is taken as high (iLowEndMaxNumberOfSpawns unused).
// * GetActorFromLabel = the first actor whose Label matches (ignoring case).
// * StateRouting extends StateMoving: the scaffold does not model a state extending another state of the same class, so
//   StateMoving's functions and code are shared helpers both states call.
namespace HP.Game.HP3.kwGame
{
    public partial class GenericMobileSpawner
    {
        /// <summary>Not the original (snapshot keeping): HPGenericStudentData's one-time random walk/run pick per data
        /// object (the data objects are map subobjects outside the snapshot).</summary>
        public System.Collections.Generic.List<int> SpawnerDataMovementPick = new System.Collections.Generic.List<int>();

        /// <summary>GenericMobileSpawner.PostBeginPlay: Super; low detail → the low-end maximum (not modelled, see the
        /// file note); OriginalSpawnMode; SpawnAtStart spawns the maximum at once; TriggerOnOff starts as Staggered.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            OriginalSpawnMode = SpawnMode;
            if (SpawnMode == eSpawnMode.SpawnMode_SpawnAtStart)
            {
                GenerateRouteArray();
                for (int i = 0; i < iMaxNumberOfSpawns; i++) SpawnMobile(Rand(SpawnerDataArray.Count));
            }
            else if (SpawnMode == eSpawnMode.SpawnMode_TriggerOnOffStaggerSpawn) SpawnMode = eSpawnMode.SpawnMode_StaggeredSpawn;
        }

        /// <summary>GenericMobileSpawner.Tick: staggered spawning — every iMin..iMax seconds while below the maximum.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (SpawnMode != eSpawnMode.SpawnMode_StaggeredSpawn) return;
            fTimeSinceLastSpawn -= DeltaTime;
            if (fTimeSinceLastSpawn < 0f && iCurrentNumberOfSpawns < iMaxNumberOfSpawns)
            {
                SpawnMobile(Rand(SpawnerDataArray.Count));
                fTimeSinceLastSpawn = iMinTimeBetweenSpawns + Rand(iMaxTimeBetweenSpawns - iMinTimeBetweenSpawns);
            }
        }

        /// <summary>GenericMobileSpawner.SpawnMobile: FancySpawn the data's class here, let the data place it
        /// (SetSpawnedProperties), count it; the finite limit stops (or re-arms) the spawning.</summary>
        public virtual void SpawnMobile(int Index)
        {
            if (iCurrentNumberOfSpawns >= iMaxNumberOfSpawns) return;
            if (Index < 0 || Index >= SpawnerDataArray.Count) return;   // the original tests Index > Length (reads None past the end)
            var data = SpawnerDataArray[Index];
            if (data == null) return;
            var A = FancySpawn(data.GoodieToSpawn);
            if (A == null) return;
            if (!data.SetSpawnedProperties(this, A)) return;
            while (SpawnedMobile.Count <= iCurrentNumberOfSpawns) SpawnedMobile.Add(null);
            SpawnedMobile[iCurrentNumberOfSpawns] = A;
            iCurrentNumberOfSpawns++;
            iTotalSpawns++;
            if (iFiniteSpawnLimit != 0 && iFiniteSpawnLimit == iTotalSpawns)
                SpawnMode = OriginalSpawnMode == eSpawnMode.SpawnMode_RepeatTriggerStaggerSpawn ? OriginalSpawnMode : eSpawnMode.SpawnMode_DoNotSpawn;
        }

        /// <summary>GenericMobileSpawner.Trigger: start a triggered spawner, re-arm a repeat one, toggle an on/off one.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (SpawnMode == eSpawnMode.SpawnMode_TriggeredStaggeredSpawn) SpawnMode = eSpawnMode.SpawnMode_StaggeredSpawn;
            else if (SpawnMode == eSpawnMode.SpawnMode_RepeatTriggerStaggerSpawn)
            {
                SpawnMode = eSpawnMode.SpawnMode_StaggeredSpawn;
                iTotalSpawns = 0;
            }
            else if (OriginalSpawnMode == eSpawnMode.SpawnMode_TriggerOnOffStaggerSpawn)
            {
                if (SpawnMode == eSpawnMode.SpawnMode_StaggeredSpawn) SpawnMode = eSpawnMode.SpawnMode_DoNotSpawn;
                else if (SpawnMode == eSpawnMode.SpawnMode_DoNotSpawn) SpawnMode = eSpawnMode.SpawnMode_StaggeredSpawn;
            }
        }

        /// <summary>GenericMobileSpawner.GenerateRouteArray: every Route of the level, once.</summary>
        public virtual void GenerateRouteArray()
        {
            if (bFilledRouteArray) return;
            bFilledRouteArray = true;
            foreach (var r in XLevel.AllActors<Route>()) RouteArray.Add(r);
        }

        /// <summary>GenericMobileSpawner.SpawnExpired: forget the spawn (one fewer alive).</summary>
        public virtual void SpawnExpired(Actor ExpiredSpawn)
        {
            int i = SpawnedMobile.IndexOf(ExpiredSpawn);
            if (i >= 0) SpawnedMobile.RemoveAt(i);
            iCurrentNumberOfSpawns--;
        }
    }

    public partial class SpawnerData
    {
        /// <summary>SpawnerData.SetSpawnedProperties: routed spawns are placed on their route; others seen by the camera
        /// (unless bSpawnWhileSeen) are destroyed.</summary>
        public virtual bool SetSpawnedProperties(GenericMobileSpawner Spawner, Actor SpawnedActor)
        {
            if (SpawnedActorBehavior == ESpawnedActorBehavior.SpawnedActorBehavior_Route) return SetUpRouting(Spawner, SpawnedActor);
            if (!bSpawnWhileSeen && CameraCanSeeYou(SpawnedActor))
            {
                SpawnedActor.Destroy();
                return false;
            }
            return true;
        }

        /// <summary>
        /// SpawnerData.SetUpRouting: a random route of RouteNameArray; with bSpawnAtOptimalPointAlongRoute the pawn goes to
        /// the route point nearest the camera that the camera cannot see (FirstStopOnRoute = its tag); else up to
        /// iNumberOfPlacementAttempts tries at a route's first point. Not placed → destroyed; placed → a KWAIController
        /// (which follows the route, KWAIController.Init).
        /// </summary>
        public virtual bool SetUpRouting(GenericMobileSpawner Spawner, Actor SpawnedActor)
        {
            int Counter = 0;
            bool bCannotBeSeen = false;
            if (!(SpawnedActor is KWPawn kp)) return false;
            if (SpawnedActorBehavior == ESpawnedActorBehavior.SpawnedActorBehavior_Route && RouteNameArray.Count > 0)
            {
                Spawner.GenerateRouteArray();
                if (Spawner.bSpawnAtOptimalPointAlongRoute)
                {
                    kp.RouteName = RouteNameArray[SpawnedActor.Rand(RouteNameArray.Count)];
                    for (int i = 0; i < Spawner.RouteArray.Count; i++)
                    {
                        if (!EqI(kp.RouteName, Spawner.RouteArray[i].NameOfRoute)) continue;
                        float dClosest = 9999999f;
                        Actor aClosest = null;
                        var aRoute = Spawner.RouteArray[i];
                        var Camera = Hp3Game.GetHeroController(SpawnedActor.XLevel)?.Camera;
                        if (Camera != null)
                            foreach (var wp in aRoute.wPoints)
                            {
                                if (wp == null) continue;
                                float D = (wp.Location - Camera.Location).Size();
                                if (D < dClosest && !Camera.CameraCanSeeYou(wp.Location))
                                {
                                    dClosest = D;
                                    aClosest = wp;
                                }
                            }
                        if (aClosest != null)
                        {
                            Hp3Game.FancySetLocation(SpawnedActor, aClosest.Location);
                            kp.FirstStopOnRoute = aClosest.Tag.Text;
                            bCannotBeSeen = true;
                        }
                        break;
                    }
                }
                else
                {
                    while (Counter < iNumberOfPlacementAttempts)
                    {
                        kp.RouteName = RouteNameArray[SpawnedActor.Rand(RouteNameArray.Count)];
                        for (int i = 0; i < Spawner.RouteArray.Count; i++)
                        {
                            if (!EqI(kp.RouteName, Spawner.RouteArray[i].NameOfRoute)) continue;
                            var first = Spawner.RouteArray[i].wPoints.Count > 0 ? Spawner.RouteArray[i].wPoints[0] : null;
                            if (first != null)
                            {
                                SpawnedActor.SetLocation(first.Location);
                                if (bSpawnWhileSeen || !CameraCanSeeYou(SpawnedActor))
                                {
                                    Counter = iNumberOfPlacementAttempts;
                                    bCannotBeSeen = true;
                                }
                            }
                            break;
                        }
                        Counter++;
                    }
                }
                if (!bCannotBeSeen)
                {
                    SpawnedActor.Destroy();
                    return false;
                }
                kp.CreateKWAIController();
            }
            return true;
        }

        /// <summary>SpawnerData.CameraCanSeeYou: not when farther than FarEnoughAwayToSpawn, else the camera's cone.</summary>
        public virtual bool CameraCanSeeYou(Actor SpawnedActor)
        {
            if (TooFarFromCamera(SpawnedActor)) return false;
            var Camera = Hp3Game.GetHeroController(SpawnedActor.XLevel)?.Camera;
            return Camera != null && Camera.CameraCanSeeYou(SpawnedActor.Location);
        }

        /// <summary>SpawnerData.TooFarFromCamera: farther than FarEnoughAwayToSpawn from the camera.</summary>
        public virtual bool TooFarFromCamera(Actor SpawnedActor)
        {
            var Camera = Hp3Game.GetHeroController(SpawnedActor.XLevel)?.Camera;
            if (Camera == null) return true;
            return (SpawnedActor.Location - Camera.Location).Size() > FarEnoughAwayToSpawn;
        }
    }

    public partial class Route
    {
        /// <summary>Route.PreBeginPlay: Super; MakeWayPoints.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            MakeWayPoints();
        }

        /// <summary>Route.MakeWayPoints: every actor tagged with each waypoint name, in order.</summary>
        public virtual void MakeWayPoints()
        {
            foreach (var tag in Waypoints)
            {
                if (tag.IsNone) continue;
                foreach (var A in XLevel.AllActors<Actor>())
                    if (A.Tag == tag) wPoints.Add(A);
            }
        }

        public virtual Actor GetFirstGoal() => wPoints.Count > 0 ? wPoints[0] : null;

        public virtual Actor GetLastGoal() => wPoints.Count > 0 ? wPoints[wPoints.Count - 1] : null;

        /// <summary>Route.GetNextGoal: the point after PrevGoal (wrapping round to the first), the first for None.</summary>
        public virtual Actor GetNextGoal(Actor PrevGoal)
        {
            if (PrevGoal == null) return wPoints.Count > 0 ? wPoints[0] : null;
            for (int i = 0; i < wPoints.Count; i++)
                if (wPoints[i] == PrevGoal) return wPoints[(i + 1) % wPoints.Count];
            return null;
        }

        public virtual Actor FindNextPath(Controller C, Actor LastGoal, Actor StartingActor = default) => null;

        /// <summary>Route.ActorNearSubsequentNodes: is TestActor within Distance of StartNode or a later point.</summary>
        public virtual bool ActorNearSubsequentNodes(Actor TestActor, Actor StartNode, float Distance)
        {
            bool bPastStartNode = false;
            if (StartNode == null && wPoints.Count > 0) StartNode = wPoints[0];
            for (int i = 0; i < wPoints.Count; i++)
            {
                if (wPoints[i] == StartNode) bPastStartNode = true;
                if (bPastStartNode && (wPoints[i].Location - TestActor.Location).Size() < Distance) return true;
            }
            return false;
        }
    }

    public partial class DespawnDelegate
    {
        /// <summary>
        /// DespawnDelegate.Tick: each pawn's time runs down, then it despawns (Despawn; refused → try again in 1 s); a
        /// pawn the camera has seen and then lost gets 4 s. Empty → Tick off.
        /// </summary>
        public override void Global_Tick(float dtime)
        {
            if (DespawnInfos.Count <= 0)
            {
                Disable("Tick");
                return;
            }
            var cam = Hp3Game.GetHeroController(XLevel)?.Camera;
            for (int i = 0; i < DespawnInfos.Count; i++)
            {
                var info = DespawnInfos[i];
                var key = info.Key;
                if (key != null && !key.bDeleteMe)
                {
                    float newTime = info.Value - dtime;
                    if (newTime <= 0f) newTime = key.Despawn() ? 0f : 1f;
                    else if (info.iSeenPawnStage == 0)
                    {
                        if (cam != null && cam.CameraCanSeeYou(info.Key.Location)) info.iSeenPawnStage = 1;
                    }
                    else if (info.iSeenPawnStage == 1)
                    {
                        if (cam != null && !cam.CameraCanSeeYou(info.Key.Location))
                        {
                            newTime = 4f;
                            info.iSeenPawnStage = 2;
                        }
                    }
                    info.Value = newTime;
                    int j = DespawnInfos.FindIndex(d => d.Key == key);   // the despawn may have changed the list
                    if (j >= 0) DespawnInfos[j] = info;
                }
                else DespawnInfos.RemoveAt(i);
            }
        }

        /// <summary>DespawnDelegate.CleanArray: drop gone pawns (the original's skip-after-remove kept).</summary>
        public virtual void CleanArray()
        {
            for (int i = 0; i < DespawnInfos.Count; i++)
                if (DespawnInfos[i].Key == null || DespawnInfos[i].Key.bDeleteMe) DespawnInfos.RemoveAt(i);
        }

        public virtual float GetValue(KWPawn probeActor)
        {
            if (probeActor == null) return -1f;
            foreach (var d in DespawnInfos) if (d.Key == probeActor) return d.Value;
            return -1f;
        }

        /// <summary>DespawnDelegate.AddActor: a new pawn goes first with its time (a known one gets the new time); Tick on.</summary>
        public virtual void AddActor(KWPawn newActor, float fTime)
        {
            if (newActor == null || newActor.bDeleteMe) return;
            CleanArray();
            for (int i = 0; i < DespawnInfos.Count; i++)
                if (DespawnInfos[i].Key == newActor)
                {
                    var d = DespawnInfos[i];
                    d.Value = fTime;
                    DespawnInfos[i] = d;
                    return;
                }
            DespawnInfos.Insert(0, new PawnDespawnInfo { Key = newActor, Value = fTime });
            Enable("Tick");
        }

        public virtual void RemoveActor(KWPawn oldActor)
        {
            for (int i = 0; i < DespawnInfos.Count; i++)
                if (DespawnInfos[i].Key == oldActor) { DespawnInfos.RemoveAt(i); break; }
            CleanArray();
        }
    }

    public static partial class Hp3Game
    {
        /// <summary>KWGame(Level.Game).DespawnDel (spawned on first use, see the file note).</summary>
        public static DespawnDelegate DespawnDel(World w)
        {
            var m = w.AllActors<DespawnDelegate>().FirstOrDefault(a => !a.bDeleteMe);
            return m ?? w.Level?.Spawn(typeof(DespawnDelegate)) as DespawnDelegate;
        }

        /// <summary>Engine.Actor.GetActorFromLabel (native; see the file note): the first actor with that Label.</summary>
        public static Actor GetActorFromLabel(World w, string label)
        {
            if (w == null || string.IsNullOrEmpty(label)) return null;
            foreach (var a in w.AllActors<Actor>()) if (EqI(a.Label, label)) return a;
            return null;
        }
    }

    public partial class KWPawn
    {
        /// <summary>KWPawn.Despawn: destroyed when safe.</summary>
        public virtual bool Despawn()
        {
            if (SafeForDespawn())
            {
                Destroy();
                return true;
            }
            return false;
        }

        /// <summary>KWPawn.SafeForDespawn: despawnable, alive, and out of the camera's view.</summary>
        public virtual bool SafeForDespawn()
        {
            if (!bDespawnable || bDeleteMe) return false;
            var cam = KWGetCamera();
            return cam == null || !cam.CameraCanSeeYou(Location);
        }

        /// <summary>KWPawn.KWRemoveShadow: the shadow projector goes.</summary>
        public virtual void KWRemoveShadow()
        {
            if (Shadow == null) return;
            Shadow.Destroy();
            Shadow = null;
        }

        /// <summary>KWPawn.CannotReachLastRouteGoal (event): nothing.</summary>
        public virtual void CannotReachLastRouteGoal() { }
    }

    public partial class BaseCam
    {
        /// <summary>BaseCam.CameraCanSeeYou: the point lies within the cone where the view direction · the direction to it
        /// exceeds 0.6 (no occlusion test).</summary>
        public virtual bool CameraCanSeeYou(Vector pos) => UScript.Dot(Rotation.Vector(), UScript.Normal(pos - Location)) > 0.6f;
    }

    // ---- the controller: routes and StateMoving

    public partial class KWAIController
    {
        /// <summary>KWAIController.Init: a pawn with a RouteName follows that Route; no such route → StateWandering.</summary>
        public virtual void Init()
        {
            if (KWPawn == null) KWPawn = Pawn as KWPawn;
            if (KWPawn == null || string.IsNullOrEmpty(KWPawn.RouteName)) return;
            foreach (var temp in XLevel.AllActors<Route>())
                if (EqI(KWPawn.RouteName, temp.NameOfRoute))
                {
                    FollowRoute(temp);
                    return;
                }
            GotoState("StateWandering");
        }

        /// <summary>KWAIController.FollowRoute: stop trailing; the route; no goal; the routing state; SetupRoute.</summary>
        public virtual void FollowRoute(Route aRoute, Name AlternateState = default)
        {
            if (AlternateState.IsNone) AlternateState = new Name("StateRouting");
            if (IsTrailingChar()) StopTrailingLeadChar();
            myRoute = aRoute;
            GoalTarget = null;
            GotoState(AlternateState);
            SetupRoute();
        }

        public virtual bool Global_StateMoving_MoveStraightToGoalIfReachable() => true;
        public virtual void Global_SetupRoute() { }
        public virtual void Global_SetGoalTarget(Actor inGoalTarget) { }
        public virtual void Global_SetGoalPoint(Vector inGoalPoint) { }
        public virtual void Global_DecideGoalTarget() { }
        public virtual void Global_DecideMoveTarget() { }
        public virtual void Global_GoalReached() { }
        public virtual void Global_MoveTargetReached() { }
        public virtual void Global_MoveTargetRepeat() { }
        public virtual void Global_RestartSearchToGoal(bool bOnlySearch) { }
        public virtual void Global_RestartSearchToGoalDelay() { }
        public virtual void Global_StartMoving() { }
        public virtual void Global_StopMoving() { }
        public virtual void Global_MoveToFailed() { }

        /// <summary>KWAIController.FindPathFailed: the goal itself becomes the move target (or the goal point).</summary>
        public virtual void Global_FindPathFailed()
        {
            if (GoalTarget != null) MoveTarget = GoalTarget;
            else movePoint = GoalPoint;
        }

        // StateMoving's functions (shared with StateRouting, see the file note).

        internal void Mv_BeginState() { Pawn?.PlayWaiting(); }

        internal void Mv_EndState() { if (KWPawn != null) KWPawn.GroundSpeed = KWPawn.GroundRunSpeed; }

        internal void Mv_SetGoalTarget(Actor inGoalTarget)
        {
            oldGoalTarget = GoalTarget;
            oldGoalPoint = GoalPoint;
            GoalPoint = Vector.Zero;
            GoalTarget = inGoalTarget;
            RestartSearchToGoal(false);
        }

        internal void Mv_SetGoalPoint(Vector inGoalPoint)
        {
            GoalPoint = inGoalPoint;
            GoalTarget = null;
            RestartSearchToGoal(false);
        }

        internal bool Mv_ReachedDestination(Vector point)
        {
            var d = point - Pawn.Location;
            return d.X * d.X + d.Y * d.Y <= Pawn.CollisionRadius * Pawn.CollisionRadius && Math.Abs(d.Z) <= Pawn.CollisionHeight;
        }

        /// <summary>StateMoving.DecideMoveTarget: the goal when reachable (straight, see the file note), else the path
        /// search; a goal point likewise; nothing found → FindPathFailed.</summary>
        internal void Mv_DecideMoveTarget(bool moveStraightIfReachable)
        {
            if (bInsideDecideMoveTarget) return;
            bInsideDecideMoveTarget = true;
            if (GoalTarget != null)
            {
                // actorReachable: taken as true (see the file note); else the UE2 path search (Navigation.cs).
                MoveTarget = moveStraightIfReachable ? GoalTarget : Hp3Game.FindPathToward(this, GoalTarget);
                if (MoveTarget == null) FindPathFailed();
            }
            else if (!GoalPoint.IsZero())
            {
                movePoint = GoalPoint;   // pointReachable: taken as true
                MoveTarget = null;
            }
            bInsideDecideMoveTarget = false;
        }

        internal void Mv_MoveTargetReached()
        {
            lastFailedMoveTarget = null;
            oldMoveTarget = MoveTarget;
            DecideMoveTarget();
            if (MoveTarget == oldMoveTarget && MoveTarget != null && !GoalPoint.IsZero() && oldGoalTarget == GoalTarget && GoalTarget != null)
                MoveTargetRepeat();
            StartMoving();
        }

        internal void Mv_GoalReached()
        {
            DecideGoalTarget();
            if (!NavigateStateToGoToWhenDone.IsNone) GotoState(NavigateStateToGoToWhenDone);
        }

        internal void Mv_RestartSearchToGoal(bool bOnlySearch)
        {
            DecideMoveTarget();
            if (bOnlySearch) return;
            StartMoving();
        }

        internal void Mv_RestartSearchToGoalDelay()
        {
            MoveTarget = null;
            movePoint = Vector.Zero;
            GotoState(GetStateName(), "Begin");
        }

        internal void Mv_StartMoving()
        {
            if (MoveTarget != null || !movePoint.IsZero()) GotoState(GetStateName(), "Move");
        }

        internal void Mv_StopMoving()
        {
            MoveTarget = null;
            movePoint = Vector.Zero;
            MoveTimer = -1f;
            if (Pawn != null) Pawn.Acceleration = new Vector(0f, 0f, Pawn.Acceleration.Z);
            GotoState(GetStateName(), "stopAction");
        }

        internal void Mv_MoveToFailed()
        {
            RestartSearchToGoal(true);
            if (MoveTarget == null && movePoint.IsZero()) StopMoving();
            else StartMoving();
        }

        internal void Mv_NotifyOnEvent(Name EventName)
        {
            Global_NotifyOnEvent(EventName);
            if (EventName == "ClimbStart" && MoveTimer > 0f) MoveTimer += 1.5f;
        }

        static readonly string[] _movingLabels = { "Begin", "Move", "stopAction" };

        /// <summary>StateMoving code (labels Begin 0, Move 1, stopAction 2): search, then MoveToward the move target (or
        /// MoveTo the point), turning first when bStateMovingTurnBeforeMove and more than 12000 off; success →
        /// GoalReached/MoveTargetReached, failure → MoveToFailed.</summary>
        internal static int MovingCode(KWAIController c, int pc)
        {
            var P = c.Pawn; var K = c.KWPawn;
            if (P == null || K == null) return ActorState.Stop;
            switch (pc)
            {
                case 0: c.Sleep(0.001f); return 10;
                case 10:
                    {
                        int fv = c.FrameVersion;
                        c.RestartSearchToGoal(false);
                        if (c.FrameVersion != fv) return ActorState.Stop;
                        goto case 1;
                    }
                case 1:   // Move:
                    if (c.MoveTarget != null)
                    {
                        if (K.bStateMovingTurnBeforeMove && Math.Abs(RotationDirKw((c.MoveTarget.Location - P.Location).Rotation().Yaw, P.Rotation.Yaw)) > 12000)
                        {
                            P.Acceleration = Vector.Zero;
                            c.TurnToActor(c.MoveTarget);
                            goto case 11;
                        }
                        goto case 12;
                    }
                    if (!c.movePoint.IsZero())
                    {
                        if (K.bStateMovingTurnBeforeMove && Math.Abs(RotationDirKw((c.movePoint - P.Location).Rotation().Yaw, P.Rotation.Yaw)) > 12000)
                        {
                            P.Acceleration = Vector.Zero;
                            c.TurnToPoint(c.movePoint);
                            goto case 21;
                        }
                        goto case 22;
                    }
                    return ActorState.Stop;
                case 11:   // while (turned more than 8000) Sleep(0.1)
                    if (c.MoveTarget != null && Math.Abs(RotationDirKw((c.MoveTarget.Location - P.Location).Rotation().Yaw, P.Rotation.Yaw)) > 8000)
                    {
                        c.Sleep(0.1f);
                        return 11;
                    }
                    goto case 12;
                case 12:
                    if (c.MoveTarget == null) return ActorState.Stop;
                    c.MoveToward(c.MoveTarget, null, false, P.bIsWalking);
                    return 13;
                case 13:
                    {
                        int fv = c.FrameVersion;
                        if (c.bMoveToSuccess)
                        {
                            if (c.MoveTarget == c.GoalTarget) c.GoalReached();
                            else c.MoveTargetReached();
                        }
                        else c.MoveToFailed();
                        return ActorState.Stop;   // stopAction (or the jump the call made)
                    }
                case 21:
                    if (Math.Abs(RotationDirKw((c.movePoint - P.Location).Rotation().Yaw, P.Rotation.Yaw)) > 8000)
                    {
                        c.Sleep(0.1f);
                        return 21;
                    }
                    goto case 22;
                case 22:
                    c.MoveTo(c.movePoint, null, P.bIsWalking);
                    return 23;
                case 23:
                    if (c.bMoveToSuccess)
                    {
                        if (c.GoalPoint == c.movePoint) c.GoalReached();
                        else c.MoveTargetReached();
                    }
                    else c.MoveToFailed();
                    return ActorState.Stop;
                case 2:   // stopAction:
                    return ActorState.Stop;
            }
            return ActorState.Stop;
        }

        public partial class StateMoving
        {
            public override void BeginState(Actor self) => ((KWAIController)self).Mv_BeginState();
            public override void EndState(Actor self) => ((KWAIController)self).Mv_EndState();
            public override void SetGoalTarget(KWAIController self, Actor inGoalTarget) => self.Mv_SetGoalTarget(inGoalTarget);
            public override void SetGoalPoint(KWAIController self, Vector inGoalPoint) => self.Mv_SetGoalPoint(inGoalPoint);
            public override bool ReachedDestination(KWAIController self, Vector point) => self.Mv_ReachedDestination(point);
            public override void DecideGoalTarget(KWAIController self) { }
            public override void DecideMoveTarget(KWAIController self) => self.Mv_DecideMoveTarget(self.StateMoving_MoveStraightToGoalIfReachable());
            public override void MoveTargetReached(KWAIController self) => self.Mv_MoveTargetReached();
            public override void GoalReached(KWAIController self) => self.Mv_GoalReached();
            public override void RestartSearchToGoal(KWAIController self, bool bOnlySearch) => self.Mv_RestartSearchToGoal(bOnlySearch);
            public override void RestartSearchToGoalDelay(KWAIController self) => self.Mv_RestartSearchToGoalDelay();
            public override void StartMoving(KWAIController self) => self.Mv_StartMoving();
            public override void StopMoving(KWAIController self) => self.Mv_StopMoving();
            public override void MoveToFailed(KWAIController self) => self.Mv_MoveToFailed();
            public override void NotifyOnEvent(KWAIController self, Name EventName) => self.Mv_NotifyOnEvent(EventName);
            public override void DrawLines(KWAIController self, HP.Game.HP3.Engine.HUD HUD) { }
            public override string[] Labels => _movingLabels;
            public override int Code(Actor a, int pc) => MovingCode((KWAIController)a, pc);
        }

        /// <summary>
        /// state StateRouting extends StateMoving: SetupRoute (FirstStopOnRoute as a label, else as a tag, else the
        /// route's first point), DecideGoalTarget = the next route point (routes loop), MoveToFailed retries then skips
        /// the point (a whole failed lap → CannotReachLastRouteGoal), MoveTargetRepeat nothing, EndState restores the
        /// pawn's AccelRate. The rest is StateMoving's.
        /// </summary>
        public partial class StateRouting
        {
            public override void BeginState(Actor self) => ((KWAIController)self).Mv_BeginState();
            public override void EndState(Actor self)
            {
                var c = (KWAIController)self;
                c.Mv_EndState();
                if (c.Pawn != null) c.Pawn.AccelRate = Hp3Game.Defaults<Pawn>(c.Pawn.GetType()).AccelRate;
            }
            public override void Tick(Actor self, float DeltaTime) => ((KWAIController)self).Global_Tick(DeltaTime);
            public override void SetGoalTarget(KWAIController self, Actor inGoalTarget) => self.Mv_SetGoalTarget(inGoalTarget);
            public override void SetGoalPoint(KWAIController self, Vector inGoalPoint) => self.Mv_SetGoalPoint(inGoalPoint);
            public override bool ReachedDestination(KWAIController self, Vector point) => self.Mv_ReachedDestination(point);
            public override void DecideMoveTarget(KWAIController self) => self.Mv_DecideMoveTarget(self.StateMoving_MoveStraightToGoalIfReachable());
            public override void MoveTargetReached(KWAIController self) => self.Mv_MoveTargetReached();
            public override void GoalReached(KWAIController self) => self.Mv_GoalReached();
            public override void RestartSearchToGoal(KWAIController self, bool bOnlySearch) => self.Mv_RestartSearchToGoal(bOnlySearch);
            public override void RestartSearchToGoalDelay(KWAIController self) => self.Mv_RestartSearchToGoalDelay();
            public override void StartMoving(KWAIController self) => self.Mv_StartMoving();
            public override void StopMoving(KWAIController self) => self.Mv_StopMoving();
            public override void NotifyOnEvent(KWAIController self, Name EventName) => self.Mv_NotifyOnEvent(EventName);

            public override void SetupRoute(KWAIController self)
            {
                if (self.myRoute == null)
                {
                    self.GotoState(Name.None);
                    return;
                }
                var K = self.KWPawn;
                if (K != null && !string.IsNullOrEmpty(K.FirstStopOnRoute))
                {
                    var tempActor = Hp3Game.GetActorFromLabel(self.XLevel, K.FirstStopOnRoute);
                    if (tempActor != null) self.SetGoalTarget(tempActor);
                    else
                    {
                        K.TempName = new Name(K.FirstStopOnRoute);
                        foreach (var a in self.XLevel.AllActors<Actor>().Where(a => a.Tag == K.TempName).ToList()) self.SetGoalTarget(a);
                    }
                }
                if (self.GoalTarget == null) self.SetGoalTarget(self.myRoute.GetFirstGoal());
            }

            public override void MoveTargetRepeat(KWAIController self) { }

            public override void SkipRouteNode(KWAIController self) => self.SetGoalTarget(self.myRoute.GetNextGoal(self.GoalTarget));

            public override void MoveToFailed(KWAIController self)
            {
                if (self.GoalTarget == null && self.GoalPoint.IsZero())
                {
                    self.StopMoving();
                    self.KWPawn?.CannotReachLastRouteGoal();
                    return;
                }
                var lastMoveTarget = self.MoveTarget;
                self.RestartSearchToGoal(true);
                // actorReachable(MoveTarget): taken as true (see the file note)
                if ((self.MoveTarget == null && self.movePoint.IsZero()) || lastMoveTarget == self.MoveTarget)
                {
                    if (self.GoalTarget == self.lastFailedMoveTarget) self.KWPawn?.CannotReachLastRouteGoal();
                    if (self.lastFailedMoveTarget == null) self.lastFailedMoveTarget = self.GoalTarget;
                    self.SkipRouteNode();
                }
                else self.StartMoving();
            }

            public override void DecideGoalTarget(KWAIController self)
            {
                var A = self.myRoute?.GetNextGoal(self.GoalTarget);
                if (A != null) self.SetGoalTarget(A);
            }

            public override string[] Labels => _movingLabels;
            public override int Code(Actor a, int pc) => MovingCode((KWAIController)a, pc);
        }
    }
}
