using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.ChallengeScoreManager (H2.5, data side; the score drawing is the presentation's): a chapter
    /// challenge started by the cut command BeginChallenge — the score starts at nStartScore and loses 1 per second outside
    /// cut scenes (Timer 1.0), +200 per star; the final star ends it; the tally counts the high score up over ~3 s, awards
    /// the Gryffindor points of GetHousePointsFromScore (+50 the first time the score reaches nMaxScore), holds 4 s, shows
    /// the points 5 s, then adds them and records the score on Harry (UpdateChallengeScores).
    /// </summary>
    public partial class ChallengeScoreManager
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            bSentWarnTimeEvent = false;
        }

        /// <summary>hgame.ChallengeScoreManager.BeginChallenge: the first harry, his beans/points/stars items, in progress.</summary>
        public virtual void BeginChallenge()
        {
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; break; }
            var ms = PlayerHarry.managerStatus;
            siJellybeans = (StatusItemJellybeans)ms.GetStatusItem(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans));
            siGryffPts = (StatusItemGryffindorPts)ms.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts));
            siStars = (StatusItemStars)ms.GetStatusItem(typeof(StatusGroupStars), typeof(StatusItemStars));
            (PlayerHarry.myHUD as HPHud)?.RegisterChallengeManager(this);
            GotoState("ChallengeInProgress");
        }

        /// <summary>hgame.ChallengeScoreManager.EndChallenge: every HPawn's PlayerCutCapture, Idle.</summary>
        public virtual void EndChallenge()
        {
            foreach (var p in AllActors<HPawn>()) p.PlayerCutCapture();
            GotoState("Idle");
        }

        public virtual void TallyChallenge() => GotoState("Tally");
        public virtual void Global_PickedUpStar() { }   // "challenge has not been started"
        public virtual void PickedUpFinalStar() => EndChallenge();

        /// <summary>hgame.ChallengeScoreManager.CutCommand: Capture/Release (nothing), Begin/End/TallyChallenge.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture") || EqI(c, "Release")) return true;
            if (EqI(c, "BeginChallenge")) { BeginChallenge(); CutNotifyActor?.CutCue(cue); return true; }
            if (EqI(c, "EndChallenge")) { EndChallenge(); CutNotifyActor?.CutCue(cue); return true; }
            if (EqI(c, "TallyChallenge"))
            {
                strTallyCue = cue;
                bFastForwardTally = bFastFlag;
                TallyChallenge();
                return true;
            }
            return false;
        }

        /// <summary>hgame.ChallengeScoreManager.CutQuestion: the result questions of the end cut scene.</summary>
        public override bool CutQuestion(string question)
        {
            CutErrorString = "";
            if (EqI(question, "ChallengeIsFirstTime")) return bFirstTime;
            if (EqI(question, "ChallengePreviouslyBeaten")) return !bFirstTime && !bMastered;
            if (EqI(question, "ChallengePreviouslyMastered")) return bMastered;
            if (EqI(question, "ChallengeWorseThanBefore")) return WorseThanBefore() && !PreviouslyMastered();
            if (EqI(question, "ChallengeJustWonFirstTime")) return JustWonFirstTime() && !JustMastered();
            if (EqI(question, "ChallengeJustMastered")) return JustMastered();
            if (EqI(question, "ChallengeNewBestScore")) return NewBestScore() && !JustMastered() && !PreviouslyMastered();
            if (EqI(question, "ChallengeMissedStars"))
            {
                var s = PlayerHarry.managerStatus.GetStatusItem(typeof(StatusGroupStars), typeof(StatusItemStars));
                if (s == null) return true;
                if (s.nCount == 0 && s.nMaxCount == 0) return true;
                return s.nCount != s.nMaxCount;
            }
            return base.CutQuestion(question);
        }

        public virtual bool WorseThanBefore() => nCurrScore <= nHighScore;
        public virtual bool JustWonFirstTime() => nHighScore == 0 && nCurrScore > 0;
        public virtual bool NewBestScore() => nCurrScore > nHighScore && nHighScore > 0;
        public virtual bool JustMastered() => nHighScore < nMaxScore && nCurrScore >= nMaxScore;
        public virtual bool PreviouslyMastered() => bMastered;

        /// <summary>hgame.ChallengeScoreManager.GetHousePointsFromScore: piecewise linear in thirds of nMaxScore (int maths).</summary>
        public virtual int GetHousePointsFromScore(int nScore)
        {
            int A = nMaxScore, B = nMaxHousePoints;
            if (nScore <= 0) return 0;
            if (nScore < A / 3) return B * nScore / (2 * A);
            if (nScore < 2 * A / 3) return B * nScore / A - B / 6;
            if (nScore < A) return 3 * B * nScore / (2 * A) - B / 2;
            return B;
        }

        /// <summary>state ChallengeInProgress: −1 per second outside cut scenes; time-up / warning events; +200 per star.</summary>
        public partial class ChallengeInProgress
        {
            public override void BeginState(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                self.nCurrScore = self.nStartScore;
                self.SetTimer(1.0f, true);
            }

            public override void Timer(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                var h = self.PlayerHarry;
                if (self.nCurrScore > 0 && !((h.myHUD as baseHUD)?.bCutSceneMode ?? false) && !h.IsInState("CelebrateCardSet")) self.nCurrScore -= 1;
                if (self.nCurrScore <= 0)
                {
                    self.nCurrScore = 0;
                    if (self.nHighScore == 0) { if (!self.EventTimeUpRestart.IsNone) self.TriggerEvent(self.EventTimeUpRestart, self, null); }
                    else if (!self.EventTimeUp.IsNone) self.TriggerEvent(self.EventTimeUp, self, null);
                }
                else if (self.nWarnTimeAlmostUp != 0 && self.nWarnTimeAlmostUp >= self.nCurrScore && !self.bSentWarnTimeEvent)
                {
                    self.bSentWarnTimeEvent = true;
                    self.TriggerEvent(self.EventRunningOutOfTime, self, null);
                }
            }

            public override void PickedUpStar(ChallengeScoreManager self) => self.nCurrScore += STAR_VALUE;
        }

        /// <summary>state Tally: count the high score up (≈3 s, at least 1 per tick) with the tally sound loop.</summary>
        public partial class Tally
        {
            public override void BeginState(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                self.fTickDelta = 0f;
                if (self.nCurrScore < self.nHighScore)
                {
                    self.nAwardGryffPoints = 0;
                    self.GotoState("PostTallyHold");
                }
                else
                {
                    self.nAwardGryffPoints = self.GetHousePointsFromScore(self.nCurrScore) - self.GetHousePointsFromScore(self.nHighScore);
                    if (!self.bMastered && self.nCurrScore >= self.nMaxScore) self.nAwardGryffPoints += nMASTER_BONUS_HPOINTS;
                }
                if (self.bFastForwardTally)
                {
                    if (self.nHighScore < self.nCurrScore) self.nHighScore = self.nCurrScore;
                    self.GotoState("PostTallyHoldPoints");
                }
            }

            public override void EndState(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                self.StopSound(self.soundTally);
                self.bFirstTime = false;
                if (!self.bMastered && self.nHighScore >= self.nMaxScore) self.bMastered = true;
            }

            public override void CutBypass(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                self.Global_CutBypass();
                self.bFastForwardTally = true;
                if (self.nHighScore < self.nCurrScore) self.nHighScore = self.nCurrScore;
                self.GotoState("PostTallyHoldPoints");
            }

            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (ChallengeScoreManager)a;
                if (self.fTickDelta > 0f)
                {
                    if (self.nHighScore < self.nCurrScore)
                    {
                        self.nHighScore += self.nTallyPointsPerTick;
                        if (self.nHighScore > self.nCurrScore) self.nHighScore = self.nCurrScore;
                    }
                    else self.GotoState("PostTallyHold");
                }
                else self.fTickDelta = fDeltaTime;
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (ChallengeScoreManager)a;
                switch (pc)
                {
                    case 0:
                        if (self.fTickDelta <= 0f) { self.Sleep(0.1f); return 0; }
                        self.fTicksPerSec = 1.0f / self.fTickDelta;
                        self.nTallyPointsPerTick = (int)((self.nCurrScore - self.nHighScore) / (3.0f * self.fTicksPerSec));
                        if (self.nTallyPointsPerTick < 1) self.nTallyPointsPerTick = 1;
                        self.fTallySoundDuration = self.GetSoundDuration(self.soundTally);
                        goto case 1;
                    case 1:
                        self.PlayerHarry.PlaySound(self.soundTally);
                        self.Sleep(self.fTallySoundDuration);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state PostTallyHold: 4 s.</summary>
        public partial class PostTallyHold
        {
            public override void BeginState(Actor a) => a.SetTimer(4.0f, false);
            public override void Timer(Actor a) => a.GotoState("PostTallyHoldPoints");
            public override void CutBypass(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                self.Global_CutBypass();
                self.SetTimer(0f, false);
                self.bFastForwardTally = true;
                self.GotoState("PostTallyHoldPoints");
            }
        }

        /// <summary>state PostTallyHoldPoints: 5 s (none when fast-forwarded); on leaving, the points are added, the score
        /// recorded on Harry and the tally cue sent.</summary>
        public partial class PostTallyHoldPoints
        {
            public override void BeginState(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                if (self.bFastForwardTally) self.GotoState("Idle");
                else self.SetTimer(5.0f, false);
            }

            public override void Timer(Actor a) => a.GotoState("Idle");

            public override void CutBypass(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                self.Global_CutBypass();
                self.SetTimer(0f, false);
                self.GotoState("Idle");
            }

            public override void EndState(Actor a)
            {
                var self = (ChallengeScoreManager)a;
                self.siGryffHousePoints = self.PlayerHarry.managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts));
                self.siGryffHousePoints.IncrementCount(self.nAwardGryffPoints);
                self.PlayerHarry.UpdateChallengeScores(self.nameChallengeLevel.ToString(), self.nHighScore, self.nMaxScore);
                self.CutNotifyActor?.CutCue(self.strTallyCue);
            }
        }
    }

    public partial class harry
    {
        /// <summary>hgame.harry.UpdateChallengeScores: the chapter's slot (by level name) keeps the best score and the max.</summary>
        public virtual void UpdateChallengeScores(string strLevelURL, int nHighScore, int nMaxScore)
        {
            strLevelURL = Caps(strLevelURL);
            int idx;
            if (InStr(strLevelURL, "CH1RICTUSEMPRA") != -1) idx = 0;
            else if (InStr(strLevelURL, "CH2SKURGE") != -1) idx = 1;
            else if (InStr(strLevelURL, "CH3DIFFINDO") != -1) idx = 2;
            else if (InStr(strLevelURL, "CH4SPONGIFY") != -1) idx = 3;
            else return;
            if (nHighScore > ChallengeScores[idx].nHighScore) ChallengeScores[idx].nHighScore = nHighScore;
            ChallengeScores[idx].nMaxScore = nMaxScore;
        }
    }

    /// <summary>Hand port of hgame.ChallengeStar: leaving PickupProp adds the star to the challenge score.</summary>
    public partial class ChallengeStar
    {
        public new partial class PickupProp
        {
            public override void EndState(Actor a)
            {
                foreach (var m in a.AllActors<ChallengeScoreManager>()) { m.PickedUpStar(); break; }
            }
        }
    }

    /// <summary>Hand port of hgame.FinalStar: leaving PickupProp ends the challenge and sends its Event.</summary>
    public partial class FinalStar
    {
        public new partial class PickupProp
        {
            public override void EndState(Actor a)
            {
                foreach (var m in a.AllActors<ChallengeScoreManager>()) { m.PickedUpFinalStar(); break; }
                a.TriggerEvent(a.Event, null, null);
            }
        }
    }
}
