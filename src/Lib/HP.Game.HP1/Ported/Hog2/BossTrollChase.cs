using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>Chapter 3 pieces of HPBase.baseHarry: death by the troll's club (M4.3).</summary>
    public partial class baseHarry
    {
        /// <summary>
        /// HPBase.baseHarry.KillHarryWithClub: a club death (bClubDeath) through KillHarry, Harry turned a quarter turn
        /// from the attacker's yaw (rotation and desired rotation).
        /// </summary>
        public virtual void KillHarryWithClub(bool bImmediateDeath, Actor a)
        {
            bClubDeath = true;
            KillHarry(bImmediateDeath);
            int yaw = a.Rotation.Yaw;
            yaw += 65536 / 4;
            var r = Rotation;
            r.Yaw = yaw;
            SetRotation(r);
            DesiredRotation = r;
        }
    }

    /// <summary>Chapter 3 pieces of HPBase.BaseCam: the troll-chase camera (M4.3).</summary>
    public partial class BaseCam
    {
        /// <summary>
        /// HPBase.BaseCam.CheckForReverseCameraCollision: a 128-unit level trace from 5 above the goal along Harry's yaw
        /// (pitch 512), then one twice as long the other way; true when either hits something other than a Harry or a
        /// character (the level only: no actor traces). The rest of the original function is unreachable (after a return).
        /// </summary>
        public virtual bool CheckForReverseCameraCollision(Vector TraceStart)
        {
            var MoveRot = P.Rotation;
            MoveRot.Pitch = 512;
            MoveRot.Roll = 0;
            TraceStart.Z += 5f;
            Vector TraceEnd = ToVector(MoveRot);
            TraceEnd = TraceEnd * 128f;
            TraceEnd = TraceEnd + TraceStart;
            var PossibleVictim = Trace(out _, out _, TraceEnd, TraceStart, false);
            if (PossibleVictim == null || PossibleVictim is baseHarry || PossibleVictim is baseChar)
            {
                TraceEnd = TraceEnd - TraceStart;
                TraceEnd = TraceStart - TraceEnd - TraceEnd;
                PossibleVictim = Trace(out _, out _, TraceEnd, TraceStart, false);
                if (PossibleVictim == null || PossibleVictim is baseHarry || PossibleVictim is baseChar) return false;
            }
            return true;
        }

        /// <summary>state HPBase.BaseCam.TrollChaseState: the camera ahead of Harry looking back past him at the troll.</summary>
        public partial class TrollChaseState
        {
            /// <summary>
            /// HPBase.BaseCam.TrollChaseState.Tick: (special pause → free camera: not ported) keep/find the boss; without
            /// one back to the standard camera; position.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseCam)a;
                if (self.bInSpecialPause)
                {
                    Unported.Call("HPBase.BaseCam.TrollChaseState.Tick(bInSpecialPause)");
                    return;
                }
                self.CheckForBoss();
                if (self.P.BossTarget == null)
                {
                    self.CameraType = ECameraType.CAM_Standard;
                    self.SetCamera();
                    if (!self.IsInState("TrollChaseState")) return; // SetCamera changed the state: this PositionCamera is gone
                }
                self.PositionCamera(DeltaTime);
            }

            /// <summary>
            /// HPBase.BaseCam.TrollChaseState.PositionCamera: Harry stationary-camera mode; the goal is RealCameraDistance
            /// from Harry's eye on the far side from the boss (or DirectionActor) plus the rotated CameraOffset, at Harry's
            /// eye height + CameraHeight; no camera collision near walls (bCollide stays off either way); centred between
            /// the side walls; tracked with throttleTrack/MoveSmooth.
            /// </summary>
            public override void PositionCamera(BaseCam self, float DeltaTime)
            {
                var p = self.P;
                p.bStationary = true;
                self.bCollide = false;
                self.RealCameraDistance = self.CameraDistance;
                if (self.cameraLock != true) self.currentLocation = 0;
                self.cameraLock = true;
                self.returnPitchTime = self.returnPitchTime - DeltaTime;
                self.SmoothPitch(DeltaTime);
                self.LocRot.Pitch = self.campitch;

                Vector TargetPoint = p.Location;
                TargetPoint.Z = p.TargetEyeHeight + TargetPoint.Z + self.CameraHeight;
                if (self.DirectionActor == null) TargetPoint = Normal(TargetPoint - LocationOf(p.BossTarget));
                else TargetPoint = Normal(TargetPoint - self.DirectionActor.Location);
                TargetPoint = TargetPoint * self.RealCameraDistance;
                Vector camDistance = Rot(self.CameraOffset, self.LocRot);
                Vector goalPoint = TargetPoint + p.Location + camDistance;
                goalPoint.Z = p.Location.Z + p.TargetEyeHeight + self.CameraHeight;
                self.CamCountdown = 0f;
                self.bWasAiming = false;
                if (self.CheckForReverseCameraCollision(goalPoint) || !self.CameraCanSee(p)) self.bCollide = false;
                goalPoint = self.CentreCameraBetweenWalls(goalPoint);
                self.TrackingPoint = goalPoint - self.Location;
                self.throttleTrack(DeltaTime);
                self.MoveSmooth(self.TrackingPoint);
                self.SetCollisionState();
            }

            /// <summary>
            /// HPBase.BaseCam.TrollChaseState.CentreCameraBetweenWalls: level traces 512 to each side of the camera's yaw;
            /// the goal moves sideways by half the difference of the two free distances.
            /// </summary>
            public override Vector CentreCameraBetweenWalls(BaseCam self, Vector TraceStart)
            {
                var SideRot = new Rotator(0, self.Rotation.Yaw + 0x4000, 0);
                Vector TraceEnd = ToVector(SideRot);
                TraceEnd = TraceEnd * 512f;
                TraceEnd = TraceEnd + TraceStart;
                float DistanceRight, DistanceLeft;
                var PossibleVictim = self.Trace(out var HitLocation, out _, TraceEnd, TraceStart, false);
                if (PossibleVictim != null) DistanceRight = System.Math.Abs(VSize(HitLocation - TraceStart));
                else DistanceRight = 512f;
                TraceEnd = TraceEnd - TraceStart;
                TraceEnd = TraceStart - TraceEnd;
                PossibleVictim = self.Trace(out HitLocation, out _, TraceEnd, TraceStart, false);
                if (PossibleVictim != null) DistanceLeft = System.Math.Abs(VSize(HitLocation - TraceStart));
                else DistanceLeft = 512f;
                Vector NewGoalPoint = (TraceEnd - TraceStart) * (DistanceLeft - DistanceRight) / (2f * 512f);
                NewGoalPoint += TraceStart;
                return NewGoalPoint;
            }

            /// <summary>HPBase.BaseCam.TrollChaseState.EndState: Harry free again, no boss, the CamTarget seeks.</summary>
            public override void EndState(Actor a)
            {
                var self = (BaseCam)a;
                self.P.MovementMode(false);
                self.P.BossTarget = null;
                self.DirectionActor = null;
                self.P.StandardTarget?.GotoState("seeking");
            }

            /// <summary>
            /// HPBase.BaseCam.TrollChaseState.BeginState: troll-chase camera type; the CamTarget follows the boss (offset
            /// (100,0,50)); height 150, distance 240, no aim offset.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                var p = self.P;
                self.CameraType = ECameraType.CAM_TrollChase;
                p.ClientMessage("Camera switch to Troll chase state");
                if (p.StandardTarget != null)
                {
                    p.StandardTarget.GotoState("BossFollow");
                    p.StandardTarget.TargetOffset = new Vector(100f, 0f, 50f);
                }
                self.CameraHeight = 150.0f;
                self.CameraDistance = 240.0f;
                self.CameraAimOffsetState = Vector.Zero;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.BaseCam.TrollChaseState code: every tick (sleep 0.0005) turn toward Harry.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseCam)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.Sleep(0.0005f);
                        return 2;
                    case 2:
                        self.TurnToward(self.P);
                        return 1;
                }
                return Stop;
            }
        }
    }

    public partial class BaseCam
    {
        /// <summary>
        /// state HPBase.BaseCam.PatrolState: the camera slides along a patrol-point chain beside Harry. Reached on
        /// Lev3_Troll through CameraTrigger0 (its stored CameraState byte 8 is CAM_Patrol in the shipped enum). The
        /// chain starts at the patrol point tagged firstPatrolPointTag; with none found (CameraTrigger's default tag
        /// matches nothing) navP/LastNavP stay None and the original reads their locations as (0,0,0) (Accessed None),
        /// which this port reproduces with LocationOf.
        /// </summary>
        public partial class PatrolState
        {
            /// <summary>HPBase.BaseCam.PatrolState.Tick: (special pause → free camera: not ported) position.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseCam)a;
                if (self.bInSpecialPause)
                {
                    Unported.Call("HPBase.BaseCam.PatrolState.Tick(bInSpecialPause)");
                    return;
                }
                self.PositionCamera(DeltaTime);
            }

            /// <summary>
            /// HPBase.BaseCam.PatrolState.PositionCamera: on the segment LastNavP → navP, CameraDistance ahead of (or
            /// behind) Harry's projection, at Harry's eye height + CameraHeight (eye height on a reverse-collision hit);
            /// tracked; next point once it is nearer to Harry than the camera.
            /// </summary>
            public override void PositionCamera(BaseCam self, float DeltaTime)
            {
                var p = self.P;
                self.bCollide = true;
                if (LocationOf(self.navP) == LocationOf(self.LastNavP)) self.NextPatrolPoint();
                Vector TargetPoint = LocationOf(self.navP) - LocationOf(self.LastNavP);
                float fDistance;
                if (VSize(self.Location - LocationOf(self.LastNavP)) >= VSize(self.Location - p.Location))
                    fDistance = VSize(p.Location - LocationOf(self.LastNavP)) + self.CameraDistance;
                else
                    fDistance = self.CameraDistance - VSize(p.Location - LocationOf(self.LastNavP));
                TargetPoint = TargetPoint * fDistance / VSize(TargetPoint);
                TargetPoint += LocationOf(self.LastNavP);
                TargetPoint.Z = p.TargetEyeHeight + p.Location.Z + self.CameraHeight;
                if (self.CheckForReverseCameraCollision(TargetPoint)) TargetPoint.Z = p.Location.Z + p.TargetEyeHeight;
                self.TrackingPoint = TargetPoint - self.Location;
                self.throttleTrack(DeltaTime);
                self.MoveSmooth(self.TrackingPoint);
                self.CheckPatrolPoint();
                self.bCollide = false;
                self.SetCollisionState();
            }

            /// <summary>HPBase.BaseCam.PatrolState.CheckPatrolPoint: the next point when navP is no farther from Harry than the camera.</summary>
            public override void CheckPatrolPoint(BaseCam self)
            {
                if (System.Math.Abs(VSize(LocationOf(self.navP) - self.P.Location)) <= System.Math.Abs(VSize(self.Location - self.P.Location)))
                    self.NextPatrolPoint();
            }

            /// <summary>HPBase.BaseCam.PatrolState.NextPatrolPoint: the point's NextPatrolPoint, else the closest other one.</summary>
            public override void NextPatrolPoint(BaseCam self)
            {
                self.tempNavP = self.navP;
                var pp = self.navP as PatrolPoint;
                if (pp == null || pp.NextPatrolPoint == null) self.navP = self.FindClosestPatrolPoint(self.LastNavP, self.navP);
                else self.navP = pp.NextPatrolPoint;
                self.LastNavP = self.tempNavP;
            }

            /// <summary>HPBase.BaseCam.PatrolState.FindClosestPatrolPoint: the closest PatrolPoint to the camera (under 100000) other than the two.</summary>
            public override PatrolPoint FindClosestPatrolPoint(BaseCam self, Actor ExclusionActor1, Actor ExclusionActor2)
            {
                float fClosestDist = 100000f;
                PatrolPoint ClosestActor = null;
                foreach (var t in self.AllActors<PatrolPoint>())
                {
                    float fDist = VSize(self.Location - t.Location);
                    if (t != ExclusionActor1 && t != ExclusionActor2 && fDist < fClosestDist)
                    {
                        fClosestDist = fDist;
                        ClosestActor = t;
                    }
                }
                return ClosestActor;
            }

            /// <summary>HPBase.BaseCam.PatrolState.EndState: nothing.</summary>
            public override void EndState(Actor a) { }

            /// <summary>
            /// HPBase.BaseCam.PatrolState.BeginState: patrol camera type, height 160, distance 400; without a chain yet,
            /// the first navigation point tagged firstPatrolPointTag (when the tag is set).
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.CameraType = ECameraType.CAM_Patrol;
                self.P.ClientMessage("Camera switch to Patrol state");
                self.CameraHeight = 160.0f;
                self.CameraDistance = 400.0f;
                self.CameraAimOffsetState = Vector.Zero;
                if (self.navP == null)
                {
                    if (!self.firstPatrolPointTag.IsNone)
                    {
                        self.navP = null;
                        foreach (var n in self.AllActors<NavigationPoint>(self.firstPatrolPointTag)) { self.navP = n; break; }
                    }
                    self.LastNavP = self.navP;
                }
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.BaseCam.PatrolState code: every tick (sleep 0.0005) turn toward Harry unless shaking.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseCam)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.Sleep(0.0005f);
                        return 2;
                    case 2:
                        if (!self.bShake) { self.TurnToward(self.P); return 1; }
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.CameraTrigger (work/hp1/src/HPBase/CameraTrigger.uc): a Trigger that switches the camera's
    /// state and settings (Lev3_Troll's TrollChaseCam → TrollChaseState). Touch switches on every toucher (the original
    /// does not check relevance there), then fires Event.
    /// Not the original (co-op): every player Harry's camera switches (original: the first BaseCam, the first baseHarry's
    /// boss target), so each co-op viewport follows the chase.
    /// </summary>
    public partial class CameraTrigger
    {
        /// <summary>HPBase.CameraTrigger.PostBeginPlay: Trigger's, then the first BaseCam and the first baseHarry.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            Camera = null;
            foreach (var c in AllActors<BaseCam>()) { Camera = c; break; }
            HarryActor = null;
            foreach (var h in AllActors<baseHarry>()) { HarryActor = h; break; }
        }

        /// <summary>HPBase.CameraTrigger.SwitchCameraState: copy the camera settings, then the state for CameraState.</summary>
        public virtual void SwitchCameraState()
        {
            var cams = new List<(BaseCam cam, baseHarry harry)>();
            if (Camera != null) cams.Add((Camera, HarryActor));
            foreach (var h in CoopTargets.PlayerHarrys(this))
                if (h.Cam != null && h.Cam != Camera) cams.Add((h.Cam, h)); // co-op: the other players' cameras
            foreach (var (cam, harry) in cams) SwitchOne(cam, harry);
        }

        void SwitchOne(BaseCam cam, baseHarry harry)
        {
            cam.CameraOffset = CameraOffset;
            cam.DirectionActor = DirectionActor;
            cam.PositionActor = PositionActor;
            cam.bUseStrafing = bUseStrafing;
            cam.BossCamBox = BossCamBox;
            cam.firstPatrolPointTag = firstPatrolPointTag;
            switch (CameraState)
            {
                case ECameraState.CAM_Standard: cam.GotoState("StandardState"); break;
                case ECameraState.CAM_Quiditch: cam.GotoState("QuidditchState"); break;
                case ECameraState.CAM_Far: cam.GotoState("FarState"); break;
                case ECameraState.CAM_Boss:
                    if (harry != null) harry.BossTarget = DirectionActor as baseChar;
                    cam.GotoState("BossState");
                    break;
                case ECameraState.CAM_High: cam.GotoState("HighState"); break;
                case ECameraState.CAM_Reverse: cam.GotoState("ReverseState"); break;
                case ECameraState.CAM_Cut: cam.GotoState("CutState"); break;
                case ECameraState.CAM_TrollChase: cam.GotoState("TrollChaseState"); break;
                case ECameraState.CAM_Patrol: cam.GotoState("PatrolState"); break;
                case ECameraState.CAM_TopDown: cam.GotoState("TopDownState"); break;
                default: break; // "Bad camera state" log
            }
        }

        /// <summary>HPBase.CameraTrigger.Trigger: Trigger's (in its current trigger state), switch, fire Event.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            base.Global_Trigger(Other, EventInstigator);
            SwitchCameraState();
            if (!Event.IsNone) TriggerEvent(Event, null, null);
        }

        /// <summary>HPBase.CameraTrigger.Touch: Trigger's Touch, switch, fire Event.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            SwitchCameraState();
            if (!Event.IsNone) TriggerEvent(Event, null, null);
        }
    }

    /// <summary>
    /// Hand port of HPBase.TriggerChangeActorProps (work/hp1/src/HPBase/TriggerChangeActorProps.uc): triggered or touched,
    /// sets collision flags on every actor tagged Event (each int: 1 on, −1 off, 0 unchanged; nothing when all are 0).
    /// </summary>
    public partial class TriggerChangeActorProps
    {
        /// <summary>HPBase.TriggerChangeActorProps.Trigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPBase.TriggerChangeActorProps.Touch: Trigger's Touch, then ProcessTrigger.</summary>
        public override void Global_Touch(Actor other)
        {
            base.Global_Touch(other);
            ProcessTrigger();
        }

        /// <summary>HPBase.TriggerChangeActorProps.ProcessTrigger.</summary>
        public virtual void ProcessTrigger()
        {
            foreach (var a in AllActors<Actor>(Event))
            {
                if (iNewColActors != 0 || iNewBlockActors != 0 || iNewBlockPlayers != 0)
                {
                    bool c = iNewColActors == 1 ? true : iNewColActors == -1 ? false : a.bCollideActors;
                    bool b = iNewBlockActors == 1 ? true : iNewBlockActors == -1 ? false : a.bBlockActors;
                    bool bp = iNewBlockPlayers == 1 ? true : iNewBlockPlayers == -1 ? false : a.bBlockPlayers;
                    a.SetCollision(c, b, bp);
                }
            }
        }
    }

    /// <summary>The rest of HPBase.baseBoss (M4.3).</summary>
    public partial class baseBoss
    {
        /// <summary>
        /// Co-op boss encounters (M4.3, AD1 "bosses are co-op"): after a BossEncounterTrigger started the encounter on
        /// the first baseHarry (the original), start it on every other player Harry with the same trigger's settings.
        /// Not the original (co-op).
        /// </summary>
        public void StartCoopEncounterForOtherHarrys()
        {
            var first = StoryEngine.FirstPlayerHarry(this);
            if (first == null || first.BossTarget != this) return;
            BossEncounterTrigger t = null;
            foreach (var x in AllActors<BossEncounterTrigger>())
                if (x.bDisabled && x.Event == Tag) { t = x; break; }
            if (t == null) return;
            Vector vFixedFaceDirection = t.bFixedFaceDirection ? ToVector(t.Rotation) : Vector.Zero;
            foreach (var h in CoopTargets.PlayerHarrys(this))
                if (h != first && h.BossTarget != this)
                    h.StartBossEncounter(this, t.bHarryShouldLockOntoBoss, t.bReverseInput, t.bKeepHarryFixed, t.bCanCast, vFixedFaceDirection, t.ForceSpellType, t.bExtendedTargetting);
        }

        /// <summary>
        /// HPBase.baseBoss.AdjustAimLookAhead: the unit direction to fire a projectile of speed fProjSpeed from vProjLoc to
        /// meet a target moving at vTargetVel (straight at it when the target stands still; the target's direction when
        /// the quadratic has no root or the time is 0).
        /// </summary>
        public virtual Vector AdjustAimLookAhead(Vector vTargetLoc, Vector vTargetVel, Vector vProjLoc, float fProjSpeed)
        {
            float Vs = VSize(vTargetVel);
            if (Vs == 0f) return Normal(vTargetLoc - vProjLoc);
            Vector Sn = vTargetVel / Vs;
            Vector PS = vTargetLoc - vProjLoc;
            float PSlen = VSize(PS);
            Vector PSn = PS / PSlen;
            float a = fProjSpeed * fProjSpeed - Vs * Vs;
            float b = 2f * PSlen * Vs * Dot(Sn, -PSn);
            float c = -PSlen * PSlen;
            float t = b * b - 4f * a * c;
            if (t < 0f) return Sn;
            t = (float)System.Math.Sqrt(t);
            t = (-b + t) / 2f / a;
            if (t == 0f) return Sn;
            return (PS + Sn * Vs * t) / (fProjSpeed * t);
        }

        /// <summary>state HPBase.baseBoss.dieing (no HP1 boss enters it; ported for completeness).</summary>
        public partial class dieing
        {
            /// <summary>HPBase.baseBoss.dieing.movearound: shrink by 0.01 per call; destroyed below 0.</summary>
            public override void movearound(baseBoss self)
            {
                self.DrawScale = self.DrawScale - 0.01f;
                if (self.DrawScale < 0f) self.Destroy();
            }

            /// <summary>HPBase.baseBoss.dieing.Tick: movearound.</summary>
            public override void Tick(Actor a, float DeltaTime) => ((baseBoss)a).movearound();

            static readonly string[] _labels = { "begin", "spin" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.baseBoss.dieing code: sleep 1.5 s forever.</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0 || pc == 1) { a.Sleep(1.5f); return 1; }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.Hog2
{
    /// <summary>
    /// Hand port of Hog2.BossTrollChase (work/hp1/src/Hog2/BossTrollChase.uc): the mountain troll chasing Harry down the
    /// Lev3_Troll corridor (M4.3). Idle until the BossEncounterTrigger (EricSezRUN) triggers it: a 1 s pause, then it runs
    /// along its patrol points (baseChar.patrol) at a speed that grows with its distance to Harry (catching up), jumps
    /// where a patrol point says 'jump', swings its club when Harry is within 180 (hit test at 2.45 s / rate, within 165:
    /// the club death), and if Harry gets behind it walks up to him, clubs and stomps. A patrol point with
    /// bStopBossEncounter ends the chase (bIgnoreHarry: it keeps running at the minimum speed).
    /// Not the original (co-op boss, AD1): the troll deals with the nearest living player Harry (original: playerHarry);
    /// every player Harry enters the encounter; the clubbed Harry dies (its death restarts the level for the party).
    /// With one player the victim is always the original's playerHarry and the RNG draws are unchanged.
    /// </summary>
    public partial class BossTrollChase
    {
        /// <summary>The Harry the troll is dealing with (co-op; see the class summary). Not the original (co-op).</summary>
        public baseHarry CoopVictim;

        /// <summary>The nearest living player Harry (all dead: the nearest); one player → playerHarry. Not the original (co-op).</summary>
        baseHarry PickVictim()
        {
            baseHarry best = null, bestAny = null;
            float bd = float.MaxValue, bda = float.MaxValue;
            int n = 0;
            foreach (var h in CoopTargets.PlayerHarrys(this))
            {
                n++;
                float d = VSize(Location - h.Location);
                if (d < bda) { bda = d; bestAny = h; }
                if (!h.IsInState("stateDead") && d < bd) { bd = d; best = h; }
            }
            if (n <= 1) return PlayerHarry;
            return best ?? bestAny ?? PlayerHarry;
        }

        baseHarry Victim => CoopVictim ?? PlayerHarry;

        /// <summary>Hog2.BossTrollChase.PostBeginPlay: only the ambient-sound timer (no Super call in the original).</summary>
        public override void Global_PostBeginPlay() => SetAmbientSoundTime();

        /// <summary>
        /// Hog2.BossTrollChase.Tick: while patrolling, the run speed (minimum when ignoring Harry; else from the distance:
        /// below 200 the minimum, above it min + (d − 200), at most 800), Harry behind it (x of Harry − troll &lt; 0) →
        /// club him (or stomp a dead one), a swing within 180; the run anim at a rate from the speed; door creaks every
        /// 1.5–3 s and troll attack sounds every 4–12 s. Then, in any state, the club swing: the whoosh at 1.5 s / rate,
        /// the hit test at 2.45 s / rate (within 165 2D: the club death, stomp), the swing ends at 4 s / rate.
        /// </summary>
        public override void Global_Tick(float dtime)
        {
            if (IsInState("patrol"))
            {
                if (bIgnoreHarry) GroundSpeed = MinGroundSpeed;
                else
                {
                    CoopVictim = PickVictim();
                    var h = Victim;
                    if (Dot(new Vector(1f, 0f, 0f), h.Location - Location) < 0f)
                    {
                        if (!h.IsInState("stateDead")) GotoState("stateMoveToHarryAndClubHim");
                        else GotoState("stateStompOnHarry");
                    }
                    float d = VSize(Location - h.Location);
                    if (d < 200f) GroundSpeed = MinGroundSpeed;
                    else GroundSpeed = UMath.FMin(800f, MinGroundSpeed + (d - 200f) / 1.0f);
                    if (d < 180f && !bSwingingClub) SwingClub();
                }
                float as_ = GetRunningAnimRate();
                if (!bSwingingClub) LoopAnim("run", as_, 0.5f);
                AmbientSoundTimer -= dtime;
                if (AmbientSoundTimer <= 0f)
                {
                    SetAmbientSoundTime();
                    switch (Rand(2))
                    {
                        case 0: PlaySound("HPSounds.hub1_sfx.wood_door_close1", SoundSlot.None, Volume: RandRange(0.2f, 0.4f), Radius: 100000f, Pitch: RandRange(0.8f, 1.2f)); break;
                        case 1: PlaySound("HPSounds.hub1_sfx.wood_door_open1", SoundSlot.None, Volume: RandRange(0.2f, 0.4f), Radius: 100000f, Pitch: RandRange(0.8f, 1.2f)); break;
                    }
                }
                AmbientTrollSoundTimer -= dtime;
                if (AmbientTrollSoundTimer <= 0f)
                {
                    AmbientTrollSoundTimer = RandRange(4f, 12f);
                    switch (Rand(3))
                    {
                        case 0: PlaySound("HPSounds.critters2_sfx.troll_attack1", SoundSlot.None, Volume: RandRange(0.8f, 1.0f), Radius: 100000f, Pitch: RandRange(0.8f, 1.1f)); break;
                        case 1: PlaySound("HPSounds.critters2_sfx.troll_attack2", SoundSlot.None, Volume: RandRange(0.8f, 1.0f), Radius: 100000f, Pitch: RandRange(0.8f, 1.1f)); break;
                        case 2: PlaySound("HPSounds.critters2_sfx.troll_attack3", SoundSlot.None, Volume: RandRange(0.8f, 1.0f), Radius: 100000f, Pitch: RandRange(0.8f, 1.1f)); break;
                    }
                }
            }

            if (bSwingingClub)
            {
                fSwingClubTime += dtime;
                if (!bPlayedSwingSound && fSwingClubTime > 1.5f / fSwingClubAnimRate)
                {
                    bPlayedSwingSound = true;
                    PlaySound("HPSounds.magic_sfx.Spells.s_spell_oops", Radius: 100000f, Pitch: RandRange(0.6f, 0.65f));
                }
                if (!bIgnoreHarry && !bSwingCheckedForHarry && fSwingClubTime > 2.45f / fSwingClubAnimRate)
                {
                    bSwingCheckedForHarry = true;
                    // Not the original (co-op): the nearest player Harry within reach is hit (original: playerHarry).
                    var h = ClubTarget();
                    if (VSize2D(Location - h.Location) < 165f)
                    {
                        CoopVictim = h;
                        if (!h.IsInState("stateDead"))
                        {
                            h.KillHarryWithClub(true, this);
                            PlaySound("HPSounds.Hub3_sfx.troll_club_hit", Radius: 100000f);
                        }
                        GotoState("stateStompOnHarry");
                    }
                }
                if (fSwingClubTime > 4.0f / fSwingClubAnimRate) bSwingingClub = false;
            }
        }

        /// <summary>The Harry the swing can hit: the victim, or (co-op) the nearest living one within 165. Not the original (co-op).</summary>
        baseHarry ClubTarget()
        {
            var v = Victim;
            if (VSize2D(Location - v.Location) < 165f) return v;
            foreach (var h in CoopTargets.PlayerHarrys(this))
                if (!h.IsInState("stateDead") && VSize2D(Location - h.Location) < 165f) return h;
            return v;
        }

        /// <summary>Hog2.BossTrollChase.GetCameraOffset: (200, 0, 0).</summary>
        public override Vector GetCameraOffset() => new Vector(200f, 0f, 0f);

        /// <summary>Hog2.BossTrollChase.SetAmbientSoundTime: 1.5–3 s.</summary>
        public virtual void SetAmbientSoundTime() => AmbientSoundTimer = RandRange(1.5f, 3f);

        /// <summary>Hog2.BossTrollChase.playfootstep: one of the two troll footsteps (Rand(2)), random volume and pitch.</summary>
        public override void PlayFootStep()
        {
            if (Rand(2) == 0) PlaySound("HPSounds.FootSteps.Events.TRO_foot1", SoundSlot.None, Volume: RandRange(0.7f, 1.0f), Radius: 100000f, Pitch: RandRange(0.7f, 1.2f));
            else PlaySound("HPSounds.FootSteps.Events.TRO_foot2", SoundSlot.None, Volume: RandRange(0.7f, 1.0f), Radius: 100000f, Pitch: RandRange(0.7f, 1.2f));
        }

        /// <summary>Hog2.BossTrollChase.GetRunningAnimRate: AnimRateWhenRunning100UPS × speed/100 / DrawScale, in [0.45, 3].</summary>
        public virtual float GetRunningAnimRate()
        {
            float as_ = AnimRateWhenRunning100UPS * GroundSpeed / 100f / DrawScale;
            as_ = UMath.FMin(3.0f, as_);
            as_ = UMath.FMax(0.45f, as_);
            return as_;
        }

        /// <summary>Hog2.BossTrollChase.SwingClub: start the swing (flags, clock) and play 'swing' on the upper body.</summary>
        public virtual void SwingClub()
        {
            bSwingingClub = true;
            bSwingCheckedForHarry = false;
            bPlayedSwingSound = false;
            fSwingClubTime = 0f;
            PlayAnim("swing", fSwingClubAnimRate, 0.1f, EAnimType.AT_Replace, "mtroll spine1");
        }

        /// <summary>
        /// Hog2.BossTrollChase.Trigger: unless jumping, clubbing or stomping, roar (start). Not the original (co-op): the
        /// encounter is started on the other player Harrys too.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (!IsInState("stateJump") && !IsInState("stateMoveToHarryAndClubHim") && !IsInState("stateStompOnHarry"))
            {
                StartCoopEncounterForOtherHarrys();
                GotoState("stateDoRoar");
            }
        }

        /// <summary>
        /// Hog2.BossTrollChase.StopBossEncounter: baseChar's (playerHarry.StopBossEncounter), then ignore Harry. Not the
        /// original (co-op): every player Harry's encounter stops.
        /// </summary>
        public override void StopBossEncounter()
        {
            base.StopBossEncounter();
            foreach (var h in CoopTargets.PlayerHarrys(this))
                if (h != PlayerHarry && h.BossTarget == this) h.StopBossEncounter();
            bIgnoreHarry = true;
        }

        /// <summary>
        /// Hog2.BossTrollChase.PostPawnAtPatrolPoint: at a 'jump' point, jump toward the next point: horizontal speed
        /// (the point's or the troll's) along the 2D direction, vertical speed (point's or troll's), the jump anim rate
        /// from the air time (vertical / default vertical) and the multiplier; start anim by the run cycle's foot
        /// (frame below 13/45 or above 35/45: right), falling physics, the take-off height, the jump sound.
        /// </summary>
        public override void PostPawnAtPatrolPoint(PatrolPoint CurrentP, PatrolPoint NextP)
        {
            if (CurrentP.PatrolAnim == "jump")
            {
                GotoState("stateJump");
                Vector dir = navP.Location - LastNavP.Location;
                dir.Z = 0f;
                Velocity = Normal(dir) * GroundSpeed;
                float d = GroundSpeed;
                float s = CurrentP.fJumpHorizSpeed > 0f ? CurrentP.fJumpHorizSpeed : fJumpHorizSpeed;
                Velocity = s * Velocity / d;
                s = CurrentP.fJumpVertSpeed > 0f ? CurrentP.fJumpVertSpeed : fJumpVertSpeed;
                var v = Velocity; v.Z = s; Velocity = v;
                float TimeInAirScalar = s / ((BossTrollChase)MagicNatives.ClassDefault(typeof(BossTrollChase))).fJumpVertSpeed;
                s = CurrentP.fJumpAnimMultiplier > 0f ? CurrentP.fJumpAnimMultiplier : fJumpAnimMultiplier;
                JumpAnimSpeed = 0.25f / TimeInAirScalar * s;
                if (AnimFrame < 13.0f / 45.0f || AnimFrame > 35.0f / 45.0f)
                {
                    bJumpLeftFoot = false;
                    PlayAnim("JumpRightStart", 2.0f, 0.1f);
                }
                else
                {
                    bJumpLeftFoot = true;
                    PlayAnim("JumpLeftStart", 2.0f, 0.1f);
                }
                Acceleration = Vector.Zero;
                SetPhysics(EPhysics.PHYS_Falling);
                fJumpZ = Location.Z;
                bLandingJump = false;
                PlaySound("HPSounds.critters2_sfx.troll_jump", SoundSlot.None, Volume: RandRange(0.6f, 0.9f), Radius: 100000f);
            }
        }

        /// <summary>Hog2.BossTrollChase.patrolPlayWalkAnim: nothing (the run anim is set by Tick / the jump).</summary>
        public override void patrolPlayWalkAnim() { }

        /// <summary>
        /// Hog2.BossTrollChase.FindBestLocToMoveTo: from the troll toward vDest in 20-unit steps (probing with MoveSmooth
        /// and a 20-unit drop test), stop before the first step that is blocked or would go down a pit; the whole way
        /// clear → vDest itself. The troll is put back where it was.
        /// </summary>
        public virtual Vector FindBestLocToMoveTo(Vector vDest)
        {
            Vector vSave = Location;
            Vector n = vDest - Location;
            float d = VSize2D(n);
            n.Z = 0f;
            n = Normal(n);
            Vector v = Location, vLast;
            do
            {
                vLast = v;
                v += n * 20f;
                MoveSmooth(n * 20f);
                if (Location != v)
                {
                    v = vLast;
                    break;
                }
                MoveSmooth(new Vector(0f, 0f, -20f));
                if (v.Z - Location.Z > 19f)
                {
                    v = vLast;
                    break;
                }
                SetLocation(v);
                d -= 20f;
            } while (!(d <= 0f));
            if (d <= 0f) v = vDest;
            SetLocation(vSave);
            return v;
        }

        /// <summary>state Hog2.BossTrollChase.stateJump.</summary>
        public partial class stateJump
        {
            /// <summary>
            /// Hog2.BossTrollChase.stateJump.Tick: coming down within 15 of the take-off height → the run anim; stopped
            /// (velocity zero) → landing sound, back to patrol.
            /// </summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (BossTrollChase)a;
                if (!self.bLandingJump && self.Velocity.Z < 0f && self.Location.Z < self.fJumpZ + 15f)
                {
                    self.bLandingJump = true;
                    self.LoopAnim("run", self.AnimRateWhenRunning100UPS, 0.15f);
                }
                if (self.Velocity == Vector.Zero)
                {
                    self.PlaySound("HPSounds.critters2_sfx.troll_landing", SoundSlot.None, Volume: self.RandRange(0.8f, 1.0f), Radius: 100000f);
                    self.Acceleration = Vector.Zero;
                    self.GotoState("patrol");
                }
            }

            /// <summary>Hog2.BossTrollChase.stateJump.AnimEnd: the start anim done → the jump anim for that foot; AnimEnd off.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (BossTrollChase)a;
                if (!self.bJumpLeftFoot) self.PlayAnim("JumpRight", self.JumpAnimSpeed, 0.1f);
                else self.PlayAnim("JumpLeft", self.JumpAnimSpeed, 0.1f);
                self.Disable("AnimEnd");
            }

            /// <summary>Hog2.BossTrollChase.stateJump.EndState: nothing (the Enable is commented out in the original).</summary>
            public override void EndState(Actor a) { }
        }

        /// <summary>auto state Hog2.BossTrollChase.stateIdle.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.BossTrollChase.stateIdle code: loop 'breath' at 0.5, 5 s, again.</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0)
                {
                    a.LoopAnim("breath", 0.5f);
                    a.Sleep(5f);
                    return 0;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.BossTrollChase.stateDoRoar.</summary>
        public partial class stateDoRoar
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.BossTrollChase.stateDoRoar code: 1 s, patrol (the roar itself is commented out in the original).</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.Sleep(1f); return 100;
                    case 100: a.GotoState("patrol"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.BossTrollChase.stateMoveToHarryAndClubHim.</summary>
        public partial class stateMoveToHarryAndClubHim
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.BossTrollChase.stateMoveToHarryAndClubHim code: freeze a living Harry (CutIdleing); twice the minimum
            /// speed, fast turns; farther than 100 (2D) → move to 100 short of him (FindBestLocToMoveTo); stop, breathe
            /// (combined); wait for a running swing; a living Harry gets another swing, then the club death if still alive;
            /// stomp.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossTrollChase)a;
                var h = self.Victim;
                switch (pc)
                {
                    case 0:
                        if (!h.IsInState("stateDead")) h.GotoState("CutIdleing");
                        self.GroundSpeed = self.MinGroundSpeed * 2f;
                        { var r = self.RotationRate; r.Yaw = 50000; self.RotationRate = r; }
                        if (VSize2D(self.Location - h.Location) > 100f)
                        {
                            self.vTempVector = self.Location - h.Location;
                            self.vTempVector.Z = 0f;
                            self.vTempVector = self.FindBestLocToMoveTo(h.Location + Normal(self.vTempVector) * 100f);
                            self.MoveTo(self.vTempVector);
                            return 100;
                        }
                        goto case 100;
                    case 100:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.PlayAnim("breathe", 1f, 0.25f, EAnimType.AT_Combine);
                        goto case 101;
                    case 101:
                        if (self.bSwingingClub) { self.Sleep(0.05f); return 101; }
                        if (!h.IsInState("stateDead"))
                        {
                            self.SwingClub();
                            goto case 102;
                        }
                        goto case 103;
                    case 102:
                        if (self.bSwingingClub) { self.Sleep(0.1f); return 102; }
                        goto case 103;
                    case 103:
                        if (!h.IsInState("stateDead")) h.KillHarryWithClub(true, self);
                        self.GotoState("stateStompOnHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.BossTrollChase.stateStompOnHarry.</summary>
        public partial class stateStompOnHarry
        {
            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.BossTrollChase.stateStompOnHarry code: farther than 170 (2D) → walk up to 50 short of Harry; stop,
            /// breathe (combined); Harry may now die (bAllowHarryToDie: the death restarts the level); idle.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossTrollChase)a;
                var h = self.Victim;
                switch (pc)
                {
                    case 0:
                        if (VSize2D(h.Location - self.Location) > 170f)
                        {
                            self.GroundSpeed = self.MinGroundSpeed * 2f;
                            { var r = self.RotationRate; r.Yaw = 50000; self.RotationRate = r; }
                            self.LoopAnim("walk", self.GetRunningAnimRate(), 0.1f);
                            self.vTempVector = self.Location - h.Location;
                            self.vTempVector.Z = 0f;
                            self.vTempVector = self.FindBestLocToMoveTo(h.Location + Normal(self.vTempVector) * 50f);
                            self.MoveTo(self.vTempVector);
                            return 100;
                        }
                        goto case 100;
                    case 100:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.PlayAnim("breathe", 1f, 0.25f, EAnimType.AT_Combine);
                        h.bAllowHarryToDie = true;
                        goto case 1;
                    case 1:
                        self.Sleep(1f);
                        return 1;
                }
                return Stop;
            }
        }
    }
}
