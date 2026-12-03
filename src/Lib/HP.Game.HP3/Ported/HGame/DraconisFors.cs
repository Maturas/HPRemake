using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// hp3content5: the Draconifors bird's fire — HGame.DraconisForsFireSpell (work/hp3/src/HGame/DraconisForsFireSpell.uc:
// the flame, attached to the bird's beak bone and launched without a flight — a 120-wide collision in front of the beak
// that lights the torches: a SpellTrigger vulnerable to it, in front of the bird (dot > 0.8), is processed; pawns are
// not hurt; it lives ~2 s, half a second after hitting a wall), HGame.DraconisForsFirePowerup (the fire pickup the bird
// flies through: one shot each, back after InactiveTime) and HGame.HPPawn.SpawnSpell/SpawnSpellEx.
// Not ported (labelled): the sounds (pickup, cast, hit), the emitters' particles (spawned and killed as actors only).
namespace HP.Game.HP3.HGame
{
    public partial class HPPawn
    {
        /// <summary>
        /// HPPawn.SpawnSpell: the spell (FancySpawn) facing the target (if any); with a StartSpellBone the script calls
        /// spell.AttachToBone(self, StartSpellBone) — the pawn onto the spell's bone: the spell has no mesh, so it fails
        /// (kept as written); InitSpell(self, target).
        /// </summary>
        public virtual baseSpell SpawnSpell(Type spellClass, Actor aTarget = null)
        {
            var R = aTarget != null ? (aTarget.Location - Location).Rotation() : default;
            var spell = FancySpawn(spellClass, null, default, default, R) as baseSpell;
            if (spell == null) return null;
            if (!StartSpellBone.IsNone) spell.AttachToBone(this, StartSpellBone);
            spell.InitSpell(this, aTarget);
            return spell;
        }

        /// <summary>HPPawn.SpawnSpellEx: the spell owned by this pawn at Loc/Rot, RelativeLocation = vSpellOffset, InitSpell.</summary>
        public virtual baseSpell SpawnSpellEx(Type spellClass, Vector Loc, Rotator Rot, Actor aTarget = null)
        {
            var spell = FancySpawn(spellClass, this, default, Loc, Rot) as baseSpell;
            if (spell == null) return null;
            spell.RelativeLocation = vSpellOffset;
            spell.InitSpell(this, aTarget);
            return spell;
        }
    }

    public partial class DraconisForsFireSpell
    {
        /// <summary>UE2 SetCollision touches (HP.Sim ActorPhysics.SetCollision, opt-in, labelled there): the flame launched in
        /// place on the beak touches the torch it overlaps. Only this spell opts in.</summary>
        public override bool Ue2SetCollisionTouches => true;

        /// <summary>DraconisForsFireSpell.PostBeginPlay: Super; the life time × 0.8-1.1.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SpellLifeTime *= RandRange(0.8f, 1.1f);
        }

        /// <summary>DraconisForsFireSpell.Launch: SetCollision(true) (blocking off: the optional arguments default to
        /// false), colliding with the world, StateProjectile (no flight: it stays on the beak).</summary>
        public override void Launch()
        {
            SetCollision(true, false, false);
            bCollideWorld = true;
            GotoState("StateProjectile");
        }

        public override bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation) => false;

        /// <summary>DraconisForsFireSpell.OnSpellHitTrigger: only a trigger in front of the caster (dot &gt; 0.8).</summary>
        public override bool OnSpellHitTrigger(Trigger aHit, Vector vHitLocation)
        {
            if (spellCaster == null) return false;
            return Dot(Normal(aHit.Location - spellCaster.Location), spellCaster.Rotation.Vector()) > 0.8f;
        }

        public override void Global_Touch(Actor Other) => base.Global_Touch(Other);

        /// <summary>Core.Object.VRand (UE2 native: a uniform point in the unit sphere by rejection, normalised). **Uncertain:**
        /// drawn from the simulation's FRand stream (the native uses appFrand).</summary>
        Vector VRand()
        {
            Vector v;
            do { v = new Vector(FRand() * 2f - 1f, FRand() * 2f - 1f, FRand() * 2f - 1f); } while (v.X * v.X + v.Y * v.Y + v.Z * v.Z > 1f);
            return Normal(v);
        }

        /// <summary>DraconisForsFireSpell.HitWall: the first hit's time; deflected along the wall at a quarter speed.</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (numHitWalls == 0) HitWallTime = Level.TimeSeconds;
            numHitWalls++;
            Velocity = Normal(Vector.Cross(HitNormal, VRand()) + HitNormal * 0.1f) * Speed / 4f;
        }

        /// <summary>DraconisForsFireSpell.Tick: Super; out of life time, or half a second after hitting a wall: shut down
        /// and destroyed; the fly effect turned with it (none for this spell: never set).</summary>
        public override void Global_Tick(float Delta)
        {
            base.Global_Tick(Delta);
            if ((SpellLifeTime -= Delta) < 0f || (numHitWalls > 0 && Level.TimeSeconds - HitWallTime > 0.5f))
            {
                OnSpellShutdown();
                Destroy();
                return;
            }
            fxFlyParticleEffect?.SetRotation(Rotation);
        }

        /// <summary>DraconisForsFireSpell.Destroyed: Super; the charge and fly effects killed.</summary>
        public override void Global_Destroyed()
        {
            base.Global_Destroyed();
            fxChargeParticleEffect?.Kill();
            fxFlyParticleEffect?.Kill();
        }

        public partial class StateProjectile
        {
            public override void BeginState(Actor self) { }
        }
    }

    public partial class DraconisForsFirePowerup
    {
        /// <summary>DraconisForsFirePowerup.PostBeginPlay: Super; its glow effect.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SpawnEffect();
        }

        public virtual void SpawnEffect() { eEmitter = Spawn(typeof(DragonFirePickupFX), this) as HP.Game.HP3.Engine.Emitter; }
        public virtual bool Global_CanBeGrabbed() => true;

        /// <summary>DraconisForsFirePowerup.PickedUp: the grabbed effect, (the pickup sound: not played), inactive for a while.</summary>
        public virtual void PickedUp()
        {
            Spawn(typeof(DragonFirePickupGrabbedFX));
            GotoState("stateInactiveDelay");
        }

        public partial class stateInactiveDelay
        {
            public override bool CanBeGrabbed(DraconisForsFirePowerup self) => false;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>stateInactiveDelay code: the glow killed, InactiveTime s, a new glow, no state.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DraconisForsFirePowerup)a;
                switch (pc)
                {
                    case 0:
                        self.eEmitter?.Kill();
                        self.Sleep(self.InactiveTime);
                        return 1;
                    case 1:
                        self.SpawnEffect();
                        self.GotoState(Name.None);
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
