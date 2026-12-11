using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

// hp3content4: Buckbeak's flight course in Care of Magical Creatures (HP3_COMC) — HGame.HippoFlyGame (the game manager:
// track start, ring score, end, tally), HGame.HippoRing (the rings, turned on by their path manager's event, touched by
// the flying hero), HGame.HippoRingEmitter (the ring effect), HGame.HudItemCountdown and HGame.HPAction_StartCountdown
// (the 3-2-1 countdown a cut scene starts), HGame.HudItemHippoRing / HudItemHippoScore (the HUD's game manager).
// Not ported (labelled): the track menu (HippoFlyGame.Menu → OpenMenu: the GUI page HGame.HPPageHippoFlyMenu, H3.9 front
// end — the non-tutorial game of later visits waits in Menu), the persistent store (Save/RestorePersistentData: the
// stats of a run are kept on the actor only), the sounds (HippoRing.PlayHit's hitSounds, the countdown/glow sounds), the
// ring emitter's particle colour/radius (presentation; the emitter actor is spawned and killed as in the original),
// the HUD items' textures and text layout (presentation: Unity reads GameManager scores).
namespace HP.Game.HP3.HGame
{
    public partial class HippoFlyGame
    {
        /// <summary>HippoFlyGame.PostPersistentDataRestored: in the current game state → EnterLevel. The simulation calls
        /// it with the other restored actors (CutFactory.SendPlayerStartEvent, labelled there).</summary>
        public virtual void PostPersistentDataRestored()
        {
            if (!bInCurrentGameState) return;
            GotoState("EnterLevel");
        }

        public virtual Name GetLevelExitEventName() => LevelExitEvent;
        public virtual int GetGameScore() => CurGame.Score;
        public virtual int GetGamePar() => PassScore[CurGame.Track];
        public virtual int GetTotalScore() => CurGame.TotalScore;
        public virtual int GetCurTrack() => CurGame.Initialized ? CurGame.Track : -1;
        public virtual int GetTutorialPaused() => bTutorialPaused ? 1 : 0;
        public virtual bool Global_IsActive() => false;
        public virtual void StartTimer() { }
        public virtual void ClosePopup() { }
        public virtual void Global_AddScore(float ScoreToAdd) { }

        /// <summary>HippoFlyGame.GetStatsForMenu.</summary>
        public virtual void GetStatsForMenu(int TrackNumber, ref int HighScore, ref int LastScore, ref int Passed)
        {
            HighScore = 0; LastScore = 0; Passed = 0;
            if (AllTracksUnlocked) Passed = 1;
            if (TrackNumber >= Stats.Count) return;
            HighScore = Stats[TrackNumber].HighScore;
            LastScore = (int)Stats[TrackNumber].LastScore;
            if (HighScore >= PassScore[TrackNumber]) Passed = 1;
        }

        /// <summary>HippoFlyGame.SetStats: the track's last and high score (a new entry when it is the next track).</summary>
        public virtual void SetStats(int TrackNumber, int Score)
        {
            if (TrackNumber == Stats.Count)
            {
                var s = new StatsStruct { LastScore = Score };
                if (Score > s.HighScore) s.HighScore = Score;
                Stats.Add(s);
            }
            else if (TrackNumber < Stats.Count)
            {
                var s = Stats[TrackNumber];
                s.LastScore = Score;
                if (Score > s.HighScore) s.HighScore = Score;
                Stats[TrackNumber] = s;
            }
        }

        /// <summary>HippoFlyGame.OpenMenu: hide the HUD and open HGame.HPPageHippoFlyMenu (H3.26: the page's model,
        /// HippoFlyMenu.cs).</summary>
        public virtual void OpenMenu()
        {
            var hc = Hp3Game.GetHeroController(XLevel);
            Hp3Game.HudOf(hc)?.SetHideHUD(true);
            OpenTrackMenu();
        }

        /// <summary>HippoFlyGame.PlayTrack (global): the ring and score HUD items fade out; InitTrack.</summary>
        public virtual void Global_PlayTrack(int TrackNumber)
        {
            var hud = Hp3Game.HudOf(Hp3Game.GetHeroController(XLevel));
            hud?.FadeHudItemOut(9);
            hud?.FadeHudItemOut(14);
            InitTrack(TrackNumber);
        }

        /// <summary>HippoFlyGame.InitTrack: the run starts (scores 0, not won, the card already won when the track's high
        /// score passed); the track's event (its PathManager: the rings turn on); WaitingForMiniGameStart.</summary>
        public virtual void InitTrack(int TrackNumber)
        {
            CurGame.Track = TrackNumber;
            CurGame.TotalScore = 0;
            CurGame.Score = 0;
            CurGame.Initialized = true;
            PlayerWon = false;
            PlayerHasCard = false;
            if (TrackNumber < Stats.Count && Stats[TrackNumber].HighScore >= PassScore[TrackNumber]) PlayerHasCard = true;
            if (!TrackEvent[TrackNumber].IsNone) TriggerEvent(TrackEvent[TrackNumber], this, null);
            GotoState("WaitingForMiniGameStart");
        }

        /// <summary>HippoFlyGame.FormatTime: [h:]mm:ss.</summary>
        public virtual string FormatTime(int Seconds)
        {
            string Time = "";
            if (Seconds > 3600) { int Hours = Seconds / 3600; Seconds -= Hours * 3600; Time = Hours + ":"; }
            int Minutes = Seconds / 60;
            Seconds -= Minutes * 60;
            Time += (Minutes >= 10 ? Minutes.ToString() : "0" + Minutes) + ":";
            Time += Seconds >= 10 ? Seconds.ToString() : "0" + Seconds;
            return Time;
        }

        KWHud Hud => Hp3Game.HudOf(Hp3Game.GetHeroController(XLevel));

        void TriggerTrackEvent()
        {
            if (!TrackEvent[CurGame.Track].IsNone) TriggerEvent(TrackEvent[CurGame.Track], this, null);
        }

        public partial class EnterLevel
        {
            public override bool IsActive(HippoFlyGame self) => true;
            public override void BeginState(Actor self) { }

            /// <summary>EnterLevel.SetUpEscKey: the hero controller's game menu becomes the flight's pause page.</summary>
            public override void SetUpEscKey(HippoFlyGame self)
            {
                var P = self.Level.PlayerHeroActor?.Controller as KWHeroController ?? Hp3Game.GetHeroController(self.XLevel);
                if (P != null) P.strGameMenu = "HGame.HPPageHippoFlyPause";
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>EnterLevel code: Sleep(0.001); not initialised; the pause page; tutorial → bCOMCTutorial and track 0,
            /// else the menu.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (HippoFlyGame)a;
                switch (pc)
                {
                    case 0: self.Sleep(0.001f); return 1;
                    case 1:
                        {
                            self.CurGame.Initialized = false;
                            self.SetUpEscKey();
                            var hc = Hp3Game.GetHeroController(self.XLevel) as HPHeroController;
                            if (self.bTutorialMode)
                            {
                                if (hc != null) hc.bCOMCTutorial = true;
                                self.InitTrack(0);
                            }
                            else
                            {
                                if (hc != null) hc.bCOMCTutorial = false;
                                self.GotoState("Menu");
                            }
                            return Stop;
                        }
                }
                return Stop;
            }
        }

        public partial class Menu
        {
            public override bool IsActive(HippoFlyGame self) => true;
            public override void BeginState(Actor a)
            {
                var self = (HippoFlyGame)a;
                if (!self.bTutorialMode && Hp3Game.GetHeroController(self.XLevel) is HPHeroController hc) hc.bDisableResumeBtn = true;
                self.OpenMenu();
            }
            public override void EndState(Actor a)
            {
                var self = (HippoFlyGame)a;
                self.Hud?.SetHideHUD(false);
                if (Hp3Game.GetHeroController(self.XLevel) is HPHeroController hc) hc.bDisableResumeBtn = false;
            }
        }

        public partial class WaitingForMiniGameStart
        {
            public override bool IsActive(HippoFlyGame self) => true;

            public override void PlayTrack(HippoFlyGame self, int TrackNumber)
            {
                self.TriggerTrackEvent();
                self.Global_PlayTrack(TrackNumber);
            }

            /// <summary>WaitingForMiniGameStart.BeginState: the ring, score and countdown HUD items get this game manager;
            /// the intro event (the full one the first time, the abbreviated one after).</summary>
            public override void BeginState(Actor a)
            {
                var self = (HippoFlyGame)a;
                foreach (var hr in self.AllActors<HudItemHippoRing>()) hr.GameManager = self;
                foreach (var hs in self.AllActors<HudItemHippoScore>()) hs.GameManager = self;
                foreach (var hd in self.AllActors<HudItemCountdown>()) hd.GameManager = self;
                if (self.IntroEvent0Done) self.TriggerEvent(self.IntroEvent[1], self, null);
                else
                {
                    self.TriggerEvent(self.IntroEvent[0], self, null);
                    self.IntroEvent0Done = true;
                }
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("PlayingMiniGame");
        }

        public partial class PlayingMiniGame
        {
            public override bool IsActive(HippoFlyGame self) => true;

            public override void PlayTrack(HippoFlyGame self, int TrackNumber)
            {
                self.TriggerTrackEvent();
                self.Global_PlayTrack(TrackNumber);
            }

            public override void BeginState(Actor a) { var self = (HippoFlyGame)a; self.fTimeOfLastScoreDialogHarry = self.Level.TimeSeconds; }

            /// <summary>PlayingMiniGame.AddScore: PointValuePerRing per ring (the ring's own value is not used); now and
            /// then (every fTimeBetweenScoreDialogHarry s at most, half the time) one of Harry's flight lines from the hero.</summary>
            public override void AddScore(HippoFlyGame self, float ScoreToAdd)
            {
                self.CurGame.Score += self.PointValuePerRing;
                if (self.Level.TimeSeconds - self.fTimeOfLastScoreDialogHarry > self.fTimeBetweenScoreDialogHarry && self.FRand() > 0.5f)
                {
                    (self.Level.PlayerHeroActor as KWPawn)?.DeliverRandomDialog(self.DialogsForScoringHarry, true);
                    self.fTimeOfLastScoreDialogHarry = self.Level.TimeSeconds;
                }
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("EndMiniGame");
        }

        public partial class EndMiniGame
        {
            public override bool IsActive(HippoFlyGame self) => true;

            public override void DisableEscKey(HippoFlyGame self)
            {
                var P = self.Level.PlayerHeroActor?.Controller as KWHeroController ?? Hp3Game.GetHeroController(self.XLevel);
                if (P != null) P.strGameMenu = "";
            }

            /// <summary>EndMiniGame.BeginState: the track's event again (its path manager turns the rings off); won when the
            /// score reaches the track's pass score → the card event (or the second-win one), else the lose event; stats.</summary>
            public override void BeginState(Actor a)
            {
                var self = (HippoFlyGame)a;
                self.TriggerTrackEvent();
                float newScore = self.CurGame.Score;
                if (newScore >= self.PassScore[self.CurGame.Track]) self.PlayerWon = true;
                Name EventToSend = self.PlayerWon ? (self.PlayerHasCard ? self.SecondWinEvent : self.CardWinEvent[self.CurGame.Track]) : self.LoseEvent;
                self.SetStats(self.CurGame.Track, (int)newScore);
                if (!EventToSend.IsNone) self.TriggerEvent(EventToSend, self, null);
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("PreTally");
        }

        public partial class PreTally
        {
            public override bool IsActive(HippoFlyGame self) => true;

            public override void PlayTrack(HippoFlyGame self, int TrackNumber)
            {
                self.Hud?.FadeHudItemOut(14);
                self.Global_PlayTrack(TrackNumber);
            }

            /// <summary>PreTally.BeginState: no cut borders, the score panel in; the run's score added to the total.</summary>
            public override void BeginState(Actor a)
            {
                var self = (HippoFlyGame)a;
                self.Hud?.ShowCutBorders(false);
                self.Hud?.FadeHudItemIn(14);
                if (self.CurGame.Score > 0) self.CurGame.TotalScore += self.CurGame.Score;
            }

            public override void EndState(Actor a) => ((HippoFlyGame)a).Hud?.FadeHudItemOut(9);

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("PostTally");
        }

        public partial class PostTally
        {
            public override bool IsActive(HippoFlyGame self) => true;

            public override void PlayTrack(HippoFlyGame self, int TrackNumber)
            {
                self.Hud?.ShowCutBorders(false);
                self.Global_PlayTrack(TrackNumber);
            }

            public override void BeginState(Actor a)
            {
                var self = (HippoFlyGame)a;
                self.Hud?.FadeHudItemOut(14);
                self.Hud?.ShowCutBorders(true);
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("EnterLevel");
        }
    }

    public partial class HippoRing
    {
        /// <summary>HippoRing.PostBeginPlay: Setup (the axes); the start location.</summary>
        public override void Global_PostBeginPlay()
        {
            Setup();
            vStartLoc = Location;
        }

        public virtual void Setup() => UScript.GetAxes(Rotation, out X, out Y, out Z);

        /// <summary>HippoRing.PlayHit: the hit effect spawned on the hero (the hit sounds: not played, labelled).</summary>
        public virtual void PlayHit()
        {
            if (HitFXClass != null) Spawn(HitFXClass, Level.PlayerHeroActor);
        }

        /// <summary>HippoRing.DoHippoTouch: the flyer's speed boost, every flight game's AddScore, the hit, off, inactive.</summary>
        public virtual void DoHippoTouch(AviforPawn Other)
        {
            Other?.BoostSpeed(boostAmount);
            foreach (var H in AllActors<HippoFlyGame>()) H.AddScore(iPointValue);
            PlayHit();
            TurnOff();
            GotoState("StateInactive");
        }

        /// <summary>HippoRing.OnEvent: one of its path managers' tags turns it on for that path.</summary>
        public virtual void Global_OnEvent(Name inEvent)
        {
            for (int i = 0; i < 6; i++)
                if (inEvent == PathManagerTags[i] && !PathManagerTags[i].IsNone) TurnOn(PathManagerTags[i]);
        }

        /// <summary>HippoRing.TurnOn: the ring effect (re)spawned with the bob, radius and colours; touchable; StateActive.</summary>
        public virtual void TurnOn(Name NewPathName)
        {
            CurrentPathTag = NewPathName;
            if (ringFX != null) ringFX.Destroy();
            ringFX = Spawn(ringFXClass, this, default, Location) as HippoRingEmitter;
            if (ringFX != null)
            {
                ringFX.fBobHeight = fBobHeight;
                ringFX.fBobSpeed = fBobSpeed;
                if (fBobHeight <= 0f || fBobSpeed <= 0f) ringFX.Disable("Tick");
                ringFX.SetRadius(CollisionWidth);
                ringFX.SetColor(ringColorStart, ringColorEnd);
            }
            fTimeHit = Level.TimeSeconds + FRand() * 1000f;
            SetCollision(true, false, false);
            GotoState("StateActive");
        }

        /// <summary>HippoRing.TurnOff: the effect killed, not touchable.</summary>
        public virtual void TurnOff()
        {
            ringFX?.Kill();
            SetCollision(false, false, false);
        }

        public override void Global_Touch(Actor Other) { }

        public partial class StateInactive
        {
            /// <summary>StateInactive.OnEvent: its path's event again (the path turned off) → no state.</summary>
            public override void OnEvent(HippoRing self, Name inEvent)
            {
                if (inEvent == self.CurrentPathTag) self.GotoState(Name.None);
            }
        }

        public partial class StateActive
        {
            public override void BeginState(Actor self) => ((HippoRing)self).done = false;
            public override void EndState(Actor a) { var self = (HippoRing)a; self.TurnOff(); self.done = true; }

            /// <summary>StateActive.Touch: the hero (the flying AviforPawn while it is Level.PlayerHeroActor) scores it.</summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (HippoRing)a;
                if (Other == self.Level.PlayerHeroActor) self.DoHippoTouch(Other as AviforPawn);
            }

            /// <summary>StateActive extends StateInactive: its OnEvent (the path's event again → off).</summary>
            public override void OnEvent(HippoRing self, Name inEvent)
            {
                if (inEvent == self.CurrentPathTag) self.GotoState(Name.None);
            }
        }
    }

    public partial class HippoRingEmitter
    {
        /// <summary>HippoRingEmitter.Setup: (SetAllActive(false): particles, presentation) the touching pawns, the start.</summary>
        public override void Setup()
        {
            foreach (var t in (Actor[])Touching.Clone()) if (t is KWPawn A) Touch(A);
            vStartLoc = Location;
        }

        public override void Global_Tick(float DeltaTime) { ReTriggerDelay -= DeltaTime; }

        /// <summary>HippoRingEmitter.Touch: the hero or a flyer → re-trigger delay, hit time, Active (particles: presentation).</summary>
        public override void Global_Touch(Actor Other)
        {
            if (Other == Level.PlayerHeroActor || Other is AviforPawn)
            {
                ReTriggerDelay = 0.5f;
                fTimeHit = Level.TimeSeconds + FRand() * 1000f;
                GotoState("Active");
            }
        }

        /// <summary>HippoRingEmitter.UnTouch (the original's condition needs the hero to be an AviforPawn).</summary>
        public override void Global_UnTouch(Actor Other)
        {
            if (Other == Level.PlayerHeroActor && Other is AviforPawn)
            {
                ReTriggerDelay = 0.5f;
                GotoState(Name.None);
            }
        }

        /// <summary>HippoRingEmitter.SetColor: the particle colour scale (presentation: not ported).</summary>
        public virtual void SetColor(HP.Game.HP3.Core.Object.Color Start, HP.Game.HP3.Core.Object.Color End) { }

        /// <summary>HippoRingEmitter.SetRadius: the first radius is remembered (the particle start radius: presentation).</summary>
        public virtual void SetRadius(float Radius) { if (defRadius <= 0f) defRadius = Radius; }
    }

    public partial class HippoRingStartEmitter
    {
        /// <summary>HippoRingStartEmitter.SetColor: keeps its own colours.</summary>
        public override void SetColor(HP.Game.HP3.Core.Object.Color Start, HP.Game.HP3.Core.Object.Color End) { }

        public partial class Active
        {
            /// <summary>HippoRingStartEmitter.Active.Tick: Global.Tick.</summary>
            public override void Tick(Actor self, float dtime) => ((HippoRingStartEmitter)self).Global_Tick(dtime);
        }
    }

    public partial class HudItemHippoRing
    {
        public override void Global_PreBeginPlay() { LastCanvasSizeX = -1; }   // textureIcon Hoop_HUD: presentation
        public override int GetCount() => 0;
    }

    public partial class HudItemHippoScore
    {
        public override void Global_PreBeginPlay() { }   // Score_HUD texture, localized texts: presentation
        public override int GetCount() => 0;
    }

    public partial class HudItemCountdown
    {
        public override void Global_PreBeginPlay() { LastCanvasSizeX = -1; }   // the 3/2/1, glow and timer textures: presentation

        /// <summary>HudItemCountdown.StartCountdown: timer 0 (HUD timer of Time s at the end) or 1 (the flight's ring
        /// counter); all three icons off; the item fades in (its FadeIn's EndState starts DoCountdown).</summary>
        public virtual void StartCountdown(int timerID, float Time)
        {
            if (timerID < 0 || timerID > 1) return;
            for (int i = 0; i < 3; i++) Icon[i].CurFrame = 0;
            HudTimerID = timerID;
            HudTimerTime = Time;
            Hp3Game.HudOf(Hp3Game.GetHeroController(XLevel))?.FadeHudItem(16);
        }

        public new partial class FadeIn
        {
            /// <summary>HudItemCountdown.FadeIn.EndState: DoCountdown (pre-empts the fade's next state); Super.EndState.</summary>
            public override void EndState(Actor self) { self.GotoState("DoCountdown"); }
        }

        public partial class DoCountdown
        {
            public override void BeginState(Actor a)
            {
                var self = (HudItemCountdown)a;
                self.CurImage = 0;
                self.SetTimer(0.5f, false);
            }

            /// <summary>DoCountdown.Timer: the next of the three icons lights every 1.2 s with the hero's PlayFX(CountSound) (H3.CHK
            /// round 3: was left out; FxRandom picks, labelled);
            /// after the third, the HUD timer (type 0) or the ring counter and the game manager's StartTimer (type 1); DoGlow.</summary>
            public override void Timer(Actor a)
            {
                var self = (HudItemCountdown)a;
                for (int i = 0; i < 3; i++) self.Icon[i].CurFrame = 0;
                if (self.CurImage < 3)
                {
                    self.Icon[self.CurImage].CurFrame = 1;
                    self.CurImage++;
                    self.SetTimer(1.2f, false);
                    Hp3Game.PlayFXSoundFx(self.Level?.PlayerHeroActor, self.CountSound, 121);
                    return;
                }
                var hc = Hp3Game.GetHeroController(self.XLevel);
                var hud = Hp3Game.HudOf(hc);
                if (self.HudTimerID == 0) hud?.SetHudTimer(hc, self.HudTimerTime, false);
                else
                {
                    hud?.FadeHudItemIn(9);
                    self.GameManager?.StartTimer();
                }
                self.GotoState("DoGlow");
            }
        }

        public partial class DoGlow
        {
            public override void BeginState(Actor a)
            {
                var self = (HudItemCountdown)a;
                self.GlowIncrease = true;
                self.GlowFrame = 0;
                self.SetTimer(0.05f, false);
                self.PlaySound(self.GlowSound, SoundSlot.Misc, 256f, false, 400f);   // H3.CHK round 3: PlaySound(GlowSound, 256, 400) (was left out)
            }

            /// <summary>DoGlow.Timer: the glow frames up (0.02 s) to 4, held 0.2 s, back down (0.12 s), then Idle.</summary>
            public override void Timer(Actor a)
            {
                var self = (HudItemCountdown)a;
                if (self.GlowIncrease)
                {
                    self.GlowFrame++;
                    self.SetTimer(0.02f, false);
                    if (self.GlowFrame == 4) { self.GlowIncrease = false; self.SetTimer(0.2f, false); }
                }
                else
                {
                    self.GlowFrame--;
                    if (self.GlowFrame < 0) { self.GotoState("Idle"); return; }
                    self.SetTimer(0.12f, false);
                }
            }
        }
    }

    public partial class HPAction_StartCountdown
    {
        /// <summary>HPAction_StartCountdown.InitActionFor: the first player controller's HUD countdown (HudItems[16]); never blocks.</summary>
        public override bool InitActionFor(KWCutController C)
        {
            foreach (var CP in C.AllActors<PlayerController>())
            {
                (Hp3Game.HudOf(CP)?.Item(16) as HudItemCountdown)?.StartCountdown(TimerType, Time);
                return false;
            }
            return false;
        }

        public override void SerializeFrom(string args)
        {
            TimerType = (int)UStr.ToFloat(KWHelper.ParseDelimitedString(args, " ", 1, true));
            Time = (int)UStr.ToFloat(KWHelper.ParseDelimitedString(args, " ", 2, true));
        }

        public override string GetActionString() => ActionString + " " + TimerType + " " + Time;
    }
}
