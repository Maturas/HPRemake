using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of HP2's Engine.PatrolPoint (KW v79): links to the next point by object name (or, for the start of an
    /// unlinked chain, to the nearest free point of the same link tag, repeatedly), the back link, the look direction of a
    /// pause point and the Fray spline tangent used by hgame.HPawn.MoveTo_FraySpline.
    /// </summary>
    public partial class PatrolPoint
    {
        /// <summary>Engine.PatrolPoint.PreBeginPlay.</summary>
        public override void Global_PreBeginPlay()
        {
            if (PauseTime > 0f) lookDir = Rotation.Vector() * 200f;
            if (NextPatrolPoint == null) InitNextPatrolPoint();
            if (NextPatrolPoint != null) NextPatrolPoint.PrevPatrolPoint = this;
            if (PrevPatrolPoint == null)
            {
                foreach (var A in AllActors<PatrolPoint>())
                {
                    if (A.NextPatrolPoint == null)
                    {
                        A.InitNextPatrolPoint();
                        if (A.NextPatrolPoint == null) continue;
                    }
                    if (A.NextPatrolPoint == this) { PrevPatrolPoint = A; break; }
                }
            }
            CalcFraySplineTangent();
            base.Global_PreBeginPlay();
        }

        /// <summary>Engine.PatrolPoint.InitNextPatrolPoint.</summary>
        public virtual void InitNextPatrolPoint()
        {
            if (!NextPatrol_ObjectName.IsNone)
            {
                // foreach AllActors(class'PatrolPoint', NextPatrolPoint) ... break: the iterator variable keeps the last
                // point visited when no name matches.
                foreach (var p in AllActors<PatrolPoint>())
                {
                    NextPatrolPoint = p;
                    if (p.ObjectName == NextPatrol_ObjectName) break;
                }
            }
            else if (bStartOfUnlinkedChain && !PatrolPointLinkTag.IsNone && NextPatrolPoint == null)
            {
                var current = this;
                while (true)
                {
                    float best = 100000000f;
                    PatrolPoint closest = null;
                    foreach (var p in AllActors<PatrolPoint>())
                    {
                        if (p.PatrolPointLinkTag != PatrolPointLinkTag || p.NextPatrolPoint != null) continue;
                        float d = (current.Location - p.Location).Size();
                        if (d < best) { best = d; closest = p; }
                    }
                    if (closest == null) break;
                    current.NextPatrolPoint = closest;
                    closest.PrevPatrolPoint = current;
                    current = closest;
                }
            }
        }

        /// <summary>Engine.PatrolPoint.CalcFraySplineTangent.</summary>
        public virtual void CalcFraySplineTangent()
        {
            if (PrevPatrolPoint == null && NextPatrolPoint == null) return;
            bHasSplineInfo = true;
            if (PrevPatrolPoint == null)
            {
                vFraySplineTangent = NextPatrolPoint.Location - Location;
                fTanLenOut = vFraySplineTangent.Size();
                vFraySplineTangent = bUseOrientationForSplineTan ? Rotation.Vector() : vFraySplineTangent.SafeNormal();
                fTanLenIn = fTanLenOut;
            }
            else if (NextPatrolPoint == null)
            {
                vFraySplineTangent = Location - PrevPatrolPoint.Location;
                fTanLenOut = vFraySplineTangent.Size();
                vFraySplineTangent = bUseOrientationForSplineTan ? Rotation.Vector() : vFraySplineTangent.SafeNormal();
            }
            else
            {
                fTanLenOut = (NextPatrolPoint.Location - Location).Size();
                vFraySplineTangent = bUseOrientationForSplineTan ? Rotation.Vector() : (NextPatrolPoint.Location - PrevPatrolPoint.Location).SafeNormal();
            }
        }

        /// <summary>Engine.PatrolPoint.GetTanLenIn: the previous point's out length when not set.</summary>
        public virtual float GetTanLenIn()
        {
            if (fTanLenIn == 0f) fTanLenIn = PrevPatrolPoint.GetTanLenOut();
            return fTanLenIn;
        }

        /// <summary>Engine.PatrolPoint.GetTanLenOut.</summary>
        public virtual float GetTanLenOut() => fTanLenOut;
    }
}
