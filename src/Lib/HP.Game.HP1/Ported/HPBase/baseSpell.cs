using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseSpell (work/hp1/src/HPBase/baseSpell.uc) with the inherited Engine.Projectile script
    /// (Touch, HitWall): a spell flies (PHYS_Projectile, accelerating 1000 uu/s² along its rotation) and every 0.1 s
    /// (Timer) bends towards the centre of its Target's collision box if the target is still ahead; on touching a prop
    /// or character it calls TakeSpellEffect, spawns hit/react particles when that returns true, and explodes.
    /// </summary>
    public partial class baseSpell
    {
        bool _inTouch;

        /// <summary>HPBase.baseSpell.PostBeginPlay: cast sound, 0.1 s seeking timer, the flying particle trail.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlaySpellCastSound();
            SetTimer(0.1f, true);
            if (flyParticleEffectClass != null)
            {
                flyParticleEffect = (ParticleFX)Spawn(flyParticleEffectClass);
                if (flyParticleEffect != null) flyParticleEffect.SetRotation(MagicNatives.ClassDefault(flyParticleEffectClass).Rotation);
            }
        }

        /// <summary>HPBase.baseSpell.PlaySpellCastSound: CastSound on SLOT_Interact, radius 2000.</summary>
        public virtual void PlaySpellCastSound() => PlaySound(CastSound, SoundSlot.Interact, 1.0f, false, 2000.0f, 1f);

        /// <summary>HPBase.baseSpell.PlayIncantateSound: nothing.</summary>
        public virtual void PlayIncantateSound(bool bSneaking) { }

        /// <summary>HPBase.baseSpell.Destroyed: the trail stops emitting and dies within 1 s (Super is not called).</summary>
        public override void Global_Destroyed()
        {
            if (flyParticleEffect != null)
            {
                flyParticleEffect.LifeSpan = 1f;
                flyParticleEffect.bEmit = false;
            }
        }

        /// <summary>HPBase.baseSpell.Tick: the trail follows the spell.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (flyParticleEffect != null && !flyParticleEffect.bDeleteMe) flyParticleEffect.SetLocation(Location);
        }

        /// <summary>HPBase.baseSpell.AdjustLifeTimer: implemented by subclasses.</summary>
        public virtual void AdjustLifeTimer(float NewLifeTimer) { }

        /// <summary>
        /// Engine.Projectile.Touch (simulated singular): a BlockAll counts as a wall; a projectile target or a blocking
        /// actor gets ProcessTouch with the exact hit point when a trace from the last position finds it.
        /// Pawn.AdjustHitLocation (crouch/head adjustments) is not modelled.
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            if (_inTouch) return; // singular
            _inTouch = true;
            try
            {
                // Not the original (co-op, owner 2026-11-13): a player's spell flies through the other players' Harrys.
                if (CoopTargets.IsCoopPartner((Actor)Instigator ?? (Owner as baseWand)?.Owner, Other)) return;
                if (Other.IsA("BlockAll"))
                {
                    HitWall(Normal(Location - Other.Location), Other);
                    return;
                }
                if (Other.bProjTarget || (Other.bBlockActors && Other.bBlockPlayers))
                {
                    var HitActor = Trace(out var HitLocation, out _, Location, OldLocation, true);
                    if (HitActor == Other) ProcessTouch(Other, HitLocation);
                    else ProcessTouch(Other, Other.Location + Other.CollisionRadius * Normal(Location - Other.Location));
                }
            }
            finally { _inTouch = false; }
        }

        /// <summary>
        /// Engine.Projectile.HitWall: (authority) a damage-triggered mover takes the damage (Engine.Mover.TakeDamage
        /// triggers it when Damage ≥ DamageThreshold); explode ExploWallOut off the wall; explosion decals are
        /// presentation (none for spells). MakeNoise is AI only.
        /// </summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (Wall is Mover m && m.bDamageTriggered)
                Wall.TakeDamage(UMath.Ftol(Damage), Instigator, Location, (float)MomentumTransfer * Normal(Velocity), Name.None);
            Explode(Location + ExploWallOut * HitNormal, HitNormal);
        }

        /// <summary>HPBase.baseSpell auto state Flying.</summary>
        public partial class Flying
        {
            /// <summary>
            /// HPBase.baseSpell.Flying.ProcessTouch: props and characters take the spell (hit effects when it worked;
            /// characters with bDoesntDestroySpell keep it flying); Harry is only "hit" by spellFire. Explode unless the
            /// touched actor is the caster.
            /// </summary>
            public override void ProcessTouch(baseSpell self, Actor Other, Vector HitLocation)
            {
                bool bSpawnHitEffects = false, bDestroy = true;
                if (Other is baseProps prop)
                {
                    if (prop.TakeSpellEffect(self)) bSpawnHitEffects = true;
                }
                else if (Other is baseChar ch)
                {
                    if (ch.TakeSpellEffect(self)) bSpawnHitEffects = true;
                    if (ch.bDoesntDestroySpell) bDestroy = false;
                }
                else if (Other is baseHarry && self is spellFire) bSpawnHitEffects = true;
                if (bSpawnHitEffects) self.SpawnHitEffects(Other, HitLocation);
                if (bDestroy && Other != self.Instigator) self.Explode(HitLocation, Normal(HitLocation - Other.Location));
            }

            /// <summary>HPBase.baseSpell.Flying.BeginState: Velocity = speed along the rotation, Acceleration 1000 along it.</summary>
            public override void BeginState(Actor a)
            {
                var self = (baseSpell)a;
                var dir = ToVector(self.Rotation);
                self.Velocity = dir * self.Speed;
                self.Acceleration = dir * 1000f;
            }
        }

        /// <summary>
        /// HPBase.baseSpell.SpawnHitEffects: impact sound, the hit particles and the react particles (owned by the
        /// touched actor, source width = its collision radius when it is a prop).
        /// </summary>
        public virtual void SpawnHitEffects(Actor Other, Vector HitLocation)
        {
            PlaySound(ImpactSound, SoundSlot.Interact, 1.0f, false, 2000.0f, 1f);
            if (hitParticleEffectClass != null)
            {
                hitParticleEffect = (ParticleFX)Spawn(hitParticleEffectClass, null, default, HitLocation, new Rotator(0, 0, 0));
                hitParticleEffect?.SetRotation(MagicNatives.ClassDefault(hitParticleEffectClass).Rotation);
            }
            if (reactParticleEffectClass != null)
            {
                reactParticleEffect = (ParticleFX)Spawn(reactParticleEffectClass, null, default, HitLocation, new Rotator(0, 0, 0));
                if (reactParticleEffect != null)
                {
                    reactParticleEffect.SetRotation(MagicNatives.ClassDefault(reactParticleEffectClass).Rotation);
                    reactParticleEffect.SetOwner(Other);
                    // baseProps(Other).collisionRadius: None (0) for non-props in the original (accessed none)
                    reactParticleEffect.SourceWidth.Base = Other is baseProps bp ? bp.CollisionRadius : 0f;
                }
            }
        }

        /// <summary>
        /// HPBase.baseSpell.Timer (every 0.1 s): seek. InitialDir is the first flight direction; while the target's box
        /// centre (+CentreOffset) is still in front (dot &gt; 0) the velocity turns half-way towards it at constant speed
        /// and the acceleration becomes 25 along the new direction.
        /// </summary>
        public override void Global_Timer()
        {
            if (InitialDir == Vector.Zero) InitialDir = Normal(Velocity);
            if (Target != null && Target != Instigator && !Target.bDeleteMe)
            {
                var TargetArea = Target.GetWorldCollisionBox(true);
                Vector aimPoint = ((TargetArea.Max - TargetArea.Min) / 2f) + TargetArea.Min + Target.CentreOffset;
                Vector SeekingDir = Normal(aimPoint - Location);
                if (Dot(SeekingDir, InitialDir) > 0f)
                {
                    float MagnitudeVel = VSize(Velocity);
                    SeekingDir = Normal(SeekingDir * 0.5f * MagnitudeVel + Velocity);
                    Velocity = MagnitudeVel * SeekingDir;
                    Acceleration = 25f * SeekingDir;
                }
            }
        }

        /// <summary>HPBase.baseSpell.Explode: destroy.</summary>
        public virtual void Explode(Vector HitLocation, Vector HitNormal) => Destroy();

        /// <summary>HPBase.baseSpell.GetSpellIcon (static): the class default icon.</summary>
        public static ObjRef GetSpellIcon() => ((baseSpell)MagicNatives.ClassDefault(typeof(baseSpell))).spellIcon;

        /// <summary>HPBase.baseSpell.IsRelevantToMover: only Flipendo moves movers (Mover.IsRelevant).</summary>
        public override bool IsRelevantToMover() => this is spellFlip;
    }

    /// <summary>Hand port of HPBase.spellFlip: Flipendo (loops 'all', random incantation).</summary>
    public partial class spellFlip
    {
        /// <summary>HPBase.spellFlip.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("all", 2.0f, 0.0f);
        }

        /// <summary>HPBase.spellFlip.PlayIncantateSound: one of 3 whispered (sneaking) or 5 spoken takes (Rand).</summary>
        public override void PlayIncantateSound(bool bSneaking)
        {
            if (bSneaking)
            {
                switch (Rand(3))
                {
                    case 0: PlaySound("HPSounds.Har_inc.QSpells10_b_q"); break;
                    case 1: PlaySound("HPSounds.Har_inc.QSpells10_c_q"); break;
                    case 2: PlaySound("HPSounds.Har_inc.QSpells10_q"); break;
                }
            }
            else
            {
                switch (Rand(5))
                {
                    case 0: PlaySound("HPSounds.Har_inc.Spells1_a_2edit"); break;
                    case 1: PlaySound("HPSounds.Har_inc.Spells1_b"); break;
                    case 2: PlaySound("HPSounds.Har_inc.Spells1_d"); break;
                    case 3: PlaySound("HPSounds.Har_inc.spells1_e"); break;
                    case 4: PlaySound("HPSounds.Har_inc.spells1_f"); break;
                }
            }
        }
    }

    /// <summary>Hand port of HPBase.spelldud (the "no spell learnt yet" spell Harry starts with).</summary>
    public partial class spelldud
    {
        /// <summary>HPBase.spelldud.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("all", 2.0f, 0.0f);
        }
    }

    /// <summary>Hand port of HPBase.spellnone (cast at targets vulnerable to no spell).</summary>
    public partial class spellnone
    {
        /// <summary>HPBase.spellnone.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("all", 2.0f, 0.0f);
        }
    }
}
