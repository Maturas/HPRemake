using System;
using System.Runtime.CompilerServices;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.12 (hp2quid): the Quidditch HUD managers' simulation side — hgame.QuidditchBar (the Snitch progress bar),
// QuidScoreManager (the two crests and scores, the house-points tally at the end), CountdownTimerManager (the timer bar
// of the timed rooms), their HPHud registrations; the Quidditch camera (BaseCam.StateQuidditchCam, SetTargetActor);
// QuidditchKiosk (the match board that opens the book's Quidditch page). Drawing is Hp2HudRenderer's (Unity).

namespace HP.Game.HP2.hgame
{
    /// <summary>The book pages the simulation asks the front end to open (hgame.HPConsole.menuBook.OpenBook from game
    /// code: QuidditchKiosk's "QUID"). The host takes them once (Hp2Simulation.TakeMenuRequest).</summary>
    public static class Hp2MenuRequests
    {
        sealed class Box { public string Page; }
        static readonly ConditionalWeakTable<World, Box> _req = new ConditionalWeakTable<World, Box>();

        public static void Request(World w, string page)
        {
            if (w == null) return;
            _req.GetOrCreateValue(w).Page = page;
        }

        /// <summary>The pending page, once.</summary>
        public static bool Take(World w, out string page)
        {
            page = null;
            if (w == null || !_req.TryGetValue(w, out var b) || b.Page == null) return false;
            page = b.Page;
            b.Page = null;
            return true;
        }

        /// <summary>Whether a page is pending (not taken).</summary>
        public static bool Pending(World w) => w != null && _req.TryGetValue(w, out var b) && b.Page != null;
    }

    public partial class HPHud
    {
        public virtual void RegisterQuidScoreManager(QuidScoreManager QuidScore) => managerQuidScore = QuidScore;

        /// <summary>hgame.HPHud.RegisterChallengeManager (H2.12 follow-up, reached by the coverage rerun): the challenge's
        /// score manager the HUD draws (the Unity HUD reads managerChallenge).</summary>
        public virtual void RegisterChallengeManager(ChallengeScoreManager Challenge) => managerChallenge = Challenge;
        public virtual void RegisterQuidditchBar(QuidditchBar QBar) => managerQuidditchBar = QBar;
        public virtual void RegisterCountdownTimerManager(CountdownTimerManager CountdownTimer) => managerCountdownTimer = CountdownTimer;
    }

    /// <summary>Hand port of hgame.QuidditchBar (simulation side).</summary>
    public partial class QuidditchBar
    {
        static HPHud HudOf(Actor a) => (a.Level?.PlayerHarryActor as harry)?.myHUD as HPHud;

        /// <summary>hgame.QuidditchBar.PostBeginPlay: the four bar textures (presentation: Hp2HudRenderer loads them).</summary>
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        public virtual void Show(bool bShow) => GotoState(bShow ? "DisplayQBar" : "Idle");
        public virtual void SetFlashing(bool flashing) => bFlashing = flashing;

        /// <summary>hgame.QuidditchBar.SetProgress: as written the Clamp result is discarded (the percent is kept as given);
        /// with bShowWhite the white bar fades back to gold over fFadeRedOutSeconds.</summary>
        public virtual void SetProgress(int nPercentFullIn, bool bShowWhite = false, float fFadeRedOutSeconds = 0f)
        {
            nPercentFull = nPercentFullIn;
            if (bShowWhite)
            {
                fFadeRedTotalSecs = fFadeRedOutSeconds;
                fFadeRedCurrSecs = 0f;
            }
        }

        public override void Global_Destroyed()
        {
            HudOf(this)?.RegisterQuidditchBar(null);
            base.Global_Destroyed();
        }

        /// <summary>hgame.QuidditchBar.GetBarDrawColor: gold, or white fading to gold.</summary>
        public virtual Core.Object.Color GetBarDrawColor()
        {
            var c = new Core.Object.Color();
            if (fFadeRedTotalSecs == 0f) { c.R = 210; c.G = 145; c.B = 0; }
            else
            {
                float ratio = fFadeRedCurrSecs / fFadeRedTotalSecs;
                c.R = (byte)Int(255 - 45 * ratio);
                c.G = (byte)Int(255 - 110 * ratio);
                c.B = (byte)Int(255 - 255 * ratio);
            }
            return c;
        }

        /// <summary>state DisplayQBar: registered with the HUD; the flash period and the white fade advance.</summary>
        public partial class DisplayQBar
        {
            public override void Tick(Actor a, float fDelta)
            {
                var self = (QuidditchBar)a;
                if (!self.bRegisteredWithHud)
                {
                    var hud = HudOf(self);
                    if (hud != null)
                    {
                        hud.RegisterQuidditchBar(self);
                        self.bRegisteredWithHud = true;
                    }
                }
                if (self.fFlashCurrSeconds > 0f) self.fFlashCurrSeconds -= fDelta;
                else self.fFlashCurrSeconds = self.fFlashTotalSeconds;
                if (self.fFadeRedTotalSecs > 0f)
                {
                    if (self.fFadeRedCurrSecs >= self.fFadeRedTotalSecs)
                    {
                        self.fFadeRedCurrSecs = 0f;
                        self.fFadeRedTotalSecs = 0f;
                    }
                    else
                    {
                        self.fFadeRedCurrSecs += fDelta;
                        self.fFadeRedCurrSecs = Math.Max(0f, Math.Min(self.fFadeRedCurrSecs, self.fFadeRedTotalSecs));
                    }
                }
            }

            /// <summary>Drawing: Hp2HudRenderer.RenderQuidditchBar.</summary>
            public override void RenderHudItemManager(HudItemManager self, Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }

            public override void EndState(Actor a)
            {
                var self = (QuidditchBar)a;
                self.bRegisteredWithHud = false;
                HudOf(self)?.RegisterQuidditchBar(null);
            }
        }
    }

    /// <summary>Hand port of hgame.QuidScoreManager (simulation side).</summary>
    public partial class QuidScoreManager
    {
        /// <summary>hgame.QuidScoreManager.PostBeginPlay: the crests and the tally icon (DynamicLoadObject: kept as
        /// references; Hufflepuff the default opponent).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            textureHuff = "HP2_Menu.Icons.HP2HufflepuffCrestSm";
            textureRaven = "HP2_Menu.Icons.HP2RavenclawCrestSm";
            textureSlyth = "HP2_Menu.Icons.HP2SlytherinCrestSm";
            textureGryff = "HP2_Menu.Icons.HP2GriffindorCrestSm";
            textureTallyPointsIcon = strTALLY_POINTS_ICON;
            textureOpponent = textureHuff;
        }

        /// <summary>hgame.QuidScoreManager.Timer: registers with player 1's HUD once it exists (every 0.2 s until then).</summary>
        public override void Global_Timer()
        {
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; break; }
            if (PlayerHarry?.myHUD is HPHud hud)
            {
                hud.RegisterQuidScoreManager(this);
                SetTimer(0f, false);
            }
        }

        public virtual void StartQuidScore()
        {
            SetTimer(0.2f, true);
            nGryffindorScore = 0;
            nOpponentScore = 0;
            GotoState("QuidScoreDisplay");
        }

        public virtual void PauseQuidScore() => GotoState("Idle");
        public virtual void ResumeQuidScore() => GotoState("QuidScoreDisplay");
        public virtual void TallyQuidScore() => GotoState("Tally");

        /// <summary>hgame.QuidScoreManager.SetOpponent: the opponent's crest.</summary>
        public virtual void SetOpponent(OpponentHouse Opponent)
        {
            switch (Opponent)
            {
                case OpponentHouse.Opponent_Gryffindor: textureOpponent = textureGryff; break;
                case OpponentHouse.Opponent_Ravenclaw: textureOpponent = textureRaven; break;
                case OpponentHouse.Opponent_Hufflepuff: textureOpponent = textureHuff; break;
                case OpponentHouse.Opponent_Slytherin: textureOpponent = textureSlyth; break;
                default: textureOpponent = textureHuff; break;
            }
        }

        public virtual void SetGryffindorScore(int nScore) => nGryffindorScore = nScore < 0 ? 0 : nScore;
        public virtual void SetOpponentScore(int nScore) => nOpponentScore = nScore < 0 ? 0 : nScore;
        public virtual void IncrementGryffindorScore(int nScore) => SetGryffindorScore(nGryffindorScore + nScore);
        public virtual void IncrementOpponentScore(int nScore) => SetOpponentScore(nOpponentScore + nScore);

        /// <summary>hgame.QuidScoreManager.CutCommand: Capture/Release, StartQuidScore (cues), TallyQuidScore (cues when the
        /// tally is over); anything else is refused.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture") || EqI(c, "Release")) return true;
            if (EqI(c, "StartQuidScore"))
            {
                StartQuidScore();
                CutNotifyActor?.CutCue(cue);
                return true;
            }
            if (EqI(c, "TallyQuidScore"))
            {
                strTallyCue = cue;
                TallyQuidScore();
                return true;
            }
            return false;
        }

        /// <summary>Drawing: Hp2HudRenderer.RenderQuidScore.</summary>
        public virtual void DrawQuidScore(Engine.Canvas Canvas) { }
        public virtual void DrawTallyHousepoints(Engine.Canvas Canvas) { }

        public partial class QuidScoreDisplay
        {
            public override void RenderHudItemManager(HudItemManager self, Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }
        }

        /// <summary>
        /// state Tally: the win margin counted into Gryffindor's house points over about 3 s (points per tick from the
        /// measured tick length), the tally sound looping; a loss tallies nothing.
        /// </summary>
        public partial class Tally
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (QuidScoreManager)a;
                if (self.fTickDelta > 0f)
                {
                    if (self.nAwardGryffPoints > 0)
                    {
                        if (self.nTallyPointsPerTick <= self.nAwardGryffPoints)
                        {
                            self.siGryffHousePoints?.IncrementCount(self.nTallyPointsPerTick);
                            self.nAwardGryffPoints -= self.nTallyPointsPerTick;
                        }
                        else
                        {
                            self.siGryffHousePoints?.IncrementCount(self.nAwardGryffPoints);
                            self.nAwardGryffPoints = 0;
                        }
                    }
                    else self.GotoState("PostTallyHold");
                }
                else self.fTickDelta = fDeltaTime;
            }

            public override void RenderHudItemManager(HudItemManager self, Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }

            public override void BeginState(Actor a)
            {
                var self = (QuidScoreManager)a;
                self.fTickDelta = 0f;
                if (self.nGryffindorScore < self.nOpponentScore)
                {
                    self.nAwardGryffPoints = 0;
                    self.GotoState("PostTallyHold");
                }
                else self.nAwardGryffPoints = self.nGryffindorScore - self.nOpponentScore;
                self.siGryffHousePoints = self.PlayerHarry?.managerStatus?.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts));
            }

            public override void EndState(Actor a)
            {
                var self = (QuidScoreManager)a;
                self.StopSound(self.soundTally, SoundSlot.Interact);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (QuidScoreManager)a;
                switch (pc)
                {
                    case 0:
                        if (self.fTickDelta <= 0f)
                        {
                            self.Sleep(0.1f);
                            return 0;
                        }
                        self.fTicksPerSec = 1.0f / self.fTickDelta;
                        if (self.nAwardGryffPoints / (3.0f * self.fTicksPerSec) > 1f) self.nTallyPointsPerTick = Int(self.nAwardGryffPoints / (3.0f * self.fTicksPerSec));
                        else self.nTallyPointsPerTick = 1;
                        self.fTallySoundDuration = self.GetSoundDuration(self.soundTally);
                        goto case 1;
                    case 1:
                        self.PlayerHarry?.PlaySound(self.soundTally, SoundSlot.Interact);
                        self.Sleep(self.fTallySoundDuration);
                        return 1;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>state PostTallyHold: 4 s more on screen; then the tally's cue and the HUD released.</summary>
        public partial class PostTallyHold
        {
            public override void Timer(Actor a) => a.GotoState("Idle");
            public override void RenderHudItemManager(HudItemManager self, Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }
            public override void BeginState(Actor a) => a.SetTimer(4.0f, false);
            public override void EndState(Actor a)
            {
                var self = (QuidScoreManager)a;
                self.CutNotifyActor?.CutCue(self.strTallyCue);
                (self.PlayerHarry?.myHUD as HPHud)?.RegisterQuidScoreManager(null);
            }
        }
    }

    /// <summary>Hand port of hgame.CountdownTimerManager (simulation side): a countdown (paused during cut scenes and
    /// pop-ups) that sends its Event at zero.</summary>
    public partial class CountdownTimerManager
    {
        static HPHud HudOf(Actor a) => (a.Level?.PlayerHarryActor as harry)?.myHUD as HPHud;

        public override void Global_PostBeginPlay()
        {
            if (bStartOnLevelLoad) SetTimer(0.2f, false);
            LoadTimerBarGraphics();
        }

        /// <summary>hgame.CountdownTimerManager.LoadTimerBarGraphics: the bar's offsets and textures (DynamicLoadObject:
        /// the references; the HUD renderer draws them).</summary>
        public virtual void LoadTimerBarGraphics()
        {
            fFULL_OFFSET_X = 51.0f;
            fFULL_OFFSET_Y = 26.0f;
            textureTimerEmpty = new ObjRef("HP2_Menu.Icon.HP2Timer");
            textureFullBar = new ObjRef("HP2_Menu.Icon.HP2EmptyBar");
        }

        public virtual void DrawCountdown(Engine.Canvas Canvas) { }

        public override void Global_Timer()
        {
            if (!bStartOnLevelLoad) return;
            if (Level.PlayerHarryActor == null) SetTimer(0.2f, false);
            else StartCountDown();
        }

        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture") || EqI(c, "Release")) return true;
            if (EqI(c, "StartCountdown"))
            {
                StartCountDown();
                CutNotifyActor?.CutCue(cue);
                return true;
            }
            if (EqI(c, "StopCountdown"))
            {
                StopCountDown();
                CutNotifyActor?.CutCue(cue);
                return true;
            }
            return false;
        }

        public virtual float GetTimerDuration() => fDuration;

        public virtual void StartCountDown()
        {
            HudOf(this)?.RegisterCountdownTimerManager(this);
            GotoState("CountingDown");
        }

        public virtual void StopCountDown()
        {
            HudOf(this)?.RegisterCountdownTimerManager(null);
            GotoState("Idle");
        }

        public virtual void DrawTuningModeData(Engine.Canvas Canvas) { }

        /// <summary>hgame.CountdownTimerManager.PlayCountdownSound: a tick every second through player 1's camera, its
        /// pitch rising as the time runs out (timer_1 above 30 s … timer_6 under 5 s).</summary>
        public virtual void PlayCountdownSound()
        {
            if (Abs(fLastTickTime - fCountdownTime) <= 1.0f) return;
            var Cam = (Level?.PlayerHarryActor as harry)?.Cam;
            string s = fCountdownTime > 30f ? "timer_1" : fCountdownTime > 20f ? "timer_2" : fCountdownTime > 15f ? "timer_3"
                     : fCountdownTime > 10f ? "timer_4" : fCountdownTime > 5f ? "timer_5" : "timer_6";
            Cam?.PlaySound("HPSounds.menu_sfx." + s, SoundSlot.None, 0.5f);
            fLastTickTime = fCountdownTime;
        }

        public partial class Idle
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => ((CountdownTimerManager)a).StartCountDown();
        }

        /// <summary>
        /// state CountingDown. Not the original (mechanism): the tick sounds are made from the simulation's Tick here; the
        /// original plays them from RenderHudItemManager, i.e. once per rendered frame while not in the menu.
        /// </summary>
        public partial class CountingDown
        {
            public override void Tick(Actor a, float fDelta)
            {
                var self = (CountdownTimerManager)a;
                var hud = HudOf(self);
                if (hud == null || !hud.IsCutSceneOrPopupInProgress()) self.fCountdownTime -= fDelta;
                if (self.fCountdownTime <= 0f)
                {
                    self.StopCountDown();
                    self.TriggerEvent(self.Event, null, null);
                    return;
                }
                self.PlayCountdownSound();
            }

            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => ((CountdownTimerManager)a).StopCountDown();

            public override void RenderHudItemManager(HudItemManager self, Engine.Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }

            public override void BeginState(Actor a)
            {
                var self = (CountdownTimerManager)a;
                self.fCountdownTime = self.GetTimerDuration();
                self.fLastTickTime = 0f;
            }
        }
    }

    /// <summary>hgame.GoldCardTimerManager (Ch6WizardCard's gold card timer): its own bar textures and offsets.</summary>
    public partial class GoldCardTimerManager
    {
        public override void LoadTimerBarGraphics()
        {
            fFULL_OFFSET_X = 55.0f;
            fFULL_OFFSET_Y = 22.0f;
            textureTimerEmpty = new ObjRef("HP2_Menu.Icon.HP2GoldCardTimerEmpty");
            textureFullBar = new ObjRef("HP2_Menu.Icon.HP2GoldCardTimerFull");
        }
    }

    /// <summary>hgame.BeanRoomTimerManager (BeanRewardRoom): the time grows with Gryffindor's lead over the best other house
    /// (10 s up to a lead of 5 … 400 s over 1500), computed once. The original's ladder is kept as written, including its
    /// unreachable "> 185" step after "> 175".</summary>
    public partial class BeanRoomTimerManager
    {
        static readonly (int lead, float seconds)[] Ladder =
        {
            (1500, 400f), (1200, 370f), (1000, 350f), (800, 340f), (600, 330f), (500, 320f), (450, 310f), (380, 300f),
            (330, 280f), (300, 250f), (280, 220f), (250, 190f), (220, 170f), (190, 150f), (175, 140f), (185, 130f),
            (165, 120f), (150, 110f), (120, 100f), (100, 90f), (85, 80f), (70, 70f), (55, 60f), (40, 50f), (30, 40f),
            (20, 35f), (15, 30f), (10, 25f), (5, 20f),
        };

        public override float GetTimerDuration()
        {
            if (fDuration != 0f) return fDuration;
            var PlayerHarry = Level?.PlayerHarryActor as harry;
            var sgHousePts = PlayerHarry?.managerStatus?.GetStatusGroup(typeof(StatusGroupHousePoints));
            if (sgHousePts == null)
            {
                // Log("ERROR: Couldn't get StatusGroupHousepoints object") (the log is not kept)
                return fDuration;   // the original would stop on the None access here
            }
            int nGryffPts = sgHousePts.GetStatusItem(typeof(StatusItemGryffindorPts)).nCount;
            int nRavenPts = sgHousePts.GetStatusItem(typeof(StatusItemRavenclawPts)).nCount;
            int nHuffPts = sgHousePts.GetStatusItem(typeof(StatusItemHufflePuffPts)).nCount;
            int nSlythPts = sgHousePts.GetStatusItem(typeof(StatusItemSlytherinPts)).nCount;
            int nBestNonGryffPts = Math.Max(Math.Max(nRavenPts, nHuffPts), nSlythPts);
            if (nGryffPts < nBestNonGryffPts)
            {
                // Log("ERROR: Gryffindor not ahead-- should not be in bonus level") (the log is not kept)
                nGryffPts = nBestNonGryffPts;
            }
            int nGryffAheadBy = nGryffPts - nBestNonGryffPts;
            fDuration = 10.0f;
            foreach (var (lead, seconds) in Ladder)
                if (nGryffAheadBy > lead) { fDuration = seconds; break; }
            return fDuration;
        }
    }

    /// <summary>
    /// Engine.Pawn.default.SightRadius = 2500 (H2.12): HP.Sim's native Pawn starts at 0 and the HP2 classes only carry the
    /// defaults they set themselves, so every HP2 pawn without its own SightRadius could not see anything (Pawn.CanSee:
    /// the Quidditch camera never saw a Bludger, so they never launched). The class default is given here; subclasses
    /// with their own value set it after this.
    /// </summary>
    public partial class HPawn
    {
        partial void OnConstructed() => SightRadius = 2500f;
    }

    public partial class BaseCam
    {
        /// <summary>hgame.BaseCam.SetTargetActor: the camera target attaches to the named actor.</summary>
        public virtual void SetTargetActor(Name Target) => CamTarget?.SetAttachedToByName(Target);

        /// <summary>state StateQuidditchCam: follows the target with the Quidditch settings, looking half at Harry and half
        /// at the target.</summary>
        public partial class StateQuidditchCam
        {
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.InitSettings(self.CamSetQuidditch, true, false);
                self.InitTarget(self.PlayerHarry);
                self.InitPositionAndRotation(true);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (BaseCam)a;
                var rSavedCurrRotation = self.rCurrRotation;
                self.rCurrRotation = ToRotator(LocationOf(self.CamTarget) - self.vCurrPosition);
                self.UpdatePosition(fTimeDelta, true);
                self.rCurrRotation = rSavedCurrRotation;
                var lookDir = (LocationOf(self.PlayerHarry) - self.vCurrPosition) * 0.5f + (LocationOf(self.CamTarget) - self.vCurrPosition) * 0.5f;
                self.rDestRotation = ToRotator(lookDir);
                self.UpdateRotationUsingVectors(fTimeDelta);
            }
        }
    }

    /// <summary>Hand port of hgame.QuidditchKiosk: the Quidditch board; triggered or bumped by Harry (not as Goyle) it
    /// opens the book on the Quidditch page (the host's front end), then ignores him for 2 s.</summary>
    public partial class QuidditchKiosk
    {
        public override void Global_PostBeginPlay() { }

        static void Open(QuidditchKiosk self)
        {
            if (Hp2MenuRequests.Pending(self.XLevel)) return;   // menuBook.bIsOpen
            Hp2MenuRequests.Request(self.XLevel, "QUID");
            self.GotoState("debounce");
        }

        public partial class Idle
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                if (Other is harry h && h.bIsGoyle) return;
                Open((QuidditchKiosk)a);
            }

            public override void Bump(Actor a, Actor Other)
            {
                if (!(Other is harry h) || h.bIsGoyle) return;
                Open((QuidditchKiosk)a);
            }
        }

        public partial class debounce
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Sleep(2.0f);
                        return 1;
                    case 1:
                        a.GotoState("Idle");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }
    }

    /// <summary>hgame.Boeing747.OnEvent (H2.12 follow-up, reached by the coverage rerun in PrivetDr): 'ActionDone' only
    /// prints "ACTION DONE" to player 1 (ClientMessage, a debug line; not kept).</summary>
    public partial class Boeing747
    {
        public override void Global_OnEvent(Name EventName) { }
    }
}
