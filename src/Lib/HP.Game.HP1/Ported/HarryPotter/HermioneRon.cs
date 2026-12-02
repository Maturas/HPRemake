using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// The station walk shared by HarryPotter.HERMIONE and HarryPotter.RON (work/hp1/src/HarryPotter/HERMIONE.uc,
    /// RON.uc; both redeclare baseChar's patrol and atStation with the same code). On Lev5_Snare they are only cast in
    /// the exit cut scene; until then their auto patrol runs: with no station destination and no first path set, the
    /// look-ups leave navP None, and they run toward the origin until a wall stops them (m4_0 smoke trace: both run from
    /// their spots after 5 s).
    /// </summary>
    static class StationWalker
    {
        /// <summary>
        /// HERMIONE/RON patrol.startup: p = the first player baseHarry; destP = baseStation(navP) for each navigation
        /// point until its name equals stationDestination (a non-station reads None's name, so with no destination the
        /// first point matches); navP = the point named firstPath (None when the loop runs out: UE1 iterators clear it).
        /// </summary>
        public static void Startup(baseChar self)
        {
            self.P = StoryEngine.FirstPlayerHarry(self);
            self.navP = null;
            foreach (var n in self.AllActors<NavigationPoint>())
            {
                self.navP = n;
                self.destP = n as baseStation;
                Name nm = self.destP != null ? self.destP.ObjectName : Name.None;
                if (nm == self.stationDestination) break;
                self.navP = null;
            }
            self.navP = null;
            foreach (var n in self.AllActors<NavigationPoint>())
                if (n.ObjectName == self.firstPath) { self.navP = n; break; }
        }

        /// <summary>
        /// HERMIONE/RON patrol code: no Tick, walking, startup, 5 s, loop 'run'; then node by node: the next node toward
        /// the destination (FindPath), MoveTo the node (0.005 s pauses) until within 75, at the destination station
        /// atStation, else on to the next node.
        /// </summary>
        public static int Patrol(baseChar self, int pc)
        {
            switch (pc)
            {
                case 0:
                    self.Disable("Tick");
                    self.SetPhysics(EPhysics.PHYS_Walking);
                    { int fv = self.FrameVersion; self.startup(); if (fv != self.FrameVersion) return HP.Sim.StateNode.Stop; }
                    self.Sleep(5f);
                    return 10;
                case 10:
                    self.LoopAnim("run");
                    goto case 1;
                case 1: // moveLoop
                    self.Next = self.FindPath(self.navP, self.stationDestination);
                    goto case 11;
                case 11: // do { moveTo(navP.location); sleep(0.005); }
                    self.MoveTo(LocationOf(self.navP));
                    return 12;
                case 12:
                    self.Sleep(0.005f);
                    return 13;
                case 13: // until (vsize(location - navP.location) < 75)
                    if (!(VSize(self.Location - LocationOf(self.navP)) < 75f)) goto case 11;
                    if (self.destP == self.navP)
                    {
                        self.GotoState("atstation");
                        return HP.Sim.StateNode.Stop;
                    }
                    self.navP = self.Next as NavigationPoint;
                    self.Next = null;
                    goto case 1;
            }
            return HP.Sim.StateNode.Stop;
        }

        /// <summary>
        /// HERMIONE/RON atStation code: a BH_Die station destroys the actor; else rotating physics toward the station's
        /// rotation, then forever: pause, take the station's next destination/path and patrol.
        /// </summary>
        public static int AtStation(baseChar self, int pc)
        {
            var d = self.destP != null ? self.destP.aiData[self.stationNumber] : default;
            switch (pc)
            {
                case 0:
                    if (d.Behavior == baseStation.EBehavior.BH_Die)
                    {
                        self.Destroy();
                        if (self.bDeleteMe) return HP.Sim.StateNode.Stop;
                    }
                    self.SetPhysics(EPhysics.PHYS_Rotating);
                    self.DesiredRotation = self.destP != null ? self.destP.Rotation : default;
                    goto case 1;
                case 1: // loop
                    self.Sleep(d.PauseTime);
                    return 2;
                case 2:
                    self.stationDestination = d.stationDestination;
                    self.pathType = d.pathType;
                    self.firstPath = d.firstPath;
                    self.GotoState("patrol");
                    return HP.Sim.StateNode.Stop;
            }
            return HP.Sim.StateNode.Stop;
        }
    }

    /// <summary>Hand port of HarryPotter.HERMIONE (states atStation, patrol with startup, Idle).</summary>
    public partial class HERMIONE
    {
        /// <summary>state HarryPotter.HERMIONE.atStation.</summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            /// <summary>HarryPotter.HERMIONE.atStation code (see StationWalker.AtStation).</summary>
            public override int Code(Actor a, int pc) => StationWalker.AtStation((baseChar)a, pc);
        }

        /// <summary>auto state HarryPotter.HERMIONE.patrol.</summary>
        public new partial class patrol
        {
            /// <summary>HarryPotter.HERMIONE.patrol.startup (see StationWalker.Startup).</summary>
            public override void startup(baseChar self) => StationWalker.Startup(self);
            static readonly string[] _labels = { "Begin", "moveLoop" };
            public override string[] Labels => _labels;
            /// <summary>HarryPotter.HERMIONE.patrol code (see StationWalker.Patrol).</summary>
            public override int Code(Actor a, int pc) => StationWalker.Patrol((baseChar)a, pc);
        }

        /// <summary>state HarryPotter.HERMIONE.Idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.HERMIONE.Idle code: wait for the anim, loop 'Breathe' (tween 0.5), again.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                    case 1:
                        a.FinishAnim();
                        return 2;
                    case 2:
                        a.LoopAnim("Breathe", 1f, 0.5f);
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of HarryPotter.RON (states atStation, patrol with startup).</summary>
    public partial class RON
    {
        /// <summary>state HarryPotter.RON.atStation.</summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            /// <summary>HarryPotter.RON.atStation code (see StationWalker.AtStation).</summary>
            public override int Code(Actor a, int pc) => StationWalker.AtStation((baseChar)a, pc);
        }

        /// <summary>auto state HarryPotter.RON.patrol.</summary>
        public new partial class patrol
        {
            /// <summary>HarryPotter.RON.patrol.startup (see StationWalker.Startup).</summary>
            public override void startup(baseChar self) => StationWalker.Startup(self);
            static readonly string[] _labels = { "Begin", "moveLoop" };
            public override string[] Labels => _labels;
            /// <summary>HarryPotter.RON.patrol code (see StationWalker.Patrol).</summary>
            public override int Code(Actor a, int pc) => StationWalker.Patrol((baseChar)a, pc);
        }
    }
}
