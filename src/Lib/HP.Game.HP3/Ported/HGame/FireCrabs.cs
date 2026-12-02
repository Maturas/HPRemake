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
                firecrab.PlayAnim(firecrab.HitAnims.FirstOrDefault(), 1f, 0.1f);
                DoPopUp(direction);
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

        public partial class stateMoveAround
        {
            public override void BeginState(Actor actor)
            {
                var self = (FireCrabController)actor;
                self.TimeUntilNextAttack = 0.4f;
                self.firecrab?.LoopAnim("Idle", 1f, 0.3f);
            }

            public override void Tick(Actor actor, float delta)
            {
                var self = (FireCrabController)actor;
                var crab = self.firecrab;
                if (crab == null || crab.bDeleteMe || crab.IsInState("StateCutSceneHack") || KWCutScene.Playing(crab.XLevel) != null) return;
                if (self.Enemy == null || self.Enemy.bDeleteMe || self.Enemy.Health <= 0) self.Enemy = self.Level.PlayerHeroActor;
                var hero = self.Enemy;
                if (hero == null || hero.Health <= 0 || crab.Physics != EPhysics.PHYS_Walking) return;
                self.TimeUntilNextAttack -= delta;
                var toward = hero.Location - crab.Location;
                crab.Acceleration = Vector.Zero;
                if (Math.Abs(toward.Z) > 160f || !crab.FastTrace(hero.Location, crab.Location)) return;
                if (toward.Size2D() > crab.fAttackRange)
                {
                    crab.Acceleration = new Vector(toward.X, toward.Y, 0f).SafeNormal() * crab.AccelRate;
                    return;
                }
                if (self.TimeUntilNextAttack > 0f) return;
                crab.ShootAt(hero, crab.SpellDamage);
                crab.PlayAnim(crab.AttackAnim, crab.fAttackAnimRate, 0.1f);
                self.TimeUntilNextAttack = Math.Max(0.1f, crab.TimeBetweenAttacks);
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
