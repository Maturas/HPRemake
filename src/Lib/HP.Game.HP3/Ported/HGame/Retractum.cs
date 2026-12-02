using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// H3.5 (hp3dev5): Carpe Retractum — Ron's spell of HP3_Ch1CarpeRetractum (work/hp3/src/HGame/RetractumSpell.uc,
// RetractumTarget.uc, HPHeroPawn.uc state StateRetractum, SpellTrigger.uc state StateRetractum). The spell does not fly:
// it reaches its target after fTimeToHit; a RetractumTarget then pulls the caster (RT_Target: up to an apex and on to the
// target or its landing actor; RT_PullDrop: up and hanging on a cord; RT_Spring; RT_Winch), a SpellTrigger is pulled
// (the lever/shutter triggers of the level).
// FB1126 T22: the lasso line (RetractumSpell.LineForFX, the fly emitter's LineExpression delegate: the particles of a
// PTLS_Line emitter spawn along it) is evaluated by the presentation (Ue2EmitterPresenter, with its own random stream);
// the cast and hit sounds are played. Not ported (labelled): the hero controller's StateRetractum camera
// tweaks (the controller stays in PlayerWalking, which carries the release inputs to the pawn).
// FB1126 T22: the retractum animations play on skeletal channel 1 (RetractumAnimChannel, HP.Sim's channel-1 model:
// FinishAnim(1) polled every 0.01 s), which blends out when the state ends on the ground - before, they replaced the base
// channel and the last one (CR3apex) stayed frozen after landing.
namespace HP.Game.HP3.HGame
{
    public partial class RetractumSpell
    {
        /// <summary>RetractumSpell.Launch: GotoState('StatePreHit').</summary>
        public override void Launch() => GotoState("StatePreHit");

        public override void Global_Touch(Actor Other) { }

        public override bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation) => true;

        public virtual Coords LineForFX(float Alpha) => default;   // presentation (see the file note)

        internal SpellFlyEmitter SpawnFlyFx() => SpawnFx(fxFlyParticleEffectClass) as SpellFlyEmitter;

        void UpdateRopeTransform()
        {
            Start = SpellWand?.GetAttachedWandTipLocation() ?? Location;
            XLevel.FarMoveActor(this, Start, bNoCheck: true);
            if (TargetActor == null || TargetActor.bDeleteMe) return;

            var aim = (TargetActor.Location - Start).Rotation();
            // KW's line runs along local -Y. Turning yaw by a quarter turn and putting pitch in roll aligns that axis.
            var rotation = new Rotator(0, aim.Yaw + 16384, aim.Pitch);
            SetRotation(rotation);
            if (fxFlyParticleEffect is { bDeleteMe: false } rope)
            {
                // The original uses PHYS_Trailer with bTrailerSameRotation on the emitter.
                XLevel.FarMoveActor(rope, Start, bNoCheck: true);
                rope.SetRotation(rotation);
            }
        }

        void CancelPull()
        {
            if (spellCaster is HPHeroPawn hero && hero.IsInState("StateRetractum") &&
                hero.Wand?.LastCastedSpell == this)
                hero.OnEvent("Release");
            if (!bDeleteMe) Destroy();
        }

        /// <summary>RetractumSpell.Destroyed: Super; the fly effect hidden and killed.</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            if (fxFlyParticleEffect != null && !fxFlyParticleEffect.bDeleteMe)
            {
                fxFlyParticleEffect.bHidden = true;
                fxFlyParticleEffect.Kill();
            }
        }

        public partial class StatePreHit
        {
            /// <summary>StatePreHit.BeginState: the fly effect at the wand tip, timer fTimeToHit,
            /// the caster to StateRetractum, no collision.</summary>
            public override void BeginState(Actor a)
            {
                var self = (RetractumSpell)a;
                self.SetPhysics(EPhysics.PHYS_None);
                self.SetBase(null);
                if (self.fxFlyParticleEffectClass != null)
                {
                    self.fxFlyParticleEffect = self.SpawnFlyFx();
                    self.fxFlyParticleEffect?.DoSetup(self);
                    if (self.fxFlyParticleEffect != null)
                    {
                        // FB1126 T22: fxFlyParticleEffect.LineExpression = LineForFX; fTimeToFill = fTimeToHit.
                        self.fxFlyParticleEffect.__LineExpression__Delegate = self;
                        self.fxFlyParticleEffect.fTimeToFill = self.fTimeToHit;
                    }
                }
                if (self.CastSounds.Count > 0) self.PlaySound(self.CastSounds[0], SoundSlot.None);   // FB1126 T22
                self.SetTimer(self.fTimeToHit, false);
                self.spellCaster?.GotoState("StateRetractum");
                self.SetCollision(false, false, false);
                self.X = new Vector(1f, 0f, 0f);
                self.Y = new Vector(0f, 1f, 0f);
                self.Z = new Vector(0f, 0f, 1f);
                self.UpdateRopeTransform();
            }

            /// <summary>StatePreHit.Timer: an HPPawn target handles the spell (refused → the spell goes); a Trigger the
            /// spell's class is related to is processed; else Super.ProcessTouch.</summary>
            public override void Timer(Actor a)
            {
                var self = (RetractumSpell)a;
                var t = self.TargetActor;
                if (t == null || t.bDeleteMe)
                {
                    self.CancelPull();
                    return;
                }
                if (t is HPPawn hp)
                {
                    // The anchor owns its pull state from the first accepted hit until release.
                    if ((t is RetractumTarget anchor && !anchor.IsInState("StateNonActive")) ||
                        !hp.HandleSpell(self, t.Location, self.spellCaster))
                    {
                        self.CancelPull();
                        return;
                    }
                    if (self.fxHitSounds.Count > 0) self.PlaySound(self.fxHitSounds[0], SoundSlot.None);   // FB1126 T22
                    return;
                }
                if (t is Trigger tr && tr.vulnerableToClass != null && (tr.vulnerableToClass.IsAssignableFrom(self.GetType()) || self.GetType().IsAssignableFrom(tr.vulnerableToClass)))
                {
                    // A second hit must not replace the first player's pull while the switch is preparing.
                    if (tr is SpellTrigger { TriggerOther: RetractumSpell { bDeleteMe: false } })
                    {
                        self.CancelPull();
                        return;
                    }
                    tr.ProcessTrigger(self, self.spellCaster);
                    if (self.spellCaster is HPHeroPawn hero && hero.RetTarget != tr)
                    {
                        self.CancelPull();
                        return;
                    }
                    if (self.fxHitSounds.Count > 0) self.PlaySound(self.fxHitSounds[0], SoundSlot.None);   // FB1126 T22
                    return;
                }
                self.Global_ProcessTouch(t, t.Location);
            }

            /// <summary>StatePreHit.Tick: advance the cast and keep the rope on the wand-to-target line.</summary>
            public override void Tick(Actor a, float Delta)
            {
                var self = (RetractumSpell)a;
                self.fTimeSoFar += Delta;
                self.UpdateRopeTransform();
            }

            public override void Touch(Actor a, Actor Other) { }
            public override void ProcessTouch(baseSpell self, Actor Other, Vector HitLocation) { }
        }
    }

    public partial class RetractumTarget
    {
        static float VSize2d(Vector v) => (float)Math.Sqrt(v.X * v.X + v.Y * v.Y);

        /// <summary>Core.Object.EaseBetween (FancyEaseBetween with HowLinear ≤ 2, as StateWinch calls it).</summary>
        static float EaseBetween(float t) => t <= 0f ? 0f : t < 0.5f ? 2f * t * t : t < 1f ? 1f - 2f * (1f - t) * (1f - t) : 1f;

        /// <summary>Engine.Actor.ComputeTrajectoryByTime (HP3 Actor.uc: PhysicsVolume gravity, unlike HP2's zone gravity).</summary>
        internal static Vector TrajectoryByTime(Actor a, Vector vPosStart, Vector vPosEnd, float fTimeEnd)
        {
            float ZAccel = a.PhysicsVolume != null ? a.PhysicsVolume.Gravity.Z : -800f;
            fTimeEnd = Math.Max(0.0001f, fTimeEnd);
            var d = vPosEnd - vPosStart;
            var v = new Vector(d.X / fTimeEnd, d.Y / fTimeEnd, d.Z / fTimeEnd);
            v.Z = (vPosEnd.Z - vPosStart.Z - 0.5f * ZAccel * (fTimeEnd * fTimeEnd)) / fTimeEnd;
            return v;
        }

        float GravityZ => spellCaster?.PhysicsVolume != null ? spellCaster.PhysicsVolume.Gravity.Z : -800f;

        /// <summary>RetractumTarget.PostBeginPlay: the desired pull; the spell end size defaults to the collision radius.</summary>
        public override void Global_PostBeginPlay()
        {
            fDesiredPullAccel = fPullAcceleration;
            if (fSpellEndSize <= 0f) fSpellEndSize = CollisionRadius;
        }

        /// <summary>RetractumTarget.AdjustApexHeight: the apex at least the target height (+ caster height), at least half
        /// the caster's height; the target offset raised by the caster's height.</summary>
        public virtual void Global_AdjustApexHeight(Actor targ)
        {
            fAdjustedApexHeight = fApexHeight;
            vAdjustedTargetOffset = vTargetOffset + new Vector(0f, 0f, 1f) * spellCaster.CollisionHeight;
            float dz = targ.Location.Z + vAdjustedTargetOffset.Z - spellCaster.Location.Z;
            if (dz > fApexHeight) fAdjustedApexHeight = dz + spellCaster.CollisionHeight;
            else if (dz <= spellCaster.CollisionHeight / 2f) fAdjustedApexHeight = Math.Max(spellCaster.CollisionHeight / 2f, fAdjustedApexHeight);
            fDistOverHeight = VSize2d(spellCaster.Location - vAdjustedTargetOffset) / fAdjustedApexHeight;
        }

        /// <summary>RetractumTarget.GetAccelTime: how long the pull accelerates the caster to reach the apex.</summary>
        public virtual void GetAccelTime()
        {
            if (fApexHeight <= 0f) fApexHeight = 0f;
            Actor targ = LandingActor != null ? LandingActor : this;
            AdjustApexHeight(targ);
            AccelPlusGravity = fPullAcceleration + GravityZ;
            float A = 0.5f * (-AccelPlusGravity * AccelPlusGravity / GravityZ + AccelPlusGravity);
            if (A == 0f) { GotoState("StateNonActive"); return; }   // the original goes on to divide (logged)
            if (spellCaster.Velocity.Z == 0f) fTimeToAccelerate = (float)Math.Sqrt(Math.Max(0f, fAdjustedApexHeight / A));
            else
            {
                float B = spellCaster.Velocity.Z;
                if (bFallHack) B *= 3.25f;
                float C = -fAdjustedApexHeight;
                float ftemp = B * B - 4f * A * C;
                ftemp = B > 0f ? -(float)Math.Sqrt(Math.Abs(ftemp)) : (float)Math.Sqrt(ftemp);
                fTimeToAccelerate = (-B + ftemp) / (2f * A);
            }
            fTimeSoFar = 0f;
        }

        /// <summary>RetractumTarget.GetLateralAccel: the horizontal acceleration that lands the caster on the target.</summary>
        public virtual void GetLateralAccel()
        {
            Target = LandingActor != null ? LandingActor : this;
            var lat = Target.Location + vAdjustedTargetOffset - spellCaster.Location;
            lat.Z = 0f;
            float fLateralDistanceToTarget = VSize2d(lat);
            vTargetDir = Normal(Target.Location - spellCaster.Location);
            float fGravity = GravityZ;
            float fVertVelAfterAccel = fTimeToAccelerate * (fPullAcceleration + fGravity) + spellCaster.Velocity.Z;
            fTimeToApex = -fVertVelAfterAccel / fGravity;
            fTimeToTarget = fTimeToApex + (float)Math.Sqrt(Math.Max(0f, 2f * (Target.Location.Z + vAdjustedTargetOffset.Z - (fAdjustedApexHeight + spellCaster.Location.Z)) / fGravity));
            var dir2 = vTargetDir; dir2.Z = 0f;
            fLateralAccelFactor = (fLateralDistanceToTarget - Vector.Dot(spellCaster.Velocity, Normal(dir2)) * (fTimeToAccelerate + fTimeToTarget))
                                  / (fTimeToAccelerate * fTimeToTarget + 0.5f * (fTimeToAccelerate * fTimeToAccelerate));
            if (spellCaster.Velocity.Z < 0f && bFallHack) fLateralAccelFactor *= 1.25f;
        }

        public virtual Vector ChangeVelocity(float Delta, Vector oldVec) => Vector.Zero;

        /// <summary>RetractumTarget.Release: the spell's line effect killed, the caster's pull removed, StateNonActive.</summary>
        public virtual void Release()
        {
            castSpell?.fxFlyParticleEffect?.Kill();
            if (spellCaster != null) spellCaster.ConstantAcceleration = Vector.Zero;
            GotoState("StateNonActive");
            castSpell = null;
            spellCaster = null;
        }

        public virtual void RemindToLetGo()
        {
            GotoState(GetStateName(), "Remind");
            timeSinceRemind = 0f;
        }

        static HPHeroPawn Hero(RetractumTarget t) => t.spellCaster as HPHeroPawn;

        public partial class StateNonActive
        {
            public override void BeginState(Actor a)
            {
                var s = (RetractumTarget)a;
                s.fPullAcceleration = s.fDesiredPullAccel;
                s.bProjTarget = s.bActive;
                s.SetCollision(s.bCollideActors, s.bBlockActors, s.bBlockPlayers);   // SetCollision(): UE2 execSetCollision keeps omitted flags
                if (s.fSwingRadius < 0f) s.fSwingRadius = s.fApexHeight;
                s.bReachedApex = false;
                s.bReachedDest = false;
            }

            /// <summary>StateNonActive.OnHandleSpell: Super; the caster; inactive → false; else by type to StatePreTarget,
            /// StateSpring, StateWinch or StatePrePullAndDrop.</summary>
            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy)
            {
                var s = (RetractumTarget)self;
                s.Global_OnHandleSpell(spell, vHitLocation, null);
                s.castSpell = spell as RetractumSpell;
                s.spellCaster = castedBy;
                if (s.spellCaster == null || !s.bActive)
                {
                    if (s.spellCaster != null) return false;
                    s.SetCollision(false, false, false);
                    return false;
                }
                switch (s.type)
                {
                    case RetractumType.RT_Target: s.GotoState("StatePreTarget"); return true;
                    case RetractumType.RT_Spring: s.GotoState("StateSpring"); return true;
                    case RetractumType.RT_Winch: s.GotoState("StateWinch"); return true;
                    case RetractumType.RT_PullDrop: s.GotoState("StatePrePullAndDrop"); return true;
                }
                return false;
            }

            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var s = (RetractumTarget)a;
                if (s.bTriggerToggles)
                {
                    s.bActive = !s.bActive;
                    s.bProjTarget = s.bActive;
                }
                s.GotoState("StateNonActive");
            }

            public override void EndState(Actor a)
            {
                var s = (RetractumTarget)a;
                if (s.spellCaster != null) s.vOrigPos = s.spellCaster.Location;
            }
        }

        public partial class StatePreTarget
        {
            public override void BeginState(Actor a) => Hero((RetractumTarget)a)?.DoPreRetractum(a);
            public override void OnEvent(KWPawn self, Name EventName)
            {
                if (EventName == "CasterFinishedPrep") self.GotoState("StateTarget");
            }
        }

        public partial class StateTarget
        {
            public override void BeginState(Actor a)
            {
                var s = (RetractumTarget)a;
                if (!s.LandingLocationTag.IsNone)
                    foreach (var la in s.AllActors<Actor>(s.LandingLocationTag)) { s.LandingActor = la; break; }
                s.GetAccelTime();
                if (s.GetStateName() != "StateTarget") return;
                if (s.fTimeToAccelerate < s.fTimeToAccelerateHoriz / 2f)
                {
                    s.fTimeToAccelerate = s.fTimeToAccelerateHoriz;
                    s.bUseVertAccel = true;
                }
                else
                {
                    s.bUseVertAccel = true;
                    s.fPullAcceleration = s.fDesiredPullAccel;
                }
                s.GetLateralAccel();
                s.bReachedApex = false;
                s.bReachedDest = false;
                s.fTimeSoFar = 0f;
                s.vOrigPos = s.spellCaster.Location;
                Hero(s)?.DoRetractum(s);
                if (s.spellCaster.Physics == EPhysics.PHYS_Walking)
                {
                    s.spellCaster.SetPhysics(EPhysics.PHYS_Falling);
                    s.spellCaster.Velocity.Z += 10f;
                }
                s.spellCaster.ConstantAcceleration = new Vector(0f, 0f, 1f) * s.fPullAcceleration;
                s.vTargetDir = Normal(s.Target.Location - s.spellCaster.Location);
            }

            public override void EndState(Actor a)
            {
                var s = (RetractumTarget)a;
                if (s.spellCaster != null) s.spellCaster.ConstantAcceleration = Vector.Zero;
            }

            public override void Tick(Actor a, float fDeltaTime)
            {
                var s = (RetractumTarget)a;
                if (s.spellCaster == null || s.Target == null) return;
                s.fTimeSoFar += fDeltaTime;
                if (s.fTimeSoFar > s.fTimeToAccelerate && !s.bReachedApex)
                {
                    s.bReachedApex = true;
                    Hero(s)?.PlayRetractumApex();
                    s.spellCaster.Velocity = TrajectoryByTime(s.spellCaster, s.spellCaster.Location, s.Target.Location + s.vAdjustedTargetOffset, s.fTimeToTarget + s.fTimeToAccelerate - s.fTimeSoFar);
                    s.spellCaster.ConstantAcceleration = Vector.Zero;
                    s.Release();
                }
                else
                {
                    s.vTargetDir = Normal(s.Target.Location - s.spellCaster.Location);
                    if (s.bUseVertAccel) s.spellCaster.ConstantAcceleration = new Vector(0f, 0f, 1f) * s.fPullAcceleration;
                    var d2 = s.vTargetDir; d2.Z = 0f;
                    s.spellCaster.Velocity += s.fLateralAccelFactor * Normal(d2) * fDeltaTime;
                }
            }
        }

        public partial class StateSpring
        {
            public override void BeginState(Actor a)
            {
                var s = (RetractumTarget)a;
                Hero(s)?.DoRetractum(s);
                s.spellCaster.SetPhysics(EPhysics.PHYS_Falling);
                s.SetOwner(s.spellCaster);
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var s = (RetractumTarget)a;
                var c = s.spellCaster;
                if (c == null) return;
                float fDistance = (s.Location - c.Location).Size();
                if (fDistance > s.fApexHeight)
                {
                    float fPotentialForce = s.fSpringCoefficient * fDistance;
                    var dir = Normal(s.Location - c.Location);
                    c.Velocity += DeltaTime * dir * fPotentialForce / c.Mass;
                }
                var vFalloff = 1000f * DeltaTime * new Vector(c.Velocity.X * s.Dampening.X, c.Velocity.Y * s.Dampening.Y, c.Velocity.Z * s.Dampening.Z);
                if (Math.Abs(c.Velocity.Z) < s.fMinimumZVelocity) vFalloff.Z = 0f;
                c.Velocity -= vFalloff;
            }
        }

        public partial class StateWinch
        {
            public override void BeginState(Actor a)
            {
                var s = (RetractumTarget)a;
                Hero(s)?.DoRetractum(s);
                s.spellCaster.SetPhysics(EPhysics.PHYS_None);
                s.SetOwner(s.spellCaster);
                s.fTimeSoFar = 0f;
                s.vOrigPos = s.spellCaster.Location;
                s.numWinchOscillations = 1;   // "numWinchOscillations = 1.5" assigned to an int
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var s = (RetractumTarget)a;
                var c = s.spellCaster;
                if (c == null) return;
                var vDirToPawn = c.Location - s.Location;
                var vDestLoc = s.Location;
                vDestLoc.Z -= s.fApexHeight;
                s.fTimeSoFar += DeltaTime;
                float fMoveFactor = Math.Max(0f, Math.Min(1f, EaseBetween(s.fTimeSoFar / s.fTimeToWinch)));
                var o = s.vOrigPos - s.Location; o.Z = 0f;
                var vVectToDest = s.Location + (1f - fMoveFactor) * o * (float)Math.Cos(fMoveFactor * s.numWinchOscillations * 6.28f);
                vVectToDest.Z = s.vOrigPos.Z + fMoveFactor * (vDestLoc.Z - s.vOrigPos.Z);
                if (vDirToPawn.Size() > s.fApexHeight)
                {
                    c.SetLocation(vVectToDest);
                    c.SetPhysics(EPhysics.PHYS_None);
                }
            }

            public override void EndState(Actor a) => ((RetractumTarget)a).spellCaster?.SetPhysics(EPhysics.PHYS_Falling);
        }

        public partial class StatePrePullAndDrop
        {
            public override void BeginState(Actor a) => Hero((RetractumTarget)a)?.DoPreRetractum(a);
            public override void OnEvent(KWPawn self, Name EventName)
            {
                if (EventName == "CasterFinishedPrep") self.GotoState("StatePullAndDrop");
            }
        }

        public partial class StatePullAndDrop
        {
            public override void BeginState(Actor a)
            {
                var s = (RetractumTarget)a;
                var c = s.spellCaster;
                Hero(s)?.DoRetractum(s);
                c.SetPhysics(EPhysics.PHYS_Falling);
                c.Velocity.Z += 10f;
                c.ConstantAcceleration = new Vector(0f, 0f, 1f) * s.fPullAcceleration;
                s.SetOwner(c);
                s.GetAccelTime();
                if (s.fTimeToAccelerate < s.fTimeToAccelerateHoriz / 2f) s.fTimeToAccelerate = s.fTimeToAccelerateHoriz;
                s.bUseVertAccel = true;
                s.GetLateralAccel();
                s.vOrigPos = c.Location;
                s.timeSinceRemind = 0f;
                s.Dampening *= 3f;
                s.fTimeSoFar = 0f;
                s.bReachedApex = false;
                s.bReachedDest = false;
                s.bStillAccel = true;
            }

            public override void EndState(Actor a)
            {
                var s = (RetractumTarget)a;
                s.Dampening *= 0.33f;
                if (s.spellCaster != null) s.spellCaster.ConstantAcceleration = Vector.Zero;
            }

            /// <summary>StatePullAndDrop.AdjustApexHeight: the target offset is the cord's end below the target.</summary>
            public override void AdjustApexHeight(RetractumTarget s, Actor Target)
            {
                var c = s.spellCaster;
                s.fAdjustedApexHeight = s.fApexHeight;
                s.vAdjustedTargetOffset = s.vTargetOffset + new Vector(0f, 0f, -s.fCordLength);
                if (Target.Location.Z + s.vAdjustedTargetOffset.Z - c.Location.Z > s.fApexHeight)
                    s.fAdjustedApexHeight = Target.Location.Z + s.vAdjustedTargetOffset.Z / 2f - c.Location.Z + c.CollisionHeight / 2f;
                else if (Target.Location.Z - c.Location.Z <= c.CollisionHeight / 2f)
                    s.fAdjustedApexHeight = Math.Max(c.CollisionHeight / 2f, s.fAdjustedApexHeight);
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var s = (RetractumTarget)a;
                var c = s.spellCaster;
                if (c == null) return;
                s.fTimeSoFar += DeltaTime;
                var vTargetDir = Normal(s.Location - c.Location);
                if (s.fTimeSoFar + DeltaTime >= s.fTimeToTarget + s.fTimeToAccelerate)
                {
                    if (!s.bReachedDest)
                    {
                        s.bReachedDest = true;
                        Hero(s)?.PlayRetractumHangLand();
                    }
                }
                else if (s.fTimeSoFar + DeltaTime >= s.fTimeToAccelerate + s.fTimeToApex && !s.bReachedApex)
                {
                    Hero(s)?.PlayRetractumApex();
                    s.bReachedApex = true;
                }
                else if (s.fTimeSoFar <= s.fTimeToAccelerate && !s.bReachedApex)
                {
                    c.ConstantAcceleration = new Vector(0f, 0f, 1f) * s.fPullAcceleration;
                    c.Velocity += s.fLateralAccelFactor * vTargetDir * DeltaTime;
                }
                else if (s.fTimeSoFar > s.fTimeToAccelerate)
                {
                    c.ConstantAcceleration = Vector.Zero;
                    if (s.bStillAccel)
                    {
                        c.Velocity = TrajectoryByTime(c, c.Location, s.Target.Location + s.vAdjustedTargetOffset, s.fTimeToTarget + s.fTimeToAccelerate - s.fTimeSoFar);
                        s.bStillAccel = false;
                    }
                }
                if ((s.Location - c.Location).Size() > s.fCordLength && s.bReachedDest && Vector.Dot(vTargetDir, c.Velocity) < 0f)
                {
                    var vOldVelocity = c.Velocity;
                    float along = Vector.Dot(vTargetDir, c.Velocity);
                    var vAddVelocity = -vTargetDir * along;
                    vAddVelocity.Z *= 1.5f;
                    c.Velocity += vAddVelocity;
                    if (c.Velocity.Size() > vOldVelocity.Size()) c.Velocity = Vector.Zero;
                    if (!s.bAllowSlowDrop && (s.Location - c.Location).Size() >= s.fCordLength)
                    {
                        var endOfLeash = s.Location - vTargetDir * s.fCordLength;
                        float fDistance = (endOfLeash - c.Location).Size();
                        c.MoveSmooth(Math.Min(fDistance, 5f * DeltaTime * fDistance) * vTargetDir);
                    }
                }
                if (s.bReachedDest)
                {
                    var vFalloff = 1000f * DeltaTime * new Vector(c.Velocity.X * s.Dampening.X, c.Velocity.Y * s.Dampening.Y, c.Velocity.Z * s.Dampening.Z);
                    if (s.bAllowSlowDrop && Math.Abs(c.Velocity.Z) < s.fMinimumZVelocity) vFalloff.Z = 0f;
                    c.Velocity -= vFalloff;
                }
            }

            static readonly string[] _labels = { "Begin", "Remind" };
            public override string[] Labels => _labels;

            /// <summary>StatePullAndDrop code: every 0.1 s, hanging longer than timeToRemind → RemindToLetGo (Ron's and
            /// Lupin's reminder lines: dialogue delivery is ported for cut scenes only here — the reminder waits 3 s).</summary>
            public override int Code(Actor a, int pc)
            {
                var s = (RetractumTarget)a;
                switch (pc)
                {
                    case 0:
                        if (s.bReachedDest && s.timeToRemind > 0f)
                        {
                            s.timeSinceRemind += 0.1f;
                            if (s.timeSinceRemind > s.timeToRemind && s.spellCaster is Ron ron && ron.bDoRemindForCRHang) { s.RemindToLetGo(); return Stop; }
                        }
                        s.Sleep(0.1f);
                        return 0;
                    case 1:
                        s.Sleep(3f);
                        return 0;
                }
                return Stop;
            }
        }
    }

    public partial class HPHeroPawn
    {
        /// <summary>HPHeroPawn.DoPreRetractum: the target; StateRetractum at 'prepare'.</summary>
        public virtual void Global_DoPreRetractum(Actor Other)
        {
            RetTarget = Other;
            GotoState("StateRetractum", "prepare");
        }

        /// <summary>HPHeroPawn.DoRetractum (outside StateRetractum): StopCasting.</summary>
        public virtual void Global_DoRetractum(RetractumTarget Other) => StopCasting();

        public virtual void Global_PlayRetractumFlyUp() { }
        public virtual void Global_PlayRetractumApex() { }
        public virtual void Global_PlayRetractumFall() { }
        public virtual void Global_PlayRetractumHangLand() { }
        public virtual void Global_PlayRetractumHang() { }

        /// <summary>Actor.OnEvent of the retractum target (a RetractumTarget pawn or a SpellTrigger).</summary>
        static void TargetEvent(Actor t, Name ev)
        {
            if (t is KWPawn k) k.OnEvent(ev);
            else if (t is SpellTrigger st) st.OnEvent(ev);
        }

        public partial class Mounting
        {
            public override void DoPreRetractum(HPHeroPawn self, Actor Other) { }
        }

        public partial class StateRetractum
        {
            public override void BeginState(Actor a)
            {
                var self = (HPHeroPawn)a;
                self.RetractumAnimChannel = 1;
                self.LastState = self.Controller != null ? self.Controller.GetStateName() : default;
                self.AirStillAnim = default;
                self.blendOutCast(0.75f);
                self.bFallingAutoDecel2d = false;
            }

            public override void DoRetractum(HPHeroPawn self, RetractumTarget Other)
            {
                self.RetTarget = Other;
                self.LastState = self.GetStateName();
                self.GotoState("StateRetractum", "Launch");
            }

            public override void ModifyVelocity(KWPawn self, float DeltaTime, Vector OldVelocity) { }
            public override void PlayJump(KWPawn self) { }
            public override bool canCast(HPCharacter self) => false;
            public override bool CanCastAim(HPCharacter self) => false;

            public override void Fire(KWPawn self, float f)
            {
                if (((HPHeroPawn)self).RetTarget is RetractumTarget) self.OnEvent("Release");
            }

            public override bool DoJump(KWPawn self, bool bUpdating)
            {
                if (self.Physics != EPhysics.PHYS_Falling) return false;
                if (((HPHeroPawn)self).RetTarget is RetractumTarget)
                {
                    self.OnEvent("Release");
                    self.PlayFalling();
                }
                return true;
            }

            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (HPHeroPawn)a;
                self.OnEvent("Release");
                self.Global_Landed(HitNormal);
            }

            public override void EndState(Actor a)
            {
                var self = (HPHeroPawn)a;
                self.AirControl = new HPHeroPawn().AirControl;
                self.AirStillAnim = new HPHeroPawn().AirStillAnim;
                var target = self.RetTarget;
                self.RetTarget = null;
                if (target is RetractumTarget anchor)
                {
                    if (anchor.spellCaster == self) anchor.Release();
                }
                else if (target != null) TargetEvent(target, "Release");
                var pc = self.Controller is PlayerController ? self.Controller : Hp3Game.GetHeroController(self.XLevel);
                pc?.GotoState("PlayerWalking");
                self.bFallingAutoDecel2d = self.bDoFallingAutoDecel2d;
                // FB1126 T22: the retractum channel (1) blends out unless falling (AnimBlendToAlpha(1, 0, 0.3)).
                if (self.Physics != EPhysics.PHYS_Falling) self.Ue2BlendToAlphaChannel1(0f, 0.3f);
                self.Wand?.StopLastSpell();
            }

            public override void OnEvent(KWPawn self, Name EventName)
            {
                if (EventName == "Release") self.GotoState("");
            }

            public override void StopCasting(HPCharacter self)
            {
                self.Global_StopCasting();
                self.OnEvent("Release");
            }

            public override void Tick(Actor a, float DeltaTime) => ((HPHeroPawn)a).Global_Tick(DeltaTime);

            public override void PlayFalling(KWPawn self)
            {
                var h = (HPHeroPawn)self;
                h.Ue2SetBlendAlphaChannel1(1f);
                if (!h.AirStillAnim.IsNone) h.Ue2PlayAnimChannel1(h.AirStillAnim, h.RetractumFlyUpAnimRate, true);
            }

            /// <summary>PlayRetractumFlyUp: the fly-up loop on channel 1; a RetractumTarget's emote line; the fly sound
            /// (FB1126 T22: the sounds were not ported).</summary>
            public override void PlayRetractumFlyUp(HPHeroPawn self)
            {
                self.Ue2PlayAnimChannel1(self.RetractumFlyUpAnim, 1f, true);
                if (self.RetTarget is RetractumTarget) self.DeliverRandomDialog(self.CoopSpellVoiceLines(self.RetractumSounds_Emote_String), true);
                self.PlaySound(new ObjRef("SoundEffects.Magic.spell_carpe_fly"), SoundSlot.None);
            }
            public override void PlayRetractumApex(HPHeroPawn self) => self.GotoState(self.GetStateName(), "Apex");
            public override void PlayRetractumFall(HPHeroPawn self) => self.Ue2PlayAnimChannel1(self.RetractumFallAnim, self.RetractumFallAnimRate, true);
            public override void PlayRetractumHangLand(HPHeroPawn self) => self.GotoState(self.GetStateName(), "Land");
            public override void PlayRetractumHang(HPHeroPawn self) => self.Ue2PlayAnimChannel1(self.RetractumHangAnim, self.RetractumHangAnimRate, true);
            public override bool SaveOnTouchingSavePoint(KWPawn self) => false;

            static readonly string[] _labels = { "Begin", "prepare", "Launch", "Apex", "Land" };
            public override string[] Labels => _labels;

            /// <summary>StateRetractum code: prepare — (controller to StateRetractum: see the file note) on the ground: face
            /// the target, the fly-prep animation (a RetractumTarget) or the pull animation for fTimeToTrigger (a
            /// SpellTrigger), then 'CasterFinishedPrep' to the target (a SpellTrigger: release); in the air at once.
            /// Launch: fly-up animation. Apex: apex then fall animation. Land: land then hang animation.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (HPHeroPawn)a;
                switch (pc)
                {
                    case 0: return Stop;
                    case 1:
                        if (self.RetTarget == null) return Stop;
                        if (self.Physics != EPhysics.PHYS_Falling)
                        {
                            self.Controller?.SetRotation((self.RetTarget.Location - self.Location).Rotation());
                            self.Ue2BlendToAlphaChannel1(1f, 0.2f);   // AnimBlendToAlpha(RetractumAnimChannel, 1, 0.2)
                            if (self.RetTarget is RetractumTarget)
                            {
                                self.Ue2PlayAnimChannel1(self.RetractumFlyPrepAnim, self.RetractumFlyPrepAnimRate, false);
                                goto case 110;   // FinishAnim(RetractumAnimChannel)
                            }
                            if (self.RetTarget is SpellTrigger st)
                            {
                                float t = st.fTimeToTrigger > 0f ? st.fTimeToTrigger : 1f;
                                self.Ue2PlayAnimChannel1(self.RetractumPullAnim, 15f / 30f / t, false);
                                self.Sleep(t);
                                return 100;
                            }
                            return 100;
                        }
                        TargetEvent(self.RetTarget, "CasterFinishedPrep");
                        return 2;
                    case 110:   // FinishAnim(1), polled every 0.01 s
                        if (!self.Chan1Ended) { self.Sleep(0.01f); return 110; }
                        goto case 100;
                    case 100:
                        if (self.RetTarget == null) return Stop;
                        TargetEvent(self.RetTarget, "CasterFinishedPrep");
                        if (self.RetTarget is SpellTrigger) self.OnEvent("Release");
                        return Stop;
                    case 2:
                        self.PlayRetractumFlyUp();
                        return Stop;
                    case 3:
                        self.Ue2PlayAnimChannel1(self.RetractumApexAnim, self.RetractumApexAnimRate, false);
                        goto case 101;
                    case 101:   // FinishAnim(1), polled
                        if (!self.Chan1Ended) { self.Sleep(0.01f); return 101; }
                        self.Ue2PlayAnimChannel1(self.RetractumFallAnim, self.RetractumFallAnimRate, true);
                        return Stop;
                    case 4:
                        self.Ue2PlayAnimChannel1(self.RetractumLandHangAnim, self.RetractumLandHangAnimRate, false);
                        goto case 102;
                    case 102:   // FinishAnim(1), polled
                        if (!self.Chan1Ended) { self.Sleep(0.01f); return 102; }
                        self.Ue2PlayAnimChannel1(self.RetractumHangAnim, self.RetractumHangAnimRate, true);
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class SpellTrigger
    {
        public partial class StateRetractum
        {
            /// <summary>SpellTrigger.StateRetractum.OnEvent: the caster is ready — bTriggerAfterTime activates now; the
            /// spell goes and the caster is released.</summary>
            public override void OnEvent(SpellTrigger self, Name Event)
            {
                if (Event != "CasterFinishedPrep") return;
                if (self.bTriggerAfterTime) self.ActivateBase(self.TriggerOther, self.TriggerInst);
                self.TriggerOther?.Destroy();
                (self.TriggerInst as KWPawn)?.OnEvent("Release");
            }
        }
    }
}
