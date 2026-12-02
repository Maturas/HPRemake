using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.QuidPlayer (work/hp1/src/HarryPotter/QuidPlayer.uc), the Quidditch roles (M4.10): the
    /// other players are the "team AI". Path flying, touch/hit, Trigger and the Fly state are with the broom chunk
    /// (Ported/Broom/BroomChases.cs). The role states only vary the idle animations (Goalie, BEATER, Chaser). The opposing
    /// Seeker chases the snitch while it is visible (Seeker_Pursue: flying physics, speed 250/350/700 by distance) and
    /// flies a return path back (Seeker_GetBackOnPath, which keeps the Seeker code: it re-pursues as soon as it sees the
    /// snitch).
    /// Not modelled by the scaffold: "Goalie/BEATER/Chaser extends Fly" and "Seeker_GetBackOnPath extends Seeker" —
    /// the inherited functions and code are given to those states here.
    /// </summary>
    public partial class QuidPlayer
    {
        static void FlyBegin(QuidPlayer self)
        {
            self.LoopAnim("Fly");
            self.FlyOnPath(self.PathToFly);
        }

        static void FlyEnd(QuidPlayer self)
        {
            self.StopFlyingOnPath();
            self.LoopAnim("Hover", 1f, 0.5f);
        }

        static readonly string[] _loopLabels = { "begin", "loop" };

        /// <summary>
        /// FinishAnim in the idle loops. Not the original (runaway guard): when the animation cannot run (a sequence the
        /// mesh lacks, no animation data) FinishAnim does not wait and the loop would never yield; UE1 aborts such a
        /// runaway script, here the loop waits one tick instead.
        /// </summary>
        static void FinishAnimOrTick(QuidPlayer self)
        {
            self.FinishAnim();
            if (self.LatentAction == 0) self.Sleep(0f);
        }

        /// <summary>state HarryPotter.QuidPlayer.Goalie (extends Fly): idles Fly 30 % / Look / Starfish.</summary>
        public partial class Goalie
        {
            public override void BeginState(Actor a) => FlyBegin((QuidPlayer)a);
            public override void EndState(Actor a) => FlyEnd((QuidPlayer)a);
            public override string[] Labels => _loopLabels;
            public override int Code(Actor a, int pc)
            {
                var self = (QuidPlayer)a;
                switch (pc)
                {
                    case 0:
                    case 1: FinishAnimOrTick(self); return 100;
                    case 100:
                        if (self.FRand() < 0.3f) self.LoopAnim("Fly", 1f, 0.5f);
                        else if (self.FRand() < 0.6f) self.LoopAnim("Look", 1f, 0.5f);
                        else self.LoopAnim("Starfish", 1f, 0.5f);
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.QuidPlayer.BEATER (extends Fly): code sleeps.</summary>
        public partial class BEATER
        {
            public override void BeginState(Actor a) => FlyBegin((QuidPlayer)a);
            public override void EndState(Actor a) => FlyEnd((QuidPlayer)a);
            public override string[] Labels => _loopLabels;
            public override int Code(Actor a, int pc)
            {
                a.Sleep(5f);
                return 1;
            }
        }

        /// <summary>state HarryPotter.QuidPlayer.Chaser (extends Fly): mostly Fly; sometimes catch, hold 3 s and throw.</summary>
        public partial class Chaser
        {
            static readonly string[] _labels = { "begin", "loop", "catch" };
            public override void BeginState(Actor a) => FlyBegin((QuidPlayer)a);
            public override void EndState(Actor a) => FlyEnd((QuidPlayer)a);
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (QuidPlayer)a;
                switch (pc)
                {
                    case 0:
                    case 1: FinishAnimOrTick(self); return 100;
                    case 100:
                        if (self.FRand() < 0.9f) self.LoopAnim("Fly", 1f, 0.5f);
                        else if (self.FRand() < 0.92f)
                        {
                            self.LoopAnim("Catch_right", 1f, 0.5f);
                            goto case 2;
                        }
                        else self.LoopAnim("Look", 1f, 0.5f);
                        goto case 1;
                    case 2: FinishAnimOrTick(self); return 101;
                    case 101: self.LoopAnim("Hold_right", 1f, 0.5f); FinishAnimOrTick(self); return 102;
                    case 102: self.Sleep(3f); return 103;
                    case 103: self.LoopAnim("throw_right", 1f, 0.5f); goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>The Seeker code (also run by Seeker_GetBackOnPath): pursue a visible look-for target once off the intro path.</summary>
        static int SeekerCode(QuidPlayer self, int pc)
        {
            const int Stop = HP.Sim.StateNode.Stop;
            switch (pc)
            {
                case 0:
                case 1: FinishAnimOrTick(self); return 100;
                case 100:
                    if (self.LookForTarget != null && !self.LookForTarget.bHidden && self.PathToFly != self.Path_Intro)
                    {
                        self.GotoState("Seeker_Pursue");
                        return Stop;
                    }
                    if (self.FRand() < 0.3f) self.LoopAnim("Fly", 1f, 0.5f);
                    else if (self.FRand() < 0.6f) self.LoopAnim("Look", 1f, 0.5f);
                    return 1;
            }
            return Stop;
        }

        /// <summary>state HarryPotter.QuidPlayer.Seeker.</summary>
        public partial class Seeker
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidPlayer)a;
                self.LoopAnim("Fly");
                self.FlyOnPath(self.PathToFly, self.iReturnPoint);
            }
            public override void EndState(Actor a) => ((QuidPlayer)a).StopFlyingOnPath();
            public override string[] Labels => _loopLabels;
            public override int Code(Actor a, int pc) => SeekerCode((QuidPlayer)a, pc);
        }

        /// <summary>state HarryPotter.QuidPlayer.Seeker_Pursue: flying physics; steer at the target, speed by distance.</summary>
        public partial class Seeker_Pursue
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidPlayer)a;
                self.LoopAnim("Fly", 1f, 0.5f);
                self.SetPhysics(EPhysics.PHYS_Flying);
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidPlayer)a;
                if (self.LookForTarget == null || self.LookForTarget.bHidden)
                {
                    self.GotoState("Seeker_GetBackOnPath");
                    if (self.LookForTarget == null) return;   // Accessed None in the original
                }
                Vector TargetDir = self.LookForTarget.Location - self.Location;
                self.DesiredRotation = ToRotator(TargetDir);
                GetAxes(self.Rotation, out var X, out _, out _);
                self.Acceleration = X * 200000f;
                float d = VSize(TargetDir);
                self.AirSpeed = d < 200f ? 250f : d < 300f ? 350f : 700f;
                self.DesiredSpeed = self.AirSpeed;
            }

            public override string[] Labels => _loopLabels;
            public override int Code(Actor a, int pc)
            {
                a.Sleep(0.5f);
                return 1;
            }
        }

        /// <summary>state HarryPotter.QuidPlayer.Seeker_GetBackOnPath (extends Seeker): a return path to the second-closest point.</summary>
        public partial class Seeker_GetBackOnPath
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidPlayer)a;
                if (self.PathToFly.IsNone)
                {
                    self.GotoState("Seeker");
                    return;
                }
                BuildReturnPath(self, self.PathToFly, ref self.ReturnPath, out self.iReturnPoint, out var end);
                if (end == null)
                {
                    self.GotoState("Seeker");
                    return;
                }
                self.SetCollision(true, false, false);
                self.bCollideWorld = false;
                self.bInterpolating = true;
                self.SetPhysics(EPhysics.PHYS_None);
                self.IM = (InterpolationManager)self.Spawn(typeof(InterpolationManager), self);
                self.IM?.Init(end, 1f, false);
            }

            public override void EndState(Actor a) => ((QuidPlayer)a).StopFlyingOnPath();

            public override void FinishedInterpolation(Actor a, Actor Other)
            {
                var self = (QuidPlayer)a;
                if (self.IM != null)
                {
                    self.IM = null;
                    self.GotoState("Seeker");
                }
            }

            public override string[] Labels => _loopLabels;
            public override int Code(Actor a, int pc) => SeekerCode((QuidPlayer)a, pc);
        }

        /// <summary>
        /// The return path of HarryPotter.QuidPlayer.Seeker_GetBackOnPath (built like Hub2.QuidditchPawn.GetBackOnPath's):
        /// the second-closest point of the path (the closest when there is one point) as the end point (its location,
        /// rotation, speed and control points), the flier's location/rotation/speed as the start, control points ±1000
        /// along its facing; two DynamicInterpolationPoints linked both ways, reused across calls.
        /// </summary>
        static void BuildReturnPath(Pawn self, Name path, ref DynamicInterpolationPoint[] ReturnPath, out int iReturnPoint, out InterpolationPoint end)
        {
            InterpolationPoint closest = null, second = null;
            float fClosest = 999999f, fSecond = 999999f;
            int iClosest = 0, iSecond = 0;
            foreach (var i in self.AllActors<InterpolationPoint>(path))
            {
                float d = VSize(self.Location - i.Location);
                if (d < fClosest)
                {
                    fSecond = fClosest; second = closest; iSecond = iClosest;
                    closest = i; fClosest = d; iClosest = i.Position;
                }
                else if (d < fSecond)
                {
                    second = i; fSecond = d; iSecond = i.Position;
                }
            }
            if (second == null) { second = closest; iSecond = iClosest; }
            iReturnPoint = iSecond;
            end = null;
            if (second == null) return;
            if (ReturnPath == null) ReturnPath = new DynamicInterpolationPoint[2];
            if (ReturnPath[1] == null)
            {
                ReturnPath[1] = self.Spawn<DynamicInterpolationPoint>();
                if (ReturnPath[1] == null) return;
                ReturnPath[1].Tag = ReturnPath[1].ObjectName;
                ReturnPath[1].Position = 1;
                ReturnPath[1].bEndOfPath = true;
            }
            var r1 = ReturnPath[1];
            r1.SetLocation(second.Location);
            r1.SetRotation(second.Rotation);
            r1.DesiredSpeed = second.DesiredSpeed;
            r1.StartControlPoint = second.StartControlPoint;
            r1.EndControlPoint = second.EndControlPoint;
            if (ReturnPath[0] == null)
            {
                var r0n = self.Spawn<DynamicInterpolationPoint>(null, r1.Tag);
                if (r0n == null) return;
                ReturnPath[0] = r0n;
                r0n.Position = 0;
                r0n.bEndOfPath = false;
                r0n.Next = r1; r0n.Prev = r1;
                r1.Next = r0n; r1.Prev = r0n;
            }
            var r0 = ReturnPath[0];
            r0.SetLocation(self.Location);
            r0.SetRotation(self.Rotation);
            r0.DesiredSpeed = VSize(self.Velocity);
            GetAxes(self.Rotation, out var X, out _, out _);
            r0.StartControlPoint = 1000.0f * X;
            r0.EndControlPoint = -1000.0f * X;
            end = r1;
        }
    }
}
