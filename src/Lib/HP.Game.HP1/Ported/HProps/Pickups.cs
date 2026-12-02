using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.ChocolateFrog (work/hp1/src/HarryPotter/ChocolateFrog.uc): croaks and hops in place;
    /// when Harry touches it, +10 health and it flies to the top left of his view (0.25 s) and disappears.
    /// </summary>
    public partial class ChocolateFrog
    {
        /// <summary>The collecting Harry (co-op deviation as for <see cref="Jellybean.Collector"/>).</summary>
        public baseHarry Collector;

        /// <summary>HarryPotter.ChocolateFrog auto state holdstill.</summary>
        public partial class holdstill
        {
            /// <summary>
            /// HarryPotter.ChocolateFrog.holdstill.PreBeginPlay: Super, then a jellyglow 96 above. Faithful: PreBeginPlay
            /// runs before the auto state is entered, so the engine calls the global baseProps version and this one is
            /// never reached for placed frogs (kept for completeness).
            /// </summary>
            public override void PreBeginPlay(Actor a)
            {
                var self = (ChocolateFrog)a;
                self.Global_PreBeginPlay();
                Vector newloc = self.Location;
                newloc.Z += 96f;
                self.shower = self.Spawn(typeof(HP.Game.HP1.HPParticle.Jellyglow), null, default, newloc);
            }

            /// <summary>HarryPotter.ChocolateFrog.holdstill.Touch: Harry → PickingUp.</summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (ChocolateFrog)a;
                if (Other == self.PlayerHarry || (Other is baseHarry h && h.bIsPlayer && h.PlayerIndex >= 0))
                {
                    self.Collector = (baseHarry)Other;
                    self.GotoState("PickingUp");
                }
            }

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.ChocolateFrog.holdstill code: croak, ribbit, hop, breathe (FRand·3 s), ribbit, hop, repeat.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ChocolateFrog)a;
                switch (pc)
                {
                    case 0: case 1:
                        self.LoopAnim("CROAK", 1.0f, 0.0f); self.FinishAnim(); return 10;
                    case 10:
                        self.PlaySound("HPSounds.critters2_sfx.frog_ribbit");
                        self.LoopAnim("hop", 1.0f, 0.0f); self.FinishAnim(); return 11;
                    case 11:
                        self.LoopAnim("BREATH", 0.6f, 0.0f); self.Sleep(self.FRand() * 3f); return 12;
                    case 12: self.FinishAnim(); return 13;
                    case 13:
                        self.PlaySound("HPSounds.critters2_sfx.frog_ribbit");
                        self.LoopAnim("hop", 1.0f, 0.0f); self.FinishAnim(); return 1;
                }
                return Stop;
            }
        }

        /// <summary>HarryPotter.ChocolateFrog state PickingUp.</summary>
        public partial class PickingUp
        {
            /// <summary>HarryPotter.ChocolateFrog.PickingUp.Tick: fly towards CameraToWorld(-0.75, 0.75, 150).</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (ChocolateFrog)a;
                self.fPickupFlyTime -= DeltaTime;
                var h = self.Collector ?? self.PlayerHarry;
                if (h == null) return;
                var target = MagicNatives.CameraToWorld(h, new Vector(-0.75f, 0.75f, 150f));
                self.Move((target - self.Location) / (self.fPickupFlyTime / DeltaTime));
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.ChocolateFrog.PickingUp code: no more touches, pickup sound, +10 health, 0.25 s flight, destroy.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (ChocolateFrog)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("touch");
                        self.PlaySound(self.Pickup);
                        self.bCollideWorld = false;
                        (self.Collector ?? self.PlayerHarry)?.AddHealth(10);
                        self.fPickupFlyTime = 0.25f;
                        goto case 1;
                    case 1:
                        if (self.fPickupFlyTime > 0f) { self.Sleep(0.1f); return 1; }
                        self.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.bronzecauldron: Flipendo tips it over and it spills up to three random beans (or a chocolate
    /// frog when Harry is hurt) with an outward velocity. (Lev_Tut1's only cauldron sits in the unreachable "LeftOver"
    /// group; the class is the HP1 Flipendo bean dispenser.)
    /// </summary>
    public partial class bronzecauldron
    {
        /// <summary>
        /// HProps.bronzecauldron.SetupRandomBeans: per slot Rand(100) &lt; 30 - health·30 on slot 0 gives a frog, else
        /// Rand(5) picks a bean kind. Draw order kept (Rand(100) every slot, Rand(5) when not a frog).
        /// </summary>
        public virtual void SetupRandomBeans()
        {
            baseHarry p = null;
            foreach (var h in AllActors<baseHarry>()) { p = h; break; }
            if (iNumberOfBeans > 3) iNumberOfBeans = 3;
            for (int iBean = 0; iBean < iNumberOfBeans; iBean++)
            {
                float health = p != null ? p.GetHealth() : 1f;
                if (Rand(100) < (30f - (health * 30f)) && iBean == 0)
                    EjectedObjects[iBean] = typeof(HP.Game.HP1.HarryPotter.ChocolateFrog);
                else
                {
                    switch (Rand(5))
                    {
                        case 0: EjectedObjects[iBean] = typeof(BlueJellyBean); break;
                        case 1: EjectedObjects[iBean] = typeof(GreenJellyBean); break;
                        case 2: EjectedObjects[iBean] = typeof(SpottedJellyBean); break;
                        case 3: EjectedObjects[iBean] = typeof(GreenPurpleCheckerBean); break;
                        case 4: EjectedObjects[iBean] = typeof(RedBlackStripeBean); break;
                    }
                }
            }
        }

        /// <summary>HProps.bronzecauldron auto state waitforspell.</summary>
        public partial class waitforspell
        {
            /// <summary>HProps.bronzecauldron.waitforspell.TakeSpellEffect: Flipendo → turnover; returns false (no return).</summary>
            public override bool TakeSpellEffect(baseProps self, baseSpell Spell)
            {
                if (Spell != null && Spell.GetType() == typeof(spellFlip)) self.GotoState("turnover");
                return false;
            }

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc) { case 0: case 1: a.Sleep(1f); return 1; }
                return Stop;
            }
        }

        /// <summary>HProps.bronzecauldron state turnover.</summary>
        public partial class turnover
        {
            /// <summary>
            /// HProps.bronzecauldron.turnover.generateobject: picks the objects, then for each spawns a Spawn_flash_2 and
            /// the object at ObjectStartPoint rotated by (Rotation + 5000 yaw), with ObjectStartVelocity (+Rand(64) on X)
            /// for beans and twice that (Z doubled first) for frogs and wizard-card icons.
            /// </summary>
            public override void generateobject(bronzecauldron self)
            {
                if (self.bRandomBean) self.SetupRandomBeans();
                else if (self.transformInto != null) self.EjectedObjects[0] = self.transformInto;
                for (int iBean = 0; iBean < self.iNumberOfBeans; iBean++)
                {
                    Vector vel = self.ObjectStartVelocity[iBean];
                    vel.X += self.Rand(64);
                    Rotator SpawnDirection = self.Rotation;
                    SpawnDirection.Yaw += 5000;
                    vel = Rot(vel, SpawnDirection);
                    Vector dir = Rot(self.ObjectStartPoint[iBean], SpawnDirection) + self.Location;
                    self.Spawn(typeof(HP.Game.HP1.HPParticle.Spawn_flash_2), null, default, dir, new Rotator(0, 0, 0));
                    var newSpawn = self.Spawn(self.EjectedObjects[iBean], null, default, dir);
                    if (newSpawn == null) continue; // the original reads None here (accessed none, no effect)
                    if (newSpawn.IsA("jellybean")) newSpawn.Velocity = vel;
                    else if (newSpawn.IsA("chocolatefrog") || newSpawn.IsA("wizzardcardicon"))
                    {
                        vel.Z *= 2f;
                        newSpawn.Velocity = vel * 2f;
                    }
                }
            }

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HProps.bronzecauldron.turnover code: not a target any more, flip sound, 'tipover', spill, loop 'tipped'.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (bronzecauldron)a;
                switch (pc)
                {
                    case 0:
                        self.bProjTarget = false;
                        self.PlaySound("HPSounds.Hub1_sfx.cauldron_flip", 0, 5.00f);
                        self.PlayAnim("tipover", 1f, -1f, EAnimType.AT_Replace, "move");
                        self.FinishAnim(); return 100;
                    case 100:
                        self.generateobject();
                        goto case 1;
                    case 1:
                        self.LoopAnim("tipped", 1f, -1f, 0f, EAnimType.AT_Replace, "move");
                        self.Sleep(0.5f); return 1;
                }
                return Stop;
            }
        }
    }
}
