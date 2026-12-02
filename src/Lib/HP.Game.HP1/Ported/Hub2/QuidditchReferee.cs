using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.HProps;
using HP.Game.HP1.Quidditch;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub2
{
    /// <summary>
    /// Hand port of Hub2.QuidditchReferee (work/hp1/src/Hub2/QuidditchReferee.uc): the rules and flow of a Quidditch
    /// match (docs/milestones/M4.10.md §1) and, through Hub5.FlyingKeyReferee, of the flying-keys game (M4.9): intro
    /// cut-scene parts, the snitch-tracking progress (proximity mechanic, or the hoop trail), the catch phase, scoring,
    /// commentary and crowd cheers, the win/lose endings for the story matches and the league.
    /// • The broom map is player 1's (co-op AD1, BroomHarry.OnPlayerPossessed opens the solo section).
    /// • The league page (HPMenu.FEQuidMatchPage in the console's menu book) is <see cref="QuidLeague"/>.
    /// ClientMessage/Log lines are debug output and not reproduced.
    /// </summary>
    public partial class QuidditchReferee
    {
        /// <summary>Custom event when a league match ends ("QuidLeague:&lt;gryff&gt;:&lt;opp&gt;"): the host opens the league page.</summary>
        public const string LeagueFinishedEvent = "QuidLeague";

        QuidHud Hud => Harry?.myHUD as QuidHud;

        /// <summary>Hub2.QuidditchReferee.PlayBigCheer: the crowd's big cheer (SLOT_Talk, radius 10000).</summary>
        public virtual void PlayBigCheer() => PlaySound("HPSounds.Quidditch_sfx.big_cheerstream", Hp1Slot.Talk, null, false, 10000.0f);

        /// <summary>Hub2.QuidditchReferee.PreBeginPlay: Super; commentator (spawned when needed); the big cheer; the opponent house.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            Commentator = null;
            foreach (var c in AllActors<QuidCommentator>()) { Commentator = c; break; }
            if (bNeedsCommentator && Commentator == null) Commentator = (QuidCommentator)Spawn(typeof(QuidCommentator));
            PlayBigCheer();
            if (Commentator != null)
            {
                switch (Opponent)
                {
                    case QuidCommentator.HouseAffiliation.HA_Ravenclaw:
                    case QuidCommentator.HouseAffiliation.HA_Hufflepuff:
                    case QuidCommentator.HouseAffiliation.HA_Slytherin:
                        Commentator.SetOpponent(Opponent);
                        break;
                }
            }
        }

        /// <summary>
        /// Hub2.QuidditchReferee.PostBeginPlay: Super; Harry, snitch, the opposing seeker; crowd chains per team; QuidHud;
        /// progress sounds; flags; start in GameIntro.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            // Not the original (co-op): player 1's BroomHarry (original: the first BroomHarry; the same with one player).
            Harry = XLevel?.PlayerOne() as BroomHarry;
            if (Harry == null) foreach (var h in AllActors<BroomHarry>()) { Harry = h; break; }
            Snitch = null;
            foreach (var s in AllActors<Snitch>()) { Snitch = s; break; }
            Seeker = null;
            foreach (var p in AllActors<QuidPlayer>())
                if (p.InitialState == "Seeker") { Seeker = p; break; }
            foreach (var crowd in AllActors<QuidditchCrowd>())
            {
                int team;
                if (crowd.Affiliation == QuidCommentator.HouseAffiliation.HA_Gryffindor) team = (int)TeamAffiliation.TA_Gryffindor;
                else if (crowd.Affiliation == Opponent) team = (int)TeamAffiliation.TA_Opponent;
                else team = (int)TeamAffiliation.TA_Neutral;
                crowd.NextCrowd = Crowds[team];
                Crowds[team] = crowd;
            }
            if (Harry != null) Harry.HUDType = typeof(QuidHud);
            for (int i = 0; i < NUM_PROGRESS_SOUNDS; i++) ProgressSounds[i] = "HPSounds.Quidditch_sfx.Q_Through_Hoop" + (i + 1).ToString("00");
            bSnitchVisible = false;
            bSeekerJoinedPursuit = false;
            bHarryJoinedPursuit = false;
            bHarryReaching = false;
            InitialState = "GameIntro";
        }

        /// <summary>
        /// GameReferee.PlayMode → league or hub flow: PM_Auto = not HPConsole.bInHubFlow. Not the original (no console in
        /// a level here, M4.8 §4): without a console, the league's "playing Quidditch from the page" flag or a league map
        /// (Quid_*, Dobby.int index ≥ 40) means league mode.
        /// </summary>
        bool DecideLeagueMode()
        {
            switch (PlayMode)
            {
                case GamePlayMode.PM_InHubFlow: return false;
                case GamePlayMode.PM_MenuDirect: return true;
            }
            if (Console is HPConsole c) return !c.bInHubFlow;
            if (QuidLeague.Of(XLevel).PlayingQuidditch) return true;
            var lvl = Hp1LevelFlow.Of(XLevel)?.Find(XLevel?.LevelId);
            return lvl != null && lvl.IsLeague;
        }

        /// <summary>Hub2.QuidditchReferee.OnPlayerPossessed: Super; the play mode (see DecideLeagueMode).</summary>
        public override void OnPlayerPossessed()
        {
            base.OnPlayerPossessed();
            bLeagueMode = DecideLeagueMode();
        }

        /// <summary>
        /// Hub2.QuidditchReferee.ComputeScore: random scores (Rand(14)·10 each), 150 for the snitch; whether this wins the
        /// league (the league page's rule).
        /// </summary>
        public virtual void ComputeScore(bool bGryffWon)
        {
            GryffScore = Rand(14) * 10;
            OpponentScore = Rand(14) * 10;
            if (bGryffWon) GryffScore += 150;
            else OpponentScore += 150;
            bWonLeague = QuidLeague.Of(XLevel).DoesTeam0WinLeagueWithThisScore(GryffScore, OpponentScore);
        }

        /// <summary>Every 8–11 s one team's crowd chain cheers (GamePlay and GameCatch ticks); true when it did.</summary>
        bool CheerIfTime(out TeamAffiliation eTeam)
        {
            eTeam = TeamAffiliation.TA_Gryffindor;
            if (Level.TimeSeconds <= fTimeToCheer) return false;
            eTeam = Rand(2) == 0 ? TeamAffiliation.TA_Gryffindor : TeamAffiliation.TA_Opponent;
            Crowds[(int)eTeam]?.Cheer();
            fTimeToCheer = Level.TimeSeconds + 8.0f + 3.0f * FRand();
            return true;
        }

        /// <summary>
        /// The tracking geometry of GamePlay.Tick: Harry's distance to the point fTrackingOffset behind the snitch along
        /// Harry's heading, and the three radii compressed by the progress.
        /// </summary>
        public float ProximityToSnitch(out float fMaxGainRadius, out float fNeutralRadius, out float fMaxLossRadius)
        {
            float fTrackingOffset = (1.0f - (fProgressPercent / 100.0f)) * fSnitchTrackingOffset;
            float fCompression = 1.0f - (fProgressPercent / 100.0f) * ((fSnitchNeutralRadiusAt0 - fSnitchNeutralRadiusAt100) / fSnitchNeutralRadiusAt0);
            fMaxGainRadius = fCompression * fSnitchMaxGainRadiusAt0;
            fNeutralRadius = fCompression * fSnitchNeutralRadiusAt0;
            fMaxLossRadius = fCompression * fSnitchMaxLossRadiusAt0;
            if (Harry == null || Snitch == null) return float.MaxValue;
            var test = -fTrackingOffset * ToVector(Harry.Rotation) + Snitch.Location;
            return VSize(Harry.Location - test);
        }

        /// <summary>The progress rate (%/s) of GamePlay.Tick for a proximity and the radii.</summary>
        public static float ProgressRate(bool bSnitchHidden, float fProximity, float fMaxGainRadius, float fNeutralRadius, float fMaxLossRadius,
            float fMaxGainRate, float fMaxLossRate)
        {
            if (bSnitchHidden) return -fMaxLossRate;
            if (fProximity >= fMaxLossRadius) return -fMaxLossRate;
            if (fProximity <= fMaxGainRadius) return fMaxGainRate;
            if (fProximity > fNeutralRadius) return -fMaxLossRate * (fProximity - fNeutralRadius) / (fMaxLossRadius - fNeutralRadius);
            return fMaxGainRate * (fProximity - fNeutralRadius) / (fMaxGainRadius - fNeutralRadius);
        }

        static float SafeTime(QuidditchReferee self, bool bNoGap) => self.Commentator.TimeLeftUntilSafeToSayAComment(bNoGap);

        /// <summary>FEQuidMatchPage.FinishGame(GryffScore, OpponentScore) on the league; the host is told to open the page.</summary>
        void FinishLeagueMatch()
        {
            QuidLeague.Of(XLevel).FinishGame(GryffScore, OpponentScore);
            XLevel?.Emit(new SimEvent(SimEventKind.Custom, this, LeagueFinishedEvent + ":" + GryffScore + ":" + OpponentScore, 0f));
        }

        /// <summary>state Hub2.QuidditchReferee.GameIntro: the intro cut scene; its trigger starts the players flying.</summary>
        public partial class GameIntro
        {
            public override void BeginState(Actor a) => a.TriggerEvent("Intro", a, null);

            public override void OnCutSceneEvent(GameReferee r, Name CutSceneTag)
            {
                foreach (var p in r.AllActors<QuidPlayer>()) p.Trigger(r, null);
                r.GotoState("GameIntro2");
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchReferee)a;
                switch (pc)
                {
                    case 0:
                        if (self.bLeagueMode) { self.GotoState("GameIntro3"); return Stop; }
                        goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub2.QuidditchReferee.GameIntro2: the intro's trigger starts Harry on his intro path.</summary>
        public partial class GameIntro2
        {
            public override void BeginState(Actor a) { }

            public override void OnCutSceneEvent(GameReferee r, Name CutSceneTag)
            {
                var self = (QuidditchReferee)r;
                self.Harry?.FlyOnPath("IPGHarry_Intro");
                self.GotoState("GameIntro3");
            }
        }

        /// <summary>state Hub2.QuidditchReferee.GameIntro3: the last intro part; its end starts the game.</summary>
        public partial class GameIntro3
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchReferee)a;
                if (self.bLeagueMode)
                {
                    foreach (var p in self.AllActors<QuidPlayer>()) p.Trigger(self, null);
                    self.Harry?.FlyOnPath("IPGHarry_Intro");
                }
            }

            /// <summary>
            /// Hub2.QuidditchReferee.GameIntro3.OnCutSceneEvent: Harry slow (air speed 10) looking for the snitch, the
            /// seeker too; cheering starts; hoop or proximity mechanic set up; GamePlay.
            /// </summary>
            public override void OnCutSceneEvent(GameReferee r, Name CutSceneTag)
            {
                var self = (QuidditchReferee)r;
                var h = self.Harry;
                if (h != null)
                {
                    h.AirSpeed = 10f;
                    h.Deceleration = Int(h.AirSpeedNormal - h.AirSpeed);
                    h.SetLookForTarget(self.Snitch);
                }
                self.Seeker?.SetLookForTarget(self.Snitch);
                self.fTimeToCheer = self.Level.TimeSeconds;
                switch (self.PlayMechanic)
                {
                    case QuidPlayMechanic.PM_Hoops: self.Snitch?.HoopTrail?.SetHoopsToHit(self.HoopsToHit); break;
                    default: self.fProgressPercent = 0.0f; break;
                }
                self.GotoState("GamePlay");
            }

            public override void EndState(Actor a) => ((QuidditchReferee)a).Harry?.StopFlyingOnPath();
        }

        /// <summary>state Hub2.QuidditchReferee.GamePlay: chasing the snitch / key.</summary>
        public partial class GamePlay
        {
            /// <summary>Hub2.QuidditchReferee.GamePlay.BeginState: bludgers seek Harry; the HUD progress bar.</summary>
            public override void BeginState(Actor a)
            {
                var self = (QuidditchReferee)a;
                foreach (var b in self.AllActors<Bludger>()) b.SeekTarget(self.Harry);
                var hud = self.Hud;
                if (hud == null) return;
                if (self.PlayMechanic == QuidPlayMechanic.PM_Hoops && self.Snitch?.HoopTrail != null)
                    hud.SetHoopCounts(self.Snitch.HoopTrail.HoopsToHit - self.Snitch.HoopTrail.HoopsToGo, self.Snitch.HoopTrail.HoopsToHit);
                else hud.SetHoopCounts(Int(self.fProgressPercent), 100);
                hud.SetHoopBarType(BroomHud.EHoopBarType.BT_Quidditch);
                hud.EnableHoopBarDraw(true);
            }

            /// <summary>
            /// Hub2.QuidditchReferee.GamePlay.Tick (proximity mechanics): the tracking sphere behind the snitch shrinks with
            /// progress; inside the gain radius progress rises (to fSnitchMaxGainRate %/s), outside the neutral radius it
            /// falls (to fSnitchMaxLossRate), hidden snitch loses; HUD percent with a sound per fifteenth; the hoop trail's
            /// stage, off within 480; 100 % → GameCatch. The commentator follows Harry, the snitch and the opposing seeker;
            /// crowd cheers with match comments when Harry is not near the snitch.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidditchReferee)a;
                var h = self.Harry;
                var s = self.Snitch;
                var C = self.Commentator;
                if (h == null || s == null) return;   // Accessed None every tick in the original
                float fProximity;
                if (self.PlayMechanic == QuidPlayMechanic.PM_Proximity || self.PlayMechanic == QuidPlayMechanic.PM_ProximityWithHoops)
                {
                    fProximity = self.ProximityToSnitch(out float fMaxGainRadius, out float fNeutralRadius, out float fMaxLossRadius);
                    float rate = ProgressRate(s.bHidden, fProximity, fMaxGainRadius, fNeutralRadius, fMaxLossRadius, self.fSnitchMaxGainRate, self.fSnitchMaxLossRate);
                    self.fProgressPercent += rate * DeltaTime;
                    if (self.fProgressPercent < 0.0f) self.fProgressPercent = 0.0f;
                    else if (self.fProgressPercent > 100.0f) self.fProgressPercent = 100.0f;
                    var hud = self.Hud;
                    int last = hud != null ? hud.CurrentNumberHoops : 0;
                    int percent = Int(self.fProgressPercent);
                    hud?.SetHoopCounts(percent, 100);
                    int tier = Int(percent / (100.0f / NUM_PROGRESS_SOUNDS));
                    if (tier > last / (100.0f / NUM_PROGRESS_SOUNDS) && tier >= 1) s.PlaySound(self.ProgressSounds[Math.Min(tier - 1, NUM_PROGRESS_SOUNDS - 1)], Hp1Slot.Interact);
                    if (self.PlayMechanic == QuidPlayMechanic.PM_ProximityWithHoops && s.HoopTrail != null)
                    {
                        int NewStage = Int((5.0f * self.fProgressPercent / 105.0f) + 1);
                        if (s.HoopTrail.CurrentStage != NewStage) s.HoopTrail.CurrentStage = NewStage;
                        if (fProximity < 480f)
                        {
                            if (s.HoopTrail.IsInState("TrailOn")) s.HoopTrail.GotoState("TrailOff");
                        }
                        else if (s.HoopTrail.IsInState("TrailOff")) s.HoopTrail.GotoState("TrailOn");
                    }
                    if (self.fProgressPercent >= 100.0f)
                    {
                        self.GotoState("GameCatch");
                        return;
                    }
                    if (!self.bHarryJoinedPursuit)
                    {
                        if (!s.bHidden && fProximity < self.fSnitchNeutralRadiusAt0
                            && (C == null || C.SayComment(QuidCommentator.QuidComment.QC_HereComesSeeker, QuidCommentator.TeamAffiliation.TA_Gryffindor)))
                            self.bHarryJoinedPursuit = true;
                    }
                    else if (s.bHidden || fProximity > self.fSnitchMaxLossRadiusAt0)
                    {
                        if (self.bHarryReaching)
                        {
                            if (C == null || C.SayComment(QuidCommentator.QuidComment.QC_MissedSnitch, default, true))
                            {
                                self.bHarryReaching = false;
                                self.bHarryJoinedPursuit = false;
                            }
                        }
                        else if (C == null || C.SayComment(QuidCommentator.QuidComment.QC_DontGiveUp))
                            self.bHarryJoinedPursuit = false;
                    }
                    else if (fProximity < self.fSnitchNeutralRadiusAt0)
                    {
                        fProximity = VSize(h.Location - s.Location);
                        bool inFront = Dot(s.Location - h.Location, ToVector(h.Rotation)) > 0.0f;
                        if (!self.bHarryReaching)
                        {
                            if (fProximity < 75.0f || self.fProgressPercent > 95.0f)
                            {
                                C?.SayComment(QuidCommentator.QuidComment.QC_ReachingForSnitch, default, true);
                                self.bHarryReaching = true;
                            }
                        }
                        else if (!inFront && fProximity > 90.0f && self.fProgressPercent < 92.0f)
                        {
                            h.PlayAnim("Miss");
                            if (C == null || C.SayComment(QuidCommentator.QuidComment.QC_MissedSnitch, default, true)) self.bHarryReaching = false;
                        }
                        if (C != null && self.fProgressPercent < 95.0f)
                        {
                            switch (self.Rand(2))
                            {
                                case 0: C.SayComment(QuidCommentator.QuidComment.QC_ClosingOnSnitch); break;
                                case 1: C.SayComment(QuidCommentator.QuidComment.QC_ClosingOnSnitch2); break;
                            }
                        }
                    }
                }
                if (self.CheerIfTime(out var eTeam))
                {
                    fProximity = VSize(h.Location - s.Location);
                    if (C != null && fProximity > self.fSnitchNeutralRadiusAt0)
                    {
                        var team = eTeam == TeamAffiliation.TA_Gryffindor ? QuidCommentator.TeamAffiliation.TA_Gryffindor : QuidCommentator.TeamAffiliation.TA_Opponent;
                        switch (self.Rand(4))
                        {
                            case 0: C.SayComment(QuidCommentator.QuidComment.QC_HasQuaffle, team); break;
                            case 1:
                                if (C.CommentHasBeenSaidBefore(QuidCommentator.QuidComment.QC_HasQuaffle)) C.SayComment(QuidCommentator.QuidComment.QC_Scores, team);
                                break;
                            case 2: C.SayComment(QuidCommentator.QuidComment.QC_KeeperDives); break;
                            case 3: C.SayComment(QuidCommentator.QuidComment.QC_Block); break;
                        }
                    }
                }
                if (s.bHidden) self.bSnitchVisible = false;
                else if (!self.bSnitchVisible && (C == null || C.SayComment(QuidCommentator.QuidComment.QC_TheresTheSnitch))) self.bSnitchVisible = true;
                if (s.bHidden || self.Seeker == null) self.bSeekerJoinedPursuit = false;
                else
                {
                    fProximity = VSize(self.Seeker.Location - s.Location);
                    if (!self.bSeekerJoinedPursuit)
                    {
                        if (fProximity < 500f && (C == null || C.SayComment(QuidCommentator.QuidComment.QC_HereComesSeeker, QuidCommentator.TeamAffiliation.TA_Opponent)))
                            self.bSeekerJoinedPursuit = true;
                    }
                    else if (fProximity > 1200f) self.bSeekerJoinedPursuit = false;
                }
            }

            /// <summary>Hub2.QuidditchReferee.GamePlay.OnTouchEvent: hoop-trail hoops (hoop mechanic); grazing the snitch (Miss).</summary>
            public override void OnTouchEvent(GameReferee r, Pawn Subject, Actor Object)
            {
                var self = (QuidditchReferee)r;
                if (Subject != self.Harry)
                {
                    base.OnTouchEvent(r, Subject, Object);
                    return;
                }
                if (self.PlayMechanic == QuidPlayMechanic.PM_Hoops)
                {
                    if (Object is BroomHoop hoop) self.Snitch?.HoopTrail?.OnHoopTouch(hoop);
                    else if (Object == self.Snitch)
                    {
                        if (!self.Snitch.bHidden && self.Snitch.HoopTrail != null && self.Snitch.HoopTrail.HoopsToGo > 0) self.Harry.PlayAnim("Miss");
                    }
                    else self.PlayerHarry?.ClientMessage("Touched " + Object?.Tag);
                }
                else if (Object != self.Snitch) self.PlayerHarry?.ClientMessage("Touched " + Object?.Tag);
            }

            /// <summary>Hub2.QuidditchReferee.GamePlay.OnTriggerEvent: hoop-trail progress (hoop mechanic): all hoops → the catch.</summary>
            public override void OnTriggerEvent(GameReferee r, Actor Other, Pawn EventInstigator)
            {
                var self = (QuidditchReferee)r;
                var trail = self.Snitch?.HoopTrail;
                if (self.PlayMechanic == QuidPlayMechanic.PM_Hoops && trail != null && Other == trail)
                {
                    self.Hud?.SetHoopCounts(trail.HoopsToHit - trail.HoopsToGo, trail.HoopsToHit);
                    if (trail.HoopsToGo <= 0)
                    {
                        var h = self.Harry;
                        h.bAuxBoost = false;
                        h.SetLookForTarget(null);
                        h.SecondaryAnim = "Hold";
                        h.PlayAnim("Catch");
                        self.Snitch.StopFlyingOnPath();
                        trail.GotoState("TrailOff");
                        self.Snitch.SetLocation(h.WeaponLoc);
                        self.Snitch.SetOwner(h);
                        self.Snitch.SetPhysics(EPhysics.PHYS_Trailer);
                        self.GotoState("GameWon");
                    }
                    self.Harry.bAuxBoost = trail.bSpeedBoostSuggested;
                }
                else self.Global_OnTriggerEvent(Other, EventInstigator);   // Not the original: Super.Trigger would recurse (see GamePlay)
            }

            public override void OnPlayerDying(GameReferee self) => self.GotoState("GameLosing");

            public override void OnPlayersDeath(GameReferee self) => self.GotoState("GameLost");

            public override void EndState(Actor a) => ((QuidditchReferee)a).Hud?.EnableHoopBarDraw(false);
        }

        /// <summary>state Hub2.QuidditchReferee.GameCatch: Harry trails the snitch; the catch bar and the action key (10 s, tries).</summary>
        public partial class GameCatch
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchReferee)a;
                self.CatchTriesLeft = self.SnitchMaxCatchTries;
                self.SetTimer(10.0f, false);
                self.Harry?.GotoState("Pursue");
                foreach (var b in self.AllActors<Bludger>()) b.SeekTarget(null);
                self.Hud?.PlayHUDGame(true);
                self.Hud?.SetHUDGameType(baseHud._HUDGameType.HUDG_QUIDDITCH);
                var cam = self.Harry?.Cam;
                if (cam != null)
                {
                    cam.GotoState("LockAroundHarry");
                    cam.CameraDistance = 200.0f;
                    cam.TargetRot = new Rotator(5000, 5000, 0);
                }
            }

            /// <summary>Hub2.QuidditchReferee.GameCatch.Tick: closing-on-the-snitch comments; crowd cheers.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidditchReferee)a;
                if (self.Commentator != null)
                {
                    switch (self.Rand(2))
                    {
                        case 0: self.Commentator.SayComment(QuidCommentator.QuidComment.QC_ClosingOnSnitch); break;
                        case 1: self.Commentator.SayComment(QuidCommentator.QuidComment.QC_ClosingOnSnitch2); break;
                    }
                }
                self.CheerIfTime(out _);
            }

            /// <summary>
            /// Hub2.QuidditchReferee.GameCatch.OnActionKeyPressed: Super; a grab in the catch window catches the snitch
            /// (Harry's catch to the win path) → GameWon; else a try less; none left → back to the chase.
            /// </summary>
            public override void OnActionKeyPressed(GameReferee r)
            {
                base.OnActionKeyPressed(r);
                var self = (QuidditchReferee)r;
                var hud = self.Hud;
                if (hud != null && hud.HUDGameGrab())
                {
                    if (self.PlayMechanic == QuidPlayMechanic.PM_ProximityWithHoops) self.Snitch?.HoopTrail?.GotoState("TrailOff");
                    self.Snitch?.StopFlyingOnPath();
                    self.Harry?.CatchTarget(self.Snitch, "IPHarry_Win");
                    if (self.Snitch?.Halo != null) self.Snitch.Halo.bHidden = true;
                    hud.DestroyPopup();
                    self.Seeker?.SetLookForTarget(null);
                    self.GotoState("GameWon");
                }
                else
                {
                    --self.CatchTriesLeft;
                    if (self.CatchTriesLeft <= 0) BackToChase(self);
                }
            }

            static void BackToChase(QuidditchReferee self)
            {
                self.Hud?.PlayHUDGame(false);
                self.Hud?.DestroyPopup();
                self.Harry?.Cam?.GotoState("QuidditchState");
                self.Harry?.GotoState("PlayerWalking");
                self.GotoState("GamePlay");
            }

            /// <summary>Hub2.QuidditchReferee.GameCatch.Timer: never actioned — back to the chase.</summary>
            public override void Timer(Actor a) => BackToChase((QuidditchReferee)a);

            public override void EndState(Actor a)
            {
                var self = (QuidditchReferee)a;
                self.SetTimer(0.0f, false);
                self.Harry?.StopFlyingOnPath();
                self.fProgressPercent = 75.0f;
            }
        }

        /// <summary>state Hub2.QuidditchReferee.GameWon (Quidditch match end; FlyingKeyReferee replaces the code).</summary>
        public partial class GameWon
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub2.QuidditchReferee.GameWon code: score (won), big cheer, fanfare ('FanfareMusicEnd'); commentary
            /// (positive, caught the snitch, then the result line: league cup/match, or the story line by opponent;
            /// signing off) or 12 s; league: the page's FinishGame; story: the league unlocked, wait for Harry's victory
            /// path, trigger 'End' (the cut scene changes level).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchReferee)a;
                var C = self.Commentator;
                const QuidCommentator.TeamAffiliation G = QuidCommentator.TeamAffiliation.TA_Gryffindor;
                switch (pc)
                {
                    case 0:
                        self.ComputeScore(true);
                        self.PlayBigCheer();
                        self.TriggerEvent("FanfareMusicEnd", self, null);
                        if (C == null) { self.Sleep(12.0f); return 200; }
                        self.Sleep(SafeTime(self, true)); return 100;
                    case 100: C.SayComment(QuidCommentator.QuidComment.QC_Positive, default, true); self.Sleep(SafeTime(self, true)); return 101;
                    case 101: C.SayComment(QuidCommentator.QuidComment.QC_CaughtSnitch, default, true); self.Sleep(SafeTime(self, true)); return 102;
                    case 102:
                        if (self.bLeagueMode)
                        {
                            if (self.bWonLeague)
                            {
                                C.SayComment(QuidCommentator.QuidComment.QC_WinsCup, G, true);
                                self.Sleep(SafeTime(self, true)); return 103;
                            }
                            C.SayComment(QuidCommentator.QuidComment.QC_WinsMatch, G, true);
                        }
                        else if (self.Opponent == QuidCommentator.HouseAffiliation.HA_Slytherin) C.SayComment(QuidCommentator.QuidComment.QC_WinsSlyth, G, true);
                        else C.SayComment(QuidCommentator.QuidComment.QC_WinsAgain, G, true);
                        goto case 104;
                    case 103: C.SayComment(QuidCommentator.QuidComment.QC_Positive, default, true); goto case 104;
                    case 104: self.Sleep(SafeTime(self, false)); return 105;
                    case 105: C.SayComment(QuidCommentator.QuidComment.QC_SigningOff); self.Sleep(SafeTime(self, true)); return 200;
                    case 200:
                        if (self.bLeagueMode)
                        {
                            self.FinishLeagueMatch();
                            return Stop;
                        }
                        self.UnlockQuidditch("League");
                        goto case 201;
                    case 201:
                        if (self.Harry != null && !self.Harry.IsInState("FlyingOnPath")) { self.Sleep(0.2f); return 201; }
                        self.TriggerEvent("End", self, null);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub2.QuidditchReferee.GameLosing: Harry is dying; bludgers stop; the "dying" comment.</summary>
        public partial class GameLosing
        {
            public override void BeginState(Actor a)
            {
                foreach (var b in a.AllActors<Bludger>()) b.SeekTarget(null);
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchReferee)a;
                switch (pc)
                {
                    case 0:
                        if (self.Commentator != null) { self.Sleep(SafeTime(self, true)); return 100; }
                        goto case 1;
                    case 100: self.Commentator.SayComment(QuidCommentator.QuidComment.QC_Dying, default, true); goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state Hub2.QuidditchReferee.GameLost code: score (lost), commentary, then the league page or the match again
        /// (RestartGame: Level travel "?Restart" = the current map, see Hp1LevelFlow.ChangeLevel).
        /// </summary>
        public partial class GameLost
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchReferee)a;
                var C = self.Commentator;
                switch (pc)
                {
                    case 0:
                        self.ComputeScore(false);
                        if (C == null) { self.Sleep(0.2f); return 200; }
                        self.Sleep(SafeTime(self, true)); return 100;
                    case 100:
                        C.SayComment(QuidCommentator.QuidComment.QC_Dead, default, true);
                        if (self.bLeagueMode) { self.Sleep(SafeTime(self, true)); return 101; }
                        goto case 110;
                    case 101:
                        C.SayComment(QuidCommentator.QuidComment.QC_WinsMatch, QuidCommentator.TeamAffiliation.TA_Opponent, true);
                        if (self.bWonLeague) { self.Sleep(SafeTime(self, true)); return 102; }
                        goto case 103;
                    case 102: C.SayComment(QuidCommentator.QuidComment.QC_WinsCup, QuidCommentator.TeamAffiliation.TA_Gryffindor, true); goto case 103;
                    case 103: self.Sleep(SafeTime(self, false)); return 104;
                    case 104: C.SayComment(QuidCommentator.QuidComment.QC_SigningOff); goto case 110;
                    case 110: self.Sleep(SafeTime(self, true)); return 200;
                    case 200:
                        if (self.bLeagueMode) self.FinishLeagueMatch();
                        else RestartGame(self);
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
