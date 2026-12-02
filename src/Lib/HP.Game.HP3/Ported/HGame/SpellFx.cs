using HP.Sim;
using HP.Sim.Engine;

// H3.4 (hp3dev4): spell particle effects. The effect actors are spawned and faded in the simulation as in the original
// (HGame.baseSpell charge/fly/hit/hit-wall emitters, HGame.AllSpells fades, WeaponWand charge sparkles); their particles
// are drawn by the presentation (Unity Ue2EmitterPresenter reads the emitter class's SpriteEmitter sub-objects).
namespace HP.Game.HP3.Engine
{
    public partial class Emitter
    {
        /// <summary>
        /// Not the original (labelled reduction): HGame.AllSpells' fades write Emitters[i].Opacity on every particle
        /// emitter of the actor; the ParticleEmitter objects are presentation data here, so the one opacity is kept on
        /// the actor (the presentation multiplies every emitter's particles by it).
        /// </summary>
        public float FxOpacity = 1f;
        /// <summary>AEmitter::Kill was called: no new particles (the presentation lets the live ones die).</summary>
        public bool bKilled;

        /// <summary>
        /// Engine.Emitter.Kill (native AEmitter::Kill): every particle emitter stops spawning; with AutoDestroy the actor
        /// goes once all particles are dead. **Not the original (approx.):** the simulation does not run the particles, so
        /// the actor is destroyed after <see cref="KillLinger"/> seconds (the longest spell-effect particle life).
        /// </summary>
        public virtual void Kill()
        {
            if (bKilled) return;
            bKilled = true;
            LifeSpan = KillLinger;
        }

        public const float KillLinger = 2.5f;
    }
}

namespace HP.Game.HP3.HGame
{
    using HP.Game.HP3.kwGame;

    public partial class AllSpells
    {
        static readonly System.Collections.Concurrent.ConcurrentDictionary<System.Type, float> _defaultBrightness = new System.Collections.Concurrent.ConcurrentDictionary<System.Type, float>();

        /// <summary>HGame.AllSpells.FadeOut: fade every emitter out over fTime, then Destroy (stateFadeOut).</summary>
        public virtual void FadeOut(float fTime)
        {
            fTimeToFade = fTime;
            fTimeSoFar = 0f;
            GotoState("stateFadeOut");
        }

        /// <summary>HGame.AllSpells.FadeIn: fade every emitter in over fTime (stateFadeIn).</summary>
        public virtual void FadeIn(float fTime)
        {
            fTimeToFade = fTime;
            fTimeSoFar = 0f;
            GotoState("stateFadeIn");
        }

        /// <summary>HGame.AllSpells.DoSetup: owned by the spell; light modifiers of the volume and the caster
        /// (lights are not presented for HP3 yet: the brightness is kept for later).</summary>
        public virtual void DoSetup(baseSpell setterUpper)
        {
            if (setterUpper != null)
            {
                SetOwner(setterUpper);
                if (setterUpper.Owner is HPPawn hp) fLightMod *= hp.fLightModifier;
                else if (setterUpper.Owner?.Owner is HPPawn hp2) fLightMod *= hp2.fLightModifier;
            }
            fSavedLightBrightness = fLightMod * _defaultBrightness.GetOrAdd(GetType(), t => ((Actor)System.Activator.CreateInstance(t)).LightBrightness);
            LightBrightness = (byte)System.Math.Clamp((int)fSavedLightBrightness, 0, 255);
        }

        /// <summary>AllSpells.stateFadeOut.Tick: the opacity falls to 0 over fTimeToFade, then Destroy.</summary>
        public void FadeOutTick(float dtime)
        {
            fTimeSoFar += dtime;
            if (fTimeSoFar >= fTimeToFade) Destroy();
            else FxOpacity = 1f - fTimeSoFar / fTimeToFade;
        }

        /// <summary>AllSpells.stateFadeIn.Tick: the opacity rises to 1 over fTimeToFade, then no state.</summary>
        public void FadeInTick(float dtime)
        {
            fTimeSoFar += dtime;
            if (fTimeSoFar >= fTimeToFade) GotoState(Name.None);
            else FxOpacity = fTimeSoFar / fTimeToFade;
        }
        public partial class stateFadeOut
        {
            public override void Tick(Actor a, float dtime)
            {
                ((AllSpells)a).FadeOutTick(dtime);
            }
        }

        public partial class stateFadeIn
        {
            public override void Tick(Actor a, float dtime)
            {
                ((AllSpells)a).FadeInTick(dtime);
            }
        }
    }

    public partial class WandEmitter
    {
        /// <summary>WandEmitter.stateFadeOut.Tick: Super(AllSpells) (the fade), the light dims with it.</summary>
        public new partial class stateFadeOut
        {
            public override void Tick(Actor a, float dtime)
            {
                var self = (WandEmitter)a;
                self.FadeOutTick(dtime);
                if (!self.bDeleteMe && self.fTimeToFade > 0f) self.LightBrightness = (byte)System.Math.Clamp((int)((1f - self.fTimeSoFar / self.fTimeToFade) * self.fSavedLightBrightness), 0, 255);
            }
        }

        /// <summary>WandEmitter.stateFadeIn.Tick: Super(AllSpells) (the fade), the light rises with it.</summary>
        public new partial class stateFadeIn
        {
            public override void Tick(Actor a, float dtime)
            {
                var self = (WandEmitter)a;
                self.FadeInTick(dtime);
                if (self.fTimeToFade > 0f) self.LightBrightness = (byte)System.Math.Clamp((int)(self.fTimeSoFar / self.fTimeToFade * self.fSavedLightBrightness), 0, 255);
            }
        }
    }

    public partial class SpellFlyEmitter
    {
        /// <summary>HGame.SpellFlyEmitter.Shutdown: Kill.</summary>
        public virtual void Shutdown() => Kill();
    }

    public partial class HitComboEmitter
    {
        /// <summary>HGame.HitComboEmitter.Tick: Super.Tick; the light shrinks and dims (LightRadius −12/s, LightBrightness
        /// −200/s). Not presented: HP3 dynamic lights (only the brightness is kept).</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            LightBrightness = (byte)System.Math.Max(0, LightBrightness - (int)(200 * DeltaTime));
        }
    }

    public partial class baseSpell
    {
        /// <summary>HGame.baseSpell's emitter spawn: Spawn(class, self) at the spell (null without a class).</summary>
        internal AllSpells SpawnFx(System.Type cls, Vector? at = null)
            => cls == null ? null : Spawn(cls, this, default, at ?? Location) as AllSpells;
    }
}
