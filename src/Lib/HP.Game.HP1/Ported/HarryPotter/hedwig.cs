using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.hedwig (work/hp1/src/HarryPotter/hedwig.uc), Harry's owl (Lev_Tut3b): hidden until
    /// triggered, then flies her station path (FindPath over the HPath network); at a station she may drop a scroll
    /// (BH_Idle1: HedwigsScroll, BH_Idle3: demoScroll) with a hoot, waits, and flies on — or vanishes (BH_Die).
    /// </summary>
    public partial class hedwig
    {
        /// <summary>state HarryPotter.hedwig.atStation.</summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.hedwig.atStation code (see the class summary).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hedwig)a;
                switch (pc)
                {
                    case 0:
                        self.testrot = new Rotator(0, 0, 0);
                        if (self.destP == null) return Stop; // accessed none in the original
                        if (self.destP.aiData[self.stationNumber].Behavior == baseStation.EBehavior.BH_Die)
                        {
                            self.Destroy();
                            return Stop;
                        }
                        if (self.destP.aiData[self.stationNumber].Behavior == baseStation.EBehavior.BH_Idle1)
                        {
                            self.PlaySound("HPSounds.critters2_sfx.owl_hoot2");
                            self.Spawn(typeof(HedwigsScroll), null, default, null, self.testrot);
                        }
                        if (self.destP.aiData[self.stationNumber].Behavior == baseStation.EBehavior.BH_Idle3)
                        {
                            self.PlaySound("HPSounds.critters2_sfx.owl_hoot3");
                            self.Spawn(typeof(demoscroll), null, default, null, self.testrot);
                        }
                        self.DesiredRotation = self.destP.Rotation;
                        goto case 1;
                    case 1: // loop:
                        self.Sleep(self.destP.aiData[self.stationNumber].PauseTime);
                        return 100;
                    case 100:
                        {
                            var d = self.destP.aiData[self.stationNumber];
                            self.stationDestination = d.stationDestination;
                            self.pathType = d.pathType;
                            self.firstPath = d.firstPath;
                            self.GotoState("patrol");
                            return Stop;
                        }
                }
                return Stop;
            }
        }

        /// <summary>auto state HarryPotter.hedwig.waitforTrigger: a trigger shows her and starts the patrol.</summary>
        public partial class waitforTrigger
        {
            /// <summary>HarryPotter.hedwig.waitforTrigger.Trigger.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                self.bHidden = false;
                self.GotoState("patrol");
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.hedwig.waitforTrigger code: sleep 2.4 s forever.</summary>
            public override int Code(Actor a, int pc)
            {
                a.Sleep(2.4f);
                return 1;
            }
        }

        /// <summary>state HarryPotter.hedwig.patrol.</summary>
        public new partial class patrol
        {
            /// <summary>
            /// HarryPotter.hedwig.patrol.startup: Harry; the station named stationDestination (foreach: destP stays the
            /// last node cast when none matches); navP = the node named firstPath (None when absent).
            /// </summary>
            public override void startup(baseChar s)
            {
                var self = (hedwig)s;
                self.P = StoryEngine.FirstPlayerHarry(self);
                self.navP = null; self.destP = null;
                foreach (var n in self.AllActors<NavigationPoint>())
                {
                    self.destP = n as baseStation;
                    if (self.destP != null && self.destP.ObjectName == self.stationDestination) break;
                }
                self.navP = null;
                foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
            }

            static readonly string[] _labels = { "Begin", "moveLoop", "idleLoop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.hedwig.patrol code: Tick on, flying, startup; no path: idle; 'fly'; moveLoop: next = FindPath;
            /// MoveTo navP (impart, 0.005 s) until within fNavPointColRadius; at the station PawnAtStation; on to next or
            /// idle ('fly', speech time, 0.5 s; bLoopPath restarts at firstPath). pc: 0 Begin, 1 moveLoop, 2 idleLoop,
            /// 100+ loop steps.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hedwig)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.startup();
                        self.PlayerHarry?.ClientMessage(self + " starting patrol");
                        if (self.firstPath.IsNone) goto case 2;
                        self.LoopAnim("fly");
                        goto case 1;
                    case 1: // moveLoop:
                        self.Next = self.FindPath(self.navP, self.stationDestination);
                        goto case 101;
                    case 101:
                        self.MoveTo(self.navP != null ? self.navP.Location : Vector.Zero);
                        return 102;
                    case 102:
                        self.impartInformation();
                        self.Sleep(0.005f);
                        return 103;
                    case 103:
                        if (!(VSize(self.Location - (self.navP != null ? self.navP.Location : Vector.Zero)) < self.fNavPointColRadius)) goto case 101;
                        if (self.destP != null && self.destP == self.navP)
                        {
                            int fv = self.FrameVersion;
                            self.PawnAtStation();
                            if (baseChar.Left(self, fv)) return Stop;
                        }
                        self.navP = self.Next as NavigationPoint;
                        if (self.navP == null) goto case 2;
                        self.Next = null;
                        goto case 1;
                    case 2: // idleLoop: while (true)
                        self.LoopAnim("fly");
                        self.impartInformation();
                        self.Sleep(self.SpeechTime);
                        return 104;
                    case 104:
                        self.SpeechTime = 0f;
                        self.Sleep(0.5f);
                        return 105;
                    case 105:
                        if (self.bLoopPath)
                        {
                            self.navP = null;
                            foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                            self.Next = null;
                            goto case 1;
                        }
                        goto case 2;
                }
                return Stop;
            }
        }
    }
}
