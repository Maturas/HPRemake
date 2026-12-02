using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>The pause-state startup shared by canary/pig/Goat (each its own copy in the original): p = the first player baseHarry.</summary>
    static class PauseStartup
    {
        public static void Run(baseChar self) => self.P = StoryEngine.FirstPlayerHarry(self);
    }

    /// <summary>
    /// Hand port of HarryPotter.canary (work/hp1/src/HarryPotter/canary.uc), the canary flock of Lev2_Inc_B (M4.2): sits
    /// one second ('idle', walking physics), then flies (no physics: moves 100 uu/s forward and up while turning 16000
    /// yaw/s; destroyed when a move is blocked or it is 1000 uu above or below Harry).
    /// </summary>
    public partial class canary
    {
        /// <summary>auto state HarryPotter.canary.pause.</summary>
        public partial class Pause
        {
            /// <summary>HarryPotter.canary.pause.startup: Harry (the first player baseHarry).</summary>
            public override void startup(baseChar self) => PauseStartup.Run(self);

            static readonly string[] _labels = { "begin", "lcloop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.canary.pause code: walking, startup, remember the rotation, 'idle'; after 1 s fly.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (canary)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        self.startup();
                        self.rotval = self.Rotation;
                        self.LoopAnim("idle");
                        goto case 1;
                    case 1: self.Sleep(1.0f); return 100;
                    case 100: self.GotoState("fly"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.canary.fly (ignores bumps, walls, damage, zone changes …).</summary>
        public partial class Fly
        {
            /// <summary>
            /// HarryPotter.canary.fly.Tick: Super (baseChar), then a move of (100, 0, 100)·dt turned by its rotation; the
            /// yaw turns 16000·dt; a blocked move destroys it.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (canary)a;
                self.Global_Tick(deltatime);
                var offset = new Vector(100f * deltatime, 0f, 100f * deltatime);
                offset = Rot(offset, self.Rotation);
                self.rotval.Yaw = (int)(self.rotval.Yaw + (16000f * deltatime));
                self.SetRotation(self.rotval);
                if (!self.Move(offset)) self.Destroy();
            }

            static readonly string[] _labels = { "begin", "flyloop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.canary.fly code: 'fly', no physics; every second, destroyed when more than 1000 uu above/below Harry.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (canary)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("fly");
                        self.SetPhysics(EPhysics.PHYS_None);
                        goto case 1;
                    case 1: self.Sleep(1f); return 100;
                    case 100:
                        if (System.Math.Abs(self.Location.Z - LocationOf(self.P).Z) > 1000f) { self.Destroy(); return Stop; }
                        return Stop; // the original's code ends here (no loop back)
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of HarryPotter.pig (work/hp1/src/HarryPotter/pig.uc): breathes 2–5 s, looks up, squeals half the time.</summary>
    public partial class pig
    {
        /// <summary>auto state HarryPotter.pig.pause.</summary>
        public partial class Pause
        {
            /// <summary>HarryPotter.pig.pause.startup: Harry (the first player baseHarry).</summary>
            public override void startup(baseChar self) => PauseStartup.Run(self);

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.pig.pause code: walking, startup; forever: 'breath' for 2 + FRand()·3 s, 'lookup' to its end, a
            /// squeal (volume 3.2, radius 1000, pitch 0.5) when FRand() ≥ 0.5.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (pig)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        self.startup();
                        goto case 1;
                    case 1:
                        self.LoopAnim("breath");
                        self.Sleep(2f + self.FRand() * 3f);
                        return 100;
                    case 100: self.PlayAnim("lookup"); self.FinishAnim(); return 101;
                    case 101:
                        if (self.FRand() >= 0.5f) self.PlaySound("HPSounds.critters_sfx.critters.pig_squeal1", SoundSlot.Misc, 3.2f, true, 1000.0f, 0.5f);
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of HarryPotter.Goat (work/hp1/src/HarryPotter/Goat.uc): idles, then looks around or grazes by FRand.</summary>
    public partial class Goat
    {
        /// <summary>auto state HarryPotter.Goat.pause.</summary>
        public partial class Pause
        {
            /// <summary>HarryPotter.Goat.pause.startup: Harry (the first player baseHarry).</summary>
            public override void startup(baseChar self) => PauseStartup.Run(self);

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.Goat.pause code: walking, startup; forever: 'idle' 1 + FRand()·3 s; goatstuff = FRand(); above
            /// 0.5 'lookaround' 2 s and its end; below 0.5 'graze' 1 + FRand()·5 s, 'lookup' to its end.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Goat)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        self.startup();
                        goto case 1;
                    case 1:
                        self.LoopAnim("idle");
                        self.Sleep(1f + self.FRand() * 3f);
                        return 100;
                    case 100:
                        self.goatstuff = self.FRand();
                        if (self.goatstuff > 0.5f) { self.LoopAnim("lookaround"); self.Sleep(2f); return 101; }
                        goto case 103;
                    case 101: self.FinishAnim(); return 103;
                    case 103:
                        if (self.goatstuff < 0.5f) { self.LoopAnim("graze"); self.Sleep(1f + self.FRand() * 5f); return 104; }
                        goto case 1;
                    case 104: self.PlayAnim("lookup"); self.FinishAnim(); return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>The lookaround loop of the Herbology pupils (hermioneclass/ronclass/nevilleclass): no physics; idle/write/look with their own times.</summary>
    static class LookAround
    {
        /// <summary>One step list per class: (anim, sleep, finish before the sleep).</summary>
        public static int Code(baseChar self, int pc, (string anim, float sleep, bool finishFirst)[] steps)
        {
            // pc 0: begin; 1 + 3·i: step i start; 2 + 3·i: after the first latent; 3 + 3·i: after the second.
            if (pc == 0)
            {
                self.SetPhysics(EPhysics.PHYS_None);
                pc = 1;
            }
            int i = (pc - 1) / 3, sub = (pc - 1) % 3;
            if (i >= steps.Length) { i = 0; sub = 0; }
            var s = steps[i];
            switch (sub)
            {
                case 0:
                    self.LoopAnim(s.anim);
                    if (s.finishFirst) { self.FinishAnim(); return 2 + 3 * i; }
                    self.Sleep(s.sleep);
                    return 2 + 3 * i;
                case 1:
                    if (s.finishFirst) { self.Sleep(s.sleep); return 3 + 3 * i; }
                    self.FinishAnim();
                    return 3 + 3 * i;
                default:
                    return i + 1 < steps.Length ? 1 + 3 * (i + 1) : 1;
            }
        }
    }

    /// <summary>Hand port of HarryPotter.hermioneclass (work/hp1/src/HarryPotter/hermioneclass.uc): 'breath' 8 s, 'write' 5 s, 'look' 2 s (each to its loop end).</summary>
    public partial class hermioneclass
    {
        public partial class lookaround
        {
            static readonly (string, float, bool)[] _steps = { ("breath", 8f, false), ("write", 5f, false), ("look", 2f, false) };
            static readonly string[] _labels = { "begin", "lcloop" };
            public override string[] Labels => _labels;
            /// <summary>HarryPotter.hermioneclass.lookaround code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hermioneclass)a;
                if (pc == 0) self.rotval = self.Rotation;
                return LookAround.Code(self, pc, _steps);
            }
        }
    }

    /// <summary>Hand port of HarryPotter.ronclass (work/hp1/src/HarryPotter/ronclass.uc): 'idle' to its end then 2 s, 'write' 14 s, 'look' 1 s.</summary>
    public partial class ronclass
    {
        public partial class lookaround
        {
            static readonly (string, float, bool)[] _steps = { ("idle", 2f, true), ("write", 14f, false), ("look", 1f, false) };
            static readonly string[] _labels = { "begin", "lcloop" };
            public override string[] Labels => _labels;
            /// <summary>HarryPotter.ronclass.lookaround code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ronclass)a;
                if (pc == 0) self.rotval = self.Rotation;
                return LookAround.Code(self, pc, _steps);
            }
        }
    }

    /// <summary>Hand port of HarryPotter.nevilleclass (work/hp1/src/HarryPotter/nevilleclass.uc): 'idle' 5 s, 'write' 10 s, 'look' 3 s.</summary>
    public partial class nevilleclass
    {
        public partial class lookaround
        {
            static readonly (string, float, bool)[] _steps = { ("idle", 5f, false), ("write", 10f, false), ("look", 3f, false) };
            static readonly string[] _labels = { "begin", "lcloop" };
            public override string[] Labels => _labels;
            /// <summary>HarryPotter.nevilleclass.lookaround code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (nevilleclass)a;
                if (pc == 0) self.rotval = self.Rotation;
                return LookAround.Code(self, pc, _steps);
            }
        }
    }
}

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.Flute (work/hp1/src/HProps/Flute.uc) (Hagrid's hut, Lev2_fire1): touched by Harry (who does
    /// not own it) it is taken (killFlute: bHasFlute, destroyed); owned by Harry it follows his hand (WeaponLoc/Rot)
    /// with its FluteFX 15 up. Not the original (co-op, M4.2 §5): any player Harry takes it; bHasFlute is set on player
    /// 1's Harry (a travel bool Lev3 reads).
    /// </summary>
    public partial class Flute
    {
        /// <summary>HProps.Flute.Touch: Harry (not its owner) takes it. Not the original (co-op): any player Harry.</summary>
        public override void Global_Touch(Actor other)
        {
            if (CoopTargets.IsPlayerHarry(this, other) && other != Owner) GotoState("killFlute");
        }

        /// <summary>
        /// HProps.Flute.Tick: owned by Harry, it sits in his hand; its FX 15 up along the hand's rotation.
        /// Not the original (co-op, M4.5 §0.1): a flute owned by a co-op Harry (Lev5_fluffy) follows that Harry's hand.
        /// </summary>
        public override void Global_Tick(float dtime)
        {
            var h = PlayerHarry;
            if (Owner is HP.Game.HP1.HPBase.baseHarry oh && oh != h && CoopTargets.IsPlayerHarry(this, oh)) h = oh;
            if (h != null && Owner == h)
            {
                SetLocation(h.WeaponLoc);
                SetRotation(h.WeaponRot);
            }
            if (FluteFX != null)
            {
                Vector v = Rot(new Vector(0f, 0f, 15f), h != null ? h.WeaponRot : default);
                FluteFX.SetLocation((h != null ? h.WeaponLoc : Vector.Zero) + v);
            }
        }

        /// <summary>state HProps.Flute.killFlute: Harry has the flute; destroy.</summary>
        public partial class killFlute
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Flute)a;
                if (pc == 0)
                {
                    var p1 = StoryEngine.FirstPlayerHarry(self) ?? self.PlayerHarry;
                    if (p1 != null) p1.bHasFlute = true;
                    self.Destroy();
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of HProps.GreenPotionBottle (work/hp1/src/HProps/GreenPotionBottle.uc): touched by Harry, the potion
    /// sound, +10 health, gone. Not the original (co-op): any player Harry, the health goes to him.
    /// </summary>
    public partial class GreenPotionBottle
    {
        /// <summary>HProps.GreenPotionBottle.Touch.</summary>
        public override void Global_Touch(Actor other)
        {
            if (CoopTargets.IsPlayerHarry(this, other))
            {
                PlaySound("HPSounds.magic_sfx.pickups.pickup_life_potion");
                ((HPBase.baseHarry)other).AddHealth(10);
                Destroy();
            }
        }
    }
}

namespace HP.Game.HP1.Hub2
{
    /// <summary>
    /// Hand port of Hub2.H2Hagrid (work/hp1/src/Hub2/H2Hagrid.uc): Hagrid as a seed merchant (merchant/salePrice/saleScene;
    /// no Chapter 2 map sets merchant): bumped by Harry with enough fire seeds, the sale scene is triggered and the seeds
    /// paid; then baseChar's bump.
    /// Not the original (co-op, M4.2 §5 shared bag): any player Harry's bump; the seeds come out of player 1's bag.
    /// </summary>
    public partial class H2Hagrid
    {
        /// <summary>Hub2.H2Hagrid.Bump.</summary>
        public override void Global_Bump(HP.Sim.Engine.Actor other)
        {
            PlayerHarry?.ClientMessage("touched");
            if (CoopTargets.IsPlayerHarry(this, other) && merchant)
            {
                var bag = ((HPBase.baseHarry)other).SeedBagOwner();
                PlayerHarry?.ClientMessage("merchant");
                if (bag.iFireSeedCount >= salePrice)
                {
                    TriggerEvent(saleScene, this, this);
                    bag.AddSeeds(-salePrice);
                    merchant = false;
                    return;
                }
                base.Global_Bump(other);
            }
            base.Global_Bump(other);
        }
    }
}
