using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.HProps;
using HP.Game.HP1.HPParticle;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub2
{
    /// <summary>
    /// Hand port of Hub2.QuidditchPawn (work/hp1/src/Hub2/QuidditchPawn.uc): a flying non-character (snitch, flying key,
    /// bludger, angry key, the thrown Remembrall) that flies its paths through the InterpolationManager, can hide during
    /// path switches, chase a target (Pursue), be launched as a projectile or laid as a mine, and get back onto its path
    /// along a two-point return path (M4.9).
    /// </summary>
    public partial class QuidditchPawn
    {
        /// <summary>Hub2.QuidditchPawn.PreBeginPlay: Super; the first baseHarry channels messages.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            PlayerHarry = null;
            foreach (var h in AllActors<baseHarry>()) { PlayerHarry = h; break; }
        }

        /// <summary>
        /// Hub2.QuidditchPawn.PostBeginPlay: Super; commentator; flying; flags cleared; speed-change schedule; particle trail
        /// (trailing) and halo; the first path — hidden for fHideTime, or flown at once.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            Commentator = null;
            foreach (var c in AllActors<QuidCommentator>()) { Commentator = c; break; }
            SetPhysics(EPhysics.PHYS_Flying);
            bProjectile = false;
            bMine = false;
            bRecycle = false;
            Emitter = null;
            Target = null;
            bGettingBackOnPath = false;
            fSpeedChangeNextTime = fSpeedChangeFirstTime;
            fSpeedChangeLastTime = fSpeedChangePeriod * (MaxSpeedChanges - 1) + fSpeedChangeFirstTime;
            if (ParticleTrail != null)
            {
                Trail = (ParticleFX)Spawn(ParticleTrail, this, default, Location, new Rotator(0, 0, 0));
                Trail?.SetPhysics(EPhysics.PHYS_Trailer);
            }
            if (HaloClass != null) Halo = (Halo)Spawn(HaloClass, this, default, Location, new Rotator(0, 0, 0));
            CurPath = -1;
            ChooseNextPath();
            if (fHideTime > 0.0f)
            {
                Hide();
                SetTimer(fHideTime, false);
            }
            else
            {
                FlyOnPath(Path[CurPath]);
                Show();
            }
        }

        /// <summary>Hub2.QuidditchPawn.Destroyed: stop the path, shut the trail down, destroy the halo; Super.</summary>
        public override void Global_Destroyed()
        {
            StopFlyingOnPath();
            Trail?.Shutdown();
            Halo?.Destroy();
            base.Global_Destroyed();
        }

        /// <summary>Hub2.QuidditchPawn.Hide: hidden, flying/pursuit sounds off, trail not emitting, halo hidden.</summary>
        public virtual void Hide()
        {
            bHidden = true;
            if (!FlyingSound.IsNone) StopSound(FlyingSound, Hp1Slot.Misc);
            if (!PursuitSound.IsNone) StopSound(PursuitSound, Hp1Slot.Misc);
            Trail?.EnableEmission(false);
            if (Halo != null) Halo.bHidden = true;
        }

        /// <summary>Hub2.QuidditchPawn.Show: shown, flying sound (radius 10000), trail emitting, halo shown.</summary>
        public virtual void Show()
        {
            bHidden = false;
            if (!FlyingSound.IsNone) PlaySound(FlyingSound, Hp1Slot.Misc, 1.0f, false, 10000.0f);
            Trail?.EnableEmission(true);
            if (Halo != null) Halo.bHidden = false;
        }

        /// <summary>Hub2.QuidditchPawn.TargetCanSeeMe: a Harry's camera must see this pawn; another pawn its own CanSee.</summary>
        public virtual bool TargetCanSeeMe(Pawn Target)
        {
            if (Target is baseHarry h) return h.Cam != null && h.Cam.CanSee(this);
            return Target != null && Target.CanSee(this);
        }

        /// <summary>Hub2.QuidditchPawn.ChooseNextPath: the next defined path (or a random number of them ahead).</summary>
        public virtual void ChooseNextPath()
        {
            int Skip = bRandomizePaths ? Int(FRand() * (MaxPaths - 1) + 1) : 1;
            int BailOut;
            do
            {
                BailOut = MaxPaths;
                do
                {
                    CurPath++;
                    if (CurPath >= MaxPaths) CurPath = 0;
                    --BailOut;
                } while (!(!Path[CurPath].IsNone || BailOut <= 0));
                --Skip;
            } while (!(Skip <= 0 || BailOut <= 0));
        }

        /// <summary>
        /// Hub2.QuidditchPawn.FlyOnPath: from the path's point 0 (the StartPoint argument is not used — as written),
        /// colliding but not blocking, no world collision, interpolate from its Next.
        /// </summary>
        public virtual void FlyOnPath(Name Path, int StartPoint = default)
        {
            if (Path.IsNone) return;
            foreach (var i in AllActors<InterpolationPoint>(Path))
            {
                if (i.Position == 0)
                {
                    SetLocation(i.Location);
                    SetCollision(true, false, false);
                    bCollideWorld = false;
                    bInterpolating = true;
                    SetPhysics(EPhysics.PHYS_None);
                    IM = (InterpolationManager)Spawn(typeof(InterpolationManager), this);
                    IM?.Init(i.Next, 1.0f, false);
                    break;
                }
            }
        }

        /// <summary>Hub2.QuidditchPawn.StopFlyingOnPath: world collision back; the manager ends (IM None first).</summary>
        public virtual void StopFlyingOnPath()
        {
            bCollideWorld = true;
            if (IM != null)
            {
                var stop = IM;
                IM = null;
                stop.FinishedInterpolation(null);
            }
        }

        /// <summary>Hub2.QuidditchPawn.ApplySpeedChange: every path point's DesiredSpeed, IPSpeed and the launch speed × factor.</summary>
        public virtual void ApplySpeedChange(float fSpeedChange)
        {
            for (int p = 0; p < MaxPaths; ++p)
                if (!Path[p].IsNone)
                    foreach (var IP in AllActors<InterpolationPoint>(Path[p])) IP.DesiredSpeed *= fSpeedChange;
            if (IPSpeed != 0.0f) IPSpeed *= fSpeedChange;
            fLaunchSpeed *= fSpeedChange;
        }

        /// <summary>Hub2.QuidditchPawn.CheckIfTimeForSpeedChange: the scheduled speed changes.</summary>
        public virtual void CheckIfTimeForSpeedChange()
        {
            if (fSpeedChangeFactor != 1.0f && MaxSpeedChanges > 0 && fSpeedChangeNextTime <= fSpeedChangeLastTime && Level.TimeSeconds >= fSpeedChangeNextTime)
            {
                ApplySpeedChange(fSpeedChangeFactor);
                fSpeedChangeNextTime += fSpeedChangePeriod;
            }
        }

        /// <summary>Hub2.QuidditchPawn.Tick: Super; speed-change schedule.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            CheckIfTimeForSpeedChange();
        }

        /// <summary>Hub2.QuidditchPawn.Trigger: with bSwitchPathsOnTrigger, end the current path (→ switch).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bSwitchPathsOnTrigger) IM?.FinishedInterpolation(null);
        }

        /// <summary>Hub2.QuidditchPawn.FinishedInterpolation: at a path's end switch paths (not when told to stop).</summary>
        public override void Global_FinishedInterpolation(Actor Other)
        {
            if (!bCollideWorld) SwitchPaths();
        }

        /// <summary>Hub2.QuidditchPawn.SwitchPaths: the next path — after hiding, by a transition path, or at once.</summary>
        public virtual void SwitchPaths()
        {
            ChooseNextPath();
            if (fHideTime > 0.0f)
            {
                Hide();
                SetTimer(fHideTime, false);
            }
            else if (bUseTransitionPaths) GotoState("GetBackOnPath");
            else FlyOnPath(Path[CurPath]);
        }

        /// <summary>Hub2.QuidditchPawn.Timer: the hide time is over — fly the current path and show.</summary>
        public override void Global_Timer()
        {
            FlyOnPath(Path[CurPath]);
            Show();
        }

        /// <summary>Hub2.QuidditchPawn.SeekTarget: new target (and launch proximity); Pursue → GetBackOnPath, else Seeking.</summary>
        public virtual void SeekTarget(Pawn NewTarget, float fNewLaunchProximity = default)
        {
            Target = NewTarget;
            if (fNewLaunchProximity > 0f) fLaunchProximity = fNewLaunchProximity;
            if (IsInState("Pursue")) GotoState("GetBackOnPath");
            else if (!(IsInState("Seeking") || IsInState("GetBackOnPath"))) GotoState("Seeking");
        }

        /// <summary>Hub2.QuidditchPawn.SetLaunchParameters.</summary>
        public virtual void SetLaunchParameters(float fSpeed, float fVelocityCompensation)
        {
            fLaunchSpeed = fSpeed;
            fLaunchVelocityCompensation = fVelocityCompensation;
        }

        /// <summary>Hub2.QuidditchPawn.LaunchAtTarget: fly at the target as a projectile (leading by part of its velocity).</summary>
        public virtual void LaunchAtTarget(Pawn NewTarget, Actor NewEmitter = default, float fLife = default)
        {
            var v = Normal(NewTarget.Location - Location) * fLaunchSpeed;
            v += fLaunchVelocityCompensation * NewTarget.Velocity;
            ConvertIntoProjectile(NewEmitter, v, fLife);
            GotoState("Targeting");
        }

        /// <summary>Hub2.QuidditchPawn.ConvertIntoProjectile: off the path, projectile physics, non-blocking (touches), life limit.</summary>
        public virtual void ConvertIntoProjectile(Actor NewEmitter, Vector NewVelocity, float fLife = default)
        {
            StopFlyingOnPath();
            SetPhysics(EPhysics.PHYS_Projectile);
            Emitter = NewEmitter;
            Velocity = NewVelocity;
            Acceleration = Vector.Zero;
            bProjectile = true;
            bBlockActors = false;
            bBlockPlayers = false;
            fLifeSpanAsProjectile = fLife == 0f ? fDefaultLifeSpanAsProjectile : fLife;
        }

        /// <summary>Hub2.QuidditchPawn.FinishProjectile: recycled onto a path (seeking again) or destroyed.</summary>
        public virtual void FinishProjectile()
        {
            if (bRecycle)
            {
                SetPhysics(EPhysics.PHYS_Flying);
                bProjectile = false;
                Emitter = null;
                SwitchPaths();
                if (IsInState("Targeting")) GotoState("Seeking");
            }
            else Destroy();
        }

        /// <summary>Hub2.QuidditchPawn.Touch: a projectile ends on anything but its emitter; a mine explodes on its target.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (bProjectile && Other != Emitter) FinishProjectile();
            else if (bMine && Other == Target) ExplodeMine();
        }

        /// <summary>Hub2.QuidditchPawn.HitWall: a projectile ends.</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (bProjectile) FinishProjectile();
        }

        /// <summary>Hub2.QuidditchPawn.TakeDamage: ignored.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>Hub2.QuidditchPawn.DeployAsMine: off the path, still, non-blocking, bobbing where laid (state LyingInWait).</summary>
        public virtual void DeployAsMine(Pawn NewTarget, Actor NewEmitter = default, float fLife = default)
        {
            StopFlyingOnPath();
            SetPhysics(EPhysics.PHYS_None);
            Emitter = NewEmitter;
            Target = NewTarget;
            Velocity = Vector.Zero;
            Acceleration = Vector.Zero;
            DeployedLocation = Location;
            bMine = true;
            bBlockActors = false;
            bBlockPlayers = false;
            fLifeSpanAsMine = fLife == 0f ? fDefaultLifeSpanAsMine : fLife;
            GotoState("LyingInWait");
        }

        /// <summary>Hub2.QuidditchPawn.ExplodeMine: explosion sound and particles; FinishMine.</summary>
        public virtual void ExplodeMine()
        {
            if (!ExplosionSound.IsNone) PlaySound(ExplosionSound, Hp1Slot.Interact, 1.0f, false, 10000.0f);
            if (ExplosionFX != null) Spawn(ExplosionFX);
            FinishMine();
        }

        /// <summary>Hub2.QuidditchPawn.FinishMine: recycled onto a path (cruising) or destroyed.</summary>
        public virtual void FinishMine()
        {
            if (bRecycle)
            {
                SetPhysics(EPhysics.PHYS_Flying);
                bMine = false;
                Emitter = null;
                SwitchPaths();
                GotoState("Cruising");
            }
            else Destroy();
        }

        static int SleepLoop(Actor self, int pc)
        {
            switch (pc)
            {
                case 0:
                case 1:
                    self.Sleep(0.1f);
                    return 1;
            }
            return HP.Sim.StateNode.Stop;
        }

        /// <summary>state Hub2.QuidditchPawn.Cruising: flying the path.</summary>
        public partial class Cruising
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) => SleepLoop(a, pc);
        }

        /// <summary>state Hub2.QuidditchPawn.Seeking: flying the path until the target is close and sees it (then Pursue).</summary>
        public partial class Seeking
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchPawn)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        if (self.Target != null)
                        {
                            self.Dist = VSize(self.Location - self.Target.Location);
                            if (self.Dist <= self.fLaunchProximity && self.TargetCanSeeMe(self.Target))
                            {
                                self.StopFlyingOnPath();
                                self.GotoState("Pursue");
                                return Stop;
                            }
                        }
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub2.QuidditchPawn.Targeting: a projectile with a life limit.</summary>
        public partial class Targeting
        {
            public override void EndState(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.fLifeSpanAsProjectile != 0f) self.SetTimer(0.0f, false);
            }

            public override void Timer(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.bProjectile) self.FinishProjectile();
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchPawn)a;
                if (pc == 0 && self.fLifeSpanAsProjectile != 0f) self.SetTimer(self.fLifeSpanAsProjectile, false);
                return SleepLoop(a, pc);
            }
        }

        /// <summary>state Hub2.QuidditchPawn.LyingInWait: a mine bobbing where laid, with a life limit.</summary>
        public partial class LyingInWait
        {
            public override void EndState(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.fLifeSpanAsMine != 0f) self.SetTimer(0.0f, false);
            }

            public override void Timer(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.bMine) self.FinishMine();
            }

            /// <summary>Hub2.QuidditchPawn.LyingInWait.Tick: Super; bob (2.5·sin 4.5t, 2.5·sin 3.5t, 11·sin 8t) around the laid spot.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                base.Tick(a, DeltaTime);
                var self = (QuidditchPawn)a;
                float t = self.Level.TimeSeconds;
                var bob = new Vector(2.5f * (float)Math.Sin(4.5f * t), 2.5f * (float)Math.Sin(3.5f * t), 11.0f * (float)Math.Sin(8.0f * t));
                self.SetLocation(self.DeployedLocation + bob);
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchPawn)a;
                if (pc == 0 && self.fLifeSpanAsMine != 0f) self.SetTimer(self.fLifeSpanAsMine, false);
                return SleepLoop(a, pc);
            }
        }

        /// <summary>state Hub2.QuidditchPawn.Pursue: free flight at the target at launch speed (time and distance limits).</summary>
        public partial class Pursue
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchPawn)a;
                self.SetPhysics(EPhysics.PHYS_Flying);
                if (self.PursuitSound.IsNone || self.PursuitSound == self.FlyingSound)
                {
                    if (!self.FlyingSound.IsNone) self.PlaySound(self.FlyingSound, Hp1Slot.Misc, 2.0f, false, 10000.0f, 1.5f);
                }
                else self.PlaySound(self.PursuitSound, Hp1Slot.Misc, 1.0f, false, 10000.0f);
                self.Commentator?.SayComment(QuidCommentator.QuidComment.QC_BludgerPursuit, default, true);
                if (self.fPursuitTimeLimit != 0f) self.SetTimer(self.fPursuitTimeLimit, false);
            }

            public override void EndState(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.fPursuitTimeLimit != 0f) self.SetTimer(0.0f, false);
                if (!self.FlyingSound.IsNone) self.PlaySound(self.FlyingSound, Hp1Slot.Misc, 1.0f, false, 10000.0f);
                else if (!self.PursuitSound.IsNone) self.StopSound(self.PursuitSound, Hp1Slot.Misc);
            }

            /// <summary>
            /// Hub2.QuidditchPawn.Pursue.Tick: Super; speed schedule; target gone or outrun (fPursuitAbortDistance) → back
            /// on the path; turn toward it, accelerate and fly at fLaunchSpeed along the heading.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                base.Tick(a, DeltaTime);
                var self = (QuidditchPawn)a;
                self.CheckIfTimeForSpeedChange();
                var t = self.Target;
                if (t == null || t.bHidden)
                {
                    self.GotoState("GetBackOnPath");
                    if (t == null) return;
                }
                self.Dist = VSize(self.Location - t.Location);
                if (self.Dist > self.fPursuitAbortDistance)
                {
                    self.Commentator?.SayComment(QuidCommentator.QuidComment.QC_BludgerMiss, default, true);
                    self.GotoState("GetBackOnPath");
                }
                self.DesiredRotation = ToRotator(t.Location - self.Location);
                GetAxes(self.Rotation, out var X, out _, out _);
                self.Acceleration = 200000.0f * X;
                self.Velocity = self.fLaunchSpeed * X;
                self.AirSpeed = self.fLaunchSpeed;
                self.DesiredSpeed = self.AirSpeed;
            }

            /// <summary>Hub2.QuidditchPawn.Pursue.Touch: "bludger hit" (the target) or "bludger miss"; back on the path.</summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (QuidditchPawn)a;
                self.Commentator?.SayComment(Other == self.Target ? QuidCommentator.QuidComment.QC_BludgerHit : QuidCommentator.QuidComment.QC_BludgerMiss, default, true);
                self.GotoState("GetBackOnPath");
            }

            /// <summary>Hub2.QuidditchPawn.Pursue.Timer: "bludger miss"; back on the path.</summary>
            public override void Timer(Actor a)
            {
                var self = (QuidditchPawn)a;
                self.Commentator?.SayComment(QuidCommentator.QuidComment.QC_BludgerMiss, default, true);
                self.GotoState("GetBackOnPath");
            }
        }

        /// <summary>state Hub2.QuidditchPawn.GetBackOnPath: a two-point return path to the second-closest point of the path.</summary>
        public partial class GetBackOnPath
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchPawn)a;
                var path = self.Path[self.CurPath < 0 ? 0 : self.CurPath];
                if (path.IsNone)
                {
                    self.GotoState(self.Target != null ? "Seeking" : "Cruising");
                    return;
                }
                InterpolationPoint closest = null, second = null;
                float dClosest = 999999.0f, dSecond = 999999.0f;
                int iClosest = 0, iSecond = 0;
                foreach (var i in self.AllActors<InterpolationPoint>(path))
                {
                    float d = VSize(self.Location - i.Location);
                    if (d < dClosest)
                    {
                        dSecond = dClosest; second = closest; iSecond = iClosest;
                        closest = i; dClosest = d; iClosest = i.Position;
                    }
                    else if (d < dSecond)
                    {
                        second = i; dSecond = d; iSecond = i.Position;
                    }
                }
                if (second == null) { second = closest; iSecond = iClosest; }
                self.iReturnPoint = iSecond;
                if (second == null)
                {
                    self.FlyOnPath(path);
                    self.GotoState(self.Target != null ? "Seeking" : "Cruising");
                    return;
                }
                if (self.ReturnPath[1] == null)
                {
                    self.ReturnPath[1] = self.Spawn<DynamicInterpolationPoint>();
                    self.ReturnPath[1].Tag = self.ReturnPath[1].ObjectName;
                    self.ReturnPath[1].Position = 1;
                    self.ReturnPath[1].bEndOfPath = true;
                }
                var r1 = self.ReturnPath[1];
                r1.SetLocation(second.Location);
                r1.SetRotation(second.Rotation);
                r1.DesiredSpeed = second.DesiredSpeed;
                r1.StartControlPoint = second.StartControlPoint;
                r1.EndControlPoint = second.EndControlPoint;
                if (self.ReturnPath[0] == null)
                {
                    var r0n = self.Spawn<DynamicInterpolationPoint>(null, r1.Tag);
                    self.ReturnPath[0] = r0n;
                    r0n.Position = 0;
                    r0n.bEndOfPath = false;
                    r0n.Next = r1; r0n.Prev = r1;
                    r1.Next = r0n; r1.Prev = r0n;
                }
                var r0 = self.ReturnPath[0];
                r0.SetLocation(self.Location);
                r0.SetRotation(self.Rotation);
                r0.DesiredSpeed = VSize(self.Velocity);
                GetAxes(self.Rotation, out var X, out _, out _);
                r0.StartControlPoint = 1000.0f * X;
                r0.EndControlPoint = -1000.0f * X;
                self.SetCollision(true, false, false);
                self.bCollideWorld = false;
                self.bInterpolating = true;
                self.SetPhysics(EPhysics.PHYS_None);
                self.bGettingBackOnPath = true;
                self.IM = (InterpolationManager)self.Spawn(typeof(InterpolationManager), self);
                self.IM?.Init(r1, 1.0f, false);
            }

            public override void EndState(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.bGettingBackOnPath)
                {
                    self.bGettingBackOnPath = false;
                    self.StopFlyingOnPath();
                }
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                base.Tick(a, DeltaTime);
                ((QuidditchPawn)a).CheckIfTimeForSpeedChange();
            }

            /// <summary>Hub2.QuidditchPawn.GetBackOnPath.FinishedInterpolation: back on the path (from point 0, see FlyOnPath).</summary>
            public override void FinishedInterpolation(Actor a, Actor Other)
            {
                var self = (QuidditchPawn)a;
                if (self.IM != null)
                {
                    self.IM = null;
                    self.bGettingBackOnPath = false;
                    self.FlyOnPath(self.Path[self.CurPath < 0 ? 0 : self.CurPath], self.iReturnPoint);
                    self.GotoState(self.Target != null ? "Seeking" : "Cruising");
                }
            }
        }
    }

    /// <summary>Hand port of Hub2.Snitch (work/hp1/src/Hub2/Snitch.uc): the golden snitch / flying key with its hoop trail.</summary>
    public partial class Snitch
    {
        /// <summary>
        /// Hub2.Snitch.PostBeginPlay: snitch mesh and particles when unset; forced trail settings (trail on, a hoop every
        /// 1.5 s, two hoops long, starting at the snitch, visible); Super; the hoop trail on; flap.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            if (Mesh.IsNone) Mesh = "HProps.GoldenSnitchMesh";
            if (ParticleTrail == null) ParticleTrail = typeof(Snitch_FX);
            bHasHoopTrail = true;
            fHoopSpacing = 1.5f;
            HoopTrailLen = 2;
            InitialHoopTrailEnd = 0;
            bHoopsVisible = true;
            base.Global_PostBeginPlay();
            if (bHasHoopTrail)
            {
                HoopTrail = (BroomHoopTrail)Spawn(typeof(BroomHoopTrail), null, "HoopTrail");
                if (HoopTrail != null)
                {
                    HoopTrail.Emitter = this;
                    HoopTrail.SetTrailProperties(fHoopSpacing, HoopTrailLen, InitialHoopTrailEnd, bHoopsVisible, bTrackProgress);
                    HoopTrail.GotoState("TrailOn");
                }
            }
            else HoopTrail = null;
            LoopAnim("Flap");
        }

        /// <summary>Hub2.Snitch.Hide: Super; trail off.</summary>
        public override void Hide()
        {
            base.Hide();
            HoopTrail?.GotoState("TrailOff");
        }

        /// <summary>Hub2.Snitch.Show: Super; trail on.</summary>
        public override void Show()
        {
            base.Show();
            HoopTrail?.GotoState("TrailOn");
        }
    }

    /// <summary>Hand port of Hub2.Bludger (work/hp1/src/Hub2/Bludger.uc): hurts the pawn it hits (Draco's mines, angry keys).</summary>
    public partial class Bludger
    {
        /// <summary>Hub2.Bludger.PostBeginPlay: bludger mesh and particles when unset; Super; hit sounds; recycled after use.</summary>
        public override void Global_PostBeginPlay()
        {
            if (Mesh.IsNone) Mesh = "HProps.QuidditchBludgerMesh";
            if (ParticleTrail == null) ParticleTrail = typeof(Bludger_FX);
            base.Global_PostBeginPlay();
            HitSounds[0] = "HPSounds.Quidditch_sfx.Q_Bludger_Hit1";
            HitSounds[1] = "HPSounds.Quidditch_sfx.Q_Bludger_Hit2";
            bRecycle = true;
        }

        /// <summary>
        /// Hub2.Bludger.Touch: a pawn other than the emitter — a mine explodes on its target and hurts it; otherwise a hit
        /// sound, damage, and QuidditchPawn's touch (projectile end).
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            var Subject = Other as Pawn;
            if (Subject == null || Subject == Emitter) return;
            if (bMine)
            {
                if (Other == Target)
                {
                    ExplodeMine();
                    Subject.TakeDamage(Damage, this, Location, 100f * Normal(Velocity), "Bludgered");
                    FinishMine();
                }
            }
            else
            {
                PlaySound(HitSounds[Rand(NUM_HIT_SOUNDS)], Hp1Slot.Interact, null, false, 2000.0f);
                Subject.TakeDamage(Damage, this, Location, 100f * Normal(Velocity), "Bludgered");
                base.Global_Touch(Other);
            }
        }
    }

    /// <summary>Hand port of Hub2.ThrownRemembrall (work/hp1/src/Hub2/ThrownRemembrall.uc): Draco's throw in the win cut scene.</summary>
    public partial class ThrownRemembrall
    {
        /// <summary>Hub2.ThrownRemembrall.PostBeginPlay: Remembrall mesh, Quaffle particles; Super; wait (not flying) until triggered.</summary>
        public override void Global_PostBeginPlay()
        {
            if (Mesh.IsNone) Mesh = "HProps.RememberallMesh";
            if (ParticleTrail == null) ParticleTrail = typeof(Quaffle_FX);
            base.Global_PostBeginPlay();
            StopFlyingOnPath();
        }

        /// <summary>Hub2.ThrownRemembrall.Trigger: fly the path, shown.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            FlyOnPath(Path[CurPath]);
            Show();
        }

        /// <summary>Hub2.ThrownRemembrall.FinishedInterpolation: just hide at the end.</summary>
        public override void Global_FinishedInterpolation(Actor Other) => Hide();
    }

    /// <summary>
    /// Hand port of Hub2.BroomHoopTrail (work/hp1/src/Hub2/BroomHoopTrail.uc): 20 recycled hoops laid behind a flying
    /// emitter every fHoopSpacing seconds; flying through them in order counts down HoopsToGo (progress for the referee).
    /// </summary>
    public partial class BroomHoopTrail
    {
        /// <summary>Hub2.BroomHoopTrail.PostBeginPlay: Super; player, referee; 20 spawned hoops (stage 0); sounds; trail off.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = null;
            foreach (var h in AllActors<baseHarry>()) { PlayerHarry = h; break; }
            Referee = null;
            foreach (var r in AllActors<GameReferee>()) { Referee = r; break; }
            CurrentStage = 1;
            for (int i = 0; i < MaxHoops; ++i)
            {
                var pos = new Vector((i + 1) * 20, 0f, -100f);
                Hoops[i] = (BroomHoop)Spawn(typeof(BroomHoop), null, "Hoop", pos, new Rotator(0, 0, 0));
                if (Hoops[i] == null) continue;
                Hoops[i].HoopNumber = i;
                Hoops[i].Stage = 0;
            }
            HoopSounds[0] = "HPSounds.Quidditch_sfx.Q_Through_Hoop";
            for (int i = 1; i < 16; i++) HoopSounds[i] = "HPSounds.Quidditch_sfx.Q_Through_Hoop" + i.ToString("00");
            InitialState = "TrailOff";
        }

        /// <summary>Hub2.BroomHoopTrail.SetTrailProperties.</summary>
        public virtual void SetTrailProperties(float fNewHoopSpacing, int NewTrailLen, int NewInitialTrailEnd, bool bNewHoopsVisible, bool bNewTrackProgress)
        {
            fHoopSpacing = fNewHoopSpacing;
            TrailLen = NewTrailLen;
            InitialTrailEnd = NewInitialTrailEnd;
            bHoopsVisible = bNewHoopsVisible;
            bTrackProgress = bNewTrackProgress;
        }

        /// <summary>Hub2.BroomHoopTrail.SetHoopsToHit.</summary>
        public virtual void SetHoopsToHit(int NewHoopsToHit) => HoopsToHit = NewHoopsToHit;

        /// <summary>Hub2.BroomHoopTrail.ChangeHoopAppearance: the stage's ring particles (Ring1..5), when hoops are visible.</summary>
        public virtual void ChangeHoopAppearance(BroomHoop Hoop, int ParticleStage)
        {
            switch (ParticleStage)
            {
                case 1: Hoop.attachedParticleClass = typeof(Ring1); break;
                case 2: Hoop.attachedParticleClass = typeof(Ring2); break;
                case 3: Hoop.attachedParticleClass = typeof(Ring3); break;
                case 4: Hoop.attachedParticleClass = typeof(Ring4); break;
                case 5: Hoop.attachedParticleClass = typeof(Ring5); break;
            }
            if (bHoopsVisible) Hoop.changeAttachedParticleFX(Hoop.attachedParticleClass);
        }

        /// <summary>
        /// Hub2.BroomHoopTrail.SetTrailEnd: hoops outside the trail vanish; up to TrailLen laid hoops from the end on (not
        /// past the emitter's next slot) become next-to-hit in the current stage's look.
        /// </summary>
        public virtual void SetTrailEnd(int NewTrailEnd)
        {
            int i = NewTrailEnd;
            for (int todo = MaxHoops - TrailLen; todo > 0; --todo)
            {
                --i;
                if (i < 0) i += MaxHoops;
                var h = Hoops[i];
                if (h != null && !(h.IsInState("HoopInvisible") || h.IsInState("HoopDisappearing"))) h.GotoState("HoopDisappearing");
            }
            i = NewTrailEnd;
            for (int todo = TrailLen; todo > 0 && i != NextHoopToUse; --todo)
            {
                var h = Hoops[i];
                if (h != null && i < ValidHoops && (h.IsInState("HoopInvisible") || h.IsInState("HoopDisappearing")))
                {
                    if (h.Stage != CurrentStage)
                    {
                        h.Stage = CurrentStage;
                        ChangeHoopAppearance(h, CurrentStage);
                    }
                    h.GotoState("HoopNextToHit");
                }
                ++i;
                if (i >= MaxHoops) i = 0;
            }
        }

        /// <summary>Hub2.BroomHoopTrail.UpdateStage: stage 5 − 4·HoopsToGo/HoopsToHit (integer).</summary>
        public virtual void UpdateStage()
        {
            if (HoopsToHit == 0) return;   // division by zero in the original script (an error, the stage stays)
            int NewStage = 5 - (4 * HoopsToGo / HoopsToHit);
            if (CurrentStage != NewStage) CurrentStage = NewStage;
        }

        /// <summary>Hub2.BroomHoopTrail.OnHoopTouch: default — nothing (TrailOn handles it).</summary>
        public virtual void Global_OnHoopTouch(BroomHoop Hoop) { }

        /// <summary>state Hub2.BroomHoopTrail.TrailOff: every hoop hidden.</summary>
        public partial class TrailOff
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoopTrail)a;
                for (int i = 0; i < MaxHoops; ++i) self.Hoops[i]?.GotoState("HoopInvisible");
            }
        }

        /// <summary>state Hub2.BroomHoopTrail.TrailOn: laying hoops behind the emitter; Harry's passes count.</summary>
        public partial class TrailOn
        {
            /// <summary>Hub2.BroomHoopTrail.TrailOn.BeginState: start empty, full HoopsToGo, a hoop every fHoopSpacing.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BroomHoopTrail)a;
                self.NextHoopToUse = 0;
                self.ValidHoops = 0;
                self.TrailEnd = self.NextHoopToUse - self.InitialTrailEnd;
                if (self.TrailEnd < 0) self.TrailEnd += MaxHoops;
                self.SetTrailEnd(self.TrailEnd);
                self.HoopsToGo = self.HoopsToHit;
                self.NextHoopToHit = -1;
                self.SetTimer(self.fHoopSpacing, true);
            }

            /// <summary>
            /// Hub2.BroomHoopTrail.TrailOn.Timer: lay the next hoop (hidden) at the emitter; a trail end left too far behind
            /// moves up and costs progress (all of it when it runs out); a short trail grows; progress changes go to the
            /// referee.
            /// </summary>
            public override void Timer(Actor a)
            {
                var self = (BroomHoopTrail)a;
                var Hoop = self.Hoops[self.NextHoopToUse];
                if (Hoop != null)
                {
                    Hoop.GotoState("HoopInvisible");
                    if (self.Emitter != null)
                    {
                        Hoop.SetLocation(self.Emitter.Location);
                        Hoop.SetRotation(self.Emitter.Rotation);
                    }
                }
                ++self.ValidHoops;
                self.fBirthTimeOfNewestHoop = self.Level.TimeSeconds;
                ++self.NextHoopToUse;
                if (self.NextHoopToUse >= MaxHoops) self.NextHoopToUse = 0;
                int OldHoopsToGo = self.HoopsToGo;
                int EndSetBack = self.NextHoopToUse - 1 - self.TrailEnd;
                if (EndSetBack < 0) EndSetBack += MaxHoops;
                if (EndSetBack > self.InitialTrailEnd)
                {
                    self.TrailEnd = self.NextHoopToUse - 1 - self.InitialTrailEnd;
                    if (self.TrailEnd < 0) self.TrailEnd += MaxHoops;
                    self.NextHoopToHit = self.TrailEnd;
                    self.SetTrailEnd(self.TrailEnd);
                    self.HoopsToGo += EndSetBack - self.InitialTrailEnd;
                    if (self.HoopsToGo >= self.HoopsToHit)
                    {
                        self.NextHoopToHit = -1;
                        self.HoopsToGo = self.HoopsToHit;
                    }
                    if (self.bTrackProgress)
                    {
                        self.bSpeedBoostSuggested = false;
                        self.UpdateStage();
                    }
                }
                else if (EndSetBack < self.TrailLen) self.SetTrailEnd(self.TrailEnd);
                if (self.bTrackProgress && self.HoopsToGo != OldHoopsToGo) self.Referee?.Trigger(self, null);
            }

            /// <summary>
            /// Hub2.BroomHoopTrail.TrailOn.OnHoopTouch: a live hoop: one less to go (skipped hoops set it back), the trail
            /// end moves past it, progress is capped by the gap to the emitter (then a boost is suggested), its sound, new
            /// stage and trail; progress changes go to the referee.
            /// </summary>
            public override void OnHoopTouch(BroomHoopTrail self, BroomHoop Hoop)
            {
                if (Hoop.IsInState("HoopInvisible") || Hoop.IsInState("HoopDisappearing")) return;
                int OldHoopsToGo = self.HoopsToGo;
                --self.HoopsToGo;
                if (Hoop.HoopNumber == self.NextHoopToHit)
                {
                    if (self.HoopsToGo < 0) self.HoopsToGo = 0;
                }
                else if (self.NextHoopToHit != -1)
                {
                    int skipped = Hoop.HoopNumber - self.NextHoopToHit;
                    if (skipped < 0) skipped += MaxHoops;
                    self.HoopsToGo += skipped;
                    if (self.HoopsToGo >= self.HoopsToHit) self.HoopsToGo = self.HoopsToHit - 1;
                }
                self.NextHoopToHit = Hoop.HoopNumber + 1;
                if (self.NextHoopToHit >= MaxHoops) self.NextHoopToHit = 0;
                self.TrailEnd = self.NextHoopToHit;
                int VisibleLen = self.NextHoopToUse - self.TrailEnd;
                if (VisibleLen < 0) VisibleLen += MaxHoops;
                if (self.HoopsToGo < VisibleLen)
                {
                    self.HoopsToGo = VisibleLen;
                    self.bSpeedBoostSuggested = true;
                }
                else self.bSpeedBoostSuggested = false;
                int HoopSound = 15 - self.HoopsToGo;
                if (HoopSound < 1) HoopSound = 1;
                Hoop.PlaySound(self.HoopSounds[Math.Min(HoopSound, 15)]);
                self.UpdateStage();
                self.SetTrailEnd(self.TrailEnd);
                if (self.HoopsToGo != OldHoopsToGo)
                {
                    if (self.HoopsToGo == 0) self.PlayerHarry?.ClientMessage("Hit all the hoops!");
                    self.Referee?.Trigger(self, null);
                }
            }

            /// <summary>Hub2.BroomHoopTrail.TrailOn.EndState: timer off, no boost hint; unfinished progress is lost (referee told).</summary>
            public override void EndState(Actor a)
            {
                var self = (BroomHoopTrail)a;
                self.SetTimer(0.0f, false);
                self.bSpeedBoostSuggested = false;
                if (self.bTrackProgress && self.HoopsToGo != 0 && self.HoopsToGo != self.HoopsToHit)
                {
                    self.HoopsToGo = self.HoopsToHit;
                    self.Referee?.Trigger(self, null);
                }
            }
        }
    }

    /// <summary>
    /// Hand port of Hub2.BroomDraco (work/hp1/src/Hub2/BroomDraco.uc): Draco flying his path with the Remembrall, adjusting
    /// speed to Harry, laying bludger mines, counting Harry's bumps, spinning out on the final bump (M4.9).
    /// </summary>
    public partial class BroomDraco
    {
        /// <summary>Hub2.BroomDraco.PreBeginPlay: Super; referee, BroomHarry; no bumps.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            Referee = null;
            foreach (var r in AllActors<GameReferee>()) { Referee = r; break; }
            Harry = null;
            foreach (var h in AllActors<BroomHarry>()) { Harry = h; break; }
            Bumps = 0;
        }

        /// <summary>Hub2.BroomDraco.PostBeginPlay: Super; his offence line and bump emotes through Harry's narrator.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            string txt = "";
            var n = Harry?.theNarrator;
            if (n == null) return;
            n.FindDialog("125DracoMalfoy_Intro7", ref OffenseDlgSound, ref txt);
            n.FindDialog("EmotiveDracoMalfoy12", ref BumpEmoteSounds[0], ref txt);
            n.FindDialog("EmotiveDracoMalfoy13", ref BumpEmoteSounds[1], ref txt);
            n.FindDialog("EmotiveDracoMalfoy14", ref BumpEmoteSounds[2], ref txt);
            n.FindDialog("EmotiveDracoMalfoy11", ref FinalBumpEmoteSound, ref txt);
        }

        /// <summary>
        /// Hub2.BroomDraco.Touch: Harry bumping him (not the final bump): stumble, sounds, count; one short of the win →
        /// tell the referee.
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            if (!bHit && Other == Harry && Bumps < BumpsToWin - 1)
            {
                bHit = true;
                PlayAnim("Bumped");
                PlaySound(HitSounds[Rand(NUM_HIT_SOUNDS)], Hp1Slot.Interact, 0.7f);
                PlaySound(BumpEmoteSounds[Rand(NUM_BUMP_EMOTES)], Hp1Slot.Talk, null, false, 2000.0f);
                ++Bumps;
                if (Bumps >= BumpsToWin - 1) Referee?.Trigger(this, null);
                Velocity = new Vector(0f, 0f, 1f);
            }
        }

        /// <summary>Hub2.BroomDraco.OnBroomBump: Harry's final, intentional bump — spin out.</summary>
        public virtual void OnBroomBump(Actor Other)
        {
            if (!bHit && Other == Harry)
            {
                bHit = true;
                PlayAnim("Bumped");
                PlaySound(HitSounds[Rand(NUM_HIT_SOUNDS)], Hp1Slot.Interact, 1.0f);
                PlaySound(FinalBumpEmoteSound, Hp1Slot.Talk, null, false, 2000.0f);
                GotoState("SpinOut");
                Velocity = new Vector(0f, 0f, 1f);
            }
        }

        /// <summary>Hub2.BroomDraco.GetHealth: 1 − bumps/BumpsToWin (his HUD bar).</summary>
        public override float GetHealth() => 1.0f - (float)Bumps / BumpsToWin;

        /// <summary>Hub2.BroomDraco.SetTimeForNextBludger: timer in [min, max) seconds.</summary>
        public virtual void SetTimeForNextBludger()
        {
            float t = FRand() * (fBludgerLaunchTimeMax - fBludgerLaunchTimeMin) + fBludgerLaunchTimeMin;
            SetTimer(t, false);
        }

        /// <summary>Hub2.BroomDraco.DetermineWhereHarryIs: distance; Harry ahead when more than 50 away in front.</summary>
        public virtual void DetermineWhereHarryIs()
        {
            var rel = (Harry != null ? Harry.Location : Vector.Zero) - Location;
            Dist = VSize(rel);
            bHarryAhead = Dist > 50.0f && Dot(rel, ToVector(Rotation)) > 0.0f;
        }

        /// <summary>state Hub2.BroomDraco.Idle: hover.</summary>
        public partial class Idle
        {
            public override void BeginState(Actor a) => a.LoopAnim("Hover_Idle");
        }

        /// <summary>state Hub2.BroomDraco.Fly: flying the path, matching Harry's pace, laying bludgers when Harry is behind.</summary>
        public new partial class Fly
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomDraco)a;
                self.LoopAnim("Fly_Forward");
                self.bTimeToLaunchABludger = false;
                self.SetTimeForNextBludger();
            }

            public override void EndState(Actor a)
            {
                var self = (BroomDraco)a;
                self.SetTimer(0.0f, false);
                self.bTimeToLaunchABludger = false;
            }

            public override void Timer(Actor a)
            {
                var self = (BroomDraco)a;
                self.bTimeToLaunchABludger = true;
                self.SetTimeForNextBludger();
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub2.BroomDraco.Fly code: after each animation, where is Harry: ahead → fly fast (max(near, Harry + 50));
            /// behind → look back now and then (30 %), taunt when more than 2000 away, lay a bludger mine / throw one
            /// (Throw_Back) at the bludger time when Harry is 200..1000 away and the game is not nearly won; far (500) /
            /// near speed.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BroomDraco)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.DetermineWhereHarryIs();
                        if (self.bHarryAhead)
                        {
                            self.LoopAnim("Fly_Forward", 1f, 0.5f);
                            self.IPSpeed = Math.Max(self.fNearSpeed, VSize(self.Harry != null ? self.Harry.Velocity : Vector.Zero) + 50f);
                            goto case 1;
                        }
                        if (self.FRand() < 0.7f) self.LoopAnim("Fly_Forward", 1f, 0.5f);
                        else self.LoopAnim("Look_Back", 1f, 0.5f);
                        if (self.Dist > 2000f)
                        {
                            self.GotoState("Taunt");
                            return Stop;
                        }
                        if (self.bTimeToLaunchABludger)
                        {
                            if (self.Dist <= self.fBludgerLaunchOuterProximity && self.Dist > self.fBludgerLaunchInnerProximity
                                && self.Bumps < self.BumpsToWin - 1)
                            {
                                self.LoopAnim("Throw_Back", 1f, 0.1f);
                                self.FinishAnim();
                                return 3;
                            }
                            self.bTimeToLaunchABludger = false;
                        }
                        goto case 4;
                    case 3:
                        if (!self.OffenseDlgSound.IsNone) self.PlaySound(self.OffenseDlgSound, Hp1Slot.Talk, null, false, 2000.0f);
                        self.LaunchedBludger = (Bludger)self.Spawn(typeof(Bludger), null, default, self.Location, new Rotator(0, 0, 0));
                        if (self.LaunchedBludger != null && self.Harry != null)
                        {
                            self.LaunchedBludger.bRecycle = false;
                            switch (self.OffenseType)
                            {
                                case DracoOffenseType.OT_BludgerProjectile:
                                    self.LaunchedBludger.SetLaunchParameters(self.fBludgerLaunchSpeed, self.fBludgerVelocityCompensation);
                                    self.LaunchedBludger.LaunchAtTarget(self.Harry, self);
                                    break;
                                case DracoOffenseType.OT_BludgerMine:
                                    self.LaunchedBludger.DeployAsMine(self.Harry, self, 20.0f);
                                    break;
                            }
                        }
                        self.bTimeToLaunchABludger = false;
                        goto case 4;
                    case 4:
                        self.IPSpeed = self.Dist > 500f ? self.fFarSpeed : self.fNearSpeed;
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub2.BroomDraco.Taunt: hover and taunt (IPSpeed 10) until Harry is within 675, then fly at 400.</summary>
        public partial class Taunt
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (BroomDraco)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Taunt");
                        self.IPSpeed = 10f;
                        goto case 1;
                    case 1:
                        self.Dist = VSize(self.Location - (self.Harry != null ? self.Harry.Location : Vector.Zero));
                        if (self.Dist < 675f)
                        {
                            self.IPSpeed = 400f;
                            self.GotoState("Fly");
                            return Stop;
                        }
                        self.Sleep(0.01f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub2.BroomDraco.SpinOut: camera to the boss view, spin 1.8 s, off the path, tell the referee, idle.</summary>
        public partial class SpinOut
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (BroomDraco)a;
                switch (pc)
                {
                    case 0:
                        self.Harry?.Cam?.GotoState("BossState");
                        self.LoopAnim("Spin_Out");
                        self.Sleep(1.8f);
                        return 1;
                    case 1:
                        {
                            self.StopFlyingOnPath();
                            int v = self.FrameVersion;
                            self.Referee?.Trigger(self, null);
                            if (self.FrameVersion != v) return Stop;
                            self.GotoState("Idle");
                            return Stop;
                        }
                }
                return Stop;
            }
        }

        /// <summary>state Hub2.BroomDraco.Cruise: nothing but animation and physics.</summary>
        public partial class Cruise
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                    case 1:
                        a.Sleep(0.01f);
                        return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub2.RemembrallReferee (work/hp1/src/Hub2/RemembrallReferee.uc): the Remembrall chase on Lev2_RemChase
    /// (M4.9): intro, Draco flies, Harry chases (wrong-way warning), bumps Draco until the final action-key bump, Draco
    /// spins out and the win cut scene throws the Remembrall.
    /// </summary>
    public partial class RemembrallReferee
    {
        /// <summary>Hub2.RemembrallReferee.PostBeginPlay: Super; Harry, Draco; Harry's HUD class QuidHud; start in GameIntro.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            Harry = null;
            foreach (var h in AllActors<BroomHarry>()) { Harry = h; break; }
            Draco = null;
            foreach (var d in AllActors<BroomDraco>()) { Draco = d; break; }
            bWrongWay = false;
            bWasWrongWay = false;
            if (Harry != null) Harry.HUDType = typeof(QuidHud);
            InitialState = "GameIntro";
        }

        /// <summary>Hub2.RemembrallReferee.NearestPathPoint: the closest point of Draco's current path loop.</summary>
        public virtual InterpolationPoint NearestPathPoint(Vector Location)
        {
            var first = Draco?.IM?.Dest;
            if (first == null) return null;
            InterpolationPoint closest = null;
            float best = 999999.0f;
            var ip = first;
            int guard = 0;
            do
            {
                float d = VSize(Location - ip.Location);
                if (d < best) { closest = ip; best = d; }
                ip = ip.Next;
            } while (ip != null && ip != first && guard++ < 10000);
            return closest;
        }

        /// <summary>Hub2.RemembrallReferee.IsHarryGoingWrongWay: Harry's heading against both path segments at the nearest point (mean dot &lt; −0.2).</summary>
        public virtual bool IsHarryGoingWrongWay()
        {
            var ip = NearestPathPoint(Harry.Location);
            if (ip == null || ip.Prev == null || ip.Next == null) return false;
            var s1 = Normal(ip.Location - ip.Prev.Location);
            var s2 = Normal(ip.Next.Location - ip.Location);
            var heading = ToVector(Harry.Rotation);
            return (Dot(heading, s1) + Dot(heading, s2)) / 2.0f < -0.2f;
        }

        static void Popup(RemembrallReferee self, string key, float life)
        {
            if (!(self.PlayerHarry?.myHUD is baseHud hud)) return;
            hud.ShowPopup(typeof(baseWarning));
            if (hud.curPopup is baseWarning w)
            {
                w.DisplayText = key;
                w.DisplayKey = key;     // Localize("all", key, "Pickup") when drawn
                w.LifeSpan = life;
            }
        }

        /// <summary>state Hub2.RemembrallReferee.GameIntro: the intro cut scene; its trigger starts Draco flying.</summary>
        public partial class GameIntro
        {
            public override void BeginState(Actor a) => a.TriggerEvent("Intro", a, null);

            public override void OnCutSceneEvent(GameReferee r, Name CutSceneTag)
            {
                var self = (RemembrallReferee)r;
                if (self.Draco != null)
                {
                    self.Draco.FlyOnPath(self.Draco.PathToFly);
                    self.Draco.GotoState("Fly");
                }
                self.GotoState("GameIntro2");
            }
        }

        /// <summary>state Hub2.RemembrallReferee.GameIntro2: Draco flying off; the end of the intro starts the chase.</summary>
        public partial class GameIntro2
        {
            public override void OnCutSceneEvent(GameReferee r, Name CutSceneTag)
            {
                var self = (RemembrallReferee)r;
                var h = self.Harry;
                if (h != null)
                {
                    h.AirSpeed = 10f;
                    h.Deceleration = Int(h.AirSpeedNormal - h.AirSpeed);
                    h.SetLookForTarget(self.Draco);
                }
                self.GotoState("GamePlay");
            }

            public override void EndState(Actor a) { }
        }

        /// <summary>state Hub2.RemembrallReferee.GamePlay: the chase.</summary>
        public partial class GamePlay
        {
            public override void BeginState(Actor a)
            {
                var self = (RemembrallReferee)a;
                self.fTimeToCheckHarry = self.Level.TimeSeconds + 1.0f;
            }

            /// <summary>Hub2.RemembrallReferee.GamePlay.Tick: once a second the wrong-way check (popup on, off).</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                base.Tick(a, DeltaTime);
                var self = (RemembrallReferee)a;
                if (self.Level.TimeSeconds < self.fTimeToCheckHarry || self.Harry == null) return;
                self.bWrongWay = self.IsHarryGoingWrongWay();
                if (self.bWrongWay && !self.bWasWrongWay) Popup(self, "ingame_help_28", 0f);
                else if (!self.bWrongWay && self.bWasWrongWay) (self.PlayerHarry?.myHUD as baseHud)?.DestroyPopup();
                self.bWasWrongWay = self.bWrongWay;
                self.fTimeToCheckHarry = self.Level.TimeSeconds + 1.0f;
            }

            public override void OnTouchEvent(GameReferee r, Pawn Subject, Actor Object)
            {
                var self = (RemembrallReferee)r;
                if (Subject == self.Harry)
                {
                    if (Object != self.Draco) self.PlayerHarry?.ClientMessage("Touched " + Object?.Tag);
                }
                else base.OnTouchEvent(r, Subject, Object);
            }

            /// <summary>Hub2.RemembrallReferee.GamePlay.OnTriggerEvent: Draco one bump from giving up → GameBump.</summary>
            public override void OnTriggerEvent(GameReferee r, Actor Other, Pawn EventInstigator)
            {
                var self = (RemembrallReferee)r;
                if (Other == self.Draco) self.GotoState("GameBump");
                else self.Global_OnTriggerEvent(Other, EventInstigator);   // Not the original: Super.Trigger would dispatch back here (endless script recursion); the default report instead
            }

            public override void OnPlayersDeath(GameReferee self) => self.GotoState("GameLost");

            public override void EndState(Actor a) { }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub2.RemembrallReferee.GamePlay code: Draco is Harry's boss target (his health bar).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (RemembrallReferee)a;
                if (pc == 0 && self.Harry != null) self.Harry.BossTarget = self.Draco;
                return Stop;
            }
        }

        /// <summary>state Hub2.RemembrallReferee.GameBump: Harry trails Draco; the action key gives the final bump (10 s).</summary>
        public partial class GameBump
        {
            public override void BeginState(Actor a)
            {
                var self = (RemembrallReferee)a;
                self.SetTimer(10.0f, false);
                var h = self.Harry;
                if (h == null) return;
                h.GotoState("Pursue");
                Popup(self, "hit_malfoy_text", 10f);
                if (h.Cam != null)
                {
                    h.Cam.CameraDistance = 50.0f;
                    h.Cam.CameraHeight = 100f;
                }
                if (h.StandardTarget != null) h.StandardTarget.TargetOffset = new Vector(100f, 10f, 50f);
                h.BossTarget = null;
            }

            public override void OnActionKeyPressed(GameReferee r)
            {
                base.OnActionKeyPressed(r);
                var self = (RemembrallReferee)r;
                self.Draco?.OnBroomBump(self.Harry);
                (self.PlayerHarry?.myHUD as baseHud)?.DestroyPopup();
            }

            /// <summary>Hub2.RemembrallReferee.GameBump.OnTriggerEvent: Draco gives up → GameWon.</summary>
            public override void OnTriggerEvent(GameReferee r, Actor Other, Pawn EventInstigator)
            {
                var self = (RemembrallReferee)r;
                if (Other == self.Draco)
                {
                    self.Harry?.SetLookForTarget(null);
                    self.GotoState("GameWon");
                }
                else self.Global_OnTriggerEvent(Other, EventInstigator);   // Not the original: Super.Trigger would recurse (see GamePlay)
            }

            /// <summary>Hub2.RemembrallReferee.GameBump.Timer: no bump in time — camera and Harry back to the chase.</summary>
            public override void Timer(Actor a)
            {
                var self = (RemembrallReferee)a;
                var h = self.Harry;
                if (h != null)
                {
                    h.Cam?.GotoState("QuidditchState");
                    if (h.StandardTarget != null) h.StandardTarget.TargetOffset = new Vector(100f, 0f, 50f);
                    if (h.Cam != null)
                    {
                        h.Cam.CameraHeight = 60.0f;
                        h.Cam.CameraDistance = 150.0f;
                    }
                    h.GotoState("PlayerWalking");
                }
                self.GotoState("GamePlay");
            }

            public override void EndState(Actor a)
            {
                var self = (RemembrallReferee)a;
                self.SetTimer(0.0f, false);
                self.Harry?.StopFlyingOnPath();
                if (self.Draco != null) --self.Draco.Bumps;
            }
        }

        /// <summary>state Hub2.RemembrallReferee.GameWon: the win cut scene.</summary>
        public partial class GameWon
        {
            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (RemembrallReferee)a;
                switch (pc)
                {
                    case 0:
                        if (self.Harry != null) self.Harry.BossTarget = null;
                        self.TriggerEvent("Win", self, null);
                        goto case 1;
                    case 1:
                        self.Sleep(0.01f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub2.RemembrallReferee.GameLost: after 0.5 s the chase starts over (RestartGame).</summary>
        public partial class GameLost
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Sleep(0.5f);
                        return 1;
                    case 1:
                        RestartGame(a);
                        return Stop;
                }
                return Stop;
            }
        }
    }

}

namespace HP.Game.HP1.HarryPotter
{
    using HP.Game.HP1.Hub2;

    /// <summary>
    /// Hand port of HarryPotter.QuidPlayer (work/hp1/src/HarryPotter/QuidPlayer.uc), the parts Draco uses (M4.9): path
    /// flying (intro path spliced into the main one), touch/hit stumbles, the Fly state. The Quidditch roles (Goalie,
    /// Beater, Chaser, Seeker states) are in Ported/HarryPotter/QuidPlayer.cs (M4.10).
    /// </summary>
    public partial class QuidPlayer
    {
        /// <summary>HarryPotter.QuidPlayer.PreBeginPlay: Super; no look target; return point 0.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            LookForTarget = null;
            iReturnPoint = 0;
        }

        /// <summary>HarryPotter.QuidPlayer.PostBeginPlay: Super; splice the intro path onto the main one and fly it first; flying; hit sounds.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (!Path_Intro.IsNone)
            {
                SplicePaths(Path_Intro, Path);
                PathToFly = Path_Intro;
            }
            else PathToFly = Path;
            SetPhysics(EPhysics.PHYS_Flying);
            HitSounds[0] = "HPSounds.Quidditch_sfx.Q_Collision1";
            HitSounds[1] = "HPSounds.Quidditch_sfx.Q_Collision2";
            HitSounds[2] = "HPSounds.Quidditch_sfx.Q_Collision3";
            bHit = false;
        }

        /// <summary>HarryPotter.QuidPlayer.FlyOnPath: from the path's point StartPoint (no rotation), interpolate from its Next.</summary>
        public virtual void FlyOnPath(Name Path, int StartPoint = default)
        {
            if (Path.IsNone) return;
            foreach (var i in AllActors<Engine.InterpolationPoint>(Path))
            {
                if (i.Position == StartPoint)
                {
                    SetLocation(i.Location);
                    SetCollision(true, false, false);
                    bCollideWorld = false;
                    bInterpolating = true;
                    SetPhysics(EPhysics.PHYS_None);
                    IM = (Engine.InterpolationManager)Spawn(typeof(Engine.InterpolationManager), this);
                    IM?.Init(i.Next, 1.0f, false);
                    break;
                }
            }
        }

        /// <summary>HarryPotter.QuidPlayer.StopFlyingOnPath: the manager ends (IM None first); world collision back.</summary>
        public virtual void StopFlyingOnPath()
        {
            if (IM != null)
            {
                var stop = IM;
                IM = null;
                stop.FinishedInterpolation(null);
            }
            bCollideWorld = true;
        }

        /// <summary>HarryPotter.QuidPlayer.SplicePaths: path 1's end point takes the place, rotation, speed and tangents of path 2's point.</summary>
        public virtual void SplicePaths(Name Path1, Name Path2, int iPath2SplicePointPos = default)
        {
            Engine.InterpolationPoint end = null, splice = null;
            foreach (var ip in AllActors<Engine.InterpolationPoint>(Path1)) if (ip.bEndOfPath) { end = ip; break; }
            foreach (var ip in AllActors<Engine.InterpolationPoint>(Path2)) if (ip.Position == iPath2SplicePointPos) { splice = ip; break; }
            if (end == null || splice == null) return;   // Accessed None in the original
            end.SetLocation(splice.Location);
            end.SetRotation(splice.Rotation);
            end.DesiredSpeed = splice.DesiredSpeed;
            end.StartControlPoint = splice.StartControlPoint;
            end.EndControlPoint = splice.EndControlPoint;
        }

        /// <summary>HarryPotter.QuidPlayer.SetLookForTarget.</summary>
        public virtual void SetLookForTarget(Actor NewLookForTarget) => LookForTarget = NewLookForTarget;

        /// <summary>HarryPotter.QuidPlayer.Touch: bumping a visible pawn (not the look target): stumble (Hit_Small 80 %), sound, damage.</summary>
        public override void Global_Touch(Actor Other)
        {
            var t = Other as Pawn;
            if (!bHit && Other != LookForTarget && t != null && !t.bHidden)
            {
                if (FRand() < 0.8f) PlayAnim("Hit_Small");
                else PlayAnim("Hit_Big");
                PlaySound(HitSounds[Rand(NUM_HIT_SOUNDS)], Hp1Slot.Interact, 0.7f, false, 1000.0f);
                t.TakeDamage(Damage, this, Location, 100f * Normal(Velocity), "Collided");
                Velocity = new Vector(0f, 0f, 1f);
                bHit = true;
            }
        }

        /// <summary>HarryPotter.QuidPlayer.HitWall: stumble.</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (!bHit)
            {
                if (FRand() < 0.8f) PlayAnim("Hit_Small");
                else PlayAnim("Hit_Big");
                bHit = true;
            }
        }

        /// <summary>HarryPotter.QuidPlayer.Trigger: restart on the intro path (or the main one).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            StopFlyingOnPath();
            PathToFly = !Path_Intro.IsNone ? Path_Intro : Path;
            FlyOnPath(PathToFly);
        }

        /// <summary>HarryPotter.QuidPlayer.FinishedInterpolation: the intro path ended — the main path.</summary>
        public override void Global_FinishedInterpolation(Actor Other)
        {
            PathToFly = Path;
            if (IM != null)
            {
                IM = null;
                FlyOnPath(PathToFly);
            }
        }

        /// <summary>HarryPotter.QuidPlayer.AnimEnd: the stumble is over.</summary>
        public override void Global_AnimEnd() => bHit = false;

        /// <summary>state HarryPotter.QuidPlayer.Fly: flying the path with idle flight animations.</summary>
        public partial class Fly
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidPlayer)a;
                self.LoopAnim("Fly");
                self.FlyOnPath(self.PathToFly);
            }

            public override void EndState(Actor a)
            {
                var self = (QuidPlayer)a;
                self.StopFlyingOnPath();
                self.LoopAnim("Hover", 1f, 0.5f);
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (QuidPlayer)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        FinishAnimOrTick(self);   // runaway guard (see FinishAnimOrTick)
                        return 2;
                    case 2:
                        if (self.FRand() < 0.4f) self.LoopAnim("Fly", 1f, 0.5f);
                        else if (self.FRand() < 0.8f) self.LoopAnim("Look", 1f, 0.5f);
                        else self.LoopAnim("Hover", 1f, 0.5f);
                        goto case 1;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.Hub5
{
    using HP.Game.HP1.Hub2;

    /// <summary>
    /// Hand port of Hub5.FlyingKeyReferee (work/hp1/src/Hub5/FlyingKeyReferee.uc): the flying-keys game on Lev5_FlyKeys
    /// (M4.9) — QuidditchReferee with the flying key as the snitch, a one-part intro, the key bar, win/fail cut scenes.
    /// </summary>
    public partial class FlyingKeyReferee
    {
        /// <summary>Hub5.FlyingKeyReferee.PostBeginPlay: Super; the FlyingKey is the snitch; QuidHud; start at intro part 3.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            FlyingKey key = null;
            foreach (var k in AllActors<FlyingKey>()) { key = k; break; }
            Snitch = key;
            if (Harry != null) Harry.HUDType = typeof(QuidHud);
            InitialState = "GameIntro3";
        }

        /// <summary>state Hub5.FlyingKeyReferee.GameIntro3: Super; the intro cut scene at once.</summary>
        public new partial class GameIntro3
        {
            public override void BeginState(Actor a)
            {
                base.BeginState(a);
                a.TriggerEvent("Intro", a, null);
            }
        }

        /// <summary>state Hub5.FlyingKeyReferee.GamePlay: Super; the key bar.</summary>
        public new partial class GamePlay
        {
            public override void BeginState(Actor a)
            {
                base.BeginState(a);
                (((QuidditchReferee)a).Harry?.myHUD as HPMenu.QuidHud)?.SetHoopBarType(HPMenu.BroomHud.EHoopBarType.BT_FlyingKeys);
            }
        }

        /// <summary>state Hub5.FlyingKeyReferee.GameWon: after 3 s the win cut scene (it changes the level).</summary>
        public new partial class GameWon
        {
            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Sleep(3.0f);
                        return 100;
                    case 100:
                        a.TriggerEvent("Win", a, null);
                        goto case 1;
                    case 1:
                        a.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.FlyingKeyReferee.GameLost: after 1.2 s the fail cut scene; its end restarts the game.</summary>
        public new partial class GameLost
        {
            public override void OnCutSceneEvent(HPBase.GameReferee self, Name CutSceneTag) => HPBase.GameReferee.RestartGame(self);

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Sleep(1.2f);
                        return 100;
                    case 100:
                        a.TriggerEvent("Fail", a, null);
                        goto case 1;
                    case 1:
                        a.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub5.FlyingKeyReferee.GameCatch: Super; the catch bar shows the key.</summary>
        public new partial class GameCatch
        {
            public override void BeginState(Actor a)
            {
                base.BeginState(a);
                (((QuidditchReferee)a).Harry?.myHUD as HPBase.baseHud)?.SetHUDGameType(HPBase.baseHud._HUDGameType.HUDG_FLYINGKEYS);
            }
        }
    }

    /// <summary>Hand port of Hub5.FlyingKey (work/hp1/src/Hub5/FlyingKey.uc): the winged key (a snitch).</summary>
    public partial class FlyingKey
    {
        /// <summary>Hub5.FlyingKey.PostBeginPlay: Super; loop Fly.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("Fly");
        }
    }

    /// <summary>Hand port of Hub5.AngryKey (work/hp1/src/Hub5/AngryKey.uc): a red key that hurts Harry (a bludger).</summary>
    public partial class AngryKey
    {
        /// <summary>Hub5.AngryKey.PostBeginPlay: Super; loop Fly.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("Fly");
        }
    }
}
