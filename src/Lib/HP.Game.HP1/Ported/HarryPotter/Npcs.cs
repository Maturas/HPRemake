using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>Hand port of HarryPotter.FILCH (work/hp1/src/HarryPotter/FILCH.uc): sweeps, warns Harry once when close.</summary>
    public partial class FILCH
    {
        /// <summary>HarryPotter.FILCH.PostBeginPlay: find Harry, walk physics, breathe, not warned, state 'wait'.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            P = StoryEngine.FirstPlayerHarry(this);
            SetPhysics(EPhysics.PHYS_Walking);
            LoopAnim("Breathe");
            warned = false;
            GotoState("wait");
        }

        /// <summary>HarryPotter.FILCH.PlaySweepSound (anim notify): the broom sound, volume 0.5, radius 300.</summary>
        public virtual void PlaySweepSound() => PlaySound("HPSounds.critters2_sfx.FIL_SWEEP", Volume: 0.5f, Radius: 300f);

        /// <summary>HarryPotter.FILCH.Timer (the warning line has played): breathe, back to 'wait'.</summary>
        public override void Global_Timer()
        {
            LoopAnim("Breathe", 1f, 0.5f);
            GotoState("wait");
        }

        /// <summary>auto state HarryPotter.FILCH.wait.</summary>
        public partial class Wait
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.FILCH.wait state code: after each cycle pick breathe (40%), sweep (40% of the rest) or look by
            /// FRand (draw order kept); Harry within 75 and not yet warned: talk, say1 for its duration (Timer), 'talk'.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (FILCH)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (self.FRand() < 0.4f) self.LoopAnim("Breathe", 1f, 0.5f);
                        else if (self.FRand() < 0.8f) self.LoopAnim("Sweep", 1f, 0.5f);
                        else self.LoopAnim("Look", 1f, 0.5f);
                        if (VSize(self.Location - LocOf(self.P)) < 75f && !self.warned)
                        {
                            self.warned = true;
                            self.LoopAnim("Talk", 1f, 0.5f);
                            self.SetTimer(self.GetSoundDuration(self.say1), false);
                            self.PlaySound(self.say1);
                            self.GotoState("talk");
                            return Stop;
                        }
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.FILCH.talk: keep turning toward Harry until the Timer ends the line.</summary>
        public partial class Talk
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (FILCH)a;
                if (pc <= 2)
                {
                    self.TurnToward(self.P);
                    return 1;
                }
                return Stop;
            }
        }

        internal static Vector LocOf(Actor a) => a != null ? a.Location : Vector.Zero;
    }

    /// <summary>Hand port of HarryPotter.ghost (work/hp1/src/HarryPotter/Ghost.uc): drifts toward Harry, then away.</summary>
    public partial class Ghost
    {
        /// <summary>auto state HarryPotter.ghost.patrol (replaces baseChar's patrol).</summary>
        public new partial class patrol
        {
            /// <summary>HarryPotter.ghost.patrol.startup: find Harry; translucent.</summary>
            public override void startup(baseChar s)
            {
                var self = (Ghost)s;
                self.P = StoryEngine.FirstPlayerHarry(self);
                self.Style = ERenderStyle.STY_Translucent;
            }

            /// <summary>
            /// HarryPotter.ghost.patrol.Tick: approach Harry at 100 uu/s until within 300, then drift along a random
            /// horizontal direction until more than 5000 away. (Harry None before startup reads as the origin, like the
            /// original's Accessed None.)
            /// </summary>
            public override void Tick(Actor a, float deltaTime)
            {
                var self = (Ghost)a;
                Vector pl = FILCH.LocOf(self.P);
                if (self.approachingHarry)
                {
                    self.MoveSmooth(Normal(pl - self.Location) * (deltaTime * 100f));
                    self.facedir = pl;
                    if (VSize(self.Location - pl) < 300f)
                    {
                        self.approachingHarry = false;
                        self.randvector = self.VRand();
                        self.randvector.Z = 0f;
                        self.facedir = self.randvector * 1000000f + self.Location;
                    }
                }
                else
                {
                    self.MoveSmooth(Normal(self.randvector) * (deltaTime * 100f));
                    if (VSize(self.Location - pl) > 5000f) self.approachingHarry = true;
                }
            }

            static readonly string[] _labels = { "Begin", "moveLoop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.ghost.patrol state code: no Tick for idleSleep seconds, then flying, startup, approach Harry,
            /// 'float'; every 0.11 s turn toward facedir.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Ghost)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Tick");
                        self.Sleep(self.idleSleep);
                        return 10;
                    case 10:
                        self.Enable("Tick");
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.startup();
                        self.approachingHarry = true;
                        self.LoopAnim("float");
                        goto case 1;
                    case 1:
                        self.Sleep(0.11f);
                        return 11;
                    case 11:
                        self.TurnTo(self.facedir);
                        return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of HarryPotter.fred (work/hp1/src/HarryPotter/fred.uc): optional merchant on bump.</summary>
    public partial class fred
    {
        /// <summary>
        /// HarryPotter.fred.Bump: a merchant bumped by Harry with enough beans plays its sale scene (cut-scene mode,
        /// trigger saleScene, take the price) once; otherwise baseChar's bump lines.
        /// </summary>
        public override void Global_Bump(Actor Other)
        {
            if (Other == PlayerHarry && merchant)
            {
                PlayerHarry.ClientMessage("merchant");
                if (PlayerHarry.numBeans >= salePrice)
                {
                    var hud = PlayerHarry.CutHud();
                    if (hud != null) hud.bCutSceneMode = true;
                    TriggerEvent(saleScene, this, this);
                    PlayerHarry.AddBeans(-salePrice);
                    merchant = false;
                    return;
                }
            }
            base.Global_Bump(Other);
        }
    }

    /// <summary>Hand port of HarryPotter.gen_male_0 (students).</summary>
    public partial class gen_male_0
    {
        /// <summary>HarryPotter.gen_male_0.respondToStation: a BH_die station removes the student.</summary>
        public override void respondToStation()
        {
            if (destP.aiData[stationNumber].Behavior == baseStation.EBehavior.BH_Die) Destroy();
        }
    }

    /// <summary>Hand port of HarryPotter.gen_fem_0 (students).</summary>
    public partial class gen_fem_0
    {
        /// <summary>HarryPotter.gen_fem_0.respondToStation: a BH_die station removes the student.</summary>
        public override void respondToStation()
        {
            if (destP.aiData[stationNumber].Behavior == baseStation.EBehavior.BH_Die) Destroy();
        }
    }
}

namespace HP.Game.HP1.Tut1
{
    /// <summary>Hand port of Tut1.Tut1Dumbledore (work/hp1/src/Tut1/Tut1Dumbledore.uc).</summary>
    public partial class Tut1Dumbledore
    {
        /// <summary>Tut1.Tut1Dumbledore.PostBeginPlay: breathe (no tween).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("breath", 1.0f, 0.0f);
        }

        /// <summary>Tut1.Tut1Dumbledore.xxxBump ("not used anymore": nothing calls it): Harry bumping starts TalkingToHarry.</summary>
        public virtual void xxxBump(Actor Other)
        {
            if (!(Other is baseHarry)) return;
            GotoState("TalkingToHarry");
        }

        /// <summary>state Tut1.Tut1Dumbledore.TalkingToHarry (only reachable from xxxBump).</summary>
        public partial class TalkingToHarry
        {
            static readonly string[] _labels = { "Begin", "randomTalk" };
            public override string[] Labels => _labels;

            /// <summary>
            /// The bump dialog (6 s per line, Harry held in CutIdleing, cut-scene mode), once; later a random line.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Dumbledore)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("bump");
                        if (self.bDidIntroDialog) goto case 1;
                        { var hud = self.PlayerHarry.CutHud(); if (hud != null) hud.bCutSceneMode = true; }
                        self.curDialogLine = 0;
                        self.PlayerHarry.CutDoIdle();
                        goto case 10;
                    case 10:
                        if (!string.IsNullOrEmpty(self.bumpDialog[self.curDialogLine]))
                        {
                            self.PlayerHarry.ReceiveIconMessage(ObjRef.None, self.bumpDialog[self.curDialogLine], 6.0f);
                            self.Sleep(6.0f);
                            return 11;
                        }
                        { var hud = self.PlayerHarry.CutHud(); if (hud != null) hud.bCutSceneMode = false; }
                        self.bDidIntroDialog = true;
                        self.PlayerHarry.CutRelease();
                        self.Sleep(3.0f);
                        return 12;
                    case 11:
                        self.curDialogLine++;
                        goto case 10;
                    case 12:
                        self.Enable("bump");
                        self.GotoState("");
                        return Stop;
                    case 1: // randomTalk:
                        self.PlayerHarry.ReceiveIconMessage(ObjRef.None, self.randomDialog[UScript.Int(self.FRand() * 3f)], 6.0f);
                        self.Sleep(6.0f);
                        return 13;
                    case 13:
                        self.Enable("bump");
                        self.GotoState("");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of Tut1.Tut1Ron (work/hp1/src/Tut1/Tut1Ron.uc).</summary>
    public partial class Tut1Ron
    {
        /// <summary>Tut1.Tut1Ron.PostBeginPlay: breathe (no tween).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("breath", 1.0f, 0.0f);
        }

        /// <summary>Tut1.Tut1Ron.Bump: nothing (the TalkingToHarry hand-off is commented out in the original).</summary>
        public override void Global_Bump(Actor Other) { }

        /// <summary>state Tut1.Tut1Ron.TalkingToHarry (unreachable in the shipped script).</summary>
        public partial class TalkingToHarry
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Ron)a;
                switch (pc)
                {
                    case 0:
                        if (self.bDidIntroDialog) { self.GotoState(""); return Stop; }
                        self.Disable("bump");
                        self.curDialogLine = 0;
                        self.PlayerHarry.forceHarryLook(self);
                        goto case 10;
                    case 10:
                        if (!string.IsNullOrEmpty(self.bumpDialog[self.curDialogLine]))
                        {
                            self.PlayerHarry.ReceiveIconMessage(ObjRef.None, self.bumpDialog[self.curDialogLine], 6.0f);
                            self.Sleep(6.0f);
                            return 11;
                        }
                        self.bDidIntroDialog = true;
                        self.PlayerHarry.freeHarry();
                        self.Sleep(3.0f);
                        return 12;
                    case 11:
                        self.curDialogLine++;
                        goto case 10;
                    case 12:
                        self.Enable("bump");
                        self.GotoState("");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
