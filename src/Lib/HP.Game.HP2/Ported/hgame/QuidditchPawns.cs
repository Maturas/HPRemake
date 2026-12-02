using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.12 (hp2quid): the Quidditch balls and props — hgame.QuidditchPawn (path flying, pursuit, projectile and mine modes,
// speed changes, wooshes), Snitch (jerking, apparent scale, flashing halo, the alternative trail, the catch proxy, the
// position history the broom dodge aims at), Bludger (the hit), Quaffle, BroomHoop / BroomHoopTrail (the Snitch's hoop
// trail, its stages and the progress it tracks), QuidditchCrowd (cheers), DebrisGenerator / Debris. Cited per member;
// work/hp2/src/hgame/*.uc. ClientMessage/Log lines of the original are left out (no effect).

namespace HP.Game.HP2.hgame
{
    /// <summary>Spawning helpers for the HP2 script's Spawn defaults.</summary>
    internal static class QuidSpawn
    {
        /// <summary>
        /// Actor.Spawn(class, [Owner], [Tag], [Location], [Rotation]) with the owner argument omitted or None: HP2's execSpawn
        /// leaves the owner None (HP.Sim's <see cref="Actor.Spawn(Type, Actor, Name, Vector?, Rotator?)"/> helper defaults it
        /// to the spawner, as FireCrabLarge.cs notes).
        /// </summary>
        public static Actor SpawnUnowned(this Actor a, Type cls, Name tag = default, Vector? loc = null, Rotator? rot = null)
            => cls == null || a.XLevel == null ? null : a.XLevel.SpawnActor(cls, null, tag, loc ?? a.Location, rot ?? a.Rotation, a.Instigator);
    }

    /// <summary>Hand port of hgame.QuidditchPawn: a ball (or Snitch) flying its paths, pursuing a target, or launched.</summary>
    public partial class QuidditchPawn
    {
        static readonly string[] _beginLoop = { "Begin", "Loop" };
        const int Stop = StateNode.Stop;

        /// <summary>hgame.QuidditchPawn.PreBeginPlay: the first harry.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; break; }
            bCapturedByCutScene = false;
        }

        /// <summary>
        /// hgame.QuidditchPawn.PostBeginPlay: the commentator, flying physics, its trail (a trailer) and halo, the first
        /// path; hidden for fHideTime or straight onto the path.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var c in AllActors<QuidditchCommentator>()) { Commentator = c; break; }
            SetPhysics(EPhysics.PHYS_Flying);
            PathSpeed = IPSpeed;
            bProjectile = false;
            bMine = false;
            bRecycle = false;
            Emitter = null;
            Target = null;
            bGettingBackOnPath = false;
            fSpeedChangeNextTime = fSpeedChangeFirstTime;
            fSpeedChangeLastTime = fSpeedChangePeriod * (MaxSpeedChanges - 1) + fSpeedChangeFirstTime;
            fLastDistanceFromCamera = VSize(Location - LocationOf(PlayerHarry?.Cam));
            fNextTimeSafeToWoosh = Level.TimeSeconds;
            if (ParticleTrail != null)
            {
                Trail = Spawn(ParticleTrail, this, default, Location, Rotator.Zero) as Engine.ParticleFX;
                Trail?.SetPhysics(EPhysics.PHYS_Trailer);
            }
            if (HaloClass != null) Halo = Spawn(HaloClass, this, default, Location, Rotator.Zero) as HPParticle.Halo;
            CurPath = -1;
            ChooseNextPath();
            if (fHideTime > 0f)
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

        public override void Global_Destroyed()
        {
            StopFlyingOnPath();
            Trail?.Shutdown();
            Halo?.Destroy();
            base.Global_Destroyed();
        }

        /// <summary>hgame.QuidditchPawn.CutCommand: Capture stops the path flight; Release restores the path speed and
        /// switches paths.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture"))
            {
                StopFlyingOnPath();
                bCapturedByCutScene = true;
                return base.Global_CutCommand(Command, cue, bFastFlag);
            }
            if (EqI(c, "Release"))
            {
                bool bResult = base.Global_CutCommand(Command, cue, bFastFlag);
                IPSpeed = PathSpeed;
                bInterpolating_IgnoreRot = false;
                bCollideWorld = true;
                SetCollision(true, false, false);
                bCapturedByCutScene = false;
                SwitchPaths();
                return bResult;
            }
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>hgame.QuidditchPawn.Hide: hidden, sounds off, trail emission off, halo hidden.</summary>
        public virtual void Hide()
        {
            bHidden = true;
            if (!FlyingSound.IsNone) StopSound(FlyingSound, SoundSlot.Misc);
            if (!PursuitSound.IsNone) StopSound(PursuitSound, SoundSlot.Misc);
            Trail?.EnableEmission(false);
            if (Halo != null) Halo.bHidden = true;
        }

        /// <summary>hgame.QuidditchPawn.Show.</summary>
        public virtual void Show()
        {
            bHidden = false;
            if (!FlyingSound.IsNone) PlaySound(FlyingSound, SoundSlot.Misc, 1.0f, false, 10000f);
            Trail?.EnableEmission(true);
            if (Halo != null) Halo.bHidden = false;
        }

        /// <summary>hgame.QuidditchPawn.TargetCanSeeMe: a Harry target asks his camera.</summary>
        public virtual bool TargetCanSeeMe(Pawn Target)
        {
            if (Target is harry PlayerTarget) return PlayerTarget.Cam != null && PlayerTarget.Cam.CanSee(this);
            return Target != null && Target.CanSee(this);
        }

        /// <summary>hgame.QuidditchPawn.ChooseNextPath: the next named path (with bRandomizePaths 1–7 ahead, one FRand).</summary>
        public virtual void ChooseNextPath()
        {
            int BailOut, Skip;
            if (bRandomizePaths) Skip = Int(FRand() * (MaxPaths - 1) + 1);
            else Skip = 1;
            do
            {
                BailOut = MaxPaths;
                do
                {
                    CurPath++;
                    if (CurPath >= MaxPaths) CurPath = 0;
                    --BailOut;
                }
                while (!(!Path[CurPath].IsNone || BailOut <= 0));
                --Skip;
            }
            while (!(Skip <= 0 || BailOut <= 0));
        }

        /// <summary>hgame.QuidditchPawn.FindPointOnPath: the point at Position, or (PointToFind 0) the lowest one.</summary>
        public virtual Engine.InterpolationPoint FindPointOnPath(Name Path, int PointToFind = 0)
        {
            Engine.InterpolationPoint FoundIP = null;
            foreach (var IP in AllActors<Engine.InterpolationPoint>(Path))
            {
                if (IP.Position == PointToFind) { FoundIP = IP; break; }
                if (PointToFind == 0 && (FoundIP == null || IP.Position < FoundIP.Position)) FoundIP = IP;
            }
            return FoundIP;
        }

        /// <summary>hgame.QuidditchPawn.FlyOnPath: onto the start point (facing its start tangent) and an
        /// InterpolationManager toward the next one; touch-only, no world collision.</summary>
        public virtual void FlyOnPath(Name Path, int StartPoint = 0)
        {
            if (Path.IsNone) return;
            var I = FindPointOnPath(Path, StartPoint);
            if (I != null)
            {
                SetLocation(I.Location);
                SetRotation(ToRotator(I.StartControlPoint));
                SetCollision(true, false, false);
                bCollideWorld = false;
                bInterpolating = true;
                SetPhysics(EPhysics.PHYS_None);
                IM = Spawn<Engine.InterpolationManager>(this);
                IM?.Init(I.Next, 1.0f, false);
            }
        }

        /// <summary>hgame.QuidditchPawn.StopFlyingOnPath: world collision back; the manager finishes (tells this pawn).</summary>
        public virtual void StopFlyingOnPath()
        {
            bCollideWorld = true;
            if (IM != null)
            {
                var IM_ToStop = IM;
                IM = null;
                IM_ToStop.FinishedInterpolation(null);
            }
        }

        /// <summary>hgame.QuidditchPawn.ApplySpeedChange: every point of its paths, IPSpeed (when set) and the launch speed.</summary>
        public virtual void ApplySpeedChange(float fSpeedChange)
        {
            for (int iPath = 0; iPath < MaxPaths; ++iPath)
                if (!Path[iPath].IsNone)
                    foreach (var IP in AllActors<Engine.InterpolationPoint>(Path[iPath])) IP.DesiredSpeed *= fSpeedChange;
            if (IPSpeed != 0f) IPSpeed *= fSpeedChange;
            fLaunchSpeed *= fSpeedChange;
        }

        public virtual void CheckIfTimeForSpeedChange()
        {
            if (fSpeedChangeFactor != 1.0f && MaxSpeedChanges > 0 && fSpeedChangeNextTime <= fSpeedChangeLastTime && Level.TimeSeconds >= fSpeedChangeNextTime)
            {
                ApplySpeedChange(fSpeedChangeFactor);
                fSpeedChangeNextTime += fSpeedChangePeriod;
            }
        }

        /// <summary>hgame.QuidditchPawn.UpdateWoosh: a woosh when it comes within 180 of player 1's camera at speed.</summary>
        public virtual void UpdateWoosh(float DeltaTime)
        {
            float fDistanceFromCamera = VSize(Location - LocationOf(PlayerHarry?.Cam));
            if (bCanWoosh && Level.TimeSeconds > fNextTimeSafeToWoosh && fLastDistanceFromCamera >= 180f && fDistanceFromCamera < 180f && VSize(Velocity) > 75f)
            {
                var Woosh = WooshSounds[Rand(NUM_WOOSH_SOUNDS)];
                PlaySound(Woosh, SoundSlot.Interface, 0.8f, false, 500f, RandRange(0.8f, 1.2f));
                fNextTimeSafeToWoosh = Level.TimeSeconds + GetSoundDuration(Woosh);
            }
            fLastDistanceFromCamera = fDistanceFromCamera;
        }

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            CheckIfTimeForSpeedChange();
            UpdateWoosh(DeltaTime);
        }

        /// <summary>hgame.QuidditchPawn.Trigger: with bSwitchPathsOnTrigger the current path ends (Accessed None without one).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bSwitchPathsOnTrigger) IM?.FinishedInterpolation(null);
        }

        /// <summary>hgame.QuidditchPawn.FinishedInterpolation: at the end of a path (not stopped, not captured) the next path.</summary>
        public override void Global_FinishedInterpolation(Actor Other)
        {
            if (!bCollideWorld && !bCapturedByCutScene) SwitchPaths();
        }

        /// <summary>hgame.QuidditchPawn.SwitchPaths: the next path — hidden for fHideTime, via a transition path, or directly.</summary>
        public virtual void SwitchPaths()
        {
            ChooseNextPath();
            if (fHideTime > 0f)
            {
                Hide();
                SetTimer(fHideTime, false);
            }
            else if (bUseTransitionPaths) GotoState("GetBackOnPath");
            else FlyOnPath(Path[CurPath]);
        }

        /// <summary>hgame.QuidditchPawn.Timer: back from hiding onto the path.</summary>
        public override void Global_Timer()
        {
            FlyOnPath(Path[CurPath]);
            Show();
        }

        /// <summary>hgame.QuidditchPawn.SeekTarget: seek (pursuing ones get back on the path first).</summary>
        public virtual void SeekTarget(Pawn NewTarget, float fNewLaunchProximity = 0f)
        {
            Target = NewTarget;
            if (fNewLaunchProximity > 0f) fLaunchProximity = fNewLaunchProximity;
            if (IsInState("Pursue")) GotoState("GetBackOnPath");
            else if (!(IsInState("Seeking") || IsInState("GetBackOnPath"))) GotoState("Seeking");
        }

        public virtual void SetLaunchParameters(float fSpeed, float fVelocityCompensation)
        {
            fLaunchSpeed = fSpeed;
            fLaunchVelocityCompensation = fVelocityCompensation;
        }

        /// <summary>hgame.QuidditchPawn.LaunchAtTarget: a projectile at the target, leading it by part of its velocity.</summary>
        public virtual void LaunchAtTarget(Pawn NewTarget, Actor NewEmitter = null, float fLife = 0f)
        {
            var TargetingVelocity = Normal(NewTarget.Location - Location) * fLaunchSpeed;
            TargetingVelocity += NewTarget.Velocity * fLaunchVelocityCompensation;
            ConvertIntoProjectile(NewEmitter, TargetingVelocity, fLife);
            GotoState("Targeting");
        }

        public virtual void ConvertIntoProjectile(Actor NewEmitter, Vector NewVelocity, float fLife = 0f)
        {
            StopFlyingOnPath();
            SetPhysics(EPhysics.PHYS_Projectile);
            Emitter = NewEmitter;
            Velocity = NewVelocity;
            Acceleration = Vector.Zero;
            bProjectile = true;
            SetCollision(bCollideActors, false, false);
            fLifeSpanAsProjectile = fLife == 0f ? fDefaultLifeSpanAsProjectile : fLife;
        }

        /// <summary>hgame.QuidditchPawn.FinishProjectile: recycled back onto its paths, else destroyed.</summary>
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

        public override void Global_Touch(Actor Other)
        {
            if (bProjectile && Other != Emitter) FinishProjectile();
            else if (bMine && Other == Target) ExplodeMine();
        }

        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (bProjectile) FinishProjectile();
        }

        /// <summary>hgame.QuidditchPawn.TakeDamage: nothing.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        public virtual void DeployAsMine(Pawn NewTarget, Actor NewEmitter = null, float fLife = 0f)
        {
            StopFlyingOnPath();
            SetPhysics(EPhysics.PHYS_None);
            Emitter = NewEmitter;
            Target = NewTarget;
            Velocity = Vector.Zero;
            Acceleration = Vector.Zero;
            DeployedLocation = Location;
            bMine = true;
            SetCollision(bCollideActors, false, false);
            fLifeSpanAsMine = fLife == 0f ? fDefaultLifeSpanAsMine : fLife;
            GotoState("LyingInWait");
        }

        public virtual void ExplodeMine()
        {
            if (!ExplosionSound.IsNone) PlaySound(ExplosionSound, SoundSlot.Interact, 1.0f, false, 10000f);
            if (ExplosionFX != null) Spawn(ExplosionFX);
            FinishMine();
        }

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

        /// <summary>The return path of GetBackOnPath (QuidditchPawn and QuidditchPlayer): two dynamic points, from here
        /// (current speed, 1000-long tangents along the heading) to <paramref name="To"/>; an InterpolationManager onto it.</summary>
        internal static Engine.InterpolationManager StartReturnPath(Pawn self, DynamicInterpolationPoint[] ReturnPath, Engine.InterpolationPoint To, float minStartSpeed, bool blockPlayers)
        {
            if (ReturnPath[1] == null)
            {
                ReturnPath[1] = self.SpawnUnowned(typeof(DynamicInterpolationPoint)) as DynamicInterpolationPoint;
                ReturnPath[1].Tag = ReturnPath[1].ObjectName;
                ReturnPath[1].Position = 1;
                ReturnPath[1].bEndOfPath = true;
            }
            ReturnPath[1].SetLocation(To.Location);
            ReturnPath[1].SetRotation(To.Rotation);
            ReturnPath[1].DesiredSpeed = To.DesiredSpeed;
            ReturnPath[1].StartControlPoint = To.StartControlPoint;
            ReturnPath[1].EndControlPoint = To.EndControlPoint;
            if (ReturnPath[0] == null)
            {
                ReturnPath[0] = self.SpawnUnowned(typeof(DynamicInterpolationPoint), ReturnPath[1].Tag) as DynamicInterpolationPoint;
                ReturnPath[0].Position = 0;
                ReturnPath[0].bEndOfPath = false;
                ReturnPath[0].Next = ReturnPath[1];
                ReturnPath[0].Prev = ReturnPath[1];
                ReturnPath[1].Next = ReturnPath[0];
                ReturnPath[1].Prev = ReturnPath[0];
            }
            ReturnPath[0].SetLocation(self.Location);
            ReturnPath[0].SetRotation(self.Rotation);
            ReturnPath[0].DesiredSpeed = VSize(self.Velocity);
            if (ReturnPath[0].DesiredSpeed < minStartSpeed) ReturnPath[0].DesiredSpeed = minStartSpeed;
            GetAxes(self.Rotation, out var X, out _, out _);
            ReturnPath[0].StartControlPoint = X * 1000f;
            ReturnPath[0].EndControlPoint = X * -1000f;
            self.SetCollision(true, false, blockPlayers);
            self.bCollideWorld = false;
            self.bInterpolating = true;
            self.SetPhysics(EPhysics.PHYS_None);
            var IM = self.Spawn<Engine.InterpolationManager>(self);
            IM?.Init(ReturnPath[1], 1.0f, false);
            return IM;
        }

        /// <summary>The closest and second-closest points of a path (GetBackOnPath, GetOnPath): the second is the one
        /// returned to (or the closest when the path has one point).</summary>
        internal static Engine.InterpolationPoint SecondClosestPoint(Actor self, Name PathName, out int iSecond)
        {
            Engine.InterpolationPoint Closest = null, Second = null;
            float fClosest = 999999.0f, fSecond = 999999.0f;
            int iClosest = 0;
            iSecond = 0;
            foreach (var I in self.AllActors<Engine.InterpolationPoint>(PathName))
            {
                float fDistance = VSize(self.Location - I.Location);
                if (fDistance < fClosest)
                {
                    fSecond = fClosest;
                    Second = Closest;
                    iSecond = iClosest;
                    Closest = I;
                    fClosest = fDistance;
                    iClosest = I.Position;
                }
                else if (fDistance < fSecond)
                {
                    Second = I;
                    fSecond = fDistance;
                    iSecond = I.Position;
                }
            }
            if (Second == null)
            {
                Second = Closest;
                iSecond = iClosest;
            }
            return Second;
        }

        /// <summary>state Cruising (code: idle loop).</summary>
        public partial class Cruising
        {
            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc) { a.Sleep(0.1f); return 1; }
        }

        /// <summary>state Seeking: every 0.1 s, within fLaunchProximity of a target that can see it, pursue.</summary>
        public partial class Seeking
        {
            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchPawn)a;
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
        }

        /// <summary>state Targeting: a projectile with a life span.</summary>
        public partial class Targeting
        {
            public override string[] Labels => _beginLoop;
            public override void EndState(Actor a)
            {
                if (((QuidditchPawn)a).fLifeSpanAsProjectile != 0f) a.SetTimer(0f, false);
            }
            public override void Timer(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.bProjectile) self.FinishProjectile();
            }
            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchPawn)a;
                if (pc == 0 && self.fLifeSpanAsProjectile != 0f) self.SetTimer(self.fLifeSpanAsProjectile, false);
                self.Sleep(0.1f);
                return 1;
            }
        }

        /// <summary>state LyingInWait: a mine bobbing at its spot until the target touches it or its life ends.</summary>
        public partial class LyingInWait
        {
            public override string[] Labels => _beginLoop;
            public override void EndState(Actor a)
            {
                if (((QuidditchPawn)a).fLifeSpanAsMine != 0f) a.SetTimer(0f, false);
            }
            public override void Timer(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.bMine) self.FinishMine();
            }
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidditchPawn)a;
                self.HPawnTick(DeltaTime);   // Super.Tick: HPawn's
                float t = self.Level.TimeSeconds;
                var BobOffset = new Vector(2.5f * (float)Math.Sin(4.5f * t), 2.5f * (float)Math.Sin(3.5f * t), 11.0f * (float)Math.Sin(8.0f * t));
                self.SetLocation(self.DeployedLocation + BobOffset);
            }
            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchPawn)a;
                if (pc == 0 && self.fLifeSpanAsMine != 0f) self.SetTimer(self.fLifeSpanAsMine, false);
                self.Sleep(0.1f);
                return 1;
            }
        }

        /// <summary>HPawn.Tick (QuidditchPawn's Super.Tick).</summary>
        internal void HPawnTick(float DeltaTime) => base.Global_Tick(DeltaTime);

        /// <summary>
        /// state Pursue: straight at the target at the launch speed (its pursuit sound, the commentator's "bludger pursuit"
        /// line); back onto the path when it gets too far, touches anything, or the time limit runs out.
        /// </summary>
        public partial class Pursue
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchPawn)a;
                self.SetPhysics(EPhysics.PHYS_Flying);
                if (self.PursuitSound.IsNone || self.PursuitSound == self.FlyingSound)
                {
                    if (!self.FlyingSound.IsNone) self.PlaySound(self.FlyingSound, SoundSlot.Misc, 2.0f, false, 10000f, 1.5f);
                }
                else self.PlaySound(self.PursuitSound, SoundSlot.Misc, 1.0f, false, 10000f);
                self.Commentator?.SayComment(QuidditchCommentator.QuidComment.QC_BludgerPursuit, default, true);
                if (self.fPursuitTimeLimit != 0f) self.SetTimer(self.fPursuitTimeLimit, false);
            }

            public override void EndState(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.fPursuitTimeLimit != 0f) self.SetTimer(0f, false);
                if (!self.FlyingSound.IsNone) self.PlaySound(self.FlyingSound, SoundSlot.Misc, 1.0f, false, 10000f);
                else if (!self.PursuitSound.IsNone) self.StopSound(self.PursuitSound, SoundSlot.Misc);
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidditchPawn)a;
                self.Global_Tick(DeltaTime);
                if (self.Target == null || self.Target.bHidden) self.GotoState("GetBackOnPath");
                self.Dist = VSize(self.Location - LocationOf(self.Target));
                if (self.Dist > self.fPursuitAbortDistance)
                {
                    self.Commentator?.SayComment(QuidditchCommentator.QuidComment.QC_BludgerMiss, default, true);
                    self.GotoState("GetBackOnPath");
                }
                var TargetDir = LocationOf(self.Target) - self.Location;
                self.DesiredRotation = ToRotator(TargetDir);
                GetAxes(self.Rotation, out var X, out _, out _);
                self.AccelRate = 5000.0f;
                self.Acceleration = X * self.AccelRate;
                self.Velocity = X * self.fLaunchSpeed;
                self.AirSpeed = self.fLaunchSpeed;
                self.DesiredSpeed = self.AirSpeed;
            }

            public override void Touch(Actor a, Actor Other)
            {
                var self = (QuidditchPawn)a;
                if (Other == self.Target) self.Commentator?.SayComment(QuidditchCommentator.QuidComment.QC_BludgerHit, default, true);
                else self.Commentator?.SayComment(QuidditchCommentator.QuidComment.QC_BludgerMiss, default, true);
                self.GotoState("GetBackOnPath");
            }

            public override void Timer(Actor a)
            {
                var self = (QuidditchPawn)a;
                self.Commentator?.SayComment(QuidditchCommentator.QuidComment.QC_BludgerMiss, default, true);
                self.GotoState("GetBackOnPath");
            }
        }

        /// <summary>state GetBackOnPath: a two-point return path to the second-closest point of the current path, then
        /// that path from there (seeking again when it has a target).</summary>
        public partial class GetBackOnPath
        {
            public override void BeginState(Actor a)
            {
                var self = (QuidditchPawn)a;
                if (self.Path[self.CurPath].IsNone)
                {
                    self.GotoState(self.Target != null ? "Seeking" : "Cruising");
                    return;
                }
                var Second = SecondClosestPoint(self, self.Path[self.CurPath], out int iSecond);
                self.iReturnPoint = iSecond;
                if (Second == null)
                {
                    self.FlyOnPath(self.Path[self.CurPath]);
                    self.GotoState(self.Target != null ? "Seeking" : "Cruising");
                    return;
                }
                self.bGettingBackOnPath = true;
                self.IM = StartReturnPath(self, self.ReturnPath, Second, float.MinValue, false);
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

            public override void Tick(Actor a, float DeltaTime) => a.Global_Tick(DeltaTime);

            public override void FinishedInterpolation(Actor a, Actor Other)
            {
                var self = (QuidditchPawn)a;
                if (self.IM == null) return;
                self.IM = null;
                self.bGettingBackOnPath = false;
                self.FlyOnPath(self.Path[self.CurPath], self.iReturnPoint);
                self.GotoState(self.Target != null ? "Seeking" : "Cruising");
            }
        }
    }

    /// <summary>Hand port of hgame.Snitch.</summary>
    public partial class Snitch
    {
        /// <summary>hgame.Snitch.PostBeginPlay: defaults, QuidditchPawn's, its hoop trail (TrailOn), the flap loop, the
        /// halo/trail pivots and colours, the scales.</summary>
        public override void Global_PostBeginPlay()
        {
            if (Mesh.IsNone) Mesh = "HPModels.skSnitchMesh";
            if (ParticleTrail == null) ParticleTrail = typeof(HPParticle.Snitch_FX);
            bHasHoopTrail = true;
            fHoopSpacing = 1.5f;
            HoopTrailLen = 2;
            InitialHoopTrailEnd = 0;
            bHoopsVisible = true;
            bJerking = false;
            DestJerkOffset = PrePivot;
            JerkOffset = PrePivot;
            bFlashing = false;
            bAltTrailScheme = false;
            base.Global_PostBeginPlay();
            if (bHasHoopTrail)
            {
                HoopTrail = this.SpawnUnowned(typeof(BroomHoopTrail), new Name("HoopTrail")) as BroomHoopTrail;
                HoopTrail.Emitter = this;
                HoopTrail.SetTrailProperties(fHoopSpacing, HoopTrailLen, InitialHoopTrailEnd, bHoopsVisible, bTrackProgress);
                HoopTrail.GotoState("TrailOn");
            }
            else HoopTrail = null;
            LoopAnim("flap");
            if (Halo != null)
            {
                NormalHaloPrePivot = Halo.PrePivot;
                Halo.bTrailerPrePivot = true;
            }
            if (Trail != null)
            {
                TrailOrgColorStartBase = Trail.ColorStart.Base;
                TrailOrgColorEndBase = Trail.ColorEnd.Base;
                NormalTrailPrePivot = Trail.PrePivot;
                Trail.bTrailerPrePivot = true;
            }
            fApparentScale = 1.0f;
            fNormalScale = DrawScale;
            fNormalHaloScale = Halo != null ? Halo.DrawScale : 1.0f;
            CatchProxy = null;
        }

        public override void Hide()
        {
            base.Hide();
            HoopTrail?.GotoState("TrailOff");
        }

        public override void Show()
        {
            base.Show();
            HoopTrail?.GotoState("TrailOn");
        }

        public virtual void SetApparentScale(float fNewScale)
        {
            fApparentScale = fNewScale;
            DrawScale = fNormalScale * fApparentScale;
            if (Halo != null) Halo.DrawScale = fNormalHaloScale * fApparentScale;
        }

        public virtual void SetJerking(bool bOn)
        {
            if (bJerking == bOn) return;
            if (bOn) fTimeForNextJerk = Level.TimeSeconds;
            else
            {
                DestJerkOffset = Vector.Zero;
                JerkOffset = Vector.Zero;
                PrePivot = Vector.Zero;
                if (Halo != null) Halo.PrePivot = NormalHaloPrePivot;
                if (Trail != null) Trail.PrePivot = NormalTrailPrePivot;
            }
            bJerking = bOn;
        }

        public virtual void SetFlashing(bool bOn)
        {
            if (bFlashing == bOn) return;
            if (bOn) fTimeForNextFlash = Level.TimeSeconds;
            else if (Halo != null) Halo.bHidden = false;
            bFlashing = bOn;
        }

        /// <summary>hgame.Snitch.SetAltTrail: the trail's colours switch to the red catchable scheme and back.</summary>
        public virtual void SetAltTrail(bool bOn)
        {
            if (Trail == null || bAltTrailScheme == bOn) return;
            if (bOn)
            {
                Trail.ColorStart.Base = TrailAltColorStartBase;
                Trail.ColorEnd.Base = TrailAltColorEndBase;
            }
            else
            {
                Trail.ColorStart.Base = TrailOrgColorStartBase;
                Trail.ColorEnd.Base = TrailOrgColorEndBase;
            }
            bAltTrailScheme = bOn;
        }

        public virtual void ClearAllEffects()
        {
            SetJerking(false);
            SetApparentScale(1.0f);
            SetFlashing(false);
            SetAltTrail(false);
            if (Halo != null) Halo.bHidden = true;
            HoopTrail?.GotoState("TrailOff");
        }

        public virtual void ResetAllEffects()
        {
            if (Halo != null) Halo.bHidden = false;
            HoopTrail?.GotoState("TrailOn");
        }

        /// <summary>
        /// hgame.Snitch.CreateCatchProxy: a visible HPawn with the Snitch mesh (flapping, no collision) held in the
        /// catcher's hand while the real Snitch hides; the trail follows the proxy.
        /// </summary>
        public virtual HPawn CreateCatchProxy()
        {
            if (CatchProxy == null)
            {
                CatchProxy = XLevel.SpawnActor(typeof(HPawn), null, default, new Vector(5744.0f, 8224.0f, 4832.0f), Rotator.Zero, Instigator) as HPawn;
                if (CatchProxy != null)
                {
                    CatchProxy.DrawType = EDrawType.DT_Mesh;
                    CatchProxy.Mesh = "HPModels.skSnitchMesh";
                    CatchProxy.DrawScale = 1.0f;
                    CatchProxy.bAlignBottom = false;
                    CatchProxy.bHidden = false;
                    CatchProxy.bCollideWorld = false;
                    CatchProxy.SetCollision(false, false, false);
                    CatchProxy.LoopAnim("flap");
                }
            }
            Trail?.SetOwner(CatchProxy);
            ClearAllEffects();
            bHidden = true;
            return CatchProxy;
        }

        public virtual void DisposeCatchProxy()
        {
            Trail?.SetOwner(this);
            ResetAllEffects();
            bHidden = false;
            if (CatchProxy != null)
            {
                CatchProxy.Destroy();
                CatchProxy = null;
            }
        }

        public override void FlyOnPath(Name Path, int StartPoint = 0)
        {
            SetJerking(true);
            base.FlyOnPath(Path, StartPoint);
        }

        public override void StopFlyingOnPath()
        {
            SetJerking(false);
            base.StopFlyingOnPath();
        }

        /// <summary>
        /// hgame.Snitch.Tick (not QuidditchPawn's): the jerk offset moves toward a random target (new one every 0.4–1.2 s,
        /// three RandRange draws) at 400/s and pivots the mesh, halo and trail; the halo flashes every 0.05 s; every
        /// 0.15 s a position into the history.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bJerking && Level.TimeSeconds > fTimeForNextJerk)
            {
                DestJerkOffset.X = RandRange(-40.0f, 40.0f);
                DestJerkOffset.Y = RandRange(-40.0f, 40.0f);
                DestJerkOffset.Z = RandRange(-40.0f, 40.0f);
                fTimeForNextJerk = Level.TimeSeconds + RandRange(0.4f, 1.2f);
            }
            if (bJerking)
            {
                var Dir = DestJerkOffset - JerkOffset;
                float Dist = VSize(Dir);
                if (Dist > 0f)
                {
                    if (Dist > 0.01f) JerkOffset += Normal(Dir) * Math.Min(Dist, JerkSpeed * DeltaTime);
                    else JerkOffset = DestJerkOffset;
                    if (Halo != null) Halo.PrePivot = NormalHaloPrePivot + JerkOffset;
                }
                var RelJerkOffset = Unrot(JerkOffset, Rotation);
                PrePivot = RelJerkOffset;
                if (Trail != null) Trail.PrePivot = RelJerkOffset;
            }
            if (bFlashing && Level.TimeSeconds > fTimeForNextFlash)
            {
                if (Halo != null) Halo.bHidden = !Halo.bHidden;
                fTimeForNextFlash += FlashPeriod;
                if (fTimeForNextFlash < Level.TimeSeconds) fTimeForNextFlash = Level.TimeSeconds;
            }
            HistoryTimer += DeltaTime;
            if (HistoryTimer > 0.15f)
            {
                HistoryTimer = 0f;
                vPositionHistory[iNextHistorySlot] = Location;
                iNextHistorySlot++;
                if (iNextHistorySlot >= NUM_POSITION_HISTORY) iNextHistorySlot = 0;
            }
        }

        /// <summary>hgame.Snitch.GetTargetVector: the remembered position whose distance from vActor is nearest BestDistance.</summary>
        public virtual Vector GetTargetVector(Vector vActor, float BestDistance)
        {
            var V = Vector.Zero;
            float cd = 999999.0f;
            for (int I = 0; I < NUM_POSITION_HISTORY; I++)
            {
                float D = Abs(VSize(vPositionHistory[I] - vActor) - BestDistance);
                if (D < cd)
                {
                    cd = D;
                    V = vPositionHistory[I];
                }
            }
            return V;
        }
    }

    /// <summary>Hand port of hgame.Bludger: recycled; a touch hurts a pawn (not more than once a second).</summary>
    public partial class Bludger
    {
        public override void Global_PostBeginPlay()
        {
            if (Mesh.IsNone) Mesh = "HProps.skQuidditchBludgerMesh";
            if (ParticleTrail == null) ParticleTrail = typeof(HPParticle.Bludger_FX);
            base.Global_PostBeginPlay();
            bRecycle = true;
            fTimeOfLastDamage = 0f;
        }

        /// <summary>hgame.Bludger.Touch: a mine explodes on its target (Bludgered damage); otherwise a hit sound and
        /// Bludgered damage, then QuidditchPawn's touch.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (!(Other is Pawn Subject) || Subject == Emitter) return;
            if (Level.TimeSeconds - fTimeOfLastDamage < fMinTimeBetweenDamages) return;
            if (bMine)
            {
                if (Other == Target)
                {
                    ExplodeMine();
                    Subject.TakeDamage(Damage, this, Location, Normal(Velocity) * 100f, "Bludgered");
                    fTimeOfLastDamage = Level.TimeSeconds;
                    FinishMine();
                }
            }
            else
            {
                PlaySound(HitSounds[Rand(NUM_HIT_SOUNDS)], SoundSlot.Interact, null, false, 2000f);
                Subject.TakeDamage(Damage, this, Location, Normal(Velocity) * 100f, "Bludgered");
                fTimeOfLastDamage = Level.TimeSeconds;
                base.Global_Touch(Other);
            }
        }
    }

    /// <summary>Hand port of hgame.Quaffle.</summary>
    public partial class Quaffle
    {
        public override void Global_PostBeginPlay()
        {
            if (Mesh.IsNone) Mesh = "HProps.skQuidditchQuaffleMesh";
            if (ParticleTrail == null) ParticleTrail = typeof(HPParticle.Quaffle_FX);
            base.Global_PostBeginPlay();
        }
    }

    /// <summary>Hand port of hgame.BroomHoop: one hoop of the Snitch's trail (its particle ring and glow).</summary>
    public partial class BroomHoop
    {
        /// <summary>hgame.BroomHoop.PostBeginPlay: drawn as its particle ring only; starts invisible.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            DrawType = EDrawType.DT_None;
            InitialState = "HoopInvisible";
            if (attachedParticleFX[0] != null) fOriginalParticlesPerSec = attachedParticleFX[0].ParticlesPerSec.Base;
        }

        /// <summary>hgame.BroomHoop.changeAttachedParticleFX: a new ring (a trailer; small while visible/appearing).</summary>
        public virtual void changeAttachedParticleFX(Type newFX)
        {
            attachedParticleFX[0]?.Destroy();
            attachedParticleFX[0] = Spawn(newFX, this, default, Location + attachedParticleOffset[0]) as Engine.ParticleFX;
            var fx = attachedParticleFX[0];
            if (fx == null) return;
            fx.SetRotation(((Actor)Activator.CreateInstance(newFX)).Rotation);   // newFX.default.Rotation
            fx.SetPhysics(EPhysics.PHYS_Trailer);
            fOriginalParticlesPerSec = fx.ParticlesPerSec.Base;
            if (IsInState("HoopVisible") || IsInState("HoopAppearing")) fx.ParticlesPerSec.Base = fSmallParticlesPerSec;
        }

        static void Emission(BroomHoop h, bool on, float? perSec)
        {
            var fx = h.attachedParticleFX[0];
            if (fx == null) return;
            fx.EnableEmission(on);
            if (perSec.HasValue) fx.ParticlesPerSec.Base = perSec.Value;
        }

        public partial class HoopInvisible
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                Emission(self, false, null);
                self.PlayAnim("hold1", 1f, 0.0f);
            }
        }

        public partial class HoopAppearing
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = false;
                Emission(self, true, fSmallParticlesPerSec);
                self.DrawScale = self.PlayScale;
                self.ScaleGlow = 1.0f;
                self.PlayAnim("hold1", 1f, 0.0f);
            }
            public override void AnimEnd(Actor a)
            {
                a.GotoState("HoopVisible");
                a.LoopAnim("hold1");
            }
        }

        public partial class HoopVisible
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = false;
                Emission(self, true, fSmallParticlesPerSec);
                self.DrawScale = self.PlayScale;
                self.ScaleGlow = 1.0f;
            }
        }

        /// <summary>state HoopNextToHit: full ring, grows, then pulses its glow.</summary>
        public partial class HoopNextToHit
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = false;
                Emission(self, true, self.fOriginalParticlesPerSec);
                self.DrawScale = self.PlayScale;
                self.ScaleGlow = 1.0f;
                self.PlayAnim("grow2", 1f, 0.0f);
                self.bPulseUp = true;
            }
            public override void AnimEnd(Actor a) => a.LoopAnim("hold3");
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BroomHoop)a;
                self.Global_Tick(DeltaTime);
                if (self.bPulseUp)
                {
                    self.ScaleGlow += 20.0f * DeltaTime;
                    if (self.ScaleGlow >= 3.0f)
                    {
                        self.ScaleGlow = 5.2f;
                        self.bPulseUp = false;
                    }
                }
                else
                {
                    self.ScaleGlow -= 20.0f * DeltaTime;
                    if (self.ScaleGlow < 0.2f)
                    {
                        self.ScaleGlow = 0.2f;
                        self.bPulseUp = true;
                    }
                }
            }
        }

        /// <summary>state HoopDisappearing: the die animation, the glow fades out in 0.7 s, then invisible.</summary>
        public partial class HoopDisappearing
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoop)a;
                self.bHidden = false;
                Emission(self, true, self.fOriginalParticlesPerSec);
                self.PlayAnim("Die");
                self.fGlowOutRate = self.ScaleGlow / 0.7f;
            }
            public override void AnimEnd(Actor a) { }
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BroomHoop)a;
                self.Global_Tick(DeltaTime);
                self.ScaleGlow -= self.fGlowOutRate * DeltaTime;
                if (self.ScaleGlow <= 0f)
                {
                    self.ScaleGlow = 0f;
                    self.GotoState("HoopInvisible");
                }
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.BroomHoopTrail: five hoops recycled behind the emitter (the Snitch) every fHoopSpacing seconds;
    /// TrailLen of them shown "next to hit"; with bTrackProgress the hoops still to fly through (HoopsToGo) and the stage
    /// (ring colour 1–5) are kept and the Director told when they change.
    /// </summary>
    public partial class BroomHoopTrail
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; break; }
            foreach (var d in AllActors<Director>()) { Director = d; break; }
            CurrentStage = 1;
            for (int I = 0; I < MaxHoops; ++I)
            {
                var Position = new Vector((I + 1) * 20, 0f, -100.0f);
                Hoops[I] = this.SpawnUnowned(typeof(BroomHoop), new Name("Hoop"), Position, Rotator.Zero) as BroomHoop;
                Hoops[I].HoopNumber = I;
                Hoops[I].Stage = 0;
            }
            InitialState = "TrailOff";
        }

        public virtual void SetTrailProperties(float fNewHoopSpacing, int NewTrailLen, int NewInitialTrailEnd, bool bNewHoopsVisible, bool bNewTrackProgress)
        {
            fHoopSpacing = fNewHoopSpacing;
            TrailLen = NewTrailLen;
            InitialTrailEnd = NewInitialTrailEnd;
            bHoopsVisible = bNewHoopsVisible;
            bTrackProgress = bNewTrackProgress;
        }

        public virtual void SetHoopsToHit(int NewHoopsToHit) => HoopsToHit = NewHoopsToHit;

        /// <summary>hgame.BroomHoopTrail.ChangeHoopAppearance: the stage's ring (Ring1–Ring5).</summary>
        public virtual void ChangeHoopAppearance(BroomHoop Hoop, int ParticleStage)
        {
            switch (ParticleStage)
            {
                case 1: Hoop.attachedParticleClass[0] = typeof(HPParticle.Ring1); break;
                case 2: Hoop.attachedParticleClass[0] = typeof(HPParticle.Ring2); break;
                case 3: Hoop.attachedParticleClass[0] = typeof(HPParticle.Ring3); break;
                case 4: Hoop.attachedParticleClass[0] = typeof(HPParticle.Ring4); break;
                case 5: Hoop.attachedParticleClass[0] = typeof(HPParticle.Ring5); break;
            }
            if (bHoopsVisible) Hoop.changeAttachedParticleFX(Hoop.attachedParticleClass[0]);
        }

        /// <summary>hgame.BroomHoopTrail.SetTrailEnd: the hoops before the end disappear; up to TrailLen valid hoops from
        /// it (not past the next one to use) become "next to hit", in the current stage's ring.</summary>
        public virtual void SetTrailEnd(int NewTrailEnd)
        {
            int I = NewTrailEnd;
            for (int HoopsToDo = MaxHoops - TrailLen; HoopsToDo > 0; --HoopsToDo)
            {
                --I;
                if (I < 0) I += MaxHoops;
                var Hoop = Hoops[I];
                if (!(Hoop.IsInState("HoopInvisible") || Hoop.IsInState("HoopDisappearing"))) Hoop.GotoState("HoopDisappearing");
            }
            I = NewTrailEnd;
            for (int HoopsToDo = TrailLen; HoopsToDo > 0 && I != NextHoopToUse; --HoopsToDo)
            {
                var Hoop = Hoops[I];
                if (I < ValidHoops && (Hoop.IsInState("HoopInvisible") || Hoop.IsInState("HoopDisappearing")))
                {
                    if (Hoop.Stage != CurrentStage)
                    {
                        Hoop.Stage = CurrentStage;
                        ChangeHoopAppearance(Hoop, CurrentStage);
                    }
                    Hoop.GotoState("HoopNextToHit");
                }
                ++I;
                if (I >= MaxHoops) I = 0;
            }
        }

        /// <summary>hgame.BroomHoopTrail.UpdateStage: 5 − 4·HoopsToGo/HoopsToHit (integer).</summary>
        public virtual void UpdateStage()
        {
            int NewStage = 5 - 4 * HoopsToGo / HoopsToHit;
            if (CurrentStage != NewStage) CurrentStage = NewStage;
        }

        public virtual void Global_OnHoopTouch(BroomHoop Hoop) { }

        public partial class TrailOff
        {
            public override void BeginState(Actor a)
            {
                var self = (BroomHoopTrail)a;
                for (int I = 0; I < MaxHoops; ++I) self.Hoops[I]?.GotoState("HoopInvisible");
            }
        }

        public partial class TrailOn
        {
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

            /// <summary>Every fHoopSpacing: the next hoop jumps to the emitter; the trail end advances when the hoops left
            /// behind exceed InitialTrailEnd (missed hoops count again).</summary>
            public override void Timer(Actor a)
            {
                var self = (BroomHoopTrail)a;
                var Hoop = self.Hoops[self.NextHoopToUse];
                Hoop.GotoState("HoopInvisible");
                if (self.Emitter != null)
                {
                    Hoop.SetLocation(self.Emitter.Location);
                    Hoop.SetRotation(self.Emitter.Rotation);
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
                if (self.bTrackProgress && self.HoopsToGo != OldHoopsToGo) self.Director?.Trigger(self, null);
            }

            /// <summary>A visible hoop flown through: one less to go (skipped ones count again), its rising tone, the
            /// stage, the trail end after it; the Director told of a change.</summary>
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
                    int HoopsSkipped = Hoop.HoopNumber - self.NextHoopToHit;
                    if (HoopsSkipped < 0) HoopsSkipped += MaxHoops;
                    self.HoopsToGo += HoopsSkipped;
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
                Hoop.PlaySound(self.HoopSounds[HoopSound]);
                self.UpdateStage();
                self.SetTrailEnd(self.TrailEnd);
                if (self.HoopsToGo != OldHoopsToGo) self.Director?.Trigger(self, null);
            }

            public override void EndState(Actor a)
            {
                var self = (BroomHoopTrail)a;
                self.SetTimer(0f, false);
                self.bSpeedBoostSuggested = false;
                if (self.bTrackProgress && self.HoopsToGo != 0 && self.HoopsToGo != self.HoopsToHit)
                {
                    self.HoopsToGo = self.HoopsToHit;
                    self.Director?.Trigger(self, null);
                }
            }
        }
    }

    /// <summary>Hand port of hgame.QuidditchCrowd: an ambient crowd that cheers, boos, coaxes; the cheer passes down
    /// the chain of crowds of the same team (NextCrowd).</summary>
    public partial class QuidditchCrowd
    {
        public override void Global_PreBeginPlay() => base.Global_PreBeginPlay();

        /// <summary>hgame.QuidditchCrowd.Cheer: a random sound of the kind (one Rand; the arrays' unset entries are None),
        /// its radius by kind, the crowd's volume and pitch; then the next crowd.</summary>
        public virtual void Cheer(CheerType eCheerType)
        {
            ObjRef CheerSound = default;
            switch (eCheerType)
            {
                case CheerType.CT_Cheer: CheerSound = CheerSounds[Rand(4)]; break;
                case CheerType.CT_CheerLong: CheerSound = CheerLongSounds[Rand(2)]; break;
                case CheerType.CT_Boo: CheerSound = BooSounds[Rand(5)]; break;
                case CheerType.CT_BooLong: CheerSound = BooLongSounds[Rand(1)]; break;
                case CheerType.CT_Coax: CheerSound = CoaxSounds[Rand(1)]; break;
                case CheerType.CT_Aw: CheerSound = AwSounds[Rand(1)]; break;
            }
            float fPitch = CheerPitch == 64 ? SoundPitch / 64.0f : CheerPitch / 64.0f;
            float fRadius = 0f;
            switch (eCheerType)
            {
                case CheerType.CT_Cheer: case CheerType.CT_Boo: case CheerType.CT_Coax: fRadius = CheerRadius * 3.0f; break;
                case CheerType.CT_CheerLong: case CheerType.CT_BooLong: fRadius = CheerRadius * 10.0f; break;
                case CheerType.CT_Aw: fRadius = CheerRadius * 7.0f; break;
            }
            PlaySound(CheerSound, SoundSlot.Misc, CheerVolume / 255.0f, false, fRadius, fPitch);
            NextCrowd?.Cheer(eCheerType);
        }
    }

    /// <summary>Hand port of hgame.DebrisGenerator: on trigger (then 5 s off) a burst of debris pieces up its height.</summary>
    public partial class DebrisGenerator
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            ScaleDown = 1.0f;
            NumMeshs = 0;
            for (int I = 0; I < NUM_ENTRIES; I++)
                if (BaseDebris[I].aMesh.IsNone) { NumMeshs = I; break; }
            for (int I = 0; I < NUM_ENTRIES; I++)
                if (BaseDebris[I].Velocity == 0) BaseDebris[I].Velocity = DEFAULT_VELOCITY;
            for (int I = 0; I < NUM_ENTRIES; I++)
                if (BaseDebris[I].DrawScale == 0f) BaseDebris[I].DrawScale = 1.0f;
        }

        public virtual ObjRef GetRandomMesh(int Index) => BaseDebris[Index].aMesh;

        public virtual void GenerateDebris()
        {
            var V = Location;
            V.Z += -CollisionHeight + CollisionRadius;
            Disintegrate(V, ToRotator(new Vector(0f, 0f, 1f)));
        }

        static void Tune(Engine.ParticleFX p, float drawScale, float lifeBase, float lifeRand, int maxParticles, float scaleDown)
        {
            p.DrawScale *= drawScale;
            if (lifeBase > 0f) { p.Lifetime.Base = lifeBase; p.Lifetime.Base *= scaleDown; }
            if (lifeRand > 0f) { p.Lifetime.Rand = lifeRand; p.Lifetime.Rand *= scaleDown; }
            if (maxParticles > 0) { p.ParticlesMax = maxParticles; p.ParticlesMax = Int(p.ParticlesMax * scaleDown); }
        }

        /// <summary>hgame.DebrisGenerator.Disintegrate: the hit particles (and sound), then NumDebris pieces spaced up the
        /// collision height, each a random mesh of the table; JustOnce destroys the generator.</summary>
        public virtual void Disintegrate(Vector start_locn, Rotator dirn)
        {
            int nums = Int(NumDebris * ScaleDown);
            var vectGap = new Vector(0f, 0f, nums != 0 ? CollisionHeight * 2 / nums : 0f);
            vectGap = Rot(vectGap, dirn);
            start_locn += vectGap / 2;
            if (HitDebris.bParticles != null)
            {
                var p = this.SpawnUnowned(HitDebris.bParticles, default, start_locn, Rotator.Zero) as Engine.ParticleFX;
                if (p != null)
                {
                    Tune(p, HitDebris.DrawScale, HitDebris.LifeBase, HitDebris.LifeRand, HitDebris.MaxParticles, ScaleDown);
                    if (!HitDebris.cSound.IsNone) PlaySound(HitDebris.cSound, SoundSlot.Misc, null, false, 100000.0f, RandRange(0.9f, 1.1f));
                }
            }
            if (NumMeshs == 0) return;
            for (int I = 0; I < nums; ++I)
            {
                int Index = Rand(NumMeshs);
                var A = this.SpawnUnowned(typeof(Debris), default, start_locn, RotRand()) as Debris;
                if (A != null)
                {
                    A.Mesh = GetRandomMesh(Index);
                    A.DrawScale *= BaseDebris[Index].DrawScale;
                    A.Particles = BaseDebris[Index].bParticles;
                    A.MySound = BaseDebris[Index].cSound;
                    A.newDrawScale = BaseDebris[Index].DrawScale;
                    A.hasParticles = BaseDebris[Index].hasParticles;
                    A.LifeBase = BaseDebris[Index].LifeBase;
                    A.LifeRand = BaseDebris[Index].LifeRand;
                    A.MaxParticles = BaseDebris[Index].MaxParticles;
                    A.VelocityMultiplier = BaseDebris[Index].Velocity;
                    A.ScaleDown = ScaleDown;
                    A.InitializeDebris();
                }
                start_locn += vectGap;
            }
            if (JustOnce) Destroy();
        }

        /// <summary>state TriggerOpenTimed: a trigger jumps to Start (debris, then triggers ignored for WaitingTime).</summary>
        public partial class TriggerOpenTimed
        {
            static readonly string[] _labels = { "Start" };
            public override string[] Labels => _labels;
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState("TriggerOpenTimed", "Start");
            public override int Code(Actor a, int pc)
            {
                var self = (DebrisGenerator)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Trigger");
                        self.GenerateDebris();
                        if (self.bDeleteMe) return Stop;
                        self.Sleep(self.WaitingTime);
                        return 1;
                    case 1:
                        self.Enable("Trigger");
                        return Stop;
                }
                return Stop;
            }
        }

        internal static void TuneParticles(Engine.ParticleFX p, float drawScale, float lifeBase, float lifeRand, int maxParticles, float scaleDown)
            => Tune(p, drawScale, lifeBase, lifeRand, maxParticles, scaleDown);
    }

    /// <summary>Hand port of hgame.Debris: a falling, bouncing piece (1–2 bounces) that lives a second.</summary>
    public partial class Debris
    {
        /// <summary>hgame.Debris.InitializeDebris: a random size (×0.5–3), spin and launch direction, upward boost.</summary>
        public virtual void InitializeDebris()
        {
            DrawScale *= 0.5f + (3.0f - 0.5f) * FRand();
            var r = RotRand();
            RandSpin = new Rotator(r.Pitch / 4, r.Yaw / 4, r.Roll / 4);
            var randRotVelocity = RotRand();
            int velocityMult = VelocityMultiplier;
            Velocity = ToVector(randRotVelocity) * velocityMult;
            Velocity.Z += 2.0f * velocityMult;
            NumBounces = 1 + Rand(2);
        }

        void SpawnParticles()
        {
            if (!hasParticles) return;
            var p = this.SpawnUnowned(Particles, default, Location, Rotator.Zero) as Engine.ParticleFX;
            if (p != null) DebrisGenerator.TuneParticles(p, newDrawScale, LifeBase, LifeRand, MaxParticles, ScaleDown);
        }

        public partial class isFalling
        {
            public override void BeginState(Actor a) => ((Debris)a).MaxLiveTime = 1.0f;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Debris)a;
                var s = self.RandSpin;
                float k = DeltaTime * 3;
                self.SetRotation(self.Rotation + new Rotator(Int(s.Pitch * k), Int(s.Yaw * k), Int(s.Roll * k)));
                self.Velocity.Z -= DeltaTime * 1000f;
                self.MaxLiveTime -= DeltaTime;
                if (self.MaxLiveTime < 0f)
                {
                    self.SpawnParticles();
                    self.Destroy();
                }
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (Debris)a;
                self.Velocity.Z *= 0.2f + self.FRand() * 0.3f;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                self.PlaySound(self.MySound, SoundSlot.None, 0.75f, false, 100000.0f, self.RandRange(0.9f, 1.1f));
                self.SpawnParticles();
                if (self.NumBounces == 0) self.Destroy();
                self.NumBounces--;
            }

            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (Debris)a;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
            }
        }
    }
}

namespace HP.Game.HP2.HPParticle
{
    /// <summary>Hand port of HPParticle.Halo (the Snitch's and Bludgers' glow): scaled with its owner and trailing it.</summary>
    public partial class Halo
    {
        public override void Global_PostBeginPlay()
        {
            if (Owner == null) return;
            DrawScale *= Owner.DrawScale;
            SetPhysics(HP.Sim.Engine.EPhysics.PHYS_Trailer);
            bTrailerPrePivot = false;
        }

        public override void Global_TakeDamage(int Damage, HP.Sim.Engine.Pawn InstigatedBy, HP.Sim.Vector HitLocation, HP.Sim.Vector Momentum, HP.Sim.Name DamageType) { }
    }
}

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.ThunderLightning (FlyingFordCutScene's storm): flicker flashes on a timer with the
    /// thunder sound (the light itself is presentation; the FRand draws are the simulation's).</summary>
    public partial class ThunderLightning
    {
        const byte LT_None = 0, LT_Flicker = 4;   // Engine.Actor.ELightType

        public override void Global_BeginPlay()
        {
            SetTimer(2.0f + FRand() * 6, false);
            LightType = LT_None;
            bLightningActive = false;
        }

        public override void Global_Timer()
        {
            if (LightType == LT_Flicker)
            {
                LightType = LT_None;
                bLightningActive = false;
                SetTimer(flashTiming[Counter], false);
                Counter++;
                if (Counter >= 5) Counter = 0;
            }
            else
            {
                LightType = LT_Flicker;
                bLightningActive = true;
                PlaySound("HPSounds.Critters_sfx.firecrab_hit", HP.Sim.SoundSlot.None);
                SetTimer(0.8f + FRand() * 0.5f, false);
            }
        }
    }
}
