using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.6: Diffindo — hgame.spellDiffindo and the props it cuts (hgame.HDiffindo: DiffindoVines, ropes, webs, roots). A hit
// starts the cut (stateHitByDiffindo): a cut particle runs between random points of the prop's box for fDiffindoTimer
// seconds, then the prop explodes into its particle classes, fires its Event and is destroyed. Golden: h2_4 hub_gnome
// (DiffindoVines3 locked 950, hit 1065, destroyed 1095; H26DiffindoTests).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.spellDiffindo: flies and seeks; an HPawn decides with HandleSpellDiffindo.</summary>
    public partial class spellDiffindo
    {
        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellDiffindo(this, vHitLocation);

        /// <summary>state stateIdle (auto): fly.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        /// <summary>state StateFlying: speed along the rotation (accelerating along it too); seek each tick.</summary>
        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellDiffindo)a;
                self.Velocity = self.Rotation.Vector() * self.Speed;
                self.Acceleration = self.Velocity;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellDiffindo)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.HDiffindo (a prop Diffindo cuts).</summary>
    public partial class HDiffindo
    {
        /// <summary>bbArea as HP.Sim's box (the scaffold's field keeps the original's struct type).</summary>
        CollisionBox _area;

        /// <summary>hgame.HDiffindo.PreBeginPlay (no Super call): blocking collision, the box, the first cut points.</summary>
        public override void Global_PreBeginPlay()
        {
            PlayerHarry = Level?.PlayerHarryActor as harry;
            SetCollision(true, true, true);
            _area = GetWorldCollisionBox(true);
            bbArea.Min = _area.Min;
            bbArea.Max = _area.Max;
            ComputeNewStartAndEndPoints();
        }

        /// <summary>hgame.HDiffindo.Destroyed: shut the cut particles down.</summary>
        public override void Global_Destroyed()
        {
            fxCut?.Shutdown();
            base.Global_Destroyed();
        }

        /// <summary>hgame.HDiffindo.ComputeNewStartAndEndPoints: a random pair of points on opposite faces of the box
        /// (Rand(6) picks the face pair, four FRand draws place the points).</summary>
        public virtual void ComputeNewStartAndEndPoints()
        {
            var mn = _area.Min; var mx = _area.Max;
            float fWidth = mx.X - mn.X, fDepth = mx.Y - mn.Y, fHeight = mx.Z - mn.Z;
            switch (Rand(6))
            {
                case 0:
                    vStartPoint = mn + new Vector(0f, FRand() * fDepth, FRand() * fHeight);
                    vEndPoint = mx - new Vector(0f, FRand() * fDepth, FRand() * fHeight);
                    break;
                case 1:
                    vStartPoint = mn + new Vector(FRand() * fWidth, 0f, FRand() * fHeight);
                    vEndPoint = mx - new Vector(FRand() * fWidth, 0f, FRand() * fHeight);
                    break;
                case 2:
                    vStartPoint = mn + new Vector(FRand() * fWidth, FRand() * fDepth, 0f);
                    vEndPoint = mx - new Vector(FRand() * fWidth, FRand() * fDepth, 0f);
                    break;
                case 3:
                    vStartPoint = mx - new Vector(0f, FRand() * fDepth, FRand() * fHeight);
                    vEndPoint = mn + new Vector(0f, FRand() * fDepth, FRand() * fHeight);
                    break;
                case 4:
                    vStartPoint = mx - new Vector(FRand() * fWidth, 0f, FRand() * fHeight);
                    vEndPoint = mn + new Vector(FRand() * fWidth, 0f, FRand() * fHeight);
                    break;
                case 5:
                    vStartPoint = mx - new Vector(FRand() * fWidth, FRand() * fDepth, 0f);
                    vEndPoint = mn + new Vector(FRand() * fWidth, FRand() * fDepth, 0f);
                    break;
            }
            vCutLength = vEndPoint - vStartPoint;
        }

        /// <summary>hgame.HDiffindo.UpdateDiffindoFX: move the cut particle along the cut; at its end pick a new cut, 10 %
        /// faster.</summary>
        public virtual void UpdateDiffindoFX(float fTimeDelta)
        {
            fCutTime += fTimeDelta;
            float fTravel = fCutTime / fSingleCutTimer;
            if (fTravel >= 1.0f)
            {
                fxCut?.SetLocation(vEndPoint);
                ComputeNewStartAndEndPoints();
                fCutTime = 0f;
                fSingleCutTimer *= 0.9f;
                return;
            }
            fxCut?.SetLocation(vStartPoint + vCutLength * fTravel);
        }

        /// <summary>hgame.HDiffindo.OnDiffindoExplode: the explosion particle classes at the prop, the cut sound.</summary>
        public virtual void OnDiffindoExplode()
        {
            foreach (var c in new[] { fxExplodeClass0, fxExplodeClass1, fxExplodeClass2, fxExplodeClass3 })
                if (c != null) fxExplode = (Engine.ParticleFX)Spawn(c, this, default, Location);
            if (!DiffindoCutSound.IsNone) PlaySound(DiffindoCutSound, SoundSlot.None);
        }

        /// <summary>hgame.HDiffindo.Trigger: cut as if hit.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("stateHitByDiffindo");

        /// <summary>hgame.HDiffindo.Died: a debug message only.</summary>
        public override void Global_Died(Pawn Killer, Name damageType, Vector HitLocation) { }

        /// <summary>state stateIdle (auto): a Diffindo hit starts the cut (optionally without the spell's hit particles).</summary>
        public partial class stateIdle
        {
            public override bool HandleSpellDiffindo(HPawn self, baseSpell spell, Vector vHitLocation)
            {
                var d = (HDiffindo)self;
                if (!d.bUseDiffindoSpellHitFX && spell != null) spell.fxHitParticleEffectClass = null;
                d.GotoState("stateHitByDiffindo");
                return true;
            }
        }

        /// <summary>state stateHitByDiffindo: the cut particle runs for fDiffindoTimer seconds, then explode, Event, destroy.</summary>
        public partial class stateHitByDiffindo
        {
            public override void BeginState(Actor a)
            {
                var self = (HDiffindo)a;
                self.fxCut = self.fxCutClass != null ? (Engine.ParticleFX)self.Spawn(self.fxCutClass) : null;
                self.fxCut?.SetLocation(self.Location);
                self.fxCut?.SetOwner(self);
                self.ComputeNewStartAndEndPoints();
                self.fxCut?.SetLocation(self.vStartPoint);
                if (!self.DiffindoImpactSound.IsNone)
                    self.PlaySound(self.DiffindoImpactSound, SoundSlot.Interact, 1.0f, false, 2000f, 1.0f);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (HDiffindo)a;
                self.fDiffindoTimer -= fTimeDelta;
                self.UpdateDiffindoFX(fTimeDelta);
                if (self.fDiffindoTimer < 0f)
                {
                    self.OnDiffindoExplode();
                    self.TriggerEvent(self.Event, null, null);
                    self.Destroy();
                }
            }
        }

        /// <summary>state stateHitByDiffindoNoFX: the same timer without particles.</summary>
        public partial class stateHitByDiffindoNoFX
        {
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (HDiffindo)a;
                self.fDiffindoTimer -= fTimeDelta;
                if (self.fDiffindoTimer < 0f)
                {
                    self.TriggerEvent(self.Event, null, null);
                    self.Destroy();
                }
            }
        }
    }
}

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.DiffindoRope (H2.7, Ch3Diffindo's ropes): HDiffindo with a shimmer around the rope.</summary>
    public partial class DiffindoRope
    {
        /// <summary>hgame.DiffindoRope.PreBeginPlay: HDiffindo's, blocking collision, the shimmer particles sized to the box
        /// (presentation; the spawn itself is kept, as it takes an actor slot).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(true, true, true);
            if (fxShimmer == null)
            {
                fxShimmer = Spawn(fxShimmerClass) as Engine.ParticleFX;
                if (fxShimmer != null)
                {
                    fxShimmer.SetLocation(Location);
                    fxShimmer.SetOwner(this);
                    fxShimmer.SourceHeight.Base = CollisionHeight * 1.4f;
                    fxShimmer.SourceWidth.Base = CollisionWidth * 1.4f;
                    fxShimmer.SourceDepth.Base = CollisionRadius * 1.4f;
                }
            }
        }

        /// <summary>hgame.DiffindoRope.Destroyed: the shimmer shuts down, then HDiffindo's.</summary>
        public override void Global_Destroyed()
        {
            fxShimmer?.Shutdown();
            base.Global_Destroyed();
        }
    }
}
