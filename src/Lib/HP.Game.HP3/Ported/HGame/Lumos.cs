using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP3.kwGame;
using static HP.Sim.UScript;

namespace HP.Game.HP3.HGame
{
    /// <summary>
    /// H3.3 part 5: Lumos (0115 in HP3_Adv1Express) and the HPPawn spell reactions it needs. Hand ports of HGame.HPPawn
    /// (HandleSpell, OnHandleSpell, OnHandleSpell_Alohomora, state AlohomoraOpening), HGame.LumosSpell, HGame.gargoyle
    /// (the Lumos statue: hit with Lumos â†’ the hero's wand light on, green, its Event), HGame.LumosLight (the wand light:
    /// 30 s, then off; TurnOn/TurnOff tell every actor OnLumosOn/OnLumosOff), WeaponWand.LumosTurnOn/IsLumosOn,
    /// HGame.LumosTrigger (lit within fDistanceCheck â†’ its Event once: LW1 in Adv1Express) and HGame.LumosSparklesTrigger
    /// (LumosType 1 surfaces become solid while Lumos is on).
    /// Not ported (labelled): particles/dynamic light/sounds (presentation), RictusempraMove (no pawn in this level
    /// pushes with Rictusempra) and ReactFXClass (PlaySpellHit: H3.CHK).
    /// </summary>
    public partial class HPPawn
    {
        static bool ChildOf(Type a, Type b) => a != null && b != null && b.IsAssignableFrom(a);

        /// <summary>HPPawn.HandleSpell: reacting class â†’ hit FX (not ported); TriggerEvent(EventToSendOnSpellHit); an
        /// HPAIController decides (OnHandleSpell â†’ its pawn's), else OnHandleSpell.</summary>
        public virtual bool HandleSpell(baseSpell spell, Vector vHitLocation = default, Pawn castedBy = null)
        {
            if (ChildOf(spell.GetType(), vulnerableToClass) || ChildOf(vulnerableToClass, spell.GetType())) PlaySpellHit();
            TriggerEvent(EventToSendOnSpellHit, spell, this);
            if (Controller is HPAIController ai) return ai.OnHandleSpell(spell, vHitLocation, castedBy);
            return OnHandleSpell(spell, vHitLocation, castedBy);
        }

        /// <summary>HPPawn.OnHandleSpell: Rictusempra / Alohomora reactions, else whether the pawn reacts to the class.</summary>
        public virtual bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            bool bReactsTo = vulnerableToClass != null && (ChildOf(spell.GetType(), vulnerableToClass) || ChildOf(vulnerableToClass, spell.GetType()));
            if (spell.IsA("RictusempraSpell")) return OnHandleSpell_Rictusempra(spell, vHitLocation) || bReactsTo;
            if (spell.IsA("AlohomoraSpell")) return OnHandleSpell_Alohomora(spell, vHitLocation) || bReactsTo;
            return bReactsTo;
        }

        /// <summary>HPPawn.OnHandleSpell_Alohomora: an Alohomora-vulnerable pawn with an opening animation plays it
        /// (AlohomoraOpening) and stops reacting meanwhile.</summary>
        public virtual bool OnHandleSpell_Alohomora(baseSpell spell, Vector vHitLocation = default)
        {
            if (vulnerableToClass != typeof(AlohomoraSpell)) return false;
            if (AlohomoraOpeningAnim.IsNone) return false;
            vulnerableToClass = null;
            SavedState = GetStateName();
            GotoState("AlohomoraOpening");
            return true;
        }

        /// <summary>HPPawn.OnHandleSpell_Rictusempra: the RictusempraMove push is not ported (no pawn of this level is
        /// pushed): false.</summary>
        public virtual bool Global_OnHandleSpell_Rictusempra(baseSpell spell, Vector vHitLocation)
        {
            if (vulnerableToClass != typeof(RictusempraSpell)) return false;
            Unported.Call("HGame.HPPawn.OnHandleSpell_Rictusempra(RictusempraMove)");
            return false;
        }

        /// <summary>HPPawn.PlaySpellHit: PlayFX(SpellHitAnim, SpellHitSounds) (H3.CHK: was empty â€” the fire crabs' and
        /// salamanders' spell-hit explosions were silent).</summary>
        public virtual void PlaySpellHit() => ActorFx.PlayFX(this, SpellHitAnim, SpellHitSounds, 51);   // FxRandom draws (labelled)

        public partial class AlohomoraOpening
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (HPPawn)a;
                switch (pc)
                {
                    case 0: self.AnimRate = 0f; self.PlayAnim(self.AlohomoraOpeningAnim); self.FinishAnim(); return 1;
                    case 1: self.vulnerableToClass = typeof(AlohomoraSpell); self.GotoState(self.SavedState); return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class LumosSpell
    {
        /// <summary>LumosSpell.OnSpellHitHPawn: only a pawn whose vulnerableToClass is exactly LumosSpell.</summary>
        public override bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation)
            => aHit.vulnerableToClass == GetType() && aHit.HandleSpell(this, vHitLocation);
    }

    public partial class gargoyle
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        /// <summary>gargoyle.Trigger: Green, then its Event's actors are triggered (by itself).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            GotoState("Green");
            if (!Event.IsNone) foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, this);
        }

        /// <summary>gargoyle.OnHandleSpell: a LumosSpell while Lumos-vulnerable â†’ HPPawn's, the player hero's wand light
        /// on (infinite when bMakeLumosInfinite), Green.</summary>
        public override bool Global_OnHandleSpell(baseSpell spell, Vector vHitLocation, Pawn castedBy)
        {
            if (!(spell is LumosSpell)) return false;
            if (vulnerableToClass != typeof(LumosSpell)) return false;
            base.Global_OnHandleSpell(spell, vHitLocation, castedBy);
            var hero = Level.PlayerHeroActor as HPHeroPawn;
            hero?.EnsureWand()?.LumosTurnOn();
            if (bMakeLumosInfinite && hero?.Wand?.TheLumosLight != null) hero.Wand.TheLumosLight.bInfiniteLumos = true;
            GotoState("Green");
            return true;
        }

        public override void Global_AnimEnd() { }

        public partial class lookaround
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (gargoyle)a;
                self.vulnerableToClass = typeof(LumosSpell);
                self.Enable("Trigger");
                self.LoopAnim("Red");
                return Stop;
            }
        }

        public partial class Red
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (gargoyle)a;
                if (pc == 0) { self.PlayAnim("Red", 1f, 2f); self.FinishAnim(); return 1; }
                self.GotoState("lookaround");
                return Stop;
            }
        }

        public partial class Green
        {
            public override void AnimEnd(Actor a)
            {
                if (a.AnimSequence == "Green") a.GotoState("Red");
            }
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (gargoyle)a;
                if (pc == 0)
                {
                    self.vulnerableToClass = null;
                    self.PlayAnim("change2green", 1f, 0.5f);
                    self.FinishAnim();
                    return 1;
                }
                if (pc == 1) self.LoopAnim("Green", 1f, 0.5f);
                return Stop;
            }
        }
    }

    public partial class WeaponWand
    {
        /// <summary>WeaponWand.IsLumosOn: the player hero's bLumosOn.</summary>
        public virtual bool IsLumosOn() => Level.PlayerHeroActor != null && Level.PlayerHeroActor.bLumosOn;

        /// <summary>WeaponWand.LumosTurnOn: the wand's LumosLight (spawned by PostBeginPlay; here on first use).</summary>
        public virtual void LumosTurnOn()
        {
            if (TheLumosLight == null || TheLumosLight.bDeleteMe) TheLumosLight = Spawn(typeof(LumosLight), this) as LumosLight;
            TheLumosLight?.TurnOn();
        }
    }

    public partial class LumosLightEmitter
    {
        /// <summary>LumosLightEmitter.PostBeginPlay: DefaultStartSizeRange = Emitters[0].StartSizeRange â€” the particle
        /// emitters are the presentation's (Ue2EmitterPresenter), so the size range stays in the presentation (H3.11).</summary>
        public override void Global_PostBeginPlay() { }
    }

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
        public virtual void ScaleParticles(float fScale) { }   // particles/light radius: presentation
        public virtual void UpdateLocation(Vector NewLocation) => SetLocation(NewLocation);

        /// <summary>LumosLight.PreBeginPlay: no physics/collision, off, the hero's flags cleared.</summary>
        public override void Global_PreBeginPlay()
        {
            SetPhysics(EPhysics.PHYS_None);
            SetCollision(false, false, false);
            bLumosOn = false;
            var hero = Level.PlayerHeroActor;
            if (hero != null) { hero.bLumosOn = false; hero.bLumosOff = false; }
        }

        public override void Global_Destroyed()
        {
            TurnOff();
            Particles?.Kill();
        }

        /// <summary>LumosLight.Tick: while on, the glow (Particles, LumosLightEmitter) is kept on the player's wand tip bone
        /// (HPHeroPawn.Wand.AttachActorToWeaponWandBone, H3.11 â€” was: the light followed the wand owner); count fLumosTime;
        /// infinite lumos pulses; else bLumosOff at 99 % and off at fLumosTimeToTurnOff (30 s). Not the original: the light
        /// actor itself also follows the tip (its dynamic light is the presentation's; the original leaves it where spawned).</summary>
        public override void Global_Tick(float fTimeDelta)
        {
            if (!bLumosOn) return;
            var wand = (Level.PlayerHeroActor as HPHeroPawn)?.Wand;
            if (Particles != null && !Particles.bDeleteMe && wand != null) wand.AttachActorToWeaponWandBone(Particles);
            if (wand != null) SetLocation(Particles != null && !Particles.bDeleteMe ? Particles.Location : wand.GetAttachedWandTipLocation());
            else if (Owner?.Owner != null) SetLocation(Owner.Owner.Location);
            fLumosTime += fTimeDelta;
            if (bInfiniteLumos) return;
            if (fLumosTime > fLumosTimeToTurnOff * 0.99f && Level.PlayerHeroActor != null) Level.PlayerHeroActor.bLumosOff = true;
            if (fLumosTime > fLumosTimeToTurnOff) { fLumosTime = fLumosTimeToTurnOff; TurnOff(); }
        }

        /// <summary>LumosLight.TurnOn: restart the timer; if not yet on: on, the hero's bLumosOn, every actor's OnLumosOn.</summary>
        public virtual void TurnOn()
        {
            fLumosTime = 0f;
            var hero = Level.PlayerHeroActor;
            if (hero != null && hero.bLumosOn) return;
            bLumosOn = true;
            if (hero != null) { hero.bLumosOn = true; hero.bLumosOff = false; }
            TurnDynamicLightOn();
            Hp3Game.BroadcastLumos(XLevel, true);
            Particles?.Kill();
            Particles = Spawn(typeof(LumosLightEmitter), this, default, Location) as LumosLightEmitter;
        }

        /// <summary>LumosLight.TurnOff: off (fLumosTime 30), the hero's flags, every actor's OnLumosOff.</summary>
        public virtual void TurnOff()
        {
            fLumosTime = 30f;
            bool was = bLumosOn;
            bLumosOn = false;
            var hero = Level.PlayerHeroActor;
            if (hero != null) { hero.bLumosOn = false; hero.bLumosOff = false; }
            TurnDynamicLightOff();
            if (was || hero != null) Hp3Game.BroadcastLumos(XLevel, false);
            if (hero != null) hero.AmbientSound = default;
            if (Particles != null) { Particles.Kill(); Particles = null; }
        }

        /// <summary>LumosLight.TurnDynamicLightOn/Off: steady wand light (brightness 400, hue 32, saturation 72, radius 15) â€” UE2 actor lighting is not drawn: only the flag.</summary>
        public virtual void TurnDynamicLightOn() { bDynamicLight = true; }
        public virtual void TurnDynamicLightOff() { bDynamicLight = false; }
    }

    public partial class LumosTrigger
    {
        public virtual bool IsSafeToTurnLumosOff() => true;

        /// <summary>LumosTrigger.InLumosRadius: the player hero within fDistanceCheck.</summary>
        public virtual bool InLumosRadius() => Level.PlayerHeroActor != null && VSize(Location - Level.PlayerHeroActor.Location) < fDistanceCheck;

        /// <summary>LumosTrigger.SwitchCollision: the LumosSparklesTriggers tagged Event: LumosType 1 solid, others not.</summary>
        public virtual void SwitchCollision()
        {
            foreach (var t in AllActors<LumosSparklesTrigger>(Event))
                if (t.LumosType == 1) t.SetCollision(true, true, true);
                else t.SetCollision(false, false, false);
        }

        public partial class StateLumosOff
        {
            /// <summary>StateLumosOff.BeginState: each LumosSparklesTrigger tagged Event plays its SoundSilence (H3.CHK).</summary>
            public override void BeginState(Actor a)
            {
                var self = (LumosTrigger)a;
                foreach (var t in self.AllActors<LumosSparklesTrigger>(self.Event)) t.PlayOwnedSound(t.SoundSilence);
            }
            public override void OnLumosOn(LumosTrigger self) { if (!self.bFirstEventSent) self.GotoState("StateWaitingToTurnOn"); }
        }

        public partial class StateWaitingToTurnOn
        {
            public override void BeginState(Actor a) { }
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (LumosTrigger)a;
                if (!self.InLumosRadius()) return;
                if (!self.bUseZDistanceCheck || Math.Abs(self.Location.Z - self.Level.PlayerHeroActor.Location.Z) < self.fZDistanceCheck)
                    self.GotoState("StateLumosOn");
            }
            public override void OnLumosOff(LumosTrigger self) => self.GotoState("StateLumosOff");
        }

        public partial class StateLumosOn
        {
            /// <summary>StateLumosOn.BeginState: each LumosSparklesTrigger tagged Event plays its SoundGlowLoop (H3.CHK); then,
            /// bEventEntering and not yet sent â†’ SwitchCollision, TriggerEvent(Event).</summary>
            public override void BeginState(Actor a)
            {
                var self = (LumosTrigger)a;
                foreach (var t in self.AllActors<LumosSparklesTrigger>(self.Event)) t.PlaySound(t.SoundGlowLoop);
                if (self.bEventEntering && !self.bFirstEventSent)
                {
                    self.SwitchCollision();
                    self.TriggerEvent(self.Event, self, null);
                    self.bFirstEventSent = true;
                }
            }
            public override void Tick(Actor a, float fTimeDelta) { var self = (LumosTrigger)a; if (!self.InLumosRadius()) self.OnLumosOff(); }
            public override void OnLumosOff(LumosTrigger self)
            {
                if (self.bEventLeaving && !self.bFirstEventSent)
                {
                    self.SwitchCollision();
                    self.TriggerEvent(self.Event, self, null);
                    self.bFirstEventSent = true;
                }
                self.GotoState("StateLumosOff");
            }
        }
    }

    public partial class LumosSparklesTrigger
    {
        /// <summary>LumosSparklesTrigger.PostBeginPlay: LumosType 1 (appears with Lumos) starts without collision, others
        /// with.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (LumosType == 1) SetCollision(false, false, false);
            else SetCollision(true, true, true);
            AmbientSound = default;   // FB1126 T20: AmbientSound = None
        }

        // The presenter samples the surface of the owning trigger's mesh for the area sparkles.
        public float AreaSparklesRate => Math.Max(0.025f, 100f * fAreaSparklesPerSquareGameUnit - fDistanceToLumosSource * 0.015f);

        public override void Global_Destroyed() => TurnOffAreaEffects();

        public virtual HP.Game.HP3.Engine.Emitter SpawnAndSetParticles(Type SpawnClass)
            => SpawnClass != null ? Spawn(SpawnClass, this) as HP.Game.HP3.Engine.Emitter : null;

        public virtual void TurnOnAreaEffects()
        {
            if (fxAreaSparkles != null) return;
            fxAreaSparkles = SpawnAndSetParticles(fxAreaSparklesClass);
            if (!SoundGlowLoop.IsNone) PlaySound(SoundGlowLoop);
        }

        public virtual void TurnOffAreaEffects()
        {
            if (fxAreaSparkles != null) { fxAreaSparkles.Kill(); fxAreaSparkles = null; }
            if (!SoundSilence.IsNone) PlaySound(SoundSilence);   // PlayOwnedSound(SoundSilence): stops the loop
        }

        public virtual void UpdateSparkles()
        {
            if (!UpdateCameraDistance()) return;
            if (fDistanceToLumosSource < fDistanceForAreaEffects) TurnOnAreaEffects();
            else if (fxAreaSparkles != null) TurnOffAreaEffects();
        }

        bool UpdateCameraDistance()
        {
            var camera = (Level.PlayerHeroActor?.Controller as KWHeroController)?.Camera;
            if (camera == null) return false;
            fDistanceToLumosSource = VSize(camera.Location - Location);
            return true;
        }
        public override void Global_OnLumosOn() => Ue2ActorOnLumosOn();
        public override void Global_OnLumosOff() => Ue2ActorOnLumosOff();

        public partial class StateLumosOff
        {
            public override void BeginState(Actor a) => ((LumosSparklesTrigger)a).TurnOffAreaEffects();
            public override void OnLumosOn(LumosSparklesTrigger self) { self.Global_OnLumosOn(); self.GotoState("StateWaitingToTurnOn"); }
        }

        public partial class StateWaitingToTurnOn
        {
            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (LumosSparklesTrigger)a;
                if (self.UpdateCameraDistance() && self.fDistanceToLumosSource < self.fDistanceForAreaEffects)
                    self.GotoState("StateLumosOn");
            }
            public override void OnLumosOff(LumosSparklesTrigger self) { self.Global_OnLumosOff(); self.GotoState("StateLumosOff"); }
        }

        public partial class StateLumosOn
        {
            public override void BeginState(Actor a) => ((LumosSparklesTrigger)a).TurnOnAreaEffects();
            public override void Tick(Actor a, float fTimeDelta) => ((LumosSparklesTrigger)a).UpdateSparkles();
            public override void OnLumosOff(LumosSparklesTrigger self) => self.GotoState("StateLumosOff");
        }
    }
}

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>
        /// LumosLight's "foreach AllActors(class'Actor', A) A.OnLumosOn()/OnLumosOff()": the HP3 classes that declare their
        /// own OnLumosOn (LumosTrigger, LumosSparklesTrigger) get theirs (state-dispatched), every other actor
        /// Engine.Actor's (LumosType: bBlocksCamera/bProjTarget).
        /// </summary>
        public static void BroadcastLumos(World w, bool on)
        {
            if (w == null) return;
            foreach (var a in w.Actors.ToArray())
            {
                if (a == null || a.bDeleteMe) continue;
                if (a is HP.Game.HP3.HGame.LumosTrigger lt) { if (on) lt.OnLumosOn(); else lt.OnLumosOff(); }
                else if (a is HP.Game.HP3.HGame.LumosSparklesTrigger ls) { if (on) ls.OnLumosOn(); else ls.OnLumosOff(); }
                else if (on) a.Ue2ActorOnLumosOn();
                else a.Ue2ActorOnLumosOff();
            }
        }
    }
}
