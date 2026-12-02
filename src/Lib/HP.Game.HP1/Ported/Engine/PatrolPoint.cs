using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Engine
{
    /// <summary>
    /// Hand port of Engine.PatrolPoint (work/hp1/src/Engine/PatrolPoint.uc, KW version): chains of patrol points linked
    /// by tag, object name or (bStartOfUnlinkedChain) nearest-neighbour, with "fray spline" tangents for baseChar
    /// patrols.
    /// </summary>
    public partial class PatrolPoint
    {
        /// <summary>
        /// Engine.PatrolPoint.PreBeginPlay: look direction for pauses; link to the next point and tell it we precede it;
        /// without a previous point, initialise every unlinked point and adopt the one that links to us; then the spline
        /// tangent.
        /// </summary>
        public override void Global_PreBeginPlay()
        {
            if (pausetime > 0.0f) lookDir = ToVector(Rotation) * 200f;
            if (NextPatrolPoint == null) InitNextPatrolPoint();
            if (NextPatrolPoint != null) NextPatrolPoint.PrevPatrolPoint = this;
            if (PrevPatrolPoint == null)
            {
                foreach (var a in AllActors<PatrolPoint>())
                {
                    if (a.NextPatrolPoint == null)
                    {
                        a.InitNextPatrolPoint();
                        if (a.NextPatrolPoint == null) continue;
                    }
                    if (a.NextPatrolPoint == this)
                    {
                        PrevPatrolPoint = a;
                        break;
                    }
                }
            }
            CalcFraySplineTangent();
            base.Global_PreBeginPlay();
        }

        /// <summary>
        /// Engine.PatrolPoint.InitNextPatrolPoint: the next point by tag (Nextpatrol), else by object name; else, at the
        /// head of an unlinked chain with a link tag, link the whole chain nearest-first.
        /// </summary>
        public virtual void InitNextPatrolPoint()
        {
            if (!Nextpatrol.IsNone)
            {
                NextPatrolPoint = null;
                foreach (var p in AllActors<PatrolPoint>(Nextpatrol)) { NextPatrolPoint = p; break; }
            }
            else if (!NextPatrol_ObjectName.IsNone)
            {
                NextPatrolPoint = null;
                foreach (var p in AllActors<PatrolPoint>()) if (p.ObjectName == NextPatrol_ObjectName) { NextPatrolPoint = p; break; }
            }
            else if (bStartOfUnlinkedChain && !PatrolPointLinkTag.IsNone && NextPatrolPoint == null)
            {
                PatrolPoint CurrentPoint = this;
                while (true)
                {
                    float fClosestDist = 100000000f;
                    PatrolPoint ClosestActor = null;
                    foreach (var t in AllActors<PatrolPoint>())
                    {
                        if (t.PatrolPointLinkTag != PatrolPointLinkTag || t.NextPatrolPoint != null) continue;
                        float fDist = VSize(CurrentPoint.Location - t.Location);
                        if (fDist < fClosestDist)
                        {
                            fClosestDist = fDist;
                            ClosestActor = t;
                        }
                    }
                    if (ClosestActor == null) break;
                    CurrentPoint.NextPatrolPoint = ClosestActor;
                    ClosestActor.PrevPatrolPoint = CurrentPoint;
                    CurrentPoint = ClosestActor;
                }
            }
        }

        /// <summary>
        /// Engine.PatrolPoint.CalcFraySplineTangent: tangent toward the next point (first point), from the previous one
        /// (last point) or previous→next (inner points), or the point's orientation (bUseOrientationForSplineTan);
        /// tangent lengths from the neighbour distances (the inner points' incoming length is fetched lazily).
        /// </summary>
        public virtual void CalcFraySplineTangent()
        {
            if (PrevPatrolPoint == null && NextPatrolPoint == null) return;
            bHasSplineInfo = true;
            if (PrevPatrolPoint == null)
            {
                vFraySplineTangent = NextPatrolPoint.Location - Location;
                fTanLenOut = VSize(vFraySplineTangent);
                vFraySplineTangent = bUseOrientationForSplineTan ? ToVector(Rotation) : Normal(vFraySplineTangent);
                fTanLenIn = fTanLenOut;
            }
            else if (NextPatrolPoint == null)
            {
                vFraySplineTangent = Location - PrevPatrolPoint.Location;
                fTanLenOut = VSize(vFraySplineTangent);
                vFraySplineTangent = bUseOrientationForSplineTan ? ToVector(Rotation) : Normal(vFraySplineTangent);
            }
            else
            {
                fTanLenOut = VSize(NextPatrolPoint.Location - Location);
                vFraySplineTangent = bUseOrientationForSplineTan ? ToVector(Rotation) : Normal(NextPatrolPoint.Location - PrevPatrolPoint.Location);
            }
        }

        /// <summary>Engine.PatrolPoint.GetTanLenIn: lazily the previous point's outgoing length.</summary>
        public virtual float GetTanLenIn()
        {
            if (fTanLenIn == 0f) fTanLenIn = PrevPatrolPoint.GetTanLenOut();
            return fTanLenIn;
        }

        /// <summary>Engine.PatrolPoint.GetTanLenOut.</summary>
        public virtual float GetTanLenOut() => fTanLenOut;
    }
}
