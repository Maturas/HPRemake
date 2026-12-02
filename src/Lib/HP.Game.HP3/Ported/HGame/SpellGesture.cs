using System;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.HGame
{
    /// <summary>
    /// H3.7 T5 (owner feedback FB1119: "the spell symbol does not appear"): hand port of HGame.SpellGesture
    /// (work/hp3/src/HGame/SpellGesture.uc), the spell's symbol the SpellCursor floats in front of a locked-on target —
    /// an Emitter whose two sprite emitters (GestureSprite, GestureSparkles) draw the spell class's SpellIcon. Hidden
    /// until the cursor is locked on and the caster can cast (SetReadyToCast).
    /// **Not the original (labelled):** the texture objects are presentation data, so ChangeGesture keeps the spell
    /// class (<see cref="GestureSpellClass"/>; the presentation draws its default SpellIcon on both emitters) and
    /// SetReadyToCast keeps the sparkles' sphere radius in <see cref="GestureRadius"/> (the presentation takes
    /// Max(Radius · 1.0, default Min) / Max(Radius · 1.1, default Max) for Emitters[1].SphereRadiusRange).
    /// </summary>
    public partial class SpellGesture
    {
        /// <summary>The spell class whose SpellIcon the gesture shows (null: the emitters' own texture).</summary>
        [NonSnapshot] public Type GestureSpellClass;
        /// <summary>SetReadyToCast's radius (0 when hidden).</summary>
        public float GestureRadius;

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(false, false, false);
            bCollideWorld = false;
        }

        public override void Global_PostBeginPlay() { SetReadyToCast(false); }

        public virtual void SetReadyToCast(bool bReady, float Radius = default)
        {
            bHidden = !bReady;
            GestureRadius = Radius;
        }

        public virtual void ChangeGesture(global::HP.Game.HP3.Engine.Texture NewTexture) { }

        /// <summary>ChangeGesture(spellClass.default.SpellIcon) (see the class note).</summary>
        public virtual void ChangeGesture(Type spellClass) { GestureSpellClass = spellClass; }

        public virtual void playLockedOn(bool bLockedOn)
        {
            if (!bLockedOn) SetReadyToCast(false);
        }

        public virtual void SetSpellChargeFactor(float factor) { }
        public virtual void SetSizeModifier(float Value) { }
    }
}
