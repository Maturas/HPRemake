using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.6: Skurge — hgame.spellSkurge, the ectoplasm it clears (hgame.Ectoplasma / EctoplasmaBIG: grows when shown, slows
// and hurts a Harry standing in it, shrinks away when hit by Skurge) and harry's ecto reference count (EctoRefAdd/Sub,
// GroundEctoSpeed). Ch2Skurge goldens are the next step (H2.6.md).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.spellSkurge: flies (slightly upward start direction), seeks.</summary>
    public partial class spellSkurge
    {
        /// <summary>hgame.spellSkurge.PostBeginPlay: baseSpell's, then CurrentDir tilted up by 0.25.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            CurrentDir = Normal(Rotation.Vector() + new Vector(0f, 0f, 0.25f));
        }

        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellSkurge(this, vHitLocation);

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellSkurge)a;
                self.Velocity = self.Rotation.Vector() * self.Speed;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellSkurge)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.Ectoplasma.</summary>
    public partial class Ectoplasma
    {
        static readonly Dictionary<Type, Ectoplasma> _defaults = new Dictionary<Type, Ectoplasma>();
        /// <summary>The class default object (Default.DrawScale / Default.AmbientSound).</summary>
        Ectoplasma Default
        {
            get
            {
                var t = GetType();
                lock (_defaults) { if (!_defaults.TryGetValue(t, out var d)) _defaults[t] = d = (Ectoplasma)Activator.CreateInstance(t); return d; }
            }
        }

        /// <summary>hgame.Ectoplasma.PreBeginPlay: touch-only collision, the damage timer, hidden ones start shrunk.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(true, false, false);
            PlayerHarry = Level?.PlayerHarryActor as harry;
            SetTimer(fDamageTimer, true);
            if (bHidden || InitialState == "stateHiding")
            {
                InitialState = "stateHiding";
                DrawScale = 0f;
                bHidden = true;
            }
        }

        public override void Global_Bump(Actor Other) => PlaySound(BumpSound, SoundSlot.Misc);

        public virtual float GetDefaultDrawScale() => Default.DrawScale;

        public override void Global_Destroyed()
        {
            fxHit?.Shutdown();
            fxReact?.Shutdown();
            base.Global_Destroyed();
        }

        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation) => false;

        /// <summary>hgame.Ectoplasma.HandleSpellSkurge: a showing one sends its Event, spawns the hit/react particles
        /// (the spell's own hit particles suppressed) and shrinks away.</summary>
        public override bool HandleSpellSkurge(baseSpell spell, Vector vHitLocation)
        {
            if (!IsInState("stateShowing")) return false;
            TriggerEvent(Event, null, null);
            fxHit = Spawn(fxHitClass) as Engine.ParticleFX;
            fxHit?.SetLocation(Location);
            fxHit?.SetOwner(this);
            fxReact = Spawn(fxReactClass) as Engine.ParticleFX;
            fxReact?.SetLocation(Location);
            fxReact?.SetOwner(this);
            if (spell != null) spell.fxHitParticleEffectClass = null;
            GotoState("stateHiding");
            return true;
        }

        public override bool HandleSpellEcto(baseSpell spell, Vector vHitLocation)
        {
            if (!IsInState("stateHiding")) return false;
            GotoState("stateShowing");
            return true;
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState(bGrowOnEvent ? "stateShowing" : "stateHiding");

        /// <summary>hgame.Ectoplasma.UpdateFX: the hit/react particle sources follow the (scaled) collision box
        /// (presentation; Accessed None in the original while no Skurge hit spawned them).</summary>
        public virtual void UpdateFX()
        {
            if (fxHit == null || fxReact == null) return;
            var colRotated = Rot(new Vector(CollisionRadius, CollisionRadius, CollisionHeight), Rotation);
            foreach (var fx in new[] { fxHit, fxReact })
            {
                fx.SourceHeight.Base = colRotated.X * 2.0f * DrawScale;
                fx.SourceWidth.Base = colRotated.Y * 2.0f * DrawScale;
                fx.SourceDepth.Base = colRotated.Z * 2.0f * DrawScale;
                fx.ParticlesPerSec.Base = fxParticlesPerSecond * DrawScale;
            }
        }

        public new partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState(a.bHidden ? "stateHiding" : "stateShowing"); return Stop; }
        }

        /// <summary>state stateShowing: grows to its default size over fGrowTime; a Harry inside is slowed (EctoRefAdd)
        /// and hurt iDamage every fDamageTimer.</summary>
        public partial class stateShowing
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void BeginState(Actor a)
            {
                var self = (Ectoplasma)a;
                self.bCollideWorld = true;
                self.eVulnerableToSpell = ESpellType.SPELL_Skurge;
                self.fTimeSpent = 0f;
                if (!self.AmbientSound.IsNone) self.AmbientSound = self.Default.AmbientSound;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (Ectoplasma)a;
                if (self.DrawScale < self.GetDefaultDrawScale())
                {
                    self.fTimeSpent += fTimeDelta;
                    self.DrawScale = self.fTimeSpent / self.fGrowTime;
                    if (self.DrawScale >= self.GetDefaultDrawScale()) self.DrawScale = self.GetDefaultDrawScale();
                    self.UpdateFX();
                }
            }

            public override void Timer(Actor a)
            {
                var self = (Ectoplasma)a;
                if (self.aSlimedHPawn is harry h) h.TakeDamage(self.iDamage, self, self.Location, Vector.Zero, "Ectoplasma");
            }

            public override void Touch(Actor a, Actor Other)
            {
                if (Other is harry h)
                {
                    h.EctoRefAdd();
                    ((Ectoplasma)a).aSlimedHPawn = Other;
                }
            }

            public override void UnTouch(Actor a, Actor Other)
            {
                if (Other is harry h)
                {
                    h.EctoRefSub();
                    ((Ectoplasma)a).aSlimedHPawn = null;
                }
            }

            public override int Code(Actor a, int pc)
            {
                a.LoopAnim(a.AnimSequence);
                a.AnimFrame = a.RandRange(0.0f, 0.95f);
                return Stop;
            }
        }

        /// <summary>state stateHiding: shrinks to nothing over fShrinkTime, then hidden and silent; releases a slimed
        /// Harry.</summary>
        public partial class stateHiding
        {
            public override void BeginState(Actor a)
            {
                var self = (Ectoplasma)a;
                self.bCollideWorld = false;
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.fTimeSpent = 0f;
                if (self.aSlimedHPawn is harry h) h.EctoRefSub();
                self.aSlimedHPawn = null;
                self.PlaySound(self.ShrinkSound, SoundSlot.Misc, 0.7f);
            }

            public override void EndState(Actor a) => a.bHidden = false;

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (Ectoplasma)a;
                if (self.bHidden) return;
                self.fTimeSpent += fTimeDelta;
                self.DrawScale = self.GetDefaultDrawScale() - self.fTimeSpent / self.fShrinkTime;
                if (self.DrawScale <= 0f)
                {
                    self.DrawScale = 0f;
                    self.bHidden = true;
                    self.fxHit?.Shutdown();
                    self.fxReact?.Shutdown();
                    if (!self.AmbientSound.IsNone) self.AmbientSound = default;
                }
                self.UpdateFX();
            }

            public override void Touch(Actor a, Actor Other) { }
        }
    }

    public partial class EctoplasmaBIG
    {
        public override float GetDefaultDrawScale() => base.GetDefaultDrawScale();
    }

    public partial class harry
    {
        static readonly ObjRef sndEctoDamage = new ObjRef("HPSounds.Ch2Skurge.ecto_damage");

        /// <summary>hgame.harry.EctoRefAdd: the first ectoplasm slows Harry (GroundEctoSpeed), the ecto anims, a looping
        /// slime sound.</summary>
        public virtual void EctoRefAdd()
        {
            if (iEctoRefCount == 0)
            {
                GroundSpeed = GroundEctoSpeed;
                HarryAnimSet = enumHarryAnimSet.HARRY_ANIM_SET_ECTO;
                PlaySound(sndEctoDamage, SoundSlot.Interact);   // [Loop] true: the loop flag is presentation
            }
            iEctoRefCount++;
        }

        /// <summary>hgame.harry.EctoRefSub: leaving the last one restores the run speed and anims.</summary>
        public virtual void EctoRefSub()
        {
            if (iEctoRefCount <= 0) return;
            if (iEctoRefCount == 1)
            {
                GroundSpeed = GroundRunSpeed;
                HarryAnimSet = enumHarryAnimSet.HARRY_ANIM_SET_MAIN;
                LeaveEcto();
                bEctoFlashed = false;
                StopSound(sndEctoDamage, SoundSlot.Interact);
            }
            iEctoRefCount--;
        }

        public virtual void LeaveEcto() => bPlayedEctoKnockBack = false;
    }
}

namespace HP.Game.HP2.HPParticle
{
    public partial class Skurge_hit
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetRotation(DesiredRotation);
        }
    }

    public partial class Skurge_react
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetRotation(DesiredRotation);
        }
    }
}
