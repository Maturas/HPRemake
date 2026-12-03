using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;

namespace HP.Game.HP3.HGame
{
    public partial class firecrab
    {
        public int HitsToFlip;

        public override void Global_PostBeginPlay()
        {
            if (Controller is not FireCrabController) CreateKWAIController();
            SetMovementPhysics();
            fHighestZ = Location.Z;
            fTimeOnBack = TimeSpentDisabled;
            HitsToFlip = iNumHitsToBeat;
            LoopAnim("Idle", 1f, 0.5f);
        }

        public override void Global_Tick(float delta) => KWPawnTick(delta);
        public override void Global_Trigger(Actor other, Pawn instigator) => Controller?.Trigger(other, instigator);

        public override void Global_OnEvent(Name tag)
        {
            if (tag == "Destroy")
            {
                Destroy();
                return;
            }
            if (tag.IsNone) return;
            Enemy = AllActors<Actor>(tag).FirstOrDefault();
            if (Enemy != null) GotoState("StateCutSceneHack");
        }

        public override void Global_Destroyed()
        {
            if (Controller is FireCrabController controller) controller.Destroy();
            base.Global_Destroyed();
        }

        public override void Global_HitWall(Vector normal, Actor wall) => Controller?.NotifyHitWall(normal, wall);

        public virtual bool IsOnBack() =>
            FlipAnims.Contains(AnimSequence) || OnBackAnims.Contains(AnimSequence)
            || HitAnimsOnBack.Contains(AnimSequence) || LandAnimsOnBack.Contains(AnimSequence);

        // H3.12: firecrab.uc's animation helpers. The action channel is not modelled (the base channel plays them);
        // the sounds are played as the original (GetRandSound picks one).
        ObjRef RandSound(System.Collections.Generic.List<ObjRef> sounds) => sounds == null || sounds.Count == 0 ? ObjRef.None : sounds[Rand(sounds.Count)];

        /// <summary>firecrab.PlayPreAttack: PreAttackAnim at fPreAttackAnimRate, a pre-attack sound.</summary>
        public virtual int PlayPreAttack()
        {
            PlayAnim(PreAttackAnim, fPreAttackAnimRate, 0f);
            PlaySound(RandSound(PreAttackSounds), SoundSlot.None, RandRange(0.8f, 1.2f));
            return ActionAnimationChannel;
        }

        /// <summary>firecrab.PlayAttack: AttackAnim at fAttackAnimRate.</summary>
        public virtual int PlayAttack()
        {
            PlayAnim(AttackAnim, fAttackAnimRate, 0.2f);
            return ActionAnimationChannel;
        }

        /// <summary>firecrab.PlayRoar: 'roar' and a roar sound (SLOT_Talk, volume 0.6–1, radius 10000, pitch 0.8–1.2).</summary>
        public virtual int PlayRoar()
        {
            PlayAnim("roar", 1f, 0.05f);
            playRoarSound();
            return ActionAnimationChannel;
        }

        public virtual void playRoarSound() => PlaySound(RandSound(RoarSounds), SoundSlot.Talk, RandRange(0.6f, 1f), false, 10000f, RandRange(0.8f, 1.2f));

        internal void ShootAt(Actor target, float damage)
        {
            if (target == null || target.bDeleteMe || spellClass == null) return;
            var delta = target.Location - Location;
            var direction = new Vector(delta.X, delta.Y, 0f).SafeNormal();
            if (direction.SizeSquared() == 0f) return;
            SetRotation((-direction).Rotation());
            DesiredRotation = Rotation;
            var start = Location + direction * (CollisionRadius + 10f) + new Vector(0f, 0f, vSpellOffset.Z);
            var shot = Spawn(spellClass, this, SpawnLocation: start, SpawnRotation: delta.Rotation()) as FireCrabSpell;
            if (shot == null) return;
            shot.InitSpell(this, target);
            shot.Damage = damage;
            shot.Velocity = RetractumTarget.TrajectoryByTime(shot, start, target.Location, 0.55f);
            shot.Launch();
        }

        public partial class StateCutSceneHack
        {
            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            public override int Code(Actor actor, int pc)
            {
                var self = (firecrab)actor;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(self.PreAttackAnim, self.fPreAttackAnimRate, 0.1f);
                        self.Sleep(0.8f);
                        return 1;
                    case 1:
                        self.ShootAt(self.Enemy, 0);
                        self.PlayAnim(self.AttackAnim, self.fAttackAnimRate, 0.1f);
                        self.FinishAnim();
                        return 2;
                    default:
                        self.GotoState("StateIdle");
                        return Stop;
                }
            }

            public override void BeginState(Actor actor) { }
            public override void EndState(Actor actor) { }
        }
    }

    public partial class FireCrabController
    {
        public bool SavedAvoidLedges, SavedStopAtLedges, SavedPhysicsAnimUpdate;

        public override void Global_Possess(Pawn pawn)
        {
            base.Global_Possess(pawn);
            firecrab = pawn as firecrab;
        }

        public override void Init()
        {
            firecrab = Pawn as firecrab;
            Creature = firecrab;
        }

        public override void Global_Tick(float delta) { }

        public override void Global_Trigger(Actor other, Pawn instigator)
        {
            if (firecrab == null || IsInState("DoFlip")) return;
            Enemy = instigator as HPHeroPawn ?? Level.PlayerHeroActor;
            GotoState("stateMoveAround");
        }

        public override bool Global_OnHandleSpell(baseSpell spell, Vector hitLocation, Pawn caster)
        {
            if (firecrab == null || spell is not RictusempraSpell) return false;
            Enemy = caster ?? spell.spellCaster ?? Level.PlayerHeroActor;
            var delta = spell.vOrigTargetDir;
            if (new Vector(delta.X, delta.Y, 0f).SizeSquared() == 0f)
                delta = Enemy != null ? firecrab.Location - Enemy.Location : spell.Velocity;
            var direction = new Vector(delta.X, delta.Y, 0f).SafeNormal();
            if (direction.SizeSquared() == 0f) direction = firecrab.Rotation.Vector();
            bool onBack = IsInState("DoFlip");
            if (!onBack && --firecrab.iNumHitsToBeat > 0)
            {
                DoPopUp(direction);
                GotoState("stateHitBySpell");   // H3.12: the original's knock-back state (was an animation only)
                return true;
            }

            if (!onBack) GotoState("DoFlip");
            fTimeOnBackSoFar = 0f;
            bAlreadyBounced = false;
            firecrab.numHitWalls = 0;
            firecrab.flipSet = Vector.Dot(direction, firecrab.Rotation.Vector()) > 0f ? 1 : 0;
            var animation = onBack ? firecrab.HitAnimsOnBack : firecrab.FlipAnims;
            if (firecrab.flipSet < animation.Count)
                firecrab.PlayAnim(animation[firecrab.flipSet], firecrab.fFlipAnimRate, 0.1f);
            DoPopUp(direction);
            return true;
        }

        public virtual void DoPopUp(Vector direction)
        {
            vPopUpDirection = direction;
            firecrab.Acceleration = Vector.Zero;
            firecrab.SetPhysics(EPhysics.PHYS_Falling);
            firecrab.Velocity = direction * firecrab.fFlipPushForceXY + new Vector(0f, 0f, firecrab.fFlipPushForceZ);
        }

        public partial class StateIdle
        {
            public override void BeginState(Actor actor) { }
            public override void EndState(Actor actor) { }
            public override void Trigger(Actor actor, Actor other, Pawn instigator) =>
                ((FireCrabController)actor).Global_Trigger(other, instigator);
        }

        // ---------------------------------------------------------------------------------------------------------
        // H3.12: the patrol and volley states, ported from FireCrabController.uc (stateMoveAround, attackHero, throwing,
        // stateHitBySpell). Deviations, labelled:
        // * no navigation network in the simulation: FindPathToward is None, so a crab moving in goes straight at the hero
        //   (the original's "pointReachable && IsSafeDir || FindPathToward == None" branch);
        // * the action animation channel (ActionAnimationChannel 13) is not modelled: the action animations play on the
        //   base channel and the latent FinishAnim(channel) is a poll on the crab's animation (PawnAnimDone);
        // * the spawn point is Location + (vSpellOffset >> Rotation) (the decompile prints it without brackets);
        // * SeePlayer is not dispatched by the simulation (no sight events): crabs start on their Trigger;
        // * EnemyWentActive/Inactive (the hero's fight-radius bookkeeping, HPCharacter stub) are not called.
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>The latent FinishAnim(channel) of the controller's code: true once the crab's current one-shot
        /// animation <paramref name="seq"/> ended (or another one replaced it).</summary>
        internal bool PawnAnimDone(Name seq)
        {
            var crab = firecrab;
            if (crab == null || crab.bDeleteMe) return true;
            return crab.AnimSequence != seq || crab.bAnimFinished || crab.bAnimLoop || (crab.AnimRate == 0f && crab.TweenRate == 0f);
        }

        /// <summary>FireCrabController.IsSafeDir: no wall within two radii that way and floor under that point.</summary>
        public virtual bool IsSafeDir(Vector direction)
        {
            var P = Pawn;
            var newPoint = P.Location + direction.SafeNormal() * (2f * P.CollisionRadius);
            if (Trace(out _, out _, newPoint, P.Location, false) != null) return false;
            if (Trace(out _, out _, newPoint + new Vector(0f, 0f, -(P.CollisionHeight + 5f)), newPoint, false) == null) return false;
            return true;
        }

        /// <summary>FireCrabController.OnALedge: nothing under <paramref name="Loc"/> within CollisionHeight + 15.</summary>
        public virtual bool OnALedge(Vector Loc) => FastTrace(Loc + new Vector(0f, 0f, -firecrab.CollisionHeight - 15f), Loc);

        /// <summary>FireCrabController.SpawnSpell part of throwing (HPPawn.SpawnSpellEx): the crab's spell at
        /// <paramref name="loc"/>, owned and cast by the crab, aimed at <paramref name="target"/>, not launched yet.</summary>
        internal FireCrabSpell SpawnCrabSpell(Vector loc, Rotator rot, Actor target)
        {
            var crab = firecrab;
            if (crab?.spellClass == null) return null;
            var shot = crab.Spawn(crab.spellClass, crab, SpawnLocation: loc, SpawnRotation: rot) as FireCrabSpell;
            if (shot == null) return null;
            shot.InitSpell(crab, target);
            shot.SetPhysics(EPhysics.PHYS_None);
            shot.Velocity = Vector.Zero;
            return shot;
        }

        public partial class stateMoveAround
        {
            /// <summary>stateMoveAround.BeginState: the walking sound, the attack timer, physics animation back on.</summary>
            public override void BeginState(Actor actor)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                if (crab == null) return;
                crab.AmbientSound = crab.WalkingSound;
                self.TimeUntilNextAttack = crab.TimeBetweenAttacks;
                crab.bPhysicsAnimUpdate = Hp3Game.Defaults<Pawn>(crab.GetType()).bPhysicsAnimUpdate;
            }

            public override void Tick(Actor actor, float dtime)
            {
                var self = (FireCrabController)actor;
                self.Global_Tick(dtime);
                self.TimeUntilNextAttack -= dtime;
            }

            public override Pawn FindTarget(FireCrabController self) => self.Level.PlayerHeroActor;

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>stateMoveAround: every 0–0.2 s, with the attack timer run out — attack in range, else turn to the
            /// hero, strafe off his line of fire and walk at him; otherwise turn to him, strafe away from where he faces
            /// and back off when he is in range and sees the crab.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                var P = self.Pawn;
                if (crab == null || P == null || crab.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:   // Begin:
                        self.Sleep(self.FRand() * 2f * crab.myRandSeed);
                        return 1;
                    case 1:
                        self.Enemy = self.FindTarget();
                        if (self.Enemy == null) { self.Sleep(0.2f); return 0; }
                        self.vTargetDir = self.Enemy.Location - P.Location;
                        self.vRotDir = P.Rotation.Vector();
                        if (self.TimeUntilNextAttack < 0f)
                        {
                            if (self.vTargetDir.Size() < crab.fAttackRange) { self.GotoState("attackHero"); return Stop; }
                            if (crab.bCanStrafeToAttack) { self.TurnToActor(self.Enemy); self.FinishRotation(); return 2; }
                            goto case 4;
                        }
                        self.TurnToActor(self.Enemy);
                        self.FinishRotation();
                        return 3;
                    case 2:   // close in to attack
                    {
                        P.Acceleration = P.Acceleration * new Vector(0f, 0f, 1f);
                        self.vTemp = (self.vTargetDir * new Vector(1f, 1f, 0f)).SafeNormal();
                        self.vTemp2 = Vector.Cross(self.vTemp, self.vRotDir);
                        if (Vector.Dot(self.vTargetDir, self.vRotDir) < MathF.Cos(self.AttackLOSAngle * (3.14f / 360f)))
                        {
                            self.vMoveDir = -Vector.Cross(self.vTemp, new Vector(0f, 0f, 0.5f - self.FRand()));
                            if (self.vTemp2.Z > 0f || !self.IsSafeDir(self.vMoveDir))
                            {
                                if (!self.IsSafeDir(-self.vMoveDir)) self.vMoveDir = Vector.Zero;
                                else self.vMoveDir = -self.vMoveDir;
                            }
                            P.Acceleration += self.vMoveDir * P.AccelRate;
                        }
                        // No navigation network: FindPathToward is None, so straight at the hero (see the class note).
                        if (crab.bMoveAround) P.Acceleration += self.vTargetDir.SafeNormal() * P.AccelRate;
                        goto case 4;
                    }
                    case 3:   // keep away while the attack timer runs
                    {
                        P.Acceleration = P.Acceleration * new Vector(0f, 0f, 1f);
                        var E = self.Enemy;
                        if (crab.bCanStrafeToAvoid)
                        {
                            self.vTemp = ((P.Location - E.Location) * new Vector(1f, 1f, 0f)).SafeNormal();
                            self.vTemp2 = Vector.Cross(E.Rotation.Vector(), self.vTemp);
                            self.vMoveDir = -Vector.Cross(self.vTemp, new Vector(0f, 0f, 0.5f - self.FRand()));
                            if (self.vTemp2.Z < 0f) self.vMoveDir = -self.vMoveDir;
                            if (!self.IsSafeDir(self.vMoveDir)) self.vMoveDir = Vector.Zero;
                            P.Acceleration += self.vMoveDir * P.AccelRate;
                        }
                        if (crab.bMoveAround && (E.Location - P.Location).Size() < crab.fAttackRange && P.PlayerCanSeeMe())
                        {
                            if (self.IsSafeDir(P.Location - E.Location))
                                P.Acceleration += (P.Location - E.Location).SafeNormal() * P.AccelRate;
                        }
                        goto case 4;
                    }
                    case 4:
                        self.Sleep(0.2f * self.FRand());
                        return 5;
                    default:
                        if (self.Enemy != null) self.vLastEnemyLocation = self.Enemy.Location;
                        return 0;   // goto 'Begin'
                }
            }
        }

        public partial class attackHero
        {
            static readonly string[] labels = { "Begin", "Wait" };
            public override string[] Labels => labels;

            /// <summary>attackHero: stop; with bPlayRoar turn to the hero at the attack rotation rate and roar; then
            /// 'throwing'.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                var P = self.Pawn;
                if (crab == null || P == null || crab.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:   // Begin:
                        crab.SetMovementPhysics();
                        crab.LoopAnim("Idle", 1f, crab.fIdleAnimTweenTime);   // KWPawn.PlayIdle (stub): the idle loop
                        P.Acceleration = Vector.Zero;
                        crab.AmbientSound = ObjRef.None;
                        if (!crab.bPlayRoar) goto case 1;
                        P.RotationRate = crab.rAttackRotRate;
                        self.TurnToActor(self.Enemy);
                        self.FinishRotation();
                        return 10;
                    case 10:
                        P.RotationRate = Hp3Game.Defaults<Actor>(crab.GetType()).RotationRate;
                        P.bPhysicsAnimUpdate = false;
                        crab.PlayRoar();
                        return 11;
                    case 11:   // FinishAnim(AnimationChannel)
                        if (!self.PawnAnimDone("roar")) { self.Sleep(0.05f); return 11; }
                        P.bPhysicsAnimUpdate = true;
                        goto case 1;
                    case 1:   // Wait:
                        P.Acceleration = Vector.Zero;
                        self.Sleep(0.05f);
                        return 2;
                    default:
                        self.GotoState("throwing");
                        return Stop;
                }
            }
        }

        public partial class throwing
        {
            /// <summary>throwing.BeginState: a volley of iAttackVolleyMin..Max shots.</summary>
            public override void BeginState(Actor actor)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                if (crab == null) return;
                self.iNumShots = (int)self.RandRange(crab.iAttackVolleyMin, crab.iAttackVolleyMax);
            }

            /// <summary>throwing.EndState: the yaw rate back; a spell still held (not yet flying) is destroyed.</summary>
            public override void EndState(Actor actor)
            {
                var self = (FireCrabController)actor;
                var P = self.Pawn;
                if (P != null) P.RotationRate.Yaw = Hp3Game.Defaults<Actor>(P.GetType()).RotationRate.Yaw;
                if (self.smallSpell != null && !self.smallSpell.bDeleteMe && self.smallSpell.Physics != EPhysics.PHYS_Falling) self.smallSpell.Destroy();
            }

            /// <summary>throwing.Bump/HitWall: the pawn's velocity mirrored from the controller's own (zero) velocity —
            /// as the original (it uses the controller's Velocity).</summary>
            public override void Bump(Actor actor, Actor Other)
            {
                var self = (FireCrabController)actor;
                HitWall(actor, (self.Location - Other.Location).SafeNormal(), Other);
            }

            public override void HitWall(Actor actor, Vector HitNormal, Actor Wall)
            {
                var self = (FireCrabController)actor;
                if (self.Pawn != null) self.Pawn.Velocity = HP.Sim.UScript.MirrorVectorByNormal(self.Velocity, HitNormal);
            }

            public override void Tick(Actor actor, float dtime)
            {
                var self = (FireCrabController)actor;
                self.Global_Tick(dtime);
                self.TimeUntilNextFire -= dtime;
            }

            /// <summary>throwing.OnHandleSpell: a held spell is dropped, then the global reaction.</summary>
            public override bool OnHandleSpell(HPAIController actor, baseSpell spell, Vector vHitLocation, Pawn castedBy)
            {
                var self = (FireCrabController)actor;
                if (self.smallSpell != null && !self.smallSpell.bDeleteMe && self.smallSpell.Physics != EPhysics.PHYS_Falling) self.smallSpell.Destroy();
                return self.Global_OnHandleSpell(spell, vHitLocation, castedBy);
            }

            static readonly string[] labels = { "Begin", "shoot", "Setup" };
            public override string[] Labels => labels;

            /// <summary>throwing: while the hero is in sight and shots remain — face away (the crab fires over its back),
            /// pre-attack (the spell appears at the crab), face away again, lob the spell at 45° at the hero (hits with
            /// fAccuracy, else two radii beside him), attack animation; between shots wait TimeBetweenShots; then
            /// stateMoveAround.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                var P = self.Pawn;
                if (crab == null || P == null || crab.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:   // Begin: / shoot:
                        if (self.Enemy != null && P.LineOfSightTo(self.Level.PlayerHeroActor) && self.iNumShots > 0)
                        {
                            self.vTargetDir = self.Enemy.Location - P.Location;
                            self.iNumShots--;
                            self.TimeUntilNextFire = crab.TimeBetweenShots;
                            P.RotationRate = crab.rAttackRotRate;
                            self.TurnToPoint(P.Location + (P.Location - self.Enemy.Location));
                            self.FinishRotation();
                            return 10;
                        }
                        self.GotoState("stateMoveAround");
                        return Stop;
                    case 10:
                    {
                        P.bPhysicsAnimUpdate = false;
                        crab.PlayPreAttack();
                        self.rAttackRot = self.vTargetDir.Rotation();
                        self.rAttackRot.Pitch += (int)Math.Clamp(self.vTargetDir.Size() * 20f, 0f, 15000f);
                        self.smallSpell = self.SpawnCrabSpell(P.Location + HP.Sim.UScript.Rot(crab.vSpellOffset, P.Rotation), self.rAttackRot, self.Enemy);
                        if (crab.bPlayPreAttack) return 11;
                        self.Sleep(0.8f);
                        return 12;
                    }
                    case 11:   // FinishAnim(AnimationChannel)
                        if (!self.PawnAnimDone(crab.PreAttackAnim)) { self.Sleep(0.05f); return 11; }
                        goto case 12;
                    case 12:
                        if (self.Enemy == null) goto case 20;
                        self.TurnToPoint(P.Location + (P.Location - self.Enemy.Location));
                        self.FinishRotation();
                        return 13;
                    case 13:
                    {
                        crab.fAccuracy = Math.Clamp(crab.fAccuracy, 0f, 1f);
                        self.ftemp = self.FRand() < crab.fAccuracy ? 0f : 1f;
                        var aside = new Vector(0.3f - self.RandRange(0f, 0.6f), 2f - self.RandRange(0f, 4f), 0f).SafeNormal();
                        var E = self.Enemy;
                        if (E != null)
                        {
                            self.vTemp2 = E.Location + HP.Sim.UScript.Rot(aside, self.vTargetDir.Rotation()).SafeNormal() * (2f * self.ftemp * E.CollisionRadius);
                            // Deviation (engine): the original solves with the gravity the spell falls with (the
                            // PhysicsVolume's, −800). The simulation's non-pawn PHYS_Falling integrates the zone's
                            // ZoneGravity (−512 on Ch1) instead, so the lob is solved with that to land where the
                            // original's does (HP.Sim ActorPhysics.NewFallVelocity; reported, not changed here).
                            var spell = self.smallSpell;
                            float gz = spell?.Region.Zone != null ? spell.Region.Zone.ZoneGravity.Z
                                     : P.PhysicsVolume != null ? P.PhysicsVolume.Gravity.Z : -800f;
                            self.vTemp = Hp3Game.ComputeTrajectoryByAngle(P.Location, self.vTemp2, 45f, gz);
                            if (spell != null && !spell.bDeleteMe && !float.IsNaN(self.vTemp.X) && !float.IsNaN(self.vTemp.Y) && !float.IsNaN(self.vTemp.Z))
                            {
                                spell.Velocity = self.vTemp;
                                spell.SetRotation(self.vTargetDir.Rotation());
                                spell.Damage = crab.SpellDamage;
                                spell.Launch();
                            }
                        }
                        crab.PlayAttack();
                        return 14;
                    }
                    case 14:   // FinishAnim(AnimationChannel)
                        if (!self.PawnAnimDone(crab.AttackAnim)) { self.Sleep(0.05f); return 14; }
                        P.bPhysicsAnimUpdate = true;
                        P.RotationRate = Hp3Game.Defaults<Actor>(P.GetType()).RotationRate;
                        goto case 20;
                    case 20:   // Setup:
                        if (self.iNumShots > 0)
                        {
                            if (P.LineOfSightTo(self.Level.PlayerHeroActor))
                            {
                                if (crab.bMoveAround && self.Enemy != null)
                                {
                                    self.vTemp = ((self.Enemy.Location - P.Location) * new Vector(1f, 1f, 0f)).SafeNormal();
                                    self.vTemp2 = P.Rotation.Vector();
                                    if (Vector.Dot(self.vTemp, self.vTemp2) > -0.98f) self.vMoveDir = new Vector(0f, 0f, 1f);
                                    else self.TurnToPoint(P.Location + (P.Location - self.Enemy.Location));
                                }
                            }
                            else { self.GotoState("stateMoveAround"); return Stop; }
                        }
                        else { self.GotoState("stateMoveAround"); return Stop; }
                        self.Sleep(0.05f);
                        return 21;
                    default:
                        return self.TimeUntilNextFire <= 0f ? 0 : 20;   // goto 'shoot' / 'Setup'
                }
            }
        }

        public partial class stateHitBySpell
        {
            /// <summary>stateHitBySpell.BeginState: (the controller's AmbientSound cleared, as the original), no physics
            /// animation.</summary>
            public override void BeginState(Actor actor)
            {
                var self = (FireCrabController)actor;
                self.AmbientSound = ObjRef.None;
                if (self.Pawn != null) self.Pawn.bPhysicsAnimUpdate = false;
            }

            public override void Landed(Actor actor, Vector HitNormal) { }

            static readonly string[] labels = { "Begin" };
            public override string[] Labels => labels;

            /// <summary>stateHitBySpell: stop, the knock-back animation, a look round, walking sound back, then
            /// stateMoveAround.</summary>
            public override int Code(Actor actor, int pc)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                var P = self.Pawn;
                if (crab == null || P == null || crab.bDeleteMe) return Stop;
                switch (pc)
                {
                    case 0:
                        P.Acceleration = P.Acceleration * new Vector(0f, 0f, 1f);
                        crab.PlayAnim(crab.HitAnims.Count > 0 ? crab.HitAnims[0] : (Name)"knockback", 1f, 0.5f);
                        return 1;
                    case 1:
                        if (!self.PawnAnimDone(crab.HitAnims.Count > 0 ? crab.HitAnims[0] : (Name)"knockback")) { self.Sleep(0.05f); return 1; }
                        crab.PlayAnim("look", 1f, 0.5f);
                        return 2;
                    case 2:
                        if (!self.PawnAnimDone("look")) { self.Sleep(0.05f); return 2; }
                        crab.AmbientSound = crab.WalkingSound;
                        self.GotoState("stateMoveAround");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class DoFlip
        {
            public override void BeginState(Actor actor)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                self.SavedAvoidLedges = crab.bAvoidLedges;
                self.SavedStopAtLedges = crab.bStopAtLedges;
                self.SavedPhysicsAnimUpdate = crab.bPhysicsAnimUpdate;
                crab.bAvoidLedges = false;
                crab.bStopAtLedges = false;
                crab.bPhysicsAnimUpdate = false;
            }

            public override void EndState(Actor actor)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                if (crab == null) return;
                crab.bAvoidLedges = self.SavedAvoidLedges;
                crab.bStopAtLedges = self.SavedStopAtLedges;
                crab.bPhysicsAnimUpdate = self.SavedPhysicsAnimUpdate;
                crab.iNumHitsToBeat = crab.HitsToFlip;
            }

            public override bool NotifyLanded(Controller controller, Vector normal) => false;

            public override bool NotifyHitWall(Controller controller, Vector normal, Actor wall)
            {
                var self = (FireCrabController)controller;
                var crab = self.firecrab;
                if (++crab.numHitWalls > crab.numHitWallsAllowed) return false;
                float intoWall = Vector.Dot(crab.Velocity, normal);
                if (intoWall < 0f) crab.Velocity -= normal * ((1f + crab.fWallBounceFactor) * intoWall);
                return true;
            }

            public override bool OnHandleSpell(HPAIController self, baseSpell spell, Vector hit, Pawn caster) =>
                ((FireCrabController)self).Global_OnHandleSpell(spell, hit, caster);

            public override void Tick(Actor actor, float delta)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                if (crab == null || crab.Physics != EPhysics.PHYS_Walking) return;
                if (!self.bAlreadyBounced)
                {
                    self.bAlreadyBounced = true;
                    if (crab.flipSet < crab.OnBackAnims.Count)
                        crab.LoopAnim(crab.OnBackAnims[crab.flipSet], crab.fOnBackAnimRate, 0.1f);
                }
                self.fTimeOnBackSoFar += delta;
                if (self.fTimeOnBackSoFar >= crab.fTimeOnBack) self.GotoState("stateMoveAround");
            }
        }
    }

    public partial class FireCrabSpell
    {
        public override void Launch()
        {
            bCollideWorld = true;
            GotoState("StateProjectile");
            SetCollision(true, false, false);
        }

        public override bool OnSpellHitHPawn(HPPawn hit, Vector location)
        {
            if (hit is not HPHeroPawn hero) return false;
            if (Damage > 0) hero.TakeDamage((int)Damage, spellCaster, location, Vector.Zero, "Burned");
            return true;
        }

        public override bool OnSpellHitWall(Actor wall, Vector normal) => true;
        public override void Global_Landed(Vector normal) => Destroy();

        public override void Global_Destroyed()
        {
            fxChargeParticleEffect?.Kill();
            fxFlyParticleEffect?.Kill();
            fxHitWallParticleEffect?.Kill();
        }

        public new partial class StateProjectile
        {
            public override void BeginState(Actor actor)
            {
                var self = (FireCrabSpell)actor;
                self.SetPhysics(EPhysics.PHYS_Falling);
                self.LifeSpan = self.SpellLifeTime > 0f ? self.SpellLifeTime : 3f;
                self.fxFlyParticleEffect = self.SpawnFx(self.fxFlyParticleEffectClass) as SpellFlyEmitter;
                self.fxFlyParticleEffect?.DoSetup(self);
                self.PlaySound(self.CastSound, SoundSlot.None, 1.5f);
            }

            public override void Tick(Actor actor, float delta) { }
        }
    }
}
