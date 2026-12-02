using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1.HPMenu
{
    /// <summary>
    /// Hand port of HPMenu.BroomHud (work/hp1/src/HPMenu/BroomHud.uc): the broom lesson HUD — hoop count, the hoop/time
    /// bar (practice, snitch, keys art), the countdown, and the catch game (baseQHudGame). M4.8.
    /// Not the original: the catch-game actor is spawned on the HUD's tick, not while drawing (the simulation never
    /// depends on rendering; same rule as HPHud's counters).
    /// </summary>
    public partial class BroomHud
    {
        /// <summary>HPMenu.BroomHud.PreBeginPlay: Super; no hoops yet (max 99), count hidden, no catch game.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            CurrentNumberHoops = 0;
            MaxNumberHoops = 99;
            bDrawHoopCount = false;
            QHUDGame = null;
        }

        /// <summary>HPMenu.BroomHud.SetHoopBarType: the bar art for practice / Quidditch / flying keys.</summary>
        public virtual void SetHoopBarType(EHoopBarType HoopBarType)
        {
            switch (HoopBarType)
            {
                case EHoopBarType.BT_Practice: HoopBar = "HPMenu.Icons.HoopTimer"; break;
                case EHoopBarType.BT_Quidditch: HoopBar = "HPMenu.Icons.SnitchBar"; break;
                case EHoopBarType.BT_FlyingKeys: HoopBar = "HPMenu.Icons.KeyBar"; break;
            }
        }

        /// <summary>HPMenu.BroomHud.SetHoopCounts.</summary>
        public virtual void SetHoopCounts(int NewCurrentNumberHoops, int NewMaxNumberHoops)
        {
            CurrentNumberHoops = NewCurrentNumberHoops;
            MaxNumberHoops = NewMaxNumberHoops;
        }

        /// <summary>HPMenu.BroomHud.EnableHoopCountDraw.</summary>
        public virtual void EnableHoopCountDraw(bool bEnable) => bDrawHoopCount = bEnable;

        /// <summary>HPMenu.BroomHud.EnableHoopBarDraw.</summary>
        public virtual void EnableHoopBarDraw(bool bEnable) => bDrawHoopProgressBar = bEnable;

        /// <summary>
        /// The spawning half of HPMenu.BroomHud.PostRender (not the original: on the tick): while playing the catch game
        /// outside cut-scene mode, create the baseQHudGame for Quidditch or flying keys.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (bCutSceneMode || curIconMessage.valid) return;
            if (bPlayQHUDGame) EnsureQHudGame();
            else if (DestroysQHudGame && QHUDGame != null)
            {
                QHUDGame.Destroy();
                QHUDGame = null;
            }
        }

        /// <summary>QuidHud destroys the catch game when it stops (BroomHud leaves it).</summary>
        protected virtual bool DestroysQHudGame => false;

        void EnsureQHudGame()
        {
            if (QHUDGame != null && !QHUDGame.bDeleteMe) return;
            QHUDGame = (baseQHudGame)Spawn(typeof(baseQHudGame));
            if (QHUDGame == null) return;
            QHUDGame.Player = Owner as baseHarry;
            if (HUDGameType == _HUDGameType.HUDG_QUIDDITCH) QHUDGame.SetQuidditchMatch();
            else QHUDGame.SetFlyingKeys();
        }

        /// <summary>HPMenu.BroomHud.DrawHoopBar: the bar art, its empty part covering (1 − hoops/max) right of x 97.</summary>
        public virtual void DrawHoopBar(Canvas Canvas, int CurrentNumberHoops, int MaxNumberHoops)
        {
            if (HoopBar.IsNone) return;
            int Ox = 8, Oy = Canvas.SizeY - 156;
            ObjRef EmptyBar = "HPBase.Icons.TimerBarEmpty";
            Canvas.SetPos(Ox, Oy);
            Canvas.DrawIcon(HoopBar, 1f);
            float fHoops = UScriptMath.FClamp((float)CurrentNumberHoops / (float)MaxNumberHoops, 0f, 1.0f);
            int eu = Canvas.USize(EmptyBar), ev = Canvas.VSize(EmptyBar);
            Canvas.SetPos(Ox + 97 + (fHoops * (eu - 97)), Oy);
            Canvas.DrawTile(EmptyBar, (eu - 97) * (1 - fHoops) + 97, ev, 97 + (fHoops * (eu - 97)), 0f, (eu - 97) * (1 - fHoops) + 97, ev);
        }

        /// <summary>
        /// HPMenu.BroomHud.PostRender: borders and subtitles; the popup; outside cut-scene mode also the countdown, the
        /// hoop bar, the hoop count and the catch game.
        /// </summary>
        public override void PostRender(Canvas Canvas)
        {
            HUDSetup(Canvas);
            DrawCutSceneBoarder(Canvas);
            DrawIconMessages(Canvas);
            if (bCutSceneMode || curIconMessage.valid)
            {
                DrawPopup(Canvas);
                return;
            }
            DrawPopup(Canvas);
            DrawCountdown(Canvas);
            if (bDrawHoopProgressBar) DrawHoopBar(Canvas, CurrentNumberHoops, MaxNumberHoops);
            if (bDrawHoopCount) DrawHoops(Canvas, CurrentNumberHoops, MaxNumberHoops);
            if (bPlayQHUDGame && QHUDGame != null) QHUDGame.Paint(Canvas);
        }
    }

    /// <summary>Hand port of HPMenu.QuidHud (work/hp1/src/HPMenu/QuidHud.uc): the chase/Quidditch HUD.</summary>
    public partial class QuidHud
    {
        /// <summary>HPMenu.QuidHud.HUDGameGrab: the catch game's Grab.</summary>
        public virtual bool HUDGameGrab() => QHUDGame != null && QHUDGame.Grab();   // Accessed None reads false

        protected override bool DestroysQHudGame => true;

        /// <summary>
        /// HPMenu.QuidHud.PostRender: borders and subtitles; outside cut-scene mode health, popup, enemy health (Draco),
        /// hoop bar and the catch game.
        /// </summary>
        public override void PostRender(Canvas Canvas)
        {
            HUDSetup(Canvas);
            DrawCutSceneBoarder(Canvas);
            DrawIconMessages(Canvas);
            if (bCutSceneMode || curIconMessage.valid)
            {
                DrawPopup(Canvas);
                return;
            }
            DrawHealth(Canvas);
            DrawPopup(Canvas);
            DrawEnemyHealth(Canvas);
            if (bDrawHoopProgressBar) DrawHoopBar(Canvas, CurrentNumberHoops, MaxNumberHoops);
            if (bPlayQHUDGame && QHUDGame != null) QHUDGame.Paint(Canvas);
        }
    }
}

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseQHudGame (work/hp1/src/HPBase/baseQHudGame.uc): the catch bar — the snitch/key icon
    /// wanders along a 0..255 bar; the action key grabs while it is left of iCatchPos.
    /// </summary>
    public partial class baseQHudGame
    {
        /// <summary>
        /// HPBase.baseQHudGame.Tick: count down; at its aim point the icon picks a new one (¼: anywhere left of the catch
        /// zone; else alternately right of / left of where it is), otherwise it moves toward the aim at 256/s.
        /// </summary>
        public override void Global_Tick(float fDeltaTime)
        {
            fDuration -= fDeltaTime;
            fGrabTime -= fDeltaTime;
            if (iAimPoint == iTargetPos)
            {
                if (Rand(4) == 0)
                {
                    iAimPoint = Rand(iCatchPos);
                    bMore = true;
                }
                else
                {
                    if (bMore) iAimPoint = Rand(256 - iTargetPos) + iTargetPos;
                    else iAimPoint = Rand(iTargetPos);
                    bMore = !bMore;
                }
            }
            else
            {
                int iDist = UScript.Int(fDeltaTime * 256);
                if (iDist > System.Math.Abs(iTargetPos - iAimPoint)) iDist = System.Math.Abs(iTargetPos - iAimPoint);
                if (iTargetPos > iAimPoint) iTargetPos -= iDist;
                else iTargetPos += iDist;
            }
            iTargetPos = UScript.Int(UScriptMath.FClamp(iTargetPos, 0f, 255f));
        }

        void ShowCatchPopup(string key)
        {
            if (!(Player?.myHUD is baseHud hud)) return;
            hud.ShowPopup(typeof(baseWarning));
            if (hud.curPopup is baseWarning w)
            {
                w.DisplayText = key;
                w.DisplayKey = key;   // Localize("all", key, "Pickup") when drawn
            }
        }

        /// <summary>HPBase.baseQHudGame.SetQuidditchMatch: snitch art; the catch hint popup.</summary>
        public virtual void SetQuidditchMatch()
        {
            TargetImage = "HPBase.Icons.Snitch";
            SuccessImage = "HPBase.Icons.closedhandsnitch";
            fGrabTime = 0f;
            ShowCatchPopup("catch_snitch_text_02");
        }

        /// <summary>HPBase.baseQHudGame.SetFlyingKeys: key art; the catch hint popup.</summary>
        public virtual void SetFlyingKeys()
        {
            TargetImage = "HPBase.Icons.Key";
            SuccessImage = "HPBase.Icons.closedhandkey";
            fGrabTime = 0f;
            ShowCatchPopup("flying_key_text_02");
        }

        /// <summary>HPBase.baseQHudGame.Grab: caught when the icon is left of the catch position; a miss shows the closed hand 0.5 s.</summary>
        public virtual bool Grab()
        {
            if (iTargetPos < iCatchPos) bGrabbed = true;
            else
            {
                bGrabbed = false;
                fGrabTime = 0.5f;
            }
            return bGrabbed;
        }

        /// <summary>HPBase.baseQHudGame.Paint: the bar, its tip, the hand (state art) and the icon at its position.</summary>
        public virtual void Paint(Canvas canvas)
        {
            ObjRef BarImage = "HPBase.Icons.HandBar", BarTipImage = "HPBase.Icons.BarTip", HandImage;
            if (bGrabbed) HandImage = SuccessImage;
            else if (fGrabTime > 0f) HandImage = "HPBase.Icons.ClosedHand";
            else if (iTargetPos < iCatchPos) HandImage = "HPBase.Icons.OpenHand";
            else HandImage = "HPBase.Icons.HalfOpenHand";
            float xpos = (canvas.SizeX / 2) - (canvas.USize(BarImage) / 2);
            float ypos = canvas.SizeY - 64;
            canvas.SetPos(xpos, ypos);
            canvas.DrawIcon(BarImage, 1f);
            canvas.SetPos(xpos + canvas.USize(BarImage), ypos);
            canvas.DrawIcon(BarTipImage, 1f);
            canvas.SetPos(xpos - 92, ypos - 11);
            canvas.DrawIcon(HandImage, 1f);
            if (!bGrabbed)
            {
                canvas.SetPos(xpos + iTargetPos - 64, ypos);
                canvas.DrawIcon(TargetImage, 1f);
            }
        }

        /// <summary>HPBase.baseQHudGame.Destroyed: the hint popup goes too.</summary>
        public override void Global_Destroyed()
        {
            (Player?.myHUD as baseHud)?.DestroyPopup();
            base.Global_Destroyed();
        }
    }
}
