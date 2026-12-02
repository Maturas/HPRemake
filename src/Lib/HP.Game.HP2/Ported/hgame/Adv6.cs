using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.8 (Adv6Goyle): the sleeping Goyle (bump him → Harry picks a bit of Goyle → the next level), the elevator-mover
// puzzle trigger. Sources: work/hp2/src/hgame/{SleepingGoyle,PuzzleTrigger}.uc, hgame.harry.statePickBitOfGoyle.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.SleepingGoyle.</summary>
    public partial class SleepingGoyle
    {
        static readonly string[] _begin = { "Begin" };

        /// <summary>hgame.SleepingGoyle.PostBeginPlay: a non-colliding TriggerChangeLevel to NextLevelName (spawned
        /// without an owner, HP2's execSpawn default), a chicken leg on his right hand.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            TriggerNextLevel = XLevel.SpawnActor(typeof(TriggerChangeLevel), null, default, Location, Rotation, Instigator) as TriggerChangeLevel;
            if (TriggerNextLevel != null)
            {
                TriggerNextLevel.NewMapName = NextLevelName;
                TriggerNextLevel.SetCollision(false, false, false);
            }
            var leg = XLevel.SpawnActor(typeof(ChickenLeg), null, default, Location, Rotation, Instigator);
            if (leg != null)
            {
                leg.SetOwner(this);
                leg.AttachToOwner("RightHand");
            }
        }

        /// <summary>hgame.SleepingGoyle.Tick: Harry finished picking → the level change.</summary>
        public override void Global_Tick(float deltaT)
        {
            base.Global_Tick(deltaT);
            if (PlayerHarry != null && PlayerHarry.bFinishPickBitOfGoyle)
            {
                PlayerHarry.bFinishPickBitOfGoyle = false;
                TriggerNextLevel?.ProcessTrigger();
            }
        }

        /// <summary>hgame.SleepingGoyle.PigWakeGoyle: a pig's noise stirs him (unless Harry is picking).</summary>
        public virtual void PigWakeGoyle()
        {
            if (GetStateName() != "stateSleep") return;
            if (PlayerHarry.GetStateName() == "statePickBitOfGoyle") return;
            WakeLevel++;
            GotoState("stateWakeUp");
        }

        public virtual bool TooCloseToHarry()
        {
            if (PlayerHarry != null && VSize(PlayerHarry.Location - Location) <= WakeUpDistance) return true;
            // Co-op: a visible partner can wake the guard and cause the same party restart.
            foreach (var partner in AllActors<harry>())
                if (partner.PlayerIndex > 0 && !partner.bHidden && World.IsActivePartyMember(partner)
                    && VSize(partner.Location - Location) <= WakeUpDistance) return true;
            return false;
        }

        public partial class stateSleep
        {
            public override void Bump(Actor a, Actor Other)
            {
                var self = (SleepingGoyle)a;
                if (Other == self.PlayerHarry) Other.GotoState("statePickBitOfGoyle");
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.PlayAnim("Goyle_sleeping"); a.FinishAnim(); return 1;
                    case 1: a.Sleep(0.01f); return 0;
                }
                return Stop;
            }
        }

        public partial class stateBustHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.PlayAnim("Goyle_SitUp_Idle"); a.FinishAnim(); return 1;
                    case 1:
                        // ConsoleCommand("LoadGame 0"): the level's entry save (Hp2LevelFlow.RequestLoadGame)
                        Hp2LevelFlow.RequestLoadGame(a.XLevel, 0);
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateWakeUp
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SleepingGoyle)a;
                switch (pc)
                {
                    case 0:
                        if (self.WakeLevel >= 1 && self.WakeLevel <= 3) { self.PlayAnim("Goyle_Groggy"); self.FinishAnim(); return 1; }
                        if (self.WakeLevel == 4) { self.PlayAnim("Goyle_WakeUp"); self.FinishAnim(); return 2; }
                        goto case 1;
                    case 2: self.GotoState("stateBustHarry"); return Stop;
                    case 1:
                        if (!self.TooCloseToHarry()) self.GotoState("stateSleep");
                        else { self.WakeLevel++; self.GotoState("stateWakeUp"); }
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class harry
    {
        /// <summary>state hgame.harry.statePickBitOfGoyle: stop, the ingredient music, the pick anim; done → walking.</summary>
        public partial class statePickBitOfGoyle
        {
            static readonly string[] _begin = { "Begin" };
            static readonly Name GoylePickup = new Name("GoylePickup");
            public override string[] Labels => _begin;

            // Co-op: the lead performs the pickup while partners watch and leave with the party.
            public override void BeginState(Actor a)
            {
                if (((harry)a).PlayerIndex == 0) a.XLevel.BeginSoloSection(GoylePickup);
            }

            public override void EndState(Actor a)
            {
                if (((harry)a).PlayerIndex == 0) a.XLevel.EndSoloSection(GoylePickup);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (harry)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.StopAllMusic(0.0f);
                        self.PlayMusic("sm_Ingredient_Success_Music", 0.0f);
                        self.PlayAnim("PickBitOfGoyle", 1.0f, 0.2f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.bFinishPickBitOfGoyle = true;
                        self.GotoState("PlayerWalking");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.PuzzleTrigger: every fWaitTime it checks the puzzle's ElevatorMovers (PuzzleName)
    /// against KeyFrames by Tag; all in place opens the door (the movers of the Triggers tagged Event), else closes it.</summary>
    public partial class PuzzleTrigger
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (PuzzleName.IsNone) { Pieces = 0; return; }
            int Count = 0;
            foreach (var EM in AllActors<HP.Game.HP2.Engine.ElevatorMover>()) if (EM.PuzzleName == PuzzleName) Count++;
            Pieces = Count;
        }

        public virtual void MyOpenDoor()
        {
            if (bIsOpen) return;
            MyToggleDoor();
            bIsOpen = true;
        }

        public virtual void MyCloseDoor()
        {
            if (!bIsOpen) return;
            MyToggleDoor();
            bIsOpen = false;
        }

        /// <summary>hgame.PuzzleTrigger.MyToggleDoor: each Trigger tagged Event sends its own event once per Mover tagged
        /// with it (as written).</summary>
        public virtual void MyToggleDoor()
        {
            if (Event.IsNone) return;
            foreach (var t in AllActors<Trigger>(Event))
                foreach (var M in AllActors<Mover>(t.Event))
                    t.TriggerEvent(t.Event, null, null);
        }

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (Pieces == 0) return;
            fCurrTime += DeltaTime;
            if (fCurrTime < fWaitTime) return;
            fCurrTime = 0.0f;
            var Test = new int[16];
            foreach (var EM in AllActors<HP.Game.HP2.Engine.ElevatorMover>())
            {
                if (EM.PuzzleName != PuzzleName) continue;
                int I;
                for (I = 0; I < Pieces; I++) if (!EM.Tag.IsNone && EM.Tag == Tags[I]) break;
                if (I < Pieces && EM.KeyNum == KeyFrames[I]) Test[I] = 1;
            }
            bool DoOpen = true;
            for (int I = 0; I < Pieces; I++) if (Test[I] == 0) DoOpen = false;
            if (DoOpen) MyOpenDoor();
            else MyCloseDoor();
        }
    }
}
