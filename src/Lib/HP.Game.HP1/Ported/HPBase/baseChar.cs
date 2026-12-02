using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;
using static HP.Game.HP1.UStr;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseChar (work/hp1/src/HPBase/baseChar.uc), the NPC base: patrol (stations/paths or
    /// PatrolPoints), the cut-scene interface (capture, walk, turn, animate, talk), emotes and bump lines, information
    /// kiosks, spell reactions. Spec: docs/specs/hp1-cutscenes.md §4.
    /// <para>State code: a GotoState inside a function that state code calls ends that code (UE1 ProcessState steps
    /// the frame's new code pointer); <see cref="Left(Actor, int)"/> (Actor.FrameVersion) detects it so the C# code returns.</para>
    /// </summary>
    public partial class baseChar
    {
        /// <summary>
        /// True when the state code no longer runs: the actor was destroyed or changed state/label (GotoState, GotoLabel,
        /// also re-entering the same state) since <paramref name="frameVersion"/> = <see cref="Actor.FrameVersion"/> was
        /// read before the call.
        /// </summary>
        internal static bool Left(Actor a, int frameVersion) => a.bDeleteMe || a.FrameVersion != frameVersion;

        // ------------------------------------------------------------------------------------------------
        // Set-up and per-tick

        /// <summary>
        /// HPBase.baseChar.PreBeginPlay: find the player Harry and the camera; default cut-scene idle/walk animations from
        /// the patrol ones (else 'Breath'/'Walk'); transfigurable chars are SPELL_Transfiguration targets; spawn the
        /// blob shadow (Actor.Shadow).
        /// </summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            PlayerHarry = StoryEngine.FirstPlayerHarry(this);
            Cam = null;
            foreach (var c in AllActors<BaseCam>()) { Cam = c; break; }
            if (CutIdleAnim.IsNone) CutIdleAnim = !idleAnimName.IsNone ? idleAnimName : (Name)"Breath";
            if (CutWalkAnim.IsNone) CutWalkAnim = !walkAnimName.IsNone ? walkAnimName : (Name)"Walk";
            if (bCanTransform) eVulnerableToSpell = ESpellType.SPELL_Transfiguration;
            if (ShadowClass != null) Shadow = Spawn(ShadowClass, this);
        }

        /// <summary>HPBase.baseChar.startup (global): find Harry, the station destination and the first path node.</summary>
        public virtual void Global_startup()
        {
            P = StoryEngine.FirstPlayerHarry(this);
            destP = null;
            navP = null;
            foreach (var n in AllActors<NavigationPoint>())
            {
                navP = n;
                destP = n as baseStation;
                if (destP != null && destP.ObjectName == stationDestination) break;
                destP = null; navP = null;
            }
            navP = null;
            foreach (var n in AllActors<NavigationPoint>()) if (n.ObjectName == firstPath) { navP = n; break; }
        }

        /// <summary>HPBase.baseChar.Tick: information kiosk check; bump-line timer.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            impartInformation();
            fNextBumplineTime -= DeltaTime;
        }

        /// <summary>HPBase.baseChar.HarryWasHurt: empty (bosses override).</summary>
        public virtual void HarryWasHurt(bool bHarryWasKilled) { }

        /// <summary>
        /// HPBase.baseChar.PlayFootStep: a stone/wood/... footstep by the floor texture's FootstepSound, one of three by
        /// FRand, volume RandRange(0.7,1), pitch RandRange(0.9,1.1) (draw order kept); the floor texture comes from
        /// TraceTexture 128 below.
        /// </summary>
        public virtual void PlayFootStep()
        {
            if (FootRegion.Zone != null && FootRegion.Zone.bWaterZone)
            {
                PlaySound(WaterStep, Hp1Slot.Interact, 1f, false, 1000.0f, 1.0f);
                return;
            }
            // TraceTexture 128 below; no texture hit = Accessed None → FootstepSound 0 = FOOTSTEP_Stone (the stone set).
            var HitTexture = TraceTexture(Location + new Vector(0f, 0f, -128f), Location, out _);
            var surface = TextureFootstepSound(HitTexture);
            float decision = FRand();
            ObjRef step = HarryPotter.Harry.FootstepSound(surface, decision < 0.34f ? 1 : decision < 0.67f ? 2 : 3);
            float vol = RandRange(0.7f, 1.0f);
            float pitch = RandRange(0.9f, 1.1f);
            PlaySound(step, Hp1Slot.Interact, vol, false, 1000.0f, pitch);
        }

        /// <summary>HPBase.baseChar.TriggerSpecial: empty.</summary>
        public virtual void TriggerSpecial(Actor Other, int Info) { }

        /// <summary>
        /// HPBase.baseChar.impartInformation: an information kiosk (doesInform) plays its next speech when Harry comes
        /// within 100 and re-arms when he is 1000 away.
        /// </summary>
        public virtual void impartInformation()
        {
            if (doesInform && lastInform < 6 && !bHidden)
            {
                if (!wasInformed)
                {
                    if (P != null && VSize(Location - P.Location) < 100f)
                    {
                        lastInform = lastInform + 1;
                        for (int count = 0; count < 5; count++)
                        {
                            if ((int)information[count].speechNumber == lastInform)
                            {
                                PlaySound(information[count].informSpeech);
                                SpeechTime = GetSoundDuration(information[count].informSpeech);
                                LoopAnim(talkAnimName);
                                wasInformed = true;
                                break;
                            }
                        }
                    }
                }
                else if (P != null && VSize(Location - P.Location) > 1000f)
                {
                    wasInformed = false;
                    P.ClientMessage("cleared informed");
                }
            }
        }

        /// <summary>HPBase.baseChar.GetHealth: 1.</summary>
        public virtual float GetHealth() => 1.0f;

        /// <summary>HPBase.baseChar.GetSpecialHealth: 1.</summary>
        public virtual float GetSpecialHealth(int iVar, ref int iOutVar) => 1.0f;

        /// <summary>HPBase.baseChar.respondToStation: empty (subclasses react to the station's behaviour).</summary>
        public virtual void respondToStation() { }

        /// <summary>HPBase.baseChar.setBaseStation: take the station's first AI entry.</summary>
        public virtual void setBaseStation(baseStation S)
        {
            stationDestination = S.aiData[0].stationDestination;
            pathType = S.aiData[0].pathType;
            firstPath = S.aiData[0].firstPath;
            stationNumber = 0;
        }

        /// <summary>
        /// Engine.Pawn.FindPath (native 553, APawn::findPath Engine.dll!0x102220): the next path node from startPoint
        /// toward the point named DestClass (<see cref="NavGraph.FindPath"/>); None without a navigation network.
        /// </summary>
        public NavigationPoint FindPath(Actor startPoint, Name DestClass) =>
            Hp1Content.NavOf(XLevel)?.FindPath(XLevel, startPoint, DestClass);

        // ------------------------------------------------------------------------------------------------
        // Stations and patrol

        /// <summary>state HPBase.baseChar.atStation: face the station, respond, pause, take its next AI entry, patrol.</summary>
        public partial class atStation
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                switch (pc)
                {
                    case 0:
                        if (!self.bIgnoreStationRotations)
                        {
                            self.SetPhysics(EPhysics.PHYS_Rotating);
                            self.DesiredRotation = self.destP.Rotation;
                        }
                        { int fv = self.FrameVersion; self.respondToStation(); if (Left(self, fv)) return Stop; }
                        if (self.destP.aiData[self.stationNumber].PauseTime > 0f)
                        {
                            self.Sleep(self.destP.aiData[self.stationNumber].PauseTime);
                            return 1;
                        }
                        goto case 1;
                    case 1:
                        {
                            var d = self.destP.aiData[self.stationNumber];
                            self.stationDestination = d.stationDestination;
                            self.pathType = d.pathType;
                            self.firstPath = d.firstPath;
                            self.stationNumber = d.nextStationGroup;
                            self.GotoState("patrol");
                            return Stop;
                        }
                }
                return Stop;
            }
        }

        /// <summary>auto state HPBase.baseChar.patrol: walk a station path or a PatrolPoint chain, else idle.</summary>
        public partial class patrol
        {
            /// <summary>
            /// HPBase.baseChar.patrol.startup: find Harry; with bFollowPatrolPoints the first PatrolPoint (by tag or
            /// object name, only when navP is not set yet, so a return to patrol continues the chain); else the station
            /// destination and first path node.
            /// </summary>
            public override void startup(baseChar self)
            {
                self.P = StoryEngine.FirstPlayerHarry(self);
                if (self.bFollowPatrolPoints)
                {
                    if (self.navP == null)
                    {
                        self.navP = self.FirstPatrolNode();
                        self.PatrolPointLinkTag = (self.navP as PatrolPoint)?.PatrolPointLinkTag ?? Name.None;
                        self.LastNavP = self.navP;
                    }
                }
                else
                {
                    if (!self.stationDestination.IsNone)
                    {
                        self.destP = null;
                        foreach (var n in self.AllActors<NavigationPoint>())
                        {
                            var st = n as baseStation;
                            if (st != null && st.ObjectName == self.stationDestination) { self.destP = st; self.navP = n; break; }
                        }
                        if (self.destP == null) self.navP = null;
                    }
                    if (!self.firstPath.IsNone)
                    {
                        self.navP = null;
                        foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                    }
                }
            }

            /// <summary>HPBase.baseChar.patrol.EndState: reset the fray-move clock and request.</summary>
            public override void EndState(Actor a)
            {
                var self = (baseChar)a;
                self.LastLevelTime = 0f;
                self.bMoveRequest = false;
            }

            /// <summary>HPBase.baseChar.patrol.Tick: global Tick, then the fray move requested by MoveTo_Fray(Spline).</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (baseChar)a;
                self.Global_Tick(dtime);
                if (self.bMoveRequest)
                {
                    self.bMoveRequest = false;
                    self.vLastLocation = self.Location;
                    self.MoveSmooth(self.vMoveRequest);
                }
            }

            static readonly string[] _labels = { "Begin", "moveLoop", "idleLoop" };
            public override string[] Labels => _labels;
            // pc: 0 Begin, 1 moveLoop, 2 idleLoop; 10.. internal resume points.

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.Enable("Tick");
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        { int fv = self.FrameVersion; self.startup(); if (Left(self, fv)) return Stop; }
                        if (!self.bFollowPatrolPoints && self.firstPath.IsNone) goto case 2;
                        self.patrolPlayWalkAnim();
                        goto case 1;
                    case 1: // moveLoop:
                        if (!self.bFollowPatrolPoints) self.Next = self.FindPath(self.navP, self.stationDestination);
                        // navP None (no first patrol point): Accessed None reads false / a zero vector (M4.4: sneak actors activated without one).
                        if (self.bFollowPatrolPoints && self.bUseFraySplines && !self.bGoBackToLastNavPoint && self.navP is PatrolPoint fp && fp.bHasSplineInfo)
                            goto case 11;
                        goto case 13;
                    case 11: // while (!MoveTo_FraySpline()) sleep(0.005);
                        if (!self.MoveTo_FraySpline()) { self.Sleep(0.005f); return 11; }
                        goto case 20;
                    case 13: // do {
                        if (self.bFollowPatrolPoints && self.bGoBackToLastNavPoint)
                        {
                            self.navP = self.LastNavP;
                            self.bGoBackToLastNavPoint = false;
                        }
                        if (self.bFollowPatrolPoints && self.bUseFrayMoveTo) goto case 14;
                        self.MoveTo(LocationOf(self.navP));
                        return 15;
                    case 14: // while (!MoveTo_Fray()) sleep(0.005);
                        if (!self.MoveTo_Fray()) { self.Sleep(0.005f); return 14; }
                        goto case 15;
                    case 15:
                        self.Sleep(0.005f);
                        return 16;
                    case 16: // } until (vsize(location - navP.location) < fNavPointColRadius);
                        if (!(VSize(self.Location - LocationOf(self.navP)) < self.fNavPointColRadius)) goto case 13;
                        goto case 20;
                    case 20:
                        self.impartInformation();
                        {
                            int fv = self.FrameVersion;
                            if (self.bFollowPatrolPoints) self._PawnAtPatrolPoint(self.navP as PatrolPoint);
                            else if (self.destP == self.navP) self.PawnAtStation();
                            if (Left(self, fv)) return Stop;
                        }
                        if (self.bFollowPatrolPoints)
                        {
                            self.tempNavP = self.navP;
                            var pp = self.navP as PatrolPoint;
                            if (pp == null || pp.NextPatrolPoint == null) self.navP = self.FindClosestPatrolPoint(self.LastNavP, self.navP);
                            else self.navP = pp.NextPatrolPoint;
                            self.LastNavP = self.tempNavP;
                            { int fv = self.FrameVersion; self._PostPawnAtPatrolPoint(self.LastNavP as PatrolPoint, self.navP as PatrolPoint); if (Left(self, fv)) return Stop; }
                        }
                        else self.navP = self.Next as NavigationPoint;
                        if (self.navP == null) goto case 2;
                        goto case 30;
                    case 2: // idleLoop: while (true) { ... }
                        self.LoopAnim(self.idleAnimName);
                        self.impartInformation();
                        self.Sleep(self.SpeechTime);
                        return 21;
                    case 21:
                        self.SpeechTime = 0f;
                        self.Sleep(0.5f);
                        return 22;
                    case 22:
                        if (self.bLoopPath)
                        {
                            if (self.bFollowPatrolPoints) self.navP = self.FirstPatrolNode();
                            else
                            {
                                self.navP = null;
                                foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                            }
                            goto case 30; // break the while loop
                        }
                        goto case 2;
                    case 30:
                        self.Next = null;
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>The first patrol node: by firstPatrolPointTag, else by object name firstPatrolPointObjectName.</summary>
        NavigationPoint FirstPatrolNode()
        {
            if (!firstPatrolPointTag.IsNone)
            {
                foreach (var n in AllActors<NavigationPoint>(firstPatrolPointTag)) return n;
                return null;
            }
            foreach (var n in AllActors<NavigationPoint>()) if (n.ObjectName == firstPatrolPointObjectName) return n;
            return null;
        }

        /// <summary>state HPBase.baseChar.statePatrolPointPause: pause animation, optional look direction, wait, patrol.</summary>
        public partial class statePatrolPointPause
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                var lp = self.LastNavP as PatrolPoint;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim(lp.PauseAnim, 1.0f, 0.5f);
                        if (lp.bUseLookDir)
                        {
                            // The character's own location, so it always faces the same way.
                            self.TurnTo(self.Location + lp.lookDir);
                            return 1;
                        }
                        goto case 1;
                    case 1:
                        self.Sleep(lp.pausetime);
                        return 2;
                    case 2:
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// HPBase.baseChar.MoveTo_FraySpline: advance along the Hermite-like "fray spline" between the previous and the
        /// next PatrolPoint at GroundSpeed (Level.TimeSeconds clock, at most 0.1 s per step); the move is applied by the
        /// patrol Tick (bMoveRequest). True when within 1 unit (2D) of the point.
        /// </summary>
        public virtual bool MoveTo_FraySpline()
        {
            if (LastLevelTime == 0f) LastLevelTime = Level.TimeSeconds;
            float dtime = Level.TimeSeconds - LastLevelTime;
            LastLevelTime = Level.TimeSeconds;
            dtime = dtime < 0.1f ? dtime : 0.1f;
            var np = (PatrolPoint)navP;
            float d = GroundSpeed * dtime;
            float t = d / np.GetTanLenIn();
            float NewTimeOnPath = fTimeOnPath + t;
            if (NewTimeOnPath > 1f) NewTimeOnPath = 1f;
            Vector v2 = navP.Location + (np.vFraySplineTangent * -np.GetTanLenIn() * (1f - NewTimeOnPath));
            var pprev = np.PrevPatrolPoint;
            Vector v1 = pprev.Location + pprev.vFraySplineTangent * pprev.GetTanLenOut() * NewTimeOnPath;
            Vector v = v1 + (v2 - v1) * EaseBetween(NewTimeOnPath);
            Vector vMove = v - Location;
            vMove.Z = 0f;
            float speed2 = VSize(vMove) / dtime;
            if (speed2 > GroundSpeed * 1.5f) vMove *= GroundSpeed * 1.5f / speed2;
            v1 = Location - vLastLocation;
            if (v1.X != 0f || v1.Y != 0f) DesiredRotation = ToRotator(v1 * new Vector(1f, 1f, 0f));
            fTimeOnPath = NewTimeOnPath;
            bMoveRequest = true;
            vMoveRequest = vMove;
            if (VSize2D(Location - navP.Location) < 1f)
            {
                fTimeOnPath = 0f;
                LastLevelTime = 0f;
                return true;
            }
            return false;
        }

        /// <summary>
        /// HPBase.baseChar.MoveTo_Fray: step straight toward navP at GroundSpeed (applied by the patrol Tick); true once
        /// the point has been passed (the 2D vectors to it before and after the last move point opposite ways).
        /// </summary>
        public virtual bool MoveTo_Fray()
        {
            if (LastLevelTime == 0f) LastLevelTime = Level.TimeSeconds;
            float dtime = Level.TimeSeconds - LastLevelTime;
            LastLevelTime = Level.TimeSeconds;
            dtime = dtime < 0.1f ? dtime : 0.1f;
            float d = GroundSpeed * dtime;
            Vector vMove = Normal((navP.Location - Location) * new Vector(1f, 1f, 0f)) * d;
            Vector v = vLastLocation;
            Vector v1 = Location - vLastLocation;
            if (v1.X != 0f || v1.Y != 0f) DesiredRotation = ToRotator(v1 * new Vector(1f, 1f, 0f));
            bMoveRequest = true;
            vMoveRequest = vMove;
            v1 = navP.Location - v;
            Vector v2 = navP.Location - Location;
            v1.Z = 0f;
            v2.Z = 0f;
            float t = Dot(v1, v2);
            if (t <= 0f)
            {
                LastLevelTime = 0f;
                return true;
            }
            return false;
        }

        /// <summary>HPBase.baseChar.EaseBetween: quadratic ease-in/ease-out of t in [0,1].</summary>
        public virtual float EaseBetween(float T)
        {
            if (T <= 0f) return 0f;
            if (T < 0.5f) return 2.0f * T * T;
            if (T < 1.0f) return 1.0f - 2.0f * (1.0f - T) * (1.0f - T);
            return 1.0f;
        }

        /// <summary>HPBase.baseChar.patrolPlayWalkAnim: LoopAnim(walkAnimName).</summary>
        public virtual void patrolPlayWalkAnim() => LoopAnim(walkAnimName);

        /// <summary>
        /// HPBase.baseChar.FindClosestPatrolPoint: nearest PatrolPoint (same PatrolPointLinkTag when set) other than the
        /// two excluded ones, closer than 100000.
        /// </summary>
        public virtual PatrolPoint FindClosestPatrolPoint(Actor ExclusionActor1, Actor ExclusionActor2)
        {
            float fClosestDist = 100000f;
            PatrolPoint ClosestActor = null;
            foreach (var pp in AllActors<PatrolPoint>())
            {
                if (!PatrolPointLinkTag.IsNone && PatrolPointLinkTag != pp.PatrolPointLinkTag) continue;
                float fDist = VSize(Location - pp.Location);
                if (pp != ExclusionActor1 && pp != ExclusionActor2 && fDist < fClosestDist)
                {
                    fClosestDist = fDist;
                    ClosestActor = pp;
                }
            }
            return ClosestActor;
        }

        /// <summary>HPBase.baseChar.PawnAtStation: GotoState('atstation').</summary>
        public virtual void PawnAtStation() => GotoState("atstation");

        /// <summary>HPBase.baseChar._PawnAtPatrolPoint: PawnAtPatrolPoint, then the point's EventToSend.</summary>
        public virtual void _PawnAtPatrolPoint(PatrolPoint PP)
        {
            PawnAtPatrolPoint(PP);
            if (PP != null && !PP.EventToSend.IsNone) TriggerEvent(PP.EventToSend, null, this);
        }

        /// <summary>HPBase.baseChar.PawnAtPatrolPoint: empty.</summary>
        public virtual void PawnAtPatrolPoint(PatrolPoint PP) { }

        /// <summary>
        /// HPBase.baseChar._PostPawnAtPatrolPoint: PostPawnAtPatrolPoint; the point may destroy the pawn, stop a boss
        /// encounter or make it pause (statePatrolPointPause).
        /// </summary>
        public virtual void _PostPawnAtPatrolPoint(PatrolPoint CurrentP, PatrolPoint NextP)
        {
            PostPawnAtPatrolPoint(CurrentP, NextP);
            if (CurrentP == null) return;   // Accessed None (M4.4): no patrol point reached
            if (CurrentP.bDestroyPawn) Destroy();
            if (CurrentP.bStopBossEncounter) StopBossEncounter();
            if (CurrentP.pausetime > 0f) GotoState("statePatrolPointPause");
        }

        /// <summary>HPBase.baseChar.PostPawnAtPatrolPoint: empty.</summary>
        public virtual void PostPawnAtPatrolPoint(PatrolPoint CurrentP, PatrolPoint NextP) { }

        /// <summary>HPBase.baseChar.StopBossEncounter: playerHarry.StopBossEncounter().</summary>
        public virtual void StopBossEncounter() => PlayerHarry.StopBossEncounter();

        /// <summary>HPBase.baseChar.findDelimText: text between the first startToken and the first endToken.</summary>
        public virtual bool findDelimText(string Line, ref string Text, string startToken, string endToken)
        {
            int start = InStr(Line, startToken);
            if (start < 0) return false;
            int end = InStr(Line, endToken);
            if (end > 0 && end > start)
            {
                Text = Mid(Line, start + 1, (end - start) - 1);
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------------------------------------
        // Bump lines and emotes

        /// <summary>
        /// HPBase.baseChar.Bump: Harry bumping a char with bump lines (not emoting, not in a cut scene) hears its next
        /// line (in order, or Rand(6) with bRandomBumpLine) once the last one has finished; Harry's idle is held off.
        /// </summary>
        public override void Global_Bump(Actor Other)
        {
            base.Global_Bump(Other);
            if (!bUseBumpLine) return;
            if (bEmoting) return;
            var h = Other as baseHarry;
            if (h == null) return;
            var hud = PlayerHarry?.CutHud();
            if (hud != null && hud.bCutSceneMode) return;
            h.WaitingCount = -2;
            if (fNextBumplineTime > 0f) return;
            if (bRandomBumpLine)
            {
                curBumpLine = Rand(6);
                while (string.IsNullOrEmpty(BumpLines[curBumpLine]) && curBumpLine > 0) curBumpLine--;
            }
            else
            {
                curBumpLine++;
                // The original reads BumpLines[6] (out of bounds: "") once when curBumpLine reaches 6.
                while (BumpLine(curBumpLine) == "" && curBumpLine != 0) curBumpLine = (curBumpLine + 1) % MAX_BUMPLINES;
            }
            if (BumpLine(curBumpLine) != "") fNextBumplineTime = DoEmoteLine(BumpLines[curBumpLine]);
        }

        string BumpLine(int i) => i >= 0 && i < BumpLines.Length ? (BumpLines[i] ?? "") : "";

        /// <summary>
        /// HPBase.baseChar.DoEmoteLine: "&lt;dialogID&gt;" is delivered through the narrator, "(emote)" played for its
        /// duration, "[event]" triggered; returns the duration + 0.75 (0 while already emoting).
        /// </summary>
        public virtual float DoEmoteLine(string Line)
        {
            if (bEmoting) return 0f;
            float duration = 2.0f;
            string dialogID = "", emoteName = "", triggerName = "";
            if (findDelimText(Line, ref dialogID, "<", ">"))
            {
                PlayerHarry.ClientMessage("Delivering dialog:" + dialogID);
                PlayerHarry.theNarrator?.NoteTalker(this, dialogID); // Not the original: presentation only (speaker names)
                duration = PlayerHarry.theNarrator.DeliverDialog(dialogID);
            }
            if (findDelimText(Line, ref emoteName, "(", ")")) DoEmote(emoteName, duration);
            if (findDelimText(Line, ref triggerName, "[", "]")) TriggerEvent(ToName(triggerName), this, this);
            PlayerHarry.ClientMessage("Did EmoteLine. Text:" + dialogID + " Emote:" + emoteName);
            duration += 0.75f;
            return duration;
        }

        /// <summary>HPBase.baseChar.FindDialog: the narrator's.</summary>
        public virtual bool FindDialog(string dialogID, ref ObjRef dlgSound, ref string dlgText) =>
            PlayerHarry.theNarrator.FindDialog(dialogID, ref dlgSound, ref dlgText);

        /// <summary>HPBase.baseChar.FindEmote: the narrator's.</summary>
        public virtual bool FindEmote(string dialogID, ref ObjRef dlgSound) => PlayerHarry.theNarrator.FindEmote(dialogID, ref dlgSound);

        /// <summary>
        /// HPBase.baseChar.DoEmote: pick the named emote (case-insensitive) and play it in state Emoting for
        /// <paramref name="duration"/>. An unknown name still enters Emoting with the previous curEmote.
        /// </summary>
        public virtual void DoEmote(string Name, float duration)
        {
            if (EqI(Name, "none") || Name == "") return;
            if (bEmoting) return;
            for (int i = 0; i < MAX_EMOTES; i++)
            {
                if (EqI(Emotes[i].EmoteName, Name))
                {
                    EmoteSaveState = GetStateName();
                    curEmote = Emotes[i];
                    break;
                }
            }
            bEmoting = true;
            fEmoteFinishTime = duration;
            GotoState("Emoting");
        }

        /// <summary>state HPBase.baseChar.Emoting: start anim facing Harry, loop until the line ends, stop anim, back.</summary>
        public partial class Emoting
        {
            /// <summary>HPBase.baseChar.Emoting.BeginState: no bumps.</summary>
            public override void BeginState(Actor a) => a.Disable("Bump");

            /// <summary>HPBase.baseChar.Emoting.Tick: global Tick, count down the emote.</summary>
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (baseChar)a;
                self.Global_Tick(fDeltaTime);
                self.fEmoteFinishTime -= fDeltaTime;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Bump");
                        self.Enable("Tick");
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        self.CutSaveHeading = self.Rotation;
                        self.RotationRate.Pitch = 0;
                        if (!self.curEmote.StartAnim.IsNone)
                        {
                            self.PlayAnim(self.curEmote.StartAnim);
                            self.TurnTo(self.PlayerHarry.Location);
                            return 1;
                        }
                        goto case 3;
                    case 1:
                        self.FinishAnim();
                        return 3;
                    case 3:
                        if (!self.curEmote.LoopAnim.IsNone)
                        {
                            self.TurnTo(self.PlayerHarry.Location);
                            return 4;
                        }
                        goto case 5;
                    case 4:
                        self.LoopAnim(self.curEmote.LoopAnim);
                        goto case 5;
                    case 5: // while (fEmoteFinishTime > 0) sleep(0.2);
                        if (self.fEmoteFinishTime > 0f) { self.Sleep(0.2f); return 5; }
                        self.bEmoting = false;
                        if (!self.curEmote.StopAnim.IsNone)
                        {
                            self.PlayAnim(self.curEmote.StopAnim);
                            self.TurnTo(self.PlayerHarry.Location);
                            return 6;
                        }
                        goto case 8;
                    case 6:
                        self.FinishAnim();
                        return 8;
                    case 8:
                        self.DesiredRotation = self.CutSaveHeading;
                        self.Enable("Bump");
                        self.GotoState(self.EmoteSaveState);
                        return Stop;
                }
                return Stop;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Cut-scene interface

        /// <summary>HPBase.baseChar.CutCapture: remember the state to return to.</summary>
        public virtual void CutCapture() => CutSaveState = GetStateName();

        /// <summary>HPBase.baseChar.CutRelease: back to the remembered state.</summary>
        public virtual void CutRelease() => GotoState(CutSaveState);

        /// <summary>state HPBase.baseChar.CutIdle: loop the cut-scene idle animation.</summary>
        public partial class CutIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                if (pc == 0) self.LoopAnim(self.CutIdleAnim);
                return Stop;
            }
        }

        /// <summary>HPBase.baseChar.CutDoTalk: talk for <paramref name="Delay"/> seconds (CutTalking).</summary>
        public virtual void CutDoTalk(float Delay)
        {
            CutStopTalkingTime = Delay;
            GotoState("CutTalking");
        }

        /// <summary>state HPBase.baseChar.CutTalking: start anim, talk loop until the line ends, end anim, idle.</summary>
        public partial class CutTalking
        {
            /// <summary>HPBase.baseChar.CutTalking.Tick: global Tick, count down the line.</summary>
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (baseChar)a;
                self.Global_Tick(fDeltaTime);
                self.CutStopTalkingTime -= fDeltaTime;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        self.PlayAnim(self.CutTalkStartAnim);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.LoopAnim(self.CutTalkAnim);
                        goto case 2;
                    case 2:
                        if (self.CutStopTalkingTime > 0f) { self.Sleep(0.2f); return 2; }
                        self.PlayAnim(self.CutTalkEndAnim);
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.LoopAnim(self.CutIdleAnim);
                        self.GotoState("CutIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>HPBase.baseChar.CutMoveTo: walk to <paramref name="Dest"/>, then cue (None cues at once).</summary>
        public virtual void CutMoveTo(Actor Dest, baseScript script, string cue)
        {
            CutWalkDest = Dest;
            CutNotifyScript = script;
            CutCueString = cue;
            if (Dest == null)
            {
                CutNotifyScript.CutCue(CutCueString);
                CutCueString = "";
                CutNotifyScript = null;
                return;
            }
            SetupMoveTo(Dest);
            GotoState("CutMovingTo");
        }

        /// <summary>HPBase.baseChar.SetupMoveTo: timeout = horizontal distance / GroundSpeed + 1 s.</summary>
        public virtual void SetupMoveTo(Actor actorDest)
        {
            CutWalkDest = actorDest;
            Vector curLoc = Location;
            Vector dest = CutWalkDest.Location;
            dest.Z = curLoc.Z;
            CutMoveToTimeout = VSize(dest - curLoc) / GroundSpeed;
            CutMoveToTimeout += 1.0f;
            bCutArrived = false;
        }

        /// <summary>state HPBase.baseChar.CutMovingTo: scripted walk driven from Tick.</summary>
        public partial class CutMovingTo
        {
            /// <summary>
            /// HPBase.baseChar.CutMovingTo.Tick: global Tick; head for the destination (same height) at GroundSpeed with
            /// MoveSmooth up 15 / step / down 15; arrive with a partial step; after the timeout teleport and drop.
            /// </summary>
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (baseChar)a;
                self.Global_Tick(fDeltaTime);
                if (self.bCutArrived) return;
                Vector curLoc = self.Location;
                Vector dest = self.CutWalkDest.Location;
                dest.Z = curLoc.Z;
                Vector heading = Normal(dest - curLoc);
                self.DesiredRotation = ToRotator(heading);
                self.DesiredRotation.Pitch = 0;
                Vector delta = (heading * self.GroundSpeed) * fDeltaTime;
                delta.Z += 0.1f;
                if (VSize(delta) < VSize(dest - curLoc))
                {
                    self.MoveSmooth(new Vector(0f, 0f, 15f));
                    self.MoveSmooth(delta);
                    self.MoveSmooth(new Vector(0f, 0f, -15f));
                }
                else
                {
                    self.MoveSmooth(new Vector(0f, 0f, 15f));
                    self.MoveSmooth(dest - curLoc);
                    self.MoveSmooth(new Vector(0f, 0f, -15f));
                    self.bCutArrived = true;
                }
                self.CutMoveToTimeout -= fDeltaTime;
                if (self.CutMoveToTimeout < 0f && !self.bCutArrived)
                {
                    self.SetLocation(self.CutWalkDest.Location);
                    self.MoveSmooth(new Vector(0f, 0f, -100f));
                    self.bCutArrived = true;
                }
            }

            static readonly string[] _labels = { "Begin", "moveLoop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        self.LoopAnim(self.CutWalkAnim);
                        goto case 1;
                    case 1:
                        if (!self.bCutArrived) { self.Sleep(0.1f); return 1; }
                        if (self.CutNotifyScript != null)
                        {
                            self.CutNotifyScript.CutCue(self.CutCueString);
                            self.CutCueString = "";
                            self.CutNotifyScript = null;
                        }
                        self.GotoState("CutIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>HPBase.baseChar.CutTurnTo: turn toward <paramref name="Dest"/>, then cue (None cues at once).</summary>
        public virtual void CutTurnTo(Actor Dest, baseScript script, string cue)
        {
            CutTurnDest = Dest;
            CutNotifyScript = script;
            CutCueString = cue;
            if (Dest == null)
            {
                CutNotifyScript.CutCue(CutCueString);
                CutCueString = "";
                CutNotifyScript = null;
                return;
            }
            GotoState("CutTurningTo");
        }

        /// <summary>state HPBase.baseChar.CutTurningTo: rotating physics, latent TurnTo, cue, CutIdle.</summary>
        public partial class CutTurningTo
        {
            static readonly string[] _labels = { "Begin", "moveLoop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        goto case 1;
                    case 1:
                        self.TurnTo(self.CutTurnDest.Location);
                        return 2;
                    case 2:
                        if (self.CutNotifyScript != null)
                        {
                            self.CutNotifyScript.CutCue(self.CutCueString);
                            self.CutCueString = "";
                            self.CutNotifyScript = null;
                        }
                        self.GotoState("CutIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>HPBase.baseChar.CutAnimate: play the animation once (CutAnimating), then CutIdle.</summary>
        public virtual void CutAnimate(Name animName, baseScript script, string cue)
        {
            CutAnimName = animName;
            GotoState("CutAnimating");
        }

        /// <summary>state HPBase.baseChar.CutAnimating.</summary>
        public partial class CutAnimating
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        self.PlayAnim(self.CutAnimName);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.GotoState("CutIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>HPBase.baseChar.CutSetIdleAnim.</summary>
        public virtual void CutSetIdleAnim(Name animName) => CutIdleAnim = animName;

        /// <summary>HPBase.baseChar.CutSetWalkAnim.</summary>
        public virtual void CutSetWalkAnim(Name animName) => CutWalkAnim = animName;

        // ------------------------------------------------------------------------------------------------
        // Spells

        /// <summary>
        /// HPBase.baseChar.TakeSpellEffect: Transfiguration/Flintifores turn a bCanTransform char into transformInto
        /// (spawned 30 up) and destroy it; Flipendo/Reparo call their handlers once (bFlipTarget/bRepairoTarget);
        /// fire spells always hit. A hit with bSpellCausesTrigger triggers Event.
        /// </summary>
        public virtual bool Global_TakeSpellEffect(baseSpell Spell)
        {
            bool isHit = false;
            // class'spellLev' names no class in the HP1 packages (None): the original's first test never matches.
            if (Spell is spellTrans || Spell is spellFlint)
            {
                if (bCanTransform)
                {
                    Vector spawnLoc = Location;
                    spawnLoc.Z = Location.Z + 30f;
                    Spawn(transformInto, null, default, spawnLoc);
                    bCanTransform = false;
                    Destroy();
                    isHit = true;
                }
            }
            else if (Spell is spellFlip)
            {
                if (bFlipTarget)
                {
                    bFlipTarget = false;
                    HandleFlipSpell();
                    isHit = true;
                }
            }
            else if (Spell is spellRepairo)
            {
                if (bRepairoTarget)
                {
                    bRepairoTarget = false;
                    HandleRepairoSpell();
                    isHit = true;
                }
            }
            else if (Spell is spellFire)
            {
                HandleFireSpell();
                isHit = true;
            }
            else if (Spell is spellIncendio)
            {
                HandleIncendioSpell();
                isHit = true;
            }
            if (isHit && bSpellCausesTrigger && !Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, this);
            return isHit;
        }

        /// <summary>HPBase.baseChar.HandleFlipSpell: nothing (subclasses).</summary>
        public virtual bool HandleFlipSpell() => false;

        /// <summary>HPBase.baseChar.HandleRepairoSpell: spawn the repaired class and its effect, destroy self.</summary>
        public virtual bool HandleRepairoSpell()
        {
            if (classRepairInto != null) Spawn(classRepairInto, null, default, Location);
            if (classRepairParticalFX != null) Spawn(classRepairParticalFX, null, default, Location);
            Destroy();
            return false;
        }

        /// <summary>HPBase.baseChar.HandleFireSpell: 5 damage.</summary>
        public virtual bool HandleFireSpell()
        {
            TakeDamage(5, null, Vector.Zero, Vector.Zero, Name.None);
            return false;
        }

        /// <summary>HPBase.baseChar.HandleIncendioSpell: nothing.</summary>
        public virtual void Global_HandleIncendioSpell() { }
    }
}
