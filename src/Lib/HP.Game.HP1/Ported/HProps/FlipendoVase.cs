using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.FlipendoVaseBronze (work/hp1/src/HProps/FlipendoVaseBronze.uc), the breakable vase; the
    /// Ming and Green vases are mesh/broken-type variants. Flipendo or a trigger breaks it: break sound, avifors_hit
    /// flash, its transformInto (a bean is pushed out with 4× the 20-unit offset as velocity), the broken base turned
    /// by 32000 and six FlipendoVaseBronzeShard 100 ahead, then it is destroyed. Golden: tut1b_vase
    /// (docs/specs/hp1-tut1-traces.md §4.5).
    /// </summary>
    public partial class FlipendoVaseBronze
    {
        /// <summary>auto state HProps.FlipendoVaseBronze.waitforspell.</summary>
        public partial class waitforspell
        {
            /// <summary>HProps.FlipendoVaseBronze.waitforspell.Trigger: break.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("break");

            /// <summary>
            /// HProps.FlipendoVaseBronze.waitforspell.TakeSpellEffect: Flipendo (exact class) breaks it. No return
            /// statement: false (no hit effects).
            /// </summary>
            public override bool TakeSpellEffect(baseProps self, baseSpell Spell)
            {
                if (Spell != null && Spell.GetType() == typeof(spellFlip)) self.GotoState("break");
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

        /// <summary>state HProps.FlipendoVaseBronze.break.</summary>
        public partial class Break
        {
            /// <summary>HProps.FlipendoVaseBronze.break.generateobject.</summary>
            public override void generateobject(FlipendoVaseBronze self)
            {
                Vector dir = Rot(new Vector(20f, 0f, 0f), self.Rotation);
                Vector vel = dir * 4f;
                dir = dir + self.Location;
                self.PlaySound("HPSounds.Hub1_sfx.vase_breaking");
                Actor newspawn = self.Spawn(typeof(HPParticle.avifors_hit), null, default, self.Location, new Rotator(0, 0, 0));
                newspawn = self.Spawn(self.transformInto, null, default, dir);
                // The original dereferences the spawn result unchecked (Accessed None would just read false).
                if (newspawn != null && newspawn.IsA("jellybean")) newspawn.Velocity = vel;
                Rotator newrot = self.Rotation;
                newrot.Yaw = newrot.Yaw + 32000;
                self.Spawn(self.brokentype, null, default, self.Location, newrot);
                dir = Rot(new Vector(100f, 0f, 0f), self.Rotation) + self.Location;
                for (int i = 0; i < 6; i++) self.Spawn(typeof(FlipendoVaseBronzeShard), null, default, dir, self.Rotation);
            }

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (FlipendoVaseBronze)a;
                switch (pc)
                {
                    case 0:
                        self.generateobject();
                        self.Destroy();
                        return Stop;   // a destroyed actor runs no more code
                    case 1:
                        self.Sleep(1.5f); return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of HProps.FlipendoVaseBronzeShard (work/hp1/src/HProps/FlipendoVaseBronzeShard.uc): a vase piece
    /// thrown in a random direction (yaw ±10000 around the vase's, 10 uu/s, 30..129 up), moved by its own Tick
    /// (Move, gravity 100 uu/s² and a random spin while it still moves) for 5.5 s, then still; Harry walking into it
    /// removes it. The directions are engine-RNG draws (Rand, RotRand), so they match the original only with RNG
    /// parity (not attempted, docs/specs/hp1-harry-port.md §4).
    /// </summary>
    public partial class FlipendoVaseBronzeShard
    {
        /// <summary>auto state HProps.FlipendoVaseBronzeShard.fall.</summary>
        public partial class fall
        {
            /// <summary>HProps.FlipendoVaseBronzeShard.fall.Tick: move by the velocity; while moving, fall and spin.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (FlipendoVaseBronzeShard)a;
                Vector loc = self.Location;
                if (self.tickOn)
                {
                    self.Move(self.Velocity * DeltaTime);
                    if (VSize(loc - self.Location) > 0.1f)
                    {
                        var v = self.Velocity;
                        v.Z = v.Z - 100f * DeltaTime;
                        self.Velocity = v;
                        self.SetRotation(self.Rotation + self.RandRot);
                    }
                }
            }

            /// <summary>
            /// HProps.FlipendoVaseBronzeShard.fall.Touch: the player Harry removes it. Not the original (co-op): any
            /// player Harry does (the original compares with baseProps.PlayerHarry only); identical with one player.
            /// </summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (FlipendoVaseBronzeShard)a;
                if (Other == self.PlayerHarry || (Other is baseHarry h && h.bIsPlayer && h.PlayerIndex >= 0)) self.Destroy();
            }

            /// <summary>HProps.FlipendoVaseBronzeShard.fall.initfall: random spin, direction and upward speed.</summary>
            public override void initfall(FlipendoVaseBronzeShard self)
            {
                self.RandRot = self.RotRand();
                Rotator randx = self.Rotation;
                randx.Yaw = randx.Yaw + self.Rand(20000);
                randx.Yaw = randx.Yaw - 10000;
                var v = Normal(ToVector(randx)) * 10f;
                v.Z = 30 + self.Rand(100);
                self.Velocity = v;
            }

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (FlipendoVaseBronzeShard)a;
                switch (pc)
                {
                    case 0:
                        self.initfall();
                        self.tickOn = true;
                        goto case 1;
                    case 1:
                        self.Sleep(5.5f); return 2;
                    case 2:
                        self.tickOn = false;
                        goto case 1;   // goto 'loop' (the destroy after it is never reached)
                }
                return Stop;
            }
        }
    }
}
