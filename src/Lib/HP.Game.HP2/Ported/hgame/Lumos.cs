using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.8 (Adv3DungeonQuest): Lumos. A Lumos spell on a gargoyle lights Harry's wand (hgame.LumosLight, 30 s unless the
// gargoyle makes it infinite); turning it on/off calls OnLumosOn/OnLumosOff on every actor: LumosTrigger sends its
// event while Harry is near (the Lumos stairs), LumosSparkles shows its sparkles near the camera (presentation).
// Sources: work/hp2/src/hgame/{LumosLight,LumosTrigger,LumosSparkles,spellLumos,gargoyle}.uc. Debug ClientMessage
// lines are dropped (no gameplay effect).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.LumosLight: the wand light (on → every actor's OnLumosOn; times out after
    /// fLumosTimeToTurnOff unless infinite). The light values and particle sizes are presentation.</summary>
    public partial class LumosLight
    {
        public override bool Global_EncroachingOn(Actor Other) => false;
        public override void Global_Touch(Actor Other) { }
        public virtual void ProcessTouch(Actor Other, Vector HitLocation) { }
        public override void Global_HitWall(Vector HitNormal, Actor Wall) { }
        public virtual void Explode(Vector HitLocation, Vector HitNormal) { }
        public virtual bool IsRelevantToMover() => false;
        public override void Global_FellOutOfWorld() { }
        public virtual void ShowDebugInfo() { }

        /// <summary>hgame.LumosLight.PreBeginPlay: no physics, no collision, off (Tick disabled); Harry's light off.</summary>
        public override void Global_PreBeginPlay()
        {
            PlayerHarry = Level.PlayerHarryActor as harry;
            SetPhysics(EPhysics.PHYS_None);
            SetCollision(false, false, false);
            bLumosOn = false;
            Disable("Tick");
            if (PlayerHarry != null) PlayerHarry.bLumosOn = false;
        }

        /// <summary>hgame.LumosLight.Destroyed: off, the particles gone.</summary>
        public override void Global_Destroyed()
        {
            TurnOff();
            Particles?.Destroy();
        }

        /// <summary>hgame.LumosLight.ScaleParticles: the light radius 5..15 and the particle size by the scale.</summary>
        public virtual void ScaleParticles(float fScale)
        {
            fScale = Math.Clamp(fScale, 0.0f, 1.0f);
            LightRadius = (byte)(5 + 10 * fScale);
            // the particles' SizeWidth/SizeLength = their class defaults × fScale: presentation, not simulated (as
            // baseWand.ScaleParticles)
        }

        /// <summary>hgame.LumosLight.Tick: the time runs; infinite → a slow pulse; else off at fLumosTimeToTurnOff.</summary>
        public override void Global_Tick(float fTimeDelta)
        {
            if (!bLumosOn) return;
            fLumosTime += fTimeDelta;
            if (bInfiniteLumos)
            {
                ScaleParticles(0.75f - 0.5f * Math.Abs((float)Math.Sin(fLumosTime * 0.25f)));
                return;
            }
            else if (fLumosTime > fLumosTimeToTurnOff)
            {
                fLumosTime = fLumosTimeToTurnOff;
                TurnOff();
            }
            ScaleParticles(1.0f - fLumosTime / fLumosTimeToTurnOff);
        }

        /// <summary>hgame.LumosLight.UpdateLocation: the light and its particles at the wand tip.</summary>
        public virtual void UpdateLocation(Vector NewLocation)
        {
            SetLocation(NewLocation);
            Particles?.SetLocation(NewLocation);
        }

        /// <summary>hgame.LumosLight.TurnOn: the time restarts; if not yet on: on, Tick, the light, every actor's
        /// OnLumosOn, fresh LumosLightFX particles.</summary>
        public virtual void TurnOn()
        {
            fLumosTime = 0.0f;
            if (PlayerHarry == null || PlayerHarry.bLumosOn) return;
            bLumosOn = true;
            PlayerHarry.bLumosOn = true;
            Enable("Tick");
            TurnDynamicLightOn();
            foreach (var A in AllActors<Actor>()) A.OnLumosOn();
            Particles?.Destroy();
            Particles = Spawn(typeof(HP.Game.HP2.HPParticle.LumosLightFX), this, default, Location) as HP.Game.HP2.Engine.ParticleFX;
            if (Particles != null) Particles.bEmit = true;   // EnableEmission(true)
        }

        /// <summary>hgame.LumosLight.TurnOff: the time at its end, off, every actor's OnLumosOff, particles gone.</summary>
        public virtual void TurnOff()
        {
            fLumosTime = 30.0f;
            bLumosOn = false;
            if (PlayerHarry != null) PlayerHarry.bLumosOn = false;
            Disable("Tick");
            TurnDynamicLightOff();
            foreach (var A in AllActors<Actor>()) A.OnLumosOff();
            Particles?.Destroy();
        }

        /// <summary>hgame.LumosLight.TurnDynamicLightOn (presentation values).</summary>
        public virtual void TurnDynamicLightOn()
        {
            LightType = 1;          // LT_Steady
            LightEffect = 13;       // LE_NonIncidence
            LightBrightness = 255;  // Not the original (byte field): 400 in the script, a byte property clamps on import
            LightHue = 32;
            LightSaturation = 72;
            LightRadius = 15;
        }

        /// <summary>hgame.LumosLight.TurnDynamicLightOff.</summary>
        public virtual void TurnDynamicLightOff()
        {
            LightType = 0; LightEffect = 0; LightBrightness = 0; LightHue = 0; LightSaturation = 0; LightRadius = 0;
        }
    }

    /// <summary>Hand port of hgame.LumosTrigger: with Lumos on, Harry within fDistanceCheck (and fZDistanceCheck when
    /// asked) sends the event once (entering, or leaving with bEventLeaving).</summary>
    public partial class LumosTrigger
    {
        /// <summary>hgame.LumosTrigger.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = Level.PlayerHarryActor as harry;
        }

        public virtual bool IsSafeToTurnLumosOff() => true;

        /// <summary>hgame.LumosTrigger.InLumosRadius.</summary>
        public virtual bool InLumosRadius() => (Location - PlayerHarry.Location).Size() < fDistanceCheck;

        public partial class StateLumosOff
        {
            public override void OnLumosOn(Actor a)
            {
                var self = (LumosTrigger)a;
                if (!self.bFirstEventSent) self.GotoState("StateWaitingToTurnOn");
            }
        }

        public partial class StateWaitingToTurnOn
        {
            public override void BeginState(Actor a) { }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (LumosTrigger)a;
                if (!self.InLumosRadius()) return;
                if (!self.bUseZDistanceCheck) self.GotoState("StateLumosOn");
                else if (Math.Abs(self.Location.Z - self.PlayerHarry.Location.Z) < self.fZDistanceCheck) self.GotoState("StateLumosOn");
            }

            public override void OnLumosOff(Actor a) => a.GotoState("StateLumosOff");
        }

        public partial class StateLumosOn
        {
            public override void BeginState(Actor a)
            {
                var self = (LumosTrigger)a;
                if (self.bEventEntering && !self.bFirstEventSent)
                {
                    self.TriggerEvent(self.Event, self, null);
                    self.bFirstEventSent = true;
                }
                self.PlaySound(new ObjRef("HPSounds.Magic_sfx.Lumos_hit01"), SoundSlot.None, 125.0f);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (LumosTrigger)a;
                if (!self.InLumosRadius()) self.OnLumosOff();
            }

            public override void OnLumosOff(Actor a)
            {
                var self = (LumosTrigger)a;
                if (self.bEventLeaving && !self.bFirstEventSent)
                {
                    self.TriggerEvent(self.Event, self, null);
                    self.bFirstEventSent = true;
                }
                self.GotoState("StateLumosOff");
            }
        }
    }

    /// <summary>Hand port of hgame.LumosSparkles: with Lumos on and the camera near, area/edge sparkles (presentation:
    /// the particle actors are spawned and shut down as the original; their emission rates are not simulated).</summary>
    public partial class LumosSparkles
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = Level.PlayerHarryActor as harry;
        }

        public override void Global_Destroyed()
        {
            TurnOffAreaEffects();
            TurnOffEdgeEffects();
        }

        /// <summary>hgame.LumosSparkles.TurnOnAreaEffects: one area emitter sized as the (rotated) collision box.</summary>
        public virtual void TurnOnAreaEffects()
        {
            if (fxAreaSparkles != null) return;
            Vector hwd = CollideType == ECollideType.CT_AlignedCylinder || CollideType == ECollideType.CT_OrientedCylinder || CollisionWidth == 0
                ? new Vector(CollisionRadius, CollisionRadius, CollisionHeight)
                : new Vector(CollisionRadius, CollisionWidth, CollisionHeight);
            var hwdRotated = Rot(hwd, Rotation);
            fxAreaSparkles = Spawn(fxAreaSparklesClass, this, default, Location) as HP.Game.HP2.Engine.ParticleFX;
            if (fxAreaSparkles != null)
            {
                fxAreaSparkles.SourceDepth.Base = hwdRotated.X * 2;
                fxAreaSparkles.SourceWidth.Base = hwdRotated.Y * 2;
                fxAreaSparkles.SourceHeight.Base = hwdRotated.Z * 2;
            }
            fArea = hwd.Size();
        }

        public virtual void TurnOffAreaEffects()
        {
            if (fxAreaSparkles == null) return;
            fxAreaSparkles.bEmit = false;   // ParticleFX.Shutdown
            fxAreaSparkles = null;
        }

        /// <summary>hgame.LumosSparkles.TurnOnEdgeEffects: 12 edge emitters on the box edges (presentation geometry
        /// simplified: all at the box centre, Not the original; no shipped map sets fDistanceForEdgeEffects &gt; 0 in Adv3).</summary>
        public virtual void TurnOnEdgeEffects()
        {
            if (fxEdgeSparkles[0] == null)
                for (int I = 0; I < 12; ++I)
                {
                    fxEdgeSparkles[I] = Spawn(fxEdgeSparklesClass, this, default, Location) as HP.Game.HP2.Engine.ParticleFX;
                    if (fxEdgeSparkles[I] == null) continue;
                    fxEdgeSparkles[I].SourceDepth.Base = fEdgeSparklesThickness;
                    fxEdgeSparkles[I].SourceWidth.Base = fEdgeSparklesThickness;
                    fxEdgeSparkles[I].SourceHeight.Base = fEdgeSparklesThickness;
                }
            PlaySound(new ObjRef("HPSounds.Magic_sfx.Lumos_glow_loop"), SoundSlot.Interact, 0.5f, true);   // [Loop] (audio)
        }

        public virtual void TurnOffEdgeEffects()
        {
            if (fxEdgeSparkles[0] != null)
                for (int I = 0; I < 12; ++I)
                    if (fxEdgeSparkles[I] != null) { fxEdgeSparkles[I].bEmit = false; fxEdgeSparkles[I] = null; }
        }

        /// <summary>hgame.LumosSparkles.UpdateSparkles: by the camera's distance.</summary>
        public virtual void UpdateSparkles()
        {
            fDistanceToLumosSource = (PlayerHarry.Cam.Location - Location).Size();
            if (fDistanceToLumosSource < fDistanceForEdgeEffects) TurnOnEdgeEffects();
            else TurnOffEdgeEffects();
            if (fDistanceToLumosSource < fDistanceForAreaEffects)
            {
                TurnOnAreaEffects();
                if (fxAreaSparkles != null)
                {
                    fxAreaSparkles.ParticlesPerSec.Base = fArea * fAreaSparklesPerSquareGameUnit;
                    fxAreaSparkles.ParticlesPerSec.Base -= fDistanceToLumosSource * 0.015f;
                    if (fxAreaSparkles.ParticlesPerSec.Base < 0.025f) fxAreaSparkles.ParticlesPerSec.Base = 0.025f;
                }
            }
            else TurnOffAreaEffects();
        }

        public partial class StateLumosOff
        {
            public override void BeginState(Actor a)
            {
                var self = (LumosSparkles)a;
                self.TurnOffAreaEffects();
                self.TurnOffEdgeEffects();
            }

            public override void OnLumosOn(Actor a) => a.GotoState("StateWaitingToTurnOn");
        }

        public partial class StateWaitingToTurnOn
        {
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (LumosSparkles)a;
                self.fDistanceToLumosSource = (self.PlayerHarry.Cam.Location - self.Location).Size();
                if (self.fDistanceToLumosSource < self.fDistanceForAreaEffects) self.GotoState("StateLumosOn");
            }

            public override void OnLumosOff(Actor a) => a.GotoState("StateLumosOff");
        }

        public partial class StateLumosOn
        {
            public override void Tick(Actor a, float fTimeDelta) => ((LumosSparkles)a).UpdateSparkles();
            public override void OnLumosOff(Actor a) => a.GotoState("StateLumosOff");
        }
    }

    /// <summary>Hand port of hgame.spellLumos: flies and seeks like Flipendo; an HPawn decides with HandleSpellLumos.</summary>
    public partial class spellLumos
    {
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellLumos(this, vHitLocation);

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        /// <summary>state StateFlying: speed along the rotation (Acceleration = Velocity, as the original); seek each tick.</summary>
        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellLumos)a;
                self.Velocity = self.Rotation.Vector() * self.Speed;
                self.Acceleration = self.Velocity;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellLumos)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.gargoyle: a statue (red eyes); Lumos on it lights Harry's wand (infinitely with
    /// bMakeLumosInfinite) and turns it green (change2green, then the Green loop); Trigger turns it green and triggers
    /// its Event. The cut-camera functions are empty in the original (ignoreCutCam defaults true).</summary>
    public partial class gargoyle
    {
        /// <summary>hgame.gargoyle.Trigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            GotoState("Green");
            if (Event != "")
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, this);
        }

        /// <summary>hgame.gargoyle.HandleSpellLumos.</summary>
        public override bool HandleSpellLumos(baseSpell spell, Vector vHitLocation)
        {
            var w = PlayerHarry?.Weapon as baseWand;
            w?.LumosTurnOn();
            if (bMakeLumosInfinite && w?.TheLumosLight != null) w.TheLumosLight.bInfiniteLumos = true;
            GotoState("Green");
            return true;
        }

        public partial class lookaround
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.Enable("Trigger");
                a.LoopAnim("Red");
                return Stop;
            }
        }

        public partial class Green
        {
            public override void switchCamera(gargoyle self) { }
            public override void returnCamera(gargoyle self) { }

            public override void AnimEnd(Actor a)
            {
                if (a.AnimSequence == "Green") a.LoopAnim("Red", 1.0f, 2.0f);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (gargoyle)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("change2green", 1.0f, 0.5f);
                        self.Sleep(1.0f); return 1;
                    case 1:
                        self.PlaySound(new ObjRef("HPSounds.Critters_sfx.Fawkes_wing_flap"), SoundSlot.None, Pitch: 1.75f);
                        self.Sleep(0.25f); return 2;
                    case 2:
                        self.PlaySound(new ObjRef("HPSounds.Critters_sfx.owl_wing_flap"), SoundSlot.None, Pitch: 1.75f);
                        self.Sleep(73.0f / 30.0f - 1.25f - 0.25f); return 3;
                    case 3:
                        self.PlaySound(new ObjRef("HPSounds.General.dragon_statue_roar"), SoundSlot.None);
                        self.FinishAnim(); return 4;
                    case 4:
                        self.LoopAnim("Green", 1.0f, 0.5f);
                        self.Sleep(1.0f); return 5;
                    case 5:
                        if (!self.ignoreCutCam) { self.switchCamera(); self.Sleep(2.0f); return 6; }
                        return Stop;
                    case 6:
                        self.returnCamera();
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
