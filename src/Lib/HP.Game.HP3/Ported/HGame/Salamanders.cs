using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

// hp3content10 (H3.19): the Glacius challenge's fire salamanders — HGame.Salamander (work/hp3/src/HGame/Salamander.uc:
// hatched out of its fire pit (Spawning), patrols a circle round the pit, advances on the hero weaving, spits fire
// (SalamAttackSpell) or claws; Glacius freezes it (stateFrozen, fTimeFrozen), Rictusempra breaks the frozen salamander
// (Break: it is gone), else it thaws), HGame.SalamanderBase (the fire pit: Burning respawns its salamanders through a
// SalamRespawnSpell after fTimeForRespawnSpellToSpawn; Glacius puts the fire out (Shutdown: EventToSendOnFireDestroy);
// with the fire out and no salamander left: EventToSendOnFinalDestroy and the pit goes), HGame.SalamRespawnSpell,
// HGame.ProjectileSpell (the base of the salamander's spit and the respawn spell).
//
// Not the original (labelled):
//  * Presentation not modelled: the fades (FadeActorDelegate: the hatch fade-in, the blue frozen tint, SetOpacity(0) at
//    PreBeginPlay), the body emitters' bone attachment (SalamanderBodyFire/Frost/Break are spawned, based and killed as
//    actors; their particles are the presentation's), AnimBlendToAlpha on the action/default channels (main channel only,
//    see Creatures.cs), the fire pit emitter's Freeze/Clear (the emitter is spawned and killed; frozen/cleared are not
//    drawn). Sounds play through PlaySound (presentation).
namespace HP.Game.HP3.HGame
{
    public partial class ProjectileSpell
    {
        /// <summary>ProjectileSpell.Launch: collision and world collision on, StateProjectile.</summary>
        public override void Launch()
        {
            SetCollision(true, false, false);
            bCollideWorld = true;
            GotoState("StateProjectile");
        }

        /// <summary>ProjectileSpell.OnSpellHitHPawn: the pawn handles the spell.</summary>
        public override bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation) => aHit.HandleSpell(this, vHitLocation, spellCaster);

        /// <summary>ProjectileSpell.OnSpellHitWall: rests on the wall (StateOnWall), not destroyed.</summary>
        public override bool OnSpellHitWall(Actor aWall, Vector HitNormal)
        {
            GotoState("StateOnWall");
            return false;
        }

        /// <summary>ProjectileSpell.SetTrajToHit: launched on a ballistic path reaching <paramref name="Other"/> in
        /// fTimeToTake (else fTimeToHitTarget).</summary>
        public virtual void SetTrajToHit(Actor Other, float fTimeToTake = 0f)
        {
            Launch();
            if (fTimeToTake <= 0f) fTimeToTake = fTimeToHitTarget;
            Velocity = ComputeTrajectoryByTime(Location, Other.Location, fTimeToTake);
        }

        /// <summary>ProjectileSpell.SetTrajToHitLoc: as SetTrajToHit to a point.</summary>
        public virtual void SetTrajToHitLoc(Vector TargetLoc, float fTimeToTake = 0f)
        {
            Launch();
            if (fTimeToTake <= 0f) fTimeToTake = fTimeToHitTarget;
            Velocity = ComputeTrajectoryByTime(Location, TargetLoc, fTimeToTake);
        }

        /// <summary>ProjectileSpell.Tick: Super (baseSpell's); the life time runs out → shut down and destroyed.</summary>
        public override void Global_Tick(float Delta)
        {
            base.Global_Tick(Delta);
            if ((SpellLifeTime -= Delta) < 0f)
            {
                OnSpellShutdown();
                Destroy();
            }
        }

        /// <summary>ProjectileSpell.Destroyed: Super; the charge/fly/hit-wall effects killed.</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            fxChargeParticleEffect?.Kill();
            fxFlyParticleEffect?.Kill();
            fxHitWallParticleEffect?.Kill();
        }

        public partial class StateProjectile
        {
            /// <summary>StateProjectile.BeginState: falling, world collision, the charge effect killed, the fly effect, the
            /// cast sound.</summary>
            public override void BeginState(Actor a)
            {
                var self = (ProjectileSpell)a;
                self.SetPhysics(EPhysics.PHYS_Falling);
                self.bCollideWorld = true;
                self.fxChargeParticleEffect?.Kill();
                if (self.fxFlyParticleEffect == null && self.fxFlyParticleEffectClass != null)
                {
                    self.fxFlyParticleEffect = self.SpawnFx(self.fxFlyParticleEffectClass) as SpellFlyEmitter;
                    self.fxFlyParticleEffect?.DoSetup(self);
                }
                self.PlaySound(self.CastSound, SoundSlot.None, 1.5f);
            }

            /// <summary>StateProjectile.Tick: Super (the global Tick: life time), the life time again; landed with
            /// bDestroyOnHitFloor → destroyed.</summary>
            public override void Tick(Actor a, float Delta)
            {
                var self = (ProjectileSpell)a;
                self.Global_Tick(Delta);
                if (self.bDeleteMe) return;
                if ((self.SpellLifeTime -= Delta) < 0f)
                {
                    self.OnSpellShutdown();
                    self.Destroy();
                    return;
                }
                if (self.Physics != EPhysics.PHYS_Falling && self.bDestroyOnHitFloor)
                {
                    self.OnSpellShutdown();
                    self.Destroy();
                }
            }
        }

        public partial class StateOnWall
        {
            public override void Tick(Actor a, float Delta)
            {
                var self = (ProjectileSpell)a;
                self.Global_Tick(Delta);
                if (self.bDeleteMe) return;
                if ((self.SpellLifeTime -= Delta) < 0f)
                {
                    self.OnSpellShutdown();
                    self.Destroy();
                }
            }
        }
    }

    public partial class SalamRespawnSpell
    {
        /// <summary>SalamRespawnSpell.RespawnMander: a new salamander at the spell (the pit's collision off meanwhile),
        /// added to the pit and triggered (it hatches into DefaultState); the spell goes.</summary>
        public virtual void RespawnMander()
        {
            BaseThatCastMe.SetCollision(false, false, false);
            var newSal = FancySpawn(typeof(Salamander)) as Salamander;
            BaseThatCastMe.AddMander(newSal);
            newSal?.Trigger(this, null);
            BaseThatCastMe.SetCollision(true, true, true);
            Destroy();
        }

        /// <summary>SalamRespawnSpell.Destroyed: Super; the pit's spell link cleared.</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            if (BaseThatCastMe != null) BaseThatCastMe.spell = null;
        }

        public new partial class StateProjectile
        {
            public override void Tick(Actor a, float dtime)
            {
                var self = (SalamRespawnSpell)a;
                self.Global_Tick(dtime);   // Super(ProjectileSpell).Tick
                if (self.bDeleteMe) return;
                self.fTimeSoFar += dtime;
                if (self.fTimeSoFar > self.fTimeBeforeRespawn) self.RespawnMander();
            }
        }
    }

    public partial class SalamanderBase
    {
        /// <summary>SalamanderBase.PreBeginPlay: the fire emitter (frozen: not drawn, see the file note).</summary>
        public override void Global_PreBeginPlay()
        {
            BurningParticleFX = Spawn(BurningParticleFXClass, this) as SalamanderBaseFire;
        }

        public virtual void Global_Respawn() { }
        public virtual void Global_RespawnMander() { }
        public virtual void Global_Thaw() { }

        /// <summary>SalamanderBase.AddMander: listed (a new one counts toward listLength); its home base is this pit.</summary>
        public virtual void AddMander(Salamander toAdd, bool isNew = false)
        {
            if (isNew) listLength++;
            myManders.Add(toAdd);
            if (toAdd != null) toAdd.HomeBase = this;
        }

        /// <summary>SalamanderBase.RemoveMander: every entry of it removed (the script's loop skips the entry after a
        /// removed one: kept).</summary>
        public virtual void RemoveMander(Salamander toTake)
        {
            for (int i = 0; i < myManders.Count; i++)
                if (toTake == myManders[i]) myManders.RemoveAt(i);
        }

        public override void Global_Destroyed()
        {
            BurningParticleFX?.Kill();
        }

        int LiveMandersOrNull(int i) => i < myManders.Count ? 1 : 0;

        public partial class Burning
        {
            /// <summary>Burning.BeginState: the fire on, Glacius-vulnerable, the burning sound; collides again.</summary>
            public override void BeginState(Actor a)
            {
                var self = (SalamanderBase)a;
                self.vulnerableToClass = typeof(GlaciusSpell);   // Default.vulnerableToClass
                self.fTimeSoFar = 0f;
                self.AmbientSound = self.BurningSound;
                self.SetCollision(true, true, true);
            }

            /// <summary>Burning.OnHandleSpell: a Glacius it reacts to puts the fire out (Shutdown).</summary>
            public override bool OnHandleSpell(HPPawn s, baseSpell spell, Vector vHitLocation, Pawn castedBy)
            {
                var self = (SalamanderBase)s;
                if (self.Global_OnHandleSpell(spell, vHitLocation, castedBy))
                {
                    self.GotoState("Shutdown");
                    return true;
                }
                return false;
            }

            /// <summary>Burning.Tick: a salamander missing and no respawn spell (or the spell gone) → a respawn spell
            /// (fTimeBeforeRespawnMander × 0.8–1.2, its life the wait + fTimeForRespawnSpellToSpawn + 0.2); after
            /// fTimeForRespawnSpellToSpawn the salamander hatches.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (SalamanderBase)a;
                self.fTimeSoFar += dtime;
                if ((self.myManders.Count < self.listLength && self.spell == null) || (self.spell != null && self.spell.bDeleteMe))
                {
                    self.spell = self.SpawnSpell(typeof(SalamRespawnSpell), null) as SalamRespawnSpell;
                    if (self.spell != null)
                    {
                        self.spell.fTimeBeforeRespawn = self.fTimeBeforeRespawnMander * self.RandRange(0.8f, 1.2f);
                        self.spell.SpellLifeTime = self.spell.fTimeBeforeRespawn + self.fTimeForRespawnSpellToSpawn + 0.2f;
                        self.spell.BaseThatCastMe = self;
                    }
                    self.fTimeSoFar = 0f;
                }
                if (self.spell != null && self.fTimeSoFar >= self.fTimeForRespawnSpellToSpawn)
                {
                    self.RespawnMander();
                    self.fTimeSoFar = 0f;
                }
            }

            /// <summary>Burning.EndState: a respawn spell not in flight is destroyed; the burning sound off.</summary>
            public override void EndState(Actor a)
            {
                var self = (SalamanderBase)a;
                if (self.spell != null && self.spell.Physics != EPhysics.PHYS_Falling) self.spell.Destroy();
                self.AmbientSound = ObjRef.None;
            }

            public override void RespawnMander(SalamanderBase self) => self.spell?.RespawnMander();
        }

        public partial class Frozen
        {
            public override void BeginState(Actor a)
            {
                var self = (SalamanderBase)a;
                self.vulnerableToClass = typeof(RictusempraSpell_Combat);
                self.fTimeSoFar = 0f;
                self.SetCollision(false, false, false);
                self.PlayFX(default, self.FreezingSounds);
            }

            public override void Thaw(SalamanderBase self) => self.GotoState("Burning");

            public override bool OnHandleSpell(HPPawn s, baseSpell spell, Vector vHitLocation, Pawn castedBy)
            {
                var self = (SalamanderBase)s;
                if (self.Global_OnHandleSpell(spell, vHitLocation, castedBy))
                {
                    self.GotoState("Shutdown");
                    return true;
                }
                return false;
            }

            public override void Tick(Actor a, float dtime)
            {
                var self = (SalamanderBase)a;
                self.fTimeSoFar += dtime;
                if (self.fTimeSoFar >= self.fTimeToStayFrozen) self.Thaw();
            }
        }

        public partial class Shutdown
        {
            /// <summary>Shutdown.BeginState: the fire cleared, the freezing sound, no longer a spell target, no collision;
            /// EventToSendOnFireDestroy.</summary>
            public override void BeginState(Actor a)
            {
                var self = (SalamanderBase)a;
                self.BurningParticleFX?.Kill();   // Clear(): see the file note
                self.PlayFX(default, self.FreezingSounds);
                self.bProjTarget = false;
                self.fTimeSoFar = 0f;
                self.SetCollision(false, false, false);
                self.TriggerEvent(self.EventToSendOnFireDestroy, self, null);
            }

            public override void Respawn(SalamanderBase self)
            {
                self.bProjTarget = true;
                self.GotoState("Burning");
            }

            /// <summary>Shutdown.Tick: bRespawnSelf relights after fTimeBeforeRespawnSelf; while any salamander or the
            /// respawn spell is left it waits, else EventToSendOnFinalDestroy and the pit is destroyed.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (SalamanderBase)a;
                self.fTimeSoFar += dtime;
                if (self.bRespawnSelf && self.fTimeSoFar >= self.fTimeBeforeRespawnSelf) self.Respawn();
                for (int i = 0; i < self.listLength; i++)
                {
                    // myManders[i] past the end reads None
                    if (self.myManders.Count >= self.listLength || (i < self.myManders.Count && self.myManders[i] != null) || self.spell != null) return;
                }
                self.TriggerEvent(self.EventToSendOnFinalDestroy, self, null);
                self.Destroy();
            }
        }
    }

    public partial class Salamander
    {
        /// <summary>Salamander.PreBeginPlay: Super; invisible until it hatches (SetOpacity(0) and a fade: presentation).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
        }

        /// <summary>Salamander.PostBeginPlay: Super (Creatures'); the home pit by baseTag, which counts it.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (!baseTag.IsNone) HomeBase = AllActors<SalamanderBase>(baseTag).FirstOrDefault();
            HomeBase?.AddMander(this, true);
        }

        /// <summary>Salamander.Bump: Super; the player hero is burned (5).</summary>
        public override void Global_Bump(Actor Other)
        {
            base.Global_Bump(Other);
            if (Other != null && Other == Level.PlayerHeroActor) Other.TakeDamage(5, this, Location, Vector.Zero, "Burned");
        }

        Actor BodyFx(Type cls)
        {
            var fx = Spawn(cls, this);
            if (fx == null) return null;
            fx.SetBase(this);
            fx.SetPhysics(EPhysics.PHYS_None);
            fx.RelativeRotation = new Rotator(0, -16384, 16384);   // SetRelativeRotation
            fx.RelativeLocation = new Vector(0f, 0f, -20f);   // SetRelativeLocation
            return fx;
        }

        public virtual void CreateFlames() { myFire = BodyFx(typeof(SalamanderBodyFire)) as SalamanderBodyFire; }
        public virtual void DestroyFlames() { myFire?.Kill(); }
        public virtual void CreateFrost() { myFrost = BodyFx(typeof(SalamanderBodyFrost)) as SalamanderBodyFrost; }
        public virtual void DestroyFrost() { myFrost?.Kill(); }
        public virtual void CreateBreak() { myBreak = BodyFx(typeof(SalamanderBodyBreak)) as SalamanderBodyBreak; }
        public virtual void Destroybreak() { myBreak?.Kill(); }

        /// <summary>Salamander.Destroyed: Super; off its pit's list; the body effects killed.</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            HomeBase?.RemoveMander(this);
            DestroyFlames();
            DestroyFrost();
            Destroybreak();
        }

        /// <summary>Salamander.OnHandleSpell: a spell it reacts to (Glacius) makes the caster its enemy and freezes it.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (base.Global_OnHandleSpell(spell, vHitLocation, castedBy))
            {
                Enemy = castedBy;
                GotoState("stateFrozen");
                return true;
            }
            return false;
        }

        static readonly string[] _beginLabels = { "Begin" };

        public partial class Spawning
        {
            /// <summary>Spawning.BeginState: Super; not a spell target; grows from nothing (draw scale) and fades in; a
            /// 4 s timer; the body flames.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Salamander)a;
                self.Global_BeginState();
                self.vulnerableToClass = null;
                self.savedSizeScale = self.DrawScale;
                self.DrawScale = 0f;
                self.SetTimer(4f, false);
                self.CreateFlames();
            }

            public override void EndState(Actor a)
            {
                var self = (Salamander)a;
                self.Global_EndState();
                self.vulnerableToClass = typeof(GlaciusSpell);
            }

            /// <summary>Spawning.Trigger: hatch into DefaultState (instead of patrolling).</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => ((Salamander)a).DefaultStateName = "DefaultState";

            public override void Timer(Actor a) { var self = (Salamander)a; self.GotoState(self.DefaultStateName); }

            /// <summary>Spawning.Tick: Super (Creatures'), grows a quarter of its size a second.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (Salamander)a;
                self.CreaturesTick(dtime);
                self.DrawScale += dtime * 0.25f * self.savedSizeScale;
            }

            public override bool CanMove(Creatures self) => false;
            public override bool OnHandleSpell(HPPawn self, baseSpell spell, Vector vHitLocation, Pawn castedBy) => false;

            public override string[] Labels => _beginLabels;

            /// <summary>Begin: the regenerate animation, 1.25 s, the hatch animation, the default state.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Salamander)a;
                switch (pc)
                {
                    case 0:
                        self.PlayFX(self.PreRespawnAnim, self.PreRespawnSounds);
                        if (self.FinishPlayFX()) return 1;
                        goto case 1;
                    case 1:
                        self.Sleep(1.25f);
                        return 2;
                    case 2:
                        self.PlayFX(self.RespawnAnim, self.RespawnSounds);
                        if (self.FinishPlayFX()) return 3;
                        goto case 3;
                    case 3:
                        self.GotoState(self.DefaultStateName);
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class Patrolling
        {
            public override void BeginState(Actor a) => ((Salamander)a).SetWalking(true);

            public override void EndState(Actor a)
            {
                var self = (Salamander)a;
                self.SetWalking(false);
                self.DefaultStateName = "DefaultState";
            }

            public override bool ConstantlyUpdateGoal(Creatures self) => true;

            /// <summary>Patrolling.MakeDecision: Super (DefaultState's? none here: the global, empty), the patrol timer.</summary>
            public override void MakeDecision(Creatures self, float dtime)
            {
                self.Global_MakeDecision(dtime);
                ((Salamander)self).fTimeSinceStopPatrolling += dtime;
            }

            /// <summary>Patrolling.HandleStall: Super (the default state); the patrol direction turns round.</summary>
            public override bool HandleStall(Creatures self)
            {
                self.Global_HandleStall();
                var s = (Salamander)self;
                s.bClockwise = !s.bClockwise;
                return true;
            }

            /// <summary>Patrolling.PointOfTangent: a point ahead along the circle's tangent (at least four radii).</summary>
            public override Vector PointOfTangent(Salamander self, Vector centerOfCircle)
            {
                var d = centerOfCircle - self.Location;
                var vToCircle = new Vector(d.X, d.Y, 0f);
                var FacingDir = self.bClockwise ? Normal(Vector.Cross(vToCircle, new Vector(0f, 0f, 1f))) : Normal(Vector.Cross(vToCircle, new Vector(0f, 0f, -1f)));
                float distToTanPoint = Dot(vToCircle, FacingDir);
                if (distToTanPoint < self.CollisionRadius * 4f) distToTanPoint = self.CollisionRadius * 4f;
                return self.Location + FacingDir * distToTanPoint;
            }

            /// <summary>Patrolling.AlterGoalTarget: (paused patrols wait) the next point on the fPatrolRadius circle round
            /// the pit, on the floor.</summary>
            public override void AlterGoalTarget(Creatures c, ref Actor GoalTarget, ref Vector GoalPoint)
            {
                var self = (Salamander)c;
                if (self.HomeBase == null || (self.bPauseWhilePatrolling && self.fTimeSinceStopPatrolling < self.fAvgTimeBetweenPatrols * self.RandRange(0.5f, 1.5f))) return;
                self.fTimeSinceStopPatrolling = 0f;
                GoalPoint = self.PointOfTangent(self.HomeBase.Location);
                var t = GoalPoint - self.HomeBase.Location;
                var vCenterToTan = new Vector(t.X, t.Y, 0f);
                GoalPoint = self.HomeBase.Location + Normal(vCenterToTan) * self.fPatrolRadius;
                GoalPoint = self.FindSafeZ(GoalPoint);
            }

            public override void AlterTurnTo(Creatures c, ref Actor FocusTarget, ref Vector FocusPoint)
            {
                var self = (Salamander)c;
                if (!self.MoveLoc.IsZero())
                {
                    FocusTarget = null;
                    FocusPoint = self.MoveLoc;
                }
            }
        }

        public new partial class Advancing
        {
            /// <summary>Advancing.MakeDecision: Creatures' Advancing; now and then (1 %) a jump forward when it would land
            /// within 100 UU of its height.</summary>
            public override void MakeDecision(Creatures c, float dtime)
            {
                var self = (Salamander)c;
                self.CombatMove_MakeDecision(dtime);
                if (self.CanAttack(self.Enemy)) self.StartAttack(self.Enemy);
                if (self.FRand() < 0.01f && self.Physics == EPhysics.PHYS_Walking && self.bCanJump)
                {
                    float landingTime = 2f * self.JumpZ / self.PhysicsVolume.Gravity.Z;
                    var landingPoint = self.Location + self.Velocity * landingTime;
                    landingPoint = self.FindSafeZ(landingPoint);
                    if (Math.Abs(landingPoint.Z - self.Location.Z) < 100f) self.GotoState("Jump");
                }
            }

            public override void EndState(Actor a)
            {
                var self = (Salamander)a;
                self.Global_EndState();
                // AnimBlendToAlpha(DefaultAnimChannel, 0, 0): not modelled
            }

            /// <summary>Advancing.AlterMoveTarget: the move target becomes a point two GroundSpeeds' worth toward it,
            /// weaving sideways (sin of time, this salamander's phase and rate), on the floor.</summary>
            public override void AlterMoveTarget(Creatures c, ref Actor MoveTarget, ref Vector movePoint)
            {
                var self = (Salamander)c;
                float phaseShift = 1000f * self.myRandSeed;
                float rateMag = 5f * self.myRandSeed;
                float ampMag = 0.2f;
                if (MoveTarget != null)
                {
                    self.MoveLoc = MoveTarget.Location;
                    MoveTarget = null;
                }
                else self.MoveLoc = movePoint;
                movePoint = Vector.Zero;
                if (self.MoveLoc.IsZero()) return;
                GetAxes((self.MoveLoc - self.Location).Rotation(), out _, out var Y, out _);
                movePoint = self.Location + (Normal(self.MoveLoc - self.Location) + Y * (float)Math.Sin((self.Level.TimeSeconds + phaseShift) * rateMag)) * (self.GroundSpeed * 2f) * ampMag;
                movePoint = self.FindSafeZ(movePoint);
            }

            public override void AlterTurnTo(Creatures self, ref Actor Focus, ref Vector FocalPoint) => Focus = self.Enemy;
        }

        public partial class Jump
        {
            public override string[] Labels => _beginLabels;

            /// <summary>Begin: the take-off animation, 0.25 s, the landing animation, 0.3 s, back to Advancing.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Salamander)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(self.TakeoffStillAnim, 1.3f, 0f);
                        self.Sleep(0.25f);
                        return 1;
                    case 1:
                        self.PlayAnim(self.LandAnims[0], 1.2f, 0f);
                        self.Sleep(0.3f);
                        return 2;
                    case 2:
                        self.GotoState("Advancing");
                        return Stop;
                }
                return Stop;
            }
        }

        public new partial class Retreating
        {
            public override void BeginState(Actor a)
            {
                var self = (Salamander)a;
                self.Retreating_BeginState();   // Super(Creatures).BeginState: Creatures' Retreating
                self.SetWalking(true);
            }

            public override void EndState(Actor a)
            {
                var self = (Salamander)a;
                self.Global_EndState();
                self.SetWalking(false);
            }

            public override void AlterTurnTo(Creatures self, ref Actor FocusTarget, ref Vector FocusPoint)
            {
                if (self.Enemy != null)
                {
                    FocusTarget = self.Enemy;
                    FocusPoint = Vector.Zero;
                }
            }
        }

        public partial class stateFrozen
        {
            /// <summary>stateFrozen.BeginState: Super; the flames out, the frost on, Rictusempra (combat) breaks it; thaws
            /// after fTimeFrozen.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Salamander)a;
                self.Global_BeginState();
                self.DestroyFlames();
                self.CreateFrost();
                self.vulnerableToClass = typeof(RictusempraSpell_Combat);
                self.SetTimer(self.fTimeFrozen, false);
            }

            public override void EndState(Actor a)
            {
                var self = (Salamander)a;
                self.Global_EndState();
                self.CreateFlames();
                self.DestroyFrost();
            }

            public override void Timer(Actor a) => ((Salamander)a).GotoState("Thawing");

            public override void AlterTurnTo(Creatures c, ref Actor FocusTarget, ref Vector FocusPoint)
            {
                var self = (Salamander)c;
                if (!self.MoveLoc.IsZero())
                {
                    FocusTarget = null;
                    FocusPoint = self.Location + self.Rotation.Vector() * 1000f;
                }
            }

            public override bool CanMove(Creatures self) => false;
            public override bool CanAttack(Creatures self, Actor Enemy) => false;

            /// <summary>stateFrozen.OnHandleSpell: a spell it reacts to (Rictusempra) breaks it.</summary>
            public override bool OnHandleSpell(HPPawn s, baseSpell spell, Vector vHitLocation, Pawn castedBy)
            {
                var self = (Salamander)s;
                // Super.OnHandleSpell: HPCreatures' (the enemy; DefaultState), then Break
                if (self.HPCreaturesOnHandleSpell(spell, vHitLocation, castedBy))
                {
                    self.GotoState("Break");
                    return true;
                }
                return false;
            }

            public override string[] Labels => _beginLabels;
            public override int Code(Actor a, int pc)
            {
                var self = (Salamander)a;
                if (pc == 0) self.PlayFX(self.TakeHitAnim, self.TakeHitSounds);
                return Stop;
            }
        }

        public new partial class Attack
        {
            public override string[] Labels => _attackLabels;
            static readonly string[] _attackLabels = { "Begin", "Attack" };

            /// <summary>Begin: the spit animation, 0.6 s; Attack: DoAttack (a spit) on the target or TargetLost; PostAttack.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Salamander)a;
                switch (pc)
                {
                    case 0:
                        self.PlayFX(self.AttackAnim, self.AttackSounds);
                        self.Sleep(0.6f);
                        return 1;
                    case 1:
                        {
                            int fv = self.FrameVersion;
                            if (self.Target != null) self.DoAttack(self.Target);
                            else self.TargetLost();
                            if (self.FrameVersion != fv) return Stop;
                            self.GotoState("PostAttack");
                            return Stop;
                        }
                }
                return Stop;
            }
        }

        public partial class Thawing
        {
            public override void BeginState(Actor a)
            {
                var self = (Salamander)a;
                self.Global_BeginState();
                self.vulnerableToClass = typeof(GlaciusSpell);
                self.SetTimer(1f, false);
            }

            public override void EndState(Actor a) { }
            public override void Timer(Actor a) { var self = (Salamander)a; self.GotoState(self.DefaultStateName); }

            public override void AlterTurnTo(Creatures c, ref Actor FocusTarget, ref Vector FocusPoint)
            {
                var self = (Salamander)c;
                if (!self.MoveLoc.IsZero())
                {
                    FocusTarget = null;
                    FocusPoint = self.Location + self.Rotation.Vector() * 1000f;
                }
            }

            public override bool CanMove(Creatures self) => false;
            public override bool CanAttack(Creatures self, Actor Enemy) => false;
            public override int PlayThaw(Salamander self) => self.PlayFX(default, self.FlamingSounds);

            public override string[] Labels => _beginLabels;
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) ((Salamander)a).PlayThaw();
                return Stop;
            }
        }

        public partial class Break
        {
            /// <summary>Break.BeginState: off the pit's list; Super; hidden, no collision, the controller inactive; the
            /// body bursts (break effect); not a spell target; destroyed after 1 s.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Salamander)a;
                self.HomeBase?.RemoveMander(self);
                self.Global_BeginState();
                self.bHidden = true;
                self.SetCollision(false, false, false);
                self.Controller?.GotoState("Inactive");
                self.DestroyFlames();
                self.DestroyFrost();
                self.CreateBreak();
                self.vulnerableToClass = null;
                self.SetTimer(1f, false);
            }

            public override bool CanMove(Creatures self) => false;

            public override void Timer(Actor a)
            {
                var self = (Salamander)a;
                self.Destroybreak();
                self.Destroy();
            }

            public override string[] Labels => _beginLabels;
            public override int Code(Actor a, int pc)
            {
                var self = (Salamander)a;
                if (pc == 0) self.PlayFX(self.DyingAnim, self.DyingSounds);
                return Stop;
            }
        }
    }
}
