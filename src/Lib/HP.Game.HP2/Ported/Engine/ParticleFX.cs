using System;

namespace HP.Game.HP2.Engine
{
    public partial class ParticleFX
    {
        /// <summary>Stops emission while allowing existing particles to expire in each presenter.</summary>
        public virtual void Shutdown()
        {
            // The particle count lives on the presenter. Retire the sim actor when its last possible particle expires.
            bEmit = false;
            float remaining = Math.Max(0.001f, Lifetime.Base + Math.Max(0f, Lifetime.Rand));
            if (LifeSpan <= 0f || remaining < LifeSpan) LifeSpan = remaining;
        }
    }
}
