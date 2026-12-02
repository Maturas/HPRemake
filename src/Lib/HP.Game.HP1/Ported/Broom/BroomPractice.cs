using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.HProps;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Tut2
{
    /// <summary>
    /// Hand port of Tut2.BroomPracticeReferee (work/hp1/src/Tut2/BroomPracticeReferee.uc): Madam Hooch's flying lesson on
    /// Lev_Tut2 (M4.8). Hoops by path/stage/number; a stage shows three hoops ahead, the next to hit grown; the countdown
    /// gets each stage's time; at the end the hoops hit grade the trial (Perfect/Excellent/Good/Pass â†’ house points, else
    /// Redo); cut scenes are triggered by event name and answer through OnCutSceneEvent.
    /// </summary>
    public partial class BroomPracticeReferee
    {
        BroomHud Hud => Harry?.myHUD as BroomHud;

        /// <summary>
        /// Tut2.BroomPracticeReferee.PostBeginPlay: Super; BroomHarry and Hooch; the hoops indexed by path/stage/number
        /// (lost ones only logged) and counted per path; hoop sounds; Harry's HUD class BroomHud; start in GameIntro.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            Harry = null;
            foreach (var h in AllActors<BroomHarry>()) { Harry = h; break; }
            Hooch = null;
            foreach (var h in AllActors<BroomHooch>()) { Hooch = h; break; }
            MaxHoops[0] = 0;
            MaxHoops[1] = 0;
            foreach (var Hoop in AllActors<BroomHoop>())
            {
                if (Hoop.Stage >= 1 && Hoop.Stage <= MaxStages
                    && Hoop.PathNumber >= 1 && Hoop.PathNumber <= MaxPaths && Hoop.HoopNumber >= 1 && Hoop.HoopNumber <= MaxHoopsPerStage)
                {
                    Hoops[HoopIndex(Hoop.PathNumber, Hoop.Stage, Hoop.HoopNumber)] = Hoop;
                    ++MaxHoops[Hoop.PathNumber - 1];
                }
            }
            HoopSounds[0] = "HPSounds.Quidditch_sfx.Q_Through_Hoop";
            for (int i = 1; i < 16; i++) HoopSounds[i] = "HPSounds.Quidditch_sfx.Q_Through_Hoop" + i.ToString("00");
            if (Harry != null) Harry.HUDType = typeof(BroomHud);
            bLastHoopWellDone = false;
            fTimeOfLastComment = 0.0f;
            bBoostHintShown = false;
            bBrakeHintShown = false;
            bSecretFound = false;
            bPlayedSecretScene = false;
            InitialState = "GameIntro";
        }

        /// <summary>Tut2.BroomPracticeReferee.HoopIndex: ((pathâ’1)Â·5 + (stageâ’1))Â·25 + (numberâ’1).</summary>
        public virtual int HoopIndex(int PathNumber, int Stage, int HoopNumber)
            => ((PathNumber - 1) * MaxStages + (Stage - 1)) * MaxHoopsPerStage + (HoopNumber - 1);

        BroomHoop HoopAt(int path, int stage, int number)
        {
            int i = HoopIndex(path, stage, number);
            return i >= 0 && i < Hoops.Length ? Hoops[i] : null;   // out of range reads None in UnrealScript
        }

        /// <summary>
        /// Tut2.BroomPracticeReferee.StartStage: Hooch's stage comment (2â€“5, while more than 3 s remain), the stage's hoop
        /// count, hoops 1â€“3 appear, hoop 1 is next to hit (Harry looks for it during the trial).
        /// </summary>
        public virtual void StartStage()
        {
            if (Hud != null && Hud.GetCountdown() > 3.0f && Hooch != null)
            {
                switch (CurrentStage)
                {
                    case 2: Hooch.SayComment(BroomHooch.HoochComment.HC_SmallerHoops); break;
                    case 3: Hooch.SayComment(BroomHooch.HoochComment.HC_Height); break;
                    case 4: Hooch.SayComment(BroomHooch.HoochComment.HC_Challenge); break;
                    case 5: Hooch.SayComment(BroomHooch.HoochComment.HC_MovingHoops); break;
                }
            }
            HoopsInStage = 0;
            for (int n = 1; n <= MaxHoopsPerStage; ++n)
            {
                if (HoopAt(CurrentPath, CurrentStage, n) == null) break;
                ++HoopsInStage;
            }
            for (int n = 1; n <= 3; ++n) HoopAt(CurrentPath, CurrentStage, n)?.GotoState("HoopAppearing");
            NextHoopToHit = 1;
            var next = HoopAt(CurrentPath, CurrentStage, NextHoopToHit);
            next?.GotoState("HoopNextToHit");
            if (IsInState("GameTrial")) Harry?.SetLookForTarget(next);
        }

        /// <summary>
        /// Tut2.BroomPracticeReferee.EndStage: the remaining shown hoops vanish; with time out or after stage 5 the trial is
        /// graded (all hoops: Perfect 20 points, path switch; then Excellent 15 / Good 10 / Pass 5 by thirds above
        /// MinHoopsToPass; else Redo); otherwise the stage's time bonus and the next stage.
        /// </summary>
        public virtual void EndStage()
        {
            for (int n = NextHoopToHit; n < NextHoopToHit + 3; ++n)
            {
                if (n > MaxHoopsPerStage) continue;
                var h = HoopAt(CurrentPath, CurrentStage, n);
                if (h != null && !h.IsInState("HoopDisappearing") && !h.IsInState("HoopInvisible")) h.GotoState("HoopDisappearing");
            }
            var hud = Hud;
            if (hud == null || !hud.bCountingDown || CurrentStage >= MaxStages)
            {
                LastPath = CurrentPath;
                int MaxHoopsInPath = MaxHoops[CurrentPath - 1];
                if (HoopsHit >= MaxHoopsInPath)
                {
                    hud?.StopCountdown();
                    PlayerHarry?.ClientMessage("Perfect");
                    HousePointsEarned = 20;
                    TriggerEvent("Perfect", this, null);
                    if (CurrentPath >= 2) CurrentPath = 1;
                    else ++CurrentPath;
                    GotoState("GamePass");
                }
                else if (HoopsHit >= (MaxHoopsInPath - MinHoopsToPass) * 2 / 3 + MinHoopsToPass)
                {
                    PlayerHarry?.ClientMessage("Excellent");
                    HousePointsEarned = 15;
                    TriggerEvent("Excellent", this, null);
                    GotoState("GamePass");
                }
                else if (HoopsHit >= (MaxHoopsInPath - MinHoopsToPass) * 1 / 3 + MinHoopsToPass)
                {
                    PlayerHarry?.ClientMessage("Good");
                    HousePointsEarned = 10;
                    TriggerEvent("Good", this, null);
                    GotoState("GamePass");
                }
                else if (HoopsHit >= MinHoopsToPass)
                {
                    PlayerHarry?.ClientMessage("Pass");
                    HousePointsEarned = 5;
                    TriggerEvent("Pass", this, null);
                    GotoState("GamePass");
                }
                else
                {
                    PlayerHarry?.ClientMessage("Redo");
                    GotoState("GameRedo");
                }
            }
            else
            {
                if (CurrentPath == 2) hud.fCountdownTime += TimeAddedEachStage_Path2[CurrentStage];
                else hud.fCountdownTime += TimeAddedEachStage[CurrentStage];
                ++CurrentStage;
                PlayerHarry?.ClientMessage("Going to Stage " + CurrentStage);
                StartStage();
            }
        }

        /// <summary>
        /// Tut2.BroomPracticeReferee.IsOkayToComment: past the third hoop and before the stage's last, 8 s after the last
        /// comment, more than 3 s left.
        /// </summary>
        public virtual bool IsOkayToComment()
            => NextHoopToHit > 3 && NextHoopToHit < HoopsInStage
               && Level.TimeSeconds > fTimeOfLastComment + fMinTimeBetweenComments
               && Hud != null && Hud.GetCountdown() > 3.0f;

        /// <summary>
        /// Tut2.BroomPracticeReferee.OnPlayerPossessed: Super; the play mode (Auto: replay = not in hub flow); a replay
        /// kills the beans and hides the wizard card; the matching intro cut scene ('ReplayIntro' or 'Intro').
        /// Not the original: no console in the simulation â€” Auto reads the league page's practice flag (M4.8 Â§4, M4.12).
        /// </summary>
        public override void OnPlayerPossessed()
        {
            base.OnPlayerPossessed();
            switch (PlayMode)
            {
                // Not the original (no console in the simulation, M4.8 §4): "not HPConsole.bInHubFlow" is read as the
                // book's Quidditch page having started the map (FEQuidMatchPage practice button → QuidLeague.PlayingQuidditch),
                // as QuidditchReferee.DecideLeagueMode does; the story flow leaves it false.
                case GamePlayMode.PM_Auto: bReplay = Quidditch.QuidLeague.Of(XLevel).PlayingQuidditch; break;
                case GamePlayMode.PM_InHubFlow: bReplay = false; break;
                case GamePlayMode.PM_MenuDirect: bReplay = true; break;
            }
            if (bReplay)
            {
                foreach (var b in AllActors<Jellybean>()) b.GotoState("DeadBean");
                foreach (var c in AllActors<WizzardCardIcon>())
                {
                    c.bHidden = true;
                    c.SetCollision(false, false, false);
                    c.bCollideWorld = false;
                }
            }
            if (bReplay) TriggerEvent("ReplayIntro", this, null);
            else TriggerEvent("Intro", this, null);
        }

        /// <summary>state Tut2.BroomPracticeReferee.GameIntro: the intro cut scene (the hoops of stage 1 shown for the demo).</summary>
        public partial class GameIntro
        {
            /// <summary>Tut2.BroomPracticeReferee.GameIntro.BeginState: path to start with, stage 1, show its hoops.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BroomPracticeReferee)a;
                self.CurrentPath = self.PathToStartWith;
                self.CurrentStage = 1;
                self.HoopsHit = 0;
                self.StartStage();
            }

            /// <summary>Tut2.BroomPracticeReferee.GameIntro.OnCutSceneEvent: the intro ended â€” the trial.</summary>
            public override void OnCutSceneEvent(GameReferee self, Name CutSceneTag) => self.GotoState("GameTrial");
        }

        /// <summary>state Tut2.BroomPracticeReferee.GameTrial: flying through the hoops against the clock.</summary>
        public partial class GameTrial
        {
            /// <summary>
            /// Tut2.BroomPracticeReferee.GameTrial.BeginState: whistle; stage 1 from the start; Harry starts slow (air speed
            /// 10, the rest as deceleration) looking for the first hoop; hints in 5 s; HUD counts, practice bar, countdown
            /// scaled to the banked maximum with the first stage's time.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BroomPracticeReferee)a;
                self.Hooch?.BlowWhistle();
                self.CurrentStage = 1;
                self.HoopsHit = 0;
                self.StartStage();
                var h = self.Harry;
                if (h != null)
                {
                    h.AirSpeed = 10f;
                    h.Deceleration = Int(h.AirSpeedNormal - h.AirSpeed);
                    h.SetLookForTarget(self.HoopAt(self.CurrentPath, self.CurrentStage, self.NextHoopToHit));
                }
                self.fTimeForNextPopup = self.Level.TimeSeconds + 5.0f;
                var hud = self.Hud;
                if (hud == null) return;
                hud.SetHoopCounts(self.HoopsHit, self.MaxHoops[self.CurrentPath - 1]);
                hud.SetHoopBarType(BroomHud.EHoopBarType.BT_Practice);
                hud.EnableHoopBarDraw(true);
                hud.EnableHoopCountDraw(true);
                if (self.CurrentPath == 2)
                {
                    hud.StartCountdown(self.fMaxBankedTime_Path2);
                    hud.fCountdownTime = self.TimeAddedEachStage_Path2[0];
                }
                else
                {
                    hud.StartCountdown(self.fMaxBankedTime);
                    hud.fCountdownTime = self.TimeAddedEachStage[0];
                }
            }

            /// <summary>Tut2.BroomPracticeReferee.GameTrial.EndState: stop looking; remove a hint popup.</summary>
            public override void EndState(Actor a)
            {
                var self = (BroomPracticeReferee)a;
                self.Harry?.SetLookForTarget(null);
                if (self.Harry?.myHUD is baseHud hud && hud.curPopup != null) hud.DestroyPopup();
            }

            /// <summary>
            /// Tut2.BroomPracticeReferee.GameTrial.Tick: the boost hint (5 s in, never boosted), then the brake hint (7 s
            /// later, never braked), each a 5 s popup; time out â†’ stop the countdown, end the stage.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BroomPracticeReferee)a;
                var h = self.Harry;
                var hud = h?.myHUD as baseHud;
                if (self.fTimeForNextPopup != -1.0f && self.Level.TimeSeconds > self.fTimeForNextPopup)
                {
                    if (h != null && !h.bHasEverBoosted && !self.bBoostHintShown)
                    {
                        ShowHint(hud, "ingame_help_18");
                        self.bBoostHintShown = true;
                        self.fTimeForNextPopup = self.Level.TimeSeconds + 7.0f;
                    }
                    else if (h != null && !h.bHasEverBraked && !self.bBrakeHintShown)
                    {
                        ShowHint(hud, "ingame_help_19");
                        self.bBrakeHintShown = true;
                        self.fTimeForNextPopup = -1f;
                    }
                    else self.fTimeForNextPopup = -1f;
                }
                if (self.Hud != null && self.Hud.GetCountdown() == 0f)
                {
                    self.Hud.StopCountdown();
                    self.EndStage();
                }
            }

            static void ShowHint(baseHud hud, string key)
            {
                if (hud == null) return;
                hud.ShowPopup(typeof(baseWarning));
                if (hud.curPopup is baseWarning w)
                {
                    w.DisplayText = key;
                    w.DisplayKey = key;     // Localize("all", key, "Pickup") when drawn
                    w.LifeSpan = 5f;
                }
            }

            /// <summary>
            /// Tut2.BroomPracticeReferee.GameTrial.OnTouchEvent: Harry through the hoop that is next: count it, its sound
            /// (by number, 15 for later ones), HUD count, the hoop vanishes; the stage ends after the last hoop, else Hooch
            /// may comment (straight and fast twice: Well Done; looking away: keep your eye on the hoop; jerky controls:
            /// gently; stage 4+: 10 % a random praise), the next hoop grows and the one three ahead appears. The secret
            /// trigger marks the secret found.
            /// </summary>
            public override void OnTouchEvent(GameReferee r, Pawn Subject, Actor Object)
            {
                var self = (BroomPracticeReferee)r;
                if (Subject != self.Harry || self.Harry == null)
                {
                    base.OnTouchEvent(r, Subject, Object);
                    return;
                }
                var Hoop = Object as BroomHoop;
                if (Hoop != null)
                {
                    if (Hoop.IsInState("HoopNextToHit"))
                    {
                        self.PlayerHarry?.ClientMessage("Hit Hoop " + Hoop.HoopNumber);
                        ++self.HoopsHit;
                        Hoop.PlaySound(self.HoopSounds[Hoop.HoopNumber <= 15 ? Hoop.HoopNumber : 15]);
                        self.Hud?.SetHoopCounts(self.HoopsHit, self.MaxHoops[self.CurrentPath - 1]);
                        Hoop.GotoState("HoopDisappearing");
                        bool bHoopWellDone = false;
                        ++self.NextHoopToHit;
                        if (self.NextHoopToHit > MaxHoopsPerStage) self.EndStage();
                        else
                        {
                            var NextHoop = self.HoopAt(self.CurrentPath, self.CurrentStage, self.NextHoopToHit);
                            if (NextHoop == null) self.EndStage();
                            else
                            {
                                var hooch = self.Hooch;
                                if (self.IsOkayToComment() && hooch != null)
                                {
                                    var h = self.Harry;
                                    float fInLine = Dot(ToVector(h.Rotation), ToVector(Hoop.Rotation));
                                    if (fInLine > 0.98f && VSize(h.Velocity) > h.AirSpeedNormal)
                                    {
                                        if (self.bLastHoopWellDone && hooch.SayComment(BroomHooch.HoochComment.HC_WellDone))
                                            self.fTimeOfLastComment = self.Level.TimeSeconds;
                                        bHoopWellDone = true;
                                    }
                                    else if (fInLine <= 0.0f)
                                    {
                                        if (hooch.SayComment(BroomHooch.HoochComment.HC_KeepEyeOnHoop)) self.fTimeOfLastComment = self.Level.TimeSeconds;
                                    }
                                    else if (h.GetReversalsPerSecond() > 2.0f)
                                    {
                                        if (hooch.SayComment(BroomHooch.HoochComment.HC_Gently)) self.fTimeOfLastComment = self.Level.TimeSeconds;
                                    }
                                    else if (self.CurrentStage >= 4)
                                    {
                                        if (self.FRand() < 0.1f)
                                        {
                                            if (hooch.SayComment(BroomHooch.HoochComment.HC_NaturalTalent)) self.fTimeOfLastComment = self.Level.TimeSeconds;
                                            else if (hooch.SayComment(BroomHooch.HoochComment.HC_BonusPoints)) self.fTimeOfLastComment = self.Level.TimeSeconds;
                                        }
                                    }
                                }
                                NextHoop.GotoState("HoopNextToHit");
                                self.Harry.SetLookForTarget(NextHoop);
                                int HoopNumber = Hoop.HoopNumber + 3;
                                if (HoopNumber <= MaxHoopsPerStage) self.HoopAt(self.CurrentPath, self.CurrentStage, HoopNumber)?.GotoState("HoopAppearing");
                            }
                        }
                        self.bLastHoopWellDone = bHoopWellDone;
                    }
                    else if (!Hoop.bHidden) self.PlayerHarry?.ClientMessage("Touched Hoop " + Hoop.HoopNumber);
                }
                else if (Object != null && Object.Tag == "BroomSecretTrigger")
                {
                    if (!self.bSecretFound)
                    {
                        self.bSecretFound = true;
                        self.PlayerHarry?.ClientMessage("Found Secret!");
                    }
                }
                else self.PlayerHarry?.ClientMessage("Touched " + Object?.Tag);
            }

            /// <summary>Tut2.BroomPracticeReferee.GameTrial.OnHitEvent: Harry bumping into things â€” "watch yourself" when safe.</summary>
            public override void OnHitEvent(GameReferee r, Pawn Subject)
            {
                var self = (BroomPracticeReferee)r;
                if (Subject == self.Harry)
                {
                    if (self.IsOkayToComment() && self.Hooch != null && self.Hooch.SayComment(BroomHooch.HoochComment.HC_WatchYourself))
                        self.fTimeOfLastComment = self.Level.TimeSeconds;
                }
                else base.OnHitEvent(r, Subject);
            }
        }

        /// <summary>state Tut2.BroomPracticeReferee.GameRedo: the fail cut scene, then the trial again.</summary>
        public partial class GameRedo
        {
            public override void BeginState(Actor a) => a.TriggerEvent("Redo", a, null);
            public override void OnCutSceneEvent(GameReferee self, Name CutSceneTag) => self.GotoState("GameTrial");
        }

        /// <summary>state Tut2.BroomPracticeReferee.GamePass: one of the success cut scenes.</summary>
        public partial class GamePass
        {
            /// <summary>Tut2.BroomPracticeReferee.GamePass.BeginState: unlock the broom practice in the Quidditch menu (hub flow).</summary>
            public override void BeginState(Actor a)
            {
                var self = (BroomPracticeReferee)a;
                if (!self.bReplay) self.UnlockQuidditch("Broom");
            }

            /// <summary>
            /// Tut2.BroomPracticeReferee.GamePass.OnCutSceneEvent: house points; HUD bar and count off; then the secret
            /// scene, the replay scene or the exit.
            /// </summary>
            public override void OnCutSceneEvent(GameReferee r, Name CutSceneTag)
            {
                var self = (BroomPracticeReferee)r;
                self.Harry?.AddHousePoints(self.HousePointsEarned);
                self.Hud?.EnableHoopBarDraw(false);
                self.Hud?.EnableHoopCountDraw(false);
                if (self.bSecretFound && !self.bPlayedSecretScene) self.GotoState("GameSecret");
                else if (self.bReplay) self.GotoState("GameReplay");
                else self.GotoState("GameExit");
            }
        }

        /// <summary>state Tut2.BroomPracticeReferee.GameSecret: the found-the-secret-area cut scene.</summary>
        public partial class GameSecret
        {
            public override void BeginState(Actor a) => a.TriggerEvent("SecretArea", a, null);

            public override void OnCutSceneEvent(GameReferee r, Name CutSceneTag)
            {
                var self = (BroomPracticeReferee)r;
                self.bPlayedSecretScene = true;
                if (self.bReplay) self.GotoState("GameReplay");
                else self.GotoState("GameExit");
            }
        }

        /// <summary>state Tut2.BroomPracticeReferee.GameReplay: the replay cut scene ('ReplayAltPath' after a path switch).</summary>
        public partial class GameReplay
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomPracticeReferee)a;
                if (self.CurrentPath != self.LastPath) self.TriggerEvent("ReplayAltPath", self, null);
                else self.TriggerEvent("Replay", self, null);
            }

            public override void OnCutSceneEvent(GameReferee self, Name CutSceneTag) => self.GotoState("GameTrial");
        }

        /// <summary>state Tut2.BroomPracticeReferee.GameExit: the exit cut scene, then Lev_Tut3.</summary>
        public partial class GameExit
        {
            public override void BeginState(Actor a) => a.TriggerEvent("Exit", a, null);

            /// <summary>Tut2.BroomPracticeReferee.GameExit.OnCutSceneEvent: HPConsole.ChangeLevel("Lev_Tut3.unr", true).</summary>
            public override void OnCutSceneEvent(GameReferee self, Name CutSceneTag) => Hp1LevelFlow.ChangeLevel(self, "Lev_Tut3.unr", true);
        }
    }

    /// <summary>Hand port of Tut2.BroomHooch (work/hp1/src/Tut2/BroomHooch.uc): Madam Hooch hovering, her comments and whistle.</summary>
    public partial class BroomHooch
    {
        /// <summary>Tut2.BroomHooch.PostBeginPlay: Super; flying physics, Hover; find BroomHarry.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetPhysics(EPhysics.PHYS_Flying);
            LoopAnim("Hover");
            Harry = null;
            foreach (var h in AllActors<BroomHarry>()) { Harry = h; break; }
        }

        /// <summary>
        /// Tut2.BroomHooch.SayComment: a comment not said yet (or repeatable after 60 s, or forced) is looked up through the
        /// narrator and played on SLOT_Talk (radius 10000); true when said.
        /// </summary>
        public virtual bool SayComment(HoochComment eComment, bool bEvenIfSaidBefore = default)
        {
            if (eComment == HoochComment.HC_None) return false;
            int i = (int)eComment;
            bool bSaid = false;
            if (bEvenIfSaidBefore || !Comments[i].bHasBeenSaid
                || (Comments[i].bRepeatable && Level.TimeSeconds > Comments[i].fTimeLastSaid + fMinTimeBeforeCommentRepeat))
            {
                if (Comments[i].DlgSound.IsNone && Harry?.theNarrator != null)
                    Harry.theNarrator.FindDialog(Comments[i].DlgName, ref Comments[i].DlgSound, ref Comments[i].DlgText);
                if (!Comments[i].DlgSound.IsNone)
                {
                    PlaySound(Comments[i].DlgSound, Hp1Slot.Talk, null, false, 10000.0f);
                    bSaid = true;
                    Comments[i].bHasBeenSaid = true;
                    Comments[i].fTimeLastSaid = Level.TimeSeconds;
                }
            }
            return bSaid;
        }

        /// <summary>Tut2.BroomHooch.BlowWhistle: the short whistle (SLOT_Interact, radius 10000).</summary>
        public virtual void BlowWhistle() => PlaySound("HPSounds.Quidditch_sfx.Q_Whistle_Short", Hp1Slot.Interact, null, false, 10000.0f);
    }
}

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.BroomHoop (work/hp1/src/HProps/BroomHoop.uc): a hoop drawn by its particles (the mesh only in
    /// the editor); states invisible â†’ appearing â†’ visible â†’ next-to-hit (grown, glow pulsing) â†’ disappearing.
    /// </summary>
    public partial class BroomHoop
    {
        /// <summary>HProps.BroomHoop.PostBeginPlay: Super; no mesh drawn; start invisible; bob; remember the particle rate.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            DrawType = EDrawType.DT_None;
            InitialState = "HoopInvisible";
            if (bBobbing && !bDoBob) startBobbing();
            if (attachedParticleFX != null) fOriginalParticlesPerSec = attachedParticleFX.ParticlesPerSec.Base;
        }

        /// <summary>HProps.BroomHoop.changeAttachedParticleFX: Super; new full rate; small rate while visible/appearing.</summary>
        public override void changeAttachedParticleFX(Type newFX)
        {
            base.changeAttachedParticleFX(newFX);
            if (attachedParticleFX != null)
            {
                fOriginalParticlesPerSec = attachedParticleFX.ParticlesPerSec.Base;
                if (IsInState("HoopVisible") || IsInState("HoopAppearing")) attachedParticleFX.ParticlesPerSec.Base = fSmallParticlesPerSec;
            }
        }

        void Emit(bool on, float rate)
        {
            if (attachedParticleFX == null) return;
            attachedParticleFX.EnableEmission(on);
            if (on) attachedParticleFX.ParticlesPerSec.Base = rate;
        }

        /// <summary>state HProps.BroomHoop.HoopInvisible: hidden, no particles, Hold1.</summary>
        public partial class HoopInvisible
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = true;
                self.attachedParticleFX?.EnableEmission(false);
                self.PlayAnim("Hold1", 1f, 0.0f);
            }
        }

        /// <summary>state HProps.BroomHoop.HoopAppearing: shown at stand-by size (small particle rate).</summary>
        public partial class HoopAppearing
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = false;
                self.Emit(true, fSmallParticlesPerSec);
                self.DrawScale = self.PlayScale;
                self.ScaleGlow = 1.0f;
                self.PlayAnim("Hold1", 1f, 0.0f);
                if (self.bBobbing && !self.bDoBob) self.startBobbing();
            }

            public override void AnimEnd(Actor a)
            {
                a.GotoState("HoopVisible");
                a.LoopAnim("Hold1");
            }
        }

        /// <summary>state HProps.BroomHoop.HoopVisible: stand-by size.</summary>
        public partial class HoopVisible
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = false;
                self.Emit(true, fSmallParticlesPerSec);
                self.DrawScale = self.PlayScale;
                self.ScaleGlow = 1.0f;
                if (self.bBobbing && !self.bDoBob) self.startBobbing();
            }
        }

        /// <summary>state HProps.BroomHoop.HoopNextToHit: full size, Grow2 then Hold3, glow pulsing 0.2..3.</summary>
        public partial class HoopNextToHit
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = false;
                self.Emit(true, self.fOriginalParticlesPerSec);
                self.DrawScale = self.PlayScale;
                self.ScaleGlow = 1.0f;
                self.PlayAnim("Grow2", 1f, 1.0f);
                self.bPulseUp = true;
                if (self.bBobbing && !self.bDoBob) self.startBobbing();
            }

            public override void AnimEnd(Actor a) => a.LoopAnim("Hold3");

            public override void Tick(Actor a, float DeltaTime)
            {
                base.Tick(a, DeltaTime);
                var self = (BroomHoop)a;
                if (self.bPulseUp)
                {
                    self.ScaleGlow += 20.0f * DeltaTime;
                    if (self.ScaleGlow >= 3.0f)
                    {
                        self.ScaleGlow = 5.2f;
                        self.bPulseUp = false;
                    }
                }
                else
                {
                    self.ScaleGlow -= 20.0f * DeltaTime;
                    if (self.ScaleGlow < 0.2f)
                    {
                        self.ScaleGlow = 0.2f;
                        self.bPulseUp = true;
                    }
                }
            }
        }

        /// <summary>state HProps.BroomHoop.HoopDisappearing: Die animation, glow fades out in 0.7 s, then invisible.</summary>
        public partial class HoopDisappearing
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = false;
                self.Emit(true, self.fOriginalParticlesPerSec);
                self.PlayAnim("Die");
                self.fGlowOutRate = self.ScaleGlow / 0.7f;
            }

            public override void AnimEnd(Actor a) { }

            public override void Tick(Actor a, float DeltaTime)
            {
                base.Tick(a, DeltaTime);
                var self = (BroomHoop)a;
                self.ScaleGlow -= self.fGlowOutRate * DeltaTime;
                if (self.ScaleGlow <= 0.0f)
                {
                    self.ScaleGlow = 0.0f;
                    self.GotoState("HoopInvisible");
                }
            }
        }
    }

    /// <summary>HProps.BroomHoopStage1..5.PreBeginPlay: Super; the stage's training-hoop skin (HP_BroomTraining.TrainingHoop.BTStageN) and stage.</summary>
    public partial class BroomHoopStage1 { public override void Global_PreBeginPlay() { base.Global_PreBeginPlay(); Skin = "HP_BroomTraining.TrainingHoop.BTStage1"; Stage = 1; } }
    /// <summary>HProps.BroomHoopStage2.PreBeginPlay.</summary>
    public partial class BroomHoopStage2 { public override void Global_PreBeginPlay() { base.Global_PreBeginPlay(); Skin = "HP_BroomTraining.TrainingHoop.BTStage2"; Stage = 2; } }
    /// <summary>HProps.BroomHoopStage3.PreBeginPlay.</summary>
    public partial class BroomHoopStage3 { public override void Global_PreBeginPlay() { base.Global_PreBeginPlay(); Skin = "HP_BroomTraining.TrainingHoop.BTStage3"; Stage = 3; } }
    /// <summary>HProps.BroomHoopStage4.PreBeginPlay.</summary>
    public partial class BroomHoopStage4 { public override void Global_PreBeginPlay() { base.Global_PreBeginPlay(); Skin = "HP_BroomTraining.TrainingHoop.BTStage4"; Stage = 4; } }
    /// <summary>HProps.BroomHoopStage5.PreBeginPlay.</summary>
    public partial class BroomHoopStage5 { public override void Global_PreBeginPlay() { base.Global_PreBeginPlay(); Skin = "HP_BroomTraining.TrainingHoop.BTStage5"; Stage = 5; } }
}
