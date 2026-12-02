using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub4
{
    /// <summary>
    /// Hand port of Hub4.BaseSneakActor (work/hp1/src/Hub4/BaseSneakActor.uc), the common part of Filch and Mrs Norris
    /// on the sneak levels (M4.4, docs/milestones/M4.4.md): Dormant until triggered (bSneakActive), then the baseChar
    /// PatrolPoint walk with FindHarryTick every tick (sight: CanSee and opacity ≥ 0.8 → RunLocation; aiming in sight →
    /// Caught; hearing by the floor under a moving Harry → RunLocation) and Bump → Caught; RunLocation, LookAround, Idle;
    /// RunToPredeterminedPoint/RuningToStation when a SneakBaseStation calls him over its SneakToStationNavPoints.
    /// State code: a GotoState inside a called function ends that code (baseChar.Left).
    /// <para>Co-op (M4.4 §0, labelled at each place): every player Harry is seen, heard and bumped; the Harry found
    /// becomes <see cref="SneakTarget"/>; the caught sequence covers the whole party.</para>
    /// </summary>
    public partial class BaseSneakActor
    {
        /// <summary>
        /// Not the original (co-op, M4.4 §0.1): the Harry this sneak actor last saw, heard or bumped (the original only
        /// ever deals with playerHarry). None until then.
        /// </summary>
        public baseHarry SneakTarget;

        /// <summary>The Harry this actor deals with: <see cref="SneakTarget"/>, else player 1's (the original's playerHarry).</summary>
        public baseHarry TargetHarry => SneakTarget != null && !SneakTarget.bDeleteMe ? SneakTarget : PlayerHarry;

        /// <summary>Not the original (co-op, M4.4 §0): the party — player 1's Harry first, then the other players'.</summary>
        public IEnumerable<baseHarry> Party() => CoopTargets.PlayerHarrys(this);

        /// <summary>The original's <c>other == playerHarry</c>; co-op: any player Harry (M4.4 §0.1).</summary>
        protected bool IsPartyHarry(Actor other) => other != null && (other == PlayerHarry || CoopTargets.IsPlayerHarry(this, other));

        /// <summary>Hub4.BaseSneakActor.PostBeginPlay: remember the walking speed (no Super call).</summary>
        public override void Global_PostBeginPlay()
        {
            OldGroundspeed = UMath.Ftol(GroundSpeed);
        }

        /// <summary>Hub4.BaseSneakActor.CutCapture: walk again (GroundSpeed = OldGroundspeed), remember the state.</summary>
        public override void CutCapture()
        {
            GroundSpeed = OldGroundspeed;
            CutSaveState = GetStateName();
        }

        /// <summary>Hub4.BaseSneakActor.CutRelease: back to the remembered state.</summary>
        public override void CutRelease() => GotoState(CutSaveState);

        /// <summary>Hub4.BaseSneakActor.RunToPredeterminedPointStartHack: nothing (Filch talks here).</summary>
        public virtual void RunToPredeterminedPointStartHack() { }

        /// <summary>
        /// Hub4.BaseSneakActor.RunToPredeterminedPoint: called by a SneakBaseStation — find the nearest
        /// SneakToStationNavPoint in a straight line (FastTrace from here) that has a path to the station; none: walk
        /// the patrol again; else (StartHack) run to it (RunningSpeed, 'run', RuningToStation).
        /// </summary>
        public virtual void RunToPredeterminedPoint(SneakBaseStation SBS)
        {
            LastBaseStation = SBS;
            Name BaseStationName = SBS != null ? SBS.ObjectName : Name.None;
            float NearestPathDistance = 99999999f;
            NearestPathNode = null;
            PlayerHarry?.ClientMessage("BaseSneakActor Went To RunToPredeterminedPoint for station " + BaseStationName.Text);
            foreach (var TempPathNode in AllActors<SneakToStationNavPoint>())
            {
                if (FastTrace(TempPathNode.Location, Location))
                {
                    float TempPathDistance = VSize(Location - TempPathNode.Location);
                    if (TempPathDistance < NearestPathDistance && TempPathNode.HasPathForBaseStation(BaseStationName))
                    {
                        NearestPathDistance = TempPathDistance;
                        NearestPathNode = TempPathNode;
                    }
                }
            }
            if (NearestPathNode == null)
            {
                PlayerHarry?.ClientMessage("Failed to find Nearest SneakToStationNavPoint");
                LoopAnim("walk");
                GotoState("patrol");
                return;
            }
            RunToPredeterminedPointStartHack();
            CurrentRunToLocation = NearestPathNode.Location;
            bFollowPatrolPoints = false;
            GroundSpeed = RunningSpeed;
            LoopAnim("run");
            GotoState("RuningToStation");
        }

        /// <summary>
        /// Hub4.BaseSneakActor.RunToNextPoint: from the node just reached, run straight to the station when the node
        /// lists it as its next point; else to the next node named for the station (a node without a path, or none
        /// found: walk the patrol again).
        /// </summary>
        public virtual void RunToNextPoint()
        {
            Name station = LastBaseStation != null ? LastBaseStation.ObjectName : Name.None;
            if (NearestPathNode != null && NearestPathNode.CanGetDirectlyToBaseStationFromHere(station))
            {
                CurrentRunToLocation = LocationOf(LastBaseStation);
                bFollowPatrolPoints = false;
                GroundSpeed = RunningSpeed;
                GotoState("RuningToStation");
                return;
            }
            Name NextNodeName = NearestPathNode != null ? NearestPathNode.ReturnNextPathNodeNameForStation(station) : Name.None;
            // The foreach leaves the iterator variable None when nothing matches; NearestPathNode keeps its old value then.
            foreach (var TempPathNode in AllActors<SneakToStationNavPoint>())
                if (TempPathNode.ObjectName == NextNodeName) { NearestPathNode = TempPathNode; break; }
            if (NearestPathNode != null && NearestPathNode.HasPathForBaseStation(station))
            {
                CurrentRunToLocation = NearestPathNode.Location;
                bFollowPatrolPoints = false;
                GroundSpeed = RunningSpeed;
                GotoState("RuningToStation");
                return;
            }
            PlayerHarry?.ClientMessage("Fell Through to Patrol");
            bFollowPatrolPoints = true;
            GroundSpeed = OldGroundspeed;
            LoopAnim("walk");
            GotoState("patrol");
        }

        /// <summary>Hub4.BaseSneakActor.PostPawnAtPatrolPoint: at a 'breathe' point face its rotation and stand (Idle).</summary>
        public override void PostPawnAtPatrolPoint(PatrolPoint CurrentP, PatrolPoint NextP)
        {
            base.PostPawnAtPatrolPoint(CurrentP, NextP);
            if (CurrentP != null && CurrentP.PatrolAnim == "breathe")
            {
                DesiredRotation = CurrentP.Rotation;
                GotoState("Idle");
            }
        }

        /// <summary>
        /// Hub4.BaseSneakActor.RevealHarry: take the cloak off the first player InvisibleHarry (he fades in).
        /// Not the original (co-op, M4.4 §0.3): off every player Harry's (the party is caught together).
        /// </summary>
        public virtual void RevealHarry()
        {
            foreach (var InvisHarry in AllActors<InvisibleHarry>())
            {
                if (InvisHarry.bIsPlayer && InvisHarry != (Actor)this && IsPartyHarry(InvisHarry))
                {
                    PlayerHarry?.ClientMessage("Revealed Harry");
                    InvisHarry.bHasCloak = false;
                }
            }
        }

        /// <summary>Hub4.BaseSneakActor.DormantCheckTick: inactive → Dormant.</summary>
        public virtual void DormantCheckTick()
        {
            if (bSneakActive == false) GotoState("Dormant");
        }

        /// <summary>
        /// Hub4.BaseSneakActor.FindHarryTick: Harry in sight with opacity ≥ 0.8 → RunLocation; Harry aiming (casting)
        /// in sight → Caught; then every moving player InvisibleHarry is heard by the FootstepSound of his last footstep
        /// texture within fOnWoodDistance (wood), fOnCarpetDistance (rug) or fOnStoneDistance (stone; also no texture
        /// yet) → RunLocation. Later checks override earlier ones (each GotoState re-enters).
        /// Not the original (co-op, M4.4 §0.1): the sight checks run for every player Harry in slot order and the
        /// hearing distance is the moving Harry's own (the original measures to playerHarry); the Harry found becomes
        /// <see cref="SneakTarget"/>. With one player the calls and RNG draws (CanSee) are the original's.
        /// </summary>
        public virtual void FindHarryTick(float DeltaTime)
        {
            foreach (var h in Party())
            {
                if (CanSee(h) && h.Opacity >= 0.8f)
                {
                    PlayerHarry?.ClientMessage("BaseSneakActor went to state RunLocation");
                    SneakTarget = h;
                    GotoState("RunLocation");
                }
                if (h.IsInState("playeraiming") && CanSee(h))
                {
                    PlayerHarry?.ClientMessage("Trace To Harry");
                    SneakTarget = h;
                    GotoState("Caught");
                }
            }
            foreach (var InvisHarry in AllActors<InvisibleHarry>())
            {
                if (!(InvisHarry.bIsPlayer && InvisHarry != (Actor)this && IsPartyHarry(InvisHarry))) continue;
                if (!InvisHarry.IsMoving) continue;
                // Texture None (no footstep yet): Accessed None → FootstepSound 0 = FOOTSTEP_Stone.
                var surface = TextureFootstepSound(InvisHarry.HitTexture);
                float dist = VSize(Location - InvisHarry.Location);
                float range;
                if (surface == EFootstepSound.FOOTSTEP_Wood) range = fOnWoodDistance;
                else if (surface == EFootstepSound.FOOTSTEP_Rug) range = fOnCarpetDistance;
                else if (surface == EFootstepSound.FOOTSTEP_Stone) range = fOnStoneDistance;
                else continue;
                if (dist < range)
                {
                    PlayerHarry?.ClientMessage("BaseSneakActor says 'I hear you, Potter!'");
                    SneakTarget = InvisHarry;
                    GotoState("RunLocation");
                }
            }
        }

        /// <summary>Hub4.BaseSneakActor.Trigger: toggle bSneakActive (Dormant ↔ patrol through the ticks).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            bSneakActive = !bSneakActive;
            PlayerHarry?.ClientMessage("Toggled Dormant for " + ObjectName.Text);
        }

        /// <summary>The Bump of patrol, RuningToStation, LookAround and Idle: a player Harry bumping him is caught.</summary>
        internal void BumpCatch(Actor other)
        {
            if (IsPartyHarry(other))
            {
                Disable("bump");
                SneakTarget = other as baseHarry;
                GotoState("Caught");
            }
        }

        // ------------------------------------------------------------------------------------------------ states

        /// <summary>auto state Hub4.BaseSneakActor.Dormant: stand breathing until bSneakActive.</summary>
        public partial class Dormant
        {
            /// <summary>Hub4.BaseSneakActor.Dormant.Tick: active → patrol; then Super.Tick (baseChar).</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseSneakActor)a;
                if (self.bSneakActive) self.GotoState("patrol");
                base.Tick(a, DeltaTime);
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.BaseSneakActor.Dormant code: 'breathe', walking speed, sleep forever.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseSneakActor)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("breathe");
                        self.GroundSpeed = self.OldGroundspeed;
                        goto case 1;
                    case 1:
                        self.Sleep(1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.BaseSneakActor.RuningToStation: run node by node to the calling SneakBaseStation.</summary>
        public partial class RuningToStation
        {
            /// <summary>Hub4.BaseSneakActor.RuningToStation.Bump: a player Harry → Caught.</summary>
            public override void Bump(Actor a, Actor Other) => ((BaseSneakActor)a).BumpCatch(Other);

            /// <summary>Hub4.BaseSneakActor.RuningToStation.Tick: Super.Tick, DormantCheckTick, FindHarryTick.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseSneakActor)a;
                base.Tick(a, DeltaTime);
                self.DormantCheckTick();
                self.FindHarryTick(DeltaTime);
            }

            /// <summary>Hub4.BaseSneakActor.RuningToStation.EndState: stop.</summary>
            public override void EndState(Actor a)
            {
                a.Acceleration = Vector.Zero;
                a.Velocity = Vector.Zero;
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.BaseSneakActor.RuningToStation code: run to CurrentRunToLocation; at the station walk again on the
            /// station's NextPatrolPoint chain (navP = the navigation point whose name is that tag, if any) and look
            /// around; else on to the next node.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseSneakActor)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("run");
                        self.GroundSpeed = self.RunningSpeed;
                        self.MoveTo(self.CurrentRunToLocation);
                        return 1;
                    case 1:
                        if (self.CurrentRunToLocation == LocationOf(self.LastBaseStation))
                        {
                            self.bFollowPatrolPoints = true;
                            self.GroundSpeed = self.OldGroundspeed;
                            self.firstPath = Name.None;
                            self.firstPatrolPointObjectName = Name.None;
                            self.firstPatrolPointTag = self.LastBaseStation != null ? self.LastBaseStation.NextPatrolPoint : Name.None;
                            // foreach AllActors(class'navigationPoint', navP): leaves navP on the match, else None.
                            self.navP = null;
                            foreach (var n in self.AllActors<NavigationPoint>())
                                if (n.ObjectName == self.firstPatrolPointTag) { self.navP = n; self.bGoBackToLastNavPoint = false; break; }
                            self.GotoState("LookAround");
                            return Stop;
                        }
                        {
                            int fv = self.FrameVersion;
                            self.RunToNextPoint();
                            if (baseChar.Left(self, fv)) return Stop;
                        }
                        goto case 0;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.BaseSneakActor.patrol: baseChar's PatrolPoint walk (its code) with Harry detection.</summary>
        public new partial class patrol
        {
            /// <summary>Hub4.BaseSneakActor.patrol.Bump: a player Harry → Caught.</summary>
            public override void Bump(Actor a, Actor Other) => ((BaseSneakActor)a).BumpCatch(Other);

            /// <summary>Hub4.BaseSneakActor.patrol.Tick: Super.Tick (baseChar.patrol), DormantCheckTick, FindHarryTick.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseSneakActor)a;
                base.Tick(a, DeltaTime);
                self.DormantCheckTick();
                self.FindHarryTick(DeltaTime);
            }

            /// <summary>Hub4.BaseSneakActor.patrol.EndState: Super.EndState (baseChar.patrol), stop.</summary>
            public override void EndState(Actor a)
            {
                base.EndState(a);
                a.Acceleration = Vector.Zero;
                a.Velocity = Vector.Zero;
            }
        }

        /// <summary>state Hub4.BaseSneakActor.RunLocation: run to where Harry was seen/heard, then look around.</summary>
        public partial class RunLocation
        {
            /// <summary>Hub4.BaseSneakActor.RunLocation.Tick: Super.Tick, DormantCheckTick, FindHarryTick.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseSneakActor)a;
                base.Tick(a, DeltaTime);
                self.DormantCheckTick();
                self.FindHarryTick(DeltaTime);
            }

            /// <summary>Hub4.BaseSneakActor.RunLocation.HitWall: walk, LookAround.</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (BaseSneakActor)a;
                self.GroundSpeed = self.OldGroundspeed;
                self.GotoState("LookAround");
            }

            /// <summary>Hub4.BaseSneakActor.RunLocation.Bump: a player Harry → walk, Caught.</summary>
            public override void Bump(Actor a, Actor Other)
            {
                var self = (BaseSneakActor)a;
                if (self.IsPartyHarry(Other))
                {
                    self.Disable("bump");
                    self.SneakTarget = Other as baseHarry;
                    self.GroundSpeed = self.OldGroundspeed;
                    self.GotoState("Caught");
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.BaseSneakActor.RunLocation code: run (RunningSpeed, 'run') to Harry's location, walk, LookAround.
            /// Not the original (co-op): to <see cref="TargetHarry"/>'s location (the original: playerHarry's).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseSneakActor)a;
                switch (pc)
                {
                    case 0:
                        self.GroundSpeed = self.RunningSpeed;
                        self.LoopAnim("run");
                        self.MoveTo(LocationOf(self.TargetHarry));
                        return 1;
                    case 1:
                        self.GroundSpeed = self.OldGroundspeed;
                        self.GotoState("LookAround");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.BaseSneakActor.LookAround: stand looking for 3 s, then patrol or back to the station run.</summary>
        public partial class LookAround
        {
            /// <summary>Hub4.BaseSneakActor.LookAround.Bump: a player Harry → Caught.</summary>
            public override void Bump(Actor a, Actor Other) => ((BaseSneakActor)a).BumpCatch(Other);

            /// <summary>Hub4.BaseSneakActor.LookAround.Tick: Super.Tick, DormantCheckTick, FindHarryTick.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseSneakActor)a;
                base.Tick(a, DeltaTime);
                self.DormantCheckTick();
                self.FindHarryTick(DeltaTime);
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.BaseSneakActor.LookAround code: walk; at the station take its rotation; 'look' for 3 s; then patrol
            /// (bFollowPatrolPoints) or RunToPredeterminedPoint(LastBaseStation).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseSneakActor)a;
                switch (pc)
                {
                    case 0:
                        self.GroundSpeed = self.OldGroundspeed;
                        if (self.CurrentRunToLocation == LocationOf(self.LastBaseStation))
                            self.SetRotation(self.LastBaseStation != null ? self.LastBaseStation.Rotation : Rotator.Zero);
                        self.LoopAnim("look");
                        self.Sleep(3.0f);
                        return 1;
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (self.bFollowPatrolPoints) self.GotoState("patrol");
                        else self.RunToPredeterminedPoint(self.LastBaseStation);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.BaseSneakActor.Idle: stand breathing (a 'breathe' PatrolPoint), still hunting.</summary>
        public partial class Idle
        {
            /// <summary>Hub4.BaseSneakActor.Idle.Bump: a player Harry → Caught.</summary>
            public override void Bump(Actor a, Actor Other) => ((BaseSneakActor)a).BumpCatch(Other);

            /// <summary>Hub4.BaseSneakActor.Idle.Tick: Super.Tick, DormantCheckTick, FindHarryTick.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseSneakActor)a;
                base.Tick(a, DeltaTime);
                self.DormantCheckTick();
                self.FindHarryTick(DeltaTime);
            }

            static readonly string[] _labels = { "begin", "LoopHere" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.BaseSneakActor.Idle code: 'breathe', sleep forever.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseSneakActor)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("breathe");
                        goto case 1;
                    case 1:
                        self.Sleep(1.0f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.BaseSneakActor.Caught: the base class only waits (Filch and Norris redeclare it).</summary>
        public partial class Caught
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.BaseSneakActor.Caught code: sleep forever.</summary>
            public override int Code(Actor a, int pc)
            {
                a.Sleep(1f);
                return 1;
            }
        }

        // ------------------------------------------------------------------------------------------------ caught (co-op)

        /// <summary>
        /// The start of Filch's and Norris' caught sequence: take control of Harry (harryfrozen), turn him toward the
        /// catcher (Filch also stops his turning).
        /// Not the original (co-op, M4.4 §0.3): every player Harry of the party.
        /// </summary>
        internal void FreezeParty(bool stopTurning)
        {
            foreach (var h in new List<baseHarry>(Party()))
            {
                h.GotoState("harryfrozen");
                h.TurnToward(this);
                if (stopTurning) h.RotationRate.Yaw = 0;
            }
        }

        /// <summary>
        /// playerHarry.KillHarry(true) of the caught loops. Not the original (co-op, M4.4 §0.3): every player Harry of the
        /// party (each one's stateDead asks the host to reload the selected slot).
        /// </summary>
        internal void KillParty()
        {
            foreach (var h in new List<baseHarry>(Party())) h.KillHarry(true);
        }

        /// <summary>
        /// The cut-scene guard at the start of Filch's Caught: playerharry in CutIdleing/CutMovingTo/CutTurningTo/
        /// CutAnimating. Not the original (co-op): any party Harry.
        /// </summary>
        internal bool PartyInCutScene()
        {
            foreach (var h in Party())
                if (h.IsInState("CutIdleing") || h.IsInState("CutMovingTo") || h.IsInState("CutTurningTo") || h.IsInState("CutAnimating"))
                    return true;
            return false;
        }
    }

    /// <summary>Hand port of Hub4.SneakBaseStation (work/hp1/src/Hub4/SneakBaseStation.uc).</summary>
    public partial class SneakBaseStation
    {
        /// <summary>
        /// Hub4.SneakBaseStation.Trigger: call the sneak actor named SneakActorName over (RunToPredeterminedPoint). The
        /// loop leaves the variable None when no actor has that name (Accessed None: nothing happens).
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            BaseSneakActor SneakActorGuy = null;
            foreach (var s in AllActors<BaseSneakActor>())
                if (s.ObjectName == SneakActorName) { SneakActorGuy = s; break; }
            SneakActorGuy?.RunToPredeterminedPoint(this);
        }
    }

    /// <summary>Hand port of Hub4.SneakToStationNavPoint (work/hp1/src/Hub4/SneakToStationNavPoint.uc): per-station routes.</summary>
    public partial class SneakToStationNavPoint
    {
        /// <summary>Hub4.SneakToStationNavPoint.CanGetDirectlyToBaseStationFromHere: the station is one of the next points.</summary>
        public virtual bool CanGetDirectlyToBaseStationFromHere(Name StationName)
        {
            for (nCounter = 0; nCounter < 6; nCounter++)
                if (StationName == szNextPathToBaseStation[nCounter]) return true;
            return false;
        }

        /// <summary>Hub4.SneakToStationNavPoint.HasPathForBaseStation: the station is one of the destinations.</summary>
        public virtual bool HasPathForBaseStation(Name StationName)
        {
            // The original first looks up a baseHarry it never uses.
            for (nCounter = 0; nCounter < 6; nCounter++)
                if (StationName == szSneakBaseStationDest[nCounter]) return true;
            return false;
        }

        /// <summary>Hub4.SneakToStationNavPoint.ReturnNextPathNodeNameForStation: the next point for that destination, else None.</summary>
        public virtual Name ReturnNextPathNodeNameForStation(Name StationName)
        {
            for (nCounter = 0; nCounter < 6; nCounter++)
                if (StationName == szSneakBaseStationDest[nCounter]) return szNextPathToBaseStation[nCounter];
            return Name.None;
        }
    }

    /// <summary>Hand port of Hub4.TakeAllBeansTrigger (work/hp1/src/Hub4/TakeAllBeansTrigger.uc).</summary>
    public partial class TakeAllBeansTrigger
    {
        /// <summary>Hub4.TakeAllBeansTrigger.Trigger: every baseHarry loses 25 beans (not below 0).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            foreach (var a in AllActors<baseHarry>())
            {
                a.numBeans = a.numBeans - 25;
                if (a.numBeans < 0) a.numBeans = 0;
            }
        }
    }

    /// <summary>Hand port of Hub4.TriggerToggleHasCloak (work/hp1/src/Hub4/TriggerToggleHasCloak.uc).</summary>
    public partial class TriggerToggleHasCloak
    {
        /// <summary>Hub4.TriggerToggleHasCloak.Trigger: ProcessTrigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>Hub4.TriggerToggleHasCloak.Touch: Engine.Trigger.Touch, then ProcessTrigger.</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            ProcessTrigger();
        }

        /// <summary>Hub4.TriggerToggleHasCloak.ProcessTrigger: toggle bHasCloak on every InvisibleHarry (all players).</summary>
        public virtual void ProcessTrigger()
        {
            foreach (var a in AllActors<InvisibleHarry>()) a.bHasCloak = !a.bHasCloak;
        }
    }
}
