using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.7: Hedwig (Ch4Spongify, Grounds_hub, PrivetDr, Credits) — breathes, takes off and follows one of her spline paths;
// captured by cut scenes (except the credits' one). Golden: h2_7 ch4_arrival (CutIdle 54, stateIdle 2277).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.Hedwig.</summary>
    public partial class Hedwig
    {
        /// <summary>hgame.Hedwig.PreBeginPlay: Characters', home, a dummy current path, the breathing loop.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            vHome = Location;
            HedwigCurrentPath = new Name("dummyPath");
            LoopAnim(new Name("Breathe"));
        }

        public override void Global_OnEvent(Name EventName)
        {
            if (EventName == "ActionDone") SetMyTimer();
        }

        /// <summary>hgame.Hedwig.SetMyTimer: a random wait between the two limits, or the given time.</summary>
        public virtual void SetMyTimer(float Time = 0f)
        {
            int minTimer = shortestTimeBetweenSpells, maxTimer = longestTimeBetweenSpells;
            if (Time == 0f) SetTimer(minTimer + Rand(maxTimer - minTimer), false);
            else SetTimer(Time, false);
        }

        public virtual void StopOnSpline() => IPSpeed = 1E-06f;
        public virtual void ContinueOnSpline() => IPSpeed = 0f;

        /// <summary>hgame.Hedwig.GotoNewPath: the only path, or a random other one of the (up to five) paths.</summary>
        public virtual void GotoNewPath()
        {
            Name singlePath = default;
            int numPaths = 0;
            for (int i = 0; i < 5; i++)
                if (!HedwigPaths[i].IsNone) { numPaths++; singlePath = HedwigPaths[i]; }
            switch (numPaths)
            {
                case 0: break;   // the original logs that a path name is missing
                case 1: HedwigCurrentPath = singlePath; break;
                default:
                    int select = Rand(5);
                    while (HedwigPaths[select] == HedwigCurrentPath) select = Rand(5);
                    HedwigCurrentPath = HedwigPaths[select];
                    break;
            }
            FollowSplinePath(HedwigCurrentPath, SplineSpeed, 0f);
        }

        public override void PlayerCutCapture()
        {
            if (!string.Equals(CutName, "CreditsHedwig", StringComparison.OrdinalIgnoreCase)) GotoState("CutIdle");
        }

        public override void PlayerCutRelease() => GotoState("stateIdle");

        public override void Global_Tick(float DeltaTime) => base.Global_Tick(DeltaTime);

        /// <summary>state stateIdle (auto): unless bDoNothingAtStartup: breathe 2 s, take off, a new path.</summary>
        public new partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Hedwig)a;
                switch (pc)
                {
                    case 0:
                        if (self.bDoNothingAtStartup) return Stop;
                        self.LoopAnim(new Name("Breathe"));
                        self.Sleep(2.0f);
                        return 1;
                    case 1:
                        self.LoopAnim(new Name("takeoff"));
                        self.GotoNewPath();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state CutIdle: controllers gone, stopped.</summary>
        public partial class CutIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                ((Pawn)a).DestroyControllers();
                a.Acceleration = Vector.Zero;
                a.Velocity = Vector.Zero;
                return Stop;
            }
        }

        /// <summary>state patrolFollowSpline: leaving it (Super(Pawn).EndState: the spline manager goes) flies on and sets
        /// a new timer; its timer re-arms 3 s.</summary>
        public new partial class patrolFollowSpline
        {
            public override void EndState(Actor a)
            {
                var self = (Hedwig)a;
                if (self.SplineManager != null)   // Engine.Pawn.patrolFollowSpline.EndState
                {
                    self.SplineManager.Destroy();
                    self.SplineManager = null;
                    self.IPSpeed = 0f;
                }
                self.SetPhysics(EPhysics.PHYS_Flying);
                self.SetMyTimer(0f);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) => Stop;   // Begin: (empty)

            public override void Tick(Actor a, float DeltaTime) => ((Hedwig)a).Global_Tick(DeltaTime);
            public override void Timer(Actor a) => ((Hedwig)a).SetMyTimer(3.0f);
        }
    }
}
