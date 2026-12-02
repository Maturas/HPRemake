using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of HP2's Engine.InterpolationManager (work/hp2/src/Engine/InterpolationManager.uc, v79: the Last point,
    /// Init's optional start, the owner's TickParent) and its native physics. HP1's InterpolationManager port
    /// (HP.Game.HP1.Engine) is separate: the classes differ between the two Engine.u versions.
    /// </summary>
    public partial class InterpolationManager
    {
        /// <summary>Engine.InterpolationManager.PostBeginPlay: the owner ticks after this manager (TickParent).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (Owner != null) Owner.TickParent = this;
        }

        /// <summary>Engine.InterpolationManager.Destroyed.</summary>
        public override void Global_Destroyed() => SetOwner(null);

        /// <summary>Engine.InterpolationManager.SetPause.</summary>
        public virtual void SetPause(float F)
        {
            RemainingPause = F;
            StartPause = F;
        }

        /// <summary>Engine.InterpolationManager.Init: start toward D (from L, or D's previous point unless that ends a path);
        /// optionally jump to the start first.</summary>
        public virtual void Init(InterpolationPoint D, float Rate, bool bJumpToStart, InterpolationPoint L = null)
        {
            if (L != null) Last = L;
            else if (D == null || D.Prev == null || D.Prev.bEndOfPath) Last = null;
            else Last = D.Prev;
            PhysRate = Rate;
            PhysAlpha = 0f;
            RemainingPause = D != null ? D.Pause[0] : 0f;
            PauseNum = 0;
            if (bJumpToStart && Last != null)
            {
                Dest = Last;
                InstantMove();
                bInstantMove = false;
            }
            Dest = D;
            SetStartParameters();
        }

        /// <summary>Engine.InterpolationManager.FinishedInterpolation: tell the owner, go away.</summary>
        public override void Global_FinishedInterpolation(Actor Other)
        {
            Owner?.FinishedInterpolation(Other);
            Destroy();
        }

        /// <summary>Engine.InterpolationManager.InstantMove: the owner onto Dest, facing its start tangent.</summary>
        public virtual void InstantMove()
        {
            if (Owner == null || Dest == null) return;
            var R = Dest.StartControlPoint.Rotation();
            Owner.SetLocation(Dest.Location);
            Owner.SetRotation(R);
            GetAxes(Owner.Rotation, out OldDesiredX, out _, out OldDesiredZ);
            TurnRateX = Vector.Zero;
            TurnRateZ = Vector.Zero;
            UpdateCamera(1f);
            bInstantMove = true;
        }

        /// <summary>Engine.InterpolationManager.SetStartParameters (empty in HP2).</summary>
        public virtual void SetStartParameters() { }

        /// <summary>Engine.InterpolationManager.UpdateCamera (empty event).</summary>
        public virtual void UpdateCamera(float Pct) { }

        /// <summary>
        /// AInterpolationManager::performPhysics (HP2 Engine.dll!0x1ca3): moves the owner along the cubic segment Last → Dest
        /// at the owner's IPSpeed (a SplineManager's owner sets it every tick in SplineTick), else the points' DesiredSpeed;
        /// pauses hold it; at the end of a segment Dest.InterpolateEnd (the pawn's PawnAtInterpolationPoint first) picks the
        /// next point. Rotation: the move direction (bFaceMoveDirection) unless the owner's bInterpolating_IgnoreRot.
        /// **Approximation** (same as HP1's port, docs/milestones/M4.8.md §2; golden beats B2/B3/B6 of H2.2.md will settle
        /// it): the native's turn-rate smoothing and constant-speed correction details are not taken from the decompile yet.
        /// </summary>
        public override void performPhysics(float DeltaSeconds)
        {
            var owner = Owner;
            if (owner == null || owner.bDeleteMe) { Destroy(); return; }
            Vector startLoc = owner.Location, startVel = owner.Velocity;
            float spd = 0f, left = DeltaSeconds;
            int guard = 0;
            while (PhysRate != 0f && owner.bInterpolating && left > 0f && Dest != null && !bDeleteMe && guard++ < 16)
            {
                Vector iterLoc = owner.Location;
                float oldAlpha = PhysAlpha, rate = 1f, newAlphaRaw;
                bool pauseDone = false;
                spd = owner.IPSpeed != 0f ? owner.IPSpeed : (Dest.DesiredSpeed > 0f ? Dest.DesiredSpeed : 0f);
                if (spd > 0f) { if (Dest.PathDist > 0f) rate = spd / Dest.PathDist; }
                Vector newLoc = owner.Location;
                Rotator newRot = owner.Rotation;
                float stepTime = left;
                if (RemainingPause <= 0f)
                {
                    float dAlpha = rate * PhysRate * left;
                    newAlphaRaw = dAlpha + oldAlpha;
                    PhysAlpha = Math.Max(0f, Math.Min(1f, newAlphaRaw));
                    if (newAlphaRaw > 1f && dAlpha > 0f) stepTime = left * (1f - oldAlpha) / dAlpha;
                    newLoc = SegmentPosition(PhysAlpha);
                    if (Dest.bConstantSpeed && spd > 0f && !Dest.bInstantNextPath && Last != null && Last.StartControlPoint.IsZero() && Dest.EndControlPoint.IsZero())
                    {
                        // A straight segment (no control points; the spell-lesson splines): the original moves the owner
                        // along it at exactly the speed (h2_3 lesson_rictusempra: 35 uu/s, 0.5833 uu every tick, from
                        // the first tick). **uncertain** reading of the native's constant-speed path (performPhysics /
                        // GetInterpolatedPosition not ported line by line): the alpha whose smoothstep position lies
                        // speed·dt further along the line.
                        float len = (Dest.Location - Last.Location).Size();
                        if (len > 0f)
                        {
                            float sOld = SmoothStep(oldAlpha), sNew = sOld + spd * left / len;
                            if (sNew >= 1f)
                            {
                                newAlphaRaw = 1.0001f + (sNew - 1f);
                                stepTime = left * (1f - sOld) / (sNew - sOld);
                                PhysAlpha = 1f;
                            }
                            else
                            {
                                newAlphaRaw = InvSmoothStep(sNew);
                                PhysAlpha = newAlphaRaw;
                                stepTime = left;
                            }
                            newLoc = SegmentPosition(PhysAlpha);
                        }
                    }
                    else if (Dest.bConstantSpeed && spd > 0f && PhysAlpha < 1f && !Dest.bInstantNextPath && stepTime > 0f)
                    {
                        float measured = (newLoc - iterLoc).Size() / stepTime;
                        if (Math.Abs(measured - spd) > spd * 0.05f && measured > 0f)
                        {
                            newAlphaRaw = stepTime * PhysRate * rate * spd / measured + oldAlpha;
                            PhysAlpha = Math.Max(0f, Math.Min(1f, newAlphaRaw));
                            if (newAlphaRaw > 1f) stepTime = left * (1f - oldAlpha) / Math.Max(newAlphaRaw - oldAlpha, 1e-6f);
                            newLoc = SegmentPosition(PhysAlpha);
                        }
                    }
                    if (!owner.bInterpolating_IgnoreRot)
                    {
                        var d = newLoc - owner.Location;
                        if (Dest.bFaceMoveDirection) { if (!d.IsZero()) newRot = d.Rotation(); }
                        else newRot = SegmentRotation(PhysAlpha);
                    }
                }
                else
                {
                    float rp = RemainingPause - left;
                    PhysAlpha = 0f;
                    newAlphaRaw = 0f;
                    RemainingPause = rp;
                    if (rp < 0f) { RemainingPause = 0f; pauseDone = true; }
                    left = 0f;
                }
                XLevel.MoveActor(owner, newLoc - owner.Location, newRot, out _);
                bool segmentEnded = false;
                if (newAlphaRaw > 1f) { PhysAlpha = 0f; left -= stepTime; segmentEnded = true; }
                else if (pauseDone) segmentEnded = true;
                else left = 0f;
                if (segmentEnded)
                {
                    var d = Dest;
                    if (d != null) d.InterpolateEnd(this, PhysRate > 0f);
                    else Global_FinishedInterpolation(null);
                    if (bInstantMove) { bInstantMove = false; startLoc = owner.Location; }
                }
            }
            if (owner.bDeleteMe || DeltaSeconds <= 0f) return;
            float inv = 1f / DeltaSeconds;
            var vel = (owner.Location - startLoc) * inv;
            owner.Velocity = vel;
            owner.Acceleration = (vel - startVel) * inv;
        }

        static float SmoothStep(float t) => t * t * (3f - 2f * t);

        /// <summary>The t in [0,1] with SmoothStep(t) = s (bisection).</summary>
        static float InvSmoothStep(float s)
        {
            if (s <= 0f) return 0f;
            if (s >= 1f) return 1f;
            double lo = 0, hi = 1;
            for (int i = 0; i < 40; i++)
            {
                double m = (lo + hi) * 0.5;
                if (m * m * (3 - 2 * m) < s) lo = m; else hi = m;
            }
            return (float)((lo + hi) * 0.5);
        }

        /// <summary>AInterpolationPoint::GetInterpolatedPosition (position part): the bezier from Last (or the owner) with its
        /// start tangent to Dest with its end tangent.</summary>
        Vector SegmentPosition(float t)
        {
            if (Dest.bInstantNextPath) return Dest.Location;
            Vector p0, c0;
            if (Last != null) { p0 = Last.Location; c0 = Last.StartControlPoint; }
            else { p0 = Owner.Location; c0 = Vector.Zero; }
            float u = 1f - t;
            float b0 = u * u * u, b1 = u * u * t * 3f, b2 = u * t * t * 3f, b3 = t * t * t;
            return p0 * b0 + (p0 + c0) * b1 + (Dest.Location + Dest.EndControlPoint) * b2 + Dest.Location * b3;
        }

        Rotator SegmentRotation(float t)
        {
            Rotator a = Last != null ? Last.Rotation : Owner.Rotation, b = Dest.Rotation;
            int Blend(int x, int y) => x + (int)Math.Round((short)((y - x) & 0xffff) * t);
            return new Rotator(Blend(a.Pitch, b.Pitch), Blend(a.Yaw, b.Yaw), Blend(a.Roll, b.Roll));
        }
    }

    /// <summary>Hand port of Engine.SplineManager (HP2): an InterpolationManager whose owner pawn sets the speed each tick.</summary>
    public partial class SplineManager : InterpolationManager
    {
        [State(Auto = true)]
        public class patrolFollowSpline : ActorState
        {
            /// <summary>Engine.SplineManager.patrolFollowSpline.Tick: Pawn(Owner).SplineTick.</summary>
            public override void Tick(Actor a, float dtime)
            {
                if (a.Owner is Pawn p) Hp2Splines.SplineTick(p, (SplineManager)a, dtime);
            }
        }
    }

    /// <summary>Hand port of HP2's Engine.InterpolationPoint (path linking, switches, InterpolateEnd).</summary>
    public partial class InterpolationPoint
    {
        /// <summary>Engine.InterpolationPoint.BeginPlay: link Next/Prev by Tag and Position; path switches; Events[0];
        /// GameSpeed floor and bTurnChange for inner points.</summary>
        public override void Global_BeginPlay()
        {
            base.Global_BeginPlay();
            foreach (var cur in AllActors<InterpolationPoint>(Tag))
                if (cur.Position > Position && (Next == null || Next.Position > cur.Position))
                {
                    Next = cur;
                    if (Next.Position == Position + 1) break;
                }
            if (Next == null)
                foreach (var cur in AllActors<InterpolationPoint>(Tag))
                    if (Next == null || Next.Position > cur.Position)
                    {
                        Next = cur;
                        if (Next.Position == 0) break;
                    }
            if (Next != null) Next.Prev = this;
            for (int i = 0; i < 8; ++i)
            {
                if (Switches_Forward[i].Chance <= 0f) continue;
                var pathName = Switches_Forward[i].PathName;
                if (pathName.IsNone && Switches_Forward[i].PathPosition > 0) pathName = Tag;
                foreach (var cur in AllActors<InterpolationPoint>(pathName))
                    if (cur.Position >= Switches_Forward[i].PathPosition && (Switches_Forward_Priv[i].Next == null || cur.Position < Switches_Forward_Priv[i].Next.Position))
                    {
                        Switches_Forward_Priv[i].Next = cur;
                        if (cur.Position == Switches_Forward[i].PathPosition) break;
                    }
            }
            for (int i = 0; i < 8; ++i)
            {
                if (Switches_Reverse[i].Chance <= 0f) continue;
                var pathName = Switches_Forward[i].PathName;   // the original reads Switches_Forward here; kept
                if (pathName.IsNone && Switches_Reverse[i].PathPosition > 0) pathName = Tag;
                foreach (var cur in AllActors<InterpolationPoint>(pathName))
                    if (cur.Position <= Switches_Reverse[i].PathPosition && (Switches_Reverse_Priv[i].Next == null || cur.Position > Switches_Reverse_Priv[i].Next.Position))
                    {
                        Switches_Reverse_Priv[i].Next = cur;
                        if (cur.Position == Switches_Reverse[i].PathPosition) break;
                    }
            }
            if (Events[0].IsNone) Events[0] = Event;
            if (bFaceMoveDirection || !ViewTargetTag[0].IsNone || Prev == null || Next == null) return;
            if (Next.bFaceMoveDirection || !Next.ViewTargetTag[0].IsNone || Prev.bFaceMoveDirection || !Prev.ViewTargetTag[0].IsNone) return;
            for (int i = 0; i < 8; i++) GameSpeed[i] = Math.Max(GameSpeed[i], 0.2f);
            bTurnChange = PlusDir(Next.Rotation.Yaw, Rotation.Yaw) != PlusDir(Rotation.Yaw, Prev.Rotation.Yaw)
                       || PlusDir(Next.Rotation.Pitch, Rotation.Pitch) != PlusDir(Rotation.Pitch, Prev.Rotation.Pitch);
        }

        /// <summary>Engine.InterpolationPoint.PlusDir.</summary>
        public virtual bool PlusDir(int A, int B)
        {
            A &= 65535; B &= 65535;
            if (Math.Abs(A - B) > 32768) return A - B < 0;
            return A - B > 0;
        }

        /// <summary>Engine.InterpolationPoint.DetermineNextDestination: a weighted random path switch (one FRand draw), else
        /// Next/Prev (None past an end of path).</summary>
        public virtual InterpolationPoint DetermineNextDestination(bool bForward)
        {
            float r = FRand();
            if (bForward)
            {
                float total = 0f;
                if (bEndOfPath) for (int i = 0; i < 8; ++i) total += Switches_Forward[i].Chance;
                else total = 100f;
                r *= total;
                for (int i = 0; i < 8; ++i)
                {
                    if (r < Switches_Forward[i].Chance) return Switches_Forward_Priv[i].Next;
                    r -= Switches_Forward[i].Chance;
                    if (r < 0f) r = 0f;
                }
                return bEndOfPath ? null : Next;
            }
            else
            {
                float total = 0f;
                if (Prev == null || Prev.bEndOfPath) for (int i = 0; i < 8; ++i) total += Switches_Reverse[i].Chance;
                else total = 100f;
                r *= total;
                for (int i = 0; i < 8; ++i)
                {
                    if (r < Switches_Reverse[i].Chance) return Switches_Reverse_Priv[i].Next;
                    r -= Switches_Reverse[i].Chance;
                    if (r < 0f) r = 0f;
                }
                return Prev == null || Prev.bEndOfPath ? null : Prev;
            }
        }

        /// <summary>Engine.InterpolationPoint.InterpolateEnd: the pawn's point handler first (it may end the move), the
        /// point's event, a pause, else the next destination (or the end).</summary>
        public virtual void InterpolateEnd(InterpolationManager Other, bool bForward)
        {
            // The owner's PawnAtInterpolationPoint is state-dispatched in subclasses (hgame.SpellLessonWand.PlayGame).
            if (Other.Owner is hgame.SpellLessonWand w) { if (!w.PawnAtInterpolationPoint(this, Other)) return; }
            else if (Other.Owner is Pawn p && !Hp2Splines.PawnAtInterpolationPoint(p, this, Other)) return;
            TriggerEvent(Events[Other.PauseNum & 7], this, Other.Owner?.Instigator);
            if (Pause[Other.PauseNum & 7] > 0f)
            {
                Other.SetPause(Pause[Other.PauseNum & 7]);
                Other.PauseNum++;
                Other.SetStartParameters();
                return;
            }
            Other.Last = this;
            var dest = DetermineNextDestination(bForward);
            Other.PauseNum = 0;
            Other.Dest = dest;
            if (dest == null) Other.FinishedInterpolation(this);
            else
            {
                Other.SetStartParameters();
                if (dest.bInstantNextPath)
                {
                    Other.InstantMove();
                    dest.InterpolateEnd(Other, bForward);
                }
            }
        }
    }

    /// <summary>
    /// HP2's Engine.Pawn spline functions (FollowSplinePath, CalcSplineSpeedFromTime, SplineTick, PawnAtInterpolationPoint,
    /// SplineAtDestPoint, the stateSplinePause code, the spline bypass) over HP2's interpolation classes; HP.Sim's Pawn calls
    /// them through <see cref="IKwV79Splines"/> (attached per world by <see cref="Hp2Classes.LoadLevel"/>).
    /// </summary>
    public sealed class Hp2Splines : IKwV79Splines
    {
        public static readonly Hp2Splines Instance = new Hp2Splines();

        /// <summary>Engine.Pawn.FollowSplinePath.</summary>
        public void FollowSplinePath(Pawn p, Name PathTagName, float Speed, float Accel, Name StartPointName, Name EndPointName, bool bSnapToStartLoc, enumMoveType MoveType, bool bDontAlignAlongPath, float Time)
        {
            p.DestroyControllers();
            if (!PathTagName.IsNone) p.SplinePathName = PathTagName;
            if (p.SplinePathName.IsNone) return;
            InterpolationPoint start = null, ip = null;
            foreach (var cur in p.AllActors<InterpolationPoint>(p.SplinePathName))
            {
                ip = cur;
                if (!StartPointName.IsNone) { if (cur.ObjectName == StartPointName) start = cur.Next; }
                else
                {
                    if (cur.Position == 0) start = cur.Next;
                    StartPointName = cur.ObjectName;
                }
                if (start != null) break;
            }
            if (start == null) return;
            if (Time > 0f)
            {
                if (EndPointName.IsNone) return;
                Speed = CalcSplineSpeedFromTime(Time, ip, EndPointName);
            }
            if (Speed == 0f) MoveType = enumMoveType.MOVE_TYPE_LINEAR;
            p.SplineAccel = Accel == 0f ? 3000f : Accel;
            if (MoveType != enumMoveType.MOVE_TYPE_LINEAR) bSnapToStartLoc = true;
            p.LoopAnim(p.WalkAnimName, 1.0f, 0.75f);
            p.eSplineMoveType = MoveType;
            p.SplineSpeed = Speed;
            p.IPSpeed = 0f;
            p.bCollideWorld = false;
            p.bInterpolating = true;
            p.SetPhysics(EPhysics.PHYS_Interpolating);
            p.SplineManager?.Destroy();
            var mgr = p.Spawn<SplineManager>(p);
            p.SplineManager = mgr;
            mgr?.Init(start, 1.0f, bSnapToStartLoc);
            p.FirstSplinePoint = StartPointName;
            p.DestSplinePoint = EndPointName;
            if (p.IsInState("patrol")) p.GotoState("stateIdle");
            if (bDontAlignAlongPath) p.bInterpolating_IgnoreRot = true;
        }

        /// <summary>Engine.Pawn.CalcSplineSpeedFromTime: path length from StartPoint's next point to EndPointName / Time.</summary>
        public static float CalcSplineSpeedFromTime(float Time, InterpolationPoint StartPoint, Name EndPointName)
        {
            if (StartPoint == null || StartPoint.ObjectName == EndPointName) return 0f;
            float len = 0f;
            var ip = StartPoint.Next;
            int guard = 0;
            while (ip != null && guard++ < 4096)
            {
                len += ip.PathDist;
                if (ip.ObjectName == EndPointName) break;
                if (ip.ObjectName == StartPoint.ObjectName) return 0f;
                ip = ip.Next;
            }
            return len / Time;
        }

        /// <summary>
        /// Engine.Pawn.SplineTick: the speed along the spline — ease-from ramps up by SplineAccel·dt on the first segment's
        /// first half, ease-to brakes as sqrt(remaining·accel) on the last segment, else the set speed; never above it.
        /// </summary>
        public static void SplineTick(Pawn p, SplineManager mgr, float dtime)
        {
            if (mgr == null || mgr.Dest == null) return;
            float CurrentDist = mgr.PhysAlpha * mgr.Dest.PathDist;
            if (p.SplineAccel == 0f) p.SplineAccel = 200f;
            float D = p.SplineSpeed * p.SplineSpeed / p.SplineAccel;
            var mt = p.eSplineMoveType;
            if ((mt == enumMoveType.MOVE_TYPE_EASE_FROM || mt == enumMoveType.MOVE_TYPE_EASE_FROM_AND_TO) && mgr.Dest.Prev != null && mgr.Dest.Prev.ObjectName == p.FirstSplinePoint && mgr.PhysAlpha < 0.5f)
                p.IPSpeed += p.SplineAccel * dtime;
            else if ((mt == enumMoveType.MOVE_TYPE_EASE_TO || mt == enumMoveType.MOVE_TYPE_EASE_FROM_AND_TO) && mgr.Dest.ObjectName == p.DestSplinePoint && CurrentDist > mgr.Dest.PathDist - D)
                p.IPSpeed = (float)Math.Sqrt(Math.Max(mgr.Dest.PathDist - CurrentDist, 0f) * p.SplineAccel);
            else p.IPSpeed = p.SplineSpeed;
            if (p.IPSpeed > p.SplineSpeed) p.IPSpeed = p.SplineSpeed;
        }

        /// <summary>Engine.Pawn.PawnAtInterpolationPoint: the destination point ends the move; else patrol sound/event/
        /// destroy/pause/anim of the point.</summary>
        public static bool PawnAtInterpolationPoint(Pawn p, InterpolationPoint IPoint, InterpolationManager IManager)
        {
            if (!p.DestSplinePoint.IsNone && p.DestSplinePoint == IPoint.ObjectName)
            {
                SplineAtDestPoint(p, IPoint, IManager);
                return false;
            }
            if (!IPoint.PatrolSound.IsNone) p.PlaySound(IPoint.PatrolSound);
            if (!IPoint.EventToSend.IsNone) p.TriggerEvent(IPoint.EventToSend, p, null);
            if (IPoint.bDestroyPawn)
            {
                IManager.SetOwner(null);
                IManager.Destroy();
                p.Destroy();
                p.SplineManager = null;
                return false;
            }
            if (IPoint.PauseTime > 0f)
            {
                p.LastIPoint = IPoint;
                p.Velocity = Vector.Zero;
                p.bInterpolating = false;
                p.GotoState("stateSplinePause");
                return false;
            }
            if (!IPoint.PatrolAnim.IsNone && p.AnimSequence != IPoint.PatrolAnim) p.LoopAnim(IPoint.PatrolAnim, 1f, 0.75f);
            return true;
        }

        /// <summary>Engine.Pawn.SplineAtDestPoint: drop the manager, cue the waiting thread.</summary>
        public static void SplineAtDestPoint(Pawn p, InterpolationPoint IPoint, InterpolationManager IManager)
        {
            if (IManager == p.SplineManager)
            {
                p.SplineManager = null;
                p.IPSpeed = 0f;
            }
            if (IManager != null)
            {
                IManager.SetOwner(null);
                IManager.Destroy();
            }
            p.OnEvent("ActionDone");
            p.DoCutCueNotify();
            p.TickParent = null;
        }

        /// <summary>The spline part of Engine.Pawn.GlobalCutBypass: onto the destination point, finish.</summary>
        public void BypassSpline(Pawn p)
        {
            InterpolationPoint found = null;
            foreach (var ip in p.AllActors<InterpolationPoint>())
                if (ip.ObjectName == p.DestSplinePoint)
                {
                    p.SetLocation(ip.Location);
                    p.SetRotation(ip.StartControlPoint.Rotation());
                    found = ip;
                    break;
                }
            // The original calls SplineAtDestPoint(IP, SplineManager) with IP None when not found (Accessed None inside).
            SplineAtDestPoint(p, found, p.SplineManager as InterpolationManager);
        }

        /// <summary>CutCommand_FollowSpline with the fast flag: onto the named point.</summary>
        public bool PlaceOnPoint(Pawn p, Name pointName)
        {
            foreach (var ip in p.AllActors<InterpolationPoint>())
                if (ip.ObjectName == pointName)
                {
                    p.SetLocation(ip.Location);
                    p.SetRotation(ip.StartControlPoint.Rotation());
                    return true;
                }
            return false;
        }

        /// <summary>State code of Engine.Pawn.stateSplinePause.</summary>
        public int SplinePauseCode(Pawn p, int pc)
        {
            var ip = p.LastIPoint as InterpolationPoint;
            const int Stop = StateNode.Stop;
            if (ip == null) return Stop;
            switch (pc)
            {
                case 0:
                    if (ip.bUseLookDir)
                    {
                        p.SplineRotSave = p.Rotation;
                        p.SetPhysics(EPhysics.PHYS_Rotating);
                        p.TurnTo(p.Location + ip.Rotation.Vector());
                        return 100;
                    }
                    goto case 100;
                case 100:
                    if (!ip.PauseAnim.IsNone) p.LoopAnim(ip.PauseAnim, 1f, ip.TweenTime);
                    else if (!p.IdleAnimName.IsNone) p.LoopAnim(p.IdleAnimName, 1f, ip.TweenTime);
                    p.Sleep(ip.PauseTime);
                    return 101;
                case 101:
                    if (!ip.PatrolAnim.IsNone) p.LoopAnim(ip.PatrolAnim, 1f, ip.TweenTime);
                    else if (!p.WalkAnimName.IsNone) p.LoopAnim(p.WalkAnimName, 1f, ip.TweenTime);
                    else if (!p.IdleAnimName.IsNone) p.LoopAnim(p.IdleAnimName, 1f, ip.TweenTime);
                    if (ip.bUseLookDir)
                    {
                        p.TurnTo(p.Location + p.SplineRotSave.Vector());
                        return 102;
                    }
                    goto case 102;
                case 102:
                    p.FollowSplinePath(Name.None, p.SplineSpeed, 0f, ip.ObjectName);
                    return Stop;
            }
            return Stop;
        }
    }
}
