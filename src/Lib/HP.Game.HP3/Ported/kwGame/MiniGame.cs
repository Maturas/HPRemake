using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// hp3content18 (H3.26): kwGame.KWMiniGame (work/hp3/src/kwGame/KWMiniGame.uc) — the counting game behind HGame.PixieGame
// (HP3_GroundsHub's five pixie battles PGame1–5: every pixie a PoxieManager counts as killed sends its
// EventToSendWhenEnemyKilled to the game, one point down; at 0 → EndMiniGame: the EndEvents — ReturnStates (the exit
// scene), WinCardN (the card's HPSpawnThingy teleports the card to the well), HealthN (chocolate frogs)) and of
// HGame.MBOMGame (no MBOMGame is placed in any map: the Monster Book game of HP3_InsideHub is a chain of MonsterBook fights).
// The HUD item HudItemID (6: HudItemHealthPixie, 4: HudItemHealthMBOM) gets this game as its manager; it draws
// GetBossHealth (presentation: Unity's Hp3HudRenderer).
// Debug output (bDebug: CM / CMAndLog) goes to the cut-scene log.
namespace HP.Game.HP3.kwGame
{
    public partial class KWMiniGame
    {
        KWHud HeroHud => Hp3Game.HudOf(Level.PlayerHeroActor?.Controller as PlayerController ?? Hp3Game.GetHeroController(XLevel));

        /// <summary>KWMiniGame.PostPersistentDataRestored: not playing.</summary>
        public virtual void PostPersistentDataRestored() { Playing = false; }

        public virtual int GetPoints() => Points;

        /// <summary>KWMiniGame.GetBossHealth: Points / PointsStart (UnrealScript int / int → int division, then float: the
        /// bar shows 1 until the last point — faithful).</summary>
        public virtual float GetBossHealth() => PointsStart != 0 ? Points / PointsStart : 0f;

        /// <summary>KWMiniGame.OnEvent (global): a point down.</summary>
        public virtual void Global_OnEvent(Name param)
        {
            if (bDebug) CutLog.Add(XLevel, $"{ObjectName} State PlayingMiniGame OnEvent");
            AddScore(-1);
        }

        /// <summary>KWMiniGame.AddScore: the points change, the HUD item fades in; at 0 → EndMiniGame.</summary>
        public virtual void AddScore(int toAdd)
        {
            Points += toAdd;
            HeroHud?.FadeHudItemIn(HudItemID);
            if (Points == 0) GotoState("EndMiniGame");
            if (bDebug) CutLog.Add(XLevel, $"{ObjectName} adding score: {toAdd} score is now {Points}");
        }

        public partial class WaitingForMiniGameStart
        {
            public override void BeginState(Actor self)
            {
                var g = (KWMiniGame)self;
                if (g.bDebug) CutLog.Add(g.XLevel, $"{g.ObjectName} State WaitingForMiniGameStart");
            }

            /// <summary>WaitingForMiniGameStart.InitMiniGame: once — the points from TargetCount, the game radius (the
            /// distance to GameEntrance + 100), the HUD item in; PlayingMiniGame.</summary>
            public override void InitMiniGame(KWMiniGame self)
            {
                if (self.Playing) return;
                self.Playing = true;
                self.Points = self.TargetCount;
                self.PointsStart = self.Points;
                self.GameRadius = (int)(VSize(self.GameEntrance - self.Location) + 100f);
                self.HeroHud?.FadeHudItemIn(self.HudItemID);
                self.GotoState("PlayingMiniGame");
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var g = (KWMiniGame)self;
                if (g.bDebug) CutLog.Add(g.XLevel, $"{g.ObjectName} State WaitingForMiniGameStart Trigger {Other?.ObjectName} {EventInstigator?.ObjectName}");
                g.InitMiniGame();
            }

            public override void OnEvent(KWMiniGame self, Name param)
            {
                if (self.bDebug) CutLog.Add(self.XLevel, $"{self.ObjectName} State WaitingForMiniGameStart OnEvent");
                self.InitMiniGame();
            }
        }

        public partial class PlayingMiniGame
        {
            /// <summary>PlayingMiniGame.BeginState: the HUD item's manager is this game, faded in; a 1 s looping timer.</summary>
            public override void BeginState(Actor self)
            {
                var g = (KWMiniGame)self;
                if (g.bDebug) CutLog.Add(g.XLevel, $"{g.ObjectName} State PlayingMiniGame");
                g.HeroHud?.SetManager(g, g.HudItemID);
                g.HeroHud?.FadeHudItemIn(g.HudItemID);
                g.SetTimer(1f, true);
            }

            /// <summary>PlayingMiniGame.Timer: the hero went further than GameRadius from the game → EndMiniGame.</summary>
            public override void Timer(Actor self)
            {
                var g = (KWMiniGame)self;
                var hero = g.Level.PlayerHeroActor;
                if (hero != null && VSize(hero.Location - g.Location) > g.GameRadius) g.GotoState("EndMiniGame");
            }

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var g = (KWMiniGame)self;
                if (g.bDebug) CutLog.Add(g.XLevel, $"{g.ObjectName} State PlayingMiniGame Trigger {Other?.ObjectName} {EventInstigator?.ObjectName}");
                g.AddScore(-1);
            }
        }

        public partial class EndMiniGame
        {
            /// <summary>EndMiniGame.BeginState: not playing; the HUD item out (when it is still this game's); the four end
            /// events; WaitingForMiniGameStart.</summary>
            public override void BeginState(Actor self)
            {
                var g = (KWMiniGame)self;
                if (g.bDebug) CutLog.Add(g.XLevel, $"{g.ObjectName} State EndMiniGame");
                g.Playing = false;
                var hud = g.HeroHud;
                if (hud != null && hud.GetManager(g.HudItemID) == g) hud.FadeHudItemOut(g.HudItemID);
                for (int i = 0; i < 4; i++)
                    if (!g.EndEvent[i].IsNone)
                    {
                        if (g.bDebug) CutLog.Add(g.XLevel, $"{g.ObjectName} EndEvent={g.EndEvent[i]}");
                        g.TriggerEvent(g.EndEvent[i], g, null);
                    }
                g.GotoState("WaitingForMiniGameStart");
            }
        }
    }
}
