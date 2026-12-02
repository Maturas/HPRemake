using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.12 (hp2quid): hgame.Director (the level director Harry reports touches, bumps, hits, damage and the action key
// to), hgame.QuidditchDirector (a match: intro, play — the Snitch-proximity progress, the hoops, the scripted score
// race, cheers and commentary, the catch, win/lose/death, the final's trench run — and the results into harry's
// quidGameResults) and hgame.QuidditchLessonDirector (Quidditch_Intro: Oliver's Snitch lesson and mock game).
// work/hp2/src/hgame/Director.uc, QuidditchDirector.uc, QuidditchLessonDirector.uc. ClientMessage/Log lines left out.
//
// UnrealScript semantics kept: "Super.F()" inside a state calls the parent class's F (a state of the same class is not
// searched; "Global.F()" is the own class's global F); "Super(QuidditchDirector).F()" in the lesson director's states
// that extend GamePlay calls GamePlay's F. The sim does not model "state X extends GamePlay" across classes, so the
// lesson states forward every GamePlay function they do not override (GP_* helpers).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.Director.</summary>
    public partial class Director
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; break; }
        }

        public virtual void Global_OnTouchEvent(Pawn Subject, Actor Object) { }
        public virtual void OnUnTouchEvent(Pawn Subject, Actor Object) { }
        public virtual void Global_OnBumpEvent(Pawn Subject, Actor Object) { }
        public virtual void Global_OnHitEvent(Pawn Subject) { }
        public virtual void Global_OnTakeDamage(Pawn Subject, int Damage, Pawn InstigatedBy, Name DamageType) { }
        public virtual void Global_OnCutSceneEvent(Name CutSceneTag) { }
        public virtual void Global_OnTriggerEvent(Actor Other, Pawn EventInstigator) { }

        [NonSnapshot] int _triggerDepth;

        /// <summary>hgame.Director.Trigger: a cut scene's tag to OnCutSceneEvent, else OnTriggerEvent. Not the original
        /// (guard): QuidditchDirector.GamePlay.OnTriggerEvent hands unknown triggers back to this function, which would
        /// recurse until UnrealScript's recursion limit; the sim stops after one round (never reached by the maps).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (_triggerDepth > 0) return;
            _triggerDepth++;
            try
            {
                if (Other is CutScene cs) OnCutSceneEvent(cs.Tag);
                else OnTriggerEvent(Other, EventInstigator);
            }
            finally { _triggerDepth--; }
        }

        public virtual bool OnCutCapture() => true;
        public virtual bool OnCutRelease() => true;

        /// <summary>hgame.Director.CutCommand: Capture/Release answer true; else Actor's.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture")) return OnCutCapture();
            if (EqI(c, "Release")) return OnCutRelease();
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>hgame.Director.CutQuestion: "Unanswered" (harry then answers it himself).</summary>
        public override bool CutQuestion(string question)
        {
            CutErrorString = "Unanswered";
            return false;
        }

        /// <summary>hgame.Director.OnPlayerPossessed: the console (front end, not modelled).</summary>
        public virtual void OnPlayerPossessed() { }
        public virtual void OnPlayerTravelPostAccept() { }
        public virtual void Global_OnPlayerDying() { }
        public virtual void Global_OnPlayersDeath() { }
        public virtual void Global_OnActionKeyPressed() { }
    }

    /// <summary>Hand port of hgame.QuidditchDirector.</summary>
    public partial class QuidditchDirector
    {
        static readonly string[] _begin = { "Begin" };
        static readonly string[] _beginLoop = { "Begin", "Loop" };
        const int Stop = StateNode.Stop;
        const int TA_Gryffindor = 0, TA_Opponent = 1, TA_Neutral = 2;

        static QuidditchCommentator.QuidComment QC(int n) => (QuidditchCommentator.QuidComment)n;
        static QuidditchCommentator.TeamAffiliation TA(int n) => (QuidditchCommentator.TeamAffiliation)n;

        float CommentatorTimeLeft(bool bNoGap = false) => Commentator != null ? Commentator.TimeLeftUntilSafeToSayAComment(bNoGap) : 0f;   // Accessed None reads 0

        /// <summary>hgame.QuidditchDirector.PreBeginPlay: the commentator (found or spawned) when needed, the players'
        /// dialogue manager, the crowds' dialogue manager.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (bNeedsCommentator)
            {
                foreach (var c in AllActors<QuidditchCommentator>()) { Commentator = c; break; }
                if (Commentator == null) Commentator = this.SpawnUnowned(typeof(QuidditchCommentator)) as QuidditchCommentator;
            }
            PlayerDialogMgr = this.SpawnUnowned(typeof(QuidditchPlayerDialogMgr)) as QuidditchPlayerDialogMgr;
            if (bHasCrowds) CrowdDialogMgr = this.SpawnUnowned(typeof(QuidditchCrowdDialogMgr)) as QuidditchCrowdDialogMgr;
            bHousesSet = false;
        }

        /// <summary>hgame.QuidditchDirector.PostBeginPlay: Harry, the Snitch, the opposing Seeker (None if none), the camera
        /// target at the Snitch, the progress bar (hidden), the Seeker's health bar, the score board; the game intro.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var h in AllActors<BroomHarry>()) { harry = h; break; }
            foreach (var s in AllActors<Snitch>()) { Snitch = s; break; }
            Seeker = null;
            foreach (var s in AllActors<Seeker>()) if ((int)s.Team == TA_Opponent) { Seeker = s; break; }
            CameraTarget = this.SpawnUnowned(typeof(QuidditchCameraTarget), new Name("CameraTarget"), LocationOf(Snitch), Snitch != null ? Snitch.Rotation : Rotator.Zero) as QuidditchCameraTarget;
            ProgressBar = this.SpawnUnowned(typeof(QuidditchBar)) as QuidditchBar;
            ProgressBar.Show(false);
            SeekerHealthBar = this.SpawnUnowned(typeof(EnemyHealthManager)) as EnemyHealthManager;
            ScoreBoard = this.SpawnUnowned(typeof(QuidScoreManager)) as QuidScoreManager;
            ScorePhase = 0;
            bSnitchVisible = false;
            bSeekerJoinedPursuit = false;
            bHarryJoinedPursuit = false;
            bHarryReaching = false;
            bCanReachForSnitch = false;
            bGryffWon = false;
            bHarryDied = false;
            bTimeToGoIntoTrench = false;
            bInTrench = false;
            fTimeBeforeGoingIntoTrench = 30.0f;
            InitialState = "GameIntro";
        }

        /// <summary>
        /// hgame.QuidditchDirector.OnPlayerTravelPostAccept: the match (the final with bForceFinalMatch), curQuidMatchNum
        /// FRand draws, the opponent from quidGameResults, first time played, the houses, the status items; Harry's health
        /// remembered and topped up (unless invincible).
        /// </summary>
        public override void OnPlayerTravelPostAccept()
        {
            base.OnPlayerTravelPostAccept();
            if (harry == null) return;   // Accessed None (not a broom level)
            if (bForceFinalMatch) harry.curQuidMatchNum = 5;
            for (int I = harry.curQuidMatchNum; I > 0; --I) FRand();
            bFinalMatch = harry.curQuidMatchNum >= 5;
            string MatchOpponent = harry.quidGameResults[harry.curQuidMatchNum].Opponent ?? "";
            if (EqI(MatchOpponent, "Gryffindor")) Opponent = QuidditchCommentator.HouseAffiliation.HA_Gryffindor;
            else if (EqI(MatchOpponent, "Ravenclaw")) Opponent = QuidditchCommentator.HouseAffiliation.HA_Ravenclaw;
            else if (EqI(MatchOpponent, "Hufflepuff")) Opponent = QuidditchCommentator.HouseAffiliation.HA_Hufflepuff;
            else if (EqI(MatchOpponent, "Slytherin")) Opponent = QuidditchCommentator.HouseAffiliation.HA_Slytherin;
            var r = harry.quidGameResults[harry.curQuidMatchNum];
            bFirstTimeThisMatch = r.myScore == 0 && r.OpponentScore == 0;
            SetHouses();
            var ms = harry.managerStatus;
            HarryHealth = ms?.GetStatusItem(typeof(StatusGroupHealth), typeof(StatusItemHealth)) as StatusItemHealth;
            HousePointsMgr = ms?.GetStatusGroup(typeof(StatusGroupHousePoints)) as StatusGroupHousePoints;
            HousePoints = ms?.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)) as StatusItemGryffindorPts;
            Nimbus2001Status = ms?.GetStatusItem(typeof(StatusGroupQGear), typeof(StatusItemNimbus)) as StatusItemNimbus;
            OriginalHealth = harry.GetHealthCount();
            if (!harry.bInvincible) HarryHealth?.SetCountToMaxPotential();
        }

        /// <summary>hgame.QuidditchDirector.CutQuestion: the opponent, first/final match, first time, won/lost.</summary>
        public override bool CutQuestion(string question)
        {
            int cur = harry != null ? harry.curQuidMatchNum : 0;
            if (EqI(question, "OpponentIsGryffindor")) return Opponent == QuidditchCommentator.HouseAffiliation.HA_Gryffindor;
            if (EqI(question, "OpponentIsRavenclaw")) return Opponent == QuidditchCommentator.HouseAffiliation.HA_Ravenclaw;
            if (EqI(question, "OpponentIsHufflepuff")) return Opponent == QuidditchCommentator.HouseAffiliation.HA_Hufflepuff;
            if (EqI(question, "OpponentIsSlytherin")) return Opponent == QuidditchCommentator.HouseAffiliation.HA_Slytherin;
            if (EqI(question, "FirstMatch")) return cur == 0;
            if (EqI(question, "FinalMatch")) return bFinalMatch;
            if (EqI(question, "NotFirstNorFinalMatch")) return cur != 0 && !bFinalMatch;
            if (EqI(question, "FirstTimePlayedMatch")) return bFirstTimeThisMatch;
            if (EqI(question, "NotFirstTimePlayedMatch")) return !bFirstTimeThisMatch;
            if (EqI(question, "FirstTimePlayedOpponent")) return cur <= 2;
            if (EqI(question, "SecondTimePlayedOpponent")) return cur >= 3;
            if (EqI(question, "GryffindorWon")) return bGryffWon;
            if (EqI(question, "GryffindorLost")) return !bGryffWon;
            return base.CutQuestion(question);
        }

        /// <summary>hgame.QuidditchDirector.CutCommand: SetEventCue End=cue (the cue sent when the end scene may go on),
        /// MakeSeekerLetGoOfSnitch; else Director's.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "SetEventCue"))
            {
                string sAssociation = ParseDelimitedString(Command, " ", 2, false);
                if (sAssociation == "")
                {
                    CutErrorString = "Missing event=cue association";
                    CutCue(cue);
                    return false;
                }
                string sEventName = ParseDelimitedString(sAssociation, "=", 1, false);
                string sEventCue = ParseDelimitedString(sAssociation, "=", 2, false);
                if (EqI(sEventName, "End"))
                {
                    EndCue = sEventCue;
                    CutCue(cue);
                    return true;
                }
                CutErrorString = "Unknown event in association '" + sAssociation + "'";
                CutCue(cue);
                return false;
            }
            if (EqI(c, "MakeSeekerLetGoOfSnitch"))
            {
                MakeSeekerLetGoOfSnitch();
                CutCue(cue);
                return true;
            }
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>Director's CutCommand (a QuidditchDirector state's "Super.CutCommand").</summary>
        internal bool DirectorCutCommand(string Command, string cue, bool bFastFlag) => base.Global_CutCommand(Command, cue, bFastFlag);

        /// <summary>hgame.QuidditchDirector.SetHouses: the opponent for the commentator, the dialogue managers and the score
        /// board; the players' houses; the crowds chained by team; a taunt manager against Slytherin.</summary>
        public virtual void SetHouses()
        {
            if (bHousesSet) return;
            int opp = (int)Opponent;
            if (Commentator != null && opp >= 1 && opp <= 3) Commentator.SetOpponent((QuidditchCommentator.HouseAffiliation)opp);
            if (opp <= 3) PlayerDialogMgr?.SetOpponent((QuidditchCommentator.HouseAffiliation)opp);
            if (CrowdDialogMgr != null && opp <= 3) CrowdDialogMgr.SetOpponent((QuidditchCommentator.HouseAffiliation)opp);
            if (opp <= 3) ScoreBoard?.SetOpponent((QuidScoreManager.OpponentHouse)opp);
            SetPlayerHouses();
            if (bHasCrowds)
                foreach (var Crowd in AllActors<QuidditchCrowd>())
                {
                    int eTeam;
                    if (Crowd.Affiliation == QuidditchCommentator.HouseAffiliation.HA_Gryffindor) eTeam = TA_Gryffindor;
                    else if (Crowd.Affiliation == Opponent) eTeam = TA_Opponent;
                    else eTeam = TA_Neutral;
                    Crowd.NextCrowd = Crowds[eTeam];
                    Crowds[eTeam] = Crowd;
                }
            if (Opponent == QuidditchCommentator.HouseAffiliation.HA_Slytherin)
            {
                TauntMgr = this.SpawnUnowned(typeof(QuidditchTauntMgr)) as QuidditchTauntMgr;
                TauntMgr?.SetOpponent(QuidditchCommentator.HouseAffiliation.HA_Slytherin);
            }
            bHousesSet = true;
        }

        public virtual void SetPlayerHouses()
        {
            if ((int)Opponent > 3) return;
            foreach (var OtherPlayer in AllActors<QuidditchPlayer>()) OtherPlayer.SetHouse(Opponent);
        }

        /// <summary>hgame.QuidditchDirector.SetTuningParameters: the Seeker's pursuit tuning of the match; Harry's progress
        /// decay rates (normal broom / Nimbus 2001) and the kicked penalty.</summary>
        public virtual void SetTuningParameters(int Match)
        {
            if (Seeker != null)
            {
                var t = Tuning_Seeker[Match];
                Seeker.SetPursuitParameters(t.PursuitTime, t.RecoveryTime, t.Penalties.Kicked, t.Penalties.Bumped, t.PositionChangeInterval.Min, t.PositionChangeInterval.Max, t.KickInterval.Min, t.KickInterval.Max, t.KickDamage);
            }
            SnitchTrackDistDecay = Tuning_HarryProgress.PursuitTime <= 0.01f ? 5.0f : 100.0f / Tuning_HarryProgress.PursuitTime;
            SnitchTrackDistDecay_Nimbus2001 = Tuning_HarryProgress.PursuitTime_Nimbus2001 <= 0.01f ? 10.0f : 100.0f / Tuning_HarryProgress.PursuitTime_Nimbus2001;
            // hgame.QuidditchDirector.default.Tuning_HarryProgress.Penalties.Kicked = [10, 13, 15, 18, 20, 25] (an array in a
            // struct: the scaffold and the level loader leave it empty, so the class default is used here).
            var kicked = Tuning_HarryProgress.Penalties.Kicked ?? (Tuning_HarryProgress.Penalties.Kicked = new[] { 10f, 13f, 15f, 18f, 20f, 25f });
            fHarryProgressKickedPenalty = Match >= 0 && Match < kicked.Length ? kicked[Match] : 0f;
        }

        /// <summary>hgame.QuidditchDirector.StartGame: the tuning, the short whistle, the teams launched, the Seeker after
        /// the Snitch (catch path IP_HarryWin_Loop) kicking Harry, scores, health bar, score board, dialogue, taunts, the
        /// final's trench timer; play.</summary>
        public virtual void StartGame()
        {
            SetTuningParameters(harry.curQuidMatchNum);
            Commentator?.PlaySound("HPSounds.Quidditch_sfx.Q_whistle_short", SoundSlot.Interact, 1.0f, false, 20000f);
            foreach (var OtherPlayer in AllActors<QuidditchPlayer>())
                if ((int)OtherPlayer.Team != TA_Neutral && !OtherPlayer.bHidden) OtherPlayer.Trigger(this, null);
            Seeker?.SetLookForTarget(Snitch, "IP_HarryWin_Loop");
            Seeker?.SetKickTargetClass("BroomHarry");
            ScorePhase = 1;
            GryffScore = 0;
            OpponentScore = 0;
            SeekerHealthBar.Start(Seeker);
            ScoreBoard.StartQuidScore();
            fTimeToCheer = Level.TimeSeconds;
            PlayerDialogMgr.StartDialog();
            CrowdDialogMgr?.StartDialog();
            TauntMgr?.StartTaunts();
            if (bFinalMatch) SetTimer(fTimeBeforeGoingIntoTrench, false);
            GotoState("GamePlay");
        }

        /// <summary>hgame.QuidditchDirector.SetSeekersToFollowSnitch: Harry and the Seeker placed behind the Snitch, facing it.</summary>
        public virtual void SetSeekersToFollowSnitch()
        {
            GetAxes(Snitch.Rotation, out var TargetX, out var TargetY, out var TargetZ);
            var HarryTargetTrackPoint = Snitch.Location + TargetY * (7.0f + harry.CollisionRadius) + TargetZ * -16;
            var SeekerTargetTrackPoint = Snitch.Location + TargetY * 5.0f + TargetZ * -16;
            harry.SetLocation(HarryTargetTrackPoint - TargetX * (SnitchTrackDistMax + 60));
            harry.DesiredRotation = ToRotator(HarryTargetTrackPoint - harry.Location);
            harry.SetRotation(harry.DesiredRotation);
            Seeker.SetLocation(HarryTargetTrackPoint - TargetX * (SnitchTrackDistMax - 60));
            Seeker.DesiredRotation = ToRotator(SeekerTargetTrackPoint - Seeker.Location);
            Seeker.SetRotation(Seeker.DesiredRotation);
        }

        public virtual void SetCameraTargetToFollowSnitch()
        {
            CameraTarget.SetLocation(harry.Location);
            CameraTarget.SetRotation(harry.Rotation);
            CameraTarget.SetLookForTarget(Snitch);
        }

        /// <summary>hgame.QuidditchDirector.SetCameraToFollowSnitch: the Quidditch camera on the camera target.</summary>
        public virtual void SetCameraToFollowSnitch()
        {
            var cam = harry.Cam;
            if (cam == null) return;
            cam.SetCameraMode(BaseCam.ECamMode.CM_Quidditch);
            cam.SetTargetActor(CameraTarget.ObjectName);
            cam.SetZOffset(25.0f);
            if (cam.CamTarget != null) cam.CamTarget.bRelative = true;
            cam.SetDistance(CameraTrailDist);
            cam.SetRotTightness(10.0f);
            cam.SetMoveTightness(10.0f);
            cam.SetMoveSpeed(1200.0f);
        }

        public virtual void MakeSeekerLetGoOfSnitch()
        {
            Snitch.DisposeCatchProxy();
            Seeker?.DoCapture();
            harry.DoCapture();
        }

        public virtual bool SeekerIsOutOfWay() => VSize(harry.Location - LocationOf(Seeker)) > harry.TrackingOffsetRange_Horz * 2.8f;

        /// <summary>hgame.QuidditchDirector.ComputeScore: the Snitch's 150 to the winner (not shown when Harry died).</summary>
        public virtual void ComputeScore()
        {
            if (bGryffWon)
            {
                GryffScore += 150;
                ScoreBoard.SetGryffindorScore(GryffScore);
            }
            else
            {
                OpponentScore += 150;
                if (!bHarryDied) ScoreBoard.SetOpponentScore(OpponentScore);
            }
            bWonCup = bFinalMatch && bGryffWon;
        }

        public virtual void TriggerEventDelayed(float fDelayTime, Name EventName, Name NextState = default, string cue = "")
        {
            fDelayedEventDelayTime = fDelayTime;
            DelayedEventName = EventName;
            DelayedEventNextState = NextState;
            DelayedEventCue = cue ?? "";
            GotoState("PendingEvent");
        }

        /// <summary>The match result into harry.quidGameResults (house points: the win margin; the old points taken back).</summary>
        void StoreResult(bool won)
        {
            int m = harry.curQuidMatchNum;
            HousePoints?.IncrementCount(-harry.quidGameResults[m].HousePoints);
            harry.quidGameResults[m].myScore = GryffScore;
            harry.quidGameResults[m].OpponentScore = OpponentScore;
            harry.quidGameResults[m].HousePoints = Math.Max(GryffScore - OpponentScore, 0);
            harry.quidGameResults[m].bWon = won;
        }

        void CheerTeam(int team, int cheer)
        {
            if (Crowds[team] != null) Crowds[team].Cheer((QuidditchCrowd.CheerType)cheer);
        }

        public partial class GameIntro
        {
            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc) { a.Sleep(0.1f); return 1; }
            public override void BeginState(Actor a) { }

            /// <summary>LaunchPlayers (the teams onto their paths), StartGame; else Director's ("Super").</summary>
            public override bool CutCommand(Actor a, string Command, string cue, bool bFastFlag)
            {
                var self = (QuidditchDirector)a;
                string c = self.ParseDelimitedString(Command, " ", 1, false);
                if (EqI(c, "LaunchPlayers"))
                {
                    foreach (var OtherPlayer in self.AllActors<QuidditchPlayer>())
                        if ((int)OtherPlayer.Team != TA_Neutral && !OtherPlayer.bHidden) OtherPlayer.Trigger(self, null);
                    self.CutCue(cue);
                    return true;
                }
                if (EqI(c, "StartGame"))
                {
                    self.StartGame();
                    self.CutCue(cue);
                    return true;
                }
                return self.DirectorCutCommand(Command, cue, bFastFlag);
            }
        }

        // ---- state GamePlay (its bodies are shared with the lesson director's states that extend it) ----

        /// <summary>GamePlay.BeginState: Harry off his path, slow, after the Snitch; the Bludgers after Harry; Harry kicks
        /// Quidditch players; the camera on the Snitch; the progress bar shown at 0 (or the hoops' progress).</summary>
        internal static void GP_BeginState(QuidditchDirector self)
        {
            self.EndCue = "";
            var h = self.harry;
            h.StopFlyingOnPath();
            h.AirSpeed = 10.0f;
            h.Deceleration = Int(h.AirSpeedNormal - h.AirSpeed);
            h.SetLookForTarget(self.Snitch);
            foreach (var Bludger in self.AllActors<Bludger>()) Bludger.SeekTarget(h);
            h.SetKickTargetClass("QuidditchPlayer");
            self.SetCameraTargetToFollowSnitch();
            self.SetCameraToFollowSnitch();
            switch (self.PlayMechanic)
            {
                case QuidPlayMechanic.PM_Hoops:
                    self.Snitch.HoopTrail.SetHoopsToHit(self.HoopsToHit);
                    self.ProgressBar.SetProgress(100 * (self.Snitch.HoopTrail.HoopsToHit - self.Snitch.HoopTrail.HoopsToGo) / self.Snitch.HoopTrail.HoopsToHit);
                    break;
                case QuidPlayMechanic.PM_Proximity:
                case QuidPlayMechanic.PM_ProximityWithHoops:
                    self.fProgressPercent = 0f;
                    self.ProgressBar.SetProgress(Int(self.fProgressPercent));
                    break;
            }
            self.ProgressBar.Show(true);
            self.fSnitchTrackDist = self.SnitchTrackDistMax;
            self.fPenaltyGraceExpiration = self.Level.TimeSeconds;
        }

        /// <summary>
        /// GamePlay.Tick: the Snitch track distance shrinks (faster on the Nimbus 2001; in score phase 1 capped by the
        /// opponent's score), giving the progress percent and the Snitch's apparent size; Harry's proximity to the Snitch
        /// (gain/neutral/loss radii compressed with progress) is computed; reaching is allowed in front, within 300, with
        /// the Seeker out of the way (progress capped at 98 otherwise and before the final's trench); the bar, the red
        /// trail and flashing at the top; the hoop stage and trail near the Snitch; commentary; every 4–9 s a goal of the
        /// scripted score race (the opponent leads, then the gap closes), cheers and boos, and a comment; whether the
        /// Seeker joined the pursuit.
        /// </summary>
        internal static void GP_Tick(QuidditchDirector self, float DeltaTime)
        {
            var h = self.harry;
            var sn = self.Snitch;
            var com = self.Commentator;
            if (self.PlayMechanic == QuidPlayMechanic.PM_Proximity || self.PlayMechanic == QuidPlayMechanic.PM_ProximityWithHoops)
            {
                if (self.Nimbus2001Status != null && self.Nimbus2001Status.GetCount() > 0) self.fSnitchTrackDist -= self.SnitchTrackDistDecay_Nimbus2001 * DeltaTime;
                else self.fSnitchTrackDist -= self.SnitchTrackDistDecay * DeltaTime;
                float range = self.SnitchTrackDistMax - self.SnitchTrackDistMin;
                if (self.ScorePhase == 1)
                {
                    float fLimit = self.OpponentScore >= 90 ? 90.0f / 100.0f : self.OpponentScore / 100.0f;
                    if ((self.SnitchTrackDistMax - self.fSnitchTrackDist) / range > fLimit)
                        self.fSnitchTrackDist = self.SnitchTrackDistMax - fLimit * range;
                }
                if (self.fSnitchTrackDist < self.SnitchTrackDistMin) self.fSnitchTrackDist = self.SnitchTrackDistMin;
                sn.SetApparentScale(1.5f * (self.SnitchTrackDistMax - self.fSnitchTrackDist) / range + 0.5f);
                h.SetTargetTrackDist(self.SnitchTrackDistMax);
                self.Seeker?.SetTargetTrackDist(self.SnitchTrackDistMax);
                self.CameraTarget.SetTargetTrackDist(self.SnitchTrackDistMax);
                float fTrackingOffset = (1.0f - self.fProgressPercent / 100.0f) * self.fSnitchTrackingOffset;
                float fCompression = 1.0f - self.fProgressPercent / 100.0f * ((self.fSnitchNeutralRadiusAt0 - self.fSnitchNeutralRadiusAt100) / self.fSnitchNeutralRadiusAt0);
                float fMaxGainRadius = fCompression * self.fSnitchMaxGainRadiusAt0;
                float fNeutralRadius = fCompression * self.fSnitchNeutralRadiusAt0;
                float fMaxLossRadius = fCompression * self.fSnitchMaxLossRadiusAt0;
                var SnitchDir = ToVector(h.Rotation);
                var ProximityTestPoint = SnitchDir * -fTrackingOffset + sn.Location;
                float fProximity = VSize(h.Location - ProximityTestPoint);
                float fProgressRate;   // computed as in the original (unused)
                if (sn.bHidden) fProgressRate = -self.fSnitchMaxLossRate;
                else if (fProximity >= fMaxLossRadius) fProgressRate = -self.fSnitchMaxLossRate;
                else if (fProximity <= fMaxGainRadius) fProgressRate = self.fSnitchMaxGainRate;
                else if (fProximity > fNeutralRadius) fProgressRate = -self.fSnitchMaxLossRate * (fProximity - fNeutralRadius) / (fMaxLossRadius - fNeutralRadius);
                else fProgressRate = self.fSnitchMaxGainRate * (fProximity - fNeutralRadius) / (fMaxGainRadius - fNeutralRadius);
                int LastPercentDone = Int(self.fProgressPercent);
                self.fProgressPercent = 100.0f * (self.SnitchTrackDistMax - self.fSnitchTrackDist) / range;
                if (self.fProgressPercent < 0f) self.fProgressPercent = 0f;
                else if (self.fProgressPercent > 100.0f) self.fProgressPercent = 100.0f;
                var HarryHeading = ToVector(h.Rotation);
                var SnitchFromHarry = sn.Location - h.Location;
                bool bSnitchInFront = Dot(SnitchFromHarry, HarryHeading) > 0f;
                if (!sn.bHidden && bSnitchInFront && fProximity < 300f && self.SeekerIsOutOfWay())
                {
                    if (!self.bCanReachForSnitch)
                    {
                        self.bCanReachForSnitch = true;
                        h.SetReaching(true);
                        h.SetKickTargetClass(Name.None);
                    }
                }
                else if (self.bCanReachForSnitch)
                {
                    self.bCanReachForSnitch = false;
                    h.SetReaching(false);
                    h.SetKickTargetClass("QuidditchPlayer");
                }
                if (!self.bCanReachForSnitch || (self.bFinalMatch && !self.bInTrench))
                    if (self.fProgressPercent > 98.0f) self.fProgressPercent = 98.0f;
                int PercentDone = Int(self.fProgressPercent);
                if (PercentDone < LastPercentDone && !(PercentDone == 98 && LastPercentDone > 98)) self.ProgressBar.SetProgress(PercentDone, true, 1.0f);
                else self.ProgressBar.SetProgress(PercentDone);
                if (self.bCanReachForSnitch && self.fProgressPercent > 98.0f && !(self.bFinalMatch && !self.bInTrench))
                {
                    sn.SetAltTrail(true);
                    self.ProgressBar.SetFlashing(true);
                }
                else
                {
                    sn.SetAltTrail(false);
                    self.ProgressBar.SetFlashing(false);
                }
                if (self.PlayMechanic == QuidPlayMechanic.PM_ProximityWithHoops && sn.HoopTrail != null)
                {
                    int NewStage = Int(5 * self.fProgressPercent / 105.0f + 1);
                    if (sn.HoopTrail.CurrentStage != NewStage) sn.HoopTrail.CurrentStage = NewStage;
                    if (fProximity < 480f)
                    {
                        if (sn.HoopTrail.IsInState("TrailOn")) sn.HoopTrail.GotoState("TrailOff");
                    }
                    else if (sn.HoopTrail.IsInState("TrailOff")) sn.HoopTrail.GotoState("TrailOn");
                }
                if (sn.bHidden) self.bSnitchVisible = false;
                else if (!self.bSnitchVisible && (com == null || com.SayComment(QC(7)))) self.bSnitchVisible = true;
                if (!self.bHarryJoinedPursuit)
                {
                    if (!sn.bHidden && fProximity < self.fSnitchNeutralRadiusAt0)
                        if (com == null || com.SayComment(QC(8), TA(0))) self.bHarryJoinedPursuit = true;
                }
                else if (!self.bInTrench)
                {
                    if (self.bCanReachForSnitch && !self.bHarryReaching) self.bHarryReaching = true;
                    else
                    {
                        if (!self.bCanReachForSnitch && self.bHarryReaching) self.bHarryReaching = false;
                        if (self.fProgressPercent > 75.0f && com != null && (self.fProgressPercent < 98.0f || self.bSeekerJoinedPursuit))
                        {
                            if (self.bHarryJoinedPursuit && self.bSeekerJoinedPursuit)
                            {
                                switch (self.Rand(3))
                                {
                                    case 0: com.SayComment(QC(9)); break;
                                    case 1: com.SayComment(QC(9), TA(1)); break;
                                    case 2: com.SayComment(QC(14)); break;
                                }
                            }
                            else com.SayComment(QC(9));
                        }
                    }
                }
                else if (com != null && (self.fProgressPercent < 98.0f || self.bSeekerJoinedPursuit)) com.SayComment(QC(38));
            }
            if (self.Level.TimeSeconds > self.fTimeToCheer)
            {
                for (int I = Int(h.Location.X) & 7; I > 0; --I) self.FRand();
                int eTeam = TA_Gryffindor, eOtherTeam = TA_Gryffindor;
                switch (self.ScorePhase)
                {
                    case 1:
                        eTeam = self.GryffScore >= 20 || self.FRand() < 0.95f ? TA_Opponent : TA_Gryffindor;
                        self.fTimeToCheer = self.Level.TimeSeconds + 4.0f + 1.0f * self.FRand();
                        if (self.OpponentScore - self.GryffScore >= 100) self.ScorePhase = 2;
                        break;
                    case 2:
                        eTeam = self.OpponentScore - self.GryffScore <= 100 || self.GryffScore >= 30 || self.FRand() < 0.95f ? TA_Opponent : TA_Gryffindor;
                        self.fTimeToCheer = self.Level.TimeSeconds + 4.0f + 2.0f * self.FRand();
                        if (self.OpponentScore - self.GryffScore >= 140) self.ScorePhase = 3;
                        break;
                    default:
                        eTeam = self.OpponentScore - self.GryffScore < 140 ? TA_Opponent : TA_Gryffindor;
                        self.fTimeToCheer = self.Level.TimeSeconds + 6.0f + 3.0f * self.FRand();
                        break;
                }
                switch (eTeam)
                {
                    case TA_Gryffindor:
                        self.GryffScore += 10;
                        self.ScoreBoard.SetGryffindorScore(self.GryffScore);
                        eOtherTeam = TA_Opponent;
                        break;
                    case TA_Opponent:
                        self.OpponentScore += 10;
                        self.ScoreBoard.SetOpponentScore(self.OpponentScore);
                        eOtherTeam = TA_Gryffindor;
                        break;
                }
                if (self.bHasCrowds)
                {
                    if (self.fProgressPercent > 98f)
                    {
                        self.CheerCrowd = TA(TA_Gryffindor);
                        self.CheerTeam(TA_Gryffindor, 4);
                        self.CheerCrowd = TA(TA_Neutral);
                        self.CheerTeam(TA_Neutral, 4);
                    }
                    else
                    {
                        self.CheerTeam(eTeam, 0);
                        self.CheerCrowd = TA(TA_Neutral);
                        self.CheerTeam(TA_Neutral, 0);
                        self.CheerTeam(eOtherTeam, 2);
                    }
                }
                if (com != null && (self.fProgressPercent < 98.0f || self.bSeekerJoinedPursuit))
                {
                    switch (self.Rand(4))
                    {
                        case 0:
                            com.SayComment(QC(1), TA(eTeam == TA_Gryffindor ? 0 : 1));
                            break;
                        case 1:
                            if (com.CommentHasBeenSaidBefore(QC(1))) com.SayComment(QC(2), TA(eTeam == TA_Gryffindor ? 0 : 1));
                            break;
                        case 2:
                            com.SayComment(self.Rand(2) == 0 ? QC(32) : QC(33));
                            break;
                        case 3:
                            if (self.ScorePhase > 1)
                                switch (self.Rand(4))
                                {
                                    case 0: com.SayComment(QC(39)); break;
                                    case 1: com.SayComment(QC(40)); break;
                                    case 2: com.SayComment(QC(41)); break;
                                    case 3: com.SayComment(QC(42)); break;
                                }
                            break;
                    }
                }
            }
            if (sn.bHidden || self.Seeker == null) self.bSeekerJoinedPursuit = false;
            else
            {
                float fProximity = VSize(self.Seeker.Location - sn.Location);
                if (!self.bSeekerJoinedPursuit)
                {
                    if (fProximity < 500f && (com == null || self.bInTrench || com.SayComment(QC(8), TA(1)))) self.bSeekerJoinedPursuit = true;
                }
                else if (fProximity > 1200f) self.bSeekerJoinedPursuit = false;
            }
        }

        /// <summary>GamePlay.OnTouchEvent: with the hoop mechanic Harry's hoop touches go to the trail (a miss animation on
        /// the Snitch while hoops remain).</summary>
        internal static void GP_OnTouchEvent(QuidditchDirector self, Pawn Subject, Actor Object)
        {
            if (Subject != self.harry) { self.Global_OnTouchEvent(Subject, Object); return; }
            if (self.PlayMechanic == QuidPlayMechanic.PM_Hoops)
            {
                if (Object is BroomHoop Hoop) self.Snitch.HoopTrail.OnHoopTouch(Hoop);
                else if (Object == self.Snitch && !self.Snitch.bHidden && self.Snitch.HoopTrail.HoopsToGo > 0) self.harry.PlayAnim("Miss");
            }
        }

        static void Penalise(QuidditchDirector self, float penaltyPercent)
        {
            if (self.Level.TimeSeconds <= self.fPenaltyGraceExpiration) return;
            self.fSnitchTrackDist += penaltyPercent / 100.0f * (self.SnitchTrackDistMax - self.SnitchTrackDistMin);
            if (self.fSnitchTrackDist > self.SnitchTrackDistMax) self.fSnitchTrackDist = self.SnitchTrackDistMax;
            self.fPenaltyGraceExpiration = self.Level.TimeSeconds + 1.0f;
        }

        /// <summary>GamePlay.OnBumpEvent / OnHitEvent / OnTakeDamage: Harry's bumps, wall hits, kicks and Bludgers push the
        /// Snitch's track distance back (once per second).</summary>
        internal static void GP_OnBumpEvent(QuidditchDirector self, Pawn Subject, Actor Object)
        {
            self.Global_OnBumpEvent(Subject, Object);
            if (Subject == self.harry) Penalise(self, self.Tuning_HarryProgress.Penalties.Bumped);
        }

        internal static void GP_OnHitEvent(QuidditchDirector self, Pawn Subject)
        {
            self.Global_OnHitEvent(Subject);
            if (Subject == self.harry) Penalise(self, self.Tuning_HarryProgress.Penalties.Hit);
        }

        internal static void GP_OnTakeDamage(QuidditchDirector self, Pawn Subject, int Damage, Pawn InstigatedBy, Name DamageType)
        {
            self.Global_OnTakeDamage(Subject, Damage, InstigatedBy, DamageType);
            if (Subject == self.harry && (DamageType == "Kicked" || DamageType == "Bludgered"))
                Penalise(self, DamageType == "Kicked" ? self.fHarryProgressKickedPenalty : self.Tuning_HarryProgress.Penalties.Bludgered);
        }

        /// <summary>GamePlay.OnTriggerEvent: the hoop trail (hoop mechanic: progress; all hoops: caught — won); the Seeker
        /// (caught the Snitch: lost; camera on the Seeker, Bludgers stop); else Director's Trigger.</summary>
        internal static void GP_OnTriggerEvent(QuidditchDirector self, Actor Other, Pawn EventInstigator)
        {
            var h = self.harry;
            if (self.PlayMechanic == QuidPlayMechanic.PM_Hoops && Other == self.Snitch.HoopTrail)
            {
                var ht = self.Snitch.HoopTrail;
                self.ProgressBar.SetProgress(100 * (ht.HoopsToHit - ht.HoopsToGo) / ht.HoopsToHit);
                if (ht.HoopsToGo <= 0)
                {
                    h.bAuxBoost = false;
                    h.SetLookForTarget(null);
                    h.SecondaryAnim = "Hold";
                    h.PlayAnim("Catch");
                    self.Snitch.StopFlyingOnPath();
                    self.Snitch.ClearAllEffects();
                    ht.GotoState("TrailOff");
                    self.Snitch.SetLocation(h.WeaponLoc);
                    self.Snitch.SetOwner(h);
                    self.Snitch.SetPhysics(EPhysics.PHYS_Trailer);
                    self.GotoState("GameWon");
                }
                h.bAuxBoost = ht.bSpeedBoostSuggested;
            }
            else if (Other == self.Seeker && self.Seeker != null)
            {
                self.bCanReachForSnitch = false;
                h.SetReaching(false);
                h.SetKickTargetClass(Name.None);
                h.Cam?.SetTargetActor(self.Seeker.ObjectName);
                foreach (var Bludger in self.AllActors<Bludger>()) Bludger.SeekTarget(null);
                self.GotoState("GameLost");
            }
            else self.Global_Trigger(Other, EventInstigator);
        }

        /// <summary>GamePlay.CutCommand: ContinueGame (the final's trench run: the Snitch onto IPSnitchTrench from point 20,
        /// both seekers behind it, the Seeker pursuing again, the camera, commentary quieter, taunts); else the global.</summary>
        internal static bool GP_CutCommand(QuidditchDirector self, string Command, string cue, bool bFastFlag)
        {
            string c = self.ParseDelimitedString(Command, " ", 1, false);
            if (!EqI(c, "ContinueGame")) return self.Global_CutCommand(Command, cue, bFastFlag);
            self.bInTrench = true;
            self.Snitch.StopFlyingOnPath();
            self.Snitch.FlyOnPath("IPSnitchTrench", 20);
            self.fSnitchTrackDist = self.SnitchTrackDistMax;
            self.Seeker.SetLookForTarget(self.Snitch);
            self.SetSeekersToFollowSnitch();
            self.Seeker.fHealth = 25.0f;
            self.Seeker.bStunned = false;
            self.Seeker.Path_Recovery = "IPSnitchTrench";
            self.Seeker.GotoState("Pursue");
            self.SetCameraTargetToFollowSnitch();
            self.SetCameraToFollowSnitch();
            if (self.Commentator != null)
            {
                self.Commentator.SetVolume(0.5f);
                self.Commentator.SetMute(false);
            }
            self.TauntMgr?.StartTaunts();
            self.CutCue(cue);
            return true;
        }

        /// <summary>GamePlay.OnActionKeyPressed: reaching with the progress over 98 (and in the trench for the final):
        /// catch (onto the win path unless in the trench), the camera on Harry, the Seeker to the loser's spot, Bludgers
        /// stop, won; reaching too early: a miss and the commentator's "missed".</summary>
        internal static void GP_OnActionKeyPressed(QuidditchDirector self)
        {
            self.Global_OnActionKeyPressed();
            if (!self.bCanReachForSnitch) return;
            var h = self.harry;
            if (self.fProgressPercent > 98.0f && !(self.bFinalMatch && !self.bInTrench))
            {
                self.bCanReachForSnitch = false;
                h.SetReaching(false);
                if (self.bInTrench) h.CatchTarget(self.Snitch);
                else h.CatchTarget(self.Snitch, "IP_HarryWin_Loop");
                h.Cam?.SetTargetActor(h.ObjectName);
                if (self.Seeker != null)
                {
                    self.Seeker.SetLookForTarget(null);
                    self.Seeker.SetKickTargetClass(Name.None);
                    if (!self.bInTrench)
                    {
                        self.Seeker.PathToFly = "LoserIPSpot";
                        self.Seeker.GotoState("GetBackOnPath");
                    }
                }
                foreach (var Bludger in self.AllActors<Bludger>()) Bludger.SeekTarget(null);
                self.GotoState("GameWon");
            }
            else
            {
                h.PlayAnim("Miss", 1f, 0.1f);
                if (self.Commentator != null && !self.bInTrench) self.Commentator.SayComment(QC(11), default, true);
            }
        }

        /// <summary>GamePlay.EndState: the trench timer off, bar hidden, health bar off, dialogue and taunts stop.</summary>
        internal static void GP_EndState(QuidditchDirector self)
        {
            if (self.bFinalMatch) self.SetTimer(0f, false);
            self.ProgressBar.Show(false);
            self.SeekerHealthBar.End();
            self.PlayerDialogMgr.StopDialog();
            self.CrowdDialogMgr?.StopDialog();
            self.TauntMgr?.StopTaunts();
        }

        public partial class GamePlay
        {
            public override void BeginState(Actor a) => GP_BeginState((QuidditchDirector)a);
            public override void Tick(Actor a, float DeltaTime) => GP_Tick((QuidditchDirector)a, DeltaTime);
            public override void OnTouchEvent(Director self, Pawn Subject, Actor Object) => GP_OnTouchEvent((QuidditchDirector)self, Subject, Object);
            public override void OnBumpEvent(Director self, Pawn Subject, Actor Object) => GP_OnBumpEvent((QuidditchDirector)self, Subject, Object);
            public override void OnHitEvent(Director self, Pawn Subject) => GP_OnHitEvent((QuidditchDirector)self, Subject);
            public override void OnTakeDamage(Director self, Pawn Subject, int Damage, Pawn InstigatedBy, Name DamageType) => GP_OnTakeDamage((QuidditchDirector)self, Subject, Damage, InstigatedBy, DamageType);
            public override void OnTriggerEvent(Director self, Actor Other, Pawn EventInstigator) => GP_OnTriggerEvent((QuidditchDirector)self, Other, EventInstigator);
            public override bool CutCommand(Actor a, string Command, string cue, bool bFastFlag) => GP_CutCommand((QuidditchDirector)a, Command, cue, bFastFlag);
            public override void OnActionKeyPressed(Director self) => GP_OnActionKeyPressed((QuidditchDirector)self);
            public override void EndState(Actor a) => GP_EndState((QuidditchDirector)a);

            /// <summary>The final's trench timer: the commentator and taunts fall silent; when they have finished, the
            /// GoingIntoTrench event (the trench cut scene).</summary>
            public override void Timer(Actor a)
            {
                var self = (QuidditchDirector)a;
                if (!self.bTimeToGoIntoTrench)
                {
                    self.bTimeToGoIntoTrench = true;
                    float fTimeLeft = 0f, fTauntTimeLeft = 0f;
                    if (self.Commentator != null)
                    {
                        self.Commentator.SetMute(true);
                        fTimeLeft = self.Commentator.TimeLeftUntilSafeToSayAComment(true);
                    }
                    if (self.TauntMgr != null)
                    {
                        self.TauntMgr.StopTaunts();
                        fTauntTimeLeft = self.TauntMgr.TimeLeftUntilSafeToSayALine(true);
                    }
                    if (fTimeLeft > 0f || fTauntTimeLeft > 0f) self.SetTimer(Math.Max(fTimeLeft, fTauntTimeLeft), false);
                    else self.TriggerEvent(self.MatchEvents_Final.GoingIntoTrench, self, null);
                }
                else if (!self.bInTrench) self.TriggerEvent(self.MatchEvents_Final.GoingIntoTrench, self, null);
            }

            public override void OnPlayerDying(Director self) => self.GotoState("GameLosing");
            public override void OnPlayersDeath(Director self) => self.GotoState("GameLost");
        }

        /// <summary>state GameCatch (not entered by any script): a reach window with tries.</summary>
        public partial class GameCatch
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchDirector)a;
                self.CatchTriesLeft = self.SnitchMaxCatchTries;
                self.SetTimer(10.0f, false);
                self.harry.SetReaching(true);
                foreach (var Bludger in self.AllActors<Bludger>()) Bludger.SeekTarget(null);
                self.harry.SetKickTargetClass(Name.None);
            }
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidditchDirector)a;
                self.Commentator?.SayComment(QC(9));
                if (self.Level.TimeSeconds > self.fTimeToCheer)
                {
                    self.Rand(2);
                    self.fTimeToCheer = self.Level.TimeSeconds + 8.0f + 3.0f * self.FRand();
                }
            }
            public override void OnActionKeyPressed(Director d)
            {
                var self = (QuidditchDirector)d;
                self.Global_OnActionKeyPressed();
                if (self.bFinalMatch) self.harry.CatchTarget(self.Snitch);
                else self.harry.CatchTarget(self.Snitch, "IP_HarryWin_Loop");
                if (self.Seeker != null)
                {
                    self.Seeker.SetLookForTarget(null);
                    self.Seeker.SetKickTargetClass(Name.None);
                }
                self.GotoState("GameWon");
            }
            public override void Timer(Actor a)
            {
                var self = (QuidditchDirector)a;
                self.SetCameraToFollowSnitch();
                self.harry.SetReaching(false);
                self.GotoState("GamePlay");
            }
            public override void EndState(Actor a)
            {
                var self = (QuidditchDirector)a;
                self.SetTimer(0f, false);
                self.fProgressPercent = 75.0f;
            }
        }

        /// <summary>
        /// state GameWon: Gryffindor's 150; the event timer (health restored, MatchEvents.Won) after at least 3 s; the long
        /// whistle, cheers and the win fanfare (not in the final); the result stored; the commentator's lines; after the
        /// fanfare PostFanfare_Win; waits for the end cue (SetEventCue End=), cues it and sends MatchEvents.End.
        /// </summary>
        public partial class GameWon
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void Timer(Actor a)
            {
                var self = (QuidditchDirector)a;
                self.HarryHealth?.SetCount(self.OriginalHealth);
                self.TriggerEvent(self.bFinalMatch ? self.MatchEvents_Final.Won : self.MatchEvents.Won, self, null);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchDirector)a;
                var com = self.Commentator;
                switch (pc)
                {
                    case 0:
                        self.bGryffWon = true;
                        self.ComputeScore();
                        self.SetTimer(Math.Max(3.0f, self.CommentatorTimeLeft(true)), false);
                        self.Sleep(1.0f);
                        return 1;
                    case 1:
                        if (self.bFinalMatch) goto case 3;
                        com?.PlaySound("HPSounds.Quidditch_sfx.Q_whistle_long", SoundSlot.Interact, 1.0f, false, 20000f);
                        if (self.bHasCrowds)
                        {
                            self.CheerCrowd = TA(TA_Gryffindor); self.CheerTeam(TA_Gryffindor, 1);
                            self.CheerCrowd = TA(TA_Neutral); self.CheerTeam(TA_Neutral, 1);
                            self.CheerCrowd = TA(TA_Opponent); self.CheerTeam(TA_Opponent, 3);
                        }
                        self.Sleep(0.25f);
                        return 2;
                    case 2:
                        self.TriggerEvent("Silence", self, null);
                        self.TriggerEvent("Fanfare_Win", self, null);
                        self.fWhenToPlayPostMusic = self.Level.TimeSeconds + self.GetSoundDuration("HPSounds.Music_Events.sm_dia_DiagonFail_01");
                        goto case 3;
                    case 3:
                        self.StoreResult(true);
                        self.HousePoints?.IncrementCount(self.harry.quidGameResults[self.harry.curQuidMatchNum].HousePoints);
                        if (com != null && !self.bFinalMatch)
                        {
                            self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                            return 4;
                        }
                        goto case 6;
                    case 4:
                        com.SayComment(QC(36), default, true);
                        self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                        return 5;
                    case 5:
                        com.SayComment(QC(12), default, true);
                        goto case 6;
                    case 6:
                        if (!self.bFinalMatch)
                        {
                            if (self.Level.TimeSeconds < self.fWhenToPlayPostMusic)
                            {
                                self.Sleep(self.fWhenToPlayPostMusic - self.Level.TimeSeconds);
                                return 7;
                            }
                            goto case 7;
                        }
                        goto case 8;
                    case 7:
                        self.TriggerEvent("PostFanfare_Win", self, null);
                        goto case 8;
                    case 8:
                        if (com != null && !self.bFinalMatch)
                        {
                            self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                            return 9;
                        }
                        self.Sleep(0.2f);
                        return 13;
                    case 9:
                        if (self.bWonCup)
                        {
                            com.SayComment(QC(6), TA(0), true);
                            self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                            return 10;
                        }
                        com.SayComment(QC(5), TA(0), true);
                        goto case 11;
                    case 10:
                        com.SayComment(QC(36), default, true);
                        goto case 11;
                    case 11:
                        self.Sleep(com.TimeLeftUntilSafeToSayAComment());
                        return 12;
                    case 12:
                        com.SayComment(QC(37));
                        self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                        return 13;
                    case 13:
                        self.Sleep(2.0f);
                        return 14;
                    case 14:
                        if (self.EndCue == "")
                        {
                            self.Sleep(0.1f);
                            return 14;
                        }
                        self.CutCue(self.EndCue);
                        self.TriggerEvent(self.bFinalMatch ? self.MatchEvents_Final.End : self.MatchEvents.End, self, null);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state GameLosing: Harry fell; the Bludgers and kicks stop, the camera on Harry; the crowds groan, the
        /// commentator's "dying"; his death goes to GameLost (bHarryDied).</summary>
        public partial class GameLosing
        {
            public override string[] Labels => _beginLoop;
            public override void BeginState(Actor a)
            {
                var self = (QuidditchDirector)a;
                foreach (var Bludger in self.AllActors<Bludger>()) Bludger.SeekTarget(null);
                self.harry.SetKickTargetClass(Name.None);
                self.harry.Cam?.SetTargetActor(self.harry.ObjectName);
            }
            public override void OnPlayersDeath(Director d)
            {
                var self = (QuidditchDirector)d;
                self.bHarryDied = true;
                self.GotoState("GameLost");
            }
            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchDirector)a;
                switch (pc)
                {
                    case 0:
                        if (self.bHasCrowds)
                        {
                            self.CheerCrowd = TA(TA_Gryffindor); self.CheerTeam(TA_Gryffindor, 5);
                            self.CheerCrowd = TA(TA_Neutral); self.CheerTeam(TA_Neutral, 5);
                        }
                        if (self.Commentator != null)
                        {
                            self.Sleep(self.Commentator.TimeLeftUntilSafeToSayAComment(true));
                            return 2;
                        }
                        goto case 1;
                    case 2:
                        self.Commentator.SayComment(QC(29), default, true);
                        goto case 1;
                    case 1:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state GameLost: the opponent's 150; the event timer (Died / Lost — the trench's own events); the whistle, crowds
        /// and the lose fanfare (a normal loss); the result stored (no house points change: as written the points are taken
        /// back and not re-added); the commentator; waits for the end cue, then MatchEvents.End.
        /// </summary>
        public partial class GameLost
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void Timer(Actor a)
            {
                var self = (QuidditchDirector)a;
                self.HarryHealth?.SetCount(self.OriginalHealth);
                if (self.bHarryDied)
                    self.TriggerEvent(self.bInTrench ? self.MatchEvents_Final.Died : self.MatchEvents.Died, self, null);
                else if (self.bInTrench)
                {
                    self.harry.StopFlyingOnPath();
                    self.Seeker?.StopFlyingOnPath();
                    self.TriggerEvent(self.MatchEvents_Final.Lost, self, null);
                }
                else self.TriggerEvent(self.MatchEvents.Lost, self, null);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchDirector)a;
                var com = self.Commentator;
                switch (pc)
                {
                    case 0:
                        self.ComputeScore();
                        if (self.bHarryDied) self.SetTimer(0.1f, false);
                        else self.SetTimer(Math.Max(3.0f, self.CommentatorTimeLeft(true)), false);
                        self.Sleep(1.0f);
                        return 1;
                    case 1:
                        if (self.bHarryDied || self.bInTrench) goto case 3;
                        if (com != null && !self.bInTrench) com.PlaySound("HPSounds.Quidditch_sfx.Q_whistle_long", SoundSlot.Interact, 1.0f, false, 20000f);
                        if (self.bHasCrowds)
                        {
                            self.CheerCrowd = TA(TA_Gryffindor); self.CheerTeam(TA_Gryffindor, 3);
                            self.CheerCrowd = TA(TA_Neutral);
                            if (self.Opponent == QuidditchCommentator.HouseAffiliation.HA_Slytherin) self.CheerTeam(TA_Neutral, 3);
                            self.CheerCrowd = TA(TA_Opponent); self.CheerTeam(TA_Opponent, 1);
                        }
                        self.Sleep(0.25f);
                        return 2;
                    case 2:
                        self.TriggerEvent("Silence", self, null);
                        self.TriggerEvent("FanFare_Lose", self, null);
                        self.fWhenToPlayPostMusic = self.Level.TimeSeconds + self.GetSoundDuration("HPSounds.Music_Events.sm_dia_DiagonFail_01");
                        goto case 3;
                    case 3:
                        self.StoreResult(false);
                        if (com != null)
                        {
                            self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                            return 4;
                        }
                        self.Sleep(0.2f);
                        return 10;
                    case 4:
                        if (self.bHarryDied)
                        {
                            com.SayComment(QC(30), default, true);
                            self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                            return 10;
                        }
                        if (!self.bInTrench)
                        {
                            com.SayComment(QC(12), TA(1), true);
                            self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                            return 5;
                        }
                        goto case 10;
                    case 5:
                        if (self.Level.TimeSeconds < self.fWhenToPlayPostMusic)
                        {
                            self.Sleep(self.fWhenToPlayPostMusic - self.Level.TimeSeconds);
                            return 6;
                        }
                        goto case 6;
                    case 6:
                        self.TriggerEvent("PostFanfare_Lose", self, null);
                        com.SayComment(QC(5), TA(1), true);
                        self.Sleep(com.TimeLeftUntilSafeToSayAComment());
                        return 7;
                    case 7:
                        com.SayComment(QC(37));
                        self.Sleep(com.TimeLeftUntilSafeToSayAComment(true));
                        return 10;
                    case 10:
                        if (!self.bHarryDied)
                        {
                            self.Sleep(2.0f);
                            return 11;
                        }
                        goto case 11;
                    case 11:
                        if (self.EndCue == "")
                        {
                            self.Sleep(0.1f);
                            return 11;
                        }
                        self.CutCue(self.EndCue);
                        self.TriggerEvent(self.bInTrench ? self.MatchEvents_Final.End : self.MatchEvents.End, self, null);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>QuidditchDirector.PendingEvent.TriggerPendingEvent: the delayed cue, event and state.</summary>
        internal static void PE_TriggerPendingEvent(QuidditchDirector self)
        {
            if (self.DelayedEventCue != "") self.CutCue(self.DelayedEventCue);
            if (!self.DelayedEventName.IsNone) self.TriggerEvent(self.DelayedEventName, self, null);
            if (!self.DelayedEventNextState.IsNone) self.GotoState(self.DelayedEventNextState);
        }

        /// <summary>state PendingEvent: after the delay, the pending cue/event/state (TriggerEventDelayed).</summary>
        public partial class PendingEvent
        {
            public override string[] Labels => _begin;
            public override void TriggerPendingEvent(QuidditchDirector self) => PE_TriggerPendingEvent(self);
            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchDirector)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(self.fDelayedEventDelayTime);
                        return 1;
                    case 1:
                        self.TriggerPendingEvent();
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.QuidditchLessonDirector (Quidditch_Intro).</summary>
    public partial class QuidditchLessonDirector
    {
        static QuidditchDirector.QuidPlayMechanic Dummy => default;
        static OliverWoodCommentMgr.WoodComment WC(int n) => (OliverWoodCommentMgr.WoodComment)n;

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            CommentMgr = this.SpawnUnowned(typeof(OliverWoodCommentMgr)) as OliverWoodCommentMgr;
        }

        /// <summary>hgame.QuidditchLessonDirector.PostBeginPlay: Oliver on the ground and the flying Gryffindor keeper;
        /// Harry invincible; the cut-scene state.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var w in AllActors<OliverWood>()) { Wood = w; break; }
            FlyingWood = null;
            foreach (var k in AllActors<Keeper>()) if ((int)k.Team == 0) { FlyingWood = k; break; }
            harry?.SetInvincible(true);
            InitialState = "GameCutScene";
        }

        /// <summary>hgame.QuidditchLessonDirector.OnPlayerTravelPostAccept: Director's only; the opponent is Gryffindor.</summary>
        public override void OnPlayerTravelPostAccept()
        {
            DirectorTravelPostAccept();
            Opponent = QuidditchCommentator.HouseAffiliation.HA_Gryffindor;
            SetHouses();
        }

        /// <summary>QuidditchDirector's own CutCommand (the lesson states' "Super.CutCommand").</summary>
        internal bool QuidditchCutCommand(string Command, string cue, bool bFastFlag) => base.Global_CutCommand(Command, cue, bFastFlag);

        void WoodComments(bool mock)
        {
            if (Level.TimeSeconds <= fTimeToComment) return;
            bool bSaid = false;
            if (!mock) for (int I = Int(harry.Location.X) & 7; I > 0; --I) FRand();
            if (fProgressPercent > 98f) bSaid = CommentMgr.SayComment(WC(6));
            if (!bSaid && fProgressPercent > 97f && !bCanReachForSnitch && (!mock || SeekerIsOutOfWay())) bSaid = CommentMgr.SayComment(WC(5));
            if (mock && !bSaid && !SeekerIsOutOfWay()) bSaid = CommentMgr.SayComment(WC(3));
            if (!bSaid && fProgressPercent > 80f) bSaid = CommentMgr.SayComment(WC(4));
            if (!mock && !bSaid && !CommentMgr.CommentHasBeenSaidBefore(WC(1))) bSaid = CommentMgr.SayComment(WC(1));
            if (!bSaid) bSaid = CommentMgr.SayComment(WC(2));
            if (bSaid) fTimeToComment = Level.TimeSeconds + CommentMgr.TimeLeftUntilSafeToSayAComment() + 0.1f;
            else fTimeToComment = Level.TimeSeconds + 1.0f;
        }

        /// <summary>The lesson states' timer: wait for Oliver to finish, the long whistle, then reset the Snitch and Harry
        /// (and the Seeker), the End event and back to the cut-scene state.</summary>
        void LessonTimer(bool mock)
        {
            fTimeToComment += 1000.0f;
            float fTimeLeft = CommentMgr.TimeLeftUntilSafeToSayAComment(true);
            if (fTimeLeft > 0f) SetTimer(fTimeLeft, false);
            else if (!bBlewEndWhistle)
            {
                Wood?.PlaySound(EndWhistle, SoundSlot.Interact, 1.0f, false, 20000f);
                bBlewEndWhistle = true;
                SetTimer(GetSoundDuration(EndWhistle), false);
            }
            else
            {
                Snitch.ClearAllEffects();
                Snitch.ResetAllEffects();
                bSnitchVisible = false;
                bSeekerJoinedPursuit = false;
                bHarryJoinedPursuit = false;
                bHarryReaching = false;
                bCanReachForSnitch = false;
                harry.SetReaching(false);
                if (mock) harry.SetKickTargetClass(Name.None);
                harry.SetLookForTarget(null);
                if (mock && Seeker != null)
                {
                    Seeker.SetLookForTarget(null);
                    Seeker.SetKickTargetClass(Name.None);
                }
                foreach (var Bludger in AllActors<Bludger>()) Bludger.SeekTarget(null);
                var end = mock ? MatchEvents.End : SnitchLessonEvents.End;
                if (!end.IsNone) TriggerEvent(end, this, null);
                GotoState("GameCutScene");
            }
        }

        /// <summary>Director's OnPlayerTravelPostAccept (Super(Director)).</summary>
        void DirectorTravelPostAccept() { }

        public partial class GameCutScene
        {
            public override void BeginState(Actor a) { }
            public override void EndState(Actor a) { }

            /// <summary>StartSnitchLesson / StartMockGame (first match's tuning); else QuidditchDirector's.</summary>
            public override bool CutCommand(Actor a, string Command, string cue, bool bFastFlag)
            {
                var self = (QuidditchLessonDirector)a;
                string c = self.ParseDelimitedString(Command, " ", 1, false);
                if (EqI(c, "StartSnitchLesson"))
                {
                    self.SetTuningParameters(0);
                    self.GotoState("GameSnitchLesson");
                    self.CutCue(cue);
                    return true;
                }
                if (EqI(c, "StartMockGame"))
                {
                    self.SetTuningParameters(0);
                    self.GotoState("GameMockGame");
                    self.CutCue(cue);
                    return true;
                }
                return self.QuidditchCutCommand(Command, cue, bFastFlag);
            }
        }

        /// <summary>
        /// state GameSnitchLesson extends GamePlay: Oliver's whistle, no score race (phase 0), GamePlay's set-up, Oliver
        /// watches Harry and comments; the lesson ends after SnitchLessonTime (or a catch: Caught, then End after Oliver).
        /// </summary>
        public partial class GameSnitchLesson
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchLessonDirector)a;
                self.Wood?.PlaySound("HPSounds.Quidditch_sfx.Q_whistle_short", SoundSlot.Interact, 1.0f, false, 20000f);
                self.bBlewEndWhistle = false;
                self.ScorePhase = 0;
                GP_BeginState(self);
                if (self.Wood != null) Engine.HeadLook.MakeHeadWatchActor(self.Wood, self.harry);
                self.CommentMgr.SetSpeaker(self.Wood);
                self.fTimeToComment = self.Level.TimeSeconds + 1.0f;
                self.SetTimer(self.SnitchLessonTime, false);
            }

            public override void EndState(Actor a)
            {
                var self = (QuidditchLessonDirector)a;
                self.SetTimer(0f, false);
                if (self.Wood != null) Engine.HeadLook.StopHeadLook(self.Wood);
                GP_EndState(self);
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidditchLessonDirector)a;
                GP_Tick(self, DeltaTime);
                self.WoodComments(false);
            }

            public override void OnActionKeyPressed(Director d)
            {
                var self = (QuidditchLessonDirector)d;
                self.Global_OnActionKeyPressed();
                if (!self.bCanReachForSnitch) return;
                if (self.fProgressPercent > 98.0f)
                {
                    self.fTimeToComment += 1000.0f;
                    self.bCanReachForSnitch = false;
                    self.harry.SetReaching(false);
                    self.harry.CatchTarget(self.Snitch, "IP_HarryWin_Loop");
                    self.harry.Cam?.SetTargetActor(self.harry.ObjectName);
                    foreach (var Bludger in self.AllActors<Bludger>()) Bludger.SeekTarget(null);
                    if (!self.SnitchLessonEvents.Caught.IsNone) self.TriggerEvent(self.SnitchLessonEvents.Caught, self, null);
                    self.TriggerEventDelayed(Math.Max(5.0f, self.CommentMgr.TimeLeftUntilSafeToSayAComment(true)), self.SnitchLessonEvents.End, "GameCutScene");
                }
                else self.harry.PlayAnim("Miss", 1f, 0.1f);
            }

            public override void Timer(Actor a) => ((QuidditchLessonDirector)a).LessonTimer(false);

            // GamePlay's other functions (state GameSnitchLesson extends GamePlay).
            public override void OnTouchEvent(Director self, Pawn Subject, Actor Object) => GP_OnTouchEvent((QuidditchDirector)self, Subject, Object);
            public override void OnBumpEvent(Director self, Pawn Subject, Actor Object) => GP_OnBumpEvent((QuidditchDirector)self, Subject, Object);
            public override void OnHitEvent(Director self, Pawn Subject) => GP_OnHitEvent((QuidditchDirector)self, Subject);
            public override void OnTakeDamage(Director self, Pawn Subject, int Damage, Pawn InstigatedBy, Name DamageType) => GP_OnTakeDamage((QuidditchDirector)self, Subject, Damage, InstigatedBy, DamageType);
            public override void OnTriggerEvent(Director self, Actor Other, Pawn EventInstigator) => GP_OnTriggerEvent((QuidditchDirector)self, Other, EventInstigator);
            public override bool CutCommand(Actor a, string Command, string cue, bool bFastFlag) => GP_CutCommand((QuidditchDirector)a, Command, cue, bFastFlag);
            public override void OnPlayerDying(Director self) => self.GotoState("GameLosing");
            public override void OnPlayersDeath(Director self) => self.GotoState("GameLost");
        }

        /// <summary>
        /// state GameMockGame extends GamePlay: Oliver's whistle, the teams launched, the Seeker after the Snitch and
        /// kicking Harry, its health bar, the players' chatter, GamePlay's set-up, the flying Wood comments; MockGameTime;
        /// the Seeker's catch: Lost then End; Harry's catch: Won then End.
        /// </summary>
        public partial class GameMockGame
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchLessonDirector)a;
                self.Wood?.PlaySound("HPSounds.Quidditch_sfx.Q_whistle_short", SoundSlot.Interact, 1.0f, false, 20000f);
                self.bBlewEndWhistle = false;
                foreach (var OtherPlayer in self.AllActors<QuidditchPlayer>())
                    if ((int)OtherPlayer.Team != 2 && !OtherPlayer.bHidden) OtherPlayer.Trigger(self, null);
                self.Seeker?.SetLookForTarget(self.Snitch);
                self.Seeker?.SetKickTargetClass("BroomHarry");
                self.SeekerHealthBar.Start(self.Seeker);
                self.ScorePhase = 0;
                self.PlayerDialogMgr.StartDialog();
                GP_BeginState(self);
                self.CommentMgr.SetSpeaker(self.FlyingWood);
                self.fTimeToComment = self.Level.TimeSeconds + 2.0f;
                self.SetTimer(self.MockGameTime, false);
            }

            public override void EndState(Actor a)
            {
                var self = (QuidditchLessonDirector)a;
                self.SetTimer(0f, false);
                GP_EndState(self);
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidditchLessonDirector)a;
                GP_Tick(self, DeltaTime);
                self.WoodComments(true);
            }

            public override void OnTriggerEvent(Director d, Actor Other, Pawn EventInstigator)
            {
                var self = (QuidditchLessonDirector)d;
                if (Other == self.Seeker && self.Seeker != null)
                {
                    self.fTimeToComment += 1000.0f;
                    self.bCanReachForSnitch = false;
                    self.harry.SetReaching(false);
                    self.harry.SetKickTargetClass(Name.None);
                    self.harry.Cam?.SetTargetActor(self.Seeker.ObjectName);
                    foreach (var Bludger in self.AllActors<Bludger>()) Bludger.SeekTarget(null);
                    if (!self.MatchEvents.Lost.IsNone) self.TriggerEvent(self.MatchEvents.Lost, self, null);
                    self.TriggerEventDelayed(Math.Max(5.0f, self.CommentMgr.TimeLeftUntilSafeToSayAComment(true)), self.MatchEvents.End, "GameCutScene");
                }
                else self.Global_Trigger(Other, EventInstigator);
            }

            public override void OnActionKeyPressed(Director d)
            {
                var self = (QuidditchLessonDirector)d;
                self.Global_OnActionKeyPressed();
                if (!self.bCanReachForSnitch) return;
                if (self.fProgressPercent > 98.0f)
                {
                    self.fTimeToComment += 1000.0f;
                    self.bCanReachForSnitch = false;
                    self.harry.SetReaching(false);
                    self.harry.CatchTarget(self.Snitch, "IP_HarryWin_Loop");
                    self.harry.Cam?.SetTargetActor(self.harry.ObjectName);
                    if (self.Seeker != null)
                    {
                        self.Seeker.SetLookForTarget(null);
                        self.Seeker.SetKickTargetClass(Name.None);
                    }
                    foreach (var Bludger in self.AllActors<Bludger>()) Bludger.SeekTarget(null);
                    if (!self.MatchEvents.Won.IsNone) self.TriggerEvent(self.MatchEvents.Won, self, null);
                    self.TriggerEventDelayed(Math.Max(5.0f, self.CommentMgr.TimeLeftUntilSafeToSayAComment(true)), self.MatchEvents.End, "GameCutScene");
                }
                else self.harry.PlayAnim("Miss", 1f, 0.1f);
            }

            public override void Timer(Actor a) => ((QuidditchLessonDirector)a).LessonTimer(true);

            // GamePlay's other functions (state GameMockGame extends GamePlay).
            public override void OnTouchEvent(Director self, Pawn Subject, Actor Object) => GP_OnTouchEvent((QuidditchDirector)self, Subject, Object);
            public override void OnBumpEvent(Director self, Pawn Subject, Actor Object) => GP_OnBumpEvent((QuidditchDirector)self, Subject, Object);
            public override void OnHitEvent(Director self, Pawn Subject) => GP_OnHitEvent((QuidditchDirector)self, Subject);
            public override void OnTakeDamage(Director self, Pawn Subject, int Damage, Pawn InstigatedBy, Name DamageType) => GP_OnTakeDamage((QuidditchDirector)self, Subject, Damage, InstigatedBy, DamageType);
            public override bool CutCommand(Actor a, string Command, string cue, bool bFastFlag) => GP_CutCommand((QuidditchDirector)a, Command, cue, bFastFlag);
            public override void OnPlayerDying(Director self) => self.GotoState("GameLosing");
            public override void OnPlayersDeath(Director self) => self.GotoState("GameLost");
        }

        /// <summary>state PendingEvent (the lesson's): after Oliver's line (at least 1 s) the long whistle; the pending
        /// event lets the Seeker drop the Snitch and resets the pursuit first. Its code is QuidditchDirector's.</summary>
        public new partial class PendingEvent
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchLessonDirector)a;
                self.SetTimer(Math.Max(1.0f, self.CommentMgr.TimeLeftUntilSafeToSayAComment(true)), false);
            }
            public override void EndState(Actor a) => a.SetTimer(0f, false);
            public override void Timer(Actor a)
            {
                var self = (QuidditchLessonDirector)a;
                self.Wood?.PlaySound(self.EndWhistle, SoundSlot.Interact, 1.0f, false, 20000f);
                self.bBlewEndWhistle = true;
            }
            public override void TriggerPendingEvent(QuidditchDirector d)
            {
                var self = (QuidditchLessonDirector)d;
                self.MakeSeekerLetGoOfSnitch();
                self.bSnitchVisible = false;
                self.bSeekerJoinedPursuit = false;
                self.bHarryJoinedPursuit = false;
                self.bHarryReaching = false;
                self.harry.SetKickTargetClass(Name.None);
                self.harry.SetLookForTarget(null);
                PE_TriggerPendingEvent(self);
            }
        }
    }
}
