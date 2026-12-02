using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1.HPMenu
{
    /// <summary>
    /// Hand port of HPMenu.HPHud (work/hp1/src/HPMenu/HPHud.uc): HP1's in-game HUD. Tick (countdown, score count-up)
    /// runs in the simulation; PostRender is called by presentation once per rendered frame per player viewport.
    /// </summary>
    public partial class HPHud
    {
        /// <summary>HPMenu.HPHud.Tick: Super.Tick; countdown and lesson score count-up run down to 0.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            SpawnHudItems();
            if (bCountingDown)
            {
                fCountdownTime -= DeltaTime;
                if (fCountdownTime <= 0f) fCountdownTime = 0f;
            }
            if (bScoreCountup)
            {
                fScoreCountTime -= DeltaTime;
                if (fScoreCountTime <= 0f)
                {
                    fScoreCountTime = 0f;
                    bScoreCountup = false;
                }
            }
        }

        /// <summary>HPMenu.HPHud.PostBeginPlay: Super.PostBeginPlay().</summary>
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        /// <summary>
        /// The spawning half of HPMenu.HPHud.DrawHudItems: the four counter items are created when missing. Not the
        /// original: done on the HUD's tick instead of while drawing, so rendering never spawns simulation actors.
        /// </summary>
        void SpawnHudItems()
        {
            var h = Owner as baseHarry;
            if (BeanItem == null) { BeanItem = (baseHudItem)Spawn(typeof(BeansHudItem)); if (BeanItem != null) BeanItem.PlayerHarry = h; }
            if (SeedItem == null) { SeedItem = (baseHudItem)Spawn(typeof(SeedHudItem)); if (SeedItem != null) SeedItem.PlayerHarry = h; }
            if (StarItem == null) { StarItem = (baseHudItem)Spawn(typeof(StarHudItem)); if (StarItem != null) StarItem.PlayerHarry = h; }
            if (PointItem == null) { PointItem = (baseHudItem)Spawn(typeof(PointHudItem)); if (PointItem != null) PointItem.PlayerHarry = h; }
        }

        /// <summary>HPMenu.HPHud.DrawSpellIcon: the current spell's icon bottom left (not called by PostRender).</summary>
        public virtual void DrawSpellIcon(Canvas Canvas)
        {
            var w = (Owner as Pawn)?.Weapon as baseWand;
            ObjRef icon = w != null ? w.GetSpellIcon() : ObjRef.None;
            if (!icon.IsNone)
            {
                Canvas.SetPos(5f, (Canvas.SizeY - 64) - 5);
                Canvas.DrawIcon(icon, 1f);
            }
        }

        /// <summary>HPMenu.HPHud.DrawHoops: "n/max" counter (Quidditch/flying games).</summary>
        public virtual void DrawHoops(Canvas Canvas, int iNumber, int iMaxNumber)
        {
            int Ox = 8, Oy = Canvas.SizeY - 156;
            if (iNumber < 10) Canvas.SetPos(Ox + 94, Oy + 100);
            else Canvas.SetPos(Ox + 85, Oy + 100);
            Canvas.DrawText(iNumber + "/" + iMaxNumber, false);
        }

        /// <summary>
        /// HPMenu.HPHud.DrawEnemyHealth: the boss bar (Quirrell/Peeves/Malfoy heads; Fluffy has three bars). No boss in
        /// Lev_Tut1; BossTarget.GetHealth is the boss's own (unported) function.
        /// </summary>
        public virtual void DrawEnemyHealth(Canvas Canvas)
        {
            if (!(Owner is baseHarry h) || h.BossTarget == null) return;
            ObjRef HealthBar;
            var b = h.BossTarget;
            if (b.IsA("BaseBossQuirrel")) HealthBar = "HPMenu.Icons.VoldemortHead";
            else if (b.IsA("Peeves")) HealthBar = "HPMenu.Icons.PeevesHead";
            else if (b.IsA("fluffy")) { DrawFluffyEnemyHealth(Canvas); return; }
            else if (b.IsA("BossRailMove") || b.IsA("BroomDraco")) HealthBar = "HPMenu.Icons.MalfoyHead";
            else return;
            int u = Canvas.USize(HealthBar), v = Canvas.VSize(HealthBar);
            int Ox = 8, Oy = Canvas.SizeY - (v / 2) - 36;
            Canvas.SetPos(Ox, Oy);
            Canvas.DrawIcon("HPMenu.Icons.EnemyBarEmpty", 1f);
            float Health = UScriptMath.FClamp(b.GetHealth(), 0f, 1.0f);
            Canvas.SetPos(Ox, Oy);
            float w = (u - 97) * Health + 97f;
            Canvas.DrawTile(HealthBar, w, v, 0f, 0f, w, v);
            Canvas.SetPos(u, Canvas.SizeY - v - 8);
        }

        /// <summary>HPMenu.HPHud.DrawFluffyEnemyHealth: three head bars (one per head, asleep/awake art).</summary>
        public virtual void DrawFluffyEnemyHealth(Canvas Canvas)
        {
            var b = ((baseHarry)Owner).BossTarget;
            int Border = 8, HeadWidth = 38;
            for (int bar = 0; bar < 3; bar++)
            {
                int iAsleep = 0;
                float Health = UScriptMath.FClamp(b.GetSpecialHealth(2 - bar, ref iAsleep), 0f, 1.0f);
                ObjRef HealthBar = iAsleep == 1 ? "HPMenu.Icons.FluffyHeadMAsleep" : "HPMenu.Icons.FluffyHeadMAwake";
                int u = Canvas.USize(HealthBar), v = Canvas.VSize(HealthBar);
                int Ox = bar == 0 ? Border : bar == 1 ? Canvas.SizeX / 2 - u / 2 : Canvas.SizeX - Border - u;
                int Oy = Canvas.SizeY - (v / 2) - 36;
                Canvas.SetPos(Ox, Oy);
                Canvas.DrawIcon("HPMenu.Icons.EnemyBarEmpty", 1f);
                Canvas.SetPos(Ox, Oy);
                float w = (u - HeadWidth) * Health + HeadWidth;
                Canvas.DrawTile(HealthBar, w, v, 0f, 0f, w, v);
            }
        }

        /// <summary>HPMenu.HPHud.DisplayMessages: true (the base HUD's message list is not drawn) unless debug mode.</summary>
        public override bool DisplayMessages(Canvas Canvas) => true;

        /// <summary>HPMenu.HPHud.DrawHudItems (drawing half): each existing counter item paints itself.</summary>
        public virtual void DrawHudItems(Canvas canvas)
        {
            BeanItem?.Paint(canvas);
            SeedItem?.Paint(canvas);
            StarItem?.Paint(canvas);
            PointItem?.Paint(canvas);
        }

        /// <summary>
        /// HPMenu.HPHud.PostRender: HUDSetup; borders, subtitles and counters always; health, countdown and boss bar
        /// outside cut-scene mode; the popup last (on top). The PlayerReplicationInfo and open-menu-book checks are
        /// presentation decisions of the caller (do not call while the menu book is open).
        /// </summary>
        public override void PostRender(Canvas Canvas)
        {
            HUDSetup(Canvas);
            DrawCutSceneBoarder(Canvas);
            DrawIconMessages(Canvas);
            DrawHudItems(Canvas);
            if (!bCutSceneMode)
            {
                DrawHealth(Canvas);
                DrawCountdown(Canvas);
                DrawEnemyHealth(Canvas);
            }
            DrawPopup(Canvas);
        }
    }
}
