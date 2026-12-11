using HP.Sim.Engine;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.CHK — **not the original (labelled):** the random draws of the presentation-only calls this check ported
    /// (the AnimNotify objects' sounds, the pixies', flying books', imps' and Peeves' sounds, PlaySpellHit, the Spongify
    /// pads' PlayFX, the pebble hit). The original takes them from the
    /// shared appRand stream like every script Rand/FRand; the port had left these calls out, and putting their draws back
    /// into World.Random shifts every later gameplay draw — the HP3 routes played by input (imps, skeletons, the exams,
    /// the challenges) were built on the current sequence and diverge. So these draws come from a hash of the tick, the
    /// actor and a salt instead: deterministic, the same on every machine and after a restore, and the gameplay's random
    /// sequence stays as it was. What they choose (which sound, which pitch) is drawn from the same ranges
    /// as the script.
    /// </summary>
    public struct FxRandom
    {
        uint _s;

        public FxRandom(Actor a, int salt)
        {
            uint h = 2166136261u;
            h = (h ^ (uint)(a?.XLevel?.FrameCount ?? 0)) * 16777619u;
            h = (h ^ (uint)(a?.ActorId ?? 0)) * 16777619u;
            h = (h ^ (uint)salt) * 16777619u;
            _s = h == 0 ? 0x9E3779B9u : h;
        }

        /// <summary>A float in [0, 1).</summary>
        public float FRand()
        {
            _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5;
            return (_s >> 8) * (1f / 16777216f);
        }

        /// <summary>An int in [0, n) (0 when n ≤ 0).</summary>
        public int Rand(int n)
        {
            if (n <= 0) return 0;
            int r = (int)(FRand() * n);
            return r >= n ? n - 1 : r;
        }

        public float RandRange(float min, float max) => min + (max - min) * FRand();

        /// <summary>A salt from a name (a stable hash, not string.GetHashCode).</summary>
        public static int Salt(string s)
        {
            uint h = 2166136261u;
            if (s != null) foreach (char c in s) h = (h ^ char.ToUpperInvariant(c)) * 16777619u;
            return (int)h;
        }
    }
}
