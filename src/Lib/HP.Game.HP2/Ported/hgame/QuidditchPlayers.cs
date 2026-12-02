using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.12 (hp2quid): hgame.QuidditchPlayer and its classes (Seeker, BEATER, Chaser, Keeper, QuidditchCameraTarget) —
// the AI broom flyers: their paths (intro path spliced onto the game path, recovery and catch paths), the Seeker's
// pursuit of the Snitch (tracking offsets, easing, health that grows near the Snitch until the catch, kicks, stun),
// the team's house look (mesh, skins, voice) and their idle animation loops. work/hp2/src/hgame/*.uc.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.QuidditchPlayer.</summary>
    public partial class QuidditchPlayer
    {
        static readonly string[] _beginLoop = { "Begin", "Loop" };
        const int Stop = StateNode.Stop;

        /// <summary>hgame.QuidditchPlayer.default.Emotes (the scaffold and the level loader leave the struct's arrays
        /// empty): the male and female seeker kick and ouch emotes 01–08; the subclasses' HouseDisplayInfo skins. Filled
        /// before PreBeginPlay's use where still empty.</summary>
        protected virtual void FillStructArrayDefaults()
        {
            for (int s = 0; s < 2; s++)
            {
                if (Emotes[s].KickEmotes != null) continue;
                string sx = s == 0 ? "m" : "f";
                Emotes[s].KickEmotes = new ObjRef[8];
                Emotes[s].OuchEmotes = new ObjRef[8];
                for (int i = 0; i < 8; i++)
                {
                    Emotes[s].KickEmotes[i] = "HPSounds.Quidditch_sfx.Q_" + sx + "seeker_kick0" + (i + 1);
                    Emotes[s].OuchEmotes[i] = "HPSounds.Quidditch_sfx.Q_" + sx + "seeker_ouch0" + (i + 1);
                }
            }
        }

        /// <summary>Sets the MultiSkins of HouseDisplayInfo[house] (a subclass default the scaffold leaves empty).</summary>
        protected void SetDisplaySkins(int house, params string[] skins)
        {
            if (HouseDisplayInfo[house].MultiSkins != null) return;
            var a = new ObjRef[8];
            for (int i = 0; i < skins.Length && i < 8; i++) a[i] = skins[i];
            HouseDisplayInfo[house].MultiSkins = a;
        }

        public override void Global_PreBeginPlay()
        {
            FillStructArrayDefaults();
            base.Global_PreBeginPlay();
            LookForTarget = null;
            bCaughtTarget = false;
            bCatchingTarget = false;
            iReturnPoint = 0;
            bCapturedByCutScene = false;
            bStunned = false;
            fHealth = 25.0f;
            PathSpeed = IPSpeed;
            bEasingUpToSpeed = true;
        }

        /// <summary>hgame.QuidditchPlayer.PostBeginPlay: the Director, the broom Harry, the intro path spliced onto the game
        /// path (flown first), flying physics.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var d in AllActors<Director>()) { Director = d; break; }
            foreach (var h in AllActors<BroomHarry>()) { harry = h; break; }
            if (!Path_Intro.IsNone)
            {
                SplicePaths(Path_Intro, Path);
                PathToFly = Path_Intro;
            }
            else PathToFly = Path;
            Path_Recovery = Path;
            SetPhysics(EPhysics.PHYS_Flying);
            bHit = false;
            fLastDistanceFromCamera = VSize(Location - LocationOf(harry?.Cam));
            fTimeLastKicked = -1.0f;
            fNextTimeSafeToWoosh = Level.TimeSeconds;
        }

        /// <summary>hgame.QuidditchPlayer.DoCapture: off the path, level, waiting for the intro.</summary>
        public virtual void DoCapture()
        {
            bCapturedByCutScene = true;
            StopFlyingOnPath();
            bStunned = false;
            bCaughtTarget = false;
            bCatchingTarget = false;
            DesiredRotation = Rotation;
            DesiredRotation.Pitch = 0;
            SetRotation(DesiredRotation);
            GotoState("WaitForIntro");
        }

        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture"))
            {
                if (!bCatchingTarget) DoCapture();
                return base.Global_CutCommand(Command, cue, bFastFlag);
            }
            if (EqI(c, "Release"))
            {
                bool bResult = base.Global_CutCommand(Command, cue, bFastFlag);
                IPSpeed = PathSpeed;
                bInterpolating_IgnoreRot = false;
                bCollideWorld = true;
                SetCollision(true, false, true);
                bEasingUpToSpeed = true;
                bCapturedByCutScene = false;
                return bResult;
            }
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>hgame.QuidditchPlayer.SetHouse: the team's house (the opponent's for TA_Opponent) unless a fixed house is
        /// set; that house's mesh, skins and sex.</summary>
        public virtual void SetHouse(QuidditchCommentator.HouseAffiliation eOpponent)
        {
            if ((int)HouseToDisplayAs == 4)   // HA_DependsOnMatch
            {
                switch ((int)Team)
                {
                    case 0: eHouse = QuidditchCommentator.HouseAffiliation.HA_Gryffindor; break;
                    case 1: eHouse = eOpponent; break;
                    case 2: eHouse = QuidditchCommentator.HouseAffiliation.HA_Gryffindor; break;
                }
            }
            else eHouse = HouseToDisplayAs;
            int h = (int)eHouse;
            if (h > 3) return;   // HouseDisplayInfo[4]: out of bounds in the original (not reached)
            if (!HouseDisplayInfo[h].Mesh.IsNone) Mesh = HouseDisplayInfo[h].Mesh;
            var skins = HouseDisplayInfo[h].MultiSkins;
            if (skins != null)
                for (int iSkin = 0; iSkin < 8; ++iSkin)
                    if (!skins[iSkin].IsNone) MultiSkins[iSkin] = skins[iSkin];
            eSex = HouseDisplayInfo[h].Sex;
        }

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

        /// <summary>hgame.QuidditchPlayer.FlyOnPath: from the start point (keeping its rotation) along the path.</summary>
        public virtual void FlyOnPath(Name Path, int StartPoint = 0)
        {
            if (Path.IsNone) return;
            var I = FindPointOnPath(Path, StartPoint);
            if (I == null) return;
            SetLocation(I.Location);
            SetCollision(true, false, true);
            bCollideWorld = false;
            bInterpolating = true;
            SetPhysics(EPhysics.PHYS_None);
            IM = Spawn<Engine.InterpolationManager>(this);
            IM?.Init(I.Next, 1.0f, false);
        }

        public virtual void StopFlyingOnPath()
        {
            if (IM != null)
            {
                var IM_ToStop = IM;
                IM = null;
                IM_ToStop.FinishedInterpolation(null);
            }
            bCollideWorld = true;
        }

        /// <summary>hgame.QuidditchPlayer.SplicePaths: Path1's end point moved onto Path2's splice point (location,
        /// rotation, speed, tangents).</summary>
        public virtual void SplicePaths(Name Path1, Name Path2, int iPath2SplicePointPos = 0)
        {
            Engine.InterpolationPoint EndPoint = null;
            foreach (var IP in AllActors<Engine.InterpolationPoint>(Path1))
                if (IP.bEndOfPath) { EndPoint = IP; break; }
            if (EndPoint == null) return;
            var SplicePoint = FindPointOnPath(Path2, iPath2SplicePointPos);
            if (SplicePoint == null) return;
            EndPoint.SetLocation(SplicePoint.Location);
            EndPoint.SetRotation(SplicePoint.Rotation);
            EndPoint.DesiredSpeed = SplicePoint.DesiredSpeed;
            EndPoint.StartControlPoint = SplicePoint.StartControlPoint;
            EndPoint.EndControlPoint = SplicePoint.EndControlPoint;
        }

        /// <summary>hgame.QuidditchPlayer.FinishedInterpolation: the game path again (loops).</summary>
        public override void Global_FinishedInterpolation(Actor Other)
        {
            PathToFly = Path;
            if (IM != null)
            {
                IM = null;
                FlyOnPath(PathToFly);
            }
        }

        /// <summary>hgame.QuidditchPlayer.SetPursuitParameters: the match's tuning (health rates from the times).</summary>
        public virtual void SetPursuitParameters(float fNewPursuitTime, float fNewRecoveryTime, float fNewKickedPenalty, float fNewBumpedPenalty, float fNewPositionChangeIntervalMin, float fNewPositionChangeIntervalMax, float fNewKickIntervalMin, float fNewKickIntervalMax, int NewKickDamage)
        {
            HealthRecoveryRate = fNewPursuitTime <= 0.01f ? 10.0f : 75.0f / fNewPursuitTime;
            HealthRecoveryRateWhenStunned = fNewRecoveryTime <= 0.01f ? 10.0f : 25.0f / fNewRecoveryTime;
            fKickedPenalty = fNewKickedPenalty;
            fBumpedPenalty = fNewBumpedPenalty;
            fPositionChangeIntervalMin = fNewPositionChangeIntervalMin;
            fPositionChangeIntervalMax = fNewPositionChangeIntervalMax;
            fKickIntervalMin = fNewKickIntervalMin;
            fKickIntervalMax = fNewKickIntervalMax;
            KickDamage = NewKickDamage;
        }

        public virtual void SetLookForTarget(Actor NewLookForTarget, Name NewCatchPath = default)
        {
            if (WatchTarget == LookForTarget)
            {
                Engine.HeadLook.StopHeadLook(this);
                WatchTarget = null;
            }
            LookForTarget = NewLookForTarget;
            bEasingUpToSpeed = true;
            Path_Catch = NewCatchPath;
            TickParent = LookForTarget;
        }

        public virtual void SetTargetTrackDist(float fNewTargetTrackDist) => fTargetTrackDist = fNewTargetTrackDist;

        public virtual void SetKickTargetClass(Name NewKickTargetClassName)
        {
            if (WatchTarget == KickTarget)
            {
                Engine.HeadLook.StopHeadLook(this);
                WatchTarget = null;
            }
            KickTargetClassName = NewKickTargetClassName;
        }

        /// <summary>hgame.QuidditchPlayer.UpdateKickTarget: the nearest pawn of the kick class (hidden ones too).</summary>
        public virtual void UpdateKickTarget()
        {
            KickTarget = null;
            if (KickTargetClassName.IsNone) return;
            foreach (var Target in AllActors<Pawn>())
            {
                if (!Target.IsA(KickTargetClassName)) continue;
                float Dist = VSize(Target.Location - Location);
                if (KickTarget == null || Dist < KickTargetDist)
                {
                    KickTarget = Target;
                    KickTargetDist = Dist;
                }
            }
        }

        /// <summary>
        /// hgame.QuidditchPlayer.DoKick: a kick (target lower) or push (higher; level: one FRand) to the target's side, a
        /// kick emote; within three collision radii the target takes KickDamage ('Kicked').
        /// </summary>
        public virtual void DoKick(Pawn KickTarget)
        {
            var TargetDir = KickTarget.Location - Location;
            float TargetDist = VSize(TargetDir);
            GetAxes(Rotation, out _, out var Y, out _);
            bool bOnLeft = Dot(TargetDir, Y) < 0f;
            bool bKick;
            if (TargetDir.Z <= -KickTarget.CollisionHeight / 3.0f) bKick = true;
            else if (TargetDir.Z >= KickTarget.CollisionHeight / 3.0f) bKick = false;
            else bKick = FRand() < 0.5f;
            if (bKick) PlayAnim(bOnLeft ? "KickLeft" : "KickRight", 1.0f, 0.2f);
            else PlayAnim(bOnLeft ? "PushLeft" : "PushRight", 1.0f, 0.2f);
            int r = Rand(8);
            if ((int)eSex < 2) PlaySound(Emotes[(int)eSex].KickEmotes[r], SoundSlot.Talk, null, true);
            if (TargetDist < CollisionRadius * 3.0f)
                KickTarget.TakeDamage(KickDamage, this, Location, Normal(TargetDir) * 100f, "Kicked");
            fTimeLastKicked = Level.TimeSeconds;
        }

        /// <summary>hgame.QuidditchPlayer.UpdateWatchTarget: the kick target (75 %) else the look-for target.</summary>
        public virtual void UpdateWatchTarget()
        {
            bool bLookAtKickTarget = KickTarget != null && FRand() < 0.75f;
            if (bLookAtKickTarget)
            {
                if (WatchTarget != KickTarget)
                {
                    WatchTarget = KickTarget;
                    Engine.HeadLook.MakeHeadWatchActor(this, WatchTarget, new Vector(0f, 0f, KickTarget.CollisionHeight * 0.25f));
                }
            }
            else if (LookForTarget != null)
            {
                if (WatchTarget != LookForTarget)
                {
                    WatchTarget = LookForTarget;
                    Engine.HeadLook.MakeHeadWatchActor(this, WatchTarget);
                }
            }
            else
            {
                Engine.HeadLook.StopHeadLook(this);
                WatchTarget = null;
            }
        }

        public virtual void UpdateWoosh(float DeltaTime)
        {
            float fDistanceFromCamera = VSize(Location - LocationOf(harry?.Cam));
            if (bCanWoosh && Level.TimeSeconds > fNextTimeSafeToWoosh && fLastDistanceFromCamera >= 180f && fDistanceFromCamera < 180f && VSize(Velocity) > 200f)
            {
                var Woosh = WooshSounds[Rand(NUM_WOOSH_SOUNDS)];
                PlaySound(Woosh, SoundSlot.Misc, 0.7f, false, 500f, RandRange(0.8f, 1.2f));
                fNextTimeSafeToWoosh = Level.TimeSeconds + GetSoundDuration(Woosh);
            }
            fLastDistanceFromCamera = fDistanceFromCamera;
        }

        public override float GetHealth() => fHealth / 100.0f;

        /// <summary>HChar's Tick (QuidditchPlayer's Super.Tick).</summary>
        internal void HCharTick(float DeltaTime) => base.Global_Tick(DeltaTime);

        /// <summary>
        /// hgame.QuidditchPlayer.Tick: health recovers while stunned, or while pursuing within 500 of the target (to 100);
        /// stunned ends at 25; pursuing/returning: destination ahead and a pending dodge applied; wooshes; HChar's tick.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bStunned) fHealth += HealthRecoveryRateWhenStunned * DeltaTime;
            else if (IsInState("Pursue"))
            {
                if (LookForTarget != null && VSize(Location - LookForTarget.Location) < 500f) fHealth += HealthRecoveryRate * DeltaTime;
            }
            if (fHealth > 100.0f) fHealth = 100.0f;
            if (bStunned && fHealth >= 25.0f) bStunned = false;
            if (IsInState("Pursue") || IsInState("GetBackOnPath"))
            {
                Destination = Location + ToVector(Rotation) * 100f;
                if (vDodgeVel != Vector.Zero)
                {
                    Velocity += vDodgeVel * 175f;
                    vDodgeVel = Vector.Zero;
                }
            }
            UpdateWoosh(DeltaTime);
            base.Global_Tick(DeltaTime);
        }

        /// <summary>hgame.QuidditchPlayer.Bump: a visible pawn (not its target, not while catching) is hit for Damage
        /// ('Collided'); a react or bump animation (one FRand) and a collision sound.</summary>
        public override void Global_Bump(Actor Other)
        {
            var Target = Other as Pawn;
            if (bHit || bCatchingTarget || Other == LookForTarget || Target == null || Target.bHidden) return;
            PlayAnim(FRand() < 0.8f ? "React" : "Bump");
            PlaySound(HitSounds[Rand(NUM_HIT_SOUNDS)], SoundSlot.Interact, 0.7f, false, 1000f, RandRange(0.8f, 1.2f));
            Target.TakeDamage(Damage, this, Location, Normal(Velocity) * 100f, "Collided");
            Velocity = new Vector(0f, 0f, 1f);
            bHit = true;
        }

        /// <summary>
        /// hgame.QuidditchPlayer.TakeDamage: not stunned or catching: the bump anim; while pursuing, a kick or collision
        /// (not Harry's non-kick hits) costs health and an ouch; below 1 health stunned for 3 s; HChar's damage.
        /// </summary>
        public override void Global_TakeDamage(int Damage, Pawn InstigatedBy, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (bStunned || bCatchingTarget) return;
            bool bIgnoredDamage = InstigatedBy != null && InstigatedBy.IsA("BroomHarry") && DamageType != "Kicked";
            Engine.HeadLook.StopHeadLook(this);
            WatchTarget = null;
            PlayAnim("Bump", 1f, 0.2f);
            if (!bIgnoredDamage && IsInState("Pursue"))
            {
                if (DamageType == "Kicked") fHealth -= fKickedPenalty;
                else if (DamageType == "Collided") fHealth -= fBumpedPenalty;
                int r = Rand(8);
                if ((int)eSex < 2) PlaySound(Emotes[(int)eSex].OuchEmotes[r], SoundSlot.Talk, null, true);
            }
            else Damage = 0;
            if (fHealth <= 1.0f)
            {
                fHealth = 0.1f;
                bStunned = true;
                fTimeToFallAway = Level.TimeSeconds + 3.0f;
            }
            if (DamageType != "Collided")
                PlaySound(HitSounds[Rand(NUM_HIT_SOUNDS)], SoundSlot.Interact, 0.7f, false, 1000f, RandRange(0.8f, 1.2f));
            base.Global_TakeDamage(Damage, InstigatedBy, HitLocation, Momentum, DamageType);
        }

        /// <summary>hgame.QuidditchPlayer.HitWall: a react or bump animation once; a dodge away from the wall (BroomHarry's
        /// rule, the Snitch's remembered positions).</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (!bHit && !bCatchingTarget)
            {
                PlayAnim(FRand() < 0.8f ? "React" : "Bump");
                bHit = true;
            }
            vDodgeVel = PlayerHarry is BroomHarry ? BroomHarry.DodgeVelFromHitwall(this, HitNormal, LookForTarget) : Vector.Zero;   // BroomHarry(PlayerHarry)
        }

        public override void Global_AnimEnd() => bHit = false;

        /// <summary>state WaitForIntro (auto): hovering until triggered; then GetBackOnPath onto the game path.</summary>
        public partial class WaitForIntro
        {
            public override string[] Labels => _beginLoop;
            public override void BeginState(Actor a) => a.LoopAnim("hover", a.RandRange(0.92f, 1.08f));
            public override void EndState(Actor a) { }
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (QuidditchPlayer)a;
                self.PathToFly = self.Path;
                self.GotoState("GetBackOnPath");
            }
            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchPlayer)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (VSize(self.Velocity) < 50.0f) self.LoopAnim("hover", self.RandRange(0.92f, 1.08f), 0.5f);
                        else if (self.FRand() < 0.12f) self.LoopAnim("Look", self.RandRange(0.92f, 1.08f), 0.5f);
                        else self.LoopAnim("Fly_forward", self.RandRange(0.92f, 1.08f), 0.5f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Fly's code (QuidditchPlayer): an animation at a time — hold, stunned, or 40 % fly / 40 %·0.8 look /
        /// hover (two FRand draws).</summary>
        internal static int FlyCode(Actor a, int pc)
        {
            var self = (QuidditchPlayer)a;
            switch (pc)
            {
                case 0:
                case 1:
                    self.FinishAnim();
                    return 2;
                case 2:
                    if (self.bCapturedByCutScene)
                    {
                        if (self.bCaughtTarget) self.LoopAnim("Hold", 1f, 0.1f);
                        else if (VSize(self.Velocity) < 50.0f) self.LoopAnim("hover", self.RandRange(0.92f, 1.08f), 0.5f);
                        else self.LoopAnim("Fly_forward", self.RandRange(0.92f, 1.08f), 0.5f);
                    }
                    else if (self.bCaughtTarget) self.LoopAnim("Hold", 1f, 0.1f);
                    else if (self.bStunned) self.LoopAnim("Stunned", 1f, 0.5f);
                    else if (self.FRand() < 0.4f) self.LoopAnim("Fly_forward", self.RandRange(0.92f, 1.08f), 0.5f);
                    else if (self.FRand() < 0.8f) self.LoopAnim("Look", self.RandRange(0.92f, 1.08f), 0.5f);
                    else self.LoopAnim("hover", self.RandRange(0.92f, 1.08f), 0.5f);
                    return 1;
            }
            return Stop;
        }

        /// <summary>state Fly: along PathToFly (unless captured).</summary>
        public partial class Fly
        {
            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc) => FlyCode(a, pc);
            public override void BeginState(Actor a)
            {
                var self = (QuidditchPlayer)a;
                self.LoopAnim("Fly_forward", self.RandRange(0.92f, 1.08f));
                if (!self.bCapturedByCutScene) self.FlyOnPath(self.PathToFly);
            }
            public override void EndState(Actor a)
            {
                var self = (QuidditchPlayer)a;
                self.StopFlyingOnPath();
                self.LoopAnim("hover", self.RandRange(0.92f, 1.08f), 0.5f);
            }
        }

        /// <summary>
        /// state Pursue: flies at a point beside/below its target (offsets re-chosen every 1–2 s, zero at full health),
        /// fast when far, matching its speed near; kicks the kick target in reach; at full health it catches the target
        /// (Director triggered; the Snitch through a catch proxy) and flies the catch path; stunned or targetless: back
        /// to the recovery path.
        /// </summary>
        public partial class Pursue
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void BeginState(Actor a)
            {
                var self = (QuidditchPlayer)a;
                self.LoopAnim("Fly_forward", self.RandRange(0.92f, 1.08f), 0.5f);
                self.SetPhysics(EPhysics.PHYS_Flying);
                self.fTargetTrackHorzOffset = self.RandRange(-self.TrackingOffsetRange_Horz, self.TrackingOffsetRange_Horz);
                self.fTargetTrackVertOffset = self.RandRange(-self.TrackingOffsetRange_Vert, self.TrackingOffsetRange_Vert);
                float t = self.Level.TimeSeconds;
                self.fTimeForNextOffset = t;
                self.fTimeForNextKick = t;
                self.fTimeForNextKickUpdate = t;
                self.fTimeForNextWatchUpdate = t;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (QuidditchPlayer)a;
                if (!self.bStunned) self.Global_Tick(DeltaTime);
                else self.HCharTick(DeltaTime);
                if (self.bStunned && self.Level.TimeSeconds >= self.fTimeToFallAway)
                {
                    self.PathToFly = self.Path_Recovery;
                    self.GotoState("GetBackOnPath");
                }
                if (self.LookForTarget == null)
                {
                    self.PathToFly = self.Path_Recovery;
                    self.GotoState("GetBackOnPath");
                }
                float fLastHorzOffset = self.fTargetTrackHorzOffset;
                float fLastVertOffset = self.fTargetTrackVertOffset;
                if (self.Level.TimeSeconds > self.fTimeForNextOffset)
                {
                    if (self.fHealth < 95.0f)
                    {
                        self.fTargetTrackHorzOffset = self.RandRange(-self.TrackingOffsetRange_Horz, self.TrackingOffsetRange_Horz);
                        self.fTargetTrackVertOffset = self.RandRange(-self.TrackingOffsetRange_Vert, self.TrackingOffsetRange_Vert);
                    }
                    else
                    {
                        self.fTargetTrackHorzOffset = 0f;
                        self.fTargetTrackVertOffset = 0f;
                    }
                    self.fTimeForNextOffset = self.Level.TimeSeconds + self.RandRange(self.fPositionChangeIntervalMin, self.fPositionChangeIntervalMax);
                }
                var lft = self.LookForTarget;
                GetAxes(lft != null ? lft.Rotation : Rotator.Zero, out _, out var TargetY, out var TargetZ);
                var TargetTrackPoint = LocationOf(lft) + TargetY * self.fTargetTrackHorzOffset + TargetZ * (self.fTargetTrackVertOffset - self.CollisionHeight);
                var TargetDir = TargetTrackPoint - self.Location;
                self.DesiredRotation = ToRotator(TargetDir);
                GetAxes(self.Rotation, out var X, out _, out _);
                if (self.bEasingUpToSpeed) self.AccelRate = 500.0f;
                else if (self.bStunned) self.AccelRate = 1100.0f;
                else self.AccelRate = 5000.0f;
                self.Acceleration = X * self.AccelRate;
                self.DesiredSpeed = 1.0f;
                float TargetDist = VSize(TargetDir) - self.fTargetTrackDist;
                if (TargetDist > 50f) self.AirSpeed = 1200.0f;
                else
                {
                    float TargetSpeed = VSize(lft != null ? lft.Velocity : Vector.Zero);
                    self.AirSpeed = TargetDist / 50f * (1200f - TargetSpeed) + TargetSpeed;
                    if (self.AirSpeed < 0f) self.AirSpeed = 0f;
                }
                float CurrentSpeed = VSize(self.Velocity);
                if (CurrentSpeed >= 150f || Abs(CurrentSpeed - self.AirSpeed) < 75f) self.bEasingUpToSpeed = false;
                if (self.Level.TimeSeconds > self.fNextTimeSafeToWoosh && CurrentSpeed > 75f
                    && (Abs(self.fTargetTrackHorzOffset - fLastHorzOffset) > 50f || Abs(self.fTargetTrackVertOffset - fLastVertOffset) > 50f))
                {
                    var Woosh = self.SlowWooshSounds[self.Rand(5)];
                    float fPitch = self.RandRange(1.0f, 1.5f);
                    self.PlaySound(Woosh, SoundSlot.Misc, 1.0f, false, 1000f, fPitch);
                    self.fNextTimeSafeToWoosh = self.Level.TimeSeconds + self.GetSoundDuration(Woosh) / fPitch + 0.1f;
                }
                if (!self.bStunned && !self.bCatchingTarget)
                {
                    if (self.Level.TimeSeconds > self.fTimeForNextKickUpdate || self.Level.TimeSeconds > self.fTimeForNextKick)
                    {
                        self.UpdateKickTarget();
                        self.fTimeForNextKickUpdate = self.Level.TimeSeconds + 1.0f;
                    }
                    if (self.Level.TimeSeconds > self.fTimeForNextKick)
                    {
                        if (self.fHealth < 95.0f && self.KickTarget != null && self.KickTargetDist <= self.CollisionRadius * 3.0f) self.DoKick(self.KickTarget);
                        self.fTimeForNextKick = self.Level.TimeSeconds + self.RandRange(self.fKickIntervalMin, self.fKickIntervalMax);
                    }
                    if (self.Level.TimeSeconds > self.fTimeForNextWatchUpdate)
                    {
                        self.UpdateWatchTarget();
                        self.fTimeForNextWatchUpdate = self.Level.TimeSeconds + self.RandRange(1.0f, 1.2f);
                    }
                }
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => a.Global_HitWall(HitNormal, Wall);

            public override void AnimEnd(Actor a)
            {
                var self = (QuidditchPlayer)a;
                self.bHit = false;
                if (self.bStunned && self.Level.TimeSeconds > self.fTimeToFallAway - (3.0f + 0.1f)) self.LoopAnim("Stunned", 1f, 0.4f);
            }

            /// <summary>Pursue.CatchTarget: the Snitch's catch proxy (or the target) held in the right hand.</summary>
            public override void CatchTarget(QuidditchPlayer self)
            {
                Actor TargetToCatch = self.LookForTarget is Snitch sn ? sn.CreateCatchProxy() : self.LookForTarget;
                if (TargetToCatch == null) return;
                TargetToCatch.SetPhysics(EPhysics.PHYS_Trailer);
                TargetToCatch.SetOwner(self);
                TargetToCatch.AttachToOwner("RightHand");
                TargetToCatch.bTrailerPrePivot = true;
                TargetToCatch.PrePivot = new Vector(3.0f, -3.0f, 0f);
                self.bCaughtTarget = true;
            }

            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchPlayer)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(0.5f);
                        return 1;
                    case 1:
                        if (self.fHealth < 100.0f) goto case 0;
                        self.bCatchingTarget = true;
                        self.Director?.Trigger(self, null);
                        self.fTargetTrackHorzOffset = 0f;
                        self.fTargetTrackVertOffset = 0f;
                        self.fTimeForNextOffset = self.Level.TimeSeconds + 20.0f;
                        self.PlayAnim("Catch", 1f, 0.1f);
                        self.PlaySound("HPSounds.Quidditch_sfx.Q_snitch_catch", SoundSlot.Interact);
                        self.Sleep(25.0f / 30.0f);
                        return 2;
                    case 2:
                        self.CatchTarget();
                        if (!self.Path_Catch.IsNone)
                        {
                            self.PathToFly = self.Path_Catch;
                            self.GotoState("GetBackOnPath");
                        }
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state GetBackOnPath extends Fly: a two-point return path (start speed at least 50) to the second-closest point of
        /// PathToFly, then Fly from there. Its code is Fly's (QuidditchPlayer's, also for the subclasses).
        /// </summary>
        public partial class GetBackOnPath
        {
            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc) => FlyCode(a, pc);

            public override void BeginState(Actor a)
            {
                var self = (QuidditchPlayer)a;
                if (self.PathToFly.IsNone)
                {
                    self.GotoState("Fly");
                    return;
                }
                var Second = QuidditchPawn.SecondClosestPoint(self, self.PathToFly, out int iSecond);
                self.iReturnPoint = iSecond;
                if (Second == null)
                {
                    self.GotoState("Fly");
                    return;
                }
                self.IM = QuidditchPawn.StartReturnPath(self, self.ReturnPath, Second, 50f, true);
            }

            public override void Tick(Actor a, float DeltaTime) => a.Global_Tick(DeltaTime);
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => a.Global_HitWall(HitNormal, Wall);
            public override void EndState(Actor a) => ((QuidditchPlayer)a).StopFlyingOnPath();

            public override void FinishedInterpolation(Actor a, Actor Other)
            {
                var self = (QuidditchPlayer)a;
                if (self.IM == null) return;
                self.IM = null;
                self.GotoState("Fly");
            }
        }
    }

    /// <summary>Hand port of hgame.Seeker: Fly resumes its path at the return point and pursues a visible target.</summary>
    public partial class Seeker
    {
        static readonly string[] _beginLoop = { "Begin", "Loop" };

        /// <summary>hgame.Seeker.default.HouseDisplayInfo skins.</summary>
        protected override void FillStructArrayDefaults()
        {
            base.FillStructArrayDefaults();
            SetDisplaySkins(0, "HPModels.Skins.skQuidPlayerF_GTex0", "HPModels.Skins.skQuidPlayerF_Tex1");
            SetDisplaySkins(1, "HPModels.Skins.skQuidPlayerF_RTex0", "HPModels.Skins.skQuidPlayerF_Tex1");
            SetDisplaySkins(2, "HPModels.Skins.skQuidPlayerM_HTex0", "HPModels.Skins.skQuidPlayerM_Tex1");
            SetDisplaySkins(3, "HPModels.Skins.skDracoQuidTex0", "HPModels.Skins.skDracoQuidTex1", "HPModels.Skins.skDracoQuidTex2");
        }

        public new partial class Fly
        {
            public override string[] Labels => _beginLoop;

            public override void BeginState(Actor a)
            {
                var self = (Seeker)a;
                self.LoopAnim("Fly_forward", self.RandRange(0.92f, 1.08f));
                if (!self.bCapturedByCutScene) self.FlyOnPath(self.PathToFly, self.iReturnPoint);
            }

            public override void EndState(Actor a) => ((Seeker)a).StopFlyingOnPath();

            public override int Code(Actor a, int pc)
            {
                var self = (Seeker)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (self.bCapturedByCutScene)
                        {
                            if (self.bCaughtTarget) self.LoopAnim("Hold", 1f, 0.1f);
                            else if (VSize(self.Velocity) < 50.0f) self.LoopAnim("hover", self.RandRange(0.92f, 1.08f), 0.5f);
                            else self.LoopAnim("Fly_forward", self.RandRange(0.92f, 1.08f), 0.5f);
                            return 1;
                        }
                        if (self.LookForTarget != null && !self.bCaughtTarget && !self.LookForTarget.bHidden && self.PathToFly != self.Path_Intro && !self.bStunned)
                        {
                            self.GotoState("Pursue");
                            return Stop;
                        }
                        if (self.bCaughtTarget) self.LoopAnim("Hold", 1f, 0.1f);
                        else if (self.bStunned) self.LoopAnim("Stunned", 1f, 0.5f);
                        else if (self.FRand() < 0.4f) self.LoopAnim("Fly_forward", self.RandRange(0.92f, 1.08f), 0.5f);
                        else if (self.FRand() < 0.8f) self.LoopAnim("Look", self.RandRange(0.92f, 1.08f), 0.5f);
                        else self.LoopAnim("hover", self.RandRange(0.92f, 1.08f), 0.5f);
                        return 1;
                }
                return StateNode.Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.BEATER: its Fly animation loop (the bat swings or Fred/George's throws).</summary>
    public partial class BEATER
    {
        static readonly string[] _beginLoop = { "Begin", "Loop" };

        protected override void FillStructArrayDefaults()
        {
            base.FillStructArrayDefaults();
            SetDisplaySkins(0, "HPModels.Skins.skGeorgeWQuidTex0", "HPModels.Skins.skGeorgeWQuidTex1", "HPModels.Skins.skGeorgeWQuidTex2", "HPModels.Skins.skGeorgeWQuidTex3", "HPModels.Skins.skGeorgeWQuidTex4");
            SetDisplaySkins(1, "HPModels.Skins.skBeater_RTex0");
            SetDisplaySkins(2, "HPModels.Skins.skBeater_HTex0");
            SetDisplaySkins(3, "HPModels.Skins.skBeater_STex0");
        }

        public new partial class Fly
        {
            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc)
            {
                var self = (BEATER)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        bool gryff = self.eHouse == QuidditchCommentator.HouseAffiliation.HA_Gryffindor;
                        if (self.bCapturedByCutScene) self.LoopAnim(VSize(self.Velocity) < 50.0f ? "hover" : "Fly_forward", 1f, 0.5f);
                        else if (self.bCaughtTarget) self.LoopAnim("Hold", 1f, 0.1f);
                        else if (self.FRand() < 0.4f) self.LoopAnim("Fly_forward", 1f, 0.5f);
                        else if (self.FRand() < 0.6f) self.LoopAnim("Look", 1f, 0.5f);
                        else if (self.FRand() < 0.7f) self.LoopAnim("hover", 1f, 0.5f);
                        else if (self.FRand() < 0.8f) self.LoopAnim(gryff ? "throw_left" : "hit_bludger_left", 1f, 0.5f);
                        else self.LoopAnim(gryff ? "throw_right" : "hit_bludger_right", 1f, 0.5f);
                        return 1;
                }
                return StateNode.Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.Chaser: its Fly loop (now and then a catch, hold 3 s, throw).</summary>
    public partial class Chaser
    {
        static readonly string[] _labels = { "Begin", "Loop", "Catch" };

        protected override void FillStructArrayDefaults()
        {
            base.FillStructArrayDefaults();
            SetDisplaySkins(0, "HPModels.Skins.skQuidPlayerF_GTex0");
            SetDisplaySkins(1, "HPModels.Skins.skQuidPlayerM_RTex0");
            SetDisplaySkins(2, "HPModels.Skins.skQuidPlayerF_HTex0");
            SetDisplaySkins(3, "HPModels.Skins.skQuidPlayerM_STex0");
        }

        public new partial class Fly
        {
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Chaser)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.FinishAnim();
                        return 3;
                    case 3:
                        if (self.bCapturedByCutScene) self.LoopAnim(VSize(self.Velocity) < 50.0f ? "hover" : "Fly_forward", 1f, 0.5f);
                        else if (self.FRand() < 0.9f) self.LoopAnim("Fly_forward", 1f, 0.5f);
                        else if (self.FRand() < 0.92f)
                        {
                            self.LoopAnim("catch_right", 1f, 0.5f);
                            goto case 2;
                        }
                        else self.LoopAnim("Look", 1f, 0.5f);
                        return 1;
                    case 2:   // Catch:
                        self.FinishAnim();
                        return 4;
                    case 4:
                        self.LoopAnim("Hold", 1f, 0.5f);
                        self.FinishAnim();
                        return 5;
                    case 5:
                        self.Sleep(3.0f);
                        return 6;
                    case 6:
                        self.LoopAnim("throw_right", 1f, 0.5f);
                        return 1;
                }
                return StateNode.Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.Keeper (Oliver Wood on the Gryffindor side): its Fly loop (the starfish).</summary>
    public partial class Keeper
    {
        static readonly string[] _beginLoop = { "Begin", "Loop" };

        protected override void FillStructArrayDefaults()
        {
            base.FillStructArrayDefaults();
            SetDisplaySkins(0, "HPModels.Skins.skOliverWoodQuidTex0", "HPModels.Skins.skOliverWoodQuidTex1", "HPModels.Skins.skOliverWoodQuidTex2", "HPModels.Skins.skOliverWoodQuidTex3", "HPModels.Skins.skOliverWoodQuidTex4");
            SetDisplaySkins(1, "HPModels.Skins.skQuidPlayerF_RTex0");
            SetDisplaySkins(2, "HPModels.Skins.skQuidPlayerM_HTex0");
            SetDisplaySkins(3, "HPModels.Skins.skQuidPlayerF_STex0");
        }

        public new partial class Fly
        {
            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc)
            {
                var self = (Keeper)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (self.bCapturedByCutScene) self.LoopAnim(VSize(self.Velocity) < 50.0f ? "hover" : "Fly_forward", 1f, 0.5f);
                        else if (self.FRand() < 0.3f) self.LoopAnim("Fly_forward", 1f, 0.5f);
                        else if (self.FRand() < 0.6f) self.LoopAnim("Look", 1f, 0.5f);
                        else self.LoopAnim("starfish", 1f, 0.5f);
                        return 1;
                }
                return StateNode.Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.QuidditchCameraTarget: an invisible pursuer of the Snitch the Quidditch camera follows.</summary>
    public partial class QuidditchCameraTarget
    {
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        public new partial class Fly
        {
            static readonly string[] _beginLoop = { "Begin", "Loop" };
            public override string[] Labels => _beginLoop;
            public override void BeginState(Actor a) { }
            public override void EndState(Actor a) { }
            public override int Code(Actor a, int pc)
            {
                var self = (QuidditchCameraTarget)a;
                if (self.LookForTarget != null && !self.LookForTarget.bHidden)
                {
                    self.GotoState("Pursue");
                    return StateNode.Stop;
                }
                self.Sleep(0.1f);
                return 1;
            }
        }

        /// <summary>state Pursue (auto): no collision; QuidditchPlayer's pursuit (Tick) with its own idle code.</summary>
        public new partial class Pursue
        {
            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.SetCollision(false, false, false);
                        a.bCollideWorld = false;
                        goto case 1;
                    case 1:
                        a.Sleep(30.0f);
                        return 1;
                }
                return StateNode.Stop;
            }
        }
    }
}
