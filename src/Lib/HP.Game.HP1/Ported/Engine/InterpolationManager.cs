using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Engine
{
    /// <summary>
    /// Hand port of Engine.InterpolationManager (work/hp1/src/Engine/InterpolationManager.uc; native class, HP1/KW
    /// addition): spawned owned by an actor that flies along a path of InterpolationPoints (BroomHarry, QuidPlayer and
    /// QuidditchPawn FlyOnPath). Its native physics moves the owner (M4.8, docs/milestones/M4.8.md §2).
    /// </summary>
    public partial class InterpolationManager
    {
        /// <summary>Engine.InterpolationManager.SetPause.</summary>
        public virtual void SetPause(float F)
        {
            RemainingPause = F;
            StartPause = F;
        }

        /// <summary>Engine.InterpolationManager.Init: start toward D at Rate; optionally jump to the previous point first.</summary>
        public virtual void Init(InterpolationPoint D, float Rate, bool bJumpToStart)
        {
            Dest = D;
            PhysRate = Rate;
            PhysAlpha = 0f;
            RemainingPause = D != null ? D.Pause[0] : 0f;   // Accessed None reads 0
            PauseNum = 0;
            if (bJumpToStart && Dest != null && Dest.Prev != null)
            {
                Dest = Dest.Prev;
                InstantMove();
                bInstantMove = false;
                Dest = Dest.Next;
            }
            SetStartParameters();
        }

        /// <summary>Engine.InterpolationManager.FinishedInterpolation: tell the owner, then go away.</summary>
        public override void Global_FinishedInterpolation(Actor Other)
        {
            Owner?.FinishedInterpolation(Other);
            Destroy();
        }

        /// <summary>Engine.InterpolationManager.InstantMove: put the owner on Dest (location, rotation).</summary>
        public virtual void InstantMove()
        {
            if (Owner == null || Dest == null) return;
            Owner.SetLocation(Dest.Location);
            Owner.SetRotation(Dest.Rotation);
            GetAxes(Owner.Rotation, out OldDesiredX, out _, out OldDesiredZ);
            TurnRateX = Vector.Zero;
            TurnRateZ = Vector.Zero;
            UpdateCamera(1f);
            bInstantMove = true;
        }

        /// <summary>Engine.InterpolationManager.SetStartParameters: all of its body is commented out in HP1.</summary>
        public virtual void SetStartParameters() { }

        /// <summary>Engine.InterpolationManager.UpdateCamera: all of its body is commented out in HP1.</summary>
        public virtual void UpdateCamera(float Pct) { }

        /// <summary>
        /// AInterpolationManager::performPhysics (Engine.dll!0xf7880): moves the owner along the bezier segment Prev → Dest.
        /// Speed: the owner's IPSpeed when set, else the points' DesiredSpeed (blended toward Next's over the segment), as
        /// alpha rate speed / Dest.PathDist; with Dest.bConstantSpeed the alpha step is corrected once per step so the owner
        /// covers speed·dt (5 % tolerance). Pauses (Dest.Pause[PauseNum]) hold the owner. Past alpha 1 the rest of the time
        /// carries on after Dest.InterpolateEnd (next segment, pause or end of path). Owner Velocity = displacement / dt,
        /// clamped to 1.05·speed. Rotation: bFaceMoveDirection faces the move, else the rotation is blended Prev → Dest.
        /// **Approximation (owner, M4.8):** the native turn-rate smoothing (TurnRateX/Z, OldDesiredX/Z) and the view-target
        /// facing during pauses are not ported; the time used by a step that ends a segment is the alpha fraction of dt.
        /// </summary>
        public override void performPhysics(float DeltaSeconds)
        {
            var owner = Owner;
            if (owner == null || owner.bDeleteMe)
            {
                Destroy();
                return;
            }
            Vector startLoc = owner.Location;
            Vector startVel = owner.Velocity;
            float spd = 0f;
            float left = DeltaSeconds;
            int guard = 0;
            while (PhysRate != 0f && owner.bInterpolating && left > 0f && Dest != null && !bDeleteMe && guard++ < 16)
            {
                Vector iterLoc = owner.Location;
                float oldAlpha = PhysAlpha;
                float rate = 1f;
                bool pauseDone = false;
                float newAlphaRaw;
                // Speed along the segment.
                spd = 0f;
                if (owner.IPSpeed != 0f) spd = owner.IPSpeed;
                else if (Dest.Next != null)
                {
                    float cur = Dest.DesiredSpeed > 0f ? Dest.DesiredSpeed : owner.Velocity.Size();
                    if (Dest.Next.DesiredSpeed > 0f) spd = Dest.Next.DesiredSpeed * PhysAlpha + cur * (1f - PhysAlpha);
                    else if (Dest.DesiredSpeed > 0f) spd = Dest.DesiredSpeed;
                }
                if (spd > 0f) { if (Dest.PathDist > 0f) rate = spd / Dest.PathDist; }
                else
                {
                    float sc = Dest.StartControlPoint.Size();
                    rate = sc != 0f ? (Dest.EndControlPoint.Size() / sc - 1f) * PhysAlpha + 1f : 1f;
                }

                Vector newLoc = owner.Location;
                Rotator newRot = owner.Rotation;
                float stepTime = left;
                if (RemainingPause <= 0f)
                {
                    float dAlpha = rate * PhysRate * left;
                    newAlphaRaw = dAlpha + oldAlpha;
                    PhysAlpha = Clamp01(newAlphaRaw);
                    if (newAlphaRaw > 1f && dAlpha > 0f) stepTime = left * (1f - oldAlpha) / dAlpha;
                    newLoc = SegmentPosition(PhysAlpha);
                    if (Dest.bConstantSpeed && spd > 0f && PhysAlpha < 1f && !Dest.bInstantNextPath && stepTime > 0f)
                    {
                        float dist = (newLoc - iterLoc).Size();
                        float measured = dist / stepTime;
                        if (Math.Abs(measured - spd) > spd * 0.05f && measured > 0f)
                        {
                            newAlphaRaw = (stepTime * PhysRate * rate * spd) / measured + oldAlpha;
                            PhysAlpha = Clamp01(newAlphaRaw);
                            if (newAlphaRaw > 1f) stepTime = left * (1f - oldAlpha) / Math.Max(newAlphaRaw - oldAlpha, 1e-6f);
                            newLoc = SegmentPosition(PhysAlpha);
                        }
                    }
                    if (Dest.bFaceMoveDirection)
                    {
                        var d = newLoc - owner.Location;
                        if (!d.IsZero()) newRot = d.Rotation();
                    }
                    else newRot = SegmentRotation(PhysAlpha);
                }
                else
                {
                    // Pausing at Dest.
                    float rp = RemainingPause - left;
                    PhysAlpha = 0f;
                    newAlphaRaw = 0f;
                    RemainingPause = rp;
                    if (rp < 0f)
                    {
                        RemainingPause = 0f;
                        left = 0f;
                        pauseDone = true;
                    }
                    else left = 0f;
                }

                XLevel.MoveActor(owner, newLoc - owner.Location, newRot, out _);

                bool segmentEnded = false;
                if (PhysRate > 0f)
                {
                    if (newAlphaRaw > 1f)
                    {
                        PhysAlpha = 0f;
                        left = left - stepTime;
                        segmentEnded = true;
                    }
                    else if (pauseDone) segmentEnded = true;
                    else left = 0f;
                }
                else
                {
                    if (newAlphaRaw < 0f) { PhysAlpha = 1f; segmentEnded = true; }
                    else if (pauseDone) segmentEnded = true;
                    else left = 0f;
                }
                if (segmentEnded)
                {
                    var d = Dest;
                    if (d != null) d.InterpolateEnd(this, PhysRate > 0f);
                    else Global_FinishedInterpolation(null);
                    if (bInstantMove)
                    {
                        bInstantMove = false;
                        startLoc = owner.Location;
                    }
                }
            }
            if (owner.bDeleteMe || DeltaSeconds <= 0f) return;
            // Owner velocity from the displacement; never faster than 1.05 × the path speed.
            var delta = owner.Location - startLoc;
            float inv = 1f / DeltaSeconds;
            var vel = delta * inv;
            float vs = vel.Size();
            if (spd > 0f && spd * 1.05f < vs)
            {
                var target = startLoc + delta * (spd / vs);
                XLevel.MoveActor(owner, target - owner.Location, owner.Rotation, out _);
                vel = (owner.Location - startLoc) * inv;
            }
            owner.Velocity = vel;
            owner.Acceleration = (vel - startVel) * inv;
        }

        static float Clamp01(float f) => f < 0f ? 0f : (f > 1f ? 1f : f);

        /// <summary>
        /// AInterpolationPoint::GetInterpolatedPosition (!0xf66d0), position part: cubic bezier from the start point (Prev,
        /// or the owner where the segment has no Prev) with its StartControlPoint to Dest with its EndControlPoint.
        /// </summary>
        Vector SegmentPosition(float t)
        {
            Vector p0, c0;
            if (Dest.Prev != null) { p0 = Dest.Prev.Location; c0 = Dest.Prev.StartControlPoint; }
            else { p0 = Owner.Location; c0 = Vector.Zero; }
            if (Dest.bInstantNextPath) return Dest.Location;
            float u = 1f - t;
            float b0 = u * u * u, b1 = u * u * t * 3f, b2 = u * t * t * 3f, b3 = t * t * t;
            var p1 = p0 + c0;
            var p2 = Dest.Location + Dest.EndControlPoint;
            var p3 = Dest.Location;
            return p0 * b0 + p1 * b1 + p2 * b2 + p3 * b3;
        }

        /// <summary>Rotation of a non-face-move segment: Prev's (or the owner's) rotation blended to Dest's, shortest way.</summary>
        Rotator SegmentRotation(float t)
        {
            Rotator a = Dest.Prev != null ? Dest.Prev.Rotation : Owner.Rotation;
            Rotator b = Dest.Rotation;
            int Blend(int x, int y)
            {
                int d = (short)((y - x) & 0xffff);
                return x + (int)Math.Round(d * t);
            }
            return new Rotator(Blend(a.Pitch, b.Pitch), Blend(a.Yaw, b.Yaw), Blend(a.Roll, b.Roll));
        }
    }

    /// <summary>
    /// Hand port of Engine.InterpolationPoint (work/hp1/src/Engine/InterpolationPoint.uc): the points of a flight path,
    /// linked by Tag and Position at BeginPlay; InterpolateEnd moves the manager on.
    /// </summary>
    public partial class InterpolationPoint
    {
        /// <summary>
        /// Engine.InterpolationPoint.BeginPlay: link Next (the next higher Position with the same Tag, else Position 0) and
        /// its Prev; Events[0] defaults to Event; GameSpeed floor and bTurnChange for points with neighbours.
        /// </summary>
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            foreach (var cur in AllActors<InterpolationPoint>(Tag))
            {
                if (cur.Position > Position && (Next == null || Next.Position > cur.Position))
                {
                    Next = cur;
                    if (Next.Position == Position + 1) break;
                }
            }
            if (Next == null)
                foreach (var n in AllActors<InterpolationPoint>(Tag))
                {
                    Next = n;
                    if (n.Position == 0) break;
                }
            if (Next != null) Next.Prev = this;
            if (Events[0].IsNone) Events[0] = Event;
            if (bFaceMoveDirection || !ViewTargetTag[0].IsNone || Prev == null || Next == null) return;
            if (Next.bFaceMoveDirection || !Next.ViewTargetTag[0].IsNone || Prev.bFaceMoveDirection || !Prev.ViewTargetTag[0].IsNone) return;
            for (int i = 0; i < 8; i++) GameSpeed[i] = Math.Max(GameSpeed[i], 0.2f);
            bTurnChange = PlusDir(Next.Rotation.Yaw, Rotation.Yaw) != PlusDir(Rotation.Yaw, Prev.Rotation.Yaw)
                       || PlusDir(Next.Rotation.Pitch, Rotation.Pitch) != PlusDir(Rotation.Pitch, Prev.Rotation.Pitch);
        }

        /// <summary>Engine.InterpolationPoint.PlusDir: the shortest turn from B to A is positive.</summary>
        public virtual bool PlusDir(int A, int B)
        {
            A &= 65535;
            B &= 65535;
            if (Math.Abs(A - B) > 32768) return A - B < 0;
            return A - B > 0;
        }

        /// <summary>
        /// Engine.InterpolationPoint.InterpolateEnd: fire the event of this move/pause; pause here if set; else finish at the
        /// end of the path, or go on to Next (Prev backwards), jumping at once to a bInstantNextPath point.
        /// </summary>
        public virtual void InterpolateEnd(InterpolationManager Other, bool bForward)
        {
            TriggerEvent(Events[Other.PauseNum & 7], this, Other.Owner?.Instigator);
            if (Pause[Other.PauseNum & 7] > 0f)
            {
                Other.SetPause(Pause[Other.PauseNum & 7]);
                Other.PauseNum++;
                Other.SetStartParameters();
                return;
            }
            if (bEndOfPath) Other.FinishedInterpolation(this);
            else
            {
                Other.PauseNum = 0;
                var d = bForward ? Next : Prev;
                Other.Dest = d;
                if (Other.Dest == null) Other.FinishedInterpolation(this);
                else
                {
                    Other.SetStartParameters();
                    if (d.bInstantNextPath)
                    {
                        Other.InstantMove();
                        d.InterpolateEnd(Other, bForward);
                    }
                }
            }
        }
    }
}
