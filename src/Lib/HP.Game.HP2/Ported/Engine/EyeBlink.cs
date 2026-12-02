using HP.Sim;
using HP.Sim.Engine;

// H2.5: Engine.cEyeBlinkAnimChannel — every pawn with bDoEyeBlinks (characters, Harry) gets an eye-blink anim channel in
// Engine.Pawn.PostBeginPlay. The blinks are only seen on the face, but each blink draws two or three random numbers
// from the engine's one random stream (FRand, RandRange), so without them every later random choice of a level (crowd
// spawns, house points, vendor prices) differs from the original (the H2.3 / H2.4 open item).

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of Engine.cEyeBlinkAnimChannel: close the eyes (wait for the anim), two minimal sleeps, 20 %: 0.15 s more,
    /// open; then 30 %: 0.4–0.6 s, else MinEyeBlinkPeriod–MaxEyeBlinkPeriod (2.5–4 s); repeat.
    /// </summary>
    public class cEyeBlinkAnimChannel : AnimChannel
    {
        public float MinEyeBlinkPeriod = 2.5f;   // Engine.cEyeBlinkAnimChannel.default.MinEyeBlinkPeriod
        public float MaxEyeBlinkPeriod = 4f;     // Engine.cEyeBlinkAnimChannel.default.MaxEyeBlinkPeriod
        public bool bBlinksEnabled = true;       // Engine.cEyeBlinkAnimChannel.default.bBlinksEnabled

        [State(Auto = true)]
        public class stateBlink : ActorState
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (cEyeBlinkAnimChannel)a;
                switch (pc)
                {
                    case 0:
                        if (!self.bBlinksEnabled) goto case 5;
                        self.PlayAnim(new Name("eye_close"));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.Sleep(1E-05f);
                        return 2;
                    case 2:
                        self.Sleep(1E-05f);
                        return 3;
                    case 3:
                        if (self.FRand() < 0.2f) { self.Sleep(0.15f); return 4; }
                        goto case 4;
                    case 4:
                        self.PlayAnim(new Name("eye_open"));
                        goto case 5;
                    case 5:
                        if (self.FRand() < 0.3f) self.Sleep(self.RandRange(0.4f, 0.6f));
                        else self.Sleep(self.RandRange(self.MinEyeBlinkPeriod, self.MaxEyeBlinkPeriod));
                        return 0;
                }
                return Stop;
            }
        }
    }

    /// <summary>The Engine.Pawn eye-blink functions over HP.Sim's [KwV79] Pawn members (called from the HP2 pawns'
    /// PostBeginPlay, where Engine.Pawn.PostBeginPlay creates the channel).</summary>
    public static class EyeBlinks
    {
        /// <summary>
        /// Engine.Pawn.CreateEyeBlinkAnimChannel: needs the 'eye_root' bone and an 'eye_close' anim; the channel (Actor
        /// CreateAnimChannel native: spawned with this pawn's mesh, owner the pawn, AT_Replace on 'eye_root') is not
        /// replaceable. **uncertain**: the bone test is reduced to the anim test (the sim keeps no bone list; every HP2
        /// mesh with eye_close has the eye bones); the native's spawn details as harry's cHarryAnimChannel.
        /// </summary>
        public static bool CreateEyeBlinkAnimChannel(Pawn p)
        {
            if (p.EyeBlinkAnimChannel != null) return true;
            if (!p.HasAnim(new Name("eye_close"))) return false;
            var ch = p.Spawn(typeof(cEyeBlinkAnimChannel), p, default, p.Location, p.Rotation) as cEyeBlinkAnimChannel;
            if (ch == null) return false;
            ch.Mesh = p.Mesh;
            ch.DrawType = EDrawType.DT_None;
            ch.SetCollision(false, false, false);
            ch.SetOwner(p);
            ch.bAnimNotReplaceable = true;
            p.EyeBlinkAnimChannel = ch;
            return true;
        }

        /// <summary>Engine.Pawn.PostBeginPlay's tail: SplashTime 0, the eye-blink channel when bDoEyeBlinks.</summary>
        public static void PawnPostBeginPlay(Pawn p)
        {
            p.SplashTime = 0f;
            if (p.bDoEyeBlinks) CreateEyeBlinkAnimChannel(p);
        }

        /// <summary>Engine.Pawn.EnableEyeBlinks.</summary>
        public static bool EnableEyeBlinks(Pawn p, bool bEnable)
        {
            if (p.EyeBlinkAnimChannel == null && bEnable) CreateEyeBlinkAnimChannel(p);
            if (!(p.EyeBlinkAnimChannel is cEyeBlinkAnimChannel ch)) return false;
            ch.bBlinksEnabled = bEnable;
            return true;
        }
    }
}
