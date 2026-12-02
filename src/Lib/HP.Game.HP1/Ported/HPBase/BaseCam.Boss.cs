using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HarryPotter;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// The boss camera (M4.1, Peeves in Lev_Tut3b): HPBase.BaseCam state BossState and the helpers it uses, the CamTarget's
    /// BossFollow state, and Harry's lock-on rotation (HarryPotter.Harry.UpdateRotationToTarget).
    /// In BossState the camera stays behind Harry on the line from the boss (StandardTarget) through Harry, raised by
    /// CameraHeight, and Harry strafes around the boss (bUseStrafing → MovementMode(true)).
    /// </summary>
    public partial class BaseCam
    {
        /// <summary>
        /// HPBase.BaseCam.CheckForBoss: keep the boss while within 2048 of Harry; otherwise the nearest visible
        /// projectile-target baseChar becomes Harry's BossTarget (None if there is none).
        /// </summary>
        public virtual void CheckForBoss()
        {
            if (P.BossTarget != null && !P.BossTarget.bDeleteMe)
            {
                if (VSize(P.BossTarget.Location - P.Location) < 2048f) return;
            }
            P.BossTarget = null;
            int iDistance = 65535;
            foreach (var t in VisibleActors())
            {
                if (t is baseChar TargetActor && TargetActor.bProjTarget)
                {
                    if (VSize(TargetActor.Location - P.Location) < iDistance)
                    {
                        P.BossTarget = TargetActor;
                        iDistance = Int(VSize(TargetActor.Location - P.Location));
                    }
                }
            }
        }

        /// <summary>
        /// HPBase.BaseCam.CanSeeTarget: false when the first blocking actor / level / reticle on the line from StartLocation
        /// to Harry's reticle is not the reticle.
        /// </summary>
        public virtual bool CanSeeTarget(Vector StartLocation)
        {
            bool bCanSeeTarget = true;
            Actor PossibleVictim = null;
            Actor HitActor = null;
            var rt = P.rectarget;
            Vector end = rt != null && !rt.bDeleteMe ? rt.Location : Vector.Zero;
            foreach (var h in TraceActors(end, StartLocation))
            {
                HitActor = h.Actor;
                if (HitActor.bBlockActors || HitActor is LevelInfo || HitActor is Target)
                {
                    PossibleVictim = HitActor;
                    break;
                }
            }
            if (PossibleVictim != null && !(HitActor is Target)) bCanSeeTarget = false;
            return bCanSeeTarget;
        }

        /// <summary>HPBase.BaseCam.CameraCanSee: a line from the camera to the actor is not blocked by something else.</summary>
        public virtual bool CameraCanSee(Actor Target)
        {
            bool bCanSeeTarget = true;
            Vector tl = LocationOf(Target);
            Actor PossibleVictim = Trace(out var HitLocation, out _, tl, Location, true);
            if (PossibleVictim != null && PossibleVictim.bBlockPlayers)
            {
                if (HitLocation != tl && PossibleVictim != Target) bCanSeeTarget = false;
            }
            else
            {
                PossibleVictim = Trace(out HitLocation, out _, tl, Location, bCollideActors);
                if (PossibleVictim != null && HitLocation != tl && PossibleVictim != Target) bCanSeeTarget = false;
            }
            return bCanSeeTarget;
        }

        /// <summary>HPBase.BaseCam.NextTargetCam: the next of the 5 aiming offsets.</summary>
        public virtual void NextTargetCam()
        {
            CamIndex = CamIndex + 1;
            if (CamIndex > 4) CamIndex = 0;
        }

        /// <summary>state HPBase.BaseCam.BossState.</summary>
        public partial class BossState
        {
            /// <summary>
            /// HPBase.BaseCam.BossState.Tick: (special pause → free camera: not ported) keep/find the boss; without one go
            /// back to the standard camera (SetCamera); position.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BaseCam)a;
                if (self.bInSpecialPause)
                {
                    Unported.Call("HPBase.BaseCam.BossState.Tick(bInSpecialPause)");
                    return;
                }
                self.CheckForBoss();
                if (self.P.BossTarget == null)
                {
                    self.CameraType = ECameraType.CAM_Standard;
                    self.SetCamera();
                    if (!self.IsInState("BossState")) return; // SetCamera changed the state: this state's PositionCamera is gone
                }
                self.PositionCamera(DeltaTime);
            }

            /// <summary>HPBase.BaseCam.BossState.PositionCamera (see the class summary; aiming adds the battle offsets).</summary>
            public override void PositionCamera(BaseCam self, float DeltaTime)
            {
                var p = self.P;
                self.bCollide = true;
                p.bStationary = true;
                if (self.cameraLock != true) self.currentLocation = 0;
                self.cameraLock = true;
                self.returnPitchTime = self.returnPitchTime - DeltaTime;
                self.SmoothPitch(DeltaTime);
                self.LocRot.Pitch = self.campitch;

                Vector TargetPoint = p.Location;
                TargetPoint.Z = p.TargetEyeHeight + TargetPoint.Z + self.CameraHeight;
                if (self.DirectionActor == null)
                    TargetPoint = Normal(TargetPoint - LocationOf(p.StandardTarget) + new Vector(0f, 0f, 50f));
                else
                    TargetPoint = Normal(TargetPoint - self.DirectionActor.Location + new Vector(0f, 0f, 50f));
                TargetPoint = TargetPoint * self.RealCameraDistance * 2f;
                Vector camDistance = Rot(self.CameraOffset, self.LocRot);
                Vector goalPoint = TargetPoint + p.Location + camDistance;

                if (p.IsInState("playeraiming") && self.bUseTargetingCamera)
                {
                    if (!self.bWasAiming)
                    {
                        self.bWasAiming = true;
                        self.NextTargetCam();
                    }
                    if (!self.CanSeeTarget(self.Location))
                    {
                        self.CamCountdown = self.CamCountdown + DeltaTime;
                        if (self.CamCountdown > 1.5f)
                        {
                            self.NextTargetCam();
                            self.CamCountdown = 0f;
                        }
                    }
                    else self.CamCountdown = 0f;
                    if (p.BossTarget != null || self.bUseBattleCam)
                        camDistance = Rot(self.BattleCamAimOffset[self.CamIndex], ToRotator(-TargetPoint));
                    else
                        camDistance = Rot(self.CamAimOffset[self.CamIndex] + self.CameraAimOffsetState, ToRotator(-TargetPoint));
                    goalPoint = goalPoint + camDistance;
                }
                else
                {
                    self.CamCountdown = 0f;
                    self.bWasAiming = false;
                }
                goalPoint = self.CheckPosition(goalPoint);
                if (goalPoint.Z < p.Location.Z) goalPoint.Z = p.Location.Z;
                self.TrackingPoint = goalPoint - self.Location;
                self.throttleTrack(DeltaTime);
                self.MoveSmooth(self.TrackingPoint);
                self.CheckCollisionState(DeltaTime);
                self.SetCollisionState();
            }

            /// <summary>HPBase.BaseCam.BossState.EndState: Harry free again, no boss, the CamTarget seeks.</summary>
            public override void EndState(Actor a)
            {
                var self = (BaseCam)a;
                self.P.MovementMode(false);
                self.P.BossTarget = null;
                self.DirectionActor = null;
                self.P.StandardTarget?.GotoState("seeking");
            }

            /// <summary>
            /// HPBase.BaseCam.BossState.BeginState: boss camera type; the CamTarget follows the boss (offset (100,0,50));
            /// height 120, distance 80; strafing lock-on when bUseStrafing; Quirrell's battle has no DirectionActor.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                var p = self.P;
                self.CameraType = ECameraType.CAM_Boss;
                p.ClientMessage("Camera switch to Boss state " + (p.BossTarget != null ? p.BossTarget.ObjectName.Text : "None") + " " + (self.DirectionActor != null ? self.DirectionActor.ObjectName.Text : "None"));
                if (p.StandardTarget != null)
                {
                    p.StandardTarget.BossCamBox = self.BossCamBox;
                    p.StandardTarget.GotoState("BossFollow");
                    p.StandardTarget.TargetOffset = new Vector(100f, 0f, 50f);
                }
                self.CameraHeight = 120.0f;
                self.CameraDistance = 80.0f;
                self.CameraAimOffsetState = Vector.Zero;
                if (self.bUseStrafing) p.MovementMode(true);
                if (p.BossTarget != null && p.BossTarget.IsA("BossQuirrel"))
                {
                    p.ClientMessage("BaseCam::BossState - Setting DirectionActor to none for Voldemort battle");
                    self.DirectionActor = null;
                }
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.BaseCam.BossState code: every tick (sleep 0.0005) turn toward the CamTarget unless shaking.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BaseCam)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.Sleep(0.0005f);
                        return 2;
                    case 2:
                        if (!self.bShake) { self.TurnToward(self.P.StandardTarget); return 1; }
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>The CamTarget's boss state (HPBase.CamTarget.BossFollow).</summary>
    public partial class CamTarget
    {
        /// <summary>state HPBase.CamTarget.BossFollow: stays near the boss (within 200, or inside BossCamBox's yaw of Harry's view).</summary>
        public partial class BossFollow
        {
            /// <summary>HPBase.CamTarget.BossFollow.startup: the first player Harry (not itself).</summary>
            public override void startup(CamTarget self)
            {
                self.P = null;
                // Not the original (co-op): as CamTarget.seeking.startup, a co-op Harry's own target follows that Harry.
                if (self.Owner is baseHarry own && own.bIsPlayer && own.PlayerIndex > 0) { self.P = own; return; }
                foreach (var h in self.AllActors<baseHarry>())
                    if (h.bIsPlayer && (Actor)h != self) { self.P = h; break; }
            }

            /// <summary>HPBase.CamTarget.BossFollow.Touch: nothing.</summary>
            public override void Touch(Actor self, Actor Other) { }

            /// <summary>HPBase.CamTarget.BossFollow.HitWall: nothing.</summary>
            public override void HitWall(Actor self, Vector HitNormal, Actor Wall) { }

            /// <summary>HPBase.CamTarget.BossFollow.Tick: setTarget.</summary>
            public override void Tick(Actor a, float DeltaTime) => ((CamTarget)a).setTarget(DeltaTime);

            /// <summary>HPBase.CamTarget.BossFollow.TakeDamage: nothing.</summary>
            public override void TakeDamage(Actor self, int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

            /// <summary>
            /// HPBase.CamTarget.BossFollow.setTarget: with no BossCamBox yaw, move smoothly to within 200 of the boss;
            /// otherwise keep the target inside ±BossCamBox.Yaw of Harry's facing, at the boss's distance (jumping there
            /// when more than 200 away).
            /// </summary>
            public override void setTarget(CamTarget self, float deltatime)
            {
                var p = self.P;
                if (p == null || p.BossTarget == null) return; // accessed none in the original
                Rotator ViewDif = ToRotator(p.BossTarget.Location - p.Location) - p.Rotation;
                ViewDif.Yaw = ViewDif.Yaw & 0xffff;
                if (ViewDif.Yaw > 0x8000) ViewDif.Yaw -= 0x8000;
                if (self.BossCamBox.Yaw == 0)
                {
                    Vector offset = p.BossTarget.Location - self.Location;
                    if (VSize(offset) > 200f)
                    {
                        offset = (VSize(offset) - 200f) * Normal(offset);
                        self.MoveSmooth(offset);
                    }
                }
                else if (System.Math.Abs(ViewDif.Yaw) > self.BossCamBox.Yaw)
                {
                    if (ViewDif.Yaw > 0 && ViewDif.Yaw < 0x8000) ViewDif.Yaw = self.BossCamBox.Yaw;
                    else ViewDif.Yaw = -self.BossCamBox.Yaw;
                    ViewDif.Pitch = 0;
                    ViewDif.Roll = 0;
                    ViewDif = ToRotator(p.BossTarget.Location - p.Location) - ViewDif;
                    Vector tloc = ToVector(ViewDif) * VSize(p.BossTarget.Location - p.Location) + p.Location;
                    Vector offset = tloc - self.Location;
                    if (VSize(offset) > 200f)
                    {
                        offset = (VSize(offset) - 200f) * Normal(offset);
                        self.SetLocation(offset + self.Location);
                    }
                }
            }

            static readonly string[] _labels = { "begin", "seekloop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.CamTarget.BossFollow code: startup, then sleep forever.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CamTarget)a;
                switch (pc)
                {
                    case 0: self.startup(); goto case 1;
                    case 1: self.Sleep(0.001f); return 1;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HarryPotter
{
    public partial class Harry
    {
        /// <summary>
        /// HarryPotter.Harry.UpdateRotationToTarget: locked on, Harry faces a fixed direction, or the CamTarget — which
        /// (strafing, or always against a BossRailMove) is first pulled 10 towards Harry along the boss→Harry line — with
        /// his own pitch; the view follows.
        /// </summary>
        public virtual void UpdateRotationToTarget()
        {
            Rotator r;
            if (bFixedFaceDirection)
            {
                r = ToRotator(vFixedFaceDirection);
                r.Pitch = 0;
                r.Roll = 0;
                SetRotation(r);
                ViewRotation = r;
            }
            else if (BossTarget != null)
            {
                Vector TargetLoc = BossTarget.Location;
                DesiredRotation = ViewRotation;
                Vector st = LocationOf(StandardTarget);
                if ((st != TargetLoc && aStrafe != 0f) || BossTarget is BossRailMove)
                {
                    Vector v = Normal(Location - TargetLoc) * 10f;
                    v = st - v;
                    if (VSize(v) < 10f) v = TargetLoc;
                    StandardTarget?.SetLocation(v);
                }
                r = ToRotator(LocationOf(StandardTarget) - Location);
                r.Pitch = Rotation.Pitch;
                SetRotation(r);
                ViewRotation = r;
            }
            else
            {
                r = ToRotator(LocationOf(StandardTarget) - Location);
                r.Pitch = Rotation.Pitch;
                SetRotation(r);
                ViewRotation = r;
            }
        }

        /// <summary>
        /// HarryPotter.Harry.ProcessAccel (locked-on walking): remember the largest aForward; face the target; against a
        /// BossRailMove keep Harry inside its four planes (moving away from the boss while strafing) at a constant
        /// magnitude, else forward/strafe on his axes; plus the one-tick vAdditionalAccel push.
        /// </summary>
        public virtual Vector ProcessAccel()
        {
            if (aForward > fLargestAForward) fLargestAForward = aForward;
            UpdateRotationToTarget();
            GetAxes(Rotation, out var X, out var Y, out var Z);
            Vector v;
            if (bLockedOnTarget && BossTarget is BossRailMove b)
            {
                float xMag = aForward;
                float yMag = aStrafe;
                xMag -= Abs(aStrafe) * 0.25f;
                v = xMag * X + yMag * Y;
                v = KeepPawnInsidePlane(v, b.v1, -b.n2);
                v = KeepPawnInsidePlane(v, b.v1, b.n1);
                v = KeepPawnInsidePlane(v, b.V2, b.n2);
                v = KeepPawnInsidePlane(v, b.v4, -b.n1);
                if ((v.X != 0f || v.Y != 0f) && fLargestAForward != 0f) v = Normal(v) * fLargestAForward;
            }
            else v = aForward * X + aStrafe * Y;
            v += vAdditionalAccel;
            vAdditionalAccel = Vector.Zero;
            return v;
        }

        /// <summary>
        /// HarryPotter.Harry.KeepPawnInsidePlane: outside the plane (d &gt; 0) an acceleration pointing further out is
        /// replaced by one pulling back in, 10·d strong; the along-plane part is kept.
        /// </summary>
        public virtual Vector KeepPawnInsidePlane(Vector vAccel, Vector vPlanePoint, Vector vPlaneNormal)
        {
            float d = Dot(Location - vPlanePoint, vPlaneNormal);
            if (d > 0f)
            {
                Vector x2 = -vPlaneNormal;
                Vector y2 = Vector.Cross(new Vector(0f, 0f, 1f), x2);
                float xMag = Dot(vAccel, x2);
                float yMag = Dot(vAccel, y2);
                if (xMag < 0f) xMag = d * 10f;
                vAccel = x2 * xMag + y2 * yMag;
            }
            return vAccel;
        }
    }
}
