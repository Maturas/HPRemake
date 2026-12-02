namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.PlayerPawn screen flash and fade (work/hp1/src/Engine/PlayerPawn.uc: FlashFog, DesiredFlashFog,
    /// ConstantGlowFog, InstantFog, FadeRate; ClientFlash, ClientInstantFlash, ClientAdjustGlow, ClientFadeIn,
    /// ClientFadeOut, ViewFlash). Presentation reads <see cref="FlashFog"/> of a player's view: X/Y/Z = colour added,
    /// W = scene brightness (1 normal, 0 black). Moved here from HPBase.baseHarry (M3 integration).
    /// </summary>
    public partial class PlayerPawn
    {
        /// <summary>Engine.PlayerPawn.FlashFog: screen fog colour (X,Y,Z) and brightness scale W (0 = black, 1 = normal).</summary>
        public Plane FlashFog;
        /// <summary>Engine.PlayerPawn.DesiredFlashFog (ClientFlash; decays at 2/s).</summary>
        public Plane DesiredFlashFog;
        /// <summary>Engine.PlayerPawn.ConstantGlowFog (W = -1 fully faded out, 0 = not faded).</summary>
        public Plane ConstantGlowFog;
        /// <summary>Engine.PlayerPawn.InstantFog (ClientInstantFlash; one frame).</summary>
        public Plane InstantFog;
        /// <summary>Engine.PlayerPawn.FadeRate: ConstantGlowFog.W change per second while fading.</summary>
        public float FadeRate;

        /// <summary>Engine.PlayerPawn.ClientFlash.</summary>
        public virtual void ClientFlash(float scale, Vector fog)
        {
            var c = fog * 0.001f;
            DesiredFlashFog = new Plane(c.X, c.Y, c.Z, scale);
        }

        /// <summary>Engine.PlayerPawn.ClientInstantFlash.</summary>
        public virtual void ClientInstantFlash(float scale, Vector fog)
        {
            var c = fog * 0.001f;
            InstantFog = new Plane(c.X, c.Y, c.Z, scale);
        }

        /// <summary>Engine.PlayerPawn.ClientAdjustGlow.</summary>
        public virtual void ClientAdjustGlow(float scale, Vector fog)
        {
            var c = fog * 0.001f;
            ConstantGlowFog = new Plane(ConstantGlowFog.X + c.X, ConstantGlowFog.Y + c.Y, ConstantGlowFog.Z + c.Z, ConstantGlowFog.W + scale);
        }

        /// <summary>Engine.PlayerPawn.ClientFadeIn: from black (glow W -1) back to normal in <paramref name="time"/> s.</summary>
        public virtual void ClientFadeIn(Vector color, float time)
        {
            var c = color * 0.001f;
            FlashFog = new Plane(c.X, c.Y, c.Z, 0f);
            ConstantGlowFog = new Plane(c.X, c.Y, c.Z, -1f);
            FadeRate = 1.0f / time;
        }

        /// <summary>Engine.PlayerPawn.ClientFadeOut: to black in <paramref name="time"/> s.</summary>
        public virtual void ClientFadeOut(Vector color, float time)
        {
            var c = color * 0.001f;
            FlashFog = new Plane(c.X, c.Y, c.Z, 1f);
            ConstantGlowFog = new Plane(c.X, c.Y, c.Z, 0f);
            FadeRate = -1.0f / time;
        }

        /// <summary>
        /// Engine.PlayerPawn.ViewFlash (event the engine calls once per rendered frame for the viewport's actor):
        /// integrates the fade and smooths FlashFog toward goal = DesiredFlashFog + ConstantGlowFog (+ the head zone's
        /// ViewFog, not modelled: 0 in Lev_Tut1, **uncertain** elsewhere), W + 1. Called once per simulation tick for a
        /// controlled player from <see cref="PostTickPawn"/> — the fixed 60 Hz tick stands for the frame
        /// (Not the original: per tick, not per rendered frame, so the fade is deterministic).
        /// </summary>
        public virtual void ViewFlash(float DeltaTime)
        {
            if (bNoFlash) InstantFog = default;
            float delta = DeltaTime < 0.1f ? DeltaTime : 0.1f;
            if (FadeRate != 0f)
            {
                ConstantGlowFog.W += FadeRate * delta;
                if (ConstantGlowFog.W <= -1f) { ConstantGlowFog.W = -1f; FadeRate = 0f; }
                else if (ConstantGlowFog.W >= 0f) { ConstantGlowFog.W = 0f; FadeRate = 0f; }
            }
            var goal = new Plane(DesiredFlashFog.X + ConstantGlowFog.X, DesiredFlashFog.Y + ConstantGlowFog.Y,
                DesiredFlashFog.Z + ConstantGlowFog.Z, DesiredFlashFog.W + ConstantGlowFog.W);
            goal.W += 1f;
            float k2 = 2f * delta;
            DesiredFlashFog = new Plane(DesiredFlashFog.X - DesiredFlashFog.X * k2, DesiredFlashFog.Y - DesiredFlashFog.Y * k2,
                DesiredFlashFog.Z - DesiredFlashFog.Z * k2, DesiredFlashFog.W - DesiredFlashFog.W * k2);
            float k10 = 10f * delta;
            FlashFog = new Plane(FlashFog.X + (goal.X - FlashFog.X + InstantFog.X) * k10, FlashFog.Y + (goal.Y - FlashFog.Y + InstantFog.Y) * k10,
                FlashFog.Z + (goal.Z - FlashFog.Z + InstantFog.Z) * k10, FlashFog.W + (goal.W - FlashFog.W + InstantFog.W) * k10);
            InstantFog = default;
            if (FlashFog.W > 0.981f) FlashFog.W = 1f;
            if (FlashFog.X < 0.019f) FlashFog.X = 0f;
            if (FlashFog.Y < 0.019f) FlashFog.Y = 0f;
            if (FlashFog.Z < 0.019f) FlashFog.Z = 0f;
        }

        /// <summary>Pawn post-tick, then the per-frame ViewFlash for a controlled player (see <see cref="ViewFlash"/>).</summary>
        protected override void PostTickPawn(float DeltaSeconds, ELevelTick TickType)
        {
            base.PostTickPawn(DeltaSeconds, TickType);
            if (PlayerIndex >= 0) ViewFlash(DeltaSeconds);
        }
    }
}
